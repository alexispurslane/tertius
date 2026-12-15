// Shared previous-frame probe reprojection for base and adaptive screen probes (#410, #411).
//
// Searches both the base probe and any previous-frame adaptive overflow probes (tileAdaptivePrevious) in the direct
// reprojected tile first so smooth camera walks and pans preserve inter-probe statistical independence across the
// 5 x 5 harmonics gather, then falls back to the 8 surrounding tiles when the direct tile holds no coplanar probe.
#ifndef TERTIUS_SCREEN_PROBE_REPROJECT_GLSL
#define TERTIUS_SCREEN_PROBE_REPROJECT_GLSL

// Maximum view-scaled symmetric tangent-plane distance between a placed probe and its matched previous probe (#410).
const float ReprojectPlaneLimit = 0.03;

// Returns squared 3D distance from `lastPoint` to previous probe `prevIdx` if it is valid and coplanar with `r`, or
// -1.0 if rejected.
float coplanarDistSq(uint prevIdx, bool turned, ProbeRecord r, vec3 lastPoint, float lastDist)
{
    ProbeRecord q = readProbe(probe.lastRecords, prevIdx);
    if (q.distance <= 0.0)
        return -1.0;
    vec3 qPos = turned ? fromLastAxes(q.position) : q.position;
    vec3 qNormal = turned ? fromLastAxes(q.normal) : q.normal;
    if (dot(qNormal, r.normal) < NormalCosine)
        return -1.0;
    vec3 diff = qPos - lastPoint;
    float scale = max(min(lastDist, q.distance), 1e-4);
    float planeDist = max(abs(dot(diff, r.normal)), abs(dot(diff, qNormal))) / scale;
    return planeDist <= ReprojectPlaneLimit ? dot(diff, diff) : -1.0;
}

// Tests tile `prevTileIdx`'s base probe and any previous-frame adaptive overflow probes, updating `best` and
// `bestDistSq` whenever a closer coplanar probe is found.
void considerPreviousTile(
    uint prevTileIdx,
    uint maxBase,
    uint maxProbes,
    ProbeUints prevAdaptive,
    bool turned,
    ProbeRecord r,
    vec3 lastPoint,
    float lastDist,
    inout uint best,
    inout float bestDistSq
)
{
    if (prevTileIdx >= maxBase)
        return;
    float baseDistSq = coplanarDistSq(prevTileIdx, turned, r, lastPoint, lastDist);
    if (baseDistSq >= 0.0 && baseDistSq < bestDistSq)
    {
        bestDistSq = baseDistSq;
        best = prevTileIdx;
    }
    uint extra = prevAdaptive.u[prevTileIdx];
    if (extra != 0u && extra < maxProbes)
    {
        float distSq = coplanarDistSq(extra, turned, r, lastPoint, lastDist);
        if (distSq >= 0.0 && distSq < bestDistSq)
        {
            bestDistSq = distSq;
            best = extra;
        }
    }
}

// Finds a coplanar previous-frame probe for tile `tile` (GI-1.0 style, Boisse et al. 2022, Capsaicin MIT, #410, #411).
// Checks the direct 1-to-1 reprojected tile first (both base and previous adaptive probes) and falls back to the 8
// surrounding tiles only when the direct tile holds no coplanar probe. When a newly revealed tile reprojects outside
// last frame's viewport, returns the nearest coplanar border probe tagged with ProbeSteerOnlyBit for unbiased frame-0
// steering.
uint findPreviousProbe(ivec2 tile, ProbeRecord r)
{
    if (r.distance <= 0.0 || (probe.flags & ProbeHistoryReset) != 0u)
        return ProbeNone;
    ivec2 prevViewport = ivec2(frame.previousViewport.xy);
    if (!all(greaterThan(prevViewport, ivec2(0))))
        return ProbeNone;
    bool cutWarmup = (probe.flags & ProbeCutWarmup) != 0u;
    vec3 lastPoint;
    float lastDist;
    uvec2 prevProbes;
    ivec2 prevTile;
    bool turned;
    uint tag;
    if (cutWarmup)
    {
        lastPoint = r.position;
        lastDist = r.distance;
        prevProbes = probe.probes;
        prevTile = tile;
        turned = false;
        tag = 0u;
    }
    else
    {
        vec2 center = vec2(r.pixel) + 0.5;
        vec4 motion = imageLoad(motionTarget, r.pixel);
        vec2 prevUv = readPlace(center, motion);
        bool inViewport = all(greaterThanEqual(prevUv, vec2(0.0))) && all(lessThan(prevUv, vec2(1.0)));
        // NoHistoryMotion (vec2(2.0)) signals a brand-new instance or behind-camera point with no previous place.
        if (!inViewport && (abs(motion.x) > 1.5 || abs(motion.y) > 1.5))
            return ProbeNone;
        vec2 sampleUv = historyPlace(center, motion.xy);
        vec3 ray = viewRayThrough(center);
        float depth = r.distance / length(ray);
        float lastDepth = depth * motion.z;
        if (lastDepth <= 0.0)
            return ProbeNone;
        lastPoint = lastViewRayThrough(sampleUv) * lastDepth;
        lastDist = length(lastPoint);
        if (lastDist <= 0.0)
            return ProbeNone;

        prevProbes = (uvec2(prevViewport) + ProbeTile - 1u) / ProbeTile;
        vec2 tileCenterUv = readPlace((vec2(tile) + 0.5) * float(ProbeTile), motion);
        vec2 prevPixel = clamp(tileCenterUv, vec2(0.0), vec2(1.0)) * frame.previousViewport.xy;
        prevTile = clamp(ivec2(floor(prevPixel / float(ProbeTile))), ivec2(0), ivec2(prevProbes) - 1);
        turned = frame.previousTurn.xyz != vec3(0.0);
        tag = inViewport ? 0u : ProbeSteerOnlyBit;
    }
    AdaptiveHeader hdr = adaptiveHeader();
    uint maxBase = hdr.sectionOffsets.w;
    uint maxProbes = maxBase + hdr.tileMapOffsets.z;
    ProbeUints prevAdaptive = tileAdaptivePrevious();

    uint directTileIdx = uint(prevTile.y) * prevProbes.x + uint(prevTile.x);
    uint directBest = ProbeNone;
    float directDistSq = 1.0e30;
    considerPreviousTile(
        directTileIdx, maxBase, maxProbes, prevAdaptive, turned, r, lastPoint, lastDist, directBest, directDistSq);
    if (directBest != ProbeNone)
        return directBest | tag;

    uint best = ProbeNone;
    float bestDistSq = 1.0e30;
    for (int dy = -1; dy <= 1; dy++)
    {
        for (int dx = -1; dx <= 1; dx++)
        {
            if (dx == 0 && dy == 0)
                continue;
            ivec2 t = prevTile + ivec2(dx, dy);
            if (any(lessThan(t, ivec2(0))) || any(greaterThanEqual(uvec2(t), prevProbes)))
                continue;
            uint prevTileIdx = uint(t.y) * prevProbes.x + uint(t.x);
            considerPreviousTile(
                prevTileIdx, maxBase, maxProbes, prevAdaptive, turned, r, lastPoint, lastDist, best, bestDistSq);
        }
    }
    return best != ProbeNone ? (best | tag) : ProbeNone;
}

#endif
