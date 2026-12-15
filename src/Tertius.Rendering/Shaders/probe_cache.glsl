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
const float CacheWarmSamples = 2.0;
#ifndef RAY_SCENE_SELF_STEER
#define RAY_SCENE_SELF_STEER false
#endif
// How far a read's guard ray runs above the two surfaces, as a share of the cell's side. A ray that grazes a floor
// walks the boxes of all its triangles; this one passes over them, and a wall still blocks it.
const float CacheGuardLift = 0.25;
// The flag of a cell whose anchor is set. Written only by the sweep between pipeline barriers.
const uint CacheAnchored = 1u;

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
// axes; demand: x the sum of the active cells' demand, and 12 bytes unused; rayDispatch: x y z the arguments of the
// flat ray trace's indirect dispatch, w the planned rays; reduceDispatch: x y z the arguments of the reduction's
// indirect dispatch, w the updating cells; pad0 and pad1 keep the header at 128 bytes), the cells' keys (0 for a free
// cell), the list of active cells, the cells, the updating cells' list, the flat ray jobs, and the flat ray lights.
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
// Capacity of the flat ray list: every active cell traces at most floor(share) + 1 rays, and the shares sum to the
// active cell count, so total planned rays never exceed 2 * active <= 2 * CacheCells.
const uint CacheMaxPlannedRays = 2u * CacheCells;
const uint CacheUpdateListBytes = 8u * CacheCells;
const uint CacheRayJobsBytes = 4u * CacheMaxPlannedRays;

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

// The irradiance that the cache gives a surface point of unit normal `normal`, gathered in the frames before this one.
// A `claimRay` below CacheKeep is the index of a probe ray: the point may make the cell and proposes itself as its
// anchor, and claims holds the proposals. Phase 0 queries the surface's level L (recording claims and demand); for a
// probe ray outside a cold cut (!RAY_SCENE_SELF_STEER), when level L is unanchored or holds fewer than CacheWarmSamples
// samples (never when occluded), phase 1 reads warm coplanar irradiance from parent level L + 1 through the same
// cacheSeesAt call site so walking across power-of-two shells stays continuous without leaking across thin walls or
// parallel ledges (issue #404).
vec3 cachedIrradiance(vec3 position, vec3 normal, uint claimRay)
{
    if (RAY_SCENE_PUSH.cache == uvec2(0u))
        return vec3(0.0);
    CacheCells_ cells = cacheCells();
    uint lastParity = 1u - cacheWriteParity();
    bool probeRay = claimRay < CacheKeep;
    int expL = cacheLevelExp(position);
    float cellSize = exp2(float(expL));
    uint level = uint(expL + 64);
    vec3 place = cachePlace(position);
    vec3 nCache = cacheDirection(normal);
    uint side = cacheSide(nCache);
    ivec3 baseCoord = ivec3(floor(place / cellSize));

    vec4 coldLight = vec4(0.0);
    bool haveCold = false;
    bool needParent = false;
    for (uint phase = 0u; phase < 2u; phase++)
    {
        ivec3 coord = baseCoord;
        uint qLevel = level;
        bool insert = probeRay;
        if (phase == 1u)
        {
            if (!needParent || !probeRay || !(RAY_SCENE_BOUNCES) || (RAY_SCENE_SELF_STEER))
                return haveCold ? coldLight.rgb : vec3(0.0);
            float parentSize = exp2(float(expL + 1));
            coord = ivec3(floor(place / parentSize));
            qLevel = uint(expL + 65);
            insert = false;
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
            if (phase == 0u)
            {
                if (probeRay)
                    cells.cells[at].head.x = RAY_SCENE_PUSH.frameIndex;
                if (claimRay != CacheNone)
                    cells.cells[at].head.y = RAY_SCENE_PUSH.frameIndex;
            }
            if ((cells.cells[at].head.w & CacheAnchored) == 0u)
            {
                if (phase == 0u && probeRay)
                {
                    ProbeVectors claims = ProbeVectors(RAY_SCENE_PUSH.claims);
                    claims.v[claimRay] = vec4(place, packCacheNormal(nCache));
                    atomicMax(cells.cells[at].head.z, ~claimRay);
                    needParent = true;
                    break;
                }
                if (phase == 0u)
                    return vec3(0.0);
                continue;
            }
            // Without the bounces, the probe rays still make and keep the cells, which hold the guides (ProbeGuiding).
            if (!(RAY_SCENE_BOUNCES))
                return vec3(0.0);
            vec4 light = cells.cells[at].light[lastParity];
            if (phase == 1u && light.a < CacheWarmSamples)
                continue;
            vec4 anchor = cells.cells[at].anchor;
            vec3 anchorNormal = unpackCacheNormal(anchor.w);
            if (phase == 1u)
            {
                vec3 delta = anchor.xyz - place;
                float planeDist = max(abs(dot(delta, nCache)), abs(dot(delta, anchorNormal)));
                if (dot(nCache, anchorNormal) < 0.9 || planeDist > 0.25 * cellSize)
                    continue;
            }
            if (cacheSeesAt(position, normal, placeOfCache(anchor.xyz), directionOfCache(anchorNormal), cellSize))
            {
                if (phase == 1u)
                    return haveCold
                        ? mix(light.rgb, coldLight.rgb, clamp(coldLight.a / CacheWarmSamples, 0.0, 1.0))
                        : light.rgb;
                // A probe ray's read is the demand for the cell's light (THE RAYS BY DEMAND in screen_probe_cache.comp).
                // Once CacheAnchored is set, head.z holds the demand while head.w stays read-only outside the sweep.
                if (probeRay)
                    atomicAdd(cells.cells[at].head.z, 1u);
                if (!probeRay || light.a >= CacheWarmSamples)
                    return light.rgb;
                coldLight = light;
                haveCold = true;
                needParent = true;
                break;
            }
        }
    }
    return haveCold ? coldLight.rgb : vec3(0.0);
}

#endif
