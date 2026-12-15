// The screen probes' hash grid cache (issue #227, docs/research/issue-227/README.md): the indirect light that reaches the
// surfaces which the probes' rays meet, held in world space over the frames, so that a ray's hit adds the light of the
// bounces before its own. The store follows AMD's GI-1.0 (Boissé and others 2022) and its code in Capsaicin
// (gi1/hash_grid_cache.hlsl, MIT, Copyright (c) 2025 Advanced Micro Devices, Inc.): a hash table of cells whose size grows
// with their distance from the eye in steps of powers of two, made when a ray first needs one and freed when no ray reads
// it for CacheDecay frames. The key, the fill and the guard on every read are this work's own.
//
// THE KEY. A cell is a cube of the grid of its size, one side of a surface in it, and a slot. The side is the surface's
// normal rounded to one of 26 directions (cacheSide), so the two faces of a wall never share a cell. The slot keeps the
// cell apart for two surfaces that face the same way and cannot see each other, such as the floor on the two sides of a
// thin wall: a read tries slot 0, then slot 1.
//
// THE ANCHOR. Each cell holds one point of its surface, its anchor, with the anchor's normal. The cell's light is the
// irradiance that reaches the anchor, gathered by rays from the anchor (screen_probe_cache.comp). A read takes the light
// only when a short ray from the reading point to the anchor is clear, so no light reaches a point through a wall, and a
// reading point that cannot see the anchor of slot 0 reads slot 1 with an anchor of its own.
//
// THE TICKET. The anchor must not depend on the order in which the GPU runs its invocations, so that the same machine
// draws the same frames. Every ray of the probe pass that meets a cell without an anchor proposes its own hit. The
// cell keeps the proposal of the lowest ray index (atomicMax of the inverted index), and the sweep (the next dispatch)
// takes that ray's hit from the claims as the anchor. A cell without an anchor gives no light yet. One order dependence
// remains: when more new keys than free cells meet in one bucket in one dispatch, the order decides which keys get a
// cell. A bucket holds 16 of 262,144 cells, and the scenes measured fill a small share of the table.
//
// THE LIFE OF A CELL. A probe ray's read keeps a cell alive, and so does the read of the update ray of a cell that a
// probe ray read in the last CacheDecay frames. A probe that stands in a cell reads it too (guideCell in
// probe_guide.glsl), and keeps it alive while it stands there. So the cells that light the view, and the cells one
// bounce behind them, stay. The cells of a room that the camera left stay at most 2 CacheDecay frames after the last probe ray's read: the
// update rays keep them alive for CacheDecay frames, and the sweep frees them CacheDecay frames later.
//
// Every position here is camera-relative in world axes, as in frame.glsl. The cache stores places and normals in its own
// frame (ScreenProbePass.MoveCacheOrigin): its axes, which a hand-off into turned axes turns against the world axes, and
// its fixed point in the camera's physics home. cachePlace and cacheDirection give a place and a direction in that
// frame, and placeOfCache and directionOfCache take them back. The lattice and the 26 sides lie along the cache's axes,
// so a cell keeps its key across a hand-off at any turn (#241).
#ifndef TERTIUS_PROBE_CACHE_GLSL
#define TERTIUS_PROBE_CACHE_GLSL

#extension GL_EXT_buffer_reference : require
#extension GL_EXT_buffer_reference_uvec2 : require

// Whether a hit adds the light of the bounces. The probes' cells also live for the guides alone (probe_guide.glsl), so the
// probes define it from their flags (screen_probe.glsl). Another reader gets the cache's address only with the bounces on
// (RaySceneReads.Cache), so it reads them whenever it has the cache.
#ifndef RAY_SCENE_BOUNCES
#define RAY_SCENE_BOUNCES true
#endif

