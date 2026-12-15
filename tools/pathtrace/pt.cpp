// pt: the CPU path tracer of a dumped frame (tools/README.md, "Path-trace a frame").
//
// The renderer's scene dump (TERTIUS_SCENE_DUMP) writes one folder per frame. pt reads its triangles, materials,
// textures, lights, instances, camera and sky, and traces paths through them on every core. It grew from #242's tracer
// (docs/research/issue-242), #247's mode `spec` and #268's mode `cam`. Units are the shaders' units, and every place is
// relative to the camera, as in the dump.
//
//   pt <dump folder> <mode> <input or window> <output> <samples>
//
// Modes. Input rays are 6 doubles each: an origin and a direction. A point is the first surface that its ray meets.
//   irr   input rays. Output 16 doubles per ray: 0 E/pi of the indirect light at the point, 1 its standard error,
//         2 the light of one-segment paths (the first thing that a path meets: a surface's glow and direct light, or the
//         sky), 3 the light of paths of one or two segments, 4 the standard error of 2, 5 the share of paths that meet
//         nothing, 6 to 8 the point, 9 to 11 its normal, 12 E/pi of the direct light, 13 the light of one-segment paths
//         weighed by the cosine's bands 0 to 2 in place of the cosine (bandLimitedCosine), what the screen probes'
//         harmonics can give, 14 its standard error, 15 zero. A ray that meets nothing gives zeros.
//   img   input rays. Output 6 doubles per ray: E/pi of the indirect light in rgb, then of the direct light in rgb.
//   hit   input rays. Output 7 doubles per ray: 1 for a hit, the point, the normal. <samples> is ignored.
//   spec  input rays. Output 6 doubles per ray: the GGX reflection toward the ray's origin, rgb, of the roughness
//         alpha ALPHA and F0 F0 (both from the environment), with Smith's G, then E/pi of the indirect light, rgb.
//   ray   input rays. Output 4 floats per ray: the radiance that comes back along the ray, rgb, as cam shades a
//         pixel, and the standard error of its luminance. Ray i draws its random numbers from seed i, plus the
//         environment's PT_SEED if set, so a second run with another PT_SEED gives an independent estimate.
//   cam   input: a window x0,y0,x1,y1 of the frame, or - for all of it. Output: the frame's size of RGBA float32, rows
//         from the top: rgb radiance, and in alpha the standard error of the luminance. Pixels outside the window are 0.
//         One ray through each pixel's center. At the first surface: its glow, its diffuse light (albedo times the
//         traced E/pi, direct and indirect), and its GGX reflection, sampled by D at alpha = max(r, 0.045)^2 with the
//         renderer's height-correlated Smith visibility, Schlick's F with F0 = (1 - m) 0.16 rho^2 + m b, and the normal
//         map's shading normal. The sky leaves out the sun's ball, so each sample adds the sun's reflection from one
//         direction of its disc (sunSpecular). A ray that meets nothing shows the painted sky.
//
// Environment switches:
//   NOSUN=1      leaves out the sun's light, so also that of every planet.
//   NOPLANET=1   leaves out the planets and moons.
//   NOSLOT=1     lets the light of a lamp without a shadow slot pass through walls, as the engine does.
//   NOSKY=1      a path that meets nothing brings no light, as #242's tracer did.
//   NODIFFUSE=1, NOSPEC=1   (cam) leave out the diffuse or the specular term.
//   SUNSPEC=1    (cam) gives the sun's specular reflection alone (sunSpecular), to compare with the renderer's
//                direct-specular.f32 in a scene that the sun alone lights.
//   CONE=<rad>   a path's first surface reads its textures as a screen probe ray's hit does (hitTexture in ray_hit.glsl):
//                trilinear, at the level of a cone of <rad> across the hit's distance. 0.443 is a probe ray's cone
//                (CellSpread in screen_probe_trace.comp). Without it, every surface reads the nearest texel (#248).
//   CONE_LATER=<rad>   the surfaces after the first read by a cone of <rad>. 0.8 is the cone of the cache's
//                rays (CacheRaySpread in screen_probe_cache.comp), which give the probes' later bounces.
//   TEXTURE_FILE=<slot>:<file>:<width>:<height>   puts the raw RGBA8 texels of <file> in texture slot <slot>, in
//                place of the dump's copy of at most 512 texels a side, so that a trace can read a texture at its full
//                size, as the renderer does.
//
// The model's limits: glass instances are left out, cutout and fringed instances are traced as solid (the alpha cutoff is
// not tested), paths bounce diffusely after the first surface, tube lights stop the program, the stars are left out, and
// a deformed mesh is traced at the pose that the dump holds.
#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <fstream>
#include <iterator>
#include <string>
#include <thread>
#include <vector>

using namespace std;

// ---------------------------------------------------------------------------------------------------------------------
// Vectors

struct V
{
    double x = 0, y = 0, z = 0;
    V() = default;
    V(double a, double b, double c) : x(a), y(b), z(c) {}
    V operator+(V o) const { return {x + o.x, y + o.y, z + o.z}; }
    V operator-(V o) const { return {x - o.x, y - o.y, z - o.z}; }
    V operator*(double s) const { return {x * s, y * s, z * s}; }
    V operator*(V o) const { return {x * o.x, y * o.y, z * o.z}; }
    double& operator[](int i) { return i == 0 ? x : i == 1 ? y : z; }
    double operator[](int i) const { return i == 0 ? x : i == 1 ? y : z; }
};

static double dot(V a, V b) { return a.x * b.x + a.y * b.y + a.z * b.z; }
static V cross(V a, V b) { return {a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x}; }
static double len(V a) { return sqrt(dot(a, a)); }
static V norm(V a) { return a * (1 / len(a)); }
static double luma(V a) { return .2126 * a.x + .7152 * a.y + .0722 * a.z; }
static V mix(V a, V b, double t) { return a * (1 - t) + b * t; }

// An orthonormal basis (t, b) around the unit vector n.
static void basis(V n, V& t, V& b)
{
    t = norm(fabs(n.x) < .9 ? cross(V(1, 0, 0), n) : cross(V(0, 1, 0), n));
    b = cross(n, t);
}

// SplitMix64.
struct Rng
{
    uint64_t s;
    uint64_t next()
    {
        s += 0x9e3779b97f4a7c15ull;
        uint64_t z = s;
        z = (z ^ (z >> 30)) * 0xbf58476d1ce4e5b9ull;
        z = (z ^ (z >> 27)) * 0x94d049bb133111ebull;
        return z ^ (z >> 31);
    }
    double uniform() { return (next() >> 11) * (1.0 / 9007199254740992.0); }
};

