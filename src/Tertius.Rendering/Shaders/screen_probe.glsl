// The screen probes (issue #223, docs/research/issue-223/README.md): the layout that every probe dispatch shares.
//
// A probe sits on one pixel of each square tile of ProbeTile render pixels, at a place that the frame's jitter picks.
// It holds ProbeCells × ProbeCells cells of light and hit distance over the whole sphere of directions. A cell's
// directions are those of one square of the equal-area octahedral map, in world axes, so every probe's cell c covers the
// same directions, and each cell covers the same solid angle, 4π / 64.
//
// Every buffer lives at a device address that the push constants carry (ScreenProbePass.cs, ScreenProbePush). The
// probe buffers hold one entry per probe of the largest grid, in rows of probe.probes.x probes. The pixel buffers hold one
// entry per render pixel, in rows of the frame's render width.
#ifndef TERTIUS_SCREEN_PROBE_GLSL
#define TERTIUS_SCREEN_PROBE_GLSL

#extension GL_EXT_buffer_reference : require
#extension GL_EXT_buffer_reference_uvec2 : require
#include "ray_scene.glsl"
#include "exposure.glsl"
#include "harmonics.glsl"

// Must match ProbeTilePixels in contact_occlusion.comp (and ScreenProbePass.TileSize).
const uint ProbeTile = 16u;
const uint ProbeCells = 8u;
const uint CellCount = ProbeCells * ProbeCells;
const float CellSolidAngle = 4.0 * 3.14159265358979 / float(CellCount);
// The width of a cell, in rad.
const float CellAngle = sqrt(CellSolidAngle);

// The most frames of a light's long history and of its short one (screen_probe_temporal.comp).
const float LongCap = 48.0;
const float ShortCap = 4.0;

// Sentinel for a probe with no matched previous-frame probe, and bit 31 tagging a border-clamped previous probe
// usable for frame-0 ray steering only (never temporal radiance blending) (#410).
const uint ProbeNone = 0xFFFFFFFFu;
const uint ProbeSteerOnlyBit = 0x80000000u;

// The most frames that a probe's 64-cell octahedral temporal history holds (screen_probe_blend.comp, #410).
// At 2 frames (alpha = 0.5 in steady state), the EMA cuts probe cell variance by 2 * 2 - 1 = 3x while keeping
// single-step reflection and lamp-switch responsiveness well inside existing bounds with exact AR(1) box scaling.
const float ProbeHistoryCap = 2.0;
// Calm frames a newly revealed probe (prevProbe == ProbeNone) stays unblended before ramping into ProbeHistoryCap, so
// screen_probe_temporal.comp's 1 / (age + 1) startup ramp does not double-weight frame 1 (#410).
const float ProbeRevealWarmup = 8.0;

// The steps per frame of a long history's frames and age in the counts record (screen_probe_temporal.comp).
// Its 10 bits hold up to 1023 / FrameSteps frames, which must stay above LongCap.
const float FrameSteps = 16.0;
const uint CountsFramesMask = 0x3FFu;
const uint CountsAgeShift = 21u;

// The history age stored in word 0 of a pixel's counts record, in frames.
float countsAgeOf(uint word0)
{
    return float((word0 >> CountsAgeShift) & CountsFramesMask) / FrameSteps;
}

// The diffuse long-history frame count stored in word 0 of a pixel's counts record, in frames (#412).
float countsDiffuseFramesOf(uint word0)
{
    return float(word0 & CountsFramesMask) / FrameSteps;
}

// The diffuse relative temporal variance stored in word 1 of a pixel's counts record (#412).
float countsDiffuseNoiseOf(uint word1)
{
    return unpackHalf2x16(word1).x;
}

