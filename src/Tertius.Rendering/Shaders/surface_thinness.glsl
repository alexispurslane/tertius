// Screen-space surface continuity and thin-surface detection (#413): shared by temporal.glsl, direct shading, and
// bloom's source history so every pass agrees on what constitutes one continuous surface and a thin feature.
#ifndef TERTIUS_SURFACE_THINNESS_GLSL
#define TERTIUS_SURFACE_THINNESS_GLSL

#extension GL_EXT_samplerless_texture_functions : require
#include "octahedral.glsl"
#include "screen.glsl"

// The bounds of sameSurface in temporal.glsl: a depth within 10 % and normals within 25 degrees.
const float SameDepthShare = 0.1;
const float SameNormalCosine = 0.906307787;

bool sameSurfaceNormals(vec4 normQ, vec3 shade0, vec3 geo0)
{
    vec3 shadeQ = octDecode(normQ.rg);
    vec3 geoQ = octDecode(normQ.ba);
    return dot(geoQ, geo0) >= SameNormalCosine || dot(shadeQ, shade0) >= SameNormalCosine;
}

// Whether `neighbour` lies on the same continuous opaque surface as `(P0, d0, shade0, geo0)` in view space. Checking
// 3D point-to-plane distance keeps wide grazing surfaces continuous even where perspective changes raw depth by more
// than 10 % per pixel, including on their boundary rows. Coordinates past the active rectangle count as continuing the
// surface so edges of wide surfaces at the viewport border are not misclassified as thin.
bool sameContinuousSurface(
    texture2D distTex,
    texture2D normTex,
    ivec2 neighbour,
    ivec2 lastTexel,
    vec3 P0,
    float d0,
    vec3 shade0,
    vec3 geo0
)
{
    if (any(lessThan(neighbour, ivec2(0))) || any(greaterThan(neighbour, lastTexel)))
        return true;
    float dq = texelFetch(distTex, neighbour, 0).r;
    if (dq <= 0.0)
        return false;
    if (!sameSurfaceNormals(texelFetch(normTex, neighbour, 0), shade0, geo0))
        return false;
    vec3 Pq = normalize(viewRayThrough(vec2(neighbour) + 0.5)) * dq;
    vec3 delta = Pq - P0;
    return abs(dot(delta, geo0)) <= 2.0 * d0 * frame.params.z + 0.05 * length(delta);
}

// Whether `texel` fails to belong to any run of three consecutive same-surface texels along `step`.
bool thinAlongAxis(
    texture2D distTex,
    texture2D normTex,
    ivec2 texel,
    ivec2 step,
    ivec2 lastTexel,
    vec3 P0,
    float d0,
    vec3 shade0,
    vec3 geo0
)
{
    bool prev = sameContinuousSurface(distTex, normTex, texel - step, lastTexel, P0, d0, shade0, geo0);
    bool next = sameContinuousSurface(distTex, normTex, texel + step, lastTexel, P0, d0, shade0, geo0);
    if (prev && next)
        return false;
    if (prev && sameContinuousSurface(distTex, normTex, texel - 2 * step, lastTexel, P0, d0, shade0, geo0))
        return false;
    if (next && sameContinuousSurface(distTex, normTex, texel + 2 * step, lastTexel, P0, d0, shade0, geo0))
        return false;
    return true;
}

// Whether an opaque surface at `texel` is at most two render pixels thick along at least one screen axis.
bool thinSurfaceAt(
    texture2D distTex,
    texture2D normTex,
    ivec2 texel,
    ivec2 lastTexel,
    vec3 P0,
    float d0,
    vec3 shade0,
    vec3 geo0
)
{
    return thinAlongAxis(distTex, normTex, texel, ivec2(1, 0), lastTexel, P0, d0, shade0, geo0)
        || thinAlongAxis(distTex, normTex, texel, ivec2(0, 1), lastTexel, P0, d0, shade0, geo0);
}

#endif
