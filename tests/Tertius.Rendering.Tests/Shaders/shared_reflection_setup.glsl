// The setup of ResolveSharedReflectionTests: every block of a group of 2 x 2 blocks holds one reflection ray along the
// mirror direction of the group's first pixel, with a light of 1 and a hit 1 m away, recorded with that pixel's density
// times RecordedDensityScale, and its guide holds the guided density and GuideShare. A pixel's sample is the mean of the
// rays that fit it (#255), so where its four nearest blocks lie in its group, the sample is that one ray's light as the
// pixel weighs it. The includer defines OwnRays and RecordedDensityScale, and may define GuideShare, the guided share at
// which the ray was drawn, 0 by default. The ray's guided density is GuidedDensityScale times the group's first pixel's
// lobe density. With OwnRays, every pixel also traces the ray as its own, recorded with the pixel's own mixture density
// at GuideShare.
#include "screen_trace.glsl"

#ifndef GuideShare
#define GuideShare 0.0
#endif
const float GuidedDensityScale = 3.0;

layout(local_size_x = 8, local_size_y = 8) in;

RayRecord sharedReflection(vec3 direction, float density)
{
#ifdef TERTIUS_PRECISE_SPECULAR_HISTORY
    return recordOf(TracedRay(direction, density, density, 0.0, 0.0, vec3(1.0), 1.0, true, NoLightAge, false));
#else
    return recordOf(TracedRay(direction, density, density, 0.0, 0.0, vec3(1.0), 1.0, true));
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
    float guided = GuidedDensityScale * reflectionDensity(c, direction);
    if (all(equal(pixel, 2 * (pixel / 2))))
    {
        RayRecord record = sharedReflection(direction, reflectionDensity(c, direction) * RecordedDensityScale);
        imageStore(blockLight, pixel / 2, record.light);
        imageStore(blockRay, pixel / 2, record.ray);
        imageStore(blockGuide, pixel / 2, vec4(guided, 0.0, 0.0, GuideShare));
    }
#if OwnRays
    float own = reflectionDensity(tracingPixelAt(pixel), direction);
    RayRecord record = sharedReflection(direction, mixtureDensity(GuideShare, own, guided));
    imageStore(ownLight, pixel, record.light);
    imageStore(ownRay, pixel, record.ray);
    imageStore(rayPlan, pixel, uvec4(PlanOwnReflection));
#else
    imageStore(rayPlan, pixel, uvec4(0u));
#endif
}
