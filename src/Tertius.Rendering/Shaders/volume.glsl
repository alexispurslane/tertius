// The directional light volume's buffer (volume_layout.glsl has the grids' shape).
// Each signed dominant-normal bucket sums geometry in units of 1/4096 of one cell face.
#include "volume_layout.glsl"
const float EmissionScale = 4.0;
const float NeutralSourceShare = 0.02;
struct SurfaceBucket
{
    ivec4 areaNormal; // xyz oriented area vector, w area
    uvec4 color;      // rgb area times diffuse reflectance
    uvec4 emission;   // rgb area times emitted radiance
    ivec4 moment;     // xyz area times position in the cell, in 1/256 of the cell's width; w unused
};
#ifndef VOLUME_SET
#define VOLUME_SET 3
#endif
#ifndef VOLUME_BINDING
#define VOLUME_BINDING 0
#endif
layout(set = VOLUME_SET, binding = VOLUME_BINDING, std430) VOLUME_ACCESS buffer LightGrid
{
    vec4 grids[Levels]; // lowest corner relative to the camera (m), cell width (m)
    uvec4 stats;        // x lighting evaluations, y and z plate tests of the source pass and the filter, w flags
    SurfaceBucket surfaces[CellCount * 6];
    vec4 whiteLight[TileCount * 6]; // outgoing radiance of a unit white diffuse surface
    uvec4 field[CellCount * Directions]; // outgoing radiance and remaining environment transmission
    vec4 bounce[CellCount * 6];
    vec4 filtered[CellCount * 12]; // directional diffuse and broad specular integrals
}
volume;
ivec3 directionStep(int d)
{
    // Four directions per octant: one diagonal, three tilted toward the axes.
    // No quadrature point represents an infinitely narrow axial beam.
    int octant = d / 4;
    ivec3 v = ivec3(1);
    int major = d % 4;
    if (major < 3)
        v[major] = 3;
    return v * (ivec3(1) - 2 * ivec3(octant & 1, (octant >> 1) & 1, octant >> 2));
}
// The axis along which a sweep in direction `step` advances one cell per slice: the axis of its largest component.
int majorAxis(ivec3 step)
{
    ivec3 magnitude = abs(step);
    return magnitude.x >= max(magnitude.y, magnitude.z) ? 0 : magnitude.y >= magnitude.z ? 1 : 2;
}
// The sweep's stencil (volume_sweep.comp). A cell's incoming light along `step` is the sum, over the taps i = 0 to 3, of
// the returned weight times the outgoing light of the cell at `offset` from it. Each tap lies one cell back along the
// major axis and 0 or 1 cell back along each minor axis. The weights are bilinear in the slopes of the two minor
// components and add up to 1, so a tap can have the weight 0.
float sweepTap(ivec3 step, int i, out ivec3 offset)
{
    ivec3 magnitude = abs(step);
    int axis = majorAxis(step);
    int u = (axis + 1) % 3, v = (axis + 2) % 3;
    vec2 shift = vec2(magnitude[u], magnitude[v]) / float(magnitude[axis]);
    ivec2 corner = ivec2(i % 2, i / 2);
    vec2 weights = mix(1.0 - shift, shift, vec2(corner));
    offset = ivec3(0);
    offset[axis] = -sign(step[axis]);
    offset[u] = -corner.x * sign(step[u]);
    offset[v] = -corner.y * sign(step[v]);
    return weights.x * weights.y;
}
vec3 axisNormal(int side)
{
    vec3 n = vec3(0);
    n[side / 2] = (side % 2 == 0) ? 1.0 : -1.0;
    return n;
}

vec4 outgoingOf(uvec4 pair)
{
    return vec4(unpackHalf2x16(pair.x).y, unpackHalf2x16(pair.y).y, unpackHalf2x16(pair.z).y, unpackHalf2x16(pair.w).y);
}
vec4 incomingOf(uvec4 pair)
{
    return vec4(unpackHalf2x16(pair.x).x, unpackHalf2x16(pair.y).x, unpackHalf2x16(pair.z).x, unpackHalf2x16(pair.w).x);
}

