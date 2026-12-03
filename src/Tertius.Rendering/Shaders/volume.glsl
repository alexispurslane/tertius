// The directional light volume's buffer (volume_layout.glsl has the grids' shape).
// Each signed dominant-normal bucket sums geometry in units of 1/4096 of one cell face.
#include "volume_layout.glsl"
const float EmissionScale = 4.0;
const float NeutralSourceShare = 0.02;
// The color words of a cell face sum, in integers, products as small as area x weight x colored part, and one fragment
// adds up to about 256 area units. A faint tint's colored part of about 0.1 at the weight 0.02 gives 0.02 x 0.1 x 256,
// about half a step per fragment at one step per unit, so its wash would round away. 64 steps per unit keep about 33.
const float ReflectanceScale = 64.0;
// The steps per cell of a surface's place in its cell (SurfacePlaces). One fragment adds at least about 256
// area units, so a step of 1/256 cell keeps a single fragment's place to at most about 1/65536 cell.
const float SurfacePlaceScale = 256.0;
// Largest finite half-float value stored in packed field and tap entries, preventing overflow to Inf on Linux Vulkan.
const float MaxFieldValue = 65504.0;
// Largest face radiance stored in bounce (matches MaxRadiance in exposure.glsl).
const float MaxVolumeRadiance = 32256.0;
struct SurfaceBucket
{
    ivec4 areaNormal; // xyz oriented area vector, w area
    // The paint sums of the restraint (capturedPaint), in ReflectanceScale steps per unit of area x reflectance: rgb
    // area times the paints' weighted colored parts, w area times their gray levels.
    uvec4 color;
    // rgb holds one of two things, by pass. After the capture (volume_surface.frag): area times emission, as integers
    // at EmissionScale. After the outgoing pass (volume_outgoing.comp): area times total outgoing radiance, as float
    // bits, in every bucket with area. A raster write adds at least the 256 units of one sample's projected area, so a
    // bucket with nonzero emission words has area, and the restriction, bounce and source passes read only float bits.
    // w is unused.
    uvec4 source;
};
// THE TWO GROUPS OF A FACE (#93). A cell face sends, for each of its groups, the group's paint times the lamps' light at
// the group's place: the surfaces at rest in the lattice's frame (PreparedInstance.AtRest) and the movers. The class
// chooses the sample. Paint, cover and glow stay per face (SurfaceBucket). ARCHITECTURE.md ("Directional light volume")
// holds the model's reasons and its named misbehaviors.
struct SurfacePlaces
{
    // xyz the owned sums of area times the fragments' place in the cell along x, y and z, from the cell's low corner, in
    // SurfacePlaceScale steps per cell; w is unused. All three levels record owned sums, and volume_restrict.comp
    // restricts child owned sums into parent cells (leaving plain, movers and L0 owned unchanged).
    uvec4 owned;
    // The lasting surface's plain sums in the coarser grids: xyz area times place, as `owned`, and w the area, of every
    // fragment at rest. In the finest grid every capture weight is 1, so the lasting surface is the owned sums less the
    // movers' (lastingSums), and these words stay 0 there.
    uvec4 plain;
    // xyz the same fragments' sums of area times their outward normal; w is unused.
    ivec4 plainNormal;
    // The movers' group: the owned sums of the fragments that are not at rest. xyz area times place, as `owned`, and w
    // the area; xyz area times outward normal; and the paint, as SurfaceBucket.color, a part of it.
    uvec4 movers;
    ivec4 moversNormal;
    uvec4 moversPaint;
};
// The direct light of one group of a cell face (volume_shade.frag): `total` falls on a unit white diffuse surface, and
// gray paint keeps `grayKept` of it, judged lamp by lamp (grayPaintKeeps). Both are radiance in rgb, and w is unused.
struct FaceLight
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
    vec4 grids[Levels];                         // lowest corner relative to the camera (m), cell width (m)
    uvec4 stats;                                // x lighting evaluations
    SurfaceBucket surfaces[CellCount * 6];      // 48 B each, offset 64
    SurfacePlaces surfacePlaces[CellCount * 6]; // 96 B each, offset 4,038,976
    uint occupancy[CellCount * 2];              // 64-bit 4x4x4 sub-voxel bitmask per cell, offset 12,116,800
    FaceLight lastingLight[CellCount * 6];      // 32 B each, offset 12,228,992
    FaceLight moversLight[CellCount * 6];       // 32 B each, offset 14,921,600
    uint visMask[CellCount * 6];                // 27-bit face-to-neighbor visibility mask, offset 17,614,208
    uvec2 taps[CellCount * Taps];               // passShare + vis sides + top-2 corner hits, offset 17,950,784
    uvec2 field[CellCount * Directions];        // half4 cell-center directional light field, offset 20,979,968
    vec4 bounce[CellCount * 6];                 // bounce-1 face radiance (rad1.rgb, 0), offset 24,570,112
    vec4 filtered[CellCount * 12];              // directional diffuse and broad specular integrals, offset 25,916,416
}
volume;

