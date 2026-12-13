// The setup of ResolveSharedReflectionTests: every block of a group of 2 x 2 blocks holds one reflection ray along the
// mirror direction of the group's first pixel, with a light of BlockLight and a hit 1 km away, recorded with that
// pixel's density times RecordedDensityScale. The hit lies so far that every pixel of the group sees it along the ray's
// direction (borrowedRayWeight). A pixel's sample is the ratio estimate of the rays that fit it (#284), so where its
// four nearest blocks lie in its group, it takes that one ray four times. It also takes the rays of the blocks in its
// core's footprint (#281), which can lie in other groups and across the floor's far edge. So every block with a pixel
// on the floor holds a ray: where its group's first pixel lies off the floor, the ray runs along the mirror direction of
// the block's first pixel on the floor. A block without a ray would count as a ray of no light. The includer defines
// OwnRays and RecordedDensityScale, and may define BlockLight, 1 by default. With OwnRays, every pixel also traces the
// same direction as its own ray, with a light of 1, recorded with the pixel's own density. With BlockTurn, every block's
// ray turns by BlockTurn radians from that direction toward the floor's normal, recorded with the density of the
// unturned direction.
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
    return recordOf(TracedRay(direction, density, vec3(light), HitDistance, true, NoLightAge, false));
#else
    return recordOf(TracedRay(direction, density, vec3(light), HitDistance, true));
#endif
}

// The pixel whose mirror direction the rays of `pixel`'s block and group run along: the group's first pixel where it
// lies on the floor, or else the block's first pixel on the floor, or (−1, −1) where the block has none.
ivec2 sourceOf(ivec2 pixel)
{
    ivec2 first = 4 * (pixel / 4);
    if (tracedSurface(first))
        return first;
    ivec2 source = ivec2(-1);
    for (int k = 3; k >= 0; k--)
    {
        ivec2 q = 2 * (pixel / 2) + ivec2(k & 1, k >> 1);
        if (all(lessThan(vec2(q), frame.viewport.xy)) && tracedSurface(q))
            source = q;
    }
    return source;
}

void main()
{
    ivec2 pixel = ivec2(gl_GlobalInvocationID.xy);
    if (any(greaterThanEqual(vec2(pixel), frame.viewport.xy)))
        return;
    ivec2 source = sourceOf(pixel);
    if (source.x < 0)
    {
        imageStore(rayPlan, pixel, uvec4(0u));
        return;
    }
    TracingPixel c = tracingPixelAt(source);
    vec3 mirror = reflect(-c.V, c.normal);
    vec3 direction = directionOfCode(directionCodeOf(mirror));
    if (all(equal(pixel, 2 * (pixel / 2))))
    {
        float density = reflectionDensity(c, direction) * RecordedDensityScale;
        vec3 blockDirection = direction;
#ifdef BlockTurn
        // Turned in the plane of incidence toward the normal n: mirror cos t + u sin t, with u the unit part of n
        // across the mirror direction.
        vec3 towardNormal = normalize(c.normal - mirror * dot(mirror, c.normal));
        blockDirection = directionOfCode(directionCodeOf(cos(BlockTurn) * mirror + sin(BlockTurn) * towardNormal));
#endif
        RayRecord record = sharedReflection(blockDirection, density, BlockLight);
        imageStore(blockLight, pixel / 2, record.light);
        imageStore(blockRay, pixel / 2, record.ray);
    }
    if (!tracedSurface(pixel))
    {
        imageStore(rayPlan, pixel, uvec4(0u));
        return;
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