// The cells of the table (ScreenProbePass.CacheCells), a power of two, and the cells of one bucket that a key may take.
const uint CacheCells = 262144u;
const uint CacheBucket = 16u;
// The frames after which a cell that no ray read is freed.
const uint CacheDecay = 30u;
// A cell's side is the power of two at or below its distance from the eye times CacheCellPerMeter, but at least
// CacheMinCell m.
const float CacheCellPerMeter = 1.0 / 16.0;
const float CacheMinCell = 1.0 / 8.0;
// The most samples that a cell's light averages; each later update blends in at 1 / CacheMaxSamples. A cell updates
// every other frame (screen_probe_cache.comp), so its light follows a change over about 2 * CacheMaxSamples frames.
// With the guide and 1 update ray, 8 gave the orbit ceiling a slow boil of 0.74 of main's, and the airlock darkened
// in 163 frames, against 119 on main with 4. A mean of 16 kept a closed room's light for 261 frames (#243, README
// "The cache's noise").
const float CacheMaxSamples = 8.0;
// The minimum sample count at which a cell is considered warm; younger or unanchored cells fall back to parent level
// L + 1 while still claiming and building demand on level L (issue #404).
const float CacheWarmSamples = 4.0;
// Mixes the ray index and noise index for deterministic tangent-plane jitter before cell lookup (issue #404).
const uint CacheJitterSalt = 0x9e3779b9u;
// How far a read's guard ray runs above the two surfaces, as a share of the cell's side. A ray that grazes a floor
// walks the boxes of all its triangles; this one passes over them, and a wall still blocks it.
const float CacheGuardLift = 0.25;
// head.w bits (written only by screen_probe_cache_sweep.comp between pipeline barriers):
// bit 0 marks an anchored cell, bit 1 holds slot (0..1), bits 2..6 hold side (0..26), bits 8..15 hold level.
const uint CacheAnchored = 1u;
const uint CacheSlotShift = 1u;
const uint CacheSideShift = 2u;
const uint CacheSideMask = 0x1Fu;
const uint CacheLevelShift = 8u;
const uint CacheLevelMask = 0xFFu;

#ifndef RAY_SCENE_NOISE_INDEX
#define RAY_SCENE_NOISE_INDEX RAY_SCENE_PUSH.frameIndex
#endif

// The lobes of a cell's guide (THE GUIDE in probe_guide.glsl).
const uint GuideLobes = 4u;

// One cell: head (x the last frame that a probe ray read it or a probe stood in it, y the last frame that a read kept
// it alive, z the ticket before CacheAnchored is set and the demand after it, w the flags), the anchor (xyz its place
// from the cache's fixed point, w its normal by packCacheNormal), its irradiance in the two parities of the frames
// (rgb, a the samples), its guide's lobes (THE GUIDE in probe_guide.glsl) and the sums from which this frame's probes
// teach them.
struct CacheCell
{
    uvec4 head;
    vec4 anchor;
    vec4 light[2];
    vec4 guide[GuideLobes];
    ivec4 learn[GuideLobes];
};

// The table: the header (128 bytes, two 64-byte cache lines so every bucket of 16 keys stays on one cache line:
// dispatch: x y z the arguments of the plan and warm-up indirect dispatch, w the active cells; offset: xyz the eye's
// place in the cache, w unused; axes: a quaternion that turns a direction in the camera frame's axes into the cache's
// axes; demand: x the sum of the active cells' demand weights, y the sum of their floor share units, and 8 bytes
// unused; rayDispatch: x y z the arguments of the flat ray trace's indirect dispatch, w the planned rays;
// reduceDispatch: x y z the arguments of the reduction's indirect dispatch, w the updating cells; pad0 and pad1 keep the
// header at 128 bytes), the cells' keys (0 for a free cell), the list of active cells, the cells, the updating cells'
// list, the flat ray jobs, the flat ray lights, and the non-fed-back pooled irradiance (cachePooled).
layout(buffer_reference, std430, buffer_reference_align = 16) buffer CacheHeader
{
    uvec4 dispatch;
    vec4 offset;
    vec4 axes;
    uvec4 demand;
    uvec4 rayDispatch;
    uvec4 reduceDispatch;
    uvec4 pad0;
    uvec4 pad1;
};
layout(buffer_reference, std430, buffer_reference_align = 4) buffer CacheWords { uint words[]; };
layout(buffer_reference, std430, buffer_reference_align = 8) buffer CacheUpdateEntries { uvec2 entries[]; };
layout(buffer_reference, std430, buffer_reference_align = 16) buffer CacheCells_ { CacheCell cells[]; };
const uint CacheHeaderBytes = 128u;
const uint CacheWordsBytes = 4u * CacheCells;
const uint CacheCellBytes = 64u + 32u * GuideLobes;
// The most update rays that one cell may trace in a single frame (THE RAYS BY DEMAND).
const uint CacheMaxRays = 64u;
// Minimum cosine between a cell's anchor normal and a pooled coplanar neighbor's anchor normal (~25.8 deg).
const float CachePoolMinNormalDot = 0.9;
// Maximum out-of-plane distance between two pooled coplanar anchors, as a share of the cell's side.
const float CachePoolMaxPlaneOffset = 0.25;
// Capacity of the flat ray list: every active cell traces at most floor(share) + 1 rays, and the shares sum to the
// active cell count, so total planned rays never exceed 2 * active <= 2 * CacheCells.
const uint CacheMaxPlannedRays = 2u * CacheCells;
const uint CacheUpdateListBytes = 8u * CacheCells;
const uint CacheRayJobsBytes = 4u * CacheMaxPlannedRays;
const uint CacheRayLightsBytes = 16u * CacheMaxPlannedRays;