// THE STORED UNIT (#276, #296). The probes' light per pixel, this frame's (pixelLight) and its histories (history,
// counts), holds the light times the exposure scale of the frame that wrote it: light near display level whatever the
// scene's light. The shared-exponent words (shared_exponent.glsl) step by a fixed 2^-24, about 6 · 10⁻⁸, below 2^-15.
// In physical units they held the stars' reflection, about 6 · 10⁻⁷, in steps of about 10 %. A history moves toward new
// light by 1 / its frames, so once that share of a change fell under half a step, the rounding froze the history: a
// headless still's 33-frame history froze at the step that its first noisy draws gave, and the stars' reflection swung
// by 3.2 % of its light from one still to the next (#296). The words hold at most SharedExponentMax, 65408 in display
// units, 16 stops over a display level of 1, and clip the light above it. Under AutoExposure.Default, whose exposure
// rises to at most 10 stops, that top lies at 64 or more in physical units. In the doorway walk with its lamps, the
// orbit cabin and the stars test, no word reached it (docs/research/issue-296). A reader in the writing frame divides
// by its exposure scale (screenProbeLightAt in screen_probe_light.glsl). The temporal filter reads the last frame's
// histories at the last frame's scale, so it multiplies them by the ratio of this frame's exposure to historyStops
// (frame.glsl). The probes' cells, harmonics and cache keep full floats in physical units.
vec3 storedLight(vec3 light)
{
    return exposed(light, exposureScale(), SceneDisplayLimit);
}

// The change of a light over its long history, as a share of the light, where its history starts to follow it, and
// where it follows in full (THE FOLLOW WEIGHT in screen_probe_integrate.comp).
const float FollowFrom = 0.3;
const float FollowFull = 0.6;

// ScreenProbePush in C#.
layout(push_constant, std430) uniform ScreenProbePushBlock
{
    uvec2 topLevel;    // the frame's top-level acceleration structure (RayScenePass)
    uvec2 instances;   // the frame's ray instances (GpuRayInstance)
    uvec2 probeRecords;// this frame's probes: 2 vec4 each
    uvec2 radiance;    // the dispatch's input cells (vec4 per cell, rgb light and a hit distance), or input SH in screen_probe_harmonics_young.comp
    uvec2 filtered;    // the dispatch's output cells, or output SH in screen_probe_harmonics_young.comp
    uvec2 harmonics;   // 7 vec4 per probe: the irradiance's SH (9 rgb coefficients), with effective history age in vector 6's w (#377, #412)
    uvec2 pixelLight;  // this frame's light per pixel: vec4, rgb irradiance / π, a the reflection (shared_exponent.glsl)
    uvec2 lastHistory; // the last frame's history per pixel: a vec4 as pixelLight's
    uvec2 history;     // this frame's history per pixel
    uvec2 lastRecords; // the last frame's probes
    uvec2 points;      // a uint per cell: its point of this frame (cellPoint)
    uvec2 probes;      // x, y: the probes across and down this frame
    uint frameIndex;   // the probes' frame index: the cache's parity, heads and ages (probeNoiseIndex() adds the seed for the draws)
    uint flags;        // ProbeSteering, ProbeGuiding, ProbeBounces, and ProbeSelfSteer
    uvec2 cache;       // the hash grid cache (probe_cache.glsl), or 0 without it
    uvec2 claims;      // the anchors that this frame's probe rays propose: vec4 per ray (probe_cache.glsl)
    uvec2 lastCounts;  // per pixel, the last frame's counts record (screen_probe_temporal.comp): a uvec4
    uvec2 counts;      // the same for this frame's history
    uint reach;        // how many tiles out the harmonics gather the neighbors' rays (screen_probe_harmonics.comp)
    uint filterPass;   // the spatial filter's pass, from 0 (screen_probe_filter.comp; 0 = H, 1 = V in screen_probe_harmonics_young.comp)
    uvec2 moved;       // 6 uints per probe: marked cells, fast cells, band change, and packed diffuse impact/speed (MOVED CELLS)
    uvec2 lastHolds;   // per pixel, the last frame's holds of its two lights (THE HOLD in screen_probe_temporal.comp): a uint
    uvec2 holds;       // the same for this frame
    uvec2 coverage;    // per cell: raw float coverage written by screen_probe_trace.comp, overwritten in place with packHalf2x16(coverage, state) by screen_probe_blend.comp and read via cellCoverageOf in screen_probe_filter.comp
    uint noiseSeed;    // the renderer's noise seed (RendererOptions.NoiseSeed), which moves the probes' random draws
    uint maxOverflow;  // the frame's cap on adaptive overflow probes (25 % of base probes, #411)
    uvec2 lag;         // the lag field, then the tiles' samples (THE LAG)
    uvec2 lagProbes;   // x, y: the probes across and down the frame whose temporal filter wrote those samples; 0 where none did
    uvec2 reprojected; // a uint per probe: matched previous-frame probe index (with optional ProbeSteerOnlyBit for border frame-0 steering), or ProbeNone (#410)
    uvec2 lastCellHistory; // last frame's temporally blended cells: vec4 per cell (rgb light, a hit distance)
    uvec2 lastPoints;  // last frame's blended cell points: uint per cell (packPoint)
    uvec2 lastMeta;    // last frame's packed cell metadata: uint per cell, packHalf2x16(coverage, state)
    uvec2 lastProbeIrr;// last frame's per-probe irradiance words: 2 uints per probe (rawIrr, blendedIrr)
    uvec2 probeIrr;    // this frame's per-probe irradiance words: 2 uints per probe (rawIrr, blendedIrr)
    uvec2 adaptive;    // adaptive corner probes header, per-tile maps, overflow pixels, and per-probe kept shares (#411)
} probe;
#define RAY_SCENE_PUSH probe

