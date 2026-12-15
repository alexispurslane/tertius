// Screen-space surface continuity and thin-surface detection (#413): shared by temporal.glsl, direct shading, and
// bloom's source history so every pass agrees on what constitutes one continuous surface and a thin feature.
#ifndef TERTIUS_SURFACE_THINNESS_GLSL
#define TERTIUS_SURFACE_THINNESS_GLSL

#extension GL_EXT_samplerless_texture_functions : require
#include "octahedral.glsl"

// The bounds of sameSurface: a depth within 10 % and normals within 25 degrees.
const float SameDepthShare = 0.1;
const float SameNormalCosine = 0.906307787;

// Second-difference tolerance of reciprocal distance (1/d) along a flat grazing plane, as a share of 1/d0.
// In perspective projection, 1/z is linear on any flat plane regardless of grazing angle.
const float PlaneCurvatureShare = 0.05;

bool sameSurfaceNormals(vec4 normQ, vec3 shade0, vec3 geo0)
{
    vec3 shadeQ = octDecode(normQ.rg);
    vec3 geoQ = octDecode(normQ.ba);
    return dot(geoQ, geo0) >= SameNormalCosine || dot(shadeQ, shade0) >= SameNormalCosine;
}

// Whether `neighbour` lies on the same opaque surface as `(d0, shade0, geo0)`. Coordinates past the active rectangle
// count as continuing the surface so edges of wide surfaces at the viewport border are not misclassified as thin.
bool sameSurfaceTexel(
    texture2D distTex,
    texture2D normTex,
    ivec2 neighbour,
    ivec2 lastTexel,
    float d0,
    vec3 shade0,
    vec3 geo0
)
{
    if (any(lessThan(neighbour, ivec2(0))) || any(greaterThan(neighbour, lastTexel)))
        return true;
    float dq = texelFetch(distTex, neighbour, 0).r;
    if (dq <= 0.0 || abs(dq - d0) > SameDepthShare * max(d0, dq))
        return false;
    return sameSurfaceNormals(texelFetch(normTex, neighbour, 0), shade0, geo0);
}

// Whether `texel` and its two immediate neighbours along `step` lie on one continuous grazing flat plane, even where
// grazing perspective changes raw depth by more than SameDepthShare per pixel.
bool continuesGrazingPlane(
    texture2D distTex,
    texture2D normTex,
    ivec2 texel,
    ivec2 step,
    ivec2 lastTexel,
    float d0,
    vec3 shade0,
    vec3 geo0
)
{
    ivec2 a = texel - step;
    ivec2 b = texel + step;
    if (any(lessThan(a, ivec2(0))) || any(greaterThan(a, lastTexel))
        || any(lessThan(b, ivec2(0))) || any(greaterThan(b, lastTexel)))
        return false;
    float da = texelFetch(distTex, a, 0).r;
    float db = texelFetch(distTex, b, 0).r;
    if (da <= 0.0 || db <= 0.0)
        return false;
    if (!sameSurfaceNormals(texelFetch(normTex, a, 0), shade0, geo0)
        || !sameSurfaceNormals(texelFetch(normTex, b, 0), shade0, geo0))
        return false;
    float u0 = 1.0 / d0;
    return abs(1.0 / da + 1.0 / db - 2.0 * u0) <= PlaneCurvatureShare * u0;
}

// Whether `texel` fails to belong to any run of three consecutive same-surface texels along `step`.
bool thinAlongAxis(
    texture2D distTex,
    texture2D normTex,
    ivec2 texel,
    ivec2 step,
    ivec2 lastTexel,
    float d0,
    vec3 shade0,
    vec3 geo0
)
{
    if (continuesGrazingPlane(distTex, normTex, texel, step, lastTexel, d0, shade0, geo0))
        return false;
    bool prev = sameSurfaceTexel(distTex, normTex, texel - step, lastTexel, d0, shade0, geo0);
    bool next = sameSurfaceTexel(distTex, normTex, texel + step, lastTexel, d0, shade0, geo0);
    if (prev && next)
        return false;
    if (prev && sameSurfaceTexel(distTex, normTex, texel - 2 * step, lastTexel, d0, shade0, geo0))
        return false;
    if (next && sameSurfaceTexel(distTex, normTex, texel + 2 * step, lastTexel, d0, shade0, geo0))
        return false;
    return true;
}

// Whether an opaque surface at `texel` is at most two render pixels thick along at least one screen axis.
bool thinSurfaceAt(
    texture2D distTex,
    texture2D normTex,
    ivec2 texel,
    ivec2 lastTexel,
    float d0,
    vec3 shade0,
    vec3 geo0
)
{
    return thinAlongAxis(distTex, normTex, texel, ivec2(1, 0), lastTexel, d0, shade0, geo0)
        || thinAlongAxis(distTex, normTex, texel, ivec2(0, 1), lastTexel, d0, shade0, geo0);
}

#endif
