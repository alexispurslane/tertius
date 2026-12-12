// The setup of ResolveSharedReflectionTests' test of the rays that fit a pixel (#255): every block holds one traced
// reflection ray from its chosen pixel, along the floor's mirror direction of that pixel's view ray, with a hit 1 m away.
// The ray's light is 1 where the chosen pixel lies on the floor, and WallLight where it lies on the wall. No pixel has a
// ray of its own. A floor pixel's sample must not take the ray of a block whose chosen pixel lies on the wall, because
// that pixel does not fit it, so the floor's samples do not depend on WallLight. The includer defines WallLight.
#include "screen_trace.glsl"

layout(local_size_x = 8, local_size_y = 8) in;

void main()
{
    ivec2 pixel = ivec2(gl_GlobalInvocationID.xy);
    if (any(greaterThanEqual(vec2(pixel), frame.viewport.xy)))
        return;
    imageStore(rayPlan, pixel, uvec4(0u));
    ivec2 chosen;
    TracingPixel c;
    if (any(notEqual(pixel, 2 * (pixel / 2))) || !chosenPixelOf(pixel / 2, chosen, c))
        return;
    vec3 direction = directionOfCode(directionCodeOf(reflect(-c.V, vec3(0.0, 1.0, 0.0))));
    float density = reflectionDensity(c, direction);
    vec3 light = vec3(c.s.geometricNormal.y > 0.5 ? 1.0 : WallLight);
#ifdef TERTIUS_PRECISE_SPECULAR_HISTORY
    RayRecord record = recordOf(TracedRay(direction, density, density, 0.0, 0.0, light, 1.0, true, NoLightAge, false));
#else
    RayRecord record = recordOf(TracedRay(direction, density, density, 0.0, 0.0, light, 1.0, true));
#endif
    imageStore(blockLight, pixel / 2, record.light);
    imageStore(blockRay, pixel / 2, record.ray);
    imageStore(blockGuide, pixel / 2, vec4(0.0));
}