CacheHeader cacheHeader()
{
    return CacheHeader(RAY_SCENE_PUSH.cache);
}

// The address `bytes` past the start of the table.
uvec2 cacheAt(uint bytes)
{
    uvec2 a = RAY_SCENE_PUSH.cache;
    uint low = a.x + bytes;
    return uvec2(low, a.y + (low < a.x ? 1u : 0u));
}

CacheWords cacheKeys()
{
    return CacheWords(cacheAt(CacheHeaderBytes));
}

CacheWords cacheList()
{
    return CacheWords(cacheAt(CacheHeaderBytes + CacheWordsBytes));
}

CacheCells_ cacheCells()
{
    return CacheCells_(cacheAt(CacheHeaderBytes + 2u * CacheWordsBytes));
}

CacheUpdateEntries cacheUpdateList()
{
    return CacheUpdateEntries(cacheAt(CacheHeaderBytes + 2u * CacheWordsBytes + CacheCellBytes * CacheCells));
}

CacheWords cacheRayJobs()
{
    return CacheWords(cacheAt(CacheHeaderBytes + 2u * CacheWordsBytes + CacheCellBytes * CacheCells + CacheUpdateListBytes));
}

ProbeVectors cacheRayLights()
{
    return ProbeVectors(cacheAt(CacheHeaderBytes + 2u * CacheWordsBytes + CacheCellBytes * CacheCells + CacheUpdateListBytes + CacheRayJobsBytes));
}

// Non-fed-back spatially pooled irradiance per cell (vec4(pooledRgb, rawSamples)), written by
// screen_probe_cache_reduce.comp on normal frames from raw light[writeParity] and settled raw light[1 - writeParity],
// populated by screen_probe_cache_pool.comp during WarmCache from light[writeParity], and zeroed by
// screen_probe_cache_sweep.comp on cell free (issue #404).
ProbeVectors cachePooled()
{
    return ProbeVectors(cacheAt(CacheHeaderBytes + 2u * CacheWordsBytes + CacheCellBytes * CacheCells + CacheUpdateListBytes + CacheRayJobsBytes + CacheRayLightsBytes));
}

// A direction in world axes, in the cache's axes.
vec3 cacheDirection(vec3 direction)
{
    return turnedBy(cacheHeader().axes, direction);
}

// A direction in the cache's axes, in world axes.
vec3 directionOfCache(vec3 direction)
{
    vec4 axes = cacheHeader().axes;
    return turnedBy(vec4(-axes.xyz, axes.w), direction);
}

// A camera-relative place, as a place in the cache: from its fixed point, in its axes.
vec3 cachePlace(vec3 position)
{
    return cacheDirection(position) + cacheHeader().offset.xyz;
}

// A place in the cache, as a camera-relative place.
vec3 placeOfCache(vec3 place)
{
    return directionOfCache(place - cacheHeader().offset.xyz);
}

float packCacheNormal(vec3 n)
{
    return uintBitsToFloat(packUnorm2x16(equalAreaSquare(n)));
}

vec3 unpackCacheNormal(float packed)
{
    return equalAreaDirection(unpackUnorm2x16(floatBitsToUint(packed)));
}

// The parity of the light that this frame writes; the other one holds the last frame's.
uint cacheWriteParity()
{
    return RAY_SCENE_PUSH.frameIndex & 1u;
}