vec4 parentOutgoing(ivec3 c, int level, int direction)
{
    if (level + 1 == Levels)
        return vec4(0, 0, 0, 1);
    vec4 grid = volume.grids[level], larger = volume.grids[level + 1];
    vec3 world = grid.xyz + (vec3(c) + 0.5) * grid.w;
    ivec3 coarse = clamp(ivec3(floor((world - larger.xyz) / larger.w)), 0, sideOf(level + 1) - 1);
    return outgoingOf(volume.field[fieldIndex(level + 1, direction, cellIndex(level + 1, coarse))]);
}

// Low-saturation indirect sources are restrained to NeutralSourceShare so neutral bounce
// preserves contrast while saturated colors keep their full indirect strength. Scaling all
// channels by a function of saturation alone preserves hue and keeps the light field
// independent of camera exposure.
vec3 restrainNeutral(vec3 radiance)
{
    float peak = max(radiance.r, max(radiance.g, radiance.b));
    float valley = min(radiance.r, min(radiance.g, radiance.b));
    float chroma = smoothstep(0.58, 0.78, (peak - valley) / max(peak, 1e-12));
    return radiance * mix(NeutralSourceShare, 1.0, chroma);
}

// PROTOTYPE of #47 (the wiki page light-volume-walls): research flags in stats.w, which LightVolumePass writes.
const uint WallsFlag = 1u;      // walls between reference points
const uint GlowInFullFlag = 2u; // the capture does not restrain glow
const uint NoseGlowNoneFlag = 16u;  // research (#20's N0): the shuttle's nose patches send no glow
const uint NoseGlowFrontFlag = 32u; // research (#20's N1): the nose patches send glow from their front sides only
bool wallsOn()
{
    return (volume.stats.w & WallsFlag) != 0u;
}
bool glowInFull()
{
    return (volume.stats.w & GlowInFullFlag) != 0u;
}

// The reference point of every cell, in cell widths from the cell's lowest corner: the volume's light of a cell and
// direction is the light at this point. It lies off the center, so that a wall at a round coordinate (the middle or the
// edge of a cell) never passes through it, and only 1/64 cell off it, more than a plate's mean point moves by the steps
// of its moment (1/256 cell), so that a scene and its mirror image read nearly the same points.
vec3 cellReference()
{
    return vec3(33.0 / 64.0);
}

// One bucket seen as a flat piece of surface.
struct Plate
{
    vec3 normal; // unit mean normal of the cell face's surfaces
    vec3 point;  // their mean position, in cell widths from the lowest corner of the plate's cell
    vec3 area;   // their oriented area in cell faces
};

int bucketIndex(int level, ivec3 c, int side)
{
    return (firstCellOf(level) + cellIndex(level, c)) * 6 + side;
}

// The plate of the bucket k. False if it holds no surface, or surfaces whose oriented areas cancel.
bool plateOf(int k, out Plate plate)
{
    plate = Plate(vec3(0), vec3(0), vec3(0));
    SurfaceBucket b = volume.surfaces[k];
    vec3 oriented = vec3(b.areaNormal.xyz);
    if (b.areaNormal.w <= 0 || all(equal(oriented, vec3(0))))
        return false;
    plate.normal = normalize(oriented);
    plate.point = vec3(b.moment.xyz) / (256.0 * float(b.areaNormal.w));
    plate.area = oriented / 4096.0;
    return true;
}

