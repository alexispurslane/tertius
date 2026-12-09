// THE TRACE (#169): each cell of each grid casts one ray per field direction from its field point (THE FIELD POINT),
// against the light's travel, and the field entry takes the light of the first plane that the ray crosses
// (volume_trace.comp writes the hit words, volume_fetch.comp turns them into the field). The ray meets, at each of its
// points, the planes of the finest grid whose box holds that point (THE LINES' OCCLUDERS), by the bits of their touch
// masks (THE TWO MASKS). A crossing is a point where the ray crosses a plane inside its cell's box grown by the seam
// margin, at a column whose touch bit is set. A front crossing meets a plane that faces the ray, a back crossing one that
// faces away. In a cell that dropped bins (THE LINES' OCCLUDERS), a front crossing takes light only inside the plane's
// read mask (THE TWO MASKS): the touch mask reaches up to a column past the surface's edge, and there it can stand out
// of a solid, as an inner wall face whose column runs on through the front wall of a closed box and past it, where the
// box's corner cell dropped that front wall's planes, which the light place check needs (THE HIT'S LIGHT PLACE). So
// such a front crossing blocks the ray like a back crossing, and that light is lost. In the other cells every front
// crossing takes light: one ray per direction meets a small surface only a few times, and a moving panel lost all of
// its light on a wall when its edge columns stopped giving light. The hit is the nearest crossing, or the nearest front crossing where it lies at most TraceFrontWindow
// behind a nearer back crossing: the two faces of a thin sheet fit planes that can cross the ray in either order. A hit
// on a back crossing blocks the ray with no light, because that side lies inside a solid. A ray that leaves the outer
// grid takes the sky: the read turns its transmission of 1 into the environment's light in its direction.
#ifndef TERTIUS_VOLUME_TRACE_GLSL
#define TERTIUS_VOLUME_TRACE_GLSL

// The hit words: the global cell of the hit plane in bits 0 to 13, its slot in bits 14 to 16, and TraceBlockedBit when
// the ray takes no light there, or TraceSky. A blocked word keeps its cell, so that the fetch can give the outer grid's
// last cells their share (THE OUTER SHELL in volume_fetch.comp).
const uint TraceSky = 0xffffffffu;
const uint TraceBlockedBit = 1u << 17u;
// THE RAYS OF A DIRECTION (#169, remedy A): a direction covers about 0.39 sr, a cone of about 20.4 degrees half-angle.
// Its TraceRays rays spread over that cone in a fixed pattern that follows the direction's lattice step, and the
// fetch averages their light. With 2 rays each takes the middle of a half of the cone, 8.6 degrees off its axis; with
// 4 each takes the middle of a quarter, 12.2 degrees off. The entry of ray i lies at i × CellCount × Directions plus the
// field index.
vec3 traceRayDirection(int direction, int ray)
{
    ivec3 step = directionStep(direction);
    vec3 u = -normalize(vec3(step));
    if (TraceRays == 1)
        return u;
    int major = direction % 4 < 3 ? direction % 4 : 2;
    vec3 axis = vec3(0.0);
    axis[major] = 1.0;
    vec3 t1 = normalize(cross(u, axis));
    vec3 t2 = cross(u, t1);
    float off = radians(TraceRays == 2 ? 8.6 : 12.2);
    float turn = TraceRays == 2 ? 3.14159265 * float(ray) : 1.57079633 * (float(ray) + 0.5);
    vec3 side = cos(turn) * t1 + sin(turn) * t2;
    return normalize(cos(off) * u + sin(off) * side);
}
// How far behind the nearest crossing a front crossing still wins, in meters: half of the thinnest wall of the test
// scenes (2 cm), so that a ray from inside a closed box still meets the box's inner face first.
const float TraceFrontWindow = 0.01;
// How far each level's piece of a ray reaches past its border with the next level's piece, in meters (THE PIECES'
// OVERLAP). A face that lies on a grid's border crosses the ray at the border itself, and in float arithmetic that
// crossing can fall just outside both pieces. A ray from inside a cube whose corner lies on the 0.25 m grid's border ran
// through that corner past all three of its faces to the sky.
const float TracePieceOverlap = 0.001;
// How near another plane a hit point counts as on it, in cells: twice the step of a bin's place sums (BinPlaceScale),
// so that two surfaces on one plane, such as a floor and the bottom of a slab on it, fit planes this near each other.
const float TraceOnPlane = 2.0 / BinPlaceScale;