// The index of the probes' random draws in this frame: the frame index plus the noise seed. The cache's parity, its
// cells' ages and their decay read the frame index alone, so the seed moves no history.
uint probeNoiseIndex()
{
    return probe.frameIndex + probe.noiseSeed;
}

// The bits of probe.flags. ProbeSteering: the probes steer their rays (THE RAYS' SHARE in screen_probe_trace.comp), else
// one ray per cell. ProbeGuiding: the probe and cache rays aim part of their count by their cell's guide
// (probe_guide.glsl). ProbeBounces: a ray's hit adds the cache's light of the bounces before it (probe_cache.glsl). The
// cache's cells live under either of the last two.
const uint ProbeSteering = 1u;
const uint ProbeGuiding = 2u;
const uint ProbeBounces = 4u;
// During cut warm-up (WarmCache in ScreenProbePass.cs), there is no previous frame yet, so each warm-up trace steers
// its rays from the preceding warm-up trace's cells at the same tile index (#410).
const uint ProbeSelfSteer = 8u;
// The current frame's double-buffer parity (0 or 1), selecting the current vs previous adaptive tile map (#411).
const uint ProbeParity = 16u;
// Set on the first frame after buffer creation, Resize, or History.Reset when no previous probe buffers exist (#411).
const uint ProbeHistoryReset = 32u;
// Set on same-frame camera-cut warm-up sub-frames after sub-frame 0 (ScreenProbePass.Record, #402): reprojection and
// temporal filters read the preceding sub-frame at the same pixel and tile with zero camera motion, turn, or exposure shift.
const uint ProbeCutWarmup = 64u;
#define RAY_SCENE_BOUNCES ((probe.flags & ProbeBounces) != 0u)
#define RAY_SCENE_SELF_STEER ((probe.flags & ProbeSelfSteer) != 0u)

// Whether this dispatch is a same-frame camera-cut warm-up sub-frame (sub-frames 1..N-1 of a history-reset draw, #402).
bool probeIsCutWarmup()
{
    return (probe.flags & ProbeCutWarmup) != 0u;
}

// Whether this dispatch must suppress inter-frame moved-hit marking (all sub-frames of a history-reset draw, #402):
// nothing moves between static warm-up sub-frames, and first-frame or newly entered instances carry RayMoved.
bool probeSuppressesMotion()
{
    return (probe.flags & (ProbeHistoryReset | ProbeCutWarmup)) != 0u;
}

// Whether previous-frame probe directions and positions need turning into this frame's axes (#241, #402).
// Same-frame cut warm-up sub-frames share this frame's axes even when FrameHistory carries a pre-cut turn.
bool probeHasTurn()
{
    return !probeIsCutWarmup() && frame.previousTurn.xyz != vec3(0.0);
}

// Previous-frame eye offset relative to this frame's eye (#402): zero across same-frame cut warm-up sub-frames.
vec3 probePreviousEye()
{
    return probeIsCutWarmup() ? vec3(0.0) : frame.previousEye.xyz;
}

