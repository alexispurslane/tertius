// The shape of the directional light volume's grids (LightVolumePass holds the C# copy of these numbers). Three nested
// grids, finest first, in the axes of the camera's reference frame. Each grid stores sideOf cells per axis. Its reach is
// one cell less on each face, and its share falls to 0 over the reach's last cell, centered on the camera
// (volume.glsl, levelWeight). The camera stands within half a cell of the grid's middle, so the cell beyond the reach
// on each face keeps every place where the share is not 0 within the stored cells.
#ifndef TERTIUS_VOLUME_LAYOUT_GLSL
#define TERTIUS_VOLUME_LAYOUT_GLSL

const int Levels = 3;
const int MaxSide = 20;
const int Directions = 32;
// 16³ + 16³ + 18³ cells: the sum of cellsOf over the levels.
const int CellCount = 19664;
// The pixels per row of the shading pass's raster, which holds one pixel per cell face at bucketIndex
// (volume_shade.frag): 21 rows of 4096 cover the 84,144 faces.
const int FaceColumns = 4096;

// The cells per axis that a level stores.
int sideOf(int level)
{
    return level == Levels - 1 ? 20 : 18;
}
// The cells per axis of a level's reach, the cube around the camera where its share is not 0.
int reachOf(int level)
{
    return sideOf(level) - 2;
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
// The surface bucket of a cell face: each cell holds six, one for each signed axis.
int bucketIndex(int level, ivec3 c, int side)
{
    return (firstCellOf(level) + cellIndex(level, c)) * 6 + side;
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

#endif
