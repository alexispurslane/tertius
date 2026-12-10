#ifndef TERTIUS_VOLUME_MOVERS_GLSL
#define TERTIUS_VOLUME_MOVERS_GLSL
// THE MOVERS' BUNDLE (#191). A tap takes the light that its source cell S holds along one line to its cell C (THE TAPS in
// volume_source.comp). Against surfaces at rest, one line that passes 0 or 1 is enough: what it decides stays. Against a
// mover it was not. A walker's leg that crossed the line closed the whole tap, so the leg blocked 2 to 5 times its
// silhouette, and it switched the tap as it walked. The floor of #189's walk then jumped by up to 8 levels of 255 in a frame.
//
// So the two groups of surfaces (THE GROUPS' PLANES in volume.glsl) block in two ways. The surfaces at rest alone decide
// the tap's word, the planes' visibility, the field points and the separated taps, as if no mover were there. The movers
// then stand in front: a bundle of BundleLines parallel lines measures the share of the tap that they stop. The light, the
// cover and the pass of the surfaces at rest keep the rest of it, and the stopped share takes the light of the movers that
// stop it (standMoversInFront in volume_prep.comp). So a mover keeps its own light, however much it blocks.
//
// The lines. They start on a checkerboard of the cell face's 4 × 4 lattice around S's center, across the first axis that the
// tap moves along, and they run along the tap's step. The bundles of neighbor cells tile that face, so each place
// across the light belongs to one bundle of each direction, and the lines pass through the middles of the masks'
// columns, never along a border of them. The pattern is fixed, so a scene gives the same light in each frame.
//
// What a line loses. A body is closed, so a line that crosses it enters through one plane and leaves through another, often
// in two taps. Only the planes that the light leaves a body through count, so a body that straddles a cell's center is not
// blocked twice. A sheet with one side may have only planes that the light enters: they count where the line leaves no
// mover on this step or the next one. A column that the movers cover whole blocks the line, and the columns at their rim
// block the share that the plane's area leaves for them (addMoverPlane in volume_planes.comp).
//
// Which lines count. Two taps in a row each take an average over their lines, and the product of two averages lets light
// through a panel that stops three quarters of the lines in one cell and the last quarter in the next: 8% behind a panel
// turned by 25 degrees. The light that S holds came through the lines that the step before left open. So each line of an
// open tap weighs what the movers of the step before left of it, and nothing where a plane at rest closes it.
// A closed tap sends the light of the planes at rest that close it. Only movers past the last of them on the line stand
// in front of it.
//
// The passes. A tap near movers needs the lines of three steps: its own, the one before and the one after. Those are the
// taps of its neighbors. So volume_mover_steps.comp walks the planes of each step once, for both of its opposite taps,
// and volume_movers.comp puts the three together. The border taps and the hand-over taps (volume_movers_border.comp) start in
// the coarser grid, so they have no step before. The two taps' passes list the taps near a mover (listMoverTap), and a tap
// away from movers costs nothing more.
const int BundleLines = 8;
const int Groups = BundleLines / 4; // the lines go in groups of four, one per component
const uint AllLines = (1u << uint(BundleLines)) - 1u;

// The offsets of the four lines of group `g` from the bundle's middle, in cells, along the two axes after its axis.
vec4 lineU(int g) { return vec4(-0.375, 0.125, -0.125, 0.375); }
vec4 lineV(int g) { return vec4(-0.375, -0.375, -0.125, -0.125) + float(g) * 0.5; }

// How far past its cell a movers' plane may lie along its facing, in cells: the plane is the mean of a curved surface, so
// its edges can leave the cell that holds the surface.
const float MoverMargin = 0.125;

// What the movers do on the step of one tap, from volume_mover_steps.comp to volume_movers.comp. The steps share the memory of
// the bins (THE BINS in volume.glsl): the last reader of the bins is volume_planes.comp, and the sweeps' preparation writes
// there only after the movers' passes.
struct MoverStep
{
    uvec2 outs;  // unorm8 per line: what the planes that the light leaves a mover through block of it
    uvec2 ins;   // unorm8 per line: what the planes that the light enters a mover through block of it
    uvec2 front; // x: two stops of 13 bits (packStop), then unorm6 how much of S's planes the movers hide from the next
                 // step. y: the third stop, then from bit 13 a bit per line that no plane at rest closes
};
layout(set = VOLUME_SET, binding = VOLUME_BINDING, std430) VOLUME_ACCESS buffer MoverSteps
{
    layout(offset = 16155712) MoverStep moverSteps[CellCount * Taps]; // stale in a tap without TapMoversBit
}
volumeMovers;

// Where the lines a + offset + t w cross one plane of a cell, in cells from the cell's low corner: t, the places x and y
// across the plane's facing and z along it, each linear in the line's offsets u and v.
struct Crossing
{
    vec4 middle; // t, x, y and z of the line without an offset
    vec4 byU;
    vec4 byV;
};