// ADAPTIVE CORNER PROBES & PER-PROBE KEPT SHARES (#411).
// Base probes occupy indices 0 .. baseCount - 1 (one per 16 x 16 tile). Adaptive overflow probes spawned at corner,
// thin-pillar, and silhouette gaps occupy baseCount .. baseCount + overflowCount - 1 (overflowCount <= probe.maxOverflow)
// and flow through the exact same trace, cell blend, harmonics, filter, and integration pipeline.
// Each tile holds at most one adaptive probe. tileAdaptive[tile] stores its global probe index (>= baseCount >= 1),
// or 0 when the tile has no adaptive probe.

layout(buffer_reference, std430, buffer_reference_align = 16) buffer AdaptiveHeader
{
    uvec4 probeDispatch;  // offset 0:  x = totalProbes, y = 1, z = 1, w = overflowCount
    uvec4 youngDispatch;  // offset 16: x = (totalProbes + 63) / 64, y = 1, z = 1, w = totalProbes
    uvec4 sectionOffsets; // offset 32: x = candidatesOff, y = pixelsOff, z = kept0Off, w = maxBase
    uvec4 tileMapOffsets; // offset 48: x = tileMap0Off, y = tileMap1Off, z = maxOverflowCap, w = kept1Off
    uvec4 extraOffsets;   // offset 64: x = keptGatheredOff, y/z/w = reserved
};

uvec2 adaptiveAt(uint bytes)
{
    uvec2 a = probe.adaptive;
    uint low = a.x + bytes;
    return uvec2(low, a.y + (low < a.x ? 1u : 0u));
}

AdaptiveHeader adaptiveHeader()
{
    return AdaptiveHeader(probe.adaptive);
}

ProbeUints adaptiveCandidates()
{
    return ProbeUints(adaptiveAt(adaptiveHeader().sectionOffsets.x));
}

ProbeUints adaptivePixels()
{
    return ProbeUints(adaptiveAt(adaptiveHeader().sectionOffsets.y));
}

layout(buffer_reference, std430, buffer_reference_align = 8) buffer ProbeKeptWords { uvec2 u[]; };

ProbeKeptWords probeKeptCurrent()
{
    AdaptiveHeader h = adaptiveHeader();
    uint off = (probe.flags & ProbeParity) != 0u ? h.tileMapOffsets.w : h.sectionOffsets.z;
    return ProbeKeptWords(adaptiveAt(off));
}

ProbeKeptWords probeKeptPrevious()
{
    AdaptiveHeader h = adaptiveHeader();
    uint off = (probe.flags & ProbeParity) != 0u ? h.sectionOffsets.z : h.tileMapOffsets.w;
    return ProbeKeptWords(adaptiveAt(off));
}

ProbeKeptWords probeKeptGathered()
{
    return ProbeKeptWords(adaptiveAt(adaptiveHeader().extraOffsets.x));
}

ProbeUints tileAdaptiveCurrent()
{
    AdaptiveHeader h = adaptiveHeader();
    uint off = (probe.flags & ProbeParity) != 0u ? h.tileMapOffsets.y : h.tileMapOffsets.x;
    return ProbeUints(adaptiveAt(off));
}

ProbeUints tileAdaptivePrevious()
{
    AdaptiveHeader h = adaptiveHeader();
    uint off = (probe.flags & ProbeParity) != 0u ? h.tileMapOffsets.x : h.tileMapOffsets.y;
    return ProbeUints(adaptiveAt(off));
}

vec4 unpackKept(uvec2 packed)
{
    return vec4(unpackHalf2x16(packed.x), unpackHalf2x16(packed.y));
}

uvec2 packKept(vec4 kept)
{
    vec4 c = clamp(kept, 0.0, 1.0);
    return uvec2(packHalf2x16(c.rg), packHalf2x16(c.ba));
}

// Reads the raw per-probe keptShare (rgb diffuse kept, a specular cone open) written by placement (#411, #423).
vec4 readRawProbeKept(uint index)
{
    return unpackKept(probeKeptCurrent().u[index]);
}

vec4 readPreviousProbeKept(uint index)
{
    return unpackKept(probeKeptPrevious().u[index]);
}

// Reads the coplanar harmonics-gathered keptShare (rgb diffuse kept, a specular cone open) (#411, #423).
vec4 readProbeKept(uint index)
{
    return unpackKept(probeKeptGathered().u[index]);
}

