// THE TRACE (#168, research): each cell of each grid casts one ray per field direction from its field point (THE FIELD
// POINT), against the light's travel. The ray meets, at each of its points, the planes of the finest grid whose box
// holds that point (THE LINES' OCCLUDERS), by the bits of their touch masks (THE TWO MASKS). It takes the first plane
// that it crosses. A plane that faces away from the ray blocks it with no light, because that side lies inside a solid,
// except that a plane that faces the ray within TraceFrontWindow behind the first crossing wins: the two faces of a
// thin sheet fit planes that can cross in either order. A ray that leaves the outer grid takes the open sky.
#ifndef TERTIUS_VOLUME_TRACE_GLSL
#define TERTIUS_VOLUME_TRACE_GLSL

// The hit words (volume_trace.comp writes them, volume_fetch.comp reads them): the global cell of the hit plane in bits
// 0 to 13 and its slot in bits 14 to 16, or one of two codes.
const uint TraceSky = 0xffffffffu;
const uint TraceBlocked = 0xfffffffeu;
// How far behind the first crossing a crossing of a plane that faces the ray still wins, in meters.
const float TraceFrontWindow = 0.01;

uint traceHitWord(int globalCell, int slot)
{
    return uint(globalCell) | (uint(slot) << 14u);
}
int traceHitCell(uint word) { return int(word & 0x3fffu); }
int traceHitSlot(uint word) { return int((word >> 14u) & 7u); }

#ifdef VOLUME_TRACE_WALK
// One bit per cell, set when the cell holds a plane (volume_planes.comp), which the trace's workgroup copies into shared
// memory, so that an empty cell costs a test of a bit.
const int TraceOccupancyCount = (CellCount + 31) / 32;
shared uint traceOccupied[TraceOccupancyCount];
// Research: 4 skips every plane test.
uint traceDebugMode = 0u;
bool traceCellOccupied(int globalCell)
{
    return ((traceOccupied[globalCell >> 5] >> uint(globalCell & 31)) & 1u) != 0u;
}

// The nearest crossing of a ray so far: its t in meters from the ray's start, whether its plane faces the ray, and the
// hit word. A crossing that faces the ray within TraceFrontWindow behind the nearest crossing replaces a crossing that
// faces away.
struct TraceHit
{
    float t;
    float tFront;
    uint word;
    uint frontWord;
};

void traceCellPlanes(int level, ivec3 c, vec3 a, vec3 r, float tFrom, float tTo, inout TraceHit hit)
{
    int globalCell = firstCellOf(level) + cellIndex(level, c);
    if (!traceCellOccupied(globalCell))
        return;
    if (traceDebugMode == 4u)
        return;
    // Research: the mode 16 blocks a ray where it enters a cell that dropped bins.
    if (traceDebugMode == 16u && (volume.planes[globalCell * PlanesPerCell].x & PlaneDroppedBinsBit) != 0u)
    {
        float meters = tFrom * volume.grids[level].w;
        if (meters < hit.t)
        {
            hit.t = meters;
            hit.word = TraceBlocked;
        }
        return;
    }
    vec3 cell = vec3(c);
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
        if (!planeMaskHolds(mask, vec2(x[(axis + 1) % 3], x[(axis + 2) % 3])))
            continue;
        float meters = t * volume.grids[level].w;
        uint word = traceHitWord(globalCell, s);
        if (meters < hit.t)
        {
            hit.t = meters;
            hit.word = den < 0.0 ? word : TraceBlocked;
        }
        if (den < 0.0 && meters < hit.tFront)
        {
            hit.tFront = meters;
            hit.frontWord = word;
        }
    }
}

// THE SKIP: a coarser cell without planes holds no plane in any finer cell inside it, because the restriction adds
// every finer bin into its parent, at an area of at least 1 (volume_restrict.comp), and the reduce pass keeps a plane of
// every bin with area. So a walk of `level` that enters the cell `c` inside such a coarser cell can jump to where the ray
// leaves it. Returns that t, in cells of `level`, of the coarsest such cell, or -1.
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

