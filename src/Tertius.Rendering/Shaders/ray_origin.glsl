// The start of every ray from a surface (#340): the surface point off its geometric surface by originOffsetAt. The rays
// of the ray scene (ray_hit.glsl), the probes' and the cache's rays, the screen tracer's reflection rays
// (TracingPixel.origin in screen_trace.glsl) and the ray shadows of the cascaded lights (shadow_rays.glsl, #325) all
// start so. The resolve rebuilds a borrowed reflection ray's hit from the same origin, so the rebuilt hit lies where the
// ray hit.
#ifndef TERTIUS_RAY_ORIGIN_GLSL
#define TERTIUS_RAY_ORIGIN_GLSL

// The offset of every secondary ray's origin from its surface: a fixed part, in m, and a part that grows with the
// distance from the eye, in m per m. A shadow ray also stops this offset short of its light (shadowRay in ray_hit.glsl).
const float RayOriginOffset = 0.01;
const float RayOriginOffsetPerMeter = 0.001;

// How far a ray's origin lies off the surface at the camera-relative `position`, in m.
float originOffsetAt(vec3 position)
{
    return RayOriginOffset + RayOriginOffsetPerMeter * length(position);
}

#endif
