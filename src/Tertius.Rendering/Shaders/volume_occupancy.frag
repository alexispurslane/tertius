#version 460
#extension GL_GOOGLE_include_directive : require
#include "frame.glsl"
#define VOLUME_ACCESS
#include "volume.glsl"

layout(location = 0) flat in vec3 inQ0;
layout(location = 1) flat in vec3 inQ1;
layout(location = 2) flat in vec3 inQ2;
layout(location = 3) flat in uint inAxis;
layout(location = 4) flat in vec2 inUv0;
layout(location = 5) flat in vec2 inUv1;
layout(location = 6) flat in vec2 inUv2;

layout(push_constant) uniform VolumeDraw
{
    vec4 row0;
    vec4 row1;
    vec4 row2;
    vec4 grid;
    uvec4 words;
}
draw;

const float SatEps = 1e-5;
const float HalfVox = 0.5 + SatEps;

// Barycentric coordinates of the closest point in 2D triangle (a, b, c) to the origin (Ericson, Section 5.1.5).
vec3 closestBarycentric2D(vec2 a, vec2 b, vec2 c)
{
    vec2 ab = b - a;
    vec2 ac = c - a;
    vec2 ap = -a;
    float d1 = dot(ab, ap);
    float d2 = dot(ac, ap);
    if (d1 <= 0.0 && d2 <= 0.0)
        return vec3(1.0, 0.0, 0.0);

    vec2 bp = -b;
    float d3 = dot(ab, bp);
    float d4 = dot(ac, bp);
    if (d3 >= 0.0 && d4 <= d3)
        return vec3(0.0, 1.0, 0.0);

    float vc = d1 * d4 - d3 * d2;
    if (vc <= 0.0 && d1 >= 0.0 && d3 <= 0.0)
    {
        float denom = d1 - d3;
        float v = denom > 0.0 ? d1 / denom : 0.0;
        return vec3(1.0 - v, v, 0.0);
    }

    vec2 cp = -c;
    float d5 = dot(ab, cp);
    float d6 = dot(ac, cp);
    if (d6 >= 0.0 && d5 <= d6)
        return vec3(0.0, 0.0, 1.0);

    float vb = d5 * d2 - d1 * d6;
    if (vb <= 0.0 && d2 >= 0.0 && d6 <= 0.0)
    {
        float denom = d2 - d6;
        float w = denom > 0.0 ? d2 / denom : 0.0;
        return vec3(1.0 - w, 0.0, w);
    }

    float va = d3 * d6 - d5 * d4;
    if (va <= 0.0 && (d4 - d3) >= 0.0 && (d5 - d6) >= 0.0)
    {
        float denom = (d4 - d3) + (d5 - d6);
        float w = denom > 0.0 ? (d4 - d3) / denom : 0.0;
        return vec3(0.0, 1.0 - w, w);
    }

    float denom = va + vb + vc;
    if (denom <= 0.0)
        return vec3(1.0 / 3.0);
    float inv = 1.0 / denom;
    float v = vb * inv;
    float w = vc * inv;
    return vec3(1.0 - v - w, v, w);
}

bool separated2D(vec2 e, vec2 t0, vec2 t1, vec2 t2)
{
    float r = HalfVox * (abs(e.x) + abs(e.y));
    float d0 = -e.y * t0.x + e.x * t0.y;
    float d1 = -e.y * t1.x + e.x * t1.y;
    float d2 = -e.y * t2.x + e.x * t2.y;
    return min(d0, min(d1, d2)) > r || max(d0, max(d1, d2)) < -r;
}

bool separatedCross(vec3 e, vec3 p0, vec3 p1, vec3 p2)
{
    // U x e = (0, -e.z, e.y)
    float rU = HalfVox * (abs(e.z) + abs(e.y));
    float u0 = -e.z * p0.y + e.y * p0.z;
    float u1 = -e.z * p1.y + e.y * p1.z;
    float u2 = -e.z * p2.y + e.y * p2.z;
    if (min(u0, min(u1, u2)) > rU || max(u0, max(u1, u2)) < -rU)
        return true;

    // V x e = (e.z, 0, -e.x)
    float rV = HalfVox * (abs(e.z) + abs(e.x));
    float v0 = e.z * p0.x - e.x * p0.z;
    float v1 = e.z * p1.x - e.x * p1.z;
    float v2 = e.z * p2.x - e.x * p2.z;
    return min(v0, min(v1, v2)) > rV || max(v0, max(v1, v2)) < -rV;
}