// A cosine-weighted direction around the unit normal n.
static V cosineDirection(V n, Rng& g)
{
    V t, b;
    basis(n, t, b);
    double u = g.uniform(), a = 2 * M_PI * g.uniform(), q = sqrt(u);
    return norm(t * (q * cos(a)) + b * (q * sin(a)) + n * sqrt(1 - u));
}

// ---------------------------------------------------------------------------------------------------------------------
// The dump (tools/README.md, "The dump's files")

template <class T> static vector<T> readFile(const string& path, bool required = true)
{
    ifstream f(path, ios::binary);
    if (!f)
    {
        if (!required)
            return {};
        fprintf(stderr, "pt: cannot read %s\n", path.c_str());
        exit(1);
    }
    vector<char> bytes((istreambuf_iterator<char>(f)), {});
    vector<T> values(bytes.size() / sizeof(T));
    memcpy(values.data(), bytes.data(), values.size() * sizeof(T));
    return values;
}

constexpr int TriangleFloats = 27, MaterialWords = 16, LightWords = 32, InstanceFloats = 16;
constexpr int GlassAlpha = 1;
constexpr uint32_t VisibleFlag = 1, CastsShadowFlag = 2, NoMap = 0xffffffffu;
constexpr double SunReach = 1e12;

struct Triangle
{
    V a, e1, e2, n;
    float uv[6];
    int instance, material;
    bool visible, castsShadow;
};

struct Hit
{
    double t;
    int triangle;
    double u, v;
};

struct Node
{
    V lo, hi;
    int left, right, first, count;
};

static vector<Triangle> triangles;
static vector<int> order;
static vector<Node> nodes;
static vector<float> materials, lights, instances, textureIndexFloats;
static vector<uint32_t> materialWords, lightWords;
static vector<int> textureIndex;
static vector<uint8_t> texels;
static double srgbToLinear[256];
static V ambientSky, ambientGround, paintedSky;
static bool mapOn = false, noSky = false, noSlot = false;
static int sunLight = -1;
static V sunDirection, sunIrradiance;

// ---------------------------------------------------------------------------------------------------------------------
// The bounding volume hierarchy: binned SAH over the triangles' centroids.

static int build(int s, int e)
{
    Node n;
    n.lo = V(1e300, 1e300, 1e300);
    n.hi = V(-1e300, -1e300, -1e300);
    V cl = n.lo, ch = n.hi;
    for (int i = s; i < e; i++)
    {
        Triangle& t = triangles[order[i]];
        V p[3] = {t.a, t.a + t.e1, t.a + t.e2};
        V c = (p[0] + p[1] + p[2]) * (1. / 3);
        for (int k = 0; k < 3; k++)
        {
            for (int j = 0; j < 3; j++)
            {
                n.lo[k] = min(n.lo[k], p[j][k]);
                n.hi[k] = max(n.hi[k], p[j][k]);
            }
            cl[k] = min(cl[k], c[k]);
            ch[k] = max(ch[k], c[k]);
        }
    }
    int id = nodes.size();
    n.first = s;
    n.count = e - s;
    n.left = n.right = -1;
    nodes.push_back(n);
    if (e - s <= 4)
        return id;
    V d = ch - cl;
    int axis = d.x > d.y ? (d.x > d.z ? 0 : 2) : (d.y > d.z ? 1 : 2);
    if (d[axis] <= 0)
        return id;
    const int B = 16;
    V blo[B], bhi[B];
    int bc[B] = {0};
    for (int i = 0; i < B; i++)
    {
        blo[i] = V(1e300, 1e300, 1e300);
        bhi[i] = V(-1e300, -1e300, -1e300);
    }
    auto bin = [&](int i)
    {
        Triangle& t = triangles[i];
        double c = (t.a[axis] * 3 + t.e1[axis] + t.e2[axis]) / 3;
        return min(B - 1, max(0, (int)(B * (c - cl[axis]) / d[axis])));
    };
    for (int i = s; i < e; i++)
    {
        int b = bin(order[i]);
        bc[b]++;
        Triangle& t = triangles[order[i]];
        V p[3] = {t.a, t.a + t.e1, t.a + t.e2};
        for (auto& q : p)
            for (int k = 0; k < 3; k++)
            {
                blo[b][k] = min(blo[b][k], q[k]);
                bhi[b][k] = max(bhi[b][k], q[k]);
            }
    }
    auto area = [](V l, V h)
    {
        V d = h - l;
        return d.x < 0 ? 0. : d.x * d.y + d.y * d.z + d.z * d.x;
    };
    double best = 1e300;
    int split = -1;
    for (int c = 1; c < B; c++)
    {
        V l1(1e300, 1e300, 1e300), h1(-1e300, -1e300, -1e300), l2 = l1, h2 = h1;
        int n1 = 0, n2 = 0;
        for (int i = 0; i < B; i++)
        {
            V& l = i < c ? l1 : l2;
            V& h = i < c ? h1 : h2;
            (i < c ? n1 : n2) += bc[i];
            if (bc[i])
                for (int k = 0; k < 3; k++)
                {
                    l[k] = min(l[k], blo[i][k]);
                    h[k] = max(h[k], bhi[i][k]);
                }
        }
        if (!n1 || !n2)
            continue;
        double q = n1 * area(l1, h1) + n2 * area(l2, h2);
        if (q < best)
        {
            best = q;
            split = c;
        }
    }
    int m;
    if (split < 0)
    {
        m = (s + e) / 2;
        nth_element(order.begin() + s, order.begin() + m, order.begin() + e,
                    [&](int a, int b) { return triangles[a].a[axis] < triangles[b].a[axis]; });
    }
    else
        m = partition(order.begin() + s, order.begin() + e, [&](int i) { return bin(i) < split; }) - order.begin();
    int l = build(s, m), r = build(m, e);
    nodes[id].left = l;
    nodes[id].right = r;
    nodes[id].count = 0;
    return id;
}

// Möller-Trumbore.
static bool intersect(const Triangle& t, V o, V d, double tmax, Hit& h)
{
    V p = cross(d, t.e2);
    double det = dot(t.e1, p);
    if (fabs(det) < 1e-300)
        return false;
    double inv = 1 / det;
    V q = o - t.a;
    double u = dot(q, p) * inv;
    if (u < 0 || u > 1)
        return false;
    V r = cross(q, t.e1);
    double v = dot(d, r) * inv;
    if (v < 0 || u + v > 1)
        return false;
    double s = dot(t.e2, r) * inv;
    if (s <= 1e-5 || s >= tmax)
        return false;
    h.t = s;
    h.u = u;
    h.v = v;
    return true;
}

