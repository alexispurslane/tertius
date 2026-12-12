// The setup of ResolveSharedReflectionTests: every block of a group of 2 x 2 blocks holds one reflection ray along the
// mirror direction of the group's first pixel, with a light of BlockLight and a hit 1 km away, recorded with that
// pixel's density times RecordedDensityScale. The hit lies so far that every pixel of the group sees it along the ray's
// direction (borrowedRayWeight). A pixel's sample is the ratio estimate of the rays that fit it (#284), so where its
// four nearest blocks lie in its group, it takes that one ray four times. The includer defines OwnRays and
// RecordedDensityScale, and may define BlockLight, 1 by default. With OwnRays, every pixel also traces the same
// direction as its own ray, with a light of 1, recorded with the pixel's own density.
#include "screen_trace.glsl"

// The hit distance of every ray, in m.
const float HitDistance = 1000.0;

#ifndef BlockLight
#define BlockLight 1.0
#endif

layout(local_size_x = 8, local_size_y = 8) in;

RayRecord sharedReflection(vec3 direction, float density, float light)
{
#ifdef TERTIUS_PRECISE_SPECULAR_HISTORY
    return recordOf(TracedRay(direction, density, density, 0.0, 0.0, vec3(light), HitDistance, true, NoLightAge, false));
#else
    return recordOf(TracedRay(direction, density, density, 0.0, 0.0, vec3(light), HitDistance, true));
#endif
}

void main()
{
    ivec2 pixel = ivec2(gl_GlobalInvocationID.xy);
    if (any(greaterThanEqual(vec2(pixel), frame.viewport.xy)))
        return;
    ivec2 first = 4 * (pixel / 4);
    if (!tracedSurface(pixel) || !tracedSurface(first))
    {
        imageStore(rayPlan, pixel, uvec4(0u));
        return;
    }
    TracingPixel c = tracingPixelAt(first);
    vec3 direction = directionOfCode(directionCodeOf(reflect(-c.V, c.normal)));
    if (all(equal(pixel, 2 * (pixel / 2))))
    {
        RayRecord record = sharedReflection(direction, reflectionDensity(c, direction) * RecordedDensityScale, BlockLight);
        imageStore(blockLight, pixel / 2, record.light);
        imageStore(blockRay, pixel / 2, record.ray);
    }
#if OwnRays
    RayRecord record = sharedReflection(direction, reflectionDensity(tracingPixelAt(pixel), direction), 1.0);
    imageStore(ownLight, pixel, record.light);
    imageStore(ownRay, pixel, record.ray);
    imageStore(rayPlan, pixel, uvec4(PlanOwnReflection));
#else
    imageStore(rayPlan, pixel, uvec4(0u));
#endif
}