uvec2 packHalf4(vec4 v)
{
    vec4 clamped = clamp(v, vec4(0.0), vec4(MaxFieldValue));
    return uvec2(packHalf2x16(clamped.rg), packHalf2x16(clamped.ba));
}

vec4 unpackHalf4(uvec2 packed)
{
    return vec4(unpackHalf2x16(packed.x), unpackHalf2x16(packed.y));
}

vec4 fieldOf(uvec2 packed)
{
    return unpackHalf4(packed);
}

bool occupied(int level, ivec3 voxel)
{
    int maxVox = sideOf(level) * 4;
    if (any(lessThan(voxel, ivec3(0))) || any(greaterThanEqual(voxel, ivec3(maxVox))))
        return false;
    ivec3 cell = voxel >> 2;
    ivec3 q = voxel & 3;
    uint bit = uint(q.x + 4 * q.y + 16 * q.z);
    int base = (firstCellOf(level) + cellIndex(level, cell)) * 2;
    return (volume.occupancy[base + int(bit >> 5)] & (1u << (bit & 31u))) != 0u;
}

// Whether any of the 8 inner sub-voxels {1, 2}^3 around the cell center is occupied.
bool centerOccupied(int globalCell)
{
    int base = globalCell * 2;
    return ((volume.occupancy[base] & 0x06600000u) | (volume.occupancy[base + 1] & 0x00000660u)) != 0u;
}

// Captured centroid of cell face `k` in its grid's cell coordinates.
vec3 faceCentroid(int k, ivec3 c, int area)
{
    vec3 local = clamp(vec3(volume.surfacePlaces[k].owned.xyz) / (SurfacePlaceScale * max(float(area), 1.0)), vec3(0.0), vec3(1.0));
    return vec3(c) + local;
}

// Clamped outgoing radiance of cell face `k` for bounce 0 (direct + emission) or bounce 1.
vec3 faceRadiance(int k, int area, uint bounceNumber)
{
    vec3 rad = bounceNumber != 0u ? volume.bounce[k].rgb : uintBitsToFloat(volume.surfaces[k].source.rgb) / max(float(area), 1.0);
    return clamp(rad, vec3(0.0), vec3(MaxFieldValue));
}

// 3D DDA segment visibility test in `level` sub-voxel coordinates against `occupancy`.
bool gridSegmentClear(int level, vec3 aVox, vec3 bVox)
{
    vec3 w = bVox - aVox;
    if (dot(w, w) <= 1e-12)
        return !occupied(level, ivec3(floor(aVox)));
    float t = 0.0;
    for (int step = 0; step < 24; ++step)
    {
        if (t >= 1.0)
            return true;
        vec3 pos = aVox + (t + 1e-5) * w;
        ivec3 lv = ivec3(floor(pos));
        if (occupied(level, lv))
            return false;
        float next = 1.0;
        for (int axis = 0; axis < 3; ++axis)
        {
            if (abs(w[axis]) > 1e-6)
            {
                float bound = float(lv[axis] + (w[axis] > 0.0 ? 1 : 0));
                float cand = (bound - aVox[axis]) / w[axis];
                if (cand > t)
                    next = min(next, cand);
            }
        }
        if (next >= 1.0)
            return true;
        t = max(next, t + 1e-5);
    }
    return t >= 1.0;
}

