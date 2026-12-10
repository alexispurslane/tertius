// RESEARCH #197, design A, never for merge: THE WALK THROUGH THE EYE'S MAP, which gives the light along a line from any
// place. The pixels past the light volume's reach use it (far_place.glsl), and so do the surfaces of the far store itself
// (face_light.glsl). environment.glsl, which declares environmentSampler, comes first.
#ifndef TERTIUS_FAR_WALK_GLSL
#define TERTIUS_FAR_WALK_GLSL
#include "research_197.glsl"

// The copy of the far store with mips: the eye-independent light with the eye's surroundings of every surface, also inside the
// box, and in alpha the inverse of the surface's distance from the eye in 1/m, 0 for the sky.
layout(set = 0, binding = 21) uniform textureCubeArray farPlaceLight;

// The last level of the far store's mips that the read takes: 4 texels a side, 22.5 degrees each.
const float FarLastLevel = 5.0;

// The level of the far store whose texels are `width` radians wide: level 0 has 128 texels over a quarter turn.
float farLevelOf(float width)
{
    // P2 5 to 10, a diagnostic: the last level that a read may take is P2 - 5.
    return clamp(log2(max(width, 1e-4) * (128.0 / 1.5708)), 0.0, researchP2 >= 5.0 ? researchP2 - 5.0 : FarLastLevel);
}

vec4 farTexel(vec3 direction, float level)
{
    return textureLod(samplerCubeArray(farPlaceLight, environmentSampler), vec4(direction, 0.0), level);
}

// The light of the copy's cube `cube`: 0 with the surroundings of each surface, 1 the direct light and the glow alone.
vec3 farLightOf(int cube, vec3 direction, float level)
{
    return textureLod(samplerCubeArray(farPlaceLight, environmentSampler), vec4(direction, float(cube)), level).rgb;
}

// The light that arrives at `p` (from the eye, in meters) from the unit direction `w`, from surfaces at least `from` meters
// along it. The walk takes steps that grow, and asks at each how far the point lies behind the surface that the eye sees
// in its direction. The cone is covered over a range of that depth as wide as the cone (`coneWidth` radians) there, so the light changes
// smoothly with the place. The eye does not see what stands behind its first surface, so that surface stands for
// everything behind it. No line reaches the sky through a surface that the eye sees, and light behind it is lost.
vec3 farAlong(vec3 p, vec3 w, float from, float coneWidth, int cube)
{
    const int Steps = 10;
    const float Growth = 1.7;
    float step = max(0.35, 0.02 * length(p));
    float t = from;
    float open = 1.0;
    vec3 sum = vec3(0.0);
    for (int i = 0; i < Steps && open > 0.02; ++i)
    {
        t += step;
        step *= Growth;
        vec3 x = p + t * w;
        float r = length(x);
        float width = min(coneWidth * t / r, 1.5);
        vec4 surface = farTexel(x, farLevelOf(width));
        float covered = open * smoothstep(0.02, 0.02 + 0.5 * width, r * surface.a - 1.0);
        if (covered > 0.0)
            sum += covered * (cube == 0 ? surface.rgb : farLightOf(cube, x, farLevelOf(width)));
        open -= covered;
    }
    // P2 3 keeps the surfaces that the walk meets alone, 4 the light past the walk's end alone.
    if (researchP2 == 3.0)
        return sum;
    if (researchP2 == 4.0)
        return open * farLightOf(cube, w, researchP2 >= 5.0 ? researchP2 - 5.0 : FarLastLevel);
    return sum + open * farLightOf(cube, w, researchP2 >= 5.0 ? researchP2 - 5.0 : FarLastLevel);
}

// The diffuse light of the copy's cube `cube` at the place p on a surface with the unit normal n, from six cones of 60 degrees over its hemisphere:
// one along n at the weight 1/4 and five around it at 3/20 each, which add up to the cosine's integral over pi.
vec3 farAround(vec3 p, vec3 n, int cube)
{
    vec3 q = p + max(0.1, 0.01 * length(p)) * n;
    vec3 t = normalize(abs(n.y) < 0.9 ? cross(n, vec3(0.0, 1.0, 0.0)) : cross(n, vec3(1.0, 0.0, 0.0)));
    vec3 b = cross(n, t);
    vec3 sum = 0.25 * farAlong(q, n, 0.0, 1.05, cube);
    for (int i = 0; i < 5; ++i)
    {
        float a = 1.2566 * float(i);
        sum += 0.15 * farAlong(q, 0.5 * n + 0.866 * (cos(a) * t + sin(a) * b), 0.0, 1.05, cube);
    }
    return sum;
}

#endif