// The side of a surface: its normal rounded to the lattice of 3 steps per axis, 0 to 26 (13, the zero vector, never
// occurs for a unit normal).
uint cacheSide(vec3 n)
{
    uvec3 s = uvec3(clamp(floor(n * 1.5 + 1.5), 0.0, 2.0));
    return s.x + 3u * s.y + 9u * s.z;
}

// The power-of-two exponent of a cell's side at a camera-relative place.
int cacheLevelExp(vec3 position)
{
    float wanted = max(length(position) * CacheCellPerMeter, CacheMinCell);
    return int(floor(log2(wanted)));
}

// The side of a cell at a camera-relative place, in m.
float cacheCellSize(vec3 position)
{
    return exp2(float(cacheLevelExp(position)));
}

// The key's two hashes for integer cell coordinate `coord` at `level` (exp + 64), `side` (0..26), and `slot` (0..1):
// x picks the bucket, y is the fingerprint that the table stores (never 0, the empty cell).
uvec2 cacheKeyAt(ivec3 coord, uint level, uint side, uint slot)
{
    uvec3 c = uvec3(coord);
    uint v = probeHash(level + probeHash(c.x + probeHash(c.y + probeHash(c.z + probeHash(side * 2u + slot)))));
    uint w = probeHash(v ^ 0x9e3779b9u) ^ (c.x * 73856093u) ^ (c.y * 19349663u) ^ (c.z * 83492791u)
        ^ ((side * 2u + slot) << 24) ^ (level << 16);
    return uvec2(v, max(w, 1u));
}

// The key's two hashes: x picks the bucket, y is the fingerprint that the table stores (never 0, the empty cell).
uvec2 cacheKey(vec3 position, vec3 normal, uint slot)
{
    int expL = cacheLevelExp(position);
    float size = exp2(float(expL));
    vec3 place = cachePlace(position);
    ivec3 coord = ivec3(floor(place / size));
    uint level = uint(expL + 64);
    uint side = cacheSide(cacheDirection(normal));
    return cacheKeyAt(coord, level, side, slot);
}

// Helper for cacheMetaOf: tests `side` against `key` across `baseExp + {0, -1, 1}` and slots 0..1.
// Returns packed head.w metadata with CacheAnchored set on a match, or 0u when `side` did not produce `key`.
uint cacheMetaMatchSide(vec3 anchorPos, int baseExp, uint side, uint key)
{
    int offsets[3] = int[3](0, -1, 1);
    for (int oi = 0; oi < 3; oi++)
    {
        int expL = baseExp + offsets[oi];
        float size = exp2(float(expL));
        ivec3 coord = ivec3(floor(anchorPos / size));
        uint level = uint(expL + 64);
        for (uint slot = 0u; slot < 2u; slot++)
        {
            if (cacheKeyAt(coord, level, side, slot).y == key)
                return CacheAnchored
                    | ((level & CacheLevelMask) << CacheLevelShift)
                    | ((side & CacheSideMask) << CacheSideShift)
                    | ((slot & 1u) << CacheSlotShift);
        }
    }
    return 0u;
}