// Packs Design P2 per-tap visibility and top-2 corner/boundary hits into 64 bits:
// tap.x: [0..15] unorm16 passShare, [16..21] visSides, [22..23] hit0/1 inParent, [24..31] unorm8 hit0Frac
// tap.y: [0..7] hit0Code (0..161 or 255), [8..15] hit1Code, [16..23] unorm8 hit1Frac, [24..31] 0
uvec2 packTap(
    float passShare,
    uint visSides,
    uint hit0Code,
    float hit0Frac,
    bool hit0InParent,
    uint hit1Code,
    float hit1Frac,
    bool hit1InParent
)
{
    uint passWord = uint(round(clamp(passShare, 0.0, 1.0) * 65535.0)) & 0xffffu;
    uint frac0Word = uint(round(clamp(hit0Frac, 0.0, 1.0) * 255.0)) & 0xffu;
    uint frac1Word = uint(round(clamp(hit1Frac, 0.0, 1.0) * 255.0)) & 0xffu;
    uint x = passWord |
             ((visSides & 0x3fu) << 16u) |
             (hit0InParent ? (1u << 22u) : 0u) |
             (hit1InParent ? (1u << 23u) : 0u) |
             (frac0Word << 24u);
    uint y = (hit0Code & 0xffu) | ((hit1Code & 0xffu) << 8u) | (frac1Word << 16u);
    return uvec2(x, y);
}

float tapPassShare(uvec2 tap)
{
    return float(tap.x & 0xffffu) * (1.0 / 65535.0);
}

uint tapVisSides(uvec2 tap)
{
    return (tap.x >> 16u) & 0x3fu;
}

bool tapHitInParent(uvec2 tap, int h)
{
    return ((tap.x >> uint(22 + h)) & 1u) != 0u;
}

float tapHitFrac(uvec2 tap, int h)
{
    return float(h == 0 ? (tap.x >> 24u) : ((tap.y >> 16u) & 0xffu)) * (1.0 / 255.0);
}

uint tapHitCode(uvec2 tap, int h)
{
    return (tap.y >> uint(8 * h)) & 0xffu;
}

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
// the returned weight times the tapped light of the cell at `offset` from it. Each tap lies one cell back along the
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
// What one captured fragment adds to the place sums of SurfacePlaces: its area (the units of areaNormal) times its place
// in the cell, from 0 at the cell's low corner to 1 at its high corner along each axis.
uvec3 surfacePlaceWords(float area, vec3 local)
{
    return uvec3(round(area * clamp(local, 0.0, 1.0) * SurfacePlaceScale));
}
// The plain sums of the lasting surface of the cell face `k` (bucketIndex): its area in w, and xyz its area times its
// place, in SurfacePlaces' units. The finest grid's owned sums are plain, so there the lasting surface is the owned sums
// less the movers'.
vec4 lastingSums(int k, out vec3 normalSums)
{
    SurfacePlaces places = volume.surfacePlaces[k];
    if (levelOfCell(k / 6) > 0)
    {
        normalSums = vec3(places.plainNormal.xyz);
        return vec4(places.plain);
    }
    ivec4 owned = volume.surfaces[k].areaNormal;
    normalSums = vec3(owned.xyz - places.moversNormal.xyz);
    return vec4(vec3(places.owned.xyz - places.movers.xyz), float(owned.w - int(places.movers.w)));
}
// The two groups of a face (THE TWO GROUPS OF A FACE, above).
const int LastingGroup = 0;
const int MoversGroup = 1;
// The paint of one group of the cell face `k`, in SurfaceBucket.color's units: the movers' own sums, and the face's
// paint less those for the lasting group. Both hold only before the restriction adds a finer grid's paint to a parent
// face; the shading and the outgoing passes run before it.
uvec4 groupPaint(int k, int group)
{
    uvec4 movers = volume.surfacePlaces[k].moversPaint;
    return group == MoversGroup ? movers : volume.surfaces[k].color - movers;
}
bool holdsPaint(uvec4 paint)
{
    return any(notEqual(paint, uvec4(0)));
}
// Where the shading pass evaluates one group of the cell face `k`: the place in its cell, from 0 at the cell's low
// corner to 1 at its high corner along each axis, and the normal as a sum of area times normal.
struct GroupSurface
{
    vec3 place;
    vec3 normalSums;
};
GroupSurface groupSurface(int k, int group)
{
    vec3 normalSums;
    vec4 sums;
    if (group == MoversGroup)
    {
        SurfacePlaces places = volume.surfacePlaces[k];
        sums = vec4(places.movers);
        normalSums = vec3(places.moversNormal.xyz);
    }
    else
        sums = lastingSums(k, normalSums);
    return GroupSurface(sums.xyz / (SurfacePlaceScale * max(sums.w, 1.0)), normalSums);
}
// Whether the cell face `k` reflects direct light: the paint sums of its own captured surface are not zero.
bool reflectsDirectLight(int k)
{
    return any(notEqual(volume.surfaces[k].color, uvec4(0)));
}