uint traceHitWord(int globalCell, int slot)
{
    return uint(globalCell) | (uint(slot) << 14u);
}
int traceHitCell(uint word) { return int(word & 0x3fffu); }
int traceHitSlot(uint word) { return int((word >> 14u) & 7u); }

#ifdef VOLUME_TRACE_WALK
// The occupancy bits (volume.traceOccupancy), which the workgroup copies into shared memory, so that an empty cell
// costs the test of one bit. The includer declares the workgroup size first.
shared uint traceOccupied[TraceOccupancyWords];

void traceLoadOccupancy()
{
    for (uint i = gl_LocalInvocationIndex; i < uint(TraceOccupancyWords);
         i += gl_WorkGroupSize.x * gl_WorkGroupSize.y * gl_WorkGroupSize.z)
        traceOccupied[i] = volume.traceOccupancy[i];
    barrier();
}

bool traceCellOccupied(int globalCell)
{
    return ((traceOccupied[globalCell >> 5] >> uint(globalCell & 31)) & 1u) != 0u;
}

// The nearest crossing of a ray so far, in meters from the ray's start, with its hit word (TraceBlockedBit for a back
// crossing), and the nearest front crossing with its word.
struct TraceHit
{
    float t;
    float tFront;
    uint word;
    uint frontWord;
};

#ifdef VOLUME_TRACE_CONE
// REMEDY B (#169), THE CONE: each field entry is one cone of about 20.4 degrees half-angle around its direction. Its axis
// walks the planes as a ray does, and each plane that the axis crosses takes the share of the cone's footprint that its
// touch mask covers, times its cover: the footprint is a square of 2 × TraceConeSlope × distance on a side, clamped
// into the crossed cell. Past about 2.7 m the footprint is wider than the coarsest cell (1 m), so the square fills the
// cell, and the cone acts as a beam one coarse cell wide that takes each plane by its mask's share of the whole cell.
// The crossings are sorted front to back: a lit front crossing gives its share of the light left and lets the rest
// through; a back crossing with the axis inside the mask stops the cone, so no cone passes a solid's wall.
const float TraceConeSlope = 0.372;
const int ConeCrossings = 16;
float coneMeters[ConeCrossings];
float coneFraction[ConeCrossings];
uint coneWord[ConeCrossings];
int coneCount = 0;

// The share of the square of side s (cells), centered at uv and clamped into the cell, that the columns of `mask` cover.
float coneFootprint(uint mask, vec2 uv, float s)
{
    if (s < 1e-3)
        return planeMaskHolds(mask, uv) ? 1.0 : 0.0;
    vec2 low = clamp(uv - 0.5 * s, vec2(0.0), vec2(1.0 - s));
    vec2 high = low + s;
    float sum = 0.0;
    for (int bit = 0; bit < 16; ++bit)
        if (((mask >> uint(bit)) & 1u) != 0u)
        {
            vec2 c0 = vec2(float(bit & 3), float(bit >> 2)) * 0.25;
            vec2 o = max(min(high, c0 + 0.25) - max(low, c0), vec2(0.0));
            sum += o.x * o.y;
        }
    return sum / (s * s);
}