// Recovers packed (level, side, slot) bits for head.w when screen_probe_cache_sweep.comp anchors a claimed cell,
// matching the stored key fingerprint across adjacent levels and (when the 16-bit packed normal lies near a ±1/3
// cacheSide boundary) adjacent quantized sides so rounding never records the wrong level or side.
uint cacheMetaOf(vec4 anchor, uint key)
{
    vec3 rel = anchor.xyz - cacheHeader().offset.xyz;
    int baseExp = int(floor(log2(max(length(rel) * CacheCellPerMeter, CacheMinCell))));
    vec3 n = unpackCacheNormal(anchor.w);
    uvec3 s = uvec3(clamp(floor(n * 1.5 + 1.5), 0.0, 2.0));
    uint baseSide = s.x + 3u * s.y + 9u * s.z;
    uint matched = cacheMetaMatchSide(anchor.xyz, baseExp, baseSide, key);
    if (matched != 0u)
        return matched & ~CacheAnchored;

    // Slow path (~0.001% of cells): 16-bit normal quantization crossed a ±1/3 cacheSide threshold on one or more axes.
    int dxLo = abs(abs(n.x) - 1.0 / 3.0) < 0.01 && s.x > 0u ? -1 : 0;
    int dxHi = abs(abs(n.x) - 1.0 / 3.0) < 0.01 && s.x < 2u ? 1 : 0;
    int dyLo = abs(abs(n.y) - 1.0 / 3.0) < 0.01 && s.y > 0u ? -1 : 0;
    int dyHi = abs(abs(n.y) - 1.0 / 3.0) < 0.01 && s.y < 2u ? 1 : 0;
    int dzLo = abs(abs(n.z) - 1.0 / 3.0) < 0.01 && s.z > 0u ? -1 : 0;
    int dzHi = abs(abs(n.z) - 1.0 / 3.0) < 0.01 && s.z < 2u ? 1 : 0;
    for (int dx = dxLo; dx <= dxHi; dx++)
    {
        for (int dy = dyLo; dy <= dyHi; dy++)
        {
            for (int dz = dzLo; dz <= dzHi; dz++)
            {
                if (dx == 0 && dy == 0 && dz == 0)
                    continue;
                uint side = uint(int(s.x) + dx) + 3u * uint(int(s.y) + dy) + 9u * uint(int(s.z) + dz);
                matched = cacheMetaMatchSide(anchor.xyz, baseExp, side, key);
                if (matched != 0u)
                    return matched & ~CacheAnchored;
            }
        }
    }
    uint fallbackLevel = uint(baseExp + 64);
    return ((fallbackLevel & CacheLevelMask) << CacheLevelShift) | ((baseSide & CacheSideMask) << CacheSideShift);
}

uint cacheHeadLevel(uint headW)
{
    return (headW >> CacheLevelShift) & CacheLevelMask;
}

uint cacheHeadSide(uint headW)
{
    return (headW >> CacheSideShift) & CacheSideMask;
}

// Floor update-ray share, in hundredths of a ray, summed into CacheHeader.demand.y during sweep:
// directly seen near cells (< 1 m, read by probe rays in the last frame) keep 0.60 rays/update so near light switches
// stay crisp; seen >= 1 m indoor cells keep 0.20; unseen indoor cells keep 0.15; macro-scale exterior cells
// (>= 16 m, >= 256 m away) keep 0.05 (issue #404).
uint cacheFloorUnits(uint headW, uint lastProbeFrame)
{
    int expL = int(cacheHeadLevel(headW)) - 64;
    if (expL >= 4)
        return 5u;
    bool seen = RAY_SCENE_PUSH.frameIndex - lastProbeFrame <= 1u;
    if (expL <= -1 && seen)
        return 60u;
    return seen ? 20u : 15u;
}

// Area- and Neyman-weighted demand for a cell: allocates rays proportional to sqrt(demand) (optimal variance
// minimization across grazing and head-on surfaces) scaled toward large indoor/corridor cells (up to 192 at 2..4 m,
// 32..128 m from the eye), while keeping macro-scale exterior cells (>= 16 m, >= 256 m away) at weight 1 so they cannot
// steal indoor multi-bounce rays (issue #404). Capped so summing over all CacheCells never overflows uint32.
uint cacheDemandWeight(uint headW, uint demand)
{
    if (demand == 0u)
        return 0u;
    int expL = int(cacheHeadLevel(headW)) - 64;
    uint scale = expL <= -3 ? 1u
        : expL == -2 ? 2u
        : expL == -1 ? 6u
        : expL == 0 ? 16u
        : expL <= 2 ? 192u
        : expL == 3 ? 16u
        : 1u;
    uint root = min(uint(sqrt(float(demand)) * 4.0 + 0.5), 80u);
    return root * scale;
}

// Expected update rays per update for a cell with `headW`, `lastProbeFrame`, and unhalved `demand`, conserving total
// budget = active cells.
float cacheRayShare(CacheHeader header, uint headW, uint lastProbeFrame, uint demand)
{
    float floorRays = float(cacheFloorUnits(headW, lastProbeFrame)) * 0.01;
    float remaining = max(float(header.dispatch.w) - float(header.demand.y) * 0.01, 0.0);
    return floorRays + remaining * float(cacheDemandWeight(headW, demand)) / float(max(header.demand.x, 1u));
}