// The nearest triangle along o + t d below tmax. A shadow ray tests only the triangles that cast shadows and stops at
// the first one. Any other ray tests only the visible triangles, as the engine's rays see only visible instances.
static bool cast(V o, V d, double tmax, Hit& best, bool shadow)
{
    V inv(1 / d.x, 1 / d.y, 1 / d.z);
    int stack[128], sp = 0;
    stack[sp++] = 0;
    best.t = tmax;
    best.triangle = -1;
    auto box = [&](const Node& n)
    {
        double a = 0, b = best.t;
        for (int k = 0; k < 3; k++)
        {
            double t0 = (n.lo[k] - o[k]) * inv[k], t1 = (n.hi[k] - o[k]) * inv[k];
            if (t0 > t1)
                swap(t0, t1);
            if (t0 == t0)
                a = max(a, t0);
            if (t1 == t1)
                b = min(b, t1);
        }
        return a <= b ? a : -1.;
    };
    while (sp)
    {
        const Node& n = nodes[stack[--sp]];
        if (box(n) < 0)
            continue;
        if (n.left < 0)
        {
            for (int i = n.first; i < n.first + n.count; i++)
            {
                const Triangle& t = triangles[order[i]];
                if (shadow ? !t.castsShadow : !t.visible)
                    continue;
                Hit h;
                if (intersect(t, o, d, best.t, h))
                {
                    best = h;
                    best.triangle = order[i];
                    if (shadow)
                        return true;
                }
            }
        }
        else
        {
            double a = box(nodes[n.left]), b = box(nodes[n.right]);
            if (a >= 0 && b >= 0)
            {
                if (a < b)
                {
                    stack[sp++] = n.right;
                    stack[sp++] = n.left;
                }
                else
                {
                    stack[sp++] = n.left;
                    stack[sp++] = n.right;
                }
            }
            else if (a >= 0)
                stack[sp++] = n.left;
            else if (b >= 0)
                stack[sp++] = n.right;
        }
    }
    return best.triangle >= 0;
}

static bool blocked(V p, V d, double tmax)
{
    Hit h;
    return cast(p, d, tmax, h, true);
}

// ---------------------------------------------------------------------------------------------------------------------
// Surfaces

static int textureCount() { return textureIndex.size() / 4; }

// The nearest texel of texture i at (u, v), wrapped. sRGB textures read linear.
static void texel(int i, double u, double v, double* out)
{
    int offset = textureIndex[i * 4], w = textureIndex[i * 4 + 1], h = textureIndex[i * 4 + 2],
        srgb = textureIndex[i * 4 + 3];
    u -= floor(u);
    v -= floor(v);
    int x = min(w - 1, (int)(u * w)), y = min(h - 1, (int)(v * h));
    const uint8_t* p = &texels[offset + 4 * (y * w + x)];
    for (int k = 0; k < 3; k++)
        out[k] = srgb ? srgbToLinear[p[k]] : p[k] / 255.;
}

static bool hasTexture(uint32_t index) { return index != NoMap && (int)index < textureCount(); }

// CONE and CONE_LATER (#248): a surface reads its textures as the renderer's hits do (hitTexture in ray_hit.glsl),
// trilinear, at the level of the ray's cone, from a chain of linear-filter halvings of the slot's texels in linear light,
// as TextureStore's blits make its mips. The level counts from the slot's texels, so a cone's read matches the renderer's
// only for a texture at its full size (TEXTURE_FILE).
static double coneSpread = 0, coneLater = 0;
struct Level
{
    int w, h;
    vector<float> rgb;
};
static vector<vector<Level>> chains;

static void bilinear(const Level& l, double u, double v, double* out)
{
    double x = (u - floor(u)) * l.w - .5, y = (v - floor(v)) * l.h - .5;
    int x0 = (int)floor(x), y0 = (int)floor(y);
    double fx = x - x0, fy = y - y0;
    for (int k = 0; k < 3; k++)
        out[k] = 0;
    for (int j = 0; j < 2; j++)
        for (int i = 0; i < 2; i++)
        {
            int xx = ((x0 + i) % l.w + l.w) % l.w, yy = ((y0 + j) % l.h + l.h) % l.h;
            double wgt = (i ? fx : 1 - fx) * (j ? fy : 1 - fy);
            for (int k = 0; k < 3; k++)
                out[k] += wgt * l.rgb[3 * (yy * l.w + xx) + k];
        }
}

static void buildChains()
{
    chains.resize(textureCount());
    for (int i = 0; i < textureCount(); i++)
    {
        int offset = textureIndex[i * 4], w = textureIndex[i * 4 + 1], h = textureIndex[i * 4 + 2],
            srgb = textureIndex[i * 4 + 3];
        Level l0{w, h, vector<float>(3 * w * h)};
        for (int p = 0; p < w * h; p++)
            for (int k = 0; k < 3; k++)
            {
                uint8_t b = texels[offset + 4 * p + k];
                l0.rgb[3 * p + k] = srgb ? srgbToLinear[b] : b / 255.;
            }
        chains[i].push_back(std::move(l0));
        while (chains[i].back().w > 1 || chains[i].back().h > 1)
        {
            const Level& a = chains[i].back();
            Level n{max(1, a.w / 2), max(1, a.h / 2), {}};
            n.rgb.resize(3 * n.w * n.h);
            for (int y = 0; y < n.h; y++)
                for (int x = 0; x < n.w; x++)
                {
                    double c[3];
                    bilinear(a, (x + .5) / n.w, (y + .5) / n.h, c);
                    for (int k = 0; k < 3; k++)
                        n.rgb[3 * (y * n.w + x) + k] = c[k];
                }
            chains[i].push_back(std::move(n));
        }
    }
}

// The engine's read of texture i at (u, v) by a cone `width` m wide at the hit, on a triangle of uvArea and worldArea.
static void coneTexel(int i, double u, double v, double width, double uvArea, double worldArea, double* out)
{
    const vector<Level>& c = chains[i];
    double texelsPerMeter = sqrt(max(uvArea, 1e-12) * c[0].w * c[0].h / max(worldArea, 1e-12));
    double lod = max(log2(max(width * texelsPerMeter, 1e-6)), 0.);
    lod = min(lod, (double)(c.size() - 1));
    int l0 = (int)floor(lod), l1 = min(l0 + 1, (int)c.size() - 1);
    double f = lod - l0, a[3], b[3];
    bilinear(c[l0], u, v, a);
    bilinear(c[l1], u, v, b);
    for (int k = 0; k < 3; k++)
        out[k] = a[k] * (1 - f) + b[k] * f;
}

static void uvAt(const Triangle& t, const Hit& h, double& u, double& v)
{
    double w = 1 - h.u - h.v;
    u = t.uv[0] * w + t.uv[2] * h.u + t.uv[4] * h.v;
    v = t.uv[1] * w + t.uv[3] * h.u + t.uv[5] * h.v;
}

