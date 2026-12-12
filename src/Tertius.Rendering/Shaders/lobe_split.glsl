// RESEARCH PROTOTYPE of issue #281's design B, the lobe split, behind the specialization constant lobeSplitOn, which is
// off by default (ShaderConstants.LobeSplit, the environment variable TERTIUS_LOBE_SPLIT=1). Below the screen tracer's
// MaxRoughness, the reflection rays carry only the lobe's core, the directions whose half vector lies within
// CoreAngle of the normal, drawn by truncated sampling of GGX's visible normals, and the probes carry only the tail,
// GGX's visible-normal samples outside the core. Each part is the integral of its own directions, so their sum is the
// whole lobe's light, and the core share s needs no blend weight of its own: it divides the core rays' density.
//
// The core in the stretched space of the visible normals (Heitz 2018), where α = 1: a half vector h lies within θc of
// the normal exactly when its stretched copy lies within θc' of it, tan θc' = tan θc / α. The stretched visible normals
// are uniform over the projection of the hemisphere onto the plane across the stretched view v, of area π (1 + v.z) / 2.
// Where the cap of half angle θc' faces v in full, θc' + θv ≤ 90°, its projection is an ellipse of semi-axes sin θc'
// (across the view's plane) and sin θc' v.z, centred at cos θc' sin θv along the view's plane. So the core is sampled
// uniformly in that ellipse, and its share of the visible normals is s = 2 v.z sin²θc' / (1 + v.z), which is
// tan²θc / (α² + tan²θc) at normal incidence. Where the cap reaches past the silhouette (grazing views at high
// roughness), the prototype gives the rays the whole lobe and the probes nothing (s = 1).
//
// Guided reflection rays are off under the switch.
#ifndef TERTIUS_LOBE_SPLIT_GLSL
#define TERTIUS_LOBE_SPLIT_GLSL

// 0 off, 1 on, 3 on with the tail reading only the nearest cell of each sample, 2 on with the tail reading the hemisphere's sky light in place of the probes' cells: the check of the split's
// arithmetic (LobeSplitUniformTests), apart from how well the cells hold a uniform sky.
layout(constant_id = 16) const int lobeSplitMode = 0;
const bool lobeSplitOn = lobeSplitMode != 0;

// tan² and cos of the core's half-vector angle, 7.2°: one probe cell's 14° radius around the mirror direction.
const float CoreTanSquared = 0.0159593;
const float CoreCosine = 0.9921147;
// The least cosine of the view from the normal at which the core's draw takes the view itself: cos 82.5°, just inside
// 90° − 7.2°.
const float CoreViewCosine = 0.1305;

// The tail read's samples of the whole lobe: a fixed Fibonacci set, the same at every pixel, so the read has no noise. The read
// is the tail's share 1 − s times the mean of its samples outside the core: the plain sum over all samples of the lobe
// erred by up to 7 % of the whole lobe with 32 samples (about 6 in the tail at roughness 0.25), the mean by 1.4 % with 64.
const uint TailSamples = 64u;

// A pixel's lobe in the stretched space, and whether the split holds there.
struct LobeFrame
{
    vec3 t;        // tangent
    vec3 b;        // bitangent
    vec3 n;        // the lobe's normal
    vec3 vh;       // the stretched view, in (t, b, n)
    float alpha;
    float sinC;    // sin θc'
    float cosC;    // cos θc'
    bool split;    // the switch is on and the core's cap faces the stretched view in full
    float share;   // s, the core's share of the visible normals; 1 where the split does not hold
    vec3 view;     // the view that the core's draw uses, in world axes: the pixel's, turned up to CoreViewCosine
    bool turned;   // whether the view was turned
};

void lobeBasisOf(vec3 n, out vec3 tangent, out vec3 bitangent)
{
    float s = n.z >= 0.0 ? 1.0 : -1.0;
    float a = -1.0 / (s + n.z);
    float b = n.x * n.y * a;
    tangent = vec3(1.0 + s * n.x * n.x * a, s * b, -s * n.x);
    bitangent = vec3(b, s + n.y * n.y * a, -n.y);
}

LobeFrame lobeFrameOf(vec3 n, vec3 V, float alpha)
{
    LobeFrame f;
    lobeBasisOf(n, f.t, f.b);
    f.n = n;
    float nv = max(dot(n, V), MinNdotV);
    vec3 v = normalize(vec3(dot(V, f.t), dot(V, f.b), nv));
    // Past 90° − θc from the normal the core's cap reaches behind the silhouette at every alpha (tan θv ≤ cot θc), so a
    // steeper view draws the core as the view at that angle sees it. The density uses the same turned view.
    f.turned = lobeSplitMode == 4 && v.z < CoreViewCosine && dot(v.xy, v.xy) > 0.0;
    if (f.turned)
        v = vec3(normalize(v.xy) * sqrt(1.0 - CoreViewCosine * CoreViewCosine), CoreViewCosine);
    f.view = v.x * f.t + v.y * f.b + v.z * n;
    f.vh = normalize(vec3(v.xy * alpha, v.z));
    f.alpha = alpha;
    float tanSq = CoreTanSquared / (alpha * alpha);
    f.cosC = inversesqrt(1.0 + tanSq);
    f.sinC = sqrt(tanSq) * f.cosC;
    float sinV = sqrt(max(1.0 - f.vh.z * f.vh.z, 0.0));
    f.split = lobeSplitOn && f.cosC * f.vh.z - f.sinC * sinV >= 0.0;
    f.share = f.split ? 2.0 * f.vh.z * f.sinC * f.sinC / (1.0 + f.vh.z) : 1.0;
    return f;
}