// THE SHARE (#75): the part of the light at a place that a level gives, from 0 to 1, before the coarser levels give the
// rest. `p` is the place in the level's cells, and the camera stands at -grid.xyz / grid.w.
float shareAt(int level, vec4 grid, vec3 p, float readSpan)
{
    vec3 offset = abs(p + grid.xyz / grid.w);
    return clamp(0.5 * float(sideOf(level)) - readSpan - max(offset.x, max(offset.y, offset.z)), 0.0, 1.0);
}
float cellShare(int level, vec4 grid, vec3 p)
{
    return shareAt(level, grid, p, 0.0);
}
float readShare(int level, vec4 grid, vec3 p)
{
    return shareAt(level, grid, p, 1.5);
}

vec4 parentOutgoing(ivec3 c, int level, int direction)
{
    if (level + 1 == Levels)
        return vec4(0, 0, 0, 1);
    vec4 grid = volume.grids[level], larger = volume.grids[level + 1];
    vec3 world = grid.xyz + (vec3(c) + 0.5) * grid.w;
    ivec3 coarse = clamp(ivec3(floor((world - larger.xyz) / larger.w)), 0, sideOf(level + 1) - 1);
    return fieldOf(volume.field[fieldIndex(level + 1, direction, cellIndex(level + 1, coarse))]);
}

// The positive and negative axial lobes are weighted continuously on the unit sphere.
vec4 volumeLobes(int first, vec3 n)
{
    vec3 weights = n * n;
    return weights.x * volume.filtered[first + int(n.x < 0.0)] +
           weights.y * volume.filtered[first + 2 + int(n.y < 0.0)] +
           weights.z * volume.filtered[first + 4 + int(n.z < 0.0)];
}

bool localOccAt(uvec2 occ[8], ivec3 lv)
{
    if (any(lessThan(lv, ivec3(0))) || any(greaterThanEqual(lv, ivec3(8))))
        return false;
    ivec3 rc = lv >> 2;
    ivec3 q = lv & 3;
    int ci = rc.x + 2 * rc.y + 4 * rc.z;
    uint bit = uint(q.x + 4 * q.y + 16 * q.z);
    uint word = bit < 32u ? occ[ci].x : occ[ci].y;
    return (word & (1u << (bit & 31u))) != 0u;
}

bool localSegmentClear(uvec2 occ[8], vec3 aVox, vec3 bVox)
{
    vec3 w = bVox - aVox;
    if (dot(w, w) <= 1e-12)
        return !localOccAt(occ, ivec3(floor(aVox)));
    float t = 0.0;
    for (int step = 0; step < 24; ++step)
    {
        if (t >= 1.0)
            return true;
        vec3 pos = aVox + (t + 1e-5) * w;
        ivec3 lv = ivec3(floor(pos));
        if (localOccAt(occ, lv))
            return false;
        float next = 1.0;
        for (int axis = 0; axis < 3; ++axis)
        {
            if (abs(w[axis]) > 1e-6)
            {
                float bound = float(lv[axis] + (w[axis] > 0.0 ? 1 : 0));
                float cand = (bound - aVox[axis]) / w[axis];
                if (cand > t)
                    next = min(next, cand);
            }
        }
        if (next >= 1.0)
            return true;
        t = max(next, t + 1e-5);
    }
    return t >= 1.0;
}

