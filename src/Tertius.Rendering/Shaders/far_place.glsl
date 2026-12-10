// RESEARCH #197, design A, never for merge: THE READ BY PLACE. A pixel that no level of the light volume reads sums its
// diffuse light over the 32 directions of the sweeps, each at its cone's solid angle times its cosine (THE CONES in
// volume.glsl). The light from a direction's source is
// - where the line from the pixel toward the source enters the light volume's box: the field's light along the direction
//   at the place where the line enters, plus the field's transmission there times what lies past the box's far side;
// - where the line misses the box: what the eye's map holds along the line (farAlong).
#ifndef TERTIUS_FAR_PLACE_GLSL
#define TERTIUS_FAR_PLACE_GLSL

// The far store with its mips: the eye-independent light with the eye's surroundings of every surface, also inside the
// box, and in alpha the inverse of the surface's distance from the eye in 1/m, 0 for the sky.
layout(set = 0, binding = 21) uniform textureCubeArray farPlaceLight;

// The last level of the far store's mips that the read takes: 4 texels a side, 22.5 degrees each.
const float FarLastLevel = 5.0;
// The width of a direction's cone in radians: a disc of 0.4 sr.
const float ConeWidth = 0.71;

// The level of the far store whose texels are `width` radians wide: level 0 has 128 texels over a quarter turn.
float farLevelOf(float width)
{
    return clamp(log2(max(width, 1e-4) * (128.0 / 1.5708)), 0.0, FarLastLevel);
}

vec4 farTexel(vec3 direction, float level)
{
    return textureLod(samplerCubeArray(farPlaceLight, environmentSampler), vec4(direction, 0.0), level);
}

// The light that arrives at `p` (from the eye, in meters) from the unit direction `w`, from surfaces at least `from` meters
// along it. The walk takes steps that double, and asks at each whether the point lies behind the surface that the eye sees
// in its direction. The first such point ends the line, and the light is the map's at the crossing, blurred over the cone
// as the eye sees it. The eye does not see what stands behind its first surface, so that surface stands for everything
// behind it. So no line reaches the sky through a surface that the eye sees, and light behind it is lost.
vec3 farAlong(vec3 p, vec3 w, float from)
{
    float unit = max(0.5, 0.03 * length(p));
    float before = from, last = -1.0;
    for (int i = 0; i < 8; ++i)
    {
        float t = from + unit * float(1 << i);
        vec3 x = p + t * w;
        float r = length(x);
        float behind = r * farTexel(x, max(farLevelOf(ConeWidth * t / r) - 2.0, 0.0)).a - 1.0;
        if (behind > 0.03)
        {
            float at = mix(before, t, clamp(last / (last - behind), 0.0, 1.0));
            vec3 hit = p + at * w;
            return farTexel(hit, farLevelOf(ConeWidth * at / length(hit))).rgb;
        }
        before = t;
        last = min(behind, -1e-3);
    }
    return farTexel(w, FarLastLevel).rgb;
}

// The outer grid's field along direction `d` at the place `q`, in meters, blended between the cells' centers.
vec4 outerFieldAt(vec3 q, int d)
{
    const int level = Levels - 1;
    vec4 grid = volume.grids[level];
    int last = sideOf(level) - 1;
    vec3 local = clamp((q - grid.xyz) / grid.w - 0.5, vec3(0.0), vec3(float(last)));
    ivec3 low = min(ivec3(local), ivec3(last - 1));
    vec3 f = local - vec3(low);
    vec4 sum = vec4(0.0);
    for (int i = 0; i < 8; ++i)
    {
        ivec3 corner = ivec3(i & 1, (i >> 1) & 1, i >> 2);
        vec3 w = mix(1.0 - f, f, vec3(corner));
        float weight = w.x * w.y * w.z;
        if (weight > 0.0)
            sum += weight * fieldOf(volume.field[fieldIndex(level, d, cellIndex(level, low + corner))]);
    }
    return sum;
}

vec3 diffuseByPlace(vec3 position, vec3 normal, vec3 geometricNormal)
{
    const int level = Levels - 1;
    vec4 grid = volume.grids[level];
    vec3 low = grid.xyz, high = grid.xyz + float(sideOf(level)) * grid.w;
    vec3 p = position + 0.45 * grid.w * geometricNormal;
    float diagonalCone = diagonalConeSolidAngle();
    float tiltedCone = tiltedConeSolidAngle(diagonalCone);
    vec3 sum = vec3(0.0);
    float total = 0.0;
    for (int d = 0; d < Directions; ++d)
    {
        vec3 source = -normalize(vec3(directionStep(d)));
        float cosine = dot(source, normal);
        if (cosine <= 0.0)
            continue;
        float weight = (d % 4 == 3 ? diagonalCone : tiltedCone) * cosine;
        total += weight;
        // No component of a source is 0, so the slabs need no guard.
        vec3 ta = (low - p) / source, tb = (high - p) / source;
        vec3 near = min(ta, tb), far = max(ta, tb);
        float entry = max(max(near.x, max(near.y, near.z)), 0.0);
        float leave = min(far.x, min(far.y, far.z));
        vec4 field = entry < leave ? outerFieldAt(p + entry * source, d) : vec4(0.0, 0.0, 0.0, 1.0);
        vec3 light = field.rgb;
        if (field.a > 1e-3)
            light += field.a * farAlong(p, source, entry < leave ? leave : 0.0);
        sum += weight * light;
    }
    return sum / total;
}

#endif
