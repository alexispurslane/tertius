#version 460
#extension GL_GOOGLE_include_directive : require
#extension GL_EXT_buffer_reference : require
#extension GL_EXT_buffer_reference_uvec2 : require
#include "volume_layout.glsl"

layout(location = 0) flat out vec3 outQ0;
layout(location = 1) flat out vec3 outQ1;
layout(location = 2) flat out vec3 outQ2;
layout(location = 3) flat out uint outAxis;
layout(location = 4) flat out vec3 outPlane;
layout(location = 5) flat out vec2 outAMinMax;
layout(location = 6) flat out vec2 outUv0;
layout(location = 7) flat out vec2 outUv1;
layout(location = 8) flat out vec2 outUv2;
layout(location = 9) flat out ivec3 outFineLo;

layout(buffer_reference, std430, buffer_reference_align = 4) readonly buffer MeshIndices { uint indices[]; };
layout(buffer_reference, std430, buffer_reference_align = 4) readonly buffer MeshWords { uint words[]; };

const uint VertexWords = 13u;
const uint DrawMirrored = 1u;
const uint DrawCutout = 4u;
const float SatEps = 1e-5;
const float HalfVox = 0.5 + SatEps;
const float QuadGuard = 1e-3;

layout(push_constant) uniform VolumeDraw
{
    vec4 row0;
    vec4 row1;
    vec4 row2;
    vec4 grid;
    uvec4 words;
    uvec2 indices;
    uvec2 vertices;
    vec4 finerGrid;
}
draw;

uint vertexWord(uint slot) { return MeshIndices(draw.indices).indices[slot] * VertexWords; }

vec4 positionAt(uint v)
{
    MeshWords mesh = MeshWords(draw.vertices);
    return vec4(uintBitsToFloat(uvec3(mesh.words[v], mesh.words[v + 1u], mesh.words[v + 2u])), 1.0);
}

vec2 uvAt(uint v)
{
    MeshWords mesh = MeshWords(draw.vertices);
    return uintBitsToFloat(uvec2(mesh.words[v + 10u], mesh.words[v + 11u]));
}

