// The directional light volume's buffer (volume_layout.glsl has the grids' shape).
// A plane's area sums count 4096 units per cell face, 256 per column of the capture.
#include "volume_layout.glsl"
const float EmissionScale = 4.0;
// THE TURNED LINES: the parts per axis of each far cone (ShaderConstants.FarLightPartsPerAxis), the parts of a cone, and
// the most parts that the buffer holds.
layout(constant_id = 17) const int farPartsPerAxis = 1;
const int FarParts = farPartsPerAxis * farPartsPerAxis;
const int MaxFarParts = 9;
// THE RESTRAINT's share of a gray level (restraintWeight): 1 since #191, so every surface keeps its whole bounce.
const float NeutralSourceShare = 1.0;
// The paint words of a look (THE PLANES' LOOK) sum, in integers, products as small as area x weight x colored part, and
// one column adds up to about 256 area units. Before #191 a faint tint's colored part of about 0.1 kept the weight 0.02:
// 0.02 x 0.1 x 256, about half a step per column at one step per unit, so its wash would round away. 64 steps per unit
// kept about 33.
const float ReflectanceScale = 64.0;
// Largest finite half-float value stored in packed field and tap entries, preventing overflow to Inf on Linux Vulkan.
const float MaxFieldValue = 65504.0;
// Largest plane radiance stored in bounce (matches MaxRadiance in exposure.glsl).
const float MaxVolumeRadiance = 32256.0;
// THE PLANE'S SURFACE (#171, the one plane model of #168). Each plane that the reduce pass keeps (THE PLANES) is a cell's
// one record of the surfaces in its bin: the lamps light it at its own place, it sends its light into the sweeps, and
// bounce 1 lights it again. The reduce pass writes the record of each kept plane slot from the plane's bin (THE BINS) and
// the bin's movers' shape (THE PLANES' LOOK); the record of an empty slot is stale, and every reader stops at the first
// empty slot or tests the slot's mask first. All the sums are in area units, 4096 per cell face.
struct PlaneSurface
{
    vec4 areaNormal;   // xyz the surfaces' sum of area times outward normal, w their area: both groups
    vec4 place;        // xyz the surfaces' mean place, from 0 at the cell's low corner to 1 at its high corner; it can lie
                       // outside the cell for a bin of bit samples alone (THE BINS), so the readers clamp it
    vec4 moversPlace;  // xyz the movers' mean place, as `place`, w the movers' area
    vec4 moversNormal; // xyz the movers' sum of area times outward normal
};
// The direct light of one group of a plane (volume_shade.frag): `total` falls on a unit white diffuse surface, and gray
// paint keeps `grayKept` of it, judged lamp by lamp (grayPaintKeeps). Both are radiance in rgb, and w is unused.
struct GroupLight
{
    vec4 total;
    vec4 grayKept;
};
// The far light of one part of a direction's cone that arrives through one face of the far store, one of its sums (THE
// FACES' SUMS).
struct FaceSum
{
    vec4 shown;   // rgb the sum that the last draw showed, w of the cone's light the solid angle that the sum covers
    vec3 target;  // the sum of the face's latest capture
    uint endDraw; // the last draw of the move from `shown` to `target` (face_ease.glsl)
};
// The planes that each cell keeps (THE PLANES).
const int PlanesPerCell = 6;
#ifndef VOLUME_SET
#define VOLUME_SET 3
#endif
#ifndef VOLUME_BINDING
#define VOLUME_BINDING 0
#endif
// Every per-plane array holds one entry per plane slot, at planeSlotIndex: PlanesPerCell slots per cell.
layout(set = VOLUME_SET, binding = VOLUME_BINDING, std430) VOLUME_ACCESS buffer LightGrid
{
    vec4 grids[Levels];                                // lowest corner relative to the camera (m), cell width (m)
    uvec4 stats;                                       // x lighting evaluations
    PlaneSurface planeSurfaces[CellCount * PlanesPerCell]; // 64 B each (THE PLANE'S SURFACE), offset 64
    vec4 planeSent[CellCount * PlanesPerCell];         // rgb area times bounce-0 outgoing radiance, offset 5,385,280
    uvec2 planes[CellCount * PlanesPerCell];           // six packed planes per cell (THE PLANES), offset 6,731,584
    GroupLight lastingLight[CellCount * PlanesPerCell]; // 32 B each, offset 7,404,736
    GroupLight moversLight[CellCount * PlanesPerCell];  // 32 B each, offset 10,097,344
    uint visMask[CellCount * PlanesPerCell];           // SoA [slot * CellCount + cell] 27-bit visibility mask, offset 12,789,952
    uvec2 taps[CellCount * Taps];                      // SoA [slot * CellCount + cell] transfer packs, offset 13,126,528
    uvec4 sweepPrep[CellCount * Directions];           // packed emit + parent weight + 4 tap weights, offset 16,155,712
    uvec2 field[CellCount * Directions];               // half4 cell-center directional light field, offset 23,336,000
    vec4 bounce[CellCount * PlanesPerCell];            // bounce-1 plane radiance (rad1.rgb, 0), offset 26,926,144
    vec4 filtered[CellCount * 12];                     // directional diffuse and broad specular integrals, offset 28,272,448
    uint fieldPoints[CellCount];                       // each cell's field point (THE FIELD POINT), offset 30,965,056
    uint planeCenters[CellCount * 3];                  // the planes' center masks (THE PLANES), offset 31,021,152
    uint looks[CellCount * 378];                       // the bins' looks and movers' shapes, 3 blocks × 18 bins × 7 words (THE PLANES' LOOK), offset 31,189,440
    uint planeLooks[CellCount * 84];                   // the planes' looks, 6 planes × 2 groups × 7 words (THE PLANES' LOOK), offset 52,393,728
    vec4 borderLight[Directions * MaxFarParts * 12];   // rgb the far light of each part of each direction's cone on each lobe, w 1 while the border carries it (THE FAR LOBES), offset 57,105,792
    vec4 snapHistory[MaxSide * MaxSide * MaxSide * 12]; // the outer grid's lobes that the last frame showed (THE SNAP BLEND), offset 57,161,088
    uvec2 restPlanes[CellCount * PlanesPerCell];       // each slot's plane of its surfaces at rest alone (THE GROUPS' PLANES), offset 58,280,832
    uint moverPlanes[CellCount * 27];                  // the planes of each cell's movers alone, 8 planes × 3 words, then each cell's 6 center masks of the surfaces at rest, stale in a cell without movers, offset 58,953,984
    uvec2 moverTaps[CellCount * Taps];                 // what the movers do to each tap, stale in a tap without TapMoversBit, offset 60,468,576
    uvec2 moversRadiance[CellCount * PlanesPerCell * 2]; // half3 radiance of each slot's movers for bounce 0, then bounce 1, stale without movers, offset 63,497,760
    uint moverList[8 + CellCount * 13 + ListedBorderTaps]; // the taps near movers (THE MOVERS' BUNDLE in volume_movers.glsl), offset 64,844,064: the dispatch's x, y, z and count of volume_movers.comp, the same of volume_movers_border.comp, then each list's taps
    FaceSum faceSums[Directions * MaxFarParts * 21];   // 32 B each, 3 faces × 7 sums per part of each direction's cone (THE FACES' SUMS), offset 65,765,760
    vec4 coneLight[Directions * MaxFarParts];          // rgb the mean far light of each part of each direction's cone at the eye, w its solid angle (THE FAR LOBES), offset 65,959,296
    vec4 farLines[Directions * MaxFarParts];           // each part's line: x, y its sweep's shifts, z its share of the cone's solid angle (THE TURNED LINES), offset 65,963,904
    uvec2 farField[CellCount * Directions];            // half4 the far light at each cell, indexed as field (THE FAR FIELD), offset 65,968,512
    uvec2 farWindow[CellCount * 12 * MaxFarParts];     // half4 the far lobes of each cell's last frames, by the cell's place in its grid's ring (THE FAR WINDOW), offset 69,558,656
    vec4 farWindowSums[CellCount * 12];                // the sum of each lobe's window, indexed as the window's slot 0 (THE FAR WINDOW), offset 81,675,392
    uint borderTaps[];                                 // cell | slot << 16 of each tap of volume_source_border.comp, offset 84,368,000
}
volume;

// The index of plane slot `slot` of the global cell `globalCell` in every per-plane array.
int planeSlotIndex(int globalCell, int slot)
{
    return globalCell * PlanesPerCell + slot;
}

// THE BINS (#146): the capture (volume_capture.comp) and the restriction (volume_restrict.comp) sum each cell's surfaces
// into 18 bins, 6 signed facings times 3 thirds of the cell along the facing's axis, from which the reduce pass
// (volume_planes.comp) fits the cell's planes (THE PLANES). A bin is BinWords words at ((cell × 18 + bin) × 8): [0] the
// area, in 256 steps per column of 1/16 of a cell face; [1..3] the sums of area times the outward normal, at
// BinNormalScale steps per unit of area; [4..6] the sums of area times the place in the cell from its low corner, at
// BinPlaceScale steps per cell; [7] two 4 × 4 masks of the columns across the facing's axis: in bits 0 to 15 the touch
// mask, the columns that the surfaces cross, and in bits 16 to 31 the center mask, the columns whose centers they cover
// (THE TWO MASKS). The bins live from the capture to the reduce pass, and they share the
// memory of the sweep's prepared words and the field, which only later passes of the same frame write
// (LightVolumePass.BinsOffset). The masks of the surfaces at rest lie in [7], and the movers' masks, in the same layout,
// in a word per bin after all the bins, from MoversMaskWords.
const int BinsPerCell = 18;
const int BinWords = 8;
const int HeightBins = 3;
const int MoversMaskWords = CellCount * BinsPerCell * BinWords;
const float BinNormalScale = 256.0;
const float BinPlaceScale = 256.0;
#ifdef VOLUME_BINS
layout(set = VOLUME_SET, binding = VOLUME_BINDING, std430) VOLUME_ACCESS buffer LightBins
{
    layout(offset = 16155712) uint binWords[];
}
volumeBins;
#endif

// THE PLANES' LOOK (#170 and #171, the one plane model #168). Each plane that the reduce pass keeps carries the look of
// its bin's surfaces, per group: the surfaces at rest in the lattice's frame (group 0, PreparedInstance.AtRest) and the
// movers (group 1). A group's look is LookWords words: [0..3] its paint (capturedPaint), and [4..6] its glow, area times
// emission at EmissionScale. Each bin also sums the movers' shape, the bin's words of its movers' samples: [0] their area,
// [1..3] their area times outward normal and [4..6] their area times place, in the units of THE BINS. So each group of a
// plane has its own place and normal (THE TWO GROUPS): the movers' from the movers' shape, and the lasting group's from
// the bin's shape less the movers'. The bins' looks and shapes are the capture's scratch, and the reduce pass makes the
// product:
// - The capture adds a column's look only together with its area, at the weight 1: a coarser level captures only the
//   samples outside the finer grid's box, and the restriction fills the box from the finer grid's bins whole, so every
//   level's bins hold each surface once. A column's look is the paint and glow of its sample, and binColumn adds it to
//   the bin of the column's main sample, where the column adds its area. A column's bit samples, which add an area of 1
//   to the other cells that it crosses, add no look. A mover's every sample adds its shape words to the movers' shape
//   too, so the lasting group's shape is exactly the samples at rest.
// - The restriction carries a child bin's look and movers' shape only with its shape: to the parent bin that takes the
//   shape, at the shape's weight, a quarter.
// - The reduce pass copies the look of each kept plane's bin into volume.planeLooks and writes the plane's surface
//   (THE PLANE'S SURFACE) from the bin's shape and its movers' shape. Then it zeroes the look and the movers' shape of
//   every bin with area. A dropped bin's look goes with its shape, and no plane carries it: its light is lost, which
//   can open no leak.
// So a bin without area holds no look and no movers' shape at every point of the frame (the look's invariant, checked by
// LightVolumePass.AssertLookInvariant, a test hook), and the reduce pass leaves them 0 for the next frame's capture
// without a fill of the 21 MB. A frame that stops before the reduce pass, at a test hook, has the next frame fill them
// (LightVolumePass.StartFrame).
//
// The bins' looks live in volume.looks in three blocks, block-major: the looks of the group at rest of every bin of every
// cell, then those of the movers, then the movers' shapes, so that the rest cache's slots hold the group at rest in the
// same layout. They must be 0 at the start of each frame, so they share no memory. A plane's look lies at
// planeLookIndex, its two groups one after the other; the look of an empty plane slot is stale.
const int LookWords = 7;
const int LookGroups = 2;
// The block of volume.looks that holds the bins' movers' shapes.
const int MoversShapeBlock = 2;
const int LookBlocks = 3;
int lookIndex(int block, int cell, int bin)
{
    return ((block * CellCount + cell) * BinsPerCell + bin) * LookWords;
}
int planeLookIndex(int cell, int slot)
{
    return (cell * PlanesPerCell + slot) * LookGroups * LookWords;
}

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