// What the shading of a hit reads from its material.
struct Surface
{
    V base, albedo, glow, f0;
    double metallic, roughness;
};

static Surface surfaceAt(const Hit& h, double coneWidth = 0)
{
    const Triangle& t = triangles[h.triangle];
    const float* m = &materials[t.material * MaterialWords];
    const uint32_t* mu = &materialWords[t.material * MaterialWords];
    double u, v;
    uvAt(t, h, u, v);
    double b[3] = {1, 1, 1}, mr[3] = {1, 1, 1};
    if (coneWidth > 0)
    {
        double du1 = t.uv[2] - t.uv[0], dv1 = t.uv[3] - t.uv[1], du2 = t.uv[4] - t.uv[0], dv2 = t.uv[5] - t.uv[1];
        double uvArea = .5 * fabs(du1 * dv2 - dv1 * du2), worldArea = .5 * len(cross(t.e1, t.e2));
        if (hasTexture(mu[10]))
            coneTexel(mu[10], u, v, coneWidth, uvArea, worldArea, b);
        if (hasTexture(mu[12]))
            coneTexel(mu[12], u, v, coneWidth, uvArea, worldArea, mr);
    }
    else
    {
        if (hasTexture(mu[10]))
            texel(mu[10], u, v, b);
        if (hasTexture(mu[12]))
            texel(mu[12], u, v, mr);
    }
    Surface s;
    s.base = V(b[0] * m[0], b[1] * m[1], b[2] * m[2]);
    s.metallic = m[7] * mr[2];
    s.roughness = max(.045, min(1., (double)m[8] * mr[1]));
    s.albedo = s.base * (1 - s.metallic);
    double reflectance = m[9];
    s.f0 = V(1, 1, 1) * ((1 - s.metallic) * .16 * reflectance * reflectance) + s.base * s.metallic;
    // An entity that holds a light sends its power through the light alone (glowSent).
    s.glow = instances[t.instance * InstanceFloats + 8] > 0 ? V() : V(m[4], m[5], m[6]);
    return s;
}

// The geometric normal of the hit's triangle, turned toward the ray's origin.
static V facingNormal(const Hit& h, V d)
{
    V n = triangles[h.triangle].n;
    return dot(n, d) > 0 ? n * -1 : n;
}

// The shading normal: the normal map's normal at the hit, with the tangent along +u (material.glsl), or n without one.
static V shadingNormal(const Hit& h, V n)
{
    const Triangle& t = triangles[h.triangle];
    uint32_t map = materialWords[t.material * MaterialWords + 11];
    if (!hasTexture(map))
        return n;
    double u, v, tn[3];
    uvAt(t, h, u, v);
    int offset = textureIndex[map * 4], w = textureIndex[map * 4 + 1], hh = textureIndex[map * 4 + 2];
    double fu = u - floor(u), fv = v - floor(v);
    int px = min(w - 1, (int)(fu * w)), py = min(hh - 1, (int)(fv * hh));
    const uint8_t* p = &texels[offset + 4 * (py * w + px)];
    // R and G hold x and y of the unit tangent-space normal, and z is rebuilt, as material.glsl does (ARCHITECTURE.md,
    // "Material textures"). B is never read: a BC5 map that the dump decoded holds 0 there.
    for (int c = 0; c < 2; c++)
        tn[c] = p[c] / 255. * 2 - 1;
    tn[2] = sqrt(max(1 - tn[0] * tn[0] - tn[1] * tn[1], 0.));
    double du1 = t.uv[2] - t.uv[0], dv1 = t.uv[3] - t.uv[1], du2 = t.uv[4] - t.uv[0], dv2 = t.uv[5] - t.uv[1];
    double det = du1 * dv2 - du2 * dv1;
    V tangent = (t.e1 * dv2 - t.e2 * dv1) * (det != 0 ? 1 / det : 0.);
    tangent = tangent - n * dot(n, tangent);
    if (len(tangent) <= 1e-12)
        return n;
    tangent = norm(tangent);
    V mapped = tangent * tn[0] + cross(n, tangent) * tn[1] + n * tn[2];
    return len(mapped) > 1e-12 ? norm(mapped) : n;
}

// ---------------------------------------------------------------------------------------------------------------------
// Light

// The light that reaches a ray from beyond the scene (missRadiance in ray_hit.glsl). With the environment map, the
// painted sky. Without it, the hemisphere ambient light: its sky above the up of the surface that the ray leaves, its
// ground below, and the mean of both without an up.
static V skyLight(V d, int leaving, V from)
{
    if (noSky)
        return V();
    if (mapOn)
        return paintedSky;
    if (leaving < 0)
        return mix(ambientGround, ambientSky, .5);
    const float* h = &instances[leaving * InstanceFloats + 10];
    if (h[3] < .5)
        return mix(ambientGround, ambientSky, .5);
    V up(h[0], h[1], h[2]);
    if (h[3] >= 1.5)
    {
        V away = from - up;
        up = away * (1 / sqrt(max(dot(away, away), 1e-20)));
    }
    return dot(d, up) >= 0 ? ambientSky : ambientGround;
}