// The reader of a read that is not a probe ray: CacheKeep for the update ray of a cell that a probe ray read lately,
// which keeps the cell that it reads alive, and CacheNone for any other, which makes and keeps nothing. Any value below
// CacheKeep is a probe ray's index.
const uint CacheNone = 0xffffffffu;
const uint CacheKeep = 0xfffffffeu;

// The cell of a key in the table, or CacheNone. With `insert`, a key that the table lacks takes the first free cell of
// its bucket. A full bucket gives CacheNone. Both scan the whole bucket, so a freed cell does not hide the cells after it.
uint cacheFind(uvec2 key, bool insert)
{
    CacheWords keys = cacheKeys();
    uint first = (key.x & (CacheCells - 1u)) & ~(CacheBucket - 1u);
    uint free = CacheNone;
    for (uint i = 0u; i < CacheBucket; i++)
    {
        uint k = keys.words[first + i];
        if (k == key.y)
            return first + i;
        if (k == 0u && free == CacheNone)
            free = i;
    }
    if (!insert || free == CacheNone)
        return CacheNone;
    for (uint i = free; i < CacheBucket; i++)
    {
        uint previous = atomicCompSwap(keys.words[first + i], 0u, key.y);
        if (previous == 0u || previous == key.y)
            return first + i;
    }
    return CacheNone;
}

// Whether the segment between two surface points is clear, each lifted off its surface by the rays' origin offset and
// CacheGuardLift of `cellSize`. A wall or a step lower than the lift does not block it.
bool cacheSeesAt(vec3 position, vec3 normal, vec3 anchor, vec3 anchorNormal, float cellSize)
{
    float lift = CacheGuardLift * cellSize;
    vec3 from = position + normal * (originOffsetAt(position) + lift);
    vec3 to = anchor + anchorNormal * (originOffsetAt(anchor) + lift);
    vec3 d = to - from;
    float reach = length(d);
    return reach < 1.0e-4 || rayIsClearOf(from, d / reach, reach, RaySeenMask);
}

bool cacheSees(vec3 position, vec3 normal, vec3 anchor, vec3 anchorNormal)
{
    return cacheSeesAt(position, normal, anchor, anchorNormal, cacheCellSize(position));
}