void main()
{
    int level = int(draw.words.x);
    int maxVox = sideOf(level) * 4;
    int px = int(gl_FragCoord.x);
    int py = int(gl_FragCoord.y);
    if (gl_HelperInvocation || px < 0 || py < 0 || px >= maxVox || py >= maxVox)
        return;

    int a = int(inAxis);
    int u = (a + 1) % 3;
    int v = (a + 2) % 3;
    float cu = float(px) + 0.5;
    float cv = float(py) + 0.5;

    vec2 t0 = vec2(inQ0[u] - cu, inQ0[v] - cv);
    vec2 t1 = vec2(inQ1[u] - cu, inQ1[v] - cv);
    vec2 t2 = vec2(inQ2[u] - cu, inQ2[v] - cv);

    // 2D AABB SAT axes (U and V).
    vec2 tMin = min(t0, min(t1, t2));
    vec2 tMax = max(t0, max(t1, t2));
    if (tMin.x > HalfVox || tMax.x < -HalfVox || tMin.y > HalfVox || tMax.y < -HalfVox)
        return;

    vec3 e0 = vec3(inQ1[u] - inQ0[u], inQ1[v] - inQ0[v], inQ1[a] - inQ0[a]);
    vec3 e1 = vec3(inQ2[u] - inQ1[u], inQ2[v] - inQ1[v], inQ2[a] - inQ1[a]);
    vec3 e2 = vec3(inQ0[u] - inQ2[u], inQ0[v] - inQ2[v], inQ0[a] - inQ2[a]);

    // 3 in-plane cross-edge SAT axes (A x e0, A x e1, A x e2).
    if (separated2D(e0.xy, t0, t1, t2) || separated2D(e1.xy, t0, t1, t2) || separated2D(e2.xy, t0, t1, t2))
        return;

    // Cutout alpha test: zero texture fetches for opaque materials.
    GpuMaterial m = materials[draw.words.y];
    if (m.alphaCutoff > 0.0)
    {
        vec2 s1 = t1 - t0;
        vec2 s2 = t2 - t0;
        float det = s1.x * s2.y - s1.y * s2.x;
        vec3 bary = closestBarycentric2D(t0, t1, t2);
        vec2 uv = bary.x * inUv0 + bary.y * inUv1 + bary.z * inUv2;
        vec2 duv1 = inUv1 - inUv0;
        vec2 duv2 = inUv2 - inUv0;
        vec2 duv_du = vec2(0.0);
        vec2 duv_dv = vec2(0.0);
        if (abs(det) > 1e-12)
        {
            float invDet = 1.0 / det;
            duv_du = (s2.y * duv1 - s1.y * duv2) * invDet;
            duv_dv = (-s2.x * duv1 + s1.x * duv2) * invDet;
        }
        vec4 base = m.baseColor * textureGrad(
            sampler2D(textures[nonuniformEXT(m.baseColorMap)], materialSampler), uv, duv_du, duv_dv);
        if (base.a < m.alphaCutoff)
            return;
    }

    // Triangle plane normal in (u, v, a) coordinates. Because `a` is the dominant axis of a non-degenerate triangle,
    // |n.z| >= max(|n.x|, |n.y|) > 0.
    vec3 nRaw = cross(e0, -e2);
    float nLen2 = dot(nRaw, nRaw);
    if (nLen2 <= 1e-24)
        return;
    vec3 n = nRaw * inversesqrt(nLen2);
    if (abs(n.z) <= 1e-12)
        return;

    float a0 = inQ0[a], a1 = inQ1[a], a2 = inQ2[a];
    float aMin = min(a0, min(a1, a2));
    float aMax = max(a0, max(a1, a2));
    float rPlane = HalfVox * (abs(n.x) + abs(n.y) + abs(n.z));
    float aCenter = a0 + (n.x * t0.x + n.y * t0.y) / n.z;
    float aRadius = rPlane / abs(n.z);

    float caLo = max(aMin - HalfVox, aCenter - aRadius);
    float caHi = min(aMax + HalfVox, aCenter + aRadius);
    if (!(caLo <= float(maxVox) && caHi >= 0.0 && caLo <= caHi))
        return;
    int qaLo = int(floor(clamp(caLo - 0.5, 0.0, float(maxVox - 1))));
    int qaHi = int(ceil(clamp(caHi - 0.5, 0.0, float(maxVox - 1))));

    int levelFirst = firstCellOf(level);
    for (int qa = qaLo; qa <= qaHi; ++qa)
    {
        float ca = float(qa) + 0.5;
        // 3rd AABB axis (A) and triangle plane axis.
        if (aMin - ca > HalfVox || aMax - ca < -HalfVox)
            continue;
        float p0z = a0 - ca;
        if (abs(n.x * t0.x + n.y * t0.y + n.z * p0z) > rPlane)
            continue;

        vec3 p0 = vec3(t0, p0z);
        vec3 p1 = vec3(t1, a1 - ca);
        vec3 p2 = vec3(t2, a2 - ca);
        // Remaining 6 cross-edge SAT axes (U x e_i, V x e_i).
        if (separatedCross(e0, p0, p1, p2) || separatedCross(e1, p0, p1, p2) || separatedCross(e2, p0, p1, p2))
            continue;

        ivec3 vox;
        vox[a] = qa;
        vox[u] = px;
        vox[v] = py;
        ivec3 cell = vox >> 2;
        ivec3 q = vox & 3;
        uint bit = uint(q.x + 4 * q.y + 16 * q.z);
        int base = (levelFirst + cellIndex(level, cell)) * 2;
        atomicOr(volume.occupancy[base + int(bit >> 5)], 1u << (bit & 31u));
    }
}