// Keeps a crossing of the cone's axis with the plane in slot s of the cell c of `level`. A crossing that stops the
// cone sets hit.t, so that the walks end there.
void coneCross(int level, ivec3 c, int globalCell, int s, uint mask, vec2 uv, float meters, bool front, bool dropped,
               inout TraceHit hit)
{
    if (meters > hit.t + TraceFrontWindow)
        return;
    float w = volume.grids[level].w;
    int plane = globalCell * PlanesPerCell + s;
    float share = level == Levels - 1 ? cellShare(level, volume.grids[level], vec3(c) + 0.5) : 1.0;
    float fraction = share * min(1.0, volume.planeCovers[plane])
        * coneFootprint(mask, uv, min(1.0, 2.0 * TraceConeSlope * meters / w));
    bool axisIn = planeMaskHolds(mask, uv);
    bool lit = front && (!dropped || planeMaskHolds(planeReadMask(mask, planeCentersOf(globalCell, s)), uv));
    bool stops = axisIn && !lit;
    if (fraction <= 0.0 && !stops)
        return;
    if (stops)
    {
        fraction = share;
        if (share >= 1.0)
            hit.t = min(hit.t, meters);
    }
    uint word = traceHitWord(globalCell, s) | (lit ? 0u : TraceBlockedBit) | (axisIn ? 0x80000000u : 0u);
    int slot = coneCount;
    if (coneCount == ConeCrossings)
    {
        slot = 0;
        for (int i = 1; i < ConeCrossings; ++i)
            if (coneMeters[i] > coneMeters[slot])
                slot = i;
        if (coneMeters[slot] <= meters)
            return;
    }
    else
        ++coneCount;
    coneMeters[slot] = meters;
    coneFraction[slot] = fraction;
    coneWord[slot] = word;
}
#endif

// Keeps the crossings of the planes of the cell `c` of `level` by the ray a + t r, t in cells of `level` from tFrom to
// tTo, in `hit`.
void traceCellPlanes(int level, ivec3 c, vec3 a, vec3 r, float tFrom, float tTo, inout TraceHit hit)
{
    int globalCell = firstCellOf(level) + cellIndex(level, c);
    if (!traceCellOccupied(globalCell))
        return;
    vec3 cell = vec3(c);
    float w = volume.grids[level].w;
    bool dropped = (volume.planes[globalCell * PlanesPerCell].x & PlaneDroppedBinsBit) != 0u;
    for (int s = 0; s < PlanesPerCell; ++s)
    {
        uvec2 packed = volume.planes[globalCell * PlanesPerCell + s];
        uint mask = planeMaskOf(packed);
        if (mask == 0u)
            break;
        vec3 n = planeNormalOf(packed);
        float den = dot(n, r);
        if (abs(den) < 1e-9)
            continue;
        float t = (planeOffsetOf(packed) - dot(n, a - cell - vec3(0.5))) / den;
        if (t < tFrom || t > tTo)
            continue;
        vec3 x = a + r * t - cell;
        if (min(x.x, min(x.y, x.z)) < -PlaneSeamMargin || max(x.x, max(x.y, x.z)) > 1.0 + PlaneSeamMargin)
            continue;
        int axis = planeFacingOf(packed) / 2;
        vec2 uv = vec2(x[(axis + 1) % 3], x[(axis + 2) % 3]);
#ifdef VOLUME_TRACE_CONE
        coneCross(level, c, globalCell, s, mask, uv, t * w, den < 0.0, dropped, hit);
        continue;
#endif
        if (!planeMaskHolds(mask, uv))
            continue;
        float meters = t * w;
        uint word = traceHitWord(globalCell, s);
        bool lit = den < 0.0 && (!dropped || planeMaskHolds(planeReadMask(mask, planeCentersOf(globalCell, s)), uv));
        if (meters < hit.t)
        {
            hit.t = meters;
            hit.word = lit ? word : word | TraceBlockedBit;
        }
        if (lit && meters < hit.tFront)
        {
            hit.tFront = meters;
            hit.frontWord = word;
        }
    }
}