// E/pi of the direct light at p with normal n, one sample per light. With `sunPart`, also the sun's part alone.
static V direct(V p, V n, Rng& g, V* sunPart = nullptr)
{
    V o = p + n * 1e-4, L;
    double c = dot(n, sunDirection);
    if (sunLight >= 0 && c > 0)
    {
        V t, b;
        basis(sunDirection, t, b);
        double q = sqrt(g.uniform()) * 4.571e-3, a = 2 * M_PI * g.uniform();
        V d = norm(sunDirection + t * (q * cos(a)) + b * (q * sin(a)));
        if (!blocked(o, d, 1e12))
            L = L + sunIrradiance * (c / M_PI);
    }
    if (sunPart)
        *sunPart = L;
    int count = lights.size() / LightWords;
    for (int i = 0; i < count; i++)
    {
        if (i == sunLight)
            continue;
        const float* l = &lights[i * LightWords];
        V center(l[0], l[1], l[2]);
        double reach = l[3];
        int kind = (int)l[7];
        bool shadowed = lightWords[i * LightWords + 20] != 0 || !noSlot;
        if (kind == 3)
        {
            // A rectangle light: one point of its face, with the engine's window over the reach.
            V hw(l[8], l[9], l[10]), hh(l[16], l[17], l[18]);
            V face = cross(hw, hh);
            face = norm(face);
            V q = center + hw * (2 * g.uniform() - 1) + hh * (2 * g.uniform() - 1);
            V d = q - p;
            double d2 = dot(d, d), dist = sqrt(d2);
            d = d * (1 / dist);
            double cs = dot(n, d), cl = -dot(face, d);
            if (cs <= 0 || cl <= 0)
                continue;
            V tc = center - p;
            double w2 = dot(hw, hw), h2 = dot(hh, hh);
            auto clamp1 = [](double x) { return max(-1., min(1., x)); };
            V nearest = tc - hw * clamp1(dot(tc, hw) / w2) - hh * clamp1(dot(tc, hh) / h2);
            double fr = max(reach - sqrt(w2 + h2), 0.), nq = dot(nearest, nearest);
            if (nq >= fr * fr)
                continue;
            double ra = nq / (fr * fr), window = max(0., 1 - ra * ra);
            if (shadowed && blocked(o, d, dist - 1e-3))
                continue;
            L = L + V(l[4], l[5], l[6]) * (cs * cl / d2 / M_PI * window * window);
        }
        else if (kind == 0 || kind == 1)
        {
            // A point or a spot light.
            V d = center - p;
            double d2 = dot(d, d), dist = sqrt(d2);
            d = d * (1 / dist);
            double cs = dot(n, d);
            if (cs <= 0 || dist >= reach)
                continue;
            double ra = d2 / (reach * reach), window = max(0., 1 - ra * ra);
            double gain = window * window / max(d2, max((double)l[13] * l[13], 1e-4));
            if (kind == 1)
            {
                double x = (-(d.x * l[8] + d.y * l[9] + d.z * l[10]) - l[11]) / (l[12] - l[11]);
                x = max(0., min(1., x));
                gain *= x * x * (3 - 2 * x);
            }
            if (shadowed && blocked(o, d, dist - 1e-3))
                continue;
            L = L + V(l[4], l[5], l[6]) * (gain * cs / M_PI);
        }
        else
        {
            fprintf(stderr, "pt: tube light %d is not supported\n", i);
            exit(1);
        }
    }
    return L;
}

// The most surfaces that a path meets. Russian roulette ends almost every path long before: with walls of albedo 0.8, the
// paths past 8 surfaces carry 13 % of the orbit cabin's ceiling light, which a cap of 8 lost (#248).
constexpr int MostSegments = 64;

// The light along d from o, which leaves the surface of instance `leaving` (-1 for the camera). bySegments[k] gains the
// luma of the light that segment k + 1 brings: what the k-th surface sends of its own direct light and glow, or the
// sky. firstPoint and met tell where the path's first segment ended.
static V path(V o, V d, int leaving, Rng& g, double* bySegments, V& firstPoint, bool& met)
{
    V throughput(1, 1, 1), total;
    met = false;
    for (int b = 0; b < MostSegments; b++)
    {
        Hit h;
        if (!cast(o, d, 1e30, h, false))
        {
            V c = throughput * skyLight(d, leaving, o);
            bySegments[b] += luma(c);
            total = total + c;
            break;
        }
        // A cone of 0, without CONE, reads the nearest texel.
        Surface s = surfaceAt(h, (b == 0 ? coneSpread : coneLater) * h.t);
        V n = facingNormal(h, d);
        V p = o + d * h.t;
        if (b == 0)
        {
            met = true;
            firstPoint = p;
        }
        V L = s.glow;
        if (luma(s.albedo) > 0)
            L = L + s.albedo * direct(p, n, g);
        V c = throughput * L;
        bySegments[b] += luma(c);
        total = total + c;
        throughput = throughput * s.albedo;
        double q = max(throughput.x, max(throughput.y, throughput.z));
        if (q <= 0)
            break;
        if (b >= 2)
        {
            double survive = min(.95, q);
            if (g.uniform() > survive)
                break;
            throughput = throughput * (1 / survive);
        }
        d = cosineDirection(n, g);
        o = p + n * 1e-4;
        leaving = triangles[h.triangle].instance;
    }
    return total;
}

// The first surface along the ray: its point, its facing normal and its instance.
static bool first(V o, V d, V& p, V& n, int& instance)
{
    Hit h;
    if (!cast(o, d, 1e30, h, false))
        return false;
    n = facingNormal(h, d);
    p = o + d * h.t;
    instance = triangles[h.triangle].instance;
    return true;
}

// ---------------------------------------------------------------------------------------------------------------------
// Loading

