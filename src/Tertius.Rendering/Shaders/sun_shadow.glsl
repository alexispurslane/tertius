// The ray shadows of the cascaded lights in the main view (#325, SunShadowPass.cs): what the trace and the filter share.
// A cascaded light is a far light with a cascade set. Its set's index names its layer in both images.
//
// The trace (sun_shadow_trace.comp) sends one ray per render pixel and cascaded light toward the center of the light's
// disc and keeps the distance to the first caster that it finds. The filter (sun_shadow_filter.comp) turns that hard
// result into the share of the light's disc that the surface sees: the mean of the hard result over a disc on the
// receiver's plane whose radius is the penumbra's half width, tan α times the blocker's distance, for a light of
// angular radius α. For one straight edge that mean is the visible share of a disc light, so the edge is sharp where
// the caster touches the receiver and softens with the gap between them, as physics makes it.
#ifndef TERTIUS_SUN_SHADOW_GLSL
#define TERTIUS_SUN_SHADOW_GLSL

// Each pixel's hard result per cascaded light: -1 where the pixel holds no lit surface, 0 where the ray reaches the
// light, else the distance in m from the surface to the first caster that the ray finds (casterDistanceIn in
// shadow_rays.glsl).
layout(set = 3, binding = 0, r16f) uniform image2DArray sunShadowHits;
// The filtered share of each cascaded light at each pixel, from 0 to 1, which the direct pass reads as sunShadowScreen.
layout(set = 3, binding = 1, r8) uniform writeonly image2DArray sunShadowShares;
// What each workgroup's tile of 8 × 8 pixels holds per cascaded light, which the trace writes: TileLit where one of its
// surfaces reaches the light, TileShadowed where a caster hides it from one. The filter reads the tiles around its own.
layout(set = 3, binding = 2, r32ui) uniform uimage2DArray sunShadowTiles;
const uint TileLit = 1u;
const uint TileShadowed = 2u;
// RendererOptions.MaxCascadedLights: the most layers of each image.
const int MaxSunShadowLayers = 4;

layout(local_size_x = 8, local_size_y = 8, local_size_z = 1) in;

// The camera-relative position of the surface at `pixel`, `distanceToEye` m from the eye, as materialAt builds it.
vec3 sunShadowPosition(ivec2 pixel, float distanceToEye)
{
    return normalize(viewRayThrough(vec2(pixel) + 0.5)) * distanceToEye;
}

// Whether `pixel` holds a surface that takes direct light: not the sky, not an impostor (direct.frag).
bool sunShadowSurface(ivec2 pixel, float distanceToEye)
{
    return distanceToEye > 0.0 && texelFetch(gbufferBaseColor, pixel, 0).a != 0.0;
}

#endif