// THE SKIP: a coarser cell without planes holds no plane in any finer cell inside it, because the restriction adds
// every finer bin into its parent at an area of at least 1 (volume_restrict.comp), and the reduce pass keeps a plane of
// every cell's largest bin. So a walk of `level` that enters the cell `c` inside such a coarser cell jumps to the seam
// margin before where the ray leaves it, and walks on from there one cell at a time: a plane on the coarser cell's face
// lies in the finer cell beside it, which the ray can cross within the seam margin, as at an edge of a cube whose faces
// lie on the coarser cell's faces. Returns the t where the ray leaves the coarsest such cell, in cells of `level`, or -1.
float traceEmptyAncestorExit(int level, vec3 a, vec3 r, ivec3 c)
{
    vec4 grid = volume.grids[level];
    vec3 world = grid.xyz + (vec3(c) + 0.5) * grid.w;
    for (int ancestor = Levels - 1; ancestor > level; --ancestor)
    {
        vec4 coarse = volume.grids[ancestor];
        ivec3 ca = ivec3(floor((world - coarse.xyz) / coarse.w));
        if (!withinGrid(ancestor, ca) || traceCellOccupied(firstCellOf(ancestor) + cellIndex(ancestor, ca)))
            continue;
        vec3 low = (coarse.xyz + vec3(ca) * coarse.w - grid.xyz) / grid.w;
        vec3 high = low + coarse.w / grid.w;
        float exit = 1e30;
        for (int k = 0; k < 3; ++k)
            if (abs(r[k]) > 1e-9)
                exit = min(exit, ((r[k] > 0.0 ? high[k] : low[k]) - a[k]) / r[k]);
        return exit;
    }
    return -1.0;
}

// The cell of `level` that holds a + r t, and the t at which the ray leaves that cell along each axis.
void traceEnterCell(int level, vec3 a, vec3 r, float t, out ivec3 c, out vec3 tMax)
{
    vec3 at = a + r * (t + 1e-5);
    for (int k = 0; k < 3; ++k)
    {
        c[k] = clamp(int(floor(at[k])), 0, sideOf(level) - 1);
        tMax[k] = abs(r[k]) > 1e-9 ? (float(c[k] + (r[k] > 0.0 ? 1 : 0)) - a[k]) / r[k] : 1e30;
    }
}

// The spans of a walk over cells that dropped bins, in meters along the ray (THE OWN LEVEL'S PLANES). Spans that touch
// merge, and past TraceDroppedSpans the last span grows to hold the rest.
const int TraceDroppedSpans = 8;
struct TraceDropped
{
    float from[TraceDroppedSpans];
    float to[TraceDroppedSpans];
    int count;
};

void traceNoteDropped(float from, float to, inout TraceDropped dropped)
{
    if (dropped.count > 0 && from <= dropped.to[dropped.count - 1])
        dropped.to[dropped.count - 1] = max(dropped.to[dropped.count - 1], to);
    else if (dropped.count < TraceDroppedSpans)
    {
        dropped.from[dropped.count] = from;
        dropped.to[dropped.count] = to;
        ++dropped.count;
    }
    else
        dropped.to[TraceDroppedSpans - 1] = max(dropped.to[TraceDroppedSpans - 1], to);
}

// Whether the next finer grid's box holds the whole cell `c` of `level`.
bool traceFinerHolds(int level, ivec3 c)
{
    if (level == 0)
        return false;
    vec4 grid = volume.grids[level];
    vec4 finer = volume.grids[level - 1];
    vec3 low = (grid.xyz + vec3(c) * grid.w - finer.xyz) / finer.w;
    vec3 high = low + grid.w / finer.w;
    return all(greaterThanEqual(low, vec3(-1e-3))) && all(lessThanEqual(high, vec3(float(sideOf(level - 1)) + 1e-3)));
}