// Pools `selfLight` of active cell `at` with its coplanar tangent neighbors (4 axial for directly seen near cells
// < 0.5 m, full 8-neighbor 3x3 ring for cells >= 0.5 m) from raw parity `neighborParity`, gated by CacheAnchored,
// update cadence (when `gateByCadence` is true on normal frames, so a fast cell never pools from a slower or unseen
// neighbor), matching normal, coplanar plane offset, and cacheSees visibility so thin walls, steps, and 90-degree
// creases never bleed (issue #404).
vec4 poolCoplanarIrradiance(uint at, vec4 selfLight, uint neighborParity, bool gateByCadence)
{
    if (selfLight.a <= 0.0)
        return vec4(0.0);
    CacheHeader header = cacheHeader();
    CacheCells_ cells = cacheCells();
    uvec4 selfHead = cells.cells[at].head;
    uint headW = selfHead.w;
    uint level = cacheHeadLevel(headW);
    uint side = cacheHeadSide(headW);
    int expL = int(level) - 64;
    bool selfSeen = RAY_SCENE_PUSH.frameIndex - selfHead.x <= 1u;
    float selfRate = min(1.0, cacheRayShare(header, headW, selfHead.x, selfHead.z * 2u));
    if (gateByCadence && expL < -1 && (!selfSeen || selfRate < 0.75))
        return selfLight;

    float cellSize = exp2(float(expL));
    vec4 selfAnchor = cells.cells[at].anchor;
    vec3 n = unpackCacheNormal(selfAnchor.w);
    vec3 selfPos = placeOfCache(selfAnchor.xyz);
    vec3 selfWorldNormal = directionOfCache(n);

    // Pick axisN from the true dominant component of abs(n) so |dot(axisN, n)| >= 1/sqrt(3) and |uSlope|, |vSlope| <= 1
    // at every surface tilt (including after a #241 turned hand-off).
    vec3 an = abs(n);
    vec3 axisN;
    vec3 axisU;
    vec3 axisV;
    if (an.x >= an.y && an.x >= an.z)
    {
        axisN = vec3(1.0, 0.0, 0.0);
        axisU = vec3(0.0, 1.0, 0.0);
        axisV = vec3(0.0, 0.0, 1.0);
    }
    else if (an.y >= an.z)
    {
        axisN = vec3(0.0, 1.0, 0.0);
        axisU = vec3(1.0, 0.0, 0.0);
        axisV = vec3(0.0, 0.0, 1.0);
    }
    else
    {
        axisN = vec3(0.0, 0.0, 1.0);
        axisU = vec3(1.0, 0.0, 0.0);
        axisV = vec3(0.0, 1.0, 0.0);
    }
    float nDotAxisN = dot(axisN, n);
    float uSlope = abs(nDotAxisN) > 0.25 ? dot(axisU, n) / nDotAxisN : 0.0;
    float vSlope = abs(nDotAxisN) > 0.25 ? dot(axisV, n) / nDotAxisN : 0.0;

    ivec3 selfCoord = ivec3(floor(selfAnchor.xyz / cellSize));
    float weightSum = selfLight.a;
    vec3 sum = selfLight.rgb * weightSum;

    const ivec2 offsets[8] = ivec2[8](
        ivec2(-1, 0), ivec2(1, 0), ivec2(0, -1), ivec2(0, 1),
        ivec2(-1, -1), ivec2(-1, 1), ivec2(1, -1), ivec2(1, 1));
    int neighborCount = expL >= -1 ? 8 : 4;
    for (int k = 0; k < neighborCount; k++)
    {
        float fdu = float(offsets[k].x);
        float fdv = float(offsets[k].y);
        vec3 onPlane = selfAnchor.xyz
            + cellSize * (fdu * axisU + fdv * axisV - (fdu * uSlope + fdv * vSlope) * axisN);
        ivec3 nc = ivec3(floor(onPlane / cellSize));
        if (nc == selfCoord)
            continue;
        for (uint slot = 0u; slot < 2u; slot++)
        {
            uint nat = cacheFind(cacheKeyAt(nc, level, side, slot), false);
            if (nat == CacheNone || nat == at)
                continue;
            uvec4 nHead = cells.cells[nat].head;
            if ((nHead.w & CacheAnchored) == 0u)
                continue;
            if (gateByCadence)
            {
                if (selfSeen && RAY_SCENE_PUSH.frameIndex - nHead.x > 1u)
                    continue;
                float nRate = min(1.0, cacheRayShare(header, nHead.w, nHead.x, nHead.z * 2u));
                if (nRate < 0.75 * selfRate)
                    continue;
            }
            vec4 nLight = cells.cells[nat].light[neighborParity];
            if (nLight.a <= 0.0)
                continue;
            vec4 nAnchor = cells.cells[nat].anchor;
            vec3 nNormal = unpackCacheNormal(nAnchor.w);
            if (dot(n, nNormal) < CachePoolMinNormalDot)
                continue;
            vec3 delta = nAnchor.xyz - selfAnchor.xyz;
            float planeDist = max(abs(dot(delta, n)), abs(dot(delta, nNormal)));
            if (planeDist > CachePoolMaxPlaneOffset * cellSize)
                continue;
            if (!cacheSeesAt(selfPos, selfWorldNormal, placeOfCache(nAnchor.xyz), directionOfCache(nNormal), cellSize))
                continue;
            sum += nLight.rgb * nLight.a;
            weightSum += nLight.a;
            break;
        }
    }
    return vec4(sum / weightSum, selfLight.a);
}