// Exponential blend rate for per-probe contact-occlusion keptShare across coplanar reprojected frames (#411).
// Matches LongCap (ContactOcclusionPass and screen_probe_temporal.comp) so sub-tile probe jitter averages smoothly
// over the same window as per-pixel contact occlusion while resetting to 1 on newly revealed surfaces.
const float ProbeKeptAlpha = 1.0 / LongCap;

void writeProbeKept(uint index, vec4 kept)
{
    probeKeptCurrent().u[index] = packKept(kept);
}

void writeGatheredProbeKept(uint index, vec4 kept)
{
    probeKeptGathered().u[index] = packKept(kept);
}

// THE LAG (#327, screen_probe_lag.comp). The lag buffer holds the lag field, a vec4 for each of the LagRegions regions
// across and down the screen, and from LagSamplesFrom on the tiles' samples, 2 vec4 for each probe tile, in the rows of
// probe.lagProbes. LagReach is the standard deviation, in regions, of the Gaussian by which a region's pool weighs the
// regions around it. MostLag bounds a pool's lag.
const ivec2 LagRegions = ivec2(20, 12);
const uint LagRegionCount = uint(LagRegions.x * LagRegions.y);
const float LagReach = 2.0;
const float MostLag = 0.25;
const uint LagSamplesFrom = LagRegionCount;

// A probe's record: its surface point, camera-relative in world axes, with its view distance (0: no probe), and its
// geometric normal with its pixel.
struct ProbeRecord
{
    vec3 position;
    float distance;
    vec3 normal;
    ivec2 pixel;
};

uint probeIndex(ivec2 tile)
{
    return uint(tile.y) * probe.probes.x + uint(tile.x);
}

// The tile owning probe `index` (works identically for base probes 0..baseCount-1 and adaptive probes >= baseCount).
ivec2 probeTileOf(uint index, ProbeRecord r)
{
    uint baseCount = probe.probes.x * probe.probes.y;
    return index < baseCount ? ivec2(index % probe.probes.x, index / probe.probes.x) : (r.pixel / int(ProbeTile));
}

ProbeRecord unpackProbe(vec4 a, vec4 b)
{
    uint packed = floatBitsToUint(b.w);
    return ProbeRecord(a.xyz, a.w, b.xyz, ivec2(packed & 0xFFFFu, packed >> 16));
}

ProbeRecord readProbe(uvec2 address, uint index)
{
    ProbeVectors records = ProbeVectors(address);
    return unpackProbe(records.v[2u * index], records.v[2u * index + 1u]);
}

void writeProbe(uint index, ProbeRecord r)
{
    ProbeVectors records = ProbeVectors(probe.probeRecords);
    records.v[2u * index] = vec4(r.position, r.distance);
    records.v[2u * index + 1u] = vec4(r.normal, uintBitsToFloat(uint(r.pixel.x) | (uint(r.pixel.y) << 16)));
}

// Symmetric tangent-plane and normal weight between two probes: 1 on a flat plane, smooth on curved surfaces
// (~0.75 at 30 deg), and 0 across a 90-degree crease so perpendicular surfaces never pollute each other (#411).
float symmetricPlaneWeight(ProbeRecord r, ProbeRecord q, float planeWidth)
{
    if (q.distance <= 0.0)
        return 0.0;
    float cosAngle = max(dot(q.normal, r.normal), 0.0);
    if (cosAngle <= 0.0)
        return 0.0;
    vec3 diff = q.position - r.position;
    float scale = planeWidth * max(min(r.distance, q.distance), 1e-4);
    float plane = max(abs(dot(diff, r.normal)), abs(dot(diff, q.normal))) / scale;
    return exp(-0.5 * plane * plane) * (cosAngle * cosAngle);
}