// Walks the ray a + t r, t in cells of `level` from tFrom to tTo, through the cells of `level` (Amanatides and Woo, one
// axis at a time: THE ONE-AXIS STEP), keeps its crossings in `hit`, and notes in `dropped` the span of each cell that
// dropped bins, in meters. It stops once it passed the nearest crossing by the seam margin.
void traceLevelSpans(int level, vec3 a, vec3 r, float tFrom, float tTo, inout TraceHit hit, inout TraceDropped dropped)
{
    if (tTo <= tFrom)
        return;
    float w = volume.grids[level].w;
    ivec3 c, stepDir;
    vec3 tDelta, tMax;
    traceEnterCell(level, a, r, tFrom, c, tMax);
    for (int k = 0; k < 3; ++k)
    {
        stepDir[k] = r[k] > 0.0 ? 1 : -1;
        tDelta[k] = abs(r[k]) > 1e-9 ? abs(1.0 / r[k]) : 1e30;
    }
    float tIn = tFrom;
    for (int n = 0; n < 4 * MaxSide; ++n)
    {
        if (tIn * w > min(hit.t, hit.tFront) + PlaneSeamMargin * w)
            return;
        float skipTo = level + 1 < Levels ? traceEmptyAncestorExit(level, a, r, c) - PlaneSeamMargin : -1.0;
        if (skipTo > tIn)
        {
            if (skipTo >= tTo)
                return;
            tIn = skipTo;
            traceEnterCell(level, a, r, skipTo, c, tMax);
            continue;
        }
        float tOut = min(min(tMax.x, tMax.y), min(tMax.z, tTo));
        float tA = max(tIn - PlaneSeamMargin, tFrom);
        float tB = min(tOut + PlaneSeamMargin, tTo);
        int globalCell = firstCellOf(level) + cellIndex(level, c);
        bool cellDropped = traceCellOccupied(globalCell)
            && (volume.planes[globalCell * PlanesPerCell].x & PlaneDroppedBinsBit) != 0u;
        // THE OWN LEVEL'S PLANES: a cell that dropped bins and that the next finer grid's box holds gives way to the
        // finer planes (traceFinest), which hold its surfaces apart. Its own planes miss surfaces, and each of its faces
        // takes the light of every surface of its facing in it, as a floor beside a closed box takes the red of the
        // box's lit inner floor.
        if (cellDropped && traceFinerHolds(level, c))
        {
            traceNoteDropped(tA * w, tB * w, dropped);
        }
        else
            traceCellPlanes(level, c, a, r, tA, tB, hit);
        // THE DROPPED CELL'S NEIGHBORS: a cell that dropped bins can have lost the planes of a surface that the ray
        // crosses in it, such as the front wall of a closed box in the box's corner cell. The cells beside it hold that
        // surface's planes, which reach into this cell by the seam margin, so the walk tests them too here.
        if (cellDropped && !traceFinerHolds(level, c))
        {
            for (int k = 0; k < 6; ++k)
            {
                ivec3 beside = c;
                beside[k / 2] += (k & 1) == 0 ? -1 : 1;
                if (withinGrid(level, beside))
                    traceCellPlanes(level, beside, a, r, tA, tB, hit);
            }
            if (level > 0)
                traceNoteDropped(tA * w, tB * w, dropped);
        }
        if (tOut >= tTo)
            return;
        // THE ONE-AXIS STEP: the walk steps one axis at a time, the axis that the ray crosses first, the lower axis on a
        // tie. The rays start near cell centers along integer directions, so most crossings lie exactly on an edge, and
        // the cell that a tie would skip comes next with an empty span, whose planes the seam margin still tests. The tests
        // of every cell beside a tie, as planeSegmentPass makes them, took half of the trace's time.
        int axis = tMax.x <= tMax.y && tMax.x <= tMax.z ? 0 : (tMax.y <= tMax.z ? 1 : 2);
        c[axis] += stepDir[axis];
        tMax[axis] += tDelta[axis];
        if (!withinGrid(level, c))
            return;
        tIn = tOut;
    }
}

// The walk of `level` alone, which notes no spans.
void traceLevel(int level, vec3 a, vec3 r, float tFrom, float tTo, inout TraceHit hit)
{
    TraceDropped unused;
    unused.count = 0;
    traceLevelSpans(level, a, r, tFrom, tTo, hit, unused);
}

// Walks the piece from t0 to t1 meters of the ray from `start` along the unit `r` (meters, in the grids' frame) on the
// planes of `level`, and TracePieceOverlap past each end but the ray's start. It notes the spans of the cells that
// dropped bins in `dropped`.
void tracePieceSpans(int level, vec3 start, vec3 r, float t0, float t1, inout TraceHit hit, inout TraceDropped dropped)
{
    if (t1 <= t0 || t0 > hit.t + TraceFrontWindow)
        return;
    t0 = t0 > 0.0 ? t0 - TracePieceOverlap : t0;
    t1 += TracePieceOverlap;
    vec4 grid = volume.grids[level];
    traceLevelSpans(level, (start - grid.xyz) / grid.w, r, t0 / grid.w, t1 / grid.w, hit, dropped);
}