// The stretched visible normal of the disk point (t1, t2), unstretched, in world space.
vec3 lobeHalfVectorOfDisk(LobeFrame f, float t1, float t2)
{
    float lengthSq = dot(f.vh.xy, f.vh.xy);
    vec3 T1 = lengthSq > 0.0 ? vec3(-f.vh.y, f.vh.x, 0.0) * inversesqrt(lengthSq) : vec3(1.0, 0.0, 0.0);
    vec3 T2 = cross(f.vh, T1);
    vec3 stretched = t1 * T1 + t2 * T2 + sqrt(max(0.0, 1.0 - t1 * t1 - t2 * t2)) * f.vh;
    vec3 h = normalize(vec3(stretched.xy * f.alpha, max(stretched.z, 0.0)));
    return h.x * f.t + h.y * f.b + h.z * f.n;
}

// A half vector of the core, uniform in the core's ellipse: its density is the visible normals' over s.
vec3 coreHalfVector(LobeFrame f, vec2 u)
{
    float r = sqrt(u.x);
    float phi = 2.0 * PI * u.y;
    float sinV = sqrt(max(1.0 - f.vh.z * f.vh.z, 0.0));
    return lobeHalfVectorOfDisk(f, f.sinC * r * cos(phi), f.cosC * sinV + f.sinC * f.vh.z * r * sin(phi));
}

// A half vector of the whole lobe (Heitz 2018).
vec3 lobeHalfVector(LobeFrame f, vec2 u)
{
    float r = sqrt(u.x);
    float phi = 2.0 * PI * u.y;
    float t1 = r * cos(phi);
    float t2 = r * sin(phi);
    float s = 0.5 * (1.0 + f.vh.z);
    t2 = (1.0 - s) * sqrt(max(1.0 - t1 * t1, 0.0)) + s * t2;
    return lobeHalfVectorOfDisk(f, t1, t2);
}

bool insideCore(LobeFrame f, vec3 h)
{
    return dot(h, f.n) >= CoreCosine;
}

// The whole lobe's density per steradian of the reflected direction l, as reflectionDensity gives it.
float lobeDensityOf(vec3 n, vec3 V, float alpha, vec3 l)
{
    float nv = max(dot(n, V), MinNdotV);
    vec3 h = halfVectorOf(l, V, n);
    float alphaSq = alpha * alpha;
    float lambdaPart = nv + sqrt(alphaSq + (1.0 - alphaSq) * nv * nv);
    return ggxDistribution(n, h, alpha) / (2.0 * lambdaPart);
}

// The density per steradian of the reflected direction l = reflect(-V, h) of a core draw, h inside the core: the visible
// normals of the draw's view over s, D(h) G1(v) max(v·h, 0) / (n·v), times the Jacobian 1 / (4 V·h) to the pixel's
// own reflected direction. Without a turned view it is lobeDensityOf over s.
float coreDensityOf(LobeFrame f, vec3 V, vec3 h)
{
    float nv = max(dot(f.n, f.view), MinNdotV);
    float alphaSq = f.alpha * f.alpha;
    float lambdaPart = nv + sqrt(alphaSq + (1.0 - alphaSq) * nv * nv);
    float turn = f.turned ? max(dot(f.view, h), 0.0) / max(dot(V, h), 1e-4) : 1.0;
    return ggxDistribution(f.n, h, f.alpha) * turn / (2.0 * lambdaPart * f.share);
}

// #281 correction (mode 4): the weight of the rays' core light in the reflection, L = mix(X, L_rays(core), weight),
// with X the probes' read that screen_probe_integrate.comp corrects: the core's share s, faded out over the hand-over
// band below the trace's MaxRoughness (glossyShare). In the other modes, glossyShare.
float rayCoreWeightOf(vec3 n, vec3 V, float roughness)
{
    if (lobeSplitMode != 4)
        return glossyShare(roughness);
    float alpha = flooredRoughness(roughness);
    float share = glossyShare(roughness);
    return share > 0.0 ? share * lobeFrameOf(n, V, alpha * alpha).share : 0.0;
}

// The i-th of the tail read's samples.
vec2 tailNumbers(uint i)
{
    return vec2((float(i) + 0.5) / float(TailSamples), fract(float(i) * 0.6180339887));
}

#endif