// Picks the single probe in tile `tileIdx` (base or adaptive, excluding `selfIndex`) with the highest
// symmetricPlaneWeight against `r`. Returns that weight (0 when none matches).
float findBestProbeInTile(
    uint tileIdx,
    uint selfIndex,
    ProbeRecord r,
    float planeWidth,
    ProbeUints tileMap,
    out uint bestIdx,
    out ProbeRecord bestQ
)
{
    bestIdx = ProbeNone;
    bestQ = ProbeRecord(vec3(0.0), 0.0, vec3(0.0, 0.0, 1.0), ivec2(0));
    float bestWeight = 0.0;
    if (tileIdx != selfIndex)
    {
        ProbeRecord q = readProbe(probe.probeRecords, tileIdx);
        float w = symmetricPlaneWeight(r, q, planeWidth);
        if (w > bestWeight)
        {
            bestWeight = w;
            bestIdx = tileIdx;
            bestQ = q;
        }
    }
    uint extra = tileMap.u[tileIdx];
    if (extra != 0u && extra != selfIndex)
    {
        ProbeRecord q = readProbe(probe.probeRecords, extra);
        float w = symmetricPlaneWeight(r, q, planeWidth);
        if (w > bestWeight)
        {
            bestWeight = w;
            bestIdx = extra;
            bestQ = q;
        }
    }
    return bestWeight;
}

// The place of a probe's rays inside every cell in a frame: a hash of the probe and the frame, so that each frame's place
// is independent of the last one's. The probe's rays go where the last frame found light (screen_probe_trace.comp), and
// a fair mean needs that choice to be independent of where this frame's rays land. The R2 sequence over the frames, which
// this replaced, set each frame's place from the last one's, so the cells that the last frame's rays lit were more or
// less likely to be lit again, and the ceiling under a small opening read 6% too bright (#242). Probes side by side take
// different places, so that the spatial filter averages rays that do not repeat each other.
vec2 cellJitter(uint frameIndex, uint index)
{
    uint h = probeHash(index ^ probeHash(frameIndex));
    return vec2(float(h & 0xffffu), float(h >> 16)) / 65536.0;
}

// MOVED CELLS (#258, #277, #403). A ray marks the cell where it ends where its light changes fast enough that a history
// that reads the cell must follow it (screen_probe_temporal.comp, THE MOTION): it met a new instance (RayMoved), or its
// hit moved apart from the probe's own surface fast enough (THE MOVED HITS in screen_probe_trace.comp, with a small
// limb-swing margin on deformed meshes). Each probe keeps MovedWords = 6 words:
//  - words 0 and 1: bit c is cell c, marked (change over LongCap reaches FollowFrom).
//  - words 2 and 3: bit c is cell c, fast (change over LongCap reaches FollowFull).
//  - word 4: as a float's bits, the band change: the fastest change per frame of marked cells that are not fast.
//  - word 5: packUnorm2x16 of (diffuseShare, diffuseSpeed): the probe's larger of its moved irradiance share and its
//    moved cosine-weighted solid-angle share, and the impact-weighted mean smoothstep speed of those moved cells.
const uint MovedWords = 6u;

bool cellMoved(uvec2 mask, uint cell)
{
    return (mask[cell >> 5u] & (1u << (cell & 31u))) != 0u;
}

uvec2 movedMaskOf(uint index)
{
    ProbeUints words = ProbeUints(probe.moved);
    return uvec2(words.u[MovedWords * index], words.u[MovedWords * index + 1u]);
}

uvec2 fastMaskOf(uint index)
{
    ProbeUints words = ProbeUints(probe.moved);
    return uvec2(words.u[MovedWords * index + 2u], words.u[MovedWords * index + 3u]);
}

float bandChangeOf(uint index)
{
    return uintBitsToFloat(ProbeUints(probe.moved).u[MovedWords * index + 4u]);
}

// The probe's diffuse moved share (x) and smoothstep speed (y), each from 0 to 1 (MOVED CELLS).
vec2 diffuseMovedOf(uint index)
{
    return unpackUnorm2x16(ProbeUints(probe.moved).u[MovedWords * index + 5u]);
}

// A pixel's follow weights (THE FOLLOW WEIGHT in screen_probe_integrate.comp) ride in the lowest FollowWeightBits bits of
// its light's red and green words, red the diffuse light's and green the reflection's: the light keeps 15 bits of its
// mantissa, a relative step of 3 · 10⁻⁵, and pixelLight keeps its size.
const uint FollowWeightBits = 8u;
const uint FollowWeightMask = (1u << FollowWeightBits) - 1u;