bool localSegmentClearUntil(uvec2 occ[8], vec3 aVox, vec3 bVox, ivec3 stopVox)
{
    vec3 w = bVox - aVox;
    if (dot(w, w) <= 1e-12)
        return true;
    float t = 0.0;
    for (int step = 0; step < 24; ++step)
    {
        if (t >= 1.0)
            return true;
        vec3 pos = aVox + (t + 1e-5) * w;
        ivec3 lv = ivec3(floor(pos));
        if (all(equal(lv, stopVox)))
            return true;
        if (localOccAt(occ, lv))
            return false;
        float next = 1.0;
        for (int axis = 0; axis < 3; ++axis)
        {
            if (abs(w[axis]) > 1e-6)
            {
                float bound = float(lv[axis] + (w[axis] > 0.0 ? 1 : 0));
                float cand = (bound - aVox[axis]) / w[axis];
                if (cand > t)
                    next = min(next, cand);
            }
        }
        if (next >= 1.0)
            return true;
        t = max(next, t + 1e-5);
    }
    return t >= 1.0;
}

// Visibility mask over the 8 trilinear corner cells [base, base + 1] of `level` from surface point `p` (in level cells)
// with unit `geometricNormal`. Loads the 8 cells' occupancy into registers once, marches 1 local 3D DDA ray per corner
// from 1 sub-voxel off the surface, retries at half a sub-voxel, then falls back to strictly in-front corners with an
// unoccupied front center sub-voxel whose reverse segment reaches `st`'s sub-voxel unblocked before returning 0.
uint cornerSeenMask(int level, ivec3 base, vec3 p, vec3 geometricNormal)
{
    int last = sideOf(level) - 1;
    int levelFirst = firstCellOf(level);
    uvec2 occ[8];
    uint anyOcc = 0u;
    for (int i = 0; i < 8; ++i)
    {
        ivec3 corner = ivec3(i & 1, (i >> 1) & 1, i >> 2);
        ivec3 cellCoord = min(base + corner, ivec3(last));
        int ob = (levelFirst + cellIndex(level, cellCoord)) * 2;
        uvec2 bits = uvec2(volume.occupancy[ob], volume.occupancy[ob + 1]);
        occ[i] = bits;
        anyOcc |= bits.x | bits.y;
    }
    if (anyOcc == 0u)
        return 0xffu;

    float insetCells = CaptureInset / volume.grids[level].w;
    vec3 stVox = 4.0 * (p + (0.25 + insetCells) * geometricNormal - vec3(base));
    uint seen = 0u;
    for (int i = 0; i < 8; ++i)
    {
        ivec3 corner = ivec3(i & 1, (i >> 1) & 1, i >> 2);
        ivec3 cellCoord = min(base + corner, ivec3(last));
        vec3 targetVox = 4.0 * (vec3(cellCoord - base) + 0.5);
        if (localSegmentClear(occ, stVox, targetVox))
            seen |= 1u << i;
    }
    if (seen != 0u)
        return seen;

    vec3 stMidVox = 4.0 * (p + (0.125 + insetCells) * geometricNormal - vec3(base));
    for (int i = 0; i < 8; ++i)
    {
        ivec3 corner = ivec3(i & 1, (i >> 1) & 1, i >> 2);
        ivec3 cellCoord = min(base + corner, ivec3(last));
        vec3 targetVox = 4.0 * (vec3(cellCoord - base) + 0.5);
        if (localSegmentClear(occ, stMidVox, targetVox))
            seen |= 1u << i;
    }
    if (seen != 0u)
        return seen;

    ivec3 stopVox = ivec3(floor(stVox));
    ivec3 qFront = ivec3(greaterThanEqual(geometricNormal, vec3(0.0))) + 1;
    uint frontBit = uint(qFront.x + 4 * qFront.y + 16 * qFront.z);
    uint frontMask = 1u << (frontBit & 31u);
    for (int i = 0; i < 8; ++i)
    {
        ivec3 corner = ivec3(i & 1, (i >> 1) & 1, i >> 2);
        ivec3 cellCoord = min(base + corner, ivec3(last));
        if (dot(vec3(cellCoord) + 0.5 - p, geometricNormal) <= 0.0)
            continue;
        uint word = frontBit < 32u ? occ[i].x : occ[i].y;
        if ((word & frontMask) != 0u)
            continue;
        vec3 targetVox = 4.0 * (vec3(cellCoord - base) + 0.5);
        if (localSegmentClearUntil(occ, targetVox, stVox, stopVox))
            seen |= 1u << i;
    }
    return seen;
}

