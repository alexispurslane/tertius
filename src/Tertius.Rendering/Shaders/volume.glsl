// The directional light volume's buffer (volume_layout.glsl has the grids' shape).
// Each signed dominant-normal bucket sums geometry in units of 1/4096 of one cell face.
#include "volume_layout.glsl"
const float EmissionScale = 4.0;
const float NeutralSourceShare = 0.02;
// The color words of a cell face sum, in integers, products as small as area x weight x colored part, and one fragment
// adds up to 64 area units: a pixel holds 256 of a face's 4096, and each of its CaptureSamples samples is a fragment
// (#104). A faint tint's colored part of about 0.1 at the weight 0.02 gives 0.02 x 0.1 x 64, about an eighth of a step
// per fragment at one step per unit, so its wash would round away. 256 steps per unit keep about 33, as 64 did when a
// fragment was a whole pixel. A face that one surface covers whole sums 4096 x 256 words of gray paint at most.
const float ReflectanceScale = 256.0;
// The steps per cell of a surface's place in its cell (SurfacePlaces). One fragment that covers its sample whole adds 64
// area units, so a step of 1/256 cell keeps a single fragment's place to at most about 1/16384 cell.
const float SurfacePlaceScale = 256.0;
// THE CELL OF A FRAGMENT (#101): how far in front of its surface, along the surface's outward normal, in meters, the
// capture (volume_surface.frag) takes the place by which it picks a fragment's cells and its place in its cell. Content
// is authored on round coordinates, and every grid's lattice passes through the origin of the camera's frame, so a floor
// or a wall often lies exactly on a cell border. There a fragment's camera-relative place rounded to either side by
// where the camera stood, and its whole surface moved between two cells from frame to frame, in every grid. In front of
// its surface, the fragment lies in every frame in the cell that the surface's own receivers read: a receiver reads the
// cell 0.45 cell in front of its pixel along its normal (volume_receive.glsl). 1 mm is far above the rounding of a
// camera-relative place within the outer grid, about 1e-6 m at its 9 m, and moves a place in its cell by at most 1/250
// of the finest cell. A place behind the surface was the wrong side: the floor's paint left the cell that its pixels
// read (#93's first repair).
const float CaptureInset = 0.001;
struct SurfaceBucket
{
    ivec4 areaNormal; // xyz oriented area vector, w area
    // The paint sums of the restraint (capturedPaint), in ReflectanceScale steps per unit of area x reflectance: rgb
    // area times the paints' weighted colored parts, w area times their gray levels.
    uvec4 color;
    // rgb holds one of two things, by pass. After the capture (volume_surface.frag): area times emission, as integers
    // at EmissionScale. After the outgoing pass (volume_outgoing.comp): area times total outgoing radiance, as float
    // bits, in every bucket with area. A raster write adds the 64 units of one sample's projected area, so a
    // bucket with nonzero emission words has area, and the restriction and the source pass read only float bits. w is
    // unused.
    uvec4 source;
};
// THE TWO GROUPS OF A FACE (#93). A cell face sends, for each of its groups, the group's paint times the lamps' light at
// the group's place: the surfaces at rest in the lattice's frame (PreparedInstance.AtRest) and the movers. The class
// chooses the sample. Paint, cover and glow stay per face (SurfaceBucket). ARCHITECTURE.md ("Directional light volume")
// holds the model's reasons and its named misbehaviors.
//
// The groups' sums. The owned sums (SurfaceBucket, and SurfacePlaces.owned) say how much of the surface this grid owns:
// each fragment at its capture weight, the hand-over's 1 - share of the finer grid (volume_surface.frag). The lasting
// group's place is a property of the lasting surface as the lattice sees it: the plain sums of every fragment in the
// cell of an instance at rest, at its plain area, also where the finer grid owns the fragment whole, so neither the
// hand-over nor the camera's place moves it. The movers' group keeps its own owned sums (SurfacePlaces.movers,
// moversNormal, moversPaint): its place is where its owned paint lies, and its paint is part of the face's paint, so
// the lasting group's paint is the face's less the movers'. The movers' place counts each fragment at its capture
// weight, not at its plain area, so the sample lies where the paint that this grid sends lies: a place by plain area
// put the sample of a mover in the hand-over's band at paint that the finer grid sends, where the light can differ
// (#93's design P, its fault at frame 137 of the corridor walk).
//
// Per cell face, at bucketIndex: the capture (volume_surface.frag) writes these words, and the shading and outgoing
// passes read them. They lie apart from SurfaceBucket because the passes that stream the records (the restriction, the
// sources and the filter) do not use them: inside the record, the owned place alone made each record 64 bytes in place
// of 48, and those passes 0.055 ms slower on the timing deck (#73). The restriction leaves them alone, so a face's groups
// are its own capture's. The per-frame clear zeroes them with the records.
struct SurfacePlaces
{
    // xyz the owned sums of area times the fragments' place in the cell along x, y and z, from the cell's low corner, in
    // SurfacePlaceScale steps per cell; w is unused. Only the finest grid writes and reads them (lastingSums): the
    // coarser grids' lasting surface takes its place from `plain`.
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
    vec4 grids[Levels]; // lowest corner relative to the camera (m), cell width (m)
    uvec4 stats;        // x lighting evaluations
    SurfaceBucket surfaces[CellCount * 6];
    // Per cell face, at bucketIndex: the sums of both groups' places, and the movers' paint (SurfacePlaces).
    SurfacePlaces surfacePlaces[CellCount * 6];
    // Per cell face, at bucketIndex: the light of each group at its place. The shading pass writes a group's light where
    // the group holds paint, and the outgoing pass reads it there (groupPaint).
    FaceLight lastingLight[CellCount * 6];
    FaceLight moversLight[CellCount * 6];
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
// Whether the sweep's tap at `offset` (sweepTap) lies across the cell faces on `axis`: one cell back along that axis.
// A cell face with surface reads only the taps that cross its axis (volume_filter.comp, #49), and a wall cell passes on
// only the taps that do not cross its wall's axis (volume_sweep.comp, the layer rule of #47).
bool tapCrossesAxis(ivec3 offset, int axis)
{
    return offset[axis] != 0;
}
// The layer rule (#47): the source pass marks each axis on which a surface spans the cell (WallAcross) in the
// sign bit of the transfer's rgb, which holds a sum of light and so is never negative. The source pass writes the
// transfer and its marks with packTransfer, and the sweep reads them with wallAxes and transferOf.
const float WallAcross = 0.9;
uvec3 wallAxes(uvec4 transferBits)
{
    return transferBits.xyz >> 31;
}
vec4 transferOf(uvec4 transferBits)
{
    return uintBitsToFloat(uvec4(transferBits.xyz & 0x7fffffffu, transferBits.w));
}
uvec4 packTransfer(vec4 transfer, uvec3 walls)
{
    return floatBitsToUint(transfer) | uvec4(walls << 31, 0u);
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
// corner to 1 at its high corner along each axis, and the normal as a sum of area times normal. A group whose area words
// all round to 0 has place sums of 0 and gets the cell's low corner; it carries at most about 0.2% of the paint of a
// white surface that covers the face whole (#93's hardening).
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
// Whether the cell face `k` reflects direct light: the paint sums of its own captured surface are not zero. The shading
// pass writes a group's light in a frame exactly where the group holds paint, and the outgoing pass reads it only there.
// The lights are never cleared, so other words hold an older frame's light or the buffer's first bits, which can be any
// bits. Both passes run before the restriction adds a finer grid's paint to a parent face, so they see the same sums.
bool reflectsDirectLight(int k)
{
    return any(notEqual(volume.surfaces[k].color, uvec4(0)));
}

vec4 outgoingOf(uvec4 pair)
{
    return vec4(unpackHalf2x16(pair.x).y, unpackHalf2x16(pair.y).y, unpackHalf2x16(pair.z).y, unpackHalf2x16(pair.w).y);
}
vec4 incomingOf(uvec4 pair)
{
    return vec4(unpackHalf2x16(pair.x).x, unpackHalf2x16(pair.y).x, unpackHalf2x16(pair.z).x, unpackHalf2x16(pair.w).x);
}

// THE SHARE (#75): the part of the light at a place that a level gives, from 0 to 1, before the coarser levels give the
// rest. Let H be half the cells per axis that the level stores (sideOf). The camera stands within half a cell of the
// grid's middle, so the centers of the outermost stored cells lie between H - 1 and H cells from the camera, by the
// largest distance along the camera frame's axes, and a cell enters and leaves the grid at H. A user that reads the
// level at a place reaches `readSpan` cells beyond it toward the faces, so its share is 0 from H - readSpan cells, where
// its read would leave the stored cells, and falls from 1 over the cell before that: it is 1 up to H - readSpan - 1. The
// share depends on the camera's place alone and not on where the grid snapped, so a snap changes no share. The users and
// their read spans (ARCHITECTURE.md, "Directional light volume"):
// - cellShare, read span 0: the transport (volume_sweep.comp) and the capture's transfer to the coarser level
//   (volume_surface.frag, volume_restrict.comp) take one cell at its center.
// - readShare, read span 1.5: a screen pixel (volume_receive.glsl) interpolates between cell centers, half a cell each
//   way, from a place up to 0.45 cells off its surface.
// The cells between H - 1.5 and H hold their own light and feed the inner cells, and no pixel reads them. `p` is the
// place in the level's cells, and the camera stands at -grid.xyz / grid.w.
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