vec4 withFollowWeights(vec4 light, vec2 weights)
{
    uvec2 bits = floatBitsToUint(light.rg) & ~FollowWeightMask;
    bits |= uvec2(round(clamp(weights, 0.0, 1.0) * float(FollowWeightMask)));
    return vec4(uintBitsToFloat(bits), light.ba);
}

// The follow weights of `light`, which keeps its light alone.
vec2 takeFollowWeights(inout vec4 light)
{
    uvec2 bits = floatBitsToUint(light.rg);
    light.rg = uintBitsToFloat(bits & ~FollowWeightMask);
    return vec2(bits & FollowWeightMask) / float(FollowWeightMask);
}

// THE CELL'S COVERAGE (#298). With its light, the trace writes each cell's coverage: the sum, over the rays that the
// cell takes, of the cell's share of each ray over the density of all the rays at that ray's direction, over the cell's
// solid angle (screen_probe_trace.comp). The cell's light has the same form, with each ray's light in place of 1, so
// the light over the coverage is the mean light that the cell's rays found. It is about 1 for a cell whose rays came as
// planned, 0 for a cell that a guided ray left empty, and above 1 for a cell that guided rays met more often than
// planned. The spatial filter's sparkle weight reads it (THE FOUND LEVEL in screen_probe_filter.comp).
//
// THE CELL'S POINT. A cell holds one light and one direction, the direction of its point, and the harmonics project the
// light at that direction. A fair projection needs the light at the place where the rays found it, so the point is the
// direction of one of the rays that the cell takes, chosen by its share of their light (#242, #243). The light times
// the chosen direction's harmonics is then, on average, the sum of each ray's light times its own direction's
// harmonics. A merged block's cell takes the block's rays on each side of the probe's plane (THE BLOCK'S SPREAD in
// screen_probe_trace.comp), so its point can lie in another cell of the block. The spatial filter then drops a
// neighbor's sample whose hit it sees outside the cell, so a merged cell keeps fewer of its neighbors' samples. With
// each merged cell's point at its own middle where no ray that it takes ended in it, the walked glossy floor's grain
// fell from 0.0074 to main's 0.0068, but the floor turned 20° under a sky of 1 read 1.035 of the sky at roughness
// 0.25, and the walk's mottle rose past that of a floor of roughness 0.6 (#298). A point is the direction's place in
// the equal-area square, packed as two 16-bit numbers.
uint packPoint(vec3 direction)
{
    return packUnorm2x16(equalAreaSquare(direction));
}

vec3 pointDirection(uint point)
{
    return equalAreaDirection(unpackUnorm2x16(point));
}

// Unpacks a cell's blended coverage from the packed half2 metadata buffer (screen_probe_blend.comp, #410).
float cellCoverageOf(uvec2 metaAddress, uint n)
{
    return unpackHalf2x16(ProbeUints(metaAddress).u[n]).x;
}

// The cell that holds a direction.
uint cellOf(vec3 direction)
{
    uvec2 c = min(uvec2(equalAreaSquare(direction) * float(ProbeCells)), uvec2(ProbeCells - 1u));
    return c.y * ProbeCells + c.x;
}

// The cell at offset from the cell at column and row base of the equal-area map, with offsets of -1 to 1. Past a border
// the map folds over, where the octahedron's faces meet.
uint cellBeside(ivec2 base, ivec2 offset)
{
    int last = int(ProbeCells) - 1;
    ivec2 c = base + offset;
    if (c.x < 0 || c.x > last)
    {
        c.x = clamp(c.x, 0, last);
        c.y = last - c.y;
    }
    if (c.y < 0 || c.y > last)
    {
        c.y = clamp(c.y, 0, last);
        c.x = last - c.x;
    }
    return uint(c.y) * ProbeCells + uint(c.x);
}