// The irradiance that the cache gives a surface point of unit normal `normal`, gathered in the frames before this one.
// A `claimRay` below CacheKeep is the index of a probe ray: the point may make the cell and proposes itself as its
// anchor, and claims holds the proposals. When `allowJitter` is true for a probe ray with bounces on, phase 0 tries a
// deterministic tangent-plane jittered cell (±0.5 * cellSize) before falling back to phase 1 (unjittered base cell) and
// phase 2 (cascade parent level L + 1 when unanchored or < CacheWarmSamples). All three phases share one cacheSeesAt
// call site to keep VGPR pressure low in screen_probe_trace.comp (issue #404).
vec3 cachedIrradianceAt(vec3 position, vec3 normal, uint claimRay, bool allowJitter)
{
    if (RAY_SCENE_PUSH.cache == uvec2(0u))
        return vec3(0.0);
    CacheCells_ cells = cacheCells();
    bool probeRay = claimRay < CacheKeep;
    int expL = cacheLevelExp(position);
    float cellSize = exp2(float(expL));
    uint level = uint(expL + 64);
    vec3 place = cachePlace(position);
    vec3 nCache = cacheDirection(normal);
    uint side = cacheSide(nCache);
    ivec3 baseCoord = ivec3(floor(place / cellSize));

    bool useJitter = allowJitter && probeRay && (RAY_SCENE_BOUNCES);
    ivec3 jitterCoord = baseCoord;
    if (useJitter)
    {
        vec3 t = normalize(abs(nCache.y) < 0.9 ? cross(nCache, vec3(0.0, 1.0, 0.0)) : cross(nCache, vec3(1.0, 0.0, 0.0)));
        vec3 b = cross(nCache, t);
        uint jh = probeHash(claimRay ^ probeHash(RAY_SCENE_NOISE_INDEX ^ CacheJitterSalt));
        vec2 u = vec2(float(jh & 0xffffu), float(jh >> 16)) / 65536.0 - 0.5;
        jitterCoord = ivec3(floor((place + (t * u.x + b * u.y) * cellSize) / cellSize));
        useJitter = jitterCoord != baseCoord;
    }

    vec4 coldLight = vec4(0.0);
    bool haveCold = false;
    for (uint phase = useJitter ? 0u : 1u; phase < 3u; phase++)
    {
        ivec3 coord;
        uint qLevel = level;
        bool insert = false;
        if (phase == 0u)
            coord = jitterCoord;
        else if (phase == 1u)
        {
            coord = baseCoord;
            insert = probeRay;
        }
        else
        {
            if (!(RAY_SCENE_BOUNCES))
                return vec3(0.0);
            float parentSize = exp2(float(expL + 1));
            coord = ivec3(floor(place / parentSize));
            qLevel = uint(expL + 65);
        }

        for (uint slot = 0u; slot < 2u; slot++)
        {
            uint at = cacheFind(cacheKeyAt(coord, qLevel, side, slot), insert);
            if (at == CacheNone)
            {
                if (insert)
                    break;
                continue;
            }
            if (phase == 1u)
            {
                if (probeRay)
                    cells.cells[at].head.x = RAY_SCENE_PUSH.frameIndex;
                if (claimRay != CacheNone)
                    cells.cells[at].head.y = RAY_SCENE_PUSH.frameIndex;
            }
            if ((cells.cells[at].head.w & CacheAnchored) == 0u)
            {
                if (phase == 1u && probeRay)
                {
                    ProbeVectors claims = ProbeVectors(RAY_SCENE_PUSH.claims);
                    claims.v[claimRay] = vec4(place, packCacheNormal(nCache));
                    atomicMax(cells.cells[at].head.z, ~claimRay);
                    break;
                }
                continue;
            }
            if (!(RAY_SCENE_BOUNCES))
                return vec3(0.0);
            vec4 pLight = cachePooled().v[at];
            if (phase == 0u && pLight.a < CacheWarmSamples)
                continue;
            if (phase == 2u && pLight.a <= coldLight.a)
                continue;
            vec4 anchor = cells.cells[at].anchor;
            if (cacheSeesAt(position, normal, placeOfCache(anchor.xyz), directionOfCache(unpackCacheNormal(anchor.w)), cellSize))
            {
                if (phase == 2u)
                    return haveCold
                        ? mix(pLight.rgb, coldLight.rgb, clamp(coldLight.a / CacheWarmSamples, 0.0, 1.0))
                        : pLight.rgb;
                if (phase == 0u)
                {
                    cells.cells[at].head.x = RAY_SCENE_PUSH.frameIndex;
                    cells.cells[at].head.y = RAY_SCENE_PUSH.frameIndex;
                }
                if (probeRay)
                    atomicAdd(cells.cells[at].head.z, 1u);
                if (pLight.a >= CacheWarmSamples)
                    return pLight.rgb;
                coldLight = pLight;
                haveCold = true;
                break;
            }
        }
    }
    return haveCold ? coldLight.rgb : vec3(0.0);
}

vec3 cachedIrradiance(vec3 position, vec3 normal, uint claimRay)
{
    return cachedIrradianceAt(position, normal, claimRay, false);
}

#endif
