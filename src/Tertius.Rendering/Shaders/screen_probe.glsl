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

const uint ProbeTile = 16u;
const uint ProbeCells = 8u;
const uint CellCount = ProbeCells * ProbeCells;
const float CellSolidAngle = 4.0 * 3.14159265358979 / float(CellCount);

// ScreenProbePush in C#.
layout(push_constant, std430) uniform ScreenProbePushBlock
{
    uvec2 topLevel;    // the frame's top-level acceleration structure (RayScenePass)
    uvec2 instances;   // the frame's ray instances (GpuRayInstance)
    uvec2 probeRecords;// this frame's probes: 2 vec4 each
    uvec2 radiance;    // the dispatch's input cells: vec4 per cell, rgb light and a the hit distance
    uvec2 filtered;    // the dispatch's output cells
    uvec2 harmonics;   // 7 vec4 per probe: the irradiance's SH, 9 rgb coefficients
    uvec2 pixelLight;  // this frame's light per pixel: vec4, rgb irradiance / π, a the reflection's share
    uvec2 lastHistory; // the last frame's history per pixel: a vec4, the light
    uvec2 history;     // this frame's history per pixel
    uvec2 lastRecords; // the last frame's probes
    uvec2 points;      // a uint per cell: its point of this frame (cellPoint)
    uvec2 probes;      // x, y: the probes across and down this frame
    uint frameIndex;   // the draw's index, which turns the jitter
    uint steering;     // 1: the probes steer their rays (screen_probe_trace.comp), 0: one ray per cell
    uvec2 cache;       // the hash grid cache (probe_cache.glsl), or 0 without it
    uvec2 claims;      // the anchors that this frame's probe rays propose: vec4 per ray (probe_cache.glsl)
    uvec2 lastCounts;  // the frames that the last frame's history holds per pixel: a float
    uvec2 counts;      // the frames that this frame's history holds per pixel
    uint reach;        // how many tiles out the harmonics gather the neighbors' rays (screen_probe_harmonics.comp)
    uint unused;       // pads the block to 8 bytes
} probe;
#define RAY_SCENE_PUSH probe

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

ProbeRecord readProbe(uvec2 address, uint index)
{
    ProbeVectors records = ProbeVectors(address);
    vec4 a = records.v[2u * index];
    vec4 b = records.v[2u * index + 1u];
    uint packed = floatBitsToUint(b.w);
    return ProbeRecord(a.xyz, a.w, b.xyz, ivec2(packed & 0xFFFFu, packed >> 16));
}

void writeProbe(uint index, ProbeRecord r)
{
    ProbeVectors records = ProbeVectors(probe.probeRecords);
    records.v[2u * index] = vec4(r.position, r.distance);
    records.v[2u * index + 1u] = vec4(r.normal, uintBitsToFloat(uint(r.pixel.x) | (uint(r.pixel.y) << 16)));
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

// THE CELL'S POINT. A cell holds one light and one direction, the direction of its point, and the harmonics project the
// light at that direction. A fair projection needs the light at the place where the rays found it, so the point is the
// place of a ray of the cell (#242):
//  - PointJitter: the cell's own ray, at the probe's jitter.
//  - PointQuarter + q: a split cell's ray of quarter q (bit 0 across, bit 1 down). The cell holds the mean of its 4
//    quarters' rays, and takes the point of one of them, chosen by its share of their light. The light times the chosen
//    direction's harmonics is then, on average, the mean of each ray's light times its own direction's harmonics.
//  - PointBlock: the ray of a block of 2 × 2 cells, at twice the jitter inside the block, in the cell where it ends.
const uint PointJitter = 0u;
const uint PointBlock = 1u;
const uint PointQuarter = 2u;

// The place of a cell's point inside the cell, from 0 to 1 on each side.
vec2 cellPoint(uint point, vec2 jitter)
{
    if (point == PointBlock)
        return fract(jitter * 2.0);
    if (point >= PointQuarter)
    {
        uint q = point - PointQuarter;
        return (vec2(q & 1u, q >> 1) + jitter) * 0.5;
    }
    return jitter;
}

// The direction of the point `point` of cell `cell` (0 to CellCount − 1) of probe `index` in this frame.
vec3 cellDirection(uint cell, uint point, uint frameIndex, uint index)
{
    vec2 place = cellPoint(point, cellJitter(frameIndex, index));
    return equalAreaDirection((vec2(cell % ProbeCells, cell / ProbeCells) + place) / float(ProbeCells));
}

// The cell that holds a direction.
uint cellOf(vec3 direction)
{
    uvec2 c = min(uvec2(equalAreaSquare(direction) * float(ProbeCells)), uvec2(ProbeCells - 1u));
    return c.y * ProbeCells + c.x;
}

// The 9 real spherical harmonics of bands 0 to 2 at a unit direction.
void harmonicsAt(vec3 d, out float y[9])
{
    y[0] = 0.282095;
    y[1] = 0.488603 * d.y;
    y[2] = 0.488603 * d.z;
    y[3] = 0.488603 * d.x;
    y[4] = 1.092548 * d.x * d.y;
    y[5] = 1.092548 * d.y * d.z;
    y[6] = 0.315392 * (3.0 * d.z * d.z - 1.0);
    y[7] = 1.092548 * d.x * d.z;
    y[8] = 0.546274 * (d.x * d.x - d.y * d.y);
}

// The irradiance over π that a probe's harmonics give a surface of unit normal n, from the 27 coefficients in c[]: the
// radiance's SH convolved with the clamped cosine (Ramamoorthi and Hanrahan 2001), whose bands scale by π, 2π/3 and π/4,
// then over π. Never negative: the band limit can ring below zero behind a bright side.
vec3 harmonicIrradiance(vec3 c[9], vec3 n)
{
    float y[9];
    harmonicsAt(n, y);
    vec3 e = c[0] * y[0];
    for (int i = 1; i < 4; i++)
        e += (2.0 / 3.0) * c[i] * y[i];
    for (int i = 4; i < 9; i++)
        e += 0.25 * c[i] * y[i];
    return max(e, vec3(0.0));
}

void readHarmonics(uint index, out vec3 c[9])
{
    ProbeVectors h = ProbeVectors(probe.harmonics);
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

void writeHarmonics(uint index, vec3 c[9])
{
    ProbeVectors h = ProbeVectors(probe.harmonics);
    h.v[7u * index + 0u] = vec4(c[0], c[1].x);
    h.v[7u * index + 1u] = vec4(c[1].yz, c[2].xy);
    h.v[7u * index + 2u] = vec4(c[2].z, c[3]);
    h.v[7u * index + 3u] = vec4(c[4], c[5].x);
    h.v[7u * index + 4u] = vec4(c[5].yz, c[6].xy);
    h.v[7u * index + 5u] = vec4(c[6].z, c[7]);
    h.v[7u * index + 6u] = vec4(c[8], 0.0);
}

#endif
