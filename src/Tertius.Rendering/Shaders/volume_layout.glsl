// The shape of the directional light volume's grids (LightVolumePass holds the C# copy of these numbers). Three nested
// grids, finest first, in the axes of the camera's reference frame. Each grid stores sideOf cells per axis, and its
// share falls to 0 toward its faces, centered on the camera (volume.glsl, shareAt).
#ifndef TERTIUS_VOLUME_LAYOUT_GLSL
#define TERTIUS_VOLUME_LAYOUT_GLSL

// RESEARCH #197, design B: a fourth grid with 2 m cells. The outer grid keeps 18 cells a side, the 1 m grid takes 16.
#ifdef TERTIUS_RESEARCH_197_B
const int Levels = 4;
#else
const int Levels = 3;
#endif
const int FineSide = 16;
const int MaxSide = 18;
const int Directions = 32;
const int Taps = 27;
// The sum of cellsOf over the levels: 16³ + 16³ + 18³ = 14,024 cells.
const int CellCount = (Levels - 1) * FineSide * FineSide * FineSide + MaxSide * MaxSide * MaxSide;
// The pixels per row of the shading pass's raster, which holds one pixel per plane slot at planeSlotIndex
// (volume_shade.frag): 21 rows of 4096 cover the 84,144 slots.
const int PlaneColumns = 4096;
// THE CELL OF A FRAGMENT (#101): how far in front of its surface, along the surface's outward normal, in meters, the
// capture (volume_capture.comp) shifts a surface point before picking its cell or sub-voxel.
const float CaptureInset = 0.001;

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