// The share, 0 to 1, of a straight path from `a` to `b` that `plate` stops. Both points are in cell widths from the
// lowest corner of the plate's cell. The plate is a rectangle in its plane around its mean point that reaches the nearer
// border of the cell on each of the two axes other than its largest area component's, and it covers that rectangle by
// its area on that axis. This is the one place that estimates a plate's cover. A point on the plate's plane counts as
// in front of it.
float stopped(Plate plate, vec3 a, vec3 b)
{
    float sa = dot(a - plate.point, plate.normal), sb = dot(b - plate.point, plate.normal);
    if ((sa >= 0.0) == (sb >= 0.0))
        return 0.0;
    vec3 hit = mix(a, b, sa / (sa - sb));
    vec3 magnitude = abs(plate.area);
    int axis = magnitude.x >= max(magnitude.y, magnitude.z) ? 0 : magnitude.y >= magnitude.z ? 1 : 2;
    int u = (axis + 1) % 3, v = (axis + 2) % 3;
    vec2 center = vec2(plate.point[u], plate.point[v]);
    vec2 reach = clamp(min(center, 1.0 - center), 0.0, 0.5);
    if (any(greaterThan(abs(vec2(hit[u], hit[v]) - center), reach)))
        return 0.0;
    return min(1.0, magnitude[axis] / max(4.0 * reach.x * reach.y, 1e-6));
}

// The outgoing radiance of the surfaces of bucket k, the same in every direction that they face, in the bounce
// `bounceNumber` (0 the first, which has only the lamps' light).
vec3 outgoingLight(int k, uint bounceNumber)
{
    int cell = k / 6, side = k % 6;
    int level = levelOfCell(cell);
    ivec3 c = coordinates(level, cell - firstCellOf(level));
    SurfaceBucket b = volume.surfaces[k];
    vec3 light = volume.whiteLight[tileIndex(level, c) * 6 + side].rgb;
    if (bounceNumber != 0u)
        light += volume.bounce[k].rgb;
    vec3 diffuse = restrainNeutral(vec3(b.color.rgb) * light / float(b.areaNormal.w));
    vec3 emission = vec3(b.emission.rgb) * (EmissionScale / float(b.areaNormal.w));
    return emission + diffuse;
}

// The plate tests that this invocation made, which its pass adds to the counters.
uint plateTests = 0u;

// Where a straight path from `a` to `b` meets the plane of `plate`, as the share of the path from `a`, 0 to 1.
float hitParameter(Plate plate, vec3 a, vec3 b)
{
    float sa = dot(a - plate.point, plate.normal), sb = dot(b - plate.point, plate.normal);
    return sa / (sa - sb);
}

// The share of the light that a plate shows at the parameter `shownAt` of the path from `from` to `at` (both in cell
// widths from the lowest corner of cell `c`) that reaches `at`: the product of what every other plate that the path
// crosses after it lets through. The cells and the bucket `reader` are those of linkTo.
float visibleAfter(int level, ivec3 c, vec3 from, vec3 at, ivec3 low, ivec3 high, int reader, float shownAt)
{
    float visible = 1.0;
    for (int x = low.x; x <= high.x; ++x)
        for (int y = low.y; y <= high.y; ++y)
            for (int z = low.z; z <= high.z; ++z)
            {
                ivec3 q = ivec3(x, y, z);
                if (!withinGrid(level, c + q))
                    continue;
                for (int side = 0; side < 6; ++side)
                {
                    int k = bucketIndex(level, c + q, side);
                    Plate plate;
                    if (k == reader || !plateOf(k, plate))
                        continue;
                    ++plateTests;
                    float share = stopped(plate, from - vec3(q), at - vec3(q));
                    if (share > 0.0 && hitParameter(plate, from - vec3(q), at - vec3(q)) > shownAt)
                        visible *= 1.0 - share;
                }
            }
    return visible;
}