// The crossing of the plane `packed`, whose normal is `n` and for which `den` is dot(n, w).
Crossing crossingOf(uvec2 packed, vec3 n, float den, vec3 a, vec3 w, int axis)
{
    int u = (axis + 1) % 3, v = (axis + 2) % 3;
    int facing = planeFacingOf(packed) / 2;
    ivec3 order = ivec3((facing + 1) % 3, (facing + 2) % 3, facing);
    vec3 along = vec3(w[order.x], w[order.y], w[order.z]);
    float t = (planeOffsetOf(packed) - dot(n, a - vec3(0.5))) / den;
    float tu = -n[u] / den;
    float tv = -n[v] / den;
    Crossing crossing;
    crossing.middle = vec4(t, vec3(a[order.x], a[order.y], a[order.z]) + along * t);
    crossing.byU = vec4(tu, along * tu + vec3(equal(order, ivec3(u))));
    crossing.byV = vec4(tv, along * tv + vec3(equal(order, ivec3(v))));
    return crossing;
}

void crossingAt(Crossing crossing, vec4 u, vec4 v, out vec4 t, out vec4 x, out vec4 y, out vec4 z)
{
    t = crossing.middle.x + u * crossing.byU.x + v * crossing.byV.x;
    x = crossing.middle.y + u * crossing.byU.y + v * crossing.byV.y;
    y = crossing.middle.z + u * crossing.byU.z + v * crossing.byV.z;
    z = crossing.middle.w + u * crossing.byU.w + v * crossing.byV.w;
}

// The bits of the column masks `mask` at the places x and y, as 0 or 1.
vec4 maskAt(uint mask, vec4 x, vec4 y)
{
    uvec4 column = uvec4(clamp(x * 4.0, 0.0, 3.5)) + 4u * uvec4(clamp(y * 4.0, 0.0, 3.5));
    return vec4((uvec4(mask) >> column) & 1u);
}

// 1 where x lies in [-margin, 1 + margin], else 0.
vec4 inCell(vec4 x, float margin) { return step(abs(x - 0.5), vec4(0.5 + margin)); }

// 1 where a line meets a touched column of a plane at rest within its cell and t within [t0, t1), else 0.
vec4 meetsRest(uint mask, vec4 t, vec4 x, vec4 y, vec4 z, float t0, float t1)
{
    return inCell(x, PlaneSeamMargin) * inCell(y, PlaneSeamMargin) * inCell(z, PlaneSeamMargin) * step(vec4(t0), t)
        * (1.0 - step(vec4(t1), t)) * maskAt(mask, x, y);
}

// The share of each line that a movers' plane blocks within its cell and t within [t0, t1). `weights` is the third word of the
// plane: its whole columns, then unorm16 what its other touched columns block.
vec4 blockedByMover(uint mask, uint weights, vec4 t, vec4 x, vec4 y, vec4 z, float t0, float t1)
{
    vec4 block = mix(vec4(float(weights >> 16u) * (1.0 / 65535.0)), vec4(1.0), maskAt(weights & 0xffffu, x, y));
    return inCell(x, 0.0) * inCell(y, 0.0) * inCell(z, MoverMargin) * step(vec4(t0), t) * (1.0 - step(vec4(t1), t))
        * maskAt(mask, x, y) * block;
}

// A bit per line of group `g` where `lines` is above 0.
uint lineBits(vec4 lines, int g)
{
    uvec4 bits = uvec4(greaterThan(lines, vec4(0.0))) << uvec4(0u, 1u, 2u, 3u);
    return (bits.x | bits.y | bits.z | bits.w) << uint(4 * g);
}

// 1 for each line of group `g` whose bit is set, else 0.
vec4 linesOf(uint bits, int g)
{
    return vec4((uvec4(bits >> uint(4 * g)) >> uvec4(0u, 1u, 2u, 3u)) & 1u);
}

// The three planes that stop the most lines, from the most: each the sum of what it stops, in 1/1024 of a line, over 9 bits of
// its place (MoverStop in volume.glsl).
void addStop(inout uvec3 stops, float lines, uint place)
{
    uint word = (uint(lines * 1024.0) << 9u) | place;
    uint second = min(stops.x, word);
    stops.x = max(stops.x, word);
    uint third = min(stops.y, second);
    stops.y = max(stops.y, second);
    stops.z = max(stops.z, third);
}

// The sum of what the three planes stop, in the units of addStop, at least 1.
float stopsTotal(uvec3 stops)
{
    return max(float((stops.x >> 9u) + (stops.y >> 9u) + (stops.z >> 9u)), 1.0);
}

// The share of each line that movers stop, from what the planes that the light leaves a mover through (`outs`) and enters one
// through (`ins`) block, and what the former block on the next step (`next`).
vec4 stopped(vec4 outs, vec4 ins, vec4 next)
{
    vec4 sheet = min(ins, 1.0) * (1.0 - step(1e-6, next));
    return mix(sheet, min(outs, 1.0), step(1e-6, outs));
}

#endif