// Reads visibility-masked trilinear diffuse and/or glossy lobes at `p` (in `level` cells), standing off 0.45 cells
// along `geometricNormal`. Callers pass compile-time booleans so unused lobe lookups fold away.
void volumeSampleLobes(
    int level,
    vec3 p,
    vec3 geometricNormal,
    bool wantDiffuse,
    vec3 diffuseDir,
    bool wantGlossy,
    vec3 glossyDir,
    out vec4 diffuse,
    out vec4 glossy
)
{
    int last = sideOf(level) - 1;
    vec3 local = clamp(p + 0.45 * geometricNormal - 0.5, 0.0, float(last));
    ivec3 base = ivec3(floor(local));
    vec3 f = fract(local);
    uint mask = cornerSeenMask(level, base, p, geometricNormal);
    diffuse = vec4(0.0);
    glossy = vec4(0.0);
    if (mask == 0u)
        return;
    if (mask != 0xffu)
        f = clamp(f, vec3(1e-4), vec3(1.0 - 1e-4));
    float wSum = 0.0;
    for (int i = 0; i < 8; ++i)
    {
        if ((mask & (1u << i)) == 0u)
            continue;
        ivec3 corner = ivec3(i & 1, (i >> 1) & 1, i >> 2);
        vec3 w = mix(1.0 - f, f, vec3(corner));
        float weight = w.x * w.y * w.z;
        int first = (firstCellOf(level) + cellIndex(level, min(base + corner, ivec3(last)))) * 12;
        if (wantDiffuse)
            diffuse += weight * volumeLobes(first, diffuseDir);
        if (wantGlossy)
            glossy += weight * volumeLobes(first + 6, glossyDir);
        wSum += weight;
    }
    if (wSum > 0.0)
    {
        float invW = 1.0 / wSum;
        if (wantDiffuse)
            diffuse *= invW;
        if (wantGlossy)
            glossy *= invW;
    }
}

// THE RESTRAINT (issue #42): how much of each surface's bounce light the volume keeps.
vec4 colorSplit(vec3 c)
{
    float gray = min(c.r, min(c.g, c.b));
    return vec4(c - gray, gray);
}

float restraintWeight(vec4 split)
{
    float colored = max(split.r, max(split.g, split.b));
    float peak = colored + split.w;
    float ramp = min(1.0, pow((peak > 0.0 ? colored / peak : 0.0) / 0.78, 3.0));
    return mix(NeutralSourceShare, 1.0, ramp);
}

vec3 grayPaintKeeps(vec3 light)
{
    vec4 split = colorSplit(light);
    return restraintWeight(split) * split.rgb + NeutralSourceShare * split.w;
}

vec4 capturedPaint(vec3 paint)
{
    vec4 split = colorSplit(paint);
    return ReflectanceScale * vec4(restraintWeight(split) * split.rgb, split.w);
}

vec3 reflectedLight(uvec4 color, vec3 light, vec3 grayKept)
{
    vec4 sums = vec4(color);
    return (sums.rgb * light + sums.w * grayKept) / ReflectanceScale;
}