static void load(const string& folder)
{
    for (int i = 0; i < 256; i++)
    {
        double x = i / 255.;
        srgbToLinear[i] = x <= .04045 ? x / 12.92 : pow((x + .055) / 1.055, 2.4);
    }
    auto file = [&](const char* name) { return folder + "/" + name; };
    vector<float> triangleFloats = readFile<float>(file("triangles.f32"));
    materials = readFile<float>(file("materials.f32"));
    materialWords = readFile<uint32_t>(file("materials.f32"));
    lights = readFile<float>(file("lights.f32"));
    lightWords = readFile<uint32_t>(file("lights.f32"));
    instances = readFile<float>(file("instances.f32"));
    textureIndex = readFile<int>(file("textures.i32"));
    texels = readFile<uint8_t>(file("texels.u8"), false);
    if (const char* swap = getenv("TEXTURE_FILE"))
    {
        int slot, w, h;
        char path[1024];
        if (sscanf(swap, "%d:%1023[^:]:%d:%d", &slot, path, &w, &h) != 4)
        {
            fprintf(stderr, "pt: TEXTURE_FILE is <slot>:<path>:<width>:<height>\n");
            exit(2);
        }
        if (slot < 0 || slot >= textureCount() || w <= 0 || h <= 0)
        {
            fprintf(stderr, "pt: TEXTURE_FILE has invalid slot %d (count %d) or size %d x %d\n", slot, textureCount(),
                    w, h);
            exit(2);
        }
        vector<uint8_t> raw = readFile<uint8_t>(path, true);
        if ((long)raw.size() != 4l * w * h)
        {
            fprintf(stderr, "pt: %s holds %zu bytes, not %d x %d x 4\n", path, raw.size(), w, h);
            exit(2);
        }
        fprintf(stderr, "pt: texture %d was %d x %d, now %d x %d\n", slot, textureIndex[slot * 4 + 1],
                textureIndex[slot * 4 + 2], w, h);
        textureIndex[slot * 4] = texels.size();
        textureIndex[slot * 4 + 1] = w;
        textureIndex[slot * 4 + 2] = h;
        texels.insert(texels.end(), raw.begin(), raw.end());
    }
    if (const char* cone = getenv("CONE"))
        coneSpread = atof(cone);
    if (const char* later = getenv("CONE_LATER"))
        coneLater = atof(later);
    if (coneSpread > 0 || coneLater > 0)
    {
        buildChains();
        fprintf(stderr, "pt: textures read by cone %g rad (first) and %g rad (later)\n", coneSpread, coneLater);
    }
    vector<float> sky = readFile<float>(file("sky.f32"));
    ambientSky = V(sky[0], sky[1], sky[2]);
    ambientGround = V(sky[4], sky[5], sky[6]);
    paintedSky = V(sky[8], sky[9], sky[10]);
    mapOn = sky[12] > .5;
    noSky = getenv("NOSKY");
    noSlot = getenv("NOSLOT");
    double largestRadius = getenv("NOPLANET") ? 1e6 : 1e8;
    int count = triangleFloats.size() / TriangleFloats;
    for (int i = 0; i < count; i++)
    {
        const float* s = &triangleFloats[i * TriangleFloats];
        int instance = s[24];
        const float* q = &instances[instance * InstanceFloats];
        // The sun's ball, and with NOPLANET=1 every planet, and glass.
        if (q[3] > largestRadius || (int)q[7] == GlassAlpha)
            continue;
        Triangle t;
        t.a = V(s[0], s[1], s[2]);
        t.e1 = V(s[3], s[4], s[5]) - t.a;
        t.e2 = V(s[6], s[7], s[8]) - t.a;
        V n = cross(t.e1, t.e2);
        double l = len(n);
        if (!(l > 0))
            continue;
        t.n = n * (1 / l);
        for (int k = 0; k < 3; k++)
        {
            t.uv[2 * k] = s[9 + 5 * k + 3];
            t.uv[2 * k + 1] = s[9 + 5 * k + 4];
        }
        t.instance = instance;
        t.material = s[25];
        t.visible = ((uint32_t)q[6]) & VisibleFlag;
        t.castsShadow = ((uint32_t)q[6]) & CastsShadowFlag;
        if (!t.visible && !t.castsShadow)
            continue;
        triangles.push_back(t);
    }
    for (size_t i = 0; i < triangles.size(); i++)
        order.push_back(i);
    if (!triangles.empty())
        build(0, triangles.size());
    else
        nodes.push_back(Node{V(1, 1, 1), V(-1, -1, -1), -1, -1, 0, 0});
    for (size_t i = 0; i < lights.size() / LightWords; i++)
        if (lights[i * LightWords + 3] > SunReach)
            sunLight = i;
    if (sunLight >= 0)
    {
        const float* l = &lights[sunLight * LightWords];
        V place(l[0], l[1], l[2]);
        double distance = len(place);
        sunDirection = place * (1 / distance);
        sunIrradiance = V(l[4], l[5], l[6]) * ((getenv("NOSUN") ? 0 : 1) / (distance * distance));
    }
    fprintf(stderr, "pt: %zu triangles, %zu nodes, %zu lights, sun %d, sky %g %g %g, map %d\n", triangles.size(),
            nodes.size(), lights.size() / LightWords, sunLight, luma(ambientSky), luma(ambientGround),
            luma(paintedSky), mapOn ? 1 : 0);
}

// ---------------------------------------------------------------------------------------------------------------------
// Modes

static unsigned workers() { return max(1u, thread::hardware_concurrency()); }

// Runs body(i) for i from 0 to n - 1 on every core.
template <class F> static void parallel(int n, F body)
{
    atomic<int> next(0);
    vector<thread> threads;
    for (unsigned w = 0; w < workers(); w++)
        threads.emplace_back(
            [&]
            {
                for (int i; (i = next++) < n;)
                    body(i);
            });
    for (auto& t : threads)
        t.join();
}

template <class T> static void writeFile(const char* path, const vector<T>& values)
{
    ofstream(path, ios::binary).write((const char*)values.data(), values.size() * sizeof(T));
}

static V rayOrigin(const double* r) { return V(r[0], r[1], r[2]); }
static V rayDirection(const double* r) { return V(r[3], r[4], r[5]); }

// The weight of a direction at cosine mu to the normal in the irradiance from spherical harmonics of bands 0 to 2: the
// clamped cosine's bands pi, 2 pi / 3 and pi / 4 (Ramamoorthi and Hanrahan 2001) summed over each band's Legendre
// polynomial, as ProbeLevelRenderTests.BandLimitedCosine has it.
static double bandLimitedCosine(double mu) { return .25 + mu / 2 + 5. / 16 * (3 * mu * mu - 1) / 2; }

static void irradianceMode(const vector<double>& rays, const char* out, long samples)
{
    const int fields = 16, blocks = 256;
    int n = rays.size() / 6;
    vector<double> output(n * fields);
    for (int i = 0; i < n; i++)
    {
        V p, normal;
        int instance;
        if (!first(rayOrigin(&rays[6 * i]), norm(rayDirection(&rays[6 * i])), p, normal, instance))
            continue;
        // Each block's means: all the light, one segment, up to two segments, open share, direct light.
        vector<vector<double>> means(blocks, vector<double>(6, 0.));
        long perBlock = max(1l, samples / blocks);
        parallel(blocks,
                 [&](int b)
                 {
                     auto& m = means[b];
                     Rng g{(uint64_t)b * 7919 + 1234567 + (uint64_t)i * 15485863};
                     for (long s = 0; s < perBlock; s++)
                     {
                         double segments[MostSegments] = {0};
                         V firstPoint;
                         bool met;
                         V dir0 = cosineDirection(normal, g);
                         double mu0 = max(dot(dir0, normal), 1e-9);
                         double L = luma(path(p + normal * 1e-4, dir0, instance, g, segments,
                                              firstPoint, met));
                         m[0] += L;
                         m[1] += segments[0];
                         m[2] += segments[0] + segments[1];
                         m[3] += met ? 0 : 1;
                         m[4] += luma(direct(p, normal, g));
                         // The paths come by the cosine, so the band-limited weight over the cosine reweighs them.
                         m[5] += segments[0] * bandLimitedCosine(mu0) / mu0;
                     }
                     for (auto& x : m)
                         x /= perBlock;
                 });
        double mean[6] = {0}, spread[3] = {0};
        for (auto& m : means)
            for (int j = 0; j < 6; j++)
                mean[j] += m[j] / blocks;
        for (auto& m : means)
        {
            spread[0] += (m[0] - mean[0]) * (m[0] - mean[0]);
            spread[1] += (m[1] - mean[1]) * (m[1] - mean[1]);
            spread[2] += (m[5] - mean[5]) * (m[5] - mean[5]);
        }
        double* o = &output[i * fields];
        o[0] = mean[0];
        o[1] = sqrt(spread[0] / (blocks - 1) / blocks);
        o[2] = mean[1];
        o[3] = mean[2];
        o[4] = sqrt(spread[1] / (blocks - 1) / blocks);
        o[5] = mean[3];
        o[6] = p.x;
        o[7] = p.y;
        o[8] = p.z;
        o[9] = normal.x;
        o[10] = normal.y;
        o[11] = normal.z;
        o[12] = mean[4];
        o[13] = mean[5];
        o[14] = sqrt(spread[2] / (blocks - 1) / blocks);
    }
    writeFile(out, output);
}

