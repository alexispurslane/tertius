// RESEARCH #197, design A, never for merge: THE READ BY PLACE. A pixel that no level of the light volume reads sums its
// diffuse light over the 32 directions of the sweeps, each at its cone's solid angle times its cosine (THE CONES in
// volume.glsl). The light from a direction's source is
// - where the line from the pixel toward the source enters the light volume's box: the field's light along the direction
//   at the place where the line enters, plus the field's transmission there times what lies past the box's far side;
// - where the line misses the box: what the eye's map holds along the line (farAlong).
#ifndef TERTIUS_FAR_PLACE_GLSL
#define TERTIUS_FAR_PLACE_GLSL

#include "far_walk.glsl"

// The width of a direction's cone in radians: a disc of 0.4 sr.
const float ConeWidth = 0.71;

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
        // The share of the cone that enters the box grows with the line's length inside it, so the box's outline is soft.
        float inBox = entry < leave ? smoothstep(0.0, 1.0 + ConeWidth * entry, leave - entry) : 0.0;
        // P2 1 keeps the field alone, 2 the far light alone.
        vec3 light = vec3(0.0);
        if (inBox > 0.0)
        {
            vec4 field = outerFieldAt(p + entry * source, d);
            if (researchP2 < 2.0)
                light += field.rgb;
            if (field.a > 1e-3 && researchP2 != 1.0)
                light += researchP2 == 5.0 ? vec3(0.0) : field.a * farAlong(p, source, leave, ConeWidth, 0);
        }
        if (inBox < 1.0 && researchP2 != 1.0)
            light = mix(farAlong(p, source, 0.0, ConeWidth, 0), light, inBox);
        sum += weight * light;
    }
    return sum / total;
}

#endif