// Walks the ray a + t r, t in cells of `level` from tFrom to tTo, through the cells of `level` (Amanatides and Woo, one
// axis at a time: THE ONE-AXIS STEP), and keeps its nearest crossings in `hit`. Stops once
// the walk passed the nearest crossing by the seam margin.
void traceLevel(int level, vec3 a, vec3 r, float tFrom, float tTo, inout TraceHit hit)
{
    if (tTo <= tFrom)
        return;
    int side = sideOf(level);
    float w = volume.grids[level].w;
    vec3 start = a + r * (tFrom + 1e-5);
    ivec3 c, stepDir;
    vec3 tDelta, tMax;
    for (int k = 0; k < 3; ++k)
    {
        c[k] = clamp(int(floor(start[k])), 0, side - 1);
        stepDir[k] = r[k] > 0.0 ? 1 : -1;
        tDelta[k] = abs(r[k]) > 1e-9 ? abs(1.0 / r[k]) : 1e30;
        tMax[k] = abs(r[k]) > 1e-9 ? (float(c[k] + (r[k] > 0.0 ? 1 : 0)) - a[k]) / r[k] : 1e30;
    }
    const float margin = PlaneSeamMargin;
    float tIn = tFrom;
    for (int n = 0; n < 4 * MaxSide; ++n)
    {
        if (tIn * w > min(hit.t, hit.tFront) + margin * w)
            return;
        if (level + 1 < Levels)
        {
            float skipTo = traceEmptyAncestorExit(level, a, r, c);
            if (skipTo > tIn)
            {
                if (skipTo >= tTo)
                    return;
                tIn = skipTo;
                vec3 at = a + r * (skipTo + 1e-5);
                for (int k = 0; k < 3; ++k)
                {
                    c[k] = clamp(int(floor(at[k])), 0, side - 1);
                    tMax[k] = abs(r[k]) > 1e-9 ? (float(c[k] + (r[k] > 0.0 ? 1 : 0)) - a[k]) / r[k] : 1e30;
                }
                continue;
            }
        }
        float tOut = min(min(tMax.x, tMax.y), min(tMax.z, tTo));
        traceCellPlanes(level, c, a, r, max(tIn - margin, tFrom), min(tOut + margin, tTo), hit);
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

// The part of the ray from `start` along the unit `r` (meters, in the grids' frame), up to `length` meters, inside the
// box of `level`, in meters along the ray; x >= y when it misses.
vec2 traceSpan(int level, vec3 start, vec3 r, float length)
{
    vec2 span = gridSpan(level, start, start + r * length);
    return span * length;
}

// Walks the piece from t0 to t1 meters of the ray on the planes of `level`.
void tracePiece(int level, vec3 start, vec3 r, float t0, float t1, inout TraceHit hit)
{
    if (t1 <= t0 || t0 > hit.t + TraceFrontWindow)
        return;
    vec4 grid = volume.grids[level];
    traceLevel(level, (start - grid.xyz) / grid.w, r, t0 / grid.w, t1 / grid.w, hit);
}

// THE HIT'S LIGHT PLACE: a hit takes the light of its cell's face, which the shading pass lights at the face's place, the
// mean place of all of the face's surfaces in the cell. One bin can hold surfaces on both sides of a thin wall, such as a
// floor outside a closed box and the box's own floor slab 2 cm above it inside. Its face's place then lies inside the box
// and takes the lamp inside. So a hit takes its light only when the segment from the hit point to the face's place crosses
// no other plane of the hit cell. Otherwise the ray is blocked, and that light is lost. It is the trace's form of the face
// visibility, which carries a face's light only along lines from the face's place.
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
    vec3 cell = vec3(c);
    vec3 x = (point - grid.xyz) / grid.w - cell;
    vec3 p = faceCentroid(k, c, area) - cell;
    for (int s = 0; s < PlanesPerCell; ++s)
    {
        uvec2 packed = volume.planes[globalCell * PlanesPerCell + s];
        uint mask = planeMaskOf(packed);
        if (mask == 0u)
            break;
        if (s == slot)
            continue;
        vec3 n = planeNormalOf(packed);
        float d = planeOffsetOf(packed);
        float fx = dot(n, x - vec3(0.5)) - d;
        float fp = dot(n, p - vec3(0.5)) - d;
        if (fx * fp >= 0.0)
            continue;
        vec3 y = x + (p - x) * (fx / (fx - fp));
        if (min(y.x, min(y.y, y.z)) < -PlaneSeamMargin || max(y.x, max(y.y, y.z)) > 1.0 + PlaneSeamMargin)
            continue;
        int axis = planeFacingOf(packed) / 2;
        if (planeMaskHolds(mask, vec2(y[(axis + 1) % 3], y[(axis + 2) % 3])))
            return false;
    }
    return true;
}

// The word of the plane that the ray from `start` (meters, in the grids' frame) along the unit `r` takes (THE TRACE).
uint traceRay(vec3 start, vec3 r)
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
        spans[level] = traceSpan(level, start, r, exit);
    TraceHit hit = TraceHit(1e30, 1e30, TraceSky, TraceSky);
    // Inward: each level from the coarsest up to where the next finer box starts, then the finest box's span; outward:
    // each coarser level from where the finer box ends.
    int finest = outer;
    while (finest > 0 && spans[finest - 1].x < spans[finest - 1].y)
        --finest;
    for (int level = outer; level > finest; --level)
        tracePiece(level, start, r, spans[level].x, spans[level - 1].x, hit);
    tracePiece(finest, start, r, spans[finest].x, spans[finest].y, hit);
    for (int level = finest + 1; level <= outer; ++level)
        tracePiece(level, start, r, spans[level - 1].y, spans[level].y, hit);
    if (hit.word == TraceSky)
        return TraceSky;
    bool front = hit.tFront <= hit.t + TraceFrontWindow;
    uint word = front ? hit.frontWord : hit.word;
    if (word == TraceBlocked || traceDebugMode == 32u)
        return word;
    return traceLightPlaceClear(word, start + r * (front ? hit.tFront : hit.t)) ? word : TraceBlocked;
}
#endif

#endif