static void imageMode(const vector<double>& rays, const char* out, long samples)
{
    int n = rays.size() / 6;
    vector<double> output(n * 6);
    parallel(n,
             [&](int i)
             {
                 V p, normal, indirect, lit;
                 int instance;
                 const double* r = &rays[6 * i];
                 if (len(rayDirection(r)) > 0 && first(rayOrigin(r), norm(rayDirection(r)), p, normal, instance))
                 {
                     Rng g{(uint64_t)i * 104729 + 17};
                     for (long s = 0; s < samples; s++)
                     {
                         double segments[MostSegments] = {0};
                         V firstPoint;
                         bool met;
                         indirect = indirect + path(p + normal * 1e-4, cosineDirection(normal, g), instance, g,
                                                    segments, firstPoint, met);
                         lit = lit + direct(p, normal, g);
                     }
                     indirect = indirect * (1. / samples);
                     lit = lit * (1. / samples);
                 }
                 double* o = &output[6 * i];
                 o[0] = indirect.x;
                 o[1] = indirect.y;
                 o[2] = indirect.z;
                 o[3] = lit.x;
                 o[4] = lit.y;
                 o[5] = lit.z;
             });
    writeFile(out, output);
}

static void hitMode(const vector<double>& rays, const char* out)
{
    int n = rays.size() / 6;
    vector<double> output(n * 7);
    parallel(n,
             [&](int i)
             {
                 V p, normal;
                 int instance;
                 const double* r = &rays[6 * i];
                 double* o = &output[7 * i];
                 if (first(rayOrigin(r), norm(rayDirection(r)), p, normal, instance))
                 {
                     o[0] = 1;
                     o[1] = p.x;
                     o[2] = p.y;
                     o[3] = p.z;
                     o[4] = normal.x;
                     o[5] = normal.y;
                     o[6] = normal.z;
                 }
             });
    writeFile(out, output);
}

static void specularMode(const vector<double>& rays, const char* out, long samples)
{
    const char *alphaText = getenv("ALPHA"), *f0Text = getenv("F0");
    if (!alphaText || !f0Text)
    {
        fprintf(stderr, "pt: the mode spec needs ALPHA and F0 in the environment\n");
        exit(1);
    }
    double alpha = atof(alphaText), f0 = atof(f0Text);
    int n = rays.size() / 6;
    vector<double> output(n * 6);
    parallel(n,
             [&](int i)
             {
                 V p, normal, reflected, indirect;
                 int instance;
                 const double* r = &rays[6 * i];
                 if (len(rayDirection(r)) > 0 && first(rayOrigin(r), norm(rayDirection(r)), p, normal, instance))
                 {
                     V v = norm(rayDirection(r)) * -1;
                     double nv = dot(normal, v);
                     if (nv > 0)
                     {
                         V t, b;
                         basis(normal, t, b);
                         auto smithG1 = [&](double c)
                         {
                             double t2 = max(0., 1 - c * c) / max(c * c, 1e-12);
                             return 2 / (1 + sqrt(1 + alpha * alpha * t2));
                         };
                         Rng g{(uint64_t)i * 104729 + 23};
                         for (long s = 0; s < samples; s++)
                         {
                             double u = g.uniform(), a = 2 * M_PI * g.uniform();
                             double c2 = (1 - u) / (1 + (alpha * alpha - 1) * u), c = sqrt(c2), sn = sqrt(max(0., 1 - c2));
                             V half = norm(t * (sn * cos(a)) + b * (sn * sin(a)) + normal * c);
                             double vh = dot(v, half);
                             if (vh <= 0)
                                 continue;
                             V l = half * (2 * vh) - v;
                             double nl = dot(normal, l);
                             if (nl <= 0)
                                 continue;
                             double fresnel = f0 + (1 - f0) * pow(1 - vh, 5);
                             double weight = fresnel * smithG1(nv) * smithG1(nl) * vh / (nv * c);
                             double segments[MostSegments] = {0};
                             V firstPoint;
                             bool met;
                             reflected = reflected + path(p + normal * 1e-4, l, instance, g, segments, firstPoint, met) * weight;
                             double diffuseSegments[MostSegments] = {0};
                             indirect = indirect + path(p + normal * 1e-4, cosineDirection(normal, g), instance, g,
                                                        diffuseSegments, firstPoint, met);
                         }
                         reflected = reflected * (1. / samples);
                         indirect = indirect * (1. / samples);
                     }
                 }
                 double* o = &output[6 * i];
                 o[0] = reflected.x;
                 o[1] = reflected.y;
                 o[2] = reflected.z;
                 o[3] = indirect.x;
                 o[4] = indirect.y;
                 o[5] = indirect.z;
             });
    writeFile(out, output);
}

// The sun's specular light in the mode cam: a path's reflection ray that meets nothing reads the sky alone, as the sky
// leaves out the sun's ball. So each sample also takes one direction l of the sun's disc, as direct() does, and adds
// F D Vis (N.l) times the sun's irradiance where l lies above both normals and nothing blocks it. Sampling the disc
// uniformly makes the sum the lobe integrated over the disc.
static V sunSpecular(V o, V n, V gn, V v, V f0, double alpha, Rng& g)
{
    if (sunLight < 0)
        return V();
    V t, b;
    basis(sunDirection, t, b);
    double q = sqrt(g.uniform()) * 4.571e-3, a = 2 * M_PI * g.uniform();
    V l = norm(sunDirection + t * (q * cos(a)) + b * (q * sin(a)));
    double nl = dot(n, l), nv = max(1e-4, dot(n, v));
    if (nl <= 0 || dot(gn, l) <= 0 || blocked(o, l, 1e12))
        return V();
    V half = norm(l + v);
    double a2 = alpha * alpha, c = dot(n, half), vh = min(1., max(0., dot(v, half)));
    double distribution = a2 / (M_PI * pow(c * c * (a2 - 1) + 1, 2));
    double visibility = .5 / (nl * sqrt(nv * nv * (1 - a2) + a2) + nv * sqrt(nl * nl * (1 - a2) + a2));
    V fresnel = f0 + (V(1, 1, 1) - f0) * pow(1 - vh, 5);
    return fresnel * sunIrradiance * (distribution * visibility * nl);
}

