// The shape of the directional light volume's grids (LightVolumePass holds the C# copy of these numbers). Three nested
// grids, finest first, in the axes of the camera's reference frame. Each grid's receivers use a reach of 16 cells per
// axis. The two inner grids store exactly that. The outer grid also stores a guard shell of one cell on each face, so
// 18 cells per axis: its reach can then follow the camera continuously and still read only stored cells
// (volume_receive.glsl, levelWeight).
#ifndef TERTIUS_VOLUME_LAYOUT_GLSL
#define TERTIUS_VOLUME_LAYOUT_GLSL

const int Levels = 3;
const int Reach = 16;
const int MaxSide = 18;
const int Directions = 32;
// 2 × 16³ + 18³ cells.
const int CellCount = 14024;
// The words of the occupied bits, one bit per cell, rounded up to whole 16-byte blocks.
const int OccupiedWords = 440;
// The capture's samples per cell along each axis of a cell face (LightVolumePass.CaptureSamplesPerCell): it knows a
// plate's plane exactly and the plate's extent in that plane to one sample.
const int CaptureSamplesPerCell = 4;
// The lighting groups of all levels: 4 x 4 x 4 in each inner grid and 6 x 6 x 6 in the outer grid.
const int TileCount = 344;

// The cells beyond the reach on each face of a level's grid.
int guardOf(int level)
{
    return level == Levels - 1 ? 1 : 0;
}
int sideOf(int level)
{
    return Reach + 2 * guardOf(level);
}
int cellsOf(int level)
{
    int side = sideOf(level);
    return side * side * side;
}
// Every level before the outer one holds Reach³ cells.
int firstCellOf(int level)
{
    return level * Reach * Reach * Reach;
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

// The lights are evaluated once per lighting group and surface side (volume_shade.frag). A group is a block of up to
// 4 × 4 × 4 cells whose faces lie at whole multiples of 4 cells from the grid's center. So the 16 central cells of the
// outer grid keep the groups that a 16-cell grid has, and its guard shell forms groups one cell deep.
int tilesPerAxisOf(int level)
{
    return 2 * ((sideOf(level) / 2 + 3) / 4);
}
int tileShiftOf(int level)
{
    return 2 * tilesPerAxisOf(level) - sideOf(level) / 2;
}
int tilesOf(int level)
{
    int n = tilesPerAxisOf(level);
    return n * n * n;
}
// The index of a level's first lighting group among all levels' groups.
int firstTileOf(int level)
{
    return level * 64;
}
// The index, among all levels' groups, of the lighting group that holds the cell `c` of a level.
int tileIndex(int level, ivec3 c)
{
    int n = tilesPerAxisOf(level);
    ivec3 t = (c + tileShiftOf(level)) / 4;
    return firstTileOf(level) + t.x + n * (t.y + n * t.z);
}
// The index of the light of the lighting group `tile`, among all levels' groups, on the side `side`: the shading pass
// writes it (volume_shade.frag) and the outgoing pass reads it (volume_outgoing.comp).
int groupIndex(int tile, int side)
{
    return tile * 6 + side;
}
// The lowest cell of a level's group `tile`, which can lie outside the grid for a group of the guard shell.
ivec3 tileOrigin(int level, int tile)
{
    int n = tilesPerAxisOf(level);
    return 4 * ivec3(tile % n, (tile / n) % n, tile / (n * n)) - tileShiftOf(level);
}

#endif
