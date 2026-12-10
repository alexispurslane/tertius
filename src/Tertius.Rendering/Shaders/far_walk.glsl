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

// THE CEILING, a diagnostic at P0 3: what the read by place gives at its best, at any cost. Thin lines replace the cones, and
// each line reads level 0 of the copy at every texel that it passes, so no read mixes two surfaces.

// The direction through the center of the level 0 texel that holds `x`.
vec3 farTexelCenter(vec3 x)
{
    const float Side = 128.0;
    vec3 a = abs(x);
    float m = max(a.x, max(a.y, a.z));
    vec3 q = x / m;
    vec3 snapped = (floor((q * 0.5 + 0.5) * Side) + 0.5) / Side * 2.0 - 1.0;
    return vec3(a.x == m ? q.x : snapped.x, a.x != m && a.y == m ? q.y : snapped.y, a.x != m && a.y != m ? q.z : snapped.z);
}

// The inverse distance in 1/m of the eye's first surface in the direction `x`. The four texels around it blend when they can
// lie on one surface, because the inverse distance of a plane is close to linear over a face. Else the nearest one counts.
float farThinSurface(vec3 x)
{
    vec4 four = textureGather(samplerCubeArray(farPlaceLight, environmentSampler), vec4(x, 0.0), 3);
    float low = min(min(four.x, four.y), min(four.z, four.w)), high = max(max(four.x, four.y), max(four.z, four.w));
    return farTexel(high <= 1.3 * low ? x : farTexelCenter(x), 0.0).a;
}

// The light that arrives at `p` along the thin line toward the unit direction `w`. The walk turns the eye's direction from p
// toward w, one texel at a time. At the angle `turn` from p, the line's inverse distance is sin(whole - turn) / (|p| sin(whole)).
// The first surface that the eye sees nearer than the line ends it, as in farAlong. P2 1 loses the light of a line that
// passes behind an outline, where the eye does not see what the line meets.
vec3 farThin(vec3 p, vec3 w, float jitter, int cube)
{
    const float Texel = 1.5708 / 128.0;
    float far = length(p);
    vec3 u = p / far;
    float cosine = clamp(dot(u, w), -1.0, 1.0);
    vec3 side = w - cosine * u;
    float sine = max(length(side), 1e-4);
    side /= sine;
    float whole = atan(sine, cosine);
    for (float turn = jitter * Texel; turn < whole; turn += Texel)
    {
        vec3 x = cos(turn) * u + sin(turn) * side;
        float surface = farThinSurface(x);
        float line = sin(whole - turn) / (far * sine);
        if (surface > 1.01 * line)
            return researchP2 == 1.0 && surface > 1.3 * line ? vec3(0.0) : farLightOf(cube, farTexelCenter(x), 0.0);
    }
    return farLightOf(cube, farTexelCenter(w), 0.0);
}

// The diffuse light at the place p on a surface with the unit normal n, from `lines` thin lines at equal shares of the
// cosine's integral, on a spiral that `seed` turns.
vec3 farThinAround(vec3 p, vec3 n, int lines, float seed, int cube)
{
    vec3 q = p + max(0.05, 0.01 * length(p)) * n;
    vec3 t = normalize(abs(n.y) < 0.9 ? cross(n, vec3(0.0, 1.0, 0.0)) : cross(n, vec3(1.0, 0.0, 0.0)));
    vec3 b = cross(n, t);
    vec3 sum = vec3(0.0);
    for (int i = 0; i < lines; ++i)
    {
        float share = (float(i) + fract(seed * 7.31)) / float(lines);
        float a = 2.3999632 * float(i) + 6.2831853 * seed;
        vec3 w = sqrt(1.0 - share) * n + sqrt(share) * (cos(a) * t + sin(a) * b);
        sum += farThin(q, w, fract(seed + 0.618034 * float(i)), cube);
    }
    return sum / float(lines);
}

// A value in 0 to 1 that differs from place to place, so also from frame to frame under the camera's jitter.
float farSeed(vec3 p)
{
    uvec3 k = floatBitsToUint(p) * uvec3(1597334677u, 3812015801u, 2798796415u);
    uint h = (k.x ^ k.y ^ k.z) * 1597334677u;
    return float((h ^ (h >> 16)) >> 8) / 16777216.0;
}

// The places farther than this many meters from the eye keep the cones at P0 3, so the outdoor frames before a take stay short.
const float ThinReach = 45.0;

// The diffuse light of the copy's cube `cube` at the place p on a surface with the unit normal n, from six cones of 60 degrees over its hemisphere:
// one along n at the weight 1/4 and five around it at 3/20 each, which add up to the cosine's integral over pi.
vec3 farAround(vec3 p, vec3 n, int cube)
{
    if (researchP0 == 3.0 && length(p) < ThinReach)
        return farThinAround(p, n, 256, farSeed(p), cube);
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