// What arrives along `direction` at the point `at` of cell `c` (cell widths from its lowest corner) through the tap at
// `offset`, from the reference point of the cell there. Every plate of the cells between the two cells takes part. The
// rgb is the light that the stopping plates show: those that face `at` and send light along the direction, each by the
// share that the plates which the path crosses after it let through to `at`. The a is the share of the upwind cell's
// light that arrives. `dark` is the share that plates stop without showing light. The bucket `reader` takes no part (-1
// for none).
vec4 linkTo(int level, ivec3 c, vec3 at, ivec3 offset, int direction, uint bounceNumber, int reader, out float dark)
{
    vec3 from = vec3(offset) + cellReference();
    vec3 step = vec3(directionStep(direction));
    float toward = 0.0, away = 0.0, showing = 0.0;
    vec3 shown = vec3(0);
    ivec3 low = min(offset, ivec3(0)), high = max(offset, ivec3(0));
    for (int x = low.x; x <= high.x; ++x)
        for (int y = low.y; y <= high.y; ++y)
            for (int z = low.z; z <= high.z; ++z)
            {
                ivec3 q = ivec3(x, y, z);
                if (!withinGrid(level, c + q))
                    continue;
                for (int side = 0; side < 6; ++side)
                {
                    int k = bucketIndex(level, c + q, side);
                    Plate plate;
                    if (k == reader || !plateOf(k, plate))
                        continue;
                    ++plateTests;
                    vec3 b = at - vec3(q);
                    float share = stopped(plate, from - vec3(q), b);
                    if (share == 0.0)
                        continue;
                    if (dot(b - plate.point, plate.normal) < 0.0)
                    {
                        away += share;
                        continue;
                    }
                    toward += share;
                    if (dot(plate.normal, step) > 0.0)
                    {
                        float seen = share * visibleAfter(level, c, from, at, low, high, reader, hitParameter(plate, from - vec3(q), b));
                        showing += seen;
                        shown += seen * outgoingLight(k, bounceNumber);
                    }
                }
            }
    float scale = 1.0 / max(1.0, showing);
    float passing = 1.0 - min(1.0, max(toward, away));
    dark = max(0.0, 1.0 - passing - showing * scale);
    return vec4(shown * scale, passing);
}

// PROTOTYPE of #47: the light along `direction` that enters the grid of `level` from the tap `outside` of the cell
// `inside`, from the next coarser grid. With walls, it is the coarse grid's light at the point where the straight path
// from the reference point of `outside` to that of `inside` enters the grid, read there through the links of the coarse
// cell that holds the point (linkTo), by the rule of a reader. So a coarse plate outside this grid between the two cells
// takes part, and this grid's own plates take part through the tap's pass share. Without walls, it is the coarse cell's
// light.
vec4 parentLight(int level, ivec3 outside, ivec3 inside, int direction, uint bounceNumber)
{
    if (!wallsOn() || level + 1 == Levels)
        return parentOutgoing(outside, level, direction);
    vec3 a = vec3(outside) + cellReference(), b = vec3(inside) + cellReference();
    float side = float(sideOf(level)), enter = 0.0;
    for (int k = 0; k < 3; ++k)
    {
        if (outside[k] < 0)
            enter = max(enter, (0.0 - a[k]) / (b[k] - a[k]));
        else if (outside[k] >= sideOf(level))
            enter = max(enter, (side - a[k]) / (b[k] - a[k]));
    }
    // A thousandth of the path before the grid's face, so that the point lies in the coarse cell outside the grid.
    vec3 entry = mix(a, b, max(0.0, enter - 1e-3));
    int coarse = level + 1;
    vec4 grid = volume.grids[level], larger = volume.grids[coarse];
    vec3 place = (grid.xyz + entry * grid.w - larger.xyz) / larger.w;
    ivec3 q = clamp(ivec3(floor(place)), 0, sideOf(coarse) - 1);
    ivec3 step = directionStep(direction);
    vec4 light = vec4(0);
    for (int i = 0; i < 4; ++i)
    {
        ivec3 offset;
        float fraction = sweepTap(step, i, offset);
        if (fraction == 0.0)
            continue;
        float dark;
        vec4 link = linkTo(coarse, q, place - vec3(q), offset, direction, bounceNumber, -1, dark);
        ivec3 u = q + offset;
        vec4 upwind = withinGrid(coarse, u)
                          ? outgoingOf(volume.field[fieldIndex(coarse, direction, cellIndex(coarse, u))])
                          : parentOutgoing(u, coarse, direction);
        light += fraction * (link.a * upwind + vec4(link.rgb, 0));
    }
    return light;
}