void main()
{
    uint vert = uint(gl_VertexIndex);
    uint tri = vert / 6u;
    uint cornerIdx = vert % 6u;
    // Two triangles covering quad corners (0, 1, 2) and (0, 2, 3).
    uint quadCorner = cornerIdx < 3u ? cornerIdx : (cornerIdx == 3u ? 0u : cornerIdx - 2u);

    uint first = tri * 3u;
    uint w0 = vertexWord(first);
    uint w1 = vertexWord(first + 1u);
    uint w2 = vertexWord(first + 2u);
    vec4 p0 = positionAt(w0);
    vec4 p1 = positionAt(w1);
    vec4 p2 = positionAt(w2);

    precise vec3 v0 = vec3(dot(draw.row0, p0), dot(draw.row1, p0), dot(draw.row2, p0));
    precise vec3 v1 = vec3(dot(draw.row0, p1), dot(draw.row1, p1), dot(draw.row2, p1));
    precise vec3 v2 = vec3(dot(draw.row0, p2), dot(draw.row1, p2), dot(draw.row2, p2));

    precise vec3 rawFace = cross(v1 - v0, v2 - v0);
    float rawLen2 = dot(rawFace, rawFace);
    if (rawLen2 <= 1e-24)
    {
        gl_Position = vec4(2.0, 2.0, 2.0, 1.0);
        return;
    }

    vec3 outward = rawFace * inversesqrt(rawLen2);
    if ((draw.words.w & DrawMirrored) != 0u)
        outward = -outward;

    float h = 0.25 * draw.grid.w;
    vec3 shift = CaptureInset * outward - draw.grid.xyz;
    vec3 q0 = (v0 + shift) / h;
    vec3 q1 = (v1 + shift) / h;
    vec3 q2 = (v2 + shift) / h;

    int level = int(draw.words.x);
    float maxVox = float(sideOf(level) * 4);
    vec3 qMin = min(q0, min(q1, q2));
    vec3 qMax = max(q0, max(q1, q2));
    if (any(lessThan(qMax, vec3(-SatEps))) || any(greaterThan(qMin, vec3(maxVox + SatEps))))
    {
        gl_Position = vec4(2.0, 2.0, 2.0, 1.0);
        return;
    }

    // On coarser levels whose finer grid is sub-voxel-aligned, volume_restrict.comp OR-downsamples every voxel in
    // [fineLo, fineHi), so triangles wholly inside the finer grid can be culled here and `outFineLo` forwarded once.
    ivec3 fineLoInt = ivec3(-1);
    if (level > 0)
    {
        vec4 finer = draw.finerGrid;
        vec3 rel = (finer.xyz - draw.grid.xyz) / finer.w;
        vec3 rounded = round(rel);
        if (all(lessThan(abs(rel - rounded), vec3(1e-3))) && all(greaterThanEqual(rounded, vec3(0.0))))
        {
            fineLoInt = 2 * ivec3(rounded);
            vec3 fineLo = vec3(fineLoInt);
            vec3 fineHi = fineLo + float(2 * sideOf(level - 1));
            if (all(greaterThan(qMin, fineLo + SatEps)) && all(lessThan(qMax, fineHi - SatEps)))
            {
                gl_Position = vec4(2.0, 2.0, 2.0, 1.0);
                return;
            }
        }
    }

    precise vec3 face = abs(rawFace);
    uint domAxis = face.x >= max(face.y, face.z) ? 0u : face.y >= face.z ? 1u : 2u;
    int a = int(domAxis);
    int u = int((domAxis + 1u) % 3u);
    int v = int((domAxis + 2u) % 3u);

    vec3 n = vec3(outward[u], outward[v], outward[a]);
    if (abs(n.z) <= 1e-12)
    {
        gl_Position = vec4(2.0, 2.0, 2.0, 1.0);
        return;
    }
    float rPlane = HalfVox * (abs(n.x) + abs(n.y) + abs(n.z));
    outPlane = vec3(n.x / n.z, n.y / n.z, rPlane / abs(n.z));
    outAMinMax = vec2(qMin[a], qMax[a]);

    vec2 t0 = vec2(q0[u], q0[v]);
    vec2 t1 = vec2(q1[u], q1[v]);
    vec2 t2 = vec2(q2[u], q2[v]);

    // Candidate (a): clamped 2D AABB expanded by 0.5 + QuadGuard so every touched sub-voxel center lies inside.
    vec2 aabbMin = max(vec2(0.0), min(t0, min(t1, t2)) - (0.5 + QuadGuard));
    vec2 aabbMax = min(vec2(maxVox), max(t0, max(t1, t2)) + (0.5 + QuadGuard));
    float aabbArea = (aabbMax.x - aabbMin.x) * (aabbMax.y - aabbMin.y);

    // Candidate (b): longest-edge 2D OBB expanded by the sub-voxel square's support radius along X and Y.
    vec2 e0 = t1 - t0;
    vec2 e1 = t2 - t1;
    vec2 e2 = t0 - t2;
    float l0 = dot(e0, e0), l1 = dot(e1, e1), l2 = dot(e2, e2);
    vec2 longest = l0 >= max(l1, l2) ? e0 : (l1 >= l2 ? e1 : e2);
    float longestLen2 = max(l0, max(l1, l2));

    vec2 pos2D;
    if (longestLen2 > 1e-12)
    {
        vec2 X = longest * inversesqrt(longestLen2);
        vec2 Y = vec2(-X.y, X.x);
        float x0 = dot(t0, X), x1 = dot(t1, X), x2 = dot(t2, X);
        float y0 = dot(t0, Y), y1 = dot(t1, Y), y2 = dot(t2, Y);
        float padX = 0.5 * (abs(X.x) + abs(X.y)) + QuadGuard;
        float padY = 0.5 * (abs(Y.x) + abs(Y.y)) + QuadGuard;
        float xMin = min(x0, min(x1, x2)) - padX;
        float xMax = max(x0, max(x1, x2)) + padX;
        float yMin = min(y0, min(y1, y2)) - padY;
        float yMax = max(y0, max(y1, y2)) + padY;
        float obbArea = (xMax - xMin) * (yMax - yMin);
        if (obbArea < aabbArea)
        {
            float cx = (quadCorner == 1u || quadCorner == 2u) ? xMax : xMin;
            float cy = (quadCorner >= 2u) ? yMax : yMin;
            pos2D = X * cx + Y * cy;
        }
        else
        {
            pos2D = vec2(
                (quadCorner == 1u || quadCorner == 2u) ? aabbMax.x : aabbMin.x,
                (quadCorner >= 2u) ? aabbMax.y : aabbMin.y
            );
        }
    }
    else
    {
        pos2D = vec2(
            (quadCorner == 1u || quadCorner == 2u) ? aabbMax.x : aabbMin.x,
            (quadCorner >= 2u) ? aabbMax.y : aabbMin.y
        );
    }

    outQ0 = q0;
    outQ1 = q1;
    outQ2 = q2;
    outAxis = domAxis;
    outFineLo = fineLoInt;
    if ((draw.words.w & DrawCutout) != 0u)
    {
        outUv0 = uvAt(w0);
        outUv1 = uvAt(w1);
        outUv2 = uvAt(w2);
    }
    else
    {
        outUv0 = vec2(0.0);
        outUv1 = vec2(0.0);
        outUv2 = vec2(0.0);
    }

    vec2 ndc = (pos2D / float(MaxSide * 4)) * 2.0 - 1.0;
    gl_Position = vec4(ndc, 0.5, 1.0);
}
