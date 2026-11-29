// The directional light volume's buffer (volume_layout.glsl has the grids' shape).
// Each signed dominant-normal bucket sums geometry in units of 1/4096 of one cell face.
#include "volume_layout.glsl"
const float EmissionScale = 4.0;
const float NeutralSourceShare = 0.02;
// The color words of a cell face sum, in integers, products as small as area x weight x colored part, and one fragment
// adds up to about 256 area units. A faint tint's colored part of about 0.1 at the weight 0.02 gives 0.02 x 0.1 x 256,
// about half a step per fragment at one step per unit, so its wash would round away. 64 steps per unit keep about 33.
const float ReflectanceScale = 64.0;
struct SurfaceBucket
{
    ivec4 areaNormal; // xyz oriented area vector, w area
    // The paint sums of the restraint (capturedPaint), in ReflectanceScale steps per unit of area x reflectance: rgb
    // area times the paints' weighted colored parts, w area times their gray levels.
    uvec4 color;
    // rgb holds one of two things, by pass. After the capture (volume_surface.frag): area times emission, as integers
    // at EmissionScale. After the outgoing pass (volume_outgoing.comp): area times total outgoing radiance, as float
    // bits, in every bucket with area. A raster write adds at least the 256 units of one sample's projected area, so a
    // bucket with nonzero emission words has area, and the restriction and the source pass read only float bits. w is
    // unused.
    uvec4 source;
    ivec4 moment; // xyz area times position in the cell, in 1/256 of the cell's width; w unused
};
// The direct light of one lighting group and side (volume_shade.frag): `total` falls on a unit white diffuse surface,
// and gray paint keeps `grayKept` of it, judged lamp by lamp (grayPaintKeeps). Both are radiance in rgb, and w is unused.
struct GroupLight
{
    vec4 total;
    vec4 grayKept;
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
    uvec4 stats;        // x lighting evaluations, y and z plate tests of the link pass and the filter, w links that the check finds wrong
    SurfaceBucket surfaces[CellCount * 6];
    GroupLight groupLight[TileCount * 6]; // per lighting group and side, at groupIndex (volume_layout.glsl)
    uvec4 field[CellCount * Directions]; // outgoing radiance and remaining environment transmission
    vec4 bounce[CellCount * 6];
    vec4 filtered[CellCount * 12]; // directional diffuse and broad specular integrals
    // The link store (volume_link.comp): per cell, 27 entries at linkSlot, each the packed link (packLink) from that
    // neighbor's reference point to the cell's. The link pass derives it from the surfaces each frame.
    uvec4 links[CellCount * 27];
    uint occupied[OccupiedWords]; // one bit per cell: the cell holds surface (the capture and the restriction set it)
    // Per cell, two facts of each of its six plates, which only the link pass writes: bit SeesItsReferenceBit + side and
    // bit SendsOnALinkBit + side.
    uint plateFacts[CellCount];
    // Per bucket, the extent of its plate that the plate pass decides (volume_plates.comp): x the rectangle's low corner
    // and y its high corner on the plate's axes u and v (packUnorm2x16), z the share of the rectangle that the plate
    // covers (float bits), w the number of the rectangle's edges that moved onto another plate's plane.
    uvec4 plateExtents[CellCount * 6];
    // Debug counts. [0], of the first bounce's source pass: x lit plates that send nothing (no stored link sends their
    // light), y their area, z lit plates, w their area (areas in 1/4096 of a cell face). [1]: x plates with at least one
    // moved edge, y moved edges, z plates (the plate pass); w stored links with more sending plates than LinkShows (the
    // link pass).
    uvec4 plateCounts[2];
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

// THE RESTRAINT (issue #42): how much of each surface's bounce light the volume keeps. Gray light on gray paint keeps
// NeutralSourceShare, so a gray room's bounce does not flatten its contrast, and saturated light keeps its full
// strength. The rule judges one surface and one light. It splits each color into its gray level, the smallest
// channel, and its colored part, the color minus the gray level. The colored part keeps the weight of the color's
// saturation (restraintWeight), and the gray level keeps NeutralSourceShare. Nothing moves from a colored part into a
// gray level, so a faint tint gives a dim wash of its own hue.
//
// The paint's half runs in the capture, per fragment (capturedPaint): each cell face sums area times the paint's
// weighted colored part in color.rgb and area times its gray level in color.w. The light's half runs where each light
// exists (grayPaintKeeps): per lamp in the first bounce (shapeLight sums it into DirectTerms.grayKept), and on the
// incoming bounce light in the second bounce. After that every step only adds and multiplies (reflectedLight), so one
// surface's light does not depend on the grid cell that holds it or on its neighbours in the cell. Glow enters in full.
// Three functions hold the rule: colorSplit, restraintWeight and grayPaintKeeps.

// The colored part of `c` in rgb and its gray level in w.
vec4 colorSplit(vec3 c)
{
    float gray = min(c.r, min(c.g, c.b));
    return vec4(c - gray, gray);
}

// The part of its colored part that a color keeps, from its saturation (max - min) / max: mix(share, 1, ramp) with the
// ramp min(1, (saturation / 0.78)^3), from NeutralSourceShare for a gray color to 1 at saturation 0.78 and above.
// `split` is the color as colorSplit splits it.
float restraintWeight(vec4 split)
{
    float colored = max(split.r, max(split.g, split.b));
    float peak = colored + split.w;
    float ramp = min(1.0, pow((peak > 0.0 ? colored / peak : 0.0) / 0.78, 3.0));
    return mix(NeutralSourceShare, 1.0, ramp);
}

// The light that gray paint of reflectance 1 keeps of the radiance `light` that falls on it: the light's colored part
// at its weight, plus its gray level at NeutralSourceShare.
vec3 grayPaintKeeps(vec3 light)
{
    vec4 split = colorSplit(light);
    return restraintWeight(split) * split.rgb + NeutralSourceShare * split.w;
}

// The color words that a surface of diffuse reflectance `paint` adds per unit of area: its colored part at its weight
// in rgb and its gray level in w, at ReflectanceScale steps per unit.
vec4 capturedPaint(vec3 paint)
{
    vec4 split = colorSplit(paint);
    return ReflectanceScale * vec4(restraintWeight(split) * split.rgb, split.w);
}

// Area times the diffuse radiance that a cell face reflects. `color` is the face's color words, `light` the radiance
// that falls on it and `grayKept` what gray paint keeps of that light: grayPaintKeeps of one light, or its sum over
// the lamps. The colored paint takes the whole light, and the gray paint what it keeps.
vec3 reflectedLight(uvec4 color, vec3 light, vec3 grayKept)
{
    vec4 sums = vec4(color);
    return (sums.rgb * light + sums.w * grayKept) / ReflectanceScale;
}

// Walls (https://github.com/alexispurslane/tertius/wiki/light-volume-walls). The volume keeps one light per cell and
// direction: the light at the cell's reference point. A surface between the reference points of two cells stops the
// light between them where the path meets it, and it sends its own light by its area to the ends that its place sees.
// A surface reads the light from its own place.

// The reference point of every cell, in cell widths from the cell's lowest corner. It lies off the center, so that a wall
// at a round coordinate (the middle or the edge of a cell) never passes through it, and only 1/64 cell off it, more than
// a plate's mean point moves by the steps of its moment (1/256 cell).
const vec3 CellReference = vec3(33.0 / 64.0);

// One bucket seen as a flat piece of surface: a plane, and a rectangle in it that the plate covers by a share. The axes
// u = axis + 1 and v = axis + 2 (modulo 3) span the rectangle.
struct Plate
{
    vec3 normal;  // unit mean normal of the cell face's surfaces
    vec3 point;   // their mean position, in cell widths from the lowest corner of the plate's cell
    vec3 area;    // their oriented area in cell faces
    int axis;     // the axis of the oriented area's largest component
    vec4 extent;  // the rectangle on u and v: low u, low v, high u, high v, in cell widths
    float cover;  // the share of the rectangle that the plate covers
};

// The step of a plate's mean point: the moment holds area times position in 1/256 of the cell's width.
const float MomentStep = 1.0 / 256.0;

// The plate of the cell face `side` of `cell` as its bucket alone gives it. Its rectangle is the estimate: around its mean
// point, reaching the nearer border of the cell on u and on v, covered by its area on its axis. An edge within one
// MomentStep of a border lies on it, so that a plate whose mean point lies in the cell's middle spans the cell. False if
// the cell face holds no surface, its surfaces' oriented areas cancel, or `cell` lies outside the grid.
bool bucketPlate(int level, ivec3 cell, int side, out Plate plate)
{
    plate = Plate(vec3(0), vec3(0), vec3(0), 0, vec4(0), 0.0);
    if (!withinGrid(level, cell))
        return false;
    SurfaceBucket b = volume.surfaces[bucketIndex(level, cell, side)];
    vec3 oriented = vec3(b.areaNormal.xyz);
    if (b.areaNormal.w <= 0 || all(equal(oriented, vec3(0))))
        return false;
    plate.normal = normalize(oriented);
    plate.point = vec3(b.moment.xyz) / (256.0 * float(b.areaNormal.w));
    plate.area = oriented / 4096.0;
    vec3 magnitude = abs(plate.area);
    plate.axis = magnitude.x >= max(magnitude.y, magnitude.z) ? 0 : magnitude.y >= magnitude.z ? 1 : 2;
    vec2 center = vec2(plate.point[(plate.axis + 1) % 3], plate.point[(plate.axis + 2) % 3]);
    vec2 reach = clamp(min(center, 1.0 - center), 0.0, 0.5);
    vec4 extent = vec4(center - reach, center + reach), border = round(extent);
    plate.extent = mix(extent, border, lessThanEqual(abs(extent - border), vec4(MomentStep)));
    plate.cover = min(1.0, magnitude[plate.axis] / max(4.0 * reach.x * reach.y, 1e-6));
    return true;
}

// The plate of the cell face `side` of `cell`, with the rectangle and the cover that the plate pass decided
// (volume_plates.comp). False as for bucketPlate.
bool plateOf(int level, ivec3 cell, int side, out Plate plate)
{
    if (!bucketPlate(level, cell, side, plate))
        return false;
    uvec4 decided = volume.plateExtents[bucketIndex(level, cell, side)];
    plate.extent = vec4(unpackUnorm2x16(decided.x), unpackUnorm2x16(decided.y));
    plate.cover = uintBitsToFloat(decided.z);
    return true;
}

// A plate's plane: the points p with dot(p, normal) = offset, in cell widths from the lowest corner of the plate's cell.
struct Plane
{
    vec3 normal;
    float offset;
};

Plane planeOf(Plate plate)
{
    return Plane(plate.normal, dot(plate.point, plate.normal));
}

// Whether `point` lies on the side of `plane` that its normal points to. A point on the plane counts as in front. This is
// the one place that holds the side test.
bool inFront(Plane plane, vec3 point)
{
    return dot(point, plane.normal) >= plane.offset;
}

// How far outside its rectangle a path still meets a plate, in cell widths: more than the steps of the stored extent
// (packUnorm2x16) and the rounding of a hit, so that a path through the edge where two plates meet meets both.
const float EdgeTolerance = 1.0 / 4096.0;

// The share, 0 to 1, of a straight path from `a` to `b` that `plate` stops: its cover where the path meets its plane
// inside its rectangle, and 0 elsewhere. Both points are in cell widths from the lowest corner of the plate's cell. `at`
// returns where the path meets the plane, as the share of the path from `a`.
float stopped(Plate plate, vec3 a, vec3 b, out float at)
{
    at = 0.0;
    Plane plane = planeOf(plate);
    if (inFront(plane, a) == inFront(plane, b))
        return 0.0;
    float sa = dot(a, plane.normal) - plane.offset, sb = dot(b, plane.normal) - plane.offset;
    at = sa / (sa - sb);
    vec3 hit = mix(a, b, at);
    vec2 inPlane = vec2(hit[(plate.axis + 1) % 3], hit[(plate.axis + 2) % 3]);
    if (any(lessThan(inPlane, plate.extent.xy - EdgeTolerance)) || any(greaterThan(inPlane, plate.extent.zw + EdgeTolerance)))
        return 0.0;
    return plate.cover;
}

// The outgoing radiance of the surfaces of bucket k, the same in every direction that they face, in the bounce
// `bounceNumber` (0 the first, which has only the lamps' light and the glow).
vec3 outgoingLight(int k, uint bounceNumber)
{
    SurfaceBucket bucket = volume.surfaces[k];
    float area = float(bucket.areaNormal.w);
    vec3 radiance = uintBitsToFloat(bucket.source.rgb) / area;
    if (bounceNumber != 0u)
    {
        // The incoming bounce light is judged as one light (the restraint, above).
        vec3 incoming = volume.bounce[k].rgb;
        radiance += reflectedLight(bucket.color, incoming, grayPaintKeeps(incoming)) / area;
    }
    return radiance;
}

// The plate tests that this invocation made, which its pass adds to the debug counters.
uint plateTests = 0u;

// The most plates whose light one link carries. A link's cells hold at most 48 plates, and few of them face a path's end.
// This is the store's limit: a link with more sending plates keeps the LinkShows largest, which take the others' share,
// and the others' colors are lost. The 1:41 cockpit frame of the demo has 367 such links of up to 6 plates (#47).
const int LinkShows = 3;

// The pass share of a straight path from `from` to `to`, both in cell widths from the lowest corner of cell `c`, over
// the plates of the cells from c + low to c + high but the bucket `exclude`: 1 - min(1, max(toward, away)) of the
// shares that the plates stop (stopped), summed apart for the plates that face `to` and those that face away. This is
// the one test of whether a point sees another: the links, the readers and the plate facts use it.
float passShare(int level, ivec3 c, vec3 from, vec3 to, ivec3 low, ivec3 high, int exclude)
{
    float toward = 0.0, away = 0.0;
    for (int x = low.x; x <= high.x; ++x)
        for (int y = low.y; y <= high.y; ++y)
            for (int z = low.z; z <= high.z; ++z)
            {
                ivec3 q = ivec3(x, y, z);
                for (int side = 0; side < 6; ++side)
                {
                    Plate plate;
                    int k = bucketIndex(level, c + q, side);
                    if (k == exclude || !plateOf(level, c + q, side, plate))
                        continue;
                    ++plateTests;
                    float hit;
                    float s = stopped(plate, from - vec3(q), to - vec3(q), hit);
                    if (inFront(planeOf(plate), to - vec3(q)))
                        toward += s;
                    else
                        away += s;
                }
            }
    return 1.0 - min(1.0, max(toward, away));
}

// One link: a straight path from a point `from` to a point `at`, the share of the light at `from` that arrives at
// `at`, and the plates that send their own light to `at`. It does not depend on the direction or the bounce.
struct Link
{
    float passing;          // the share of the light at `from` that arrives at `at`
    int senders;            // how many plates send light to `at`, at most LinkShows
    int bucket[LinkShows];  // those plates' buckets, by their sent share, the largest first
    float sent[LinkShows];  // each one's area share of its cell face times what its own place sees of `at`
    int found;              // how many plates send, also those past LinkShows, whose colors the link drops
};

// The link from `from` to `at`, both in cell widths from the lowest corner of cell `c`, over the plates of the cells
// from c + low to c + high. The bucket `reader` takes no part (-1 for none).
// - A plate stops the path where the path meets its rectangle (stopped).
// - A plate sends its light to `at` when the path crosses its plane from behind it to its front inside its cell's column
//   (inside the cell in the two axes other than the plate's axis), by its area share of the cell face times what its
//   own place (its mean point, 1/64 cell in front) sees of `at` (passShare). So a plate sends by its area wherever the
//   path crosses its plane over the cell, also where the crossing lies in the next cell along the plate's axis, as for a
//   slanted wall. A plate that another plate hides from `at`, such as an inner face of a box seen from beside the box,
//   sends nothing there.
// - The sent shares of one link sum to at most 1: a larger sum scales them all down to 1. The link keeps the LinkShows
//   plates with the largest shares, and they take the shares of the plates past LinkShows in proportion, so the link
//   sends the whole share that the rule gives; only the dropped plates' colors are lost (`found` counts them).
// - The pass share is the smaller of the stopped plates' pass share and 1 minus the sum of the sent shares, so that the
//   light that the plates send takes its share from the light that passes.
Link linkBetween(int level, ivec3 c, vec3 from, vec3 at, ivec3 low, ivec3 high, int reader)
{
    Link link;
    link.senders = 0;
    link.found = 0;
    float toward = 0.0, away = 0.0, sending = 0.0;
    for (int x = low.x; x <= high.x; ++x)
        for (int y = low.y; y <= high.y; ++y)
            for (int z = low.z; z <= high.z; ++z)
            {
                ivec3 q = ivec3(x, y, z);
                for (int side = 0; side < 6; ++side)
                {
                    Plate plate;
                    int k = bucketIndex(level, c + q, side);
                    if (k == reader || !plateOf(level, c + q, side, plate))
                        continue;
                    ++plateTests;
                    vec3 a = from - vec3(q), b = at - vec3(q);
                    float hit;
                    float s = stopped(plate, a, b, hit);
                    Plane plane = planeOf(plate);
                    bool toAt = inFront(plane, b);
                    if (toAt)
                        toward += s;
                    else
                        away += s;
                    // The crossing counts anywhere along the plate's axis: only its column is tested.
                    vec3 crossing = mix(a, b, hit);
                    crossing[plate.axis] = 0.5;
                    if (!toAt || inFront(plane, a) || any(lessThan(crossing, vec3(0))) || any(greaterThan(crossing, vec3(1))))
                        continue;
                    vec3 place = plate.point + plate.normal / 64.0 + vec3(q);
                    float share = min(1.0, abs(plate.area[plate.axis])) *
                                  passShare(level, c, place, at, min(q, ivec3(0)), max(q, ivec3(0)), k);
                    if (share <= 0.0)
                        continue;
                    sending += share;
                    ++link.found;
                    // Keep the LinkShows largest, the largest first.
                    int j = link.senders < LinkShows ? link.senders++ : LinkShows;
                    for (; j > 0 && link.sent[j - 1] < share; --j)
                        if (j < LinkShows)
                        {
                            link.sent[j] = link.sent[j - 1];
                            link.bucket[j] = link.bucket[j - 1];
                        }
                    if (j < LinkShows)
                    {
                        link.sent[j] = share;
                        link.bucket[j] = k;
                    }
                }
            }
    // The kept plates take the dropped plates' share in proportion, and the sent shares sum to at most 1.
    float kept = 0.0;
    for (int i = 0; i < link.senders; ++i)
        kept += link.sent[i];
    sending = min(1.0, sending);
    for (int i = 0; i < link.senders; ++i)
        link.sent[i] *= sending / kept;
    link.passing = max(0.0, min(1.0 - min(1.0, max(toward, away)), 1.0 - sending));
    return link;
}

// A link in 16 bytes, as the link store holds it: x the pass share in 16 bits and the count of sending plates in bits 16
// and 17; y, z and w one sending plate each, its bucket in bits 0 to 16 and its sent share in bits 17 to 31. The count of
// plates past LinkShows is not stored.
uvec4 packLink(Link link)
{
    uvec4 word = uvec4(uint(round(clamp(link.passing, 0.0, 1.0) * 65535.0)) | uint(link.senders) << 16, 0, 0, 0);
    for (int i = 0; i < link.senders; ++i)
        word[i + 1] = uint(link.bucket[i]) | uint(round(clamp(link.sent[i], 0.0, 1.0) * 32767.0)) << 17;
    return word;
}

Link unpackLink(uvec4 word)
{
    Link link;
    link.passing = float(word.x & 65535u) / 65535.0;
    link.senders = int(word.x >> 16 & 3u);
    link.found = link.senders;
    for (int i = 0; i < LinkShows; ++i)
    {
        link.bucket[i] = int(word[i + 1] & 131071u);
        link.sent[i] = float(word[i + 1] >> 17) / 32767.0;
    }
    return link;
}

// The link from `from` to `at` in cell `c`, as the link store holds it: packed, so that a link that a pass computes
// directly and a stored one are the same.
Link storedForm(Link link)
{
    return unpackLink(packLink(link));
}

// The factor by which a reader multiplies a plate's sent share along `direction`, for the plate's oriented area `area`
// (any unit). A plate sends on a link where the link's path crosses its plane from behind inside its column, by
// |area[axis]| (linkBetween), so its share per direction depends on its place in its cell. Its mean over the places in
// the cell is sum_i w_i max(0, area . p_i) over the sweep's taps i (sweepTap) of weight w_i and path p_i = -offset_i:
// tap i's paths cross the plane inside the column |n . p_i| / |n[axis]| times per place, and each sends |area[axis]|.
// The factor makes that mean equal to a flat diffuse emitter's amount along the direction, its projected area over
// one cell's beam, max(0, area . step) / max|step|: main's source rule (#47, #59). Where no tap's path crosses the plane
// from behind, the mean is 0; the projected area, sum_i w_i (area . p_i), is then at most 0 too, and the factor is 0.
float sentScale(vec3 area, int direction)
{
    ivec3 step = directionStep(direction);
    float projected = max(0.0, dot(area, vec3(step))) / float(max(abs(step.x), max(abs(step.y), abs(step.z))));
    float mean = 0.0;
    for (int i = 0; i < 4; ++i)
    {
        ivec3 offset;
        float weight = sweepTap(step, i, offset);
        mean += weight * max(0.0, dot(area, vec3(-offset)));
    }
    return mean > 0.0 ? projected / mean : 0.0;
}

// What a link carries along `direction` in the bounce `bounceNumber`. rgb: the light that its plates send along the
// direction, each sent share times sentScale, divided by the larger of 1 and the sum of those scaled shares. a: its
// pass share. `dark` is the share that the link neither passes nor fills with sent light. Every reader of a link's sent
// light (the source pass, the filter, the transfer from the coarser grid) reads it here.
vec4 linkLight(Link link, int direction, uint bounceNumber, out float dark)
{
    float showing = 0.0;
    vec3 shown = vec3(0);
    for (int i = 0; i < link.senders; ++i)
    {
        int k = link.bucket[i];
        float share = link.sent[i] * sentScale(vec3(volume.surfaces[k].areaNormal.xyz), direction);
        // A plate that faces away from the direction has the factor 0; skipping it saves its light's read.
        if (share <= 0.0)
            continue;
        showing += share;
        shown += share * outgoingLight(k, bounceNumber);
    }
    float scale = 1.0 / max(1.0, showing);
    dark = max(0.0, 1.0 - link.passing - showing * scale);
    return vec4(shown * scale, link.passing);
}

// The facts of a plate that the link pass writes in plateFacts. SeesItsReference: the plate's own place sees its cell's
// reference point with nothing stopping the path (passShare 1), the relation that #52's pixel read also uses.
// SendsOnALink: a link of the link store sends the plate's light.
const int SeesItsReferenceBit = 0;
const int SendsOnALinkBit = 8;

// The slot of the neighbor at `offset` (each component -1, 0 or 1) among a cell's 27 link store entries. The slot of the
// offset 0, 13, is reserved for the cell's own facts of #52.
int linkSlot(ivec3 offset)
{
    return (offset.x + 1) + 3 * (offset.y + 1) + 9 * (offset.z + 1);
}

// The link from the reference point of the neighbor at `offset` to the reference point of cell `c`. The link store holds
// packLink of it.
Link neighborLink(int level, ivec3 c, ivec3 offset)
{
    return linkBetween(level, c, vec3(offset) + CellReference, CellReference, min(offset, ivec3(0)),
                       max(offset, ivec3(0)), -1);
}

// The light that arrives along `direction` at the point `at` of cell `c` (cell widths from its lowest corner) through
// the tap at `offset`, from the reference point of the cell there: linkLight of the link between them, in its stored
// form. The bucket `reader` takes no part (-1 for none).
vec4 linkTo(int level, ivec3 c, vec3 at, ivec3 offset, int direction, uint bounceNumber, int reader, out float dark)
{
    Link link = storedForm(linkBetween(level, c, vec3(offset) + CellReference, at, min(offset, ivec3(0)),
                                       max(offset, ivec3(0)), reader));
    return linkLight(link, direction, bounceNumber, dark);
}

// The light along `direction` that enters the grid of `level` from the tap `outside` of the cell `inside`, from the next
// coarser grid: the coarse grid's light at the point where the straight path from the reference point of `outside` to
// that of `inside` enters the grid, read there through the links of the coarse cell that holds the point (linkTo). So a
// coarse plate outside this grid between the two cells takes part, and this grid's own plates take part through the
// tap's pass share. The outer grid has no coarser grid.
vec4 parentLight(int level, ivec3 outside, ivec3 inside, int direction, uint bounceNumber)
{
    if (level + 1 == Levels)
        return parentOutgoing(outside, level, direction);
    vec3 a = vec3(outside) + CellReference, b = vec3(inside) + CellReference;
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
