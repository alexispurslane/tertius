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

// The outer grid's field along direction `d` from the corners `corners` at their shares `shares` (THE READER in
// volume.glsl), and in `seen` the part of the level's weight that they see, as volumeBlendLobes blends the lobes.
vec4 outerFieldOf(VolumeCorners corners, float front[8], float shares[8], int d, out float seen)
{
    const int level = Levels - 1;
    int last = sideOf(level) - 1;
    vec4 sum = vec4(0.0);
    float all_ = 0.0, visible = 0.0;
    for (int i = 0; i < 8; ++i)
    {
        ivec3 corner = ivec3(i & 1, (i >> 1) & 1, i >> 2);
        vec3 w = mix(1.0 - corners.f, corners.f, vec3(corner));
        float weight = w.x * w.y * w.z * front[i];
        all_ += weight;
        weight *= shares[i];
        if (weight <= 0.0)
            continue;
        visible += weight;
        sum += weight * fieldOf(volume.field[fieldIndex(level, d, cellIndex(level, min(corners.base + corner, ivec3(last))))]);
    }
    seen = all_ > 0.0 ? min(1.0, visible / (VisRegularization * all_)) : 0.0;
    return visible > 0.0 ? sum / visible : vec4(0.0);
}

// The field at the place `q` in meters in the air, where a line enters the box: the eight cells around it, each by the
// share of the straight line from q that passes the outer grid's planes. So no cell behind a wall lends its light.
vec4 outerFieldAt(vec3 q, int d, out float seen)
{
    const int level = Levels - 1;
    vec4 grid = volume.grids[level];
    VolumeCorners corners = volumeCornersOf(level, (q - grid.xyz) / grid.w, vec3(0.0));
    float front[8], shares[8];
    for (int i = 0; i < 8; ++i)
    {
        vec3 w = mix(1.0 - corners.f, corners.f, vec3(i & 1, (i >> 1) & 1, i >> 2));
        front[i] = 1.0;
        shares[i] = w.x * w.y * w.z > 0.0
            ? linePiecePass(level, q, grid.xyz + corners.points[i] * grid.w, 0.0, 1.0, true, PlaneSlab) : 0.0;
    }
    return outerFieldOf(corners, front, shares, d, seen);
}

// P0 2 leaves the volume's light out, so every line takes the walk through the eye's map alone.
// P0 3 takes 64 thin lines per frame (P4 another number) in place of the cones (THE CEILING in far_walk.glsl), without the
// volume's light too. The mean of 24 frozen captures has 1536 lines per pixel. A take with 1024 lines per frame ended in a GPU reset.
vec3 diffuseByPlace(vec3 position, vec3 normal, vec3 geometricNormal)
{
    if (researchP0 == 3.0 && length(position) < ThinReach)
        return farThinAround(position, normal, researchNx > 1.0 ? int(researchNx) : 64, farSeed(position), 0);
    const int level = Levels - 1;
    vec4 grid = volume.grids[level];
    float side = float(sideOf(level));
    vec3 low = grid.xyz, high = grid.xyz + side * grid.w;
    vec3 p = position + 0.45 * geometricNormal;
    bool readsField = researchP0 < 2.0;
    // A pixel inside the box reads the cells that its surface sees, as THE READER does, once for every direction.
    vec3 local = (position - low) / grid.w;
    bool inside = readsField && all(greaterThanEqual(local, vec3(0.0))) && all(lessThan(local, vec3(side)));
    VolumeCorners corners;
    float front[8], shares[8];
    if (inside)
    {
        corners = volumeCornersOf(level, local, geometricNormal);
        volumeCornerShares(level, local, geometricNormal, corners, false, shares);
        for (int i = 0; i < 8; ++i)
            front[i] = dot(corners.points[i] - local, geometricNormal) > 0.0 ? 1.0 : 0.0;
    }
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
        float inBox = readsField && entry < leave ? smoothstep(0.0, 1.0 + ConeWidth * entry, leave - entry) : 0.0;
        vec3 light = vec3(0.0);
        if (inBox > 0.0)
        {
            float seen;
            vec4 field = inside ? outerFieldOf(corners, front, shares, d, seen) : outerFieldAt(p + entry * source, d, seen);
            inBox *= seen;
            light = field.rgb;
            if (field.a > 1e-3)
                light += field.a * farAlong(p, source, leave, ConeWidth, 0);
        }
        if (inBox < 1.0)
            light = mix(farAlong(p, source, 0.0, ConeWidth, 0), light, inBox);
        sum += weight * light;
    }
    return sum / total;
}

#endif