// The share above the plane of unit normal n of the cell whose middle is the unit direction middle: a cell spans about
// CellAngle, so the share grows from 0 to 1 as the middle rises from half of that angle below the plane to half of it
// above (THE HORIZON in screen_probe_integrate.comp). The share is clamped wherever |sin| reaches sin(CellAngle / 2),
// 0.2197, and below that the series x + x³/6 + 3x⁵/40 is asin to within 1.2e-6 rad. It rises with x, so it clamps
// where asin does. The integration reads 9 cells of each probe off the pixel's plane, and with asin it took 0.645 ms
// on the deck at 2/3 scale on aleph, against 0.617 ms with the series and 0.564 ms on main.
float shareAbove(vec3 middle, vec3 n)
{
    float x = clamp(dot(middle, n), -0.25, 0.25);
    float x2 = x * x;
    return clamp(0.5 + x * (1.0 + x2 * (1.0 / 6.0 + x2 * (3.0 / 40.0))) / CellAngle, 0.0, 1.0);
}

// THE KNOWN SHARE (#292). A probe traces no ray below its own plane (THE SURFACE BELOW in screen_probe_trace.comp), so
// its cells and harmonics hold the light above that plane alone. The directions below it are unknown to the probe, not
// dark. Every read of a probe's light, by the spatial filter, the harmonics pass and the integration, counts the probe by
// the share of the read directions that it knows: a cell's share above the probe's plane (shareAbove), or a cosine
// lobe's (lobeShare). Where the probe knows nothing of them, it adds nothing, and no read divides by that share alone.
// THE CELL'S COVERAGE differs: it is how densely the rays sampled a cell, while the known share is which part of the
// cell the probe can see at all.
//
// A reader on another plane than a probe's, as a wall's foot over the floor's probes or a box's top over its front
// face's probes, so takes the directions that the probe does not know from the probes that know them: mostly those on
// the reader's own plane, whose rays cross the corner or pass the edge. The integration weighs each probe by a power of
// its known share (KnownSharePower in screen_probe_integrate.comp), so that those probes outweigh the others.
// Extrapolating a probe's known light over the directions that it does not know would lift a white wall's foot over a
// black floor by up to a third. The probe's own surface's light in those directions, which the trace read from the
// eye's ray, held the noise of one jittered sample and doubled the walked floor's grain.

// The direction of the middle of a probe's cell.
vec3 cellMiddle(uint cell)
{
    return equalAreaDirection((vec2(cell % ProbeCells, cell / ProbeCells) + 0.5) / float(ProbeCells));
}

// The share of a cosine lobe around unit direction lobe that lies above the plane of unit normal n.
float lobeShare(vec3 lobe, vec3 n)
{
    return 0.5 + 0.5 * dot(lobe, n);
}

void readHarmonicsAt(uvec2 address, uint index, out vec3 c[9])
{
    ProbeVectors h = ProbeVectors(address);
    vec4 v[7];
    for (uint i = 0u; i < 7u; i++)
        v[i] = h.v[7u * index + i];
    c[0] = v[0].xyz;
    c[1] = vec3(v[0].w, v[1].xy);
    c[2] = vec3(v[1].zw, v[2].x);
    c[3] = v[2].yzw;
    c[4] = v[3].xyz;
    c[5] = vec3(v[3].w, v[4].xy);
    c[6] = vec3(v[4].zw, v[5].x);
    c[7] = v[5].yzw;
    c[8] = v[6].xyz;
}

void writeHarmonicsAt(uvec2 address, uint index, vec3 c[9], float age)
{
    ProbeVectors h = ProbeVectors(address);
    h.v[7u * index + 0u] = vec4(c[0], c[1].x);
    h.v[7u * index + 1u] = vec4(c[1].yz, c[2].xy);
    h.v[7u * index + 2u] = vec4(c[2].z, c[3]);
    h.v[7u * index + 3u] = vec4(c[4], c[5].x);
    h.v[7u * index + 4u] = vec4(c[5].yz, c[6].xy);
    h.v[7u * index + 5u] = vec4(c[6].z, c[7]);
    h.v[7u * index + 6u] = vec4(c[8], age);
}

// The effective history age stored in the spare w slot of a probe's harmonics record (#377, #412).
float readHarmonicsAge(uvec2 address, uint index)
{
    return ProbeVectors(address).v[7u * index + 6u].w;
}

void readHarmonics(uint index, out vec3 c[9])
{
    readHarmonicsAt(probe.harmonics, index, c);
}

void writeHarmonics(uint index, vec3 c[9], float age)
{
    writeHarmonicsAt(probe.harmonics, index, c, age);
}

#endif