void tracePiece(int level, vec3 start, vec3 r, float t0, float t1, inout TraceHit hit)
{
    TraceDropped unused;
    unused.count = 0;
    tracePieceSpans(level, start, r, t0, t1, hit, unused);
}

// Walks the part from t0 to t1 meters of the ray from `start` along `r` on the finest planes of the grids up to
// `coarsest` (THE LINES' OCCLUDERS): each level from `coarsest` in to where the next finer box starts, then the finest
// box that the part enters, then each coarser level out from where the finer box ends.
void traceFinest(int coarsest, vec3 start, vec3 r, float t0, float t1, inout TraceHit hit)
{
    vec2 spans[Levels];
    for (int level = 0; level <= coarsest; ++level)
        spans[level] = t0 + gridSpan(level, start + r * t0, start + r * t1) * (t1 - t0);
    if (spans[coarsest].x >= spans[coarsest].y)
        return;
    int finest = coarsest;
    while (finest > 0 && spans[finest - 1].x < spans[finest - 1].y)
        --finest;
    for (int level = coarsest; level > finest; --level)
        tracePiece(level, start, r, spans[level].x, spans[level - 1].x, hit);
    tracePiece(finest, start, r, spans[finest].x, spans[finest].y, hit);
    for (int level = finest + 1; level <= coarsest; ++level)
        tracePiece(level, start, r, spans[level - 1].y, spans[level].y, hit);
}

// THE OWN LEVEL'S PLANES (#169, after #163's rule for the taps): a ray of `level` walks its own level's planes inside its
// own grid's box, and each coarser level's planes past it, and the finest planes (traceFinest) only over the cells of
// its walk that dropped bins. A coarse cell that keeps a plane of every bin that it holds stands for its surfaces, so
// the light of a coarse cell does not change where a finer grid's box moves at that grid's snap. Before, every point of
// a ray met the finest planes that held it, and an end wall lit along a corridor stepped by 16% at the 0.25 m grid's
// snap, where a baffle passed from the fine grid's planes to the 0.5 m grid's, whose masks reach twice as far past an
// edge.
void traceOwnPiece(int level, vec3 start, vec3 r, float t0, float t1, inout TraceHit hit)
{
    TraceDropped dropped;
    dropped.count = 0;
    tracePieceSpans(level, start, r, t0, t1, hit, dropped);
    for (int i = 0; i < dropped.count; ++i)
        if (dropped.from[i] <= hit.t + TraceFrontWindow)
            traceFinest(level - 1, start, r, max(dropped.from[i], t0), min(dropped.to[i], t1), hit);
}

// THE HIT'S LIGHT PLACE: a hit takes the light of its cell's face of the plane's facing, which the shading pass lit at
// the face's place, the mean place of all of the face's surfaces in the cell. One face can hold surfaces on both sides
// of a thin wall, such as a floor outside a closed box and the box's own floor slab 2 cm above it inside: they face the
// same way in the same third of a 0.5 m cell. That face's place then lies inside the box and takes the lamp inside. So a
// hit takes its light only when the segment from the hit point to the face's place crosses no other plane of the hit
// cell, and no plane of the cell that holds the hit point: the seam margin lets a ray hit a plane up to an eighth of a
// cell outside its cell, and the face that parts the hit point from the face's place can lie on the border, in the
// cell beside it, as the front of a box on a floor. Otherwise the ray is blocked, and that light is lost. The hit point
// counts as in front of each plane that passes within TraceOnPlane of it, such as the bottom of a slab on that floor at
// the slab's edge: the ray came through open space, and a light place behind that plane lies inside the slab. So does
// the light place, such as on the plane of the same surface in the cell beside the hit cell.
bool traceLightPlaceCrosses(int globalCell, int skipSlot, vec3 x, vec3 p)
{
    for (int s = 0; s < PlanesPerCell; ++s)
    {
        uvec2 packed = volume.planes[globalCell * PlanesPerCell + s];
        uint mask = planeMaskOf(packed);
        if (mask == 0u)
            break;
        if (s == skipSlot)
            continue;
        vec3 n = planeNormalOf(packed);
        float d = planeOffsetOf(packed);
        float fx = dot(n, x - vec3(0.5)) - d;
        fx = abs(fx) < TraceOnPlane ? TraceOnPlane : fx;
        float fp = dot(n, p - vec3(0.5)) - d;
        fp = abs(fp) < TraceOnPlane ? TraceOnPlane : fp;
        if (fx * fp >= 0.0)
            continue;
        vec3 y = x + (p - x) * (fx / (fx - fp));
        if (min(y.x, min(y.y, y.z)) < -PlaneSeamMargin || max(y.x, max(y.y, y.z)) > 1.0 + PlaneSeamMargin)
            continue;
        int axis = planeFacingOf(packed) / 2;
        if (planeMaskHolds(mask, vec2(y[(axis + 1) % 3], y[(axis + 2) % 3])))
            return true;
    }
    return false;
}