int visMaskIndexOf(int slot, int globalCell)
{
    return slot * CellCount + globalCell;
}

int tapIndexOf(int slot, int globalCell)
{
    return slot * CellCount + globalCell;
}

// The place of plane slot `k` (planeSlotIndex) of the cell `c`, in cells of its level from the level's low corner: the
// mean place of the plane's surfaces (THE PLANE'S SURFACE), in the cell.
vec3 planePlaceOf(int k, ivec3 c)
{
    return vec3(c) + clamp(volume.planeSurfaces[k].place.xyz, vec3(0.0), vec3(1.0));
}

// The clamped outgoing radiance of plane slot `k`, whose area is `area`, for bounce 0 (direct light and glow) or bounce 1.
vec3 planeRadiance(int k, float area, uint bounceNumber)
{
    vec3 rad = bounceNumber != 0u ? volume.bounce[k].rgb : volume.planeSent[k].rgb / max(area, 1.0);
    return clamp(rad, vec3(0.0), vec3(MaxFieldValue));
}

// Packs a tap (THE TAPS in volume_source.comp) into 64 bits: its pass share, the slots of the source cell's planes that
// see the tap's cell, and its hit, the plane that its line met and whose light the tap takes as its cover:
// tap.x: [0..15] unorm16 passShare, [16..21] visSides, [22] hit in the coarser level, [24..31] unorm8 hitFrac
// tap.y: [0..7] hitCode (tapVectorIndex * 6 + slot, or 255 for no hit), [8] separated (TapSeparatedBit), [9..14] the
// hidden slots of the source cell (tapHiddenSides), [15..31] 0
uvec2 packTap(float passShare, uint visSides, uint hitCode, float hitFrac, bool hitInParent)
{
    uint passWord = uint(round(clamp(passShare, 0.0, 1.0) * 65535.0)) & 0xffffu;
    uint fracWord = uint(round(clamp(hitFrac, 0.0, 1.0) * 255.0)) & 0xffu;
    uint x = passWord | ((visSides & 0x3fu) << 16u) | (hitInParent ? (1u << 22u) : 0u) | (fracWord << 24u);
    return uvec2(x, hitCode & 0xffu);
}

// What the movers do to a tap (THE MOVERS' BUNDLE in volume_movers.glsl), in 64 bits: the share of the tap's bundle that no
// mover stops, unorm10 in x [0..9], the share of the source cell's planes that movers of that cell hide from the tap, unorm6
// in x [10..15], and up to three planes that stop the rest, 16 bits each from x [16..31]: the share of the bundle that the
// plane stops in 7 bits, then 9 bits of its place: a hit code as packTap's, plus 162 in the coarser level.
const int MoverTapStops = 3;
const uint HitInParent = 162u; // what a place in the coarser level adds to its hit code: 27 cells × 6 planes
struct MoverStop
{
    int code;
    bool inParent;
    float share;
};
uint packMoverStop(MoverStop stop)
{
    return uint(round(clamp(stop.share, 0.0, 1.0) * 127.0)) | ((uint(stop.code) + (stop.inParent ? HitInParent : 0u)) << 7u);
}
uvec2 packMoverTap(float pass, float hidden, MoverStop stops[MoverTapStops])
{
    return uvec2(uint(round(clamp(pass, 0.0, 1.0) * 1023.0)) | (uint(round(clamp(hidden, 0.0, 1.0) * 63.0)) << 10u)
                     | (packMoverStop(stops[0]) << 16u),
                 packMoverStop(stops[1]) | (packMoverStop(stops[2]) << 16u));
}
float moverTapPass(uvec2 movers) { return float(movers.x & 0x3ffu) * (1.0 / 1023.0); }
float moverTapHidden(uvec2 movers) { return float((movers.x >> 10u) & 0x3fu) * (1.0 / 63.0); }
MoverStop moverTapStop(uvec2 movers, int i)
{
    uint word = i == 0 ? movers.x >> 16u : i == 1 ? movers.y & 0xffffu : movers.y >> 16u;
    uint place = (word >> 7u) & 0x1ffu;
    return MoverStop(int(place % HitInParent), place >= HitInParent, float(word & 0x7fu) * (1.0 / 127.0));
}

// The bit of tap.x that marks a tap whose light movers stop in part: volume.moverTaps then holds how.
const uint TapMoversBit = 1u << 23u;

// A tap that passes whole and takes no plane's light: packTap(1.0, 0u, 255u, 0.0, false).
const uvec2 ClearTap = uvec2(0x0000ffffu, 0x000000ffu);

float tapPassShare(uvec2 tap)
{
    return float(tap.x & 0xffffu) * (1.0 / 65535.0);
}

uint tapVisSides(uvec2 tap)
{
    return (tap.x >> 16u) & 0x3fu;
}

bool tapHitInParent(uvec2 tap)
{
    return ((tap.x >> 22u) & 1u) != 0u;
}

float tapHitFrac(uvec2 tap)
{
    return float(tap.x >> 24u) * (1.0 / 255.0);
}

uint tapHitCode(uvec2 tap)
{
    return tap.y & 0xffu;
}

// The bit of tap.y that marks a closed tap as separated (THE SEPARATED TAP, volume_separation.comp). packTap writes
// it 0.
const uint TapSeparatedBit = 0x100u;

bool tapIsSeparated(uvec2 tap)
{
    return (tap.y & TapSeparatedBit) != 0u;
}

// The slots of the source cell's planes that the open space around the tap's cell sees and the cell itself does not
// (THE CLOSED SHARE in volume_prep.comp). volume_separation.comp writes them, for the separated taps and for slot 13,
// whose source cell is the cell itself. packTap writes them 0.
const int TapHiddenShift = 9;

