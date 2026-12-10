// The shape of the directional light volume's grids (LightVolumePass holds the C# copy of these numbers). Three nested
// grids, finest first, in the axes of the camera's reference frame. Each grid stores sideOf cells per axis, and its
// share falls to 0 toward its faces, centered on the camera (volume.glsl, shareAt).
#ifndef TERTIUS_VOLUME_LAYOUT_GLSL
#define TERTIUS_VOLUME_LAYOUT_GLSL

const int Levels = 3;
const int FineSide = 16;
const int MaxSide = 18;
const int Directions = 32;
const int Taps = 27;
// 16³ + 16³ + 18³ cells: the sum of cellsOf over the levels.
const int CellCount = 14024;
// The taps of volume_source_border.comp: the length of LightVolumePass.BorderTaps, which a test compares.
const int ListedBorderTaps = 48104;
// The pixels per row of the shading pass's raster, which holds one pixel per plane slot at planeSlotIndex
// (volume_shade.frag): 21 rows of 4096 cover the 84,144 slots.
const int PlaneColumns = 4096;
// THE CELL OF A FRAGMENT (#101): how far in front of its surface, along the surface's outward normal, in meters, the
// capture (volume_capture.comp) shifts a surface point before picking its cell or sub-voxel.
const float CaptureInset = 0.001;

// THE FAR BOX (#208): the outer grid's box less FarBoxInset meters on every side. The far store (EnvironmentMap.FarLight)
// draws the surfaces outside it, and those inside it that the eye sees as a thin strip. The lines that read the far store
// start on the outer grid's faces (volume.glsl, THE BORDER'S PLACES). The inset holds each surface that a move of the grid
// by one cell uncovers before the move, though the faces of the store are up to a turn old.
//
// THE STRIP keeps the surfaces that close a room further in. Take a floor that runs on past the face. A steep line that
// starts above it crosses it just past the face. The eye then sees the line go behind the floor, and the line stays behind
// it only up to the floor's last drawn part. A march that steps over the part between takes the light beyond the floor. For
// an eye at the distance h from the surface's plane, a surface at the distance r, and a ray that leaves the outer grid's box
// at the distance f, the part from the surface to the face is a strip of
//     h (1 / r − 1 / f)
// radians. The store keeps a surface whose strip is at most √2 steps of the read (farStripLimit). So every floor and wall
// that crosses the face shows there as a strip of √2 steps, or of more where its part outside the far box alone is thicker.
// Toward an edge of the box the read can cross the strip at 45°, where √2 steps are one step along the arc. A limit that
// does not follow the step fails: at a face size of 32 texels, with a step of 5.6°, a strip of 2° let the glowing ground
// below a closed hall light its floor.
//
// A surface in the store takes light away: a place behind it takes none of the light beyond it (far_light.glsl, THE LINE).
// The strip bounds that loss to 2° of the eye's view for each plane, at a face size of 128 texels. A far box 5 m smaller than the outer grid's box also
// closed the rooms, but it drew whole window frames, and the far light of a cabin with windows fell from 0.79 to 0.37 of the
// traced light (docs/research/issue-208). The kept surfaces add no light twice where a plane stops the store's light at the
// face.
const float FarBoxInset = 1.0;
// The thickest strip inside the far box that a far store of `size` texels a side keeps, in rad. The step of the read is
// π / size (far_light.glsl, farArcSteps).
float farStripLimit(int size)
{
    return 1.4142136 * 3.14159265 / float(size);
}

// The cells per axis that a level stores.
int sideOf(int level)
{
    return level == Levels - 1 ? MaxSide : FineSide;
}
int cellsOf(int level)
{
    int side = sideOf(level);
    return side * side * side;
}
// The levels lie one after another, finest first.
int firstCellOf(int level)
{
    int first = 0;
    for (int finer = 0; finer < level; ++finer)
        first += cellsOf(finer);
    return first;
}
int levelOfCell(int cell)
{
    int level = 0;
    while (level + 1 < Levels && cell >= firstCellOf(level + 1))
        ++level;
    return level;
}
int cellIndex(int level, ivec3 c)
{
    int side = sideOf(level);
    return c.x + side * (c.y + side * c.z);
}
ivec3 coordinates(int level, int i)
{
    int side = sideOf(level);
    return ivec3(i % side, (i / side) % side, i / (side * side));
}
bool withinGrid(int level, ivec3 c)
{
    return all(greaterThanEqual(c, ivec3(0))) && all(lessThan(c, ivec3(sideOf(level))));
}
// The index of a direction's transfer at a cell of a level: each level holds its directions one after another.
int fieldIndex(int level, int direction, int cell)
{
    return Directions * firstCellOf(level) + direction * cellsOf(level) + cell;
}
// The slot index of a tap vector v in {-1, 0, 1}³: slot 13 is v = (0, 0, 0).
int tapVectorIndex(ivec3 v)
{
    return (v.x + 1) + 3 * (v.y + 1) + 9 * (v.z + 1);
}
// The tap vector v in {-1, 0, 1}³ for slot in 0..26.
ivec3 tapVector(int slot)
{
    return ivec3(slot % 3, (slot / 3) % 3, slot / 9) - 1;
}

#endif