bool traceLightPlaceClear(uint word, vec3 point)
{
    int globalCell = traceHitCell(word);
    int slot = traceHitSlot(word);
    int level = levelOfCell(globalCell);
    ivec3 c = coordinates(level, globalCell - firstCellOf(level));
    int k = globalCell * 6 + planeFacingOf(volume.planes[globalCell * PlanesPerCell + slot]);
    int area = volume.surfaces[k].areaNormal.w;
    if (area <= 0)
        return true;
    vec4 grid = volume.grids[level];
    vec3 x = (point - grid.xyz) / grid.w;
    vec3 p = faceCentroid(k, c, area);
    if (traceLightPlaceCrosses(globalCell, slot, x - vec3(c), p - vec3(c)))
        return false;
    ivec3 holder = ivec3(floor(x));
    if (holder == c || !withinGrid(level, holder))
        return true;
    int holderCell = firstCellOf(level) + cellIndex(level, holder);
    return !traceCellOccupied(holderCell) || !traceLightPlaceCrosses(holderCell, -1, x - vec3(holder), p - vec3(holder));
}

// The hit word of the ray of a cell of `own` from `start` (meters, in the grids' frame) along the unit `r` (THE TRACE). The
// ray walks its own level's planes to where it leaves its own box, then each coarser level's planes out to where it
// leaves that level's box, each with the finest planes over the cells that dropped bins (THE OWN LEVEL'S PLANES).
uint traceRay(vec3 start, vec3 r, int own)
{
    const int outer = Levels - 1;
    vec4 grid = volume.grids[outer];
    vec3 high = grid.xyz + float(sideOf(outer)) * grid.w;
    float exit = 1e30;
    for (int k = 0; k < 3; ++k)
        if (abs(r[k]) > 1e-9)
            exit = min(exit, ((r[k] > 0.0 ? high[k] : grid.xyz[k]) - start[k]) / r[k]);
    exit = max(exit, 0.0);
    vec2 spans[Levels];
    for (int level = 0; level < Levels; ++level)
        spans[level] = gridSpan(level, start, start + r * exit) * exit;
    TraceHit hit = TraceHit(1e30, 1e30, TraceSky, TraceSky);
    traceOwnPiece(own, start, r, 0.0, spans[own].y, hit);
    for (int level = own + 1; level <= outer; ++level)
        traceOwnPiece(level, start, r, spans[level - 1].y, spans[level].y, hit);
    if (hit.word == TraceSky)
        return TraceSky;
    bool front = hit.tFront <= hit.t + TraceFrontWindow;
    uint word = front ? hit.frontWord : hit.word;
    if ((word & TraceBlockedBit) != 0u)
        return word;
    return traceLightPlaceClear(word, start + r * (front ? hit.tFront : hit.t)) ? word : word | TraceBlockedBit;
}

