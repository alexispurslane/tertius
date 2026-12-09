// THE REST CACHE (#151; LightVolumeRestCache). The capture's words of the surfaces at rest, kept from frame to frame for
// each lattice cell that the grids hold, so that a frame captures only the movers and the cells that the cache does not
// give. The cache holds a slot for each cell of the three grids: a lattice cell's slot is its cell from the anchor modulo
// the level's side along each axis (slotOf), so each cell of a grid has its own slot, and a grid step reuses the slots
// of the cells that leave. A slot holds the words that a weight-1 capture writes into its cell: the capture of the
// surfaces at rest as if no finer grid existed (volume_capture.comp, fillsCache). It holds its six faces' records
// (SurfaceBucket), their place words (SurfacePlaces), its 18 bins and their looks of the group at rest (THE PLANES' LOOK
// in volume.glsl), in the layout of the volume's buffer, then a word
// that is not 0 when the slot may hold a word that is not 0 (its occupancy), and a bit per slot that marks the slots that
// this frame clears and captures again (dirty).
//
// A frame starts from the cache (volume_cache_start.comp): it copies each occupied slot into its cell where the cache
// gives the cell (restCacheGives). A cell of a coarser level that touches the finer grid's box is not given: the
// capture's hand-over writes there, and the frame captures the surfaces at rest there (CaptureBand). So a frame with the
// cache writes the words of a full capture, the capture of every surface in the frame, on every cell.
#ifndef TERTIUS_VOLUME_REST_CACHE_GLSL
#define TERTIUS_VOLUME_REST_CACHE_GLSL
#extension GL_EXT_buffer_reference : require
#extension GL_EXT_buffer_reference_uvec2 : require
#include "volume_layout.glsl"

// The push constants of the capture (volume_capture.comp) and of the cache's passes: CapturePushConstants, 112 bytes.
layout(push_constant) uniform Capture
{
    uvec2 jobs;     // the device address of the dispatch's job table
    uint jobCount;  // at least 1: a capture without a job records nothing
    uint groups;    // the workgroups of every job
    // Each level's low cell, counted in its cells from the anchor, in xyz, and in w its first inner cell as the next
    // coarser level sees it: every cell from w to sideOf(level) - 1 - w along each axis has a share of 1 (GpuGridCells).
    ivec4 cells[Levels];
    // Where the capture writes the faces' records, their place words and the bins: the volume's, or the rest cache's.
    uvec2 faces;
    uvec2 places;
    uvec2 bins;
    // Where the capture adds the bins' looks (THE PLANES' LOOK in volume.glsl): the volume's, or the rest cache's, which
    // hold the group at rest only, because the rest capture takes no mover.
    uvec2 look;
    // The rest cache's first word.
    uvec2 cache;
    uint mode;  // CaptureFrame or CaptureRest
}
capture;

// The capture of a frame, into the volume's cells.
const uint CaptureFrame = 0u;
// The weight-1 capture of the surfaces at rest, into the rest cache's dirty slots.
const uint CaptureRest = 1u;

// The words of a slot: six SurfaceBucket of 12 words, six SurfacePlaces of 24 words, 18 bins of 8 words and the looks of
// the group at rest of its 18 bins, 7 words each (RestLookWords).
const uint RestLookWords = 126u;
const uint RestSlotWords = 360u + RestLookWords;
// The words of the slots' faces, of their faces and places, and of their faces, places and bins, from the cache's first
// word. The looks lie in the layout of the volume's looks of the group at rest (lookIndex).
const uint RestPlacesWord = uint(CellCount) * 72u;
const uint RestBinsWord = uint(CellCount) * 216u;
const uint RestLookWord = uint(CellCount) * 360u;
// The slots' occupancy, one word each, and the dirty bits, one bit each, after the slots.
const uint RestOccupancyWord = uint(CellCount) * RestSlotWords;
const uint RestDirtyWord = RestOccupancyWord + uint(CellCount);

layout(buffer_reference, std430, buffer_reference_align = 4) buffer WordTarget { uint words[]; };

// The slot of the cell `anchored` of `level`, its cell from the anchor, along each axis: the cell modulo the level's side.
// A cell lies within a few hundred cells of the anchor, so the bias keeps the operand of % above 0.
ivec3 slotOf(int level, ivec3 anchored)
{
    int side = sideOf(level);
    return (anchored + side * 4096) % side;
}

// The slot's index among every slot, in the order of the volume's cells.
int restSlotIndex(int level, ivec3 anchored)
{
    return firstCellOf(level) + cellIndex(level, slotOf(level, anchored));
}

// Whether the cache gives the frame the cell `anchored` of `level`: every cell of the finest level, and a cell of a
// coarser level whose closed box does not touch the closed box of the next finer grid. A coarser cell spans the finer
// cells from 2 × anchored to 2 × anchored + 2, and the finer grid the finer cells from its low cell to its low cell plus
// its side. A cell that touches the finer grid only at a face is not given either: a coarser level leaves a bin sample to
// the restriction when the sample's range ends exactly on the finer grid's face (volume_capture.comp, binColumn).
bool restCacheGives(int level, ivec3 anchored)
{
    if (level == 0)
        return true;
    ivec3 finer = capture.cells[level - 1].xyz;
    ivec3 low = 2 * anchored;
    return any(greaterThan(low, finer + sideOf(level - 1))) || any(lessThan(low + 2, finer));
}

// Whether the slot's dirty bit is set.
bool restSlotDirty(int slot)
{
    WordTarget marks = WordTarget(capture.cache);
    return (marks.words[RestDirtyWord + uint(slot >> 5)] & (1u << uint(slot & 31))) != 0u;
}

#endif