uint tapHiddenSides(uvec2 tap)
{
    return (tap.y >> TapHiddenShift) & 0x3fu;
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
// The direction whose cone holds the unit vector `w`, the way that light comes from (THE CONES). The sources of w's octant are
// (3, 1, 1) / √11, its two permutations and (1, 1, 1) / √3, with the octant's signs.
int directionFrom(vec3 w)
{
    vec3 a = abs(w);
    float most = max(a.x, max(a.y, a.z));
    float sum = a.x + a.y + a.z;
    int major = sum * 0.57735027 >= (sum + 2.0 * most) * 0.30151134 ? 3 : a.x == most ? 0 : a.y == most ? 1 : 2;
    return (int(w.x > 0.0) | int(w.y > 0.0) << 1 | int(w.z > 0.0) << 2) * 4 + major;
}
// THE CONES (#191). The cone of direction d is the set of the sphere's directions whose nearest source, among the four
// sources of d's octant, is d's (volume_border.comp). By symmetry the three tilted cones of an octant have one solid
// angle, and the four cones fill the octant's π/2 sr. The diagonal cone is a spherical triangle. Each of its corners lies
// as near the diagonal source as two of the tilted ones, on the line where their two bisector planes meet. Its solid
// angle comes from the formula of Van Oosterom and Strackee: about 0.3271 sr. Each tilted cone then takes a third of the
// rest: about 0.4146 sr. The filter weighs each direction by its cone's solid angle (volume_filter.comp).
const float OctantSolidAngle = 1.5707963267948966;
float diagonalConeSolidAngle()
{
    vec3 diagonal = normalize(vec3(directionStep(3)));
    vec3 corners[3];
    for (int i = 0; i < 3; ++i)
    {
        vec3 a = diagonal - normalize(vec3(directionStep(i)));
        vec3 b = diagonal - normalize(vec3(directionStep((i + 1) % 3)));
        corners[i] = normalize(cross(a, b));
        corners[i] *= sign(dot(corners[i], diagonal));
    }
    float triple = abs(dot(corners[0], cross(corners[1], corners[2])));
    float cosines = dot(corners[0], corners[1]) + dot(corners[1], corners[2]) + dot(corners[2], corners[0]);
    return 2.0 * atan(triple, 1.0 + cosines);
}
// The solid angle of the cone of a tilted direction, given the diagonal cone's.
float tiltedConeSolidAngle(float diagonalCone)
{
    return (OctantSolidAngle - diagonalCone) / 3.0;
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
// THE TWO GROUPS (#93, #171). A plane sends, for each of its groups, the group's paint times the lamps' light at the
// group's place: the surfaces at rest in the lattice's frame (PreparedInstance.AtRest) and the movers. The class chooses
// the sample and never removes paint, cover or glow. ARCHITECTURE.md ("Directional light volume") holds the model's
// reasons and its named misbehaviors.
const int LastingGroup = 0;
const int MoversGroup = 1;
// The first word of one group's look of plane slot `k` in volume.planeLooks (THE PLANES' LOOK).
int groupLookIndex(int k, int group)
{
    return (k * LookGroups + group) * LookWords;
}
// The paint of one group of plane slot `k`, in the look's paint words (capturedPaint at ReflectanceScale steps).
uvec4 groupPaint(int k, int group)
{
    int at = groupLookIndex(k, group);
    return uvec4(volume.planeLooks[at], volume.planeLooks[at + 1], volume.planeLooks[at + 2], volume.planeLooks[at + 3]);
}
// The glow of one group of plane slot `k`: area times emission, at EmissionScale steps.
vec3 groupGlow(int k, int group)
{
    int at = groupLookIndex(k, group) + 4;
    return vec3(volume.planeLooks[at], volume.planeLooks[at + 1], volume.planeLooks[at + 2]);
}
// The paint of both groups of plane slot `k`.
uvec4 planePaint(int k)
{
    return groupPaint(k, LastingGroup) + groupPaint(k, MoversGroup);
}
bool holdsPaint(uvec4 paint)
{
    return any(notEqual(paint, uvec4(0)));
}

// The first taps of the two lists in volume.moverList, after the arguments and the counts of their dispatches.
const uint MoverListFirst = 8u;
const uint MoverBorderListFirst = MoverListFirst + uint(CellCount * 13);
#ifdef VOLUME_MOVER_LIST
// Adds a tap to the list of volume_movers.comp (`list` 0), which holds one tap of each pair of opposite taps, or to the list
// of volume_movers_border.comp (`list` 1).
void listMoverTap(uint list, int tapIndex)
{
    uint at = atomicAdd(volume.moverList[list * 4u + 3u], 1u);
    volume.moverList[(list == 0u ? MoverListFirst : MoverBorderListFirst) + at] = uint(tapIndex);
    atomicMax(volume.moverList[list * 4u], at / 64u + 1u);
}
#endif

// The sum of area times normal (xyz) and the area (w) of the surfaces at rest of plane slot `k`.
vec4 restAreaNormal(int k, bool holdsMovers)
{
    vec4 both = volume.planeSurfaces[k].areaNormal;
    if (!holdsMovers)
        return both;
    return both - vec4(volume.planeSurfaces[k].moversNormal.xyz, volume.planeSurfaces[k].moversPlace.w);
}

// Whether the plane of slot `slot` of the global cell `globalCell` faces along `toward`: whether its surfaces' summed
// normal (THE PLANE'S SURFACE) points that way. A tap takes the light of the plane that closed its line only when the
// plane faces the tap's cell (THE TAPS in volume_source.comp).
bool planeFaces(int globalCell, int slot, vec3 toward)
{
    return dot(restAreaNormal(planeSlotIndex(globalCell, slot), true).xyz, toward) > 0.0;
}

// The radiance of the movers of plane slot `k` for bounce `bounceNumber`.
vec3 moversRadianceOf(int k, uint bounceNumber)
{
    return unpackHalf4(volume.moversRadiance[int(bounceNumber) * CellCount * PlanesPerCell + k]).rgb;
}

// The radiance of the surfaces at rest of plane slot `k` for bounce `bounceNumber`, whose area is `area`.
vec3 restRadiance(int k, bool holdsMovers, float area, uint bounceNumber)
{
    float movers = holdsMovers ? volume.planeSurfaces[k].moversPlace.w : 0.0;
    if (movers <= 0.0)
        return planeRadiance(k, area, bounceNumber);
    vec3 both = planeRadiance(k, area + movers, bounceNumber) * max(area + movers, 1.0);
    return clamp((both - moversRadianceOf(k, bounceNumber) * movers) / max(area, 1.0), vec3(0.0), vec3(MaxFieldValue));
}

// Where the shading pass evaluates one group of plane slot `k`: the place in its cell, from 0 at the cell's low corner
// to 1 at its high corner along each axis, and the normal as a sum of area times normal. The lasting group's shape is
// the plane's less its movers' (THE PLANES' LOOK). A group without area, which the restriction's rounding can leave
// beside paint, takes the plane's own place.
struct GroupSurface
{
    vec3 place;
    vec3 normalSums;
};
GroupSurface groupSurface(int k, int group)
{
    PlaneSurface s = volume.planeSurfaces[k];
    float movers = s.moversPlace.w;
    float area = group == MoversGroup ? movers : s.areaNormal.w - movers;
    vec3 place = s.place.xyz;
    vec3 normalSums = s.areaNormal.xyz;
    if (area > 0.0 && group == MoversGroup)
    {
        place = s.moversPlace.xyz;
        normalSums = s.moversNormal.xyz;
    }
    else if (area > 0.0 && movers > 0.0)
    {
        place = (s.place.xyz * s.areaNormal.w - s.moversPlace.xyz * movers) / area;
        normalSums -= s.moversNormal.xyz;
    }
    return GroupSurface(clamp(place, vec3(0.0), vec3(1.0)), normalSums);
}

// THE LATTICE LINES (#191). The volume's own passes draw lines between cell centers and field points. Those points lie on
// the grids' lattices, and so do the borders of the cells and of their masks' columns, so a line can run exactly along a
// border. The center of a 1 m cell lies on a border between the cells of both finer grids. The header holds the grids' low
// corners in meters from the eye, rounded to floats, so a place that goes from one grid to another through them lands on
// a border in one frame and a float step beside it in the next. Until #191 a line along a border changed its side that
// way as the camera moved, met a rail's mask in one frame and the empty cell beside it in the next, and a patch of
// floor flickered by 5 to 8 levels of 255. So a place of these passes stays in cells of a grid, from that grid's low corner,
// and only placeIn takes it to another grid. The grids' lattices nest, so the offset between two grids is a whole
// number of the finer one's cells and the ratio of their cell widths a power of two. Both are exact, and so is the
// place of every center and every field point in every grid. The per-pixel read starts at arbitrary places, so its
// lines stay in meters from the eye (CameraFrame).
//
// A line that runs along a border of the finer grids belongs to neither side of it: see finerPlanesBlock.
const int CameraFrame = -1;

// The grid of `level` in the units of `frame`: its low corner in xyz and its cell width in w. The frame is a grid, whose
// units are its cells from its low corner, exactly, or CameraFrame, meters from the eye.
vec4 gridIn(int frame, int level)
{
    vec4 grid = volume.grids[level];
    if (frame == CameraFrame)
        return grid;
    vec4 units = volume.grids[frame];
    // 2^(level - frame), by exact operations alone: Vulkan lets a division be off by 2.5 float steps.
    float width = float(1 << (level - frame + Levels - 1)) * (1.0 / float(1 << (Levels - 1)));
    return vec4(round((grid.xyz - units.xyz) / min(grid.w, units.w)) * min(width, 1.0), width);
}

// The place `p`, in the units of `frame` (gridIn), in cells of `level` from its low corner: exact from a grid.
vec3 placeIn(int level, int frame, vec3 p)
{
    if (frame == CameraFrame)
        return (p - volume.grids[level].xyz) / volume.grids[level].w;
    vec4 units = gridIn(level, frame);
    return units.xyz + p * units.w;
}

// The cell of the next coarser grid that holds the place `p`, in cells of `level`, or the nearest one to it.
ivec3 parentCellAt(int level, vec3 p)
{
    return clamp(ivec3(floor(placeIn(level + 1, level, p))), 0, sideOf(level + 1) - 1);
}

// The grid of `level` in cells of the next coarser grid (gridIn), or 0 for the outermost grid, which has none.
vec4 gridInParent(int level)
{
    return level + 1 < Levels ? gridIn(level + 1, level) : vec4(0.0);
}

// THE SHARE (#75): the part of the light at a place that a level gives, from 0 to 1, before the coarser levels give the
// rest. `p` is the place in the level's cells, and the camera stands at -grid.xyz / grid.w.
float shareAt(int level, vec4 grid, vec3 p, float readSpan)
{
    vec3 offset = abs(p + grid.xyz / grid.w);
    return clamp(0.5 * float(sideOf(level)) - readSpan - max(offset.x, max(offset.y, offset.z)), 0.0, 1.0);
}
// A cell's share of its light in the sweep. A finer level's cells fade into their parent over their outer layer. The
// outer grid has no parent and no fade (#191): every cell of it holds its whole light and its transmission to the border,
// which takes the far light (THE BORDER), so no cell hands light over to the sky.
float cellShare(int level, vec4 grid, vec3 p)
{
    return level == Levels - 1 ? 1.0 : shareAt(level, grid, p, 0.0);
}
float readShare(int level, vec4 grid, vec3 p)
{
    return shareAt(level, grid, p, 1.5);
}

// THE BORDER (#191, #204, #208): the light that enters a level from outside its box along a direction. A finer level takes
// its parent's fields at the place. At the outer grid two lights enter, and the sweeps carry them apart:
// - The near light, with nothing from outside and a transmission of 1. So the field's rgb holds the near light alone, and
//   its w holds T_d, the share of direction d's line that reaches the border.
// - The far light, the light of everything outside the outer grid's box (THE BORDER'S PLACES and THE FAR FIELD).
//
// THE BORDER'S PLACES (#208). The far light enters the volume on the six faces of the outer grid's box. Each border cell has
// one place on each face that it touches, its field point moved onto the face. At each place and for each of the sixteen
// directions that enter there, volume_far_border.comp reads the mean far light of the direction's cone (THE CONES) along
// thin lines (far_light.glsl). Every line runs outward from the face, so no line of the read passes a surface inside the
// box: those surfaces are the planes' to block. In the first build of #208 each cell read the far light
// itself and scaled it by T_d. One T_d stood for a cone of 0.4 sr, so the cone's steep lines took the light below the
// floor that should have stopped them, and a closed hall shone at 5 times the light of its lamp.
//
// A place reads on its turn: in each draw about one of turnDraws places, a turn of the far store's faces. What it shows
// then moves to the new light over the next turn, as THE EASE OF A REDRAWN FACE says (face_ease.glsl). A place keeps its
// slot while the grid moves around it: the slots of a face are a ring along both of its axes
// (farPlaceSlot in volume_far_places.glsl). A place that the grid's move brought in reads at once and shows its light at once, and
// so do all places in a draw that refreshes every face of the far store. A move along an axis brings in every place of the
// two faces across it. Those places take nothing from the places that they replace, because a wall can stand between them.
//
// THE FAR FIELD (#208). The first bounce's sweeps carry the far light from the places to every cell, with the weights of the
// near light and no emission, so the taps and the planes block it as they block the near light (volume_sweep.comp). The
// weights are the same in both bounces, so both filters read one far field.
//
// THE FAR LOBES. A direction's far field is the mean light of its cone, and a lobe needs the cone's light at its own cosine:
// under a band at the horizon the cosine of the cone's source gave an upward surface 3.45 times its true irradiance (#204).
// The sweeps cannot carry the cone's inner shape, so every cell takes the shape that the far light has at the eye.
// volume_border.comp sums in each frame, for the cone of each direction d, the far light at the eye that falls on each
// lobe, in borderLight[d * 12 + lobe]. The far store holds the eye-independent light of the fragments beyond the near ones
// (EnvironmentMap.FarLight; volume_layout.glsl, THE FAR BOX), and the pass adds the stars' mean on its sky. The entry of a diffuse lobe of axis n (lobe 0 to
// 5) is
//     F[d][n] = Σ L(w) max(0, w · n) dΩ / π,
// over the texels of d's cone, where w is the direction from which a texel's light arrives and dΩ the texel's exact solid
// angle: the cone's irradiance over π, in radiance. The entry of a glossy lobe (lobe 6 + the axis) is
//     G[d][n] = Σ L(w) max(0, w · n)⁴ dΩ / (2π / 5),
// the filter's glossy weight, the solid angle times the cosine to the fourth power, over its integral on the hemisphere.
// coneLight[d] is the cone's mean light at the eye, M[d] = Σ L(w) dΩ / Σ dΩ. The filter (volume_filter.comp) adds
// Σ_d farField_d F[d][n] / M[d] to each diffuse lobe, and the same with G to each glossy lobe. F[d][n] / M[d] depends on
// where in the cone the light lies and not on its strength. It is at most the cone's solid angle over π, so it cannot
// make light. At the eye in the open, the far field is M[d] and the lobes are exact. A uniform far light of radiance L gives
// each lobe L. Where a cone is dark at the eye, the light counts as uniform in the cone (farUniformShare). A cone lies in
// its source's octant, so its entries for the three axes that face away from the octant are 0.
//
// THE FACES' SUMS. A draw redraws a few faces of the far store, so each part of each cone keeps its sums per face, and each
// sum moves to its face's latest capture as THE EASE OF A REDRAWN FACE says (face_ease.glsl), at the pace of the map's
// irradiance. faceSums[((d * MaxFarParts + p) * 3 + a) * 7 + s] holds the sums over the texels of part p of d's cone on its
// face of axis a: for the diffuse (s = 0 to 2) and the glossy lobe (s = 3 to 5) of axis s % 3 on the cone's side, and the
// part's light (s = 6). An entry of borderLight is the sum of its three faces' sums as this draw shows them. Before the
// sums per face, a redrawn face reached every entry whole in one draw, and the near floor of the demo's hand-off rose from 17 to 23 display levels of 255 in one frame.
// Only a draw that captures a face changes the face's target: the stars' mean goes into it too, with the width of a star
// and the axes of the root at the capture.
//
// Every entry's w is 1 while the border carries the far light, and 0 when the pass cleared the entries: without the
// environment map or before the far store's first face. The far field is then stale, and the filter leaves it out. The read
// (volume_receive.glsl, THE READ) then lights the rest with the map.

// F[d][n] / M[d] and G[d][n] / M[d] of THE FAR LOBES for a light that is uniform in the cone of `direction`, for a lobe of
// `axis` on the cone's side: the integrals of the cosine over π and of its fourth power over 2π / 5 on the cone. Over the
// cones of one hemisphere each sums to 1.
vec2 farUniformShare(int direction, int axis)
{
    int major = direction % 4;
    return major == 3 ? vec2(0.0582855, 0.0344486) : major == axis ? vec2(0.1144036, 0.1954105) : vec2(0.0386556, 0.0100706);
}

// THE TURNED LINES (#205). A sweep carries a cone's light along one line, and a cone is about 0.4 sr wide. Under a roof
// the line of the cone that holds a band at the horizon rose 17.5°, met the roof and gave the eye 0.17 of the band that it
// sees below the roof's edge. So each cone splits into FarParts parts, farPartsPerAxis by farPartsPerAxis, by the two
// tangents across its source (farPartOf; FarLightParts in C#). Each part has its own far light at each place of the border
// (THE BORDER'S PLACES), its own far lobes at the eye (THE FAR LOBES) and its own line: its mean direction of travel, by
// the solid angle of its directions. In each frame the first bounce's sweeps carry one part of each direction's cone,
// farPartOfFrame(d, phase), and the parts of the directions are staggered, so a frame mixes every part. A part's sweep
// keeps the four taps of its direction and their transfers: the share of the tapped light that the cover and the planes
// let through, the prep's weight over the tap's share of the direction's own line. It takes the shares of its own line
// over those taps instead (volume_sweep.comp, farTapWeights). With one part, the sweeps carry each cone along its source,
// as before the parts.
//
// The filter (volume_filter.comp) adds FarParts · Σ_d farField_d F[d][p][n] / M[d][p] to each lobe for the parts p of the
// frame. Each part's F / M is at most the part's solid angle over π, so a frame's estimate is at most FarParts times the
// cone's. Over FarParts frames each direction shows each part once, so the mean of the frames is Σ_d Σ_p farField_dp
// F[d][p][n] / M[d][p], which gives each lobe the light of its own directions. In the open at the eye it is the far store's
// cosine sum. A part with no directions, which the cone does not reach, has the share 0 and adds nothing in its frames.
//
// THE FAR WINDOW. One frame's estimate jumps from part to part, so each cell keeps the far lobes of its last FarParts
// frames and shows their mean. A settled cell then holds still, and a change of the far light takes up to FarParts frames
// more (#208's study of the turned lines: the mean of the turns, eased over a turn alone, flickered by up to 68 levels of
// 255 on the walk's floor with 3 × 3 parts). The window of a cell belongs to the cell's place in its grid's lattice: it
// lies at the cell's slot in a ring of its grid, as THE BORDER'S PLACES do on the faces, so a cell keeps its window
// while the grid moves. A cell that the move brings in takes the window of the cell next to it that the last frame held.
// Each frame writes the slot of farWindowSlot, and the sum of the window (farWindowSums) takes the new slot and loses
// the one that it overwrites. After a reset of the history (a camera cut, the first frame, an anchor that started over,
// a move longer than a grid) the window holds the frames since the reset alone.

// The part of direction `d`'s cone that holds the unit vector `w` (THE TURNED LINES): column * farPartsPerAxis + row, by
// the tangent across the source toward the horizon and the other tangent, each over [−FarPartReach, FarPartReach] in equal
// steps. A direction past an end counts in the part at that end.
const float FarPartReach = 0.36;
// The two tangents of direction `d`'s parts, across its source toward the horizon and the other one.
void farPartAxes(int d, out vec3 across, out vec3 up)
{
    vec3 source = -normalize(vec3(directionStep(d)));
    across = normalize(cross(source, vec3(0.0, 1.0, 0.0)));
    up = cross(source, across);
}
// The part that holds a direction whose tangents along farPartAxes are `tangents`.
int farPartAt(vec2 tangents)
{
    ivec2 at = clamp(ivec2((tangents / FarPartReach + 1.0) * 0.5 * float(farPartsPerAxis)), ivec2(0), ivec2(farPartsPerAxis - 1));
    return at.x * farPartsPerAxis + at.y;
}
int farPartOf(int d, vec3 w)
{
    vec3 across, up;
    farPartAxes(d, across, up);
    return farPartAt(vec2(dot(w, across), dot(w, up)));
}

// The part of direction `d`'s cone that the sweeps carry in the frame `phase` frames after the window's reset.
int farPartOfFrame(int d, uint phase)
{
    return int((phase + uint(d)) % uint(FarParts));
}

// The slot of the window that the frame `phase` frames after the reset writes (THE FAR WINDOW).
int farWindowSlot(uint phase)
{
    return int(phase % uint(FarParts));
}

// The index in both fields of the parent's cell at the cell `c` of a finer `level`. `inParent` is gridInParent(level). A
// sweep takes it once for all its cells. With the whole conversion in each call, the two finer grids' sweeps cost 0.08 ms
// more over both bounces on aleph.
int parentFieldIndex(ivec3 c, int level, int direction, vec4 inParent)
{
    ivec3 coarse = clamp(ivec3(floor(inParent.xyz + (vec3(c) + 0.5) * inParent.w)), 0, sideOf(level + 1) - 1);
    return fieldIndex(level + 1, direction, cellIndex(level + 1, coarse));
}

// The positive and negative axial lobes are weighted continuously on the unit sphere.
vec4 volumeLobes(int first, vec3 n)
{
    vec3 weights = n * n;
    return weights.x * volume.filtered[first + int(n.x < 0.0)] +
           weights.y * volume.filtered[first + 2 + int(n.y < 0.0)] +
           weights.z * volume.filtered[first + 4 + int(n.z < 0.0)];
}

// THE PLANES (#146). Each cell keeps up to PlanesPerCell planes of the surfaces in it, the largest first: the reduce pass
// (volume_planes.comp) fits one plane to each of the cell's bins with area (THE BINS) and keeps the largest. A plane is
// n · (x − center) = offset in the cell's own units, with its signed facing, the bin's 2 × 2 axis and sign, and two
// 4 × 4 masks over the cell's face across the facing's axis (THE TWO MASKS). A straight segment is blocked where it
// crosses a plane inside a mask (THE MASK'S COVER), within the cell's box grown by PlaneSeamMargin on every side, so that
// two planes of a fold or a wall across a cell face leave no gap at the seam.
// A plane blocks from both sides. An empty touch mask marks an empty slot, and the empty slots come last.
//
// The packing: x holds the normal as two octahedral coordinates of 12 bits and the facing in bits 24 to 26; y holds the
// offset as 16 bits over [-2, 2) cells and the touch mask in bits 16 to 31. Bit 27 of the first slot's x flags a cell
// that had more bins with area than PlanesPerCell, so it dropped some (THE LINES' OCCLUDERS). Bits 28 to 31 of x hold
// the bin's bend, 1 − its flatness in steps of 1/PlaneBendSteps (THE CURVED PLANES). The center masks lie in
// volume.planeCenters, two to a word: slot s of a cell in bits 16 × (s & 1) of the word 3 × cell + s / 2.
//
// THE CURVED PLANES (#155). A bin's flatness is the length of its summed area times normal over its area: 1 where its
// surfaces are flat, less where they curve inside the cell. One plane cannot follow a curved surface, so a curved bin's
// plane stands off the surface at the ends of its patch, by centimeters on a person's shoulder in a 0.25 m cell, and
// blocks lines in the open air there. The per-pixel read (THE READER) blocks a line at a plane by the plane's block,
// planeReadBlock: whole at a flatness of 1, falling linearly to 0 at CurvedPlaneFlatness. A curved surface's shadow in
// the read then has soft edges, not the hard polygons of its planes' edges, and it lets part of the light through a
// curved solid. The walks that build the light field block whole at every plane, so no light enters the field
// through a curved solid.
//
// THE TWO MASKS (#156). The touch mask sets every column that the surface crosses. The read mask sets the columns whose
// centers the surface covers, and the touched columns that no such column borders, so that a part too thin to cover a
// center, such as a beam or a rail, keeps its line of columns (planeReadMask). Each walk takes the mask whose error
// costs it least. The walks that build the light field (the taps, the plane visibility and
// finerPlanesBlock) take the touch mask: a leak there spreads light through a solid into every cell beyond it, and a
// false block only loses light. The per-pixel read (THE READER) takes the read mask: a false block there makes a hard
// black patch, as behind a person on a seat (#155) or under a roof frame (#156), and a leak changes one corner of a
// blend of eight on three levels. The touch mask stands up to 1.25 columns past a surface's edge, 31 cm on the 1 m grid.
const float PlaneSeamMargin = 0.125;
const uint PlaneDroppedBinsBit = 1u << 27u;
// The steps of a plane's bend in its 4 bits (THE PLANES, the packing): 1/30 each, up to 1/2.
const float PlaneBendSteps = 30.0;
// The flatness at which a plane's block in the read falls to 0 (THE CURVED PLANES). A sweep from 0.5 to 0.9 on the
// cabin's seat cut the blind pixels around the seated person from 706 to 41 at 0.8. 0.85 and 0.9 took 3 more away but
// soften the block of more planes.
const float CurvedPlaneFlatness = 0.8;

vec3 planeNormalOf(uvec2 packed)
{
    vec2 o = vec2(float(packed.x & 0xfffu), float((packed.x >> 12u) & 0xfffu)) / 4095.0 * 2.0 - 1.0;
    vec3 n = vec3(o.x, o.y, 1.0 - abs(o.x) - abs(o.y));
    float t = max(-n.z, 0.0);
    n.x += n.x >= 0.0 ? -t : t;
    n.y += n.y >= 0.0 ? -t : t;
    return normalize(n);
}
float planeOffsetOf(uvec2 packed) { return float(packed.y & 0xffffu) / 65535.0 * 4.0 - 2.0; }
int planeFacingOf(uvec2 packed) { return int((packed.x >> 24u) & 7u); }
float planeBendOf(uvec2 packed) { return float(packed.x >> 28u) / PlaneBendSteps; }
// The share of a line that a plane blocks in the read where its mask covers the line whole (THE CURVED PLANES): exactly
// 1 for a flat plane, whose bend is 0.
float planeReadBlock(uvec2 packed) { return clamp(1.0 - planeBendOf(packed) / (1.0 - CurvedPlaneFlatness), 0.0, 1.0); }
uint planeMaskOf(uvec2 packed) { return packed.y >> 16u; }
// The center mask of slot `s` of the global cell `globalCell` (THE PLANES, the packing).
uint planeCentersOf(int globalCell, int s)
{
    return (volume.planeCenters[globalCell * 3 + s / 2] >> (16u * uint(s & 1))) & 0xffffu;
}
// The read mask of a plane with the touch mask `touch` and the center mask `centers` (THE TWO MASKS): the center
// columns, and the touched columns that no center column borders, across or along a diagonal.
uint planeReadMask(uint touch, uint centers)
{
    uint across = centers | ((centers << 1u) & 0xeeeeu) | ((centers >> 1u) & 0x7777u);
    uint near = (across | (across << 4u) | (across >> 4u)) & 0xffffu;
    return centers | (touch & ~near);
}

// Whether the cell `globalCell` holds a plane.
bool cellHasPlanes(int globalCell) { return planeMaskOf(volume.planes[globalCell * PlanesPerCell]) != 0u; }

// Where a segment met a plane: the cell (in its level), the plane's slot in the cell, its facing and the place, in cells of
// the level. A walk that passes also gives `dropped`: the span of the segment's t, from 0 at its start to 1 at its end,
// over the cells that dropped bins (THE LINES' OCCLUDERS), grown by the seam margin; x >= y when the walk met none.
struct PlaneHit
{
    ivec3 cell;
    int slot;
    int facing;
    vec3 place;
    vec2 dropped;
};

// THE MASK'S COVER. The 4 × 4 bits of a plane's mask are samples at the column centers, and the cover is their bilinear
// field, with the place clamped to the outermost centers, so that a surface that goes on into the next cell stays
// covered to the cell's face. The read (THE TWO MASKS) blocks a line where the read mask's cover is at least
// ReadCoverEdge, 15/32 (below). A center bit means that the surface covers the column's center, so the surface's edge
// lies on average half a column past the last set center, and the contour of 1/2 runs there: along a straight row of
// set columns it is the row's edge. For one set column alone, the cover is (1 − |du|)(1 − |dv|) in columns from its center,
// and the contour of 1/2 runs through the middle of each edge of its square and cuts its corners. Two squares that
// touch at a corner meet at that corner (a cover of 1/2), and a concave corner fills with a curve. So the edge of a
// plane's shadow is a smooth curve, not the columns' stairs. The binary walks take the bit of the touch mask's column
// that holds the crossing: they test lines between cell centers and faces, which draw no stairs on a pixel. The field
// point (THE FIELD POINT) moves off a plane where the touch mask's cover is at least TouchCoverEdge, 1/4, whose contour
// runs a quarter column past each set column. ReadCoverEdge sits a thirty-second of a column outside the contour of
// 1/2, so the read's shadow reaches that much past the surface's edge. At 1/2 the read let a closed box's red through
// its corners (0.0039 of the light inside, against 0.00069 at every lower edge), and 15/32 is the lowest edge of a
// sweep from 1/4 whose blind pixels in the cabin, the seat and the cockpit stay within 0.05 percentage points of 1/2's
// (#156).
//
// THE PENUMBRA (#181). A corner of the volume stands for the light of a cell around it, so the edge of a plane's shadow
// on the line to a corner is a penumbra: as the place moves, the plane's edge hides that cell by degrees. At the plane,
// the penumbra is as wide as the cell times the crossing's distance from the start over the line's length. Past a few
// centimeters from the start that is wider than the cover can show, since the cover falls from 1/2 to 0 within half a
// column outside a surface's edge. So the read lets the line through by a smoothstep from 1 at the touch contour,
// TouchCoverEdge, to 0 at PlaneCoverBand past ReadCoverEdge. The penumbra lies outside the binary contour, so the read
// blocks at least nine tenths of every line that the binary test blocks and lets no more light through a closed
// surface. With the band of a tenth of a column around the contour that the read took before, the edge of a 1 m
// corner's shadow behind a walking person's leg was a straight-sided wedge on the floor, and the read's share there
// jumped by 0.17 between places 4 mm apart. A band that grows with the crossing's distance from the start gave the same
// pictures in the cabin, the seat and the walk, and took the leaving light pass's shader from 192 to 252 vector
// registers.
const float ReadCoverEdge = 0.46875;
const float TouchCoverEdge = 0.25;
const float PlaneCoverBand = 0.05;

// THE SLAB (#177, #179). A fitted plane stands off its surfaces by its fit error: a coarse cell's plane of a two-sided
// sheet's back side stood 1.9 to 5.2 cm in front of the cabin's roof beams, tilted 11°, and the 1 m cell's plane of a
// walking person's legs ran down to the floor beside the feet. A place's lines start near it, and as the place moves,
// their start moves through such a plane: before the slab, the floor beside the walking person read the corners on the
// far side of the legs' plane in one pixel and not in the next, and the fill in the person's shadow ended at a sharp
// line (#179). So the per-pixel read (THE READER) gives each plane a slab behind it, PlaneSlab cells of the grid that
// the start's search reads deep (THE START), 1.6 cm on the 0.25 m grid. A line that crosses the plane blocks there as
// at a plane. A line that starts in the slab blocks by the part of the slab between its start and the slab's far side,
// times the mask's cover and the plane's bend, whichever way it runs. So a line's block falls from whole to none as its
// start moves from the plane to the slab's far side. A line that starts in front of a plane still blocks whole. The
// slab lies at the start alone: the corner's end of a line meets the plane alone, and so do the pieces of a line that
// start further on, at a grid's box. The start of a place's lines crosses the slab of the plane that faces the place
// by degrees (lineStart), so the read changes smoothly where the gap search finds or loses a surface (#177).
// PlaneSlab is the only depth that kept every test: at 1/32 and 3/64 cell the start under a tilted plate still jumped,
// and at 3/32 and 1/8 cell a start beside a closed box's 2 cm wall reached past the wall's inner face. The slab
// takes the search's grid because a coarse level's own slab, 3.1 cm on the 0.5 m grid, held the start under the
// closed box, 2.5 cm in front of the box's bottom. The walks that build the light field keep the hard plane: their
// lines run between cell centers, field points and a plane's start 0.02 cell off it, which no place's move carries
// through a plane, and a part of a slab that let light pass would leak it into the field. A depth per plane, from the
// spread of its surfaces along its normal, would need that spread in the bins and new bits in the plane: one depth
// cleared the cabin's roof, the seat and the walk.
const float PlaneSlab = 1.0 / 16.0;

// Whether the column of `mask` that holds `x`, in cells on the mask's two axes, is set (THE MASK'S COVER, the binary
// tests).
bool planeMaskHolds(uint mask, vec2 x)
{
    ivec2 column = clamp(ivec2(floor(x * 4.0)), ivec2(0), ivec2(3));
    return ((mask >> uint(column.x + 4 * column.y)) & 1u) != 0u;
}

// The cover of `mask` at `x`, in cells on the mask's two axes (THE MASK'S COVER).
float planeMaskCover(uint mask, vec2 x)
{
    vec2 s = clamp(x * 4.0 - 0.5, 0.0, 3.0);
    ivec2 i = min(ivec2(s), ivec2(2));
    vec2 t = s - vec2(i);
    uint bits = mask >> uint(i.x + 4 * i.y);
    float low = float(bits & 1u) + t.x * (float((bits >> 1u) & 1u) - float(bits & 1u));
    float high = float((bits >> 4u) & 1u) + t.x * (float((bits >> 5u) & 1u) - float((bits >> 4u) & 1u));
    return low + t.y * (high - low);
}

// The share of a reader's line that passes a plane whose read mask has `cover` where the line crosses it (THE
// PENUMBRA).
float planeCoverPass(float cover)
{
    return 1.0 - smoothstep(TouchCoverEdge, ReadCoverEdge + PlaneCoverBand, cover);
}

// THE FIELD POINT (#157): each cell's light lives at a field point in the cell's open space, and every line that reads
// or carries a cell's light ends at its field point: the reader's lines (THE READER), the taps (volume_source.comp,
// volume_source_border.comp) and the plane visibility (volume_vis.comp). The field
// point is the cell's center, but where the center lies within FieldPointClearance of one of the cell's planes, at a
// column that the plane's mask covers (THE MASK'S COVER): there the field point moves along the plane's normal to
// FieldPointClearance on the side that the plane faces. The plane nearest the point moves it first, then the nearest of
// the rest, each plane once, while a plane still lies within FieldPointClearance of the point (#196): the field point
// leaves the surface nearest it through that surface's front. A plane that moved the point before and faces against a
// later move limits that move, so that the point stays at least as far in front of it as of the moving plane: in a gap
// narrower than two clearances, such as under a plate that hangs 3 cm over a floor at the 0.25 m grid, the point stands
// in the middle of the gap, where it stood behind the first plane before. At a thin wall through the center, the face
// nearer the center, or the first at a tie, moves the point past itself, and the other face then
// lies FieldPointClearance plus the wall's thickness from the point and moves nothing: the field point lies past one
// face, and the wall's two faces close every line to it from the far side. In the planes' order, largest first, a center
// on a floor's top face went under the floor wherever the floor's bottom face was the larger plane, and the floor read
// none of that cell's light. The lattice of each grid is fixed in the camera's frame, so a floor at a round height can
// hold a whole row of a coarse grid's centers: the cockpit's floor holds the 1 m grid's. There the lines to the centers
// ended on the floor, their taps from above started on it and crossed it, and the reader saw nothing or read dark light. The
// reduce pass (volume_planes.comp) places the field points after it fits the planes. A field point packs into one word
// as its offset from the center in signed steps of 1/1024 cell, 10 bits per axis (packFieldPoint;
// LightVolumePass.UnpackFieldPoint).
const float FieldPointClearance = 0.125;
const float FieldPointStep = 1.0 / 1024.0;

uint packFieldPoint(vec3 offset)
{
    ivec3 steps = clamp(ivec3(round(offset / FieldPointStep)), ivec3(-512), ivec3(511));
    return (uint(steps.x) & 0x3ffu) | ((uint(steps.y) & 0x3ffu) << 10u) | ((uint(steps.z) & 0x3ffu) << 20u);
}

// The offset of a field point from its cell's center, in cells, from the word that packs it.
vec3 fieldPointOffsetOf(uint word)
{
    int bits = int(word);
    return vec3(ivec3(bits << 22, bits << 12, bits << 2) >> 22) * FieldPointStep;
}

// The field point of the cell `c` of `level`, in cells of the level from its low corner.
vec3 fieldPointOf(int level, ivec3 c)
{
    return vec3(c) + 0.5 + fieldPointOffsetOf(volume.fieldPoints[firstCellOf(level) + cellIndex(level, c)]);
}

// THE GROUPS' PLANES (#191). A plane slot's surfaces fall in two groups: those at rest and the movers, the surfaces of an
// instance that can move on its own, or that moves or deforms in this frame (PreparedInstance.AtRest). volume.planes holds
// the plane of both together, which the shading pass reads. The volume's own lines ask the groups apart, so the reduce pass
// also packs each group's plane alone, from the group's own area, normal and place:
//
// - volume.restPlanes, one per slot in the slots' order. A slot without surfaces is EmptyRestPlane, and every slot after it
//   too. A slot of movers alone is MoversOnlyPlane, with an empty mask, and slots may follow it. In a cell without movers
//   these are the planes of volume.planes without their bend.
// - volume.moverPlanes, a list of up to MoverPlanesPerCell planes in each cell that cellHoldsMover. Each also names its slot,
//   and what its columns block (addMoverPlane in volume_planes.comp). It includes the movers of the bins that the cell
//   dropped, as NoPlaneSlot: they block, and they send no light. A mover still takes its place among a cell's six
//   slots, so in a cell with more than six bins it can push out a plane at rest.
const uvec2 EmptyRestPlane = uvec2(0u);
const uint MoversOnlyPlane = 1u;
// The bit of a rest plane's first word that marks a slot that holds movers too.
const uint PlaneHoldsMoversBit = 1u << 28u;

// The bit of a cell's field point word that marks a cell with a mover's plane (THE GROUPS' PLANES).
const uint CellHoldsMoverBit = 1u << 30u;

// The planes of the movers alone that a cell keeps.
const int MoverPlanesPerCell = 8;
const uint NoPlaneSlot = 7u;
// The bit of the first word of a cell's last movers' plane.
const uint LastMoverPlaneBit = 1u << 31u;
uint moverPlaneSlot(uvec2 packed) { return (packed.x >> 27u) & 7u; }

bool cellHoldsMover(int globalCell) { return (volume.fieldPoints[globalCell] & CellHoldsMoverBit) != 0u; }
// Whether the cell holds a plane of surfaces at rest.
bool cellHasRestPlanes(int globalCell)
{
    if (!cellHoldsMover(globalCell))
        return cellHasPlanes(globalCell);
    for (int s = 0; s < PlanesPerCell; ++s)
        if (planeMaskOf(volume.restPlanes[globalCell * PlanesPerCell + s]) != 0u)
            return true;
    return false;
}
// The center mask of the surfaces at rest of slot `s` of the global cell `globalCell`.
uint restCentersOf(int globalCell, int s)
{
    if (!cellHoldsMover(globalCell))
        return planeCentersOf(globalCell, s);
    return (volume.moverPlanes[CellCount * MoverPlanesPerCell * 3 + globalCell * 3 + s / 2] >> (16u * uint(s & 1))) & 0xffffu;
}

// The share of the segment a + t w for t in [tFrom, tTo] ∩ [0, 1], all in cells of `level`, that passes the planes of
// cell `c`: 0 or 1 by the bits of their masks when `soft` is false, and the product of their antialiased shares by
// their masks' cover when it is true (THE MASK'S COVER). A plane is a slab `slab` cells thick behind it when `slab` is
// above 0 (THE SLAB). The plane of slot `skipSlot` of the cell `skipCell` (a global cell, or -1) is left out. `hit`
// gets the plane that blocked the segment whole.
float cellPlanesPass(int level, ivec3 c, vec3 a, vec3 w, float tFrom, float tTo, int skipCell, int skipSlot, bool soft,
    float slab, inout PlaneHit hit)
{
    int globalCell = firstCellOf(level) + cellIndex(level, c);
    if (((soft ? volume.planes[globalCell * PlanesPerCell].x : volume.restPlanes[globalCell * PlanesPerCell].x) & PlaneDroppedBinsBit) != 0u)
        hit.dropped = vec2(min(hit.dropped.x, tFrom), max(hit.dropped.y, tTo));
    vec3 cell = vec3(c);
    float pass = 1.0;
    for (int s = 0; s < PlanesPerCell; ++s)
    {
        uvec2 packed = soft ? volume.planes[globalCell * PlanesPerCell + s] : volume.restPlanes[globalCell * PlanesPerCell + s];
        uint mask = planeMaskOf(packed);
        if (soft ? mask == 0u : packed == EmptyRestPlane)
            break;
        if (!soft && mask == 0u)
            continue;
        int facing = planeFacingOf(packed);
        if (globalCell == skipCell && s == skipSlot)
            continue;
        vec3 n = planeNormalOf(packed);
        float den = dot(n, w);
        if (abs(den) < 1e-9)
            continue;
        float t = (planeOffsetOf(packed) - dot(n, a - cell - vec3(0.5))) / den;
        // THE SLAB: the segment meets the plane where it crosses it or starts in the slab behind it, and blocks by the
        // part of the slab between its start and its far side, the span of t `behind`; it is tested at its point
        // nearest the plane. A segment that ends before the plane does not meet it.
        float slabT = slab / abs(den);
        vec2 behind = den < 0.0 ? vec2(t, t + slabT) : vec2(t - slabT, t);
        float crossedFrom = max(max(tFrom, 0.0), behind.x);
        float crossedTo = min(min(tTo, 1.0), behind.y);
        if (t > 1.0 || crossedFrom > crossedTo)
            continue;
        float crossed = slab > 0.0 ? min(behind.y / slabT, 1.0) : 1.0;
        t = clamp(t, crossedFrom, crossedTo);
        vec3 x = a + w * t - cell;
        if (min(x.x, min(x.y, x.z)) < -PlaneSeamMargin || max(x.x, max(x.y, x.z)) > 1.0 + PlaneSeamMargin)
            continue;
        int axis = facing / 2;
        vec2 across = vec2(x[(axis + 1) % 3], x[(axis + 2) % 3]);
        if (soft)
            pass *= 1.0
                - planeReadBlock(packed) * crossed
                    * (1.0 - planeCoverPass(planeMaskCover(planeReadMask(mask, planeCentersOf(globalCell, s)), across)));
        else if (planeMaskHolds(mask, across))
            pass = 0.0;
        if (pass == 0.0)
        {
            hit = PlaneHit(c, s, facing, a + w * t, hit.dropped);
            return 0.0;
        }
    }
    return pass;
}

// The share of the segment from `a` to `b`, in cells of `level` from its low corner, that passes the planes of the
// cells that it touches (THE PLANES): 0 or 1 when `soft` is false. The walk goes along the cells of the segment from `a`
// (Amanatides and Woo). Where the segment crosses an edge or a corner of cells, it also tests the cells that share that
// edge or corner near the crossing. A segment of the volume's own passes that ends on a border, an edge or a corner tests
// the cells that share it too: a hand-over line ends at the center of a coarser cell, a corner of eight cells, and a
// ceiling 6 cm before that corner can lie in the planes of the cells beside it alone (#191). A last cell without a plane
// has no surface to miss there, and the planes of the cells beside it reach past their borders by the seam margin, so
// the walk stops in it. It also stops at the face of the level's box, and a soft segment, which starts and ends at
// arbitrary places, stops in its last cell. The part of the segment outside the level's box passes. A walk that needs
// more than `maxSteps` cells passes nothing. `slab` gives the planes a slab behind them, in cells of `level`, when it is
// above 0 (THE SLAB). `hit` gets the first plane that blocks whole, in the order of the walk.
float planeSegmentPass(
    int level, vec3 a, vec3 b, int maxSteps, int skipCell, int skipSlot, bool soft, float slab, out PlaneHit hit)
{
    hit = PlaneHit(ivec3(0), -1, -1, a, vec2(1.0, 0.0));
    vec3 w = b - a;
    float len = length(w);
    if (len < 1e-6)
        return 1.0;
    int side = sideOf(level);
    float t0 = 0.0;
    float t1 = 1.0;
    for (int k = 0; k < 3; ++k)
    {
        if (abs(w[k]) > 1e-9)
        {
            float ta = (0.0 - a[k]) / w[k];
            float tb = (float(side) - a[k]) / w[k];
            t0 = max(t0, min(ta, tb));
            t1 = min(t1, max(ta, tb));
        }
        else if (a[k] < 0.0 || a[k] > float(side))
            return 1.0;
    }
    if (t0 >= t1)
        return 1.0;
    vec3 start = a + w * (t0 + 1e-6);
    ivec3 c;
    ivec3 stepDir;
    vec3 tDelta;
    vec3 tMax;
    for (int k = 0; k < 3; ++k)
    {
        c[k] = clamp(int(floor(start[k])), 0, side - 1);
        stepDir[k] = w[k] > 0.0 ? 1 : -1;
        tDelta[k] = abs(w[k]) > 1e-9 ? abs(1.0 / w[k]) : 1e30;
        tMax[k] = abs(w[k]) > 1e-9 ? (float(c[k] + (w[k] > 0.0 ? 1 : 0)) - a[k]) / w[k] : 1e30;
    }
    float margin = PlaneSeamMargin / len;
    float tIn = t0;
    float pass = 1.0;
    for (int n = 0; n < maxSteps; ++n)
    {
        float tOut = min(min(tMax.x, tMax.y), min(tMax.z, t1));
        pass *= cellPlanesPass(level, c, a, w, tIn - margin, tOut + margin, skipCell, skipSlot, soft, slab, hit);
        if (pass == 0.0)
            return 0.0;
        bool ends = tOut >= t1;
        if (ends && (soft || !cellHasRestPlanes(firstCellOf(level) + cellIndex(level, c))))
            return pass;
        int moving = 0;
        ivec3 next = c;
        for (int k = 0; k < 3; ++k)
            if (tMax[k] <= tOut + 1e-6)
            {
                moving |= 1 << k;
                next[k] += stepDir[k];
            }
        if (ends && !withinGrid(level, next))
            return pass;
        // The cells that share the crossed edge or corner: every proper subset of the axes that step at once. The whole
        // set is the walk's next cell, which a segment that ends here has not got.
        for (int subset = ends ? moving : (moving - 1) & moving; subset != 0; subset = (subset - 1) & moving)
        {
            ivec3 beside = c + ivec3(subset & 1, (subset >> 1) & 1, (subset >> 2) & 1) * stepDir;
            if (!withinGrid(level, beside))
                continue;
            pass *= cellPlanesPass(
                level, beside, a, w, tOut - margin, tOut + margin, skipCell, skipSlot, soft, slab, hit);
            if (pass == 0.0)
                return 0.0;
        }
        if (ends)
            return pass;
        for (int k = 0; k < 3; ++k)
            if (((moving >> k) & 1) != 0)
            {
                c[k] += stepDir[k];
                tMax[k] += tDelta[k];
            }
        if (!withinGrid(level, c))
            return pass;
        tIn = tOut;
    }
    return 0.0;
}

// Whether a plane blocks the segment from `a` to `b` (planeSegmentPass, by the bits of the masks).
bool planeSegmentBlocked(int level, vec3 a, vec3 b, int maxSteps, int skipCell, int skipSlot, out PlaneHit hit)
{
    return planeSegmentPass(level, a, b, maxSteps, skipCell, skipSlot, false, 0.0, hit) == 0.0;
}

// The antialiased share of the segment from `a` to `b` that passes the planes, with a slab of PlaneSlab cells of
// `level` (planeSegmentPass, soft).
float planeSegmentTransmission(int level, vec3 a, vec3 b, int maxSteps)
{
    PlaneHit hit;
    return planeSegmentPass(level, a, b, maxSteps, -1, -1, true, PlaneSlab, hit);
}

// The cells that planeSegmentBlocked may walk on a segment of `level` that stays within a few cells.
const int NearPlaneSteps = 24;

// THE LINES' OCCLUDERS (#146, #158): a line meets, at each of its points, the planes of the finest grid that holds
// that point. Occlusion is a property of the world, and the finest planes are its best record: a cell keeps at most
// PlanesPerCell planes and drops the rest of its bins, so a coarse cell can miss a wall that its finer cells hold. At a
// closed box's corner on a floor, a 0.5 m cell holds the floor's two faces and two faces of each of three walls, and it
// drops two faces of one wall. Such a line is one walk that switches grids where it leaves a finer grid's box. Two kinds
// of line follow the rule:
// - The taps' lines (volume_source.comp), which the volume draws once per frame. A coarse tap's line walks its own
//   level's planes first, which give a closed tap its cover, and then the finer grids' planes inside their boxes
//   (finerPlanesBlock). Without them a coarse tap carried a closed box's red out through the wall that its cell dropped,
//   onto the floor under the box. The finer planes stand in only where the coarse cell dropped bins: the reduce pass
//   flags such a cell (THE PLANES), and the walk of the line's own level gives the span of the line over the flagged
//   cells. The planes' visibility (volume_vis.comp) walked the finer planes too until #184; since a plane is one bin
//   (#171), the closed box needs them only in the taps.
// - A reader's line of handed-down weight (THE HAND-DOWN in volume_receive.glsl). It also starts at the stand-off of the
//   finest grid that holds the place, so a coarser level never gives a finer level's unseen weight light from a start
//   that its own stand-off puts past a thin occluder.
// A reader's line of a level's own weight meets its own planes, and the finest planes only through the gap in front of
// the place (THE START). On the cabin, the finest lines on every read cost the leaving light pass 0.53 ms more, and a
// walk of the finer planes over the span of flagged cells, as the volume's own lines take it, 0.10 ms more.

// The part of the straight line from `a` to `b`, in the units of `frame` (gridIn), inside the box of the grid of `level`,
// as the span of t from 0 at `a` to 1 at `b`; x > y when the line misses the box.
vec2 gridSpan(int frame, int level, vec3 a, vec3 b)
{
    vec4 grid = gridIn(frame, level);
    vec3 low = grid.xyz;
    vec3 high = grid.xyz + float(sideOf(level)) * grid.w;
    vec3 w = b - a;
    vec2 span = vec2(0.0, 1.0);
    for (int k = 0; k < 3; ++k)
    {
        if (abs(w[k]) > 1e-9)
        {
            float ta = (low[k] - a[k]) / w[k];
            float tb = (high[k] - a[k]) / w[k];
            span = vec2(max(span.x, min(ta, tb)), min(span.y, max(ta, tb)));
        }
        else if (a[k] < low[k] || a[k] > high[k])
            return vec2(1.0, 0.0);
    }
    return span;
}

// The share of the piece of the line from `a` to `b`, in the units of `frame` (gridIn), from t0 to t1 that passes the
// planes of `level` (planeSegmentPass): antialiased by the masks' cover when `soft` is true, and 0 or 1 by their bits when it is false.
// The piece that starts at `a` takes the planes as slabs `slab` cells of `level` thick (THE SLAB), and a piece that
// starts further on takes them as planes: only the line's start moves through a plane as the place moves. `dropped` turns
// true when the piece passes through a cell that dropped bins (THE PLANES).
float linePiecePass(int frame, int level, vec3 a, vec3 b, float t0, float t1, bool soft, float slab, inout bool dropped)
{
    if (t1 <= t0)
        return 1.0;
    PlaneHit hit;
    float pass = planeSegmentPass(level, placeIn(level, frame, mix(a, b, t0)), placeIn(level, frame, mix(a, b, t1)),
        NearPlaneSteps, -1, -1, soft, t0 > 0.0 ? 0.0 : slab, hit);
    dropped = dropped || hit.dropped.x < hit.dropped.y;
    return pass;
}

// The share of the straight line from `a` to `b`, in the units of `frame` (gridIn), that passes the planes (THE LINES'
// OCCLUDERS), by the masks' cover when `soft` is true and by their bits when it is false: each piece of it meets the
// planes of the finest grid that holds it, from the finest grid up to `coarsest`. A piece that no grid up to `coarsest`
// holds passes. The grids nest, so the pieces of a grid that no finer grid holds lie before and after the span of the
// next finer grid. `dropped` gets whether the line passes through a cell of those planes that dropped bins.
float lineTransmission(int frame, int coarsest, vec3 a, vec3 b, bool soft, out bool dropped)
{
    dropped = false;
    float pass = 1.0;
    vec2 inner = vec2(1.0, 0.0);
    for (int level = 0; level <= coarsest && pass > 0.0; ++level)
    {
        vec2 span = gridSpan(frame, level, a, b);
        if (span.x >= span.y)
            continue;
        if (inner.x >= inner.y)
            pass *= linePiecePass(frame, level, a, b, span.x, span.y, soft, soft ? PlaneSlab : 0.0, dropped);
        else
            pass *= linePiecePass(frame, level, a, b, span.x, inner.x, soft, soft ? PlaneSlab : 0.0, dropped)
                * linePiecePass(frame, level, a, b, inner.y, span.y, soft, soft ? PlaneSlab : 0.0, dropped);
        inner = span;
    }
    return pass;
}

// Whether the planes of a grid finer than `level` block the segment from `a` to `b`, in cells of `level`, inside that
// grid's box, by the bits of their masks (THE LINES' OCCLUDERS): the test that a line of the volume's own passes adds to
// the walk of its own level's planes. Only the part of the segment in the cells of `level` that dropped bins meets them:
// the span `dropped` of its t, which the walk of the level's own planes gave (PlaneHit). Elsewhere a cell keeps a plane
// of every bin that it holds.
//
// BOTH SIDES OF A BORDER (#191). Where the segment keeps one coordinate, it can run exactly along a border of the finer
// cells or of their masks' columns, as every line between two 1 m centers does (THE LATTICE LINES). A mask says only that
// a surface touches a column, so a thin part beside the line fills the columns on its side of the border and none on the
// other. So the lines BorderHair to each side of the segment decide it: 2 lines for one such axis, and the 4 lines around
// the segment for two. One line that is known to be open opens the segment, and it closes where a line closes and none is
// known to be open. A surface across the segment crosses all of them. Each line may close at a place of its own along the
// segment: two walls that fill one side each, or two walls of a closed box that meet near the segment, leave no way past
// it, and it closes.
//
// A line is known to be open only where the finer grids hold a whole record of it. A line outside their box has none, and a
// line through a finer cell that dropped bins itself has a part. Such a line can pass a wall that the cells dropped,
// so it does not count, and the other sides decide. When it counted as open, a wall across a line on the box's face
// passed the light, and so did a closed box whose corner cell on one side had dropped the wall that the three other
// sides held (LightVolumeDroppedPlanesTests).
const float BorderHair = 1.0 / 1024.0;

bool finerPlanesBlock(int level, vec3 a, vec3 b, vec2 dropped)
{
    if (level == 0 || dropped.x >= dropped.y)
        return false;
    int finer = level - 1;
    vec3 w = b - a;
    vec3 from = placeIn(finer, level, a + max(dropped.x, 0.0) * w);
    vec3 to = placeIn(finer, level, a + min(dropped.y, 1.0) * w);
    bvec3 along = equal(w, vec3(0.0));
    bool closed = false;
    for (int corner = 0; corner < 8; ++corner)
    {
        bvec3 high = bvec3((corner & 1) != 0, (corner & 2) != 0, (corner & 4) != 0);
        vec3 hair = vec3(0.0);
        bool counts = true;
        for (int k = 0; k < 3; ++k)
        {
            // An axis that the segment moves along has no sides, so its low one stands for both.
            if (along[k])
                hair[k] = high[k] ? BorderHair : -BorderHair;
            float beside = from[k] + hair[k];
            counts = counts && (along[k] ? beside >= 0.0 && beside <= float(sideOf(finer)) : !high[k]);
        }
        if (!counts)
            continue;
        bool droppedToo;
        if (lineTransmission(finer, finer, from + hair, to + hair, false, droppedToo) == 0.0)
            closed = true;
        else if (!droppedToo)
            return false;
    }
    return closed;
}

// The finest grid whose box holds `world` (in meters, in the grids' frame), at most `level`.
int finestGridAt(vec3 world, int level)
{
    for (int finer = 0; finer < level; ++finer)
    {
        vec4 grid = volume.grids[finer];
        vec3 local = (world - grid.xyz) / grid.w;
        if (all(greaterThanEqual(local, vec3(0.0))) && all(lessThanEqual(local, vec3(float(sideOf(finer))))))
            return finer;
    }
    return level;
}

// THE START (#155): a line of the reader starts in front of the place, so that it clears the place's own surface. The
// start lies a stand-off in front: a quarter cell of the grid whose planes the line meets first, and the capture's
// inset. Where another surface faces the place across a gap narrower than two stand-offs, such as a seat's back behind
// a person, the start goes to the middle of the gap instead, so that it always lies in the free space on the place's
// side. A start past that surface's plane made every line cross the plane, and the place went black. The search for
// that surface is part of the read, so it tests a plane as the read does: by the cover of its center mask at
// ReadCoverEdge (THE TWO MASKS). It leaves out the read mask's touch bits of thin parts. A thin part, such as the 1 cm
// end face of a plate that leans over the place, covers no column center, and its touch bits reach past it: the
// search took that face for a surface over the places beside the plate's foot, started their lines low and blacked
// them. The search also leaves out the planes whose slab holds the place (THE SLAB): they belong to the back of the
// place's own sheet, or stand off it by their fit error. A double-sided mesh, such as the cabin's roof panels, holds a
// back side on its front side. The capture's inset moves the back side's plane 1 mm behind the sheet, but a traced
// place can lie a millimeter or more behind its sheet, so that plane stands just in front of the place and faces it.
// The search took it for a surface across a gap, started the place's lines under it and blacked the panels in hard
// polygons.
//
// A plane that faces the place at a grazing angle is no gap in front of the place: a roof beam's side that stands on
// the roof panel and leans over it lies 8 times farther along the panel's normal than across to it. The search leaves
// a plane out of the gap as the place's own sheet only where the plane faces the place nearly squarely
// (ownSheetPlane). The other planes lean over the start: at the beam's foot, the start at the stand-off lay behind the beam's side, every
// line to the corners beyond it crossed the side, and the corner between the panel and the beam read as a dark band 5
// pixels wide, whose edges were 31 hard edges of the blind weight (#181). So the search keeps the grazing plane that
// lies nearest the place along its own normal, and the start moves out along that normal onto the plane where it lies
// behind it. The start then stays in the open air of the corner as the place nears the foot.
//
// The search reads the planes of the 0.25 m grid when the place lies in its box, as the lines do (THE LINES'
// OCCLUDERS), and otherwise the planes of the start's own grid. A coarse cell can drop the surface: the 0.5 m cell
// under a closed box 6 cm above a floor holds no plane of the box's 2 cm bottom wall, and the floor's lines of that
// level started 12.6 cm up, inside the box. A level's own line that starts in such a gap also meets the planes of the
// searched grid through the gap: from the start until it has risen by the whole gap along the place's normal, past the
// surface that the search found. Without that piece, 7 lines from places on a border between two 0.25 m cells still
// went through the wall, which the 0.5 m cell's planes did not hold. Both pieces of the line take one call of the walk.
// Naming the searched grid by finestGridAt, a second call of the walk, or a search kept across the reader's levels each
// raised the leaving light pass's shader from 192 to 252 vector registers, cut its waves per SIMD from 8 to 6 and
// slowed the pass by a fifth.

// Whether the search may leave out a plane that faces the place within one slab along `n` as part of the place's own
// sheet (THE START): `den` is the dot product of the plane's normal and `n` (below 0). Leaving the plane out puts the
// start at the stand-off, so it may only where the finest stand-off, a quarter cell, lies past the far side of the
// plane's slab, slab (1 + 1 / |den|) along `n`: there the read of a start at the stand-off and of a start at the slab's
// far side are the same as far as the plane goes (THE SLAB). That holds where |den| is at least 1/3. A plane that faces
// the place at a grazing angle, such as a roof beam's side beside its roof panel, lies 1 / |den| times farther along
// `n` than across to it, and its slab's far side lies past the stand-off, so the search always counts it (#181). The
// coarser levels' lines start 2 and 4 times farther out, but a start that lies past the plane can lie inside the
// solid behind it: by a test of the start grid's own stand-off, the search left out a face that leans over the place
// by 17°, and the 0.5 m level's start at the face's foot lay inside the block.
bool ownSheetPlane(float den)
{
    return abs(den) * (0.25 - PlaneSlab) >= PlaneSlab;
}

// How far along `n` the start of a place's lines may lie in front of a plane that faces the place (THE START), in
// cells: `t` cells along `n` from the place to the plane, `den` the dot product of the plane's normal and `n`. The cap
// is the middle of the gap, t / 2. For a plane that the search may leave out (ownSheetPlane), the cap falls linearly
// from one slab to two from the slab's far side, slab (1 + 1 / |den|), to t / 2, so that the start crosses the slab by
// degrees where the search finds or loses the plane. A plane that faces the place squarely, |den| = 1, so takes 3
// slabs minus the gap (THE SLAB).
float startCap(float t, float den)
{
    float farSide = PlaneSlab * (1.0 + 1.0 / abs(den));
    return max(0.5 * t, farSide - (farSide - PlaneSlab) * (t / PlaneSlab - 1.0));
}

// The planes of cell `c` that face the place (THE START): each plane that faces back along the unit vector `n` and
// whose center mask covers the point where the line along `n` from `p` crosses it. A plane faces back when its normal
// points against `n`: the place's own surface faces along `n`. A plane that the search may leave out (ownSheetPlane)
// counts past PlaneSlab along `n` (THE SLAB): `gap` gets the distance to the nearest such plane, and `cap` the nearest
// start that any of them allows (startCap), both in cells of `level` along `n`, where they are nearer than their values
// on entry. A grazing plane counts from one slab behind `p` along `n`: `graze` gets the normal and the distance of `p`
// in front of it along that normal, in cells, of the nearest such plane, where it is nearer than `graze.w` on entry.
// `p` and `c` are in cells of the level from its low corner.
void cellGapAlong(int level, ivec3 c, vec3 p, vec3 n, inout float gap, inout float cap, inout vec4 graze)
{
    int globalCell = firstCellOf(level) + cellIndex(level, c);
    vec3 cell = vec3(c);
    for (int s = 0; s < PlanesPerCell; ++s)
    {
        uvec2 packed = volume.planes[globalCell * PlanesPerCell + s];
        if (planeMaskOf(packed) == 0u)
            break;
        vec3 normal = planeNormalOf(packed);
        float den = dot(normal, n);
        if (den >= 0.0)
            continue;
        float t = (planeOffsetOf(packed) - dot(normal, p - cell - vec3(0.5))) / den;
        bool ownSheet = ownSheetPlane(den);
        float across0 = -t * den;
        if (ownSheet ? (t < PlaneSlab || 0.5 * t >= cap) : (t < -PlaneSlab || across0 >= graze.w))
            continue;
        vec3 at = p + n * t - cell;
        if (min(at.x, min(at.y, at.z)) < -PlaneSeamMargin || max(at.x, max(at.y, at.z)) > 1.0 + PlaneSeamMargin)
            continue;
        int axis = planeFacingOf(packed) / 2;
        vec2 across = vec2(at[(axis + 1) % 3], at[(axis + 2) % 3]);
        if (planeMaskCover(planeCentersOf(globalCell, s), across) >= ReadCoverEdge)
        {
            if (ownSheet)
            {
                gap = min(gap, t);
                cap = min(cap, startCap(t, den));
            }
            else
                graze = vec4(normal, across0);
        }
    }
}

// The search for the planes that face the place along the unit vector `n` from `p` (in cells of `level` from its low
// corner), up to two stand-offs, `standOff` cells (cellGapAlong): x gets the distance to the nearest such plane, or two
// stand-offs when there is none, and y the start's cap, at most the stand-off. `graze` gets the nearest grazing plane
// (cellGapAlong), or a distance of 10⁹ when there is none. The search walks the cells that the
// segment from `p` crosses, nearest first, until no plane in a farther cell can lower the cap, whose planes lie at least
// twice the cap away. Two stand-offs are at most about two cells, the reach of the 1 m grid's stand-off in cells of the
// 0.25 m grid, so the walk tests at most 8 cells, 1 or 2 on most places.
vec2 planeGapAlong(int level, vec3 p, vec3 n, float standOff, out vec4 graze)
{
    float gap = 2.0 * standOff;
    float cap = standOff;
    graze = vec4(0.0, 0.0, 0.0, 1e9);
    int side = sideOf(level);
    ivec3 c = clamp(ivec3(floor(p)), ivec3(0), ivec3(side - 1));
    ivec3 stepDir = ivec3(n.x > 0.0 ? 1 : -1, n.y > 0.0 ? 1 : -1, n.z > 0.0 ? 1 : -1);
    vec3 an = max(abs(n), vec3(1e-9));
    vec3 tDelta = 1.0 / an;
    vec3 tMax = (vec3(c) + vec3(greaterThan(n, vec3(0.0))) - p) * vec3(stepDir) / an;
    for (int step = 0; step < 8; ++step)
    {
        cellGapAlong(level, c, p, n, gap, cap, graze);
        float tOut = min(tMax.x, min(tMax.y, tMax.z));
        if (tOut >= 2.0 * cap)
            break;
        bvec3 next = equal(tMax, vec3(tOut));
        next = bvec3(next.x, next.y && !next.x, next.z && !next.x && !next.y);
        c += ivec3(next) * stepDir;
        tMax += vec3(next) * tDelta;
        if (any(lessThan(c, ivec3(0))) || any(greaterThanEqual(c, ivec3(side))))
            break;
    }
    return vec2(gap, cap);
}

// The stand-off of the lines of `level` (in meters): a quarter cell and the capture's inset (THE START).
float standOffOf(int level)
{
    return 0.25 * volume.grids[level].w + CaptureInset;
}

// The start of the lines of a place at `world` (in meters, in the grids' frame) on a surface with the unit normal
// `geometricNormal`, at the stand-off of `startGrid`, capped by the gap in front of the place (THE START, startCap), and
// moved out along the normal of the nearest grazing plane onto it where it lies behind that plane. The search reads
// `searchGrid`: the 0.25 m grid when the place lies in its box, and `startGrid` otherwise. It looks up to two
// stand-offs far, and `gap` gets the distance (in meters) to the surface that it found, or two stand-offs when it found
// none.
vec3 lineStart(int startGrid, vec3 world, vec3 geometricNormal, out int searchGrid, out float gap)
{
    float standOff = standOffOf(startGrid);
    vec4 finest = volume.grids[0];
    vec3 inFinest = (world - finest.xyz) / finest.w;
    bool inBox = all(greaterThanEqual(inFinest, vec3(0.0))) && all(lessThanEqual(inFinest, vec3(float(sideOf(0)))));
    searchGrid = inBox ? 0 : startGrid;
    vec4 grid = volume.grids[searchGrid];
    vec4 graze;
    vec2 found = planeGapAlong(searchGrid, (world - grid.xyz) / grid.w, geometricNormal, standOff / grid.w, graze) * grid.w;
    gap = found.x;
    float depth = found.y * -dot(graze.xyz, geometricNormal) - graze.w * grid.w;
    return world + found.y * geometricNormal + max(depth, 0.0) * graze.xyz;
}

// Regularization floor tau on the visible-weight denominator max(wVis, tau * wFront): keeps flat and slanted walls
// exact (where wVis >= tau * wFront) while smoothly fading tight contact creases to zero with no jump across base
// cell boundaries where all four shared corners have vis == 0.
const float VisRegularization = 0.25;

// THE READER (#146): a place `p` (in `level` cells) reads the eight cells around the point 0.45 cells in front of it
// along `geometricNormal`, with trilinear weights. A corner cell counts when its center lies in front of the surface and
// its weight is above 0, by its share: the share of the straight line to its center from the start that passes the
// planes. A line starts at a stand-off in front of the surface, or in the middle of a narrower gap (THE START). The
// level's own line takes the level's stand-off and meets the level's own planes, and the searched grid's planes through
// a narrower gap. The line of handed-down weight takes the stand-off of the finest grid that holds the place and meets
// the finest planes (lineTransmission, THE LINES' OCCLUDERS). The share is 1 or 0 except within about a tenth of a
// column of a plane's edge (THE MASK'S COVER). volumeCornerShares tests the lines, and volumeBlendLobes blends the
// lobes of the corners by their shares. The two split so that a caller can keep a place's corners and blend them
// again in another direction (#137).

// The lowest of the eight corner cells that `p` reads, and its trilinear weights' fractions.
ivec3 readerBase(int level, vec3 p, vec3 geometricNormal, out vec3 f)
{
    vec3 local = clamp(p + 0.45 * geometricNormal - 0.5, 0.0, float(sideOf(level) - 1));
    f = fract(local);
    return ivec3(floor(local));
}

// The eight corners that a place `p` reads on one level (THE READER): the cell of corner 0 and the trilinear fraction
// from readerBase, and the field point of corner i, the cell ivec3(i & 1, (i >> 1) & 1, i >> 2) from the base (THE
// FIELD POINT). A caller builds them once per place and level, and the shares and the blend read them, so each corner's
// field point loads once.
struct VolumeCorners
{
    ivec3 base;
    vec3 f;
    vec3 points[8];
};

VolumeCorners volumeCornersOf(int level, vec3 p, vec3 geometricNormal)
{
    VolumeCorners corners;
    corners.base = readerBase(level, p, geometricNormal, corners.f);
    int last = sideOf(level) - 1;
    for (int i = 0; i < 8; ++i)
        corners.points[i] = fieldPointOf(level, min(corners.base + ivec3(i & 1, (i >> 1) & 1, i >> 2), ivec3(last)));
    return corners;
}

// The shares of the corners `corners` of `p`: share i for corner i, 0 for a corner behind the surface or of weight 0.
// `handedDown` picks the lines of handed-down weight, which meet the finest planes, over the level's own lines (THE
// READER).
void volumeCornerShares(
    int level, vec3 p, vec3 geometricNormal, VolumeCorners corners, bool handedDown, out float shares[8])
{
    vec4 grid = volume.grids[level];
    vec3 world = grid.xyz + p * grid.w;
    int startGrid = handedDown ? finestGridAt(world, level) : level;
    int searchGrid;
    float gap;
    vec3 start = lineStart(startGrid, world, geometricNormal, searchGrid, gap);
    bool throughGap = !handedDown && level > searchGrid && gap < 2.0 * standOffOf(startGrid);
    // The level's own line takes the slab of the grid that the start's search read (THE SLAB), so that a start in
    // front of the surface that the search found stays in front of that surface's planes on the level.
    float ownSlab = PlaneSlab * volume.grids[searchGrid].w / grid.w;
    bool dropped = false; // The read takes the planes that the cells kept.
    for (int i = 0; i < 8; ++i)
    {
        shares[i] = 0.0;
        vec3 point = corners.points[i];
        if (dot(point - p, geometricNormal) <= 0.0)
            continue;
        vec3 w = mix(1.0 - corners.f, corners.f, vec3(i & 1, (i >> 1) & 1, i >> 2));
        if (w.x * w.y * w.z <= 0.0)
            continue;
        vec3 end = grid.xyz + point * grid.w;
        if (handedDown)
            shares[i] = lineTransmission(CameraFrame, level, start, end, true, dropped);
        else
        {
            // The level's own planes, then the finest planes through the gap (THE START): one call of the walk, so that
            // the shader keeps one copy of it.
            float rise = dot(end - start, geometricNormal);
            int pieces = throughGap && rise > 0.0 ? 2 : 1;
            float pass = 1.0;
            for (int piece = 0; piece < pieces && pass > 0.0; ++piece)
                pass *= linePiecePass(CameraFrame, piece == 0 ? level : searchGrid, start, end, 0.0,
                    piece == 0 ? 1.0 : min(1.0, gap / rise), true, piece == 0 ? ownSlab : PlaneSlab, dropped);
            shares[i] = pass;
        }
    }
}

// The corners whose share is at least 1/2, bit i for share i: what a caller keeps of a place's corners in one byte
// (#137).
uint volumeCornerBits(float shares[8])
{
    uint bits = 0u;
    for (int i = 0; i < 8; ++i)
        if (shares[i] >= 0.5)
            bits |= 1u << uint(i);
    return bits;
}

// The shares of the corners `bits`: 1 for a set bit and 0 for a clear one.
void volumeSharesOfBits(uint bits, out float shares[8])
{
    for (int i = 0; i < 8; ++i)
        shares[i] = float((bits >> uint(i)) & 1u);
}

// Blends the smooth regularized trilinear diffuse and/or glossy lobes of the corners `corners` of `p` by their shares
// `shares`
// (volumeCornerShares), and returns the part of the level's weight that its corners see, from 0 to 1 (THE HAND-DOWN in
// volume_receive.glsl): min(1, wVis / (VisRegularization × wFront)), so 1 where the regularization floor does not act.
// The lobes are that part times the mean of the seen corners' lobes. Callers pass compile-time booleans so unused lobe
// lookups fold away.
float volumeBlendLobes(
    int level,
    vec3 p,
    vec3 geometricNormal,
    VolumeCorners corners,
    float shares[8],
    bool wantDiffuse,
    vec3 diffuseDir,
    bool wantGlossy,
    vec3 glossyDir,
    out vec4 diffuse,
    out vec4 glossy
)
{
    diffuse = vec4(0.0);
    glossy = vec4(0.0);
    int last = sideOf(level) - 1;
    int levelFirst = firstCellOf(level);
    float wFront = 0.0;
    float wVis = 0.0;
    for (int i = 0; i < 8; ++i)
    {
        ivec3 corner = ivec3(i & 1, (i >> 1) & 1, i >> 2);
        if (dot(corners.points[i] - p, geometricNormal) <= 0.0)
            continue;
        vec3 w = mix(1.0 - corners.f, corners.f, vec3(corner));
        float wt = w.x * w.y * w.z;
        wFront += wt;
        float seen = wt * shares[i];
        if (seen <= 0.0)
            continue;
        wVis += seen;
        ivec3 cellCoord = min(corners.base + corner, ivec3(last));
        int first = (levelFirst + cellIndex(level, cellCoord)) * 12;
        if (wantDiffuse)
            diffuse += seen * volumeLobes(first, diffuseDir);
        if (wantGlossy)
            glossy += seen * volumeLobes(first + 6, glossyDir);
    }
    float denom = max(wVis, VisRegularization * wFront);
    if (denom > 1e-6)
    {
        float invDenom = 1.0 / denom;
        if (wantDiffuse)
            diffuse *= invDenom;
        if (wantGlossy)
            glossy *= invDenom;
    }
    return wFront > 0.0 ? min(1.0, wVis / (VisRegularization * wFront)) : 0.0;
}

// Reads the lobes at `p` through its own corners' shares (THE READER), and returns the part of the level's weight that
// its corners see (volumeBlendLobes).
float volumeSampleLobes(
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
    VolumeCorners corners = volumeCornersOf(level, p, geometricNormal);
    float shares[8];
    volumeCornerShares(level, p, geometricNormal, corners, false, shares);
    return volumeBlendLobes(
        level, p, geometricNormal, corners, shares, wantDiffuse, diffuseDir, wantGlossy, glossyDir, diffuse, glossy);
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