#ifdef VOLUME_TRACE_CONE
// The cone's distance where it moves on to the grid of `level`: where its footprint's radius, TraceConeSlope × the
// distance, is the geometric mean of the cell widths of `level` - 1 and `level`.
float coneLevelFrom(int level)
{
    return volume.grids[level].w * 0.70710678 / TraceConeSlope;
}

// The four words of the cone of a cell of `own` from `start` along the unit `r` (REMEDY B): words 0 to 2 the lit planes
// that give the most light, each the plane's index (global cell × PlanesPerCell + slot) in bits 0 to 16 and its weight
// in 15 bits from bit 17, or TraceSky; word 3 the sky's transmission as float bits. The cone walks the grid whose cell
// width is nearest its footprint's radius, never finer than its own level, and coarser where it leaves that grid's box.
uvec4 traceConeWords(vec3 start, vec3 r, int own)
{
    const int outer = Levels - 1;
    vec4 grid = volume.grids[outer];
    vec3 high = grid.xyz + float(sideOf(outer)) * grid.w;
    float exit = 1e30;
    for (int k = 0; k < 3; ++k)
        if (abs(r[k]) > 1e-9)
            exit = min(exit, ((r[k] > 0.0 ? high[k] : grid.xyz[k]) - start[k]) / r[k]);
    exit = max(exit, 0.0);
    TraceHit hit = TraceHit(1e30, 1e30, TraceSky, TraceSky);
    coneCount = 0;
    float from = 0.0;
    for (int level = own; level <= outer && from < exit; ++level)
    {
        float boxEnd = (gridSpan(level, start, start + r * exit) * exit).y;
        float to = level == outer ? boxEnd : min(boxEnd, max(from, coneLevelFrom(level + 1)));
        traceOwnPiece(level, start, r, from, to, hit);
        from = max(from, to);
    }
    // Front to back: a lit crossing wins over a nearer back crossing within TraceFrontWindow (THE TRACE).
    for (int i = 1; i < coneCount; ++i)
    {
        float m = coneMeters[i];
        float f = coneFraction[i];
        uint wd = coneWord[i];
        float key = m - ((wd & TraceBlockedBit) == 0u ? TraceFrontWindow : 0.0);
        int j = i - 1;
        while (j >= 0 && coneMeters[j] - ((coneWord[j] & TraceBlockedBit) == 0u ? TraceFrontWindow : 0.0) > key)
        {
            coneMeters[j + 1] = coneMeters[j];
            coneFraction[j + 1] = coneFraction[j];
            coneWord[j + 1] = coneWord[j];
            --j;
        }
        coneMeters[j + 1] = m;
        coneFraction[j + 1] = f;
        coneWord[j + 1] = wd;
    }
    float left = 1.0;
    uvec4 words = uvec4(TraceSky);
    float weights[3] = float[3](0.0, 0.0, 0.0);
    for (int i = 0; i < coneCount && left > 0.0; ++i)
    {
        uint wd = coneWord[i];
        bool axisIn = (wd & 0x80000000u) != 0u;
        bool lit = (wd & TraceBlockedBit) == 0u;
        // A lit crossing whose light place lies behind another plane, seen from the axis's point, gives no light: the
        // footprint of a cone that passes beside a closed box reaches the masks of the box's inner faces.
        if (lit && !traceLightPlaceClear(wd, start + r * coneMeters[i]))
        {
            if (axisIn)
            {
                left = 0.0;
                break;
            }
            lit = false;
        }
        float weight = left * coneFraction[i];
        left -= weight;
        if (left < 0.01)
            left = 0.0;
        if (!lit)
            continue;
        int least = weights[0] <= weights[1] && weights[0] <= weights[2] ? 0 : (weights[1] <= weights[2] ? 1 : 2);
        if (weight > weights[least])
        {
            weights[least] = weight;
            int plane = traceHitCell(wd) * PlanesPerCell + traceHitSlot(wd);
            words[least] = uint(plane) | (uint(clamp(weight, 0.0, 1.0) * 32767.0 + 0.5) << 17u);
        }
    }
    words.w = floatBitsToUint(left);
    return words;
}
#endif
#endif

#endif