// The radiance that comes back along the ray o + t d, as the mode cam shades a pixel: rgb in q[0..2], and in q[3] the
// standard error of its luminance. A ray that meets nothing reads the painted sky.
static void radianceAlong(V o, V d, long samples, uint64_t seed, float* q)
{
    bool noDiffuse = getenv("NODIFFUSE"), noSpecular = getenv("NOSPEC"), sunAlone = getenv("SUNSPEC");
    Hit hit;
    if (!cast(o, d, 1e30, hit, false))
    {
        V sky = noSky || sunAlone ? V() : paintedSky;
        q[0] = sky.x;
        q[1] = sky.y;
        q[2] = sky.z;
        return;
    }
    Surface s = surfaceAt(hit);
    double alpha = s.roughness * s.roughness;
    V gn = facingNormal(hit, d), n = shadingNormal(hit, gn);
    int instance = triangles[hit.triangle].instance;
    V p = o + d * hit.t, v = d * -1;
    double nv = max(1e-4, dot(n, v));
    Rng g{seed * 104729 + 23};
    V sum, t, b;
    basis(n, t, b);
    double s1 = 0, s2 = 0;
    for (long k = 0; k < samples; k++)
    {
        V L = sunAlone ? V() : s.glow;
        if (sunAlone)
            L = sunSpecular(p + gn * 1e-4, n, gn, v, s.f0, alpha, g);
        else if (!noSpecular && luma(s.f0) > 0)
        {
            double u = g.uniform(), a = 2 * M_PI * g.uniform();
            double c2 = (1 - u) / (1 + (alpha * alpha - 1) * u), c = sqrt(c2), sn = sqrt(max(0., 1 - c2));
            V half = norm(t * (sn * cos(a)) + b * (sn * sin(a)) + n * c);
            double vh = dot(v, half);
            if (vh > 0)
            {
                V l = half * (2 * vh) - v;
                double nl = dot(n, l);
                if (nl > 0 && dot(gn, l) > 0)
                {
                    double a2 = alpha * alpha;
                    double visibility =
                        .5 / (nl * sqrt(nv * nv * (1 - a2) + a2) + nv * sqrt(nl * nl * (1 - a2) + a2));
                    V fresnel = s.f0 + (V(1, 1, 1) - s.f0) * pow(1 - min(1., vh), 5);
                    double weight = visibility * 4 * nl * vh / c;
                    double segments[MostSegments] = {0};
                    V firstPoint;
                    bool met;
                    L = L + fresnel * path(p + gn * 1e-4, l, instance, g, segments, firstPoint, met) * weight;
                }
            }
            L = L + sunSpecular(p + gn * 1e-4, n, gn, v, s.f0, alpha, g);
        }
        if (!sunAlone && !noDiffuse && luma(s.albedo) > 0)
        {
            double segments[MostSegments] = {0};
            V firstPoint;
            bool met;
            L = L + s.albedo * (path(p + gn * 1e-4, cosineDirection(n, g), instance, g, segments,
                                     firstPoint, met) +
                                direct(p, n, g));
        }
        sum = sum + L;
        double l = luma(L);
        s1 += l;
        s2 += l * l;
    }
    sum = sum * (1. / samples);
    double mean = s1 / samples, variance = max(0., s2 / samples - mean * mean);
    q[0] = sum.x;
    q[1] = sum.y;
    q[2] = sum.z;
    q[3] = sqrt(variance / samples);
}

// The mode ray: the radiance that comes back along each input ray, as cam shades a pixel, in 4 floats per ray.
static void rayMode(const vector<double>& rays, const char* out, long samples)
{
    size_t n = rays.size() / 6;
    vector<float> output(n * 4, 0.f);
    const char* seedText = getenv("PT_SEED");
    uint64_t seed = seedText ? strtoull(seedText, nullptr, 10) : 0;
    parallel((int)n,
             [&](int i)
             {
                 const double* r = &rays[(size_t)i * 6];
                 radianceAlong(V(r[0], r[1], r[2]), norm(V(r[3], r[4], r[5])), samples, seed + (uint64_t)i,
                               &output[(size_t)i * 4]);
             });
    writeFile(out, output);
}

static void cameraMode(const string& folder, const char* window, const char* out, long samples)
{
    vector<float> C = readFile<float>(folder + "/camera.f32");
    V right(C[0], C[1], C[2]), up(C[4], C[5], C[6]), forward(C[8], C[9], C[10]);
    int w = (int)lround(1 / C[14]), h = (int)lround(1 / C[15]);
    int x0 = 0, y0 = 0, x1 = w, y1 = h;
    if (string(window) != "-" && sscanf(window, "%d,%d,%d,%d", &x0, &y0, &x1, &y1) != 4)
    {
        fprintf(stderr, "pt: the window %s is not x0,y0,x1,y1\n", window);
        exit(1);
    }
    x0 = max(0, x0);
    y0 = max(0, y0);
    x1 = min(w, x1);
    y1 = min(h, y1);
    fprintf(stderr, "pt: camera %d x %d, window %d,%d to %d,%d\n", w, h, x0, y0, x1, y1);
    vector<float> image((size_t)w * h * 4, 0.f);
    int width = x1 - x0;
    parallel(max(0, width * (y1 - y0)),
             [&](int i)
             {
                 int x = x0 + i % width, y = y0 + i / width;
                 double nx = (x + .5) * C[14] * 2 - 1, ny = (y + .5) * C[15] * 2 - 1;
                 V d = norm(forward + right * nx - up * ny);
                 radianceAlong(V(), d, samples, (uint64_t)(y * w + x), &image[((size_t)y * w + x) * 4]);
             });
    writeFile(out, image);
}

int main(int argc, char** argv)
{
    if (argc != 6)
    {
        fprintf(stderr, "usage: pt <dump folder> <irr|img|hit|spec|ray|cam> <input or window> <output> <samples>\n");
        return 2;
    }
    string folder = argv[1], mode = argv[2];
    long samples = max(1l, atol(argv[5]));
    load(folder);
    if (mode == "cam")
    {
        cameraMode(folder, argv[3], argv[4], samples);
        return 0;
    }
    vector<double> rays = readFile<double>(argv[3]);
    if (mode == "irr")
        irradianceMode(rays, argv[4], samples);
    else if (mode == "img")
        imageMode(rays, argv[4], samples);
    else if (mode == "hit")
        hitMode(rays, argv[4]);
    else if (mode == "spec")
        specularMode(rays, argv[4], samples);
    else if (mode == "ray")
        rayMode(rays, argv[4], samples);
    else
    {
        fprintf(stderr, "pt: unknown mode %s\n", mode.c_str());
        return 2;
    }
    return 0;
}
