// The forward objects' own light (issue #261, ForwardLightPass.cs, forward_light.comp): under the screen probes, glass,
// a fringe and a lit puff take their ambient light from their own place, as an opaque surface takes it from the probes,
// and not from the environment map, which holds only the sky there.
//
// THE OWN LIGHT. Each instance that the transparent pass draws, and each lit puff, has a light probe of its own: rays
// from the middle of its box in fixed directions, 2 × 2 across each cell of an equal-area octahedral map
// (forward_light.comp), which start where they leave the box, so the object does not shade itself. Each hit is lit as a
// screen probe's hit is (ray_hit.glsl), with the hash grid cache's bounces, and a ray that leaves the ray scene reads
// the distant environment (missRadiance). The rays' directions do not change from frame to frame, so the light holds
// still while the object and the scene hold still. An instance traces one of each cell's four rays per frame, in turn,
// and keeps the other three from the last frame, so a change reaches its light within four frames. An instance keeps its OwnCells × OwnCells cells, which its
// reflection reads, and their spherical harmonics, which its diffuse light reads. A lit puff keeps only the mean of its
// PuffCells × PuffCells cells, the light that it scatters.
//
// An instance's record, at OwnRecordVectors vec4 per slot from the address frame.forwardLight.xy: the harmonics in 7
// vec4, as screen_probe.glsl packs them, then the cells, each the mean light of its rays in rgb and in a the share of
// its rays that left the ray scene. A puff's record, one vec4 per puff from frame.forwardLight.zw, in the order of the puffs: the mean light
// in rgb.
#ifndef TERTIUS_FORWARD_LIGHT_GLSL
#define TERTIUS_FORWARD_LIGHT_GLSL

#extension GL_EXT_buffer_reference : require
#extension GL_EXT_buffer_reference_uvec2 : require
#include "ray_scene.glsl"
#include "harmonics.glsl"

// ForwardLightPass.Cells: the cells across an instance's map, 256 in all, each about 0.05 sr, a cone of about 13°.
const uint OwnCells = 16u;
const uint OwnCellCount = OwnCells * OwnCells;
// The cells across a puff's map, one ray each. A puff keeps only their mean.
const uint PuffCells = 8u;
const uint OwnHarmonicVectors = 7u;
// ForwardLightPass.RecordVectors.
const uint OwnRecordVectors = OwnHarmonicVectors + OwnCellCount;
// The width of the Gaussian over the angle between a reflection's direction and a cell's middle, in rad: half of the
// screen probes' 0.2 rad (screen_probe_integrate.comp), as the cells lie half as far apart.
const float OwnCellKernelWidth = 0.1;
// The GGX α of a lobe about as wide as one cell, from which the reflection turns toward the harmonics' irradiance: half
// of the screen probes' 0.2 (CellLobeAlpha).
const float OwnCellLobeAlpha = 0.1;

// Whether the forward objects take their own light this frame: the pass runs under the screen probes.
bool ownLightOn()
{
    return frame.forwardLight.xy != uvec2(0u);
}

// The harmonics of the own light of the instance in `slot`.
void ownHarmonics(uint slot, out vec3 c[9])
{
    ProbeVectors h = ProbeVectors(frame.forwardLight.xy);
    uint at = slot * OwnRecordVectors;
    vec4 v[7];
    for (uint i = 0u; i < 7u; i++)
        v[i] = h.v[at + i];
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

// The cell of the own map at column and row base plus offset, offsets of -1 to 1. Past a border the map folds over,
// where the octahedron's faces meet, as cellBeside does for the screen probes.
uint ownCellBeside(ivec2 base, ivec2 offset)
{
    int last = int(OwnCells) - 1;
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
    return uint(c.y) * OwnCells + uint(c.x);
}

// The light of the instance in `slot` around the unit direction d: its 3 × 3 cells around d's cell, each by a Gaussian of
// its angle to d, as the screen probes' reflection reads its cells (cellsAround in screen_probe_integrate.comp). rgb the
// light, a the share of it that comes from beyond the ray scene.
vec4 ownCellsAround(uint slot, vec3 d)
{
    ProbeVectors h = ProbeVectors(frame.forwardLight.xy);
    uint at = slot * OwnRecordVectors + OwnHarmonicVectors;
    ivec2 base = min(ivec2(equalAreaSquare(d) * float(OwnCells)), ivec2(OwnCells - 1u));
    uint cells[9];
    vec4 sum = vec4(0.0);
    float total = 0.0;
    for (int k = 0; k < 9; k++)
    {
        cells[k] = ownCellBeside(base, ivec2(k % 3 - 1, k / 3 - 1));
        bool counted = false;
        for (int j = 0; j < k; j++)
            counted = counted || cells[j] == cells[k];
        if (counted)
            continue;
        ivec2 c = ivec2(cells[k] % OwnCells, cells[k] / OwnCells);
        vec3 middle = equalAreaDirection((vec2(c) + 0.5) / float(OwnCells));
        float weight = exp((dot(middle, d) - 1.0) / (OwnCellKernelWidth * OwnCellKernelWidth));
        sum += weight * h.v[at + cells[k]];
        total += weight;
    }
    return sum / total;
}

// The light that the instance in `slot` reflects along the lobe of GGX α `alpha` around the unit dominant direction d,
// before the specular weight: the cells around d for a lobe about as narrow as a cell, the harmonics' irradiance over π
// around d for the widest lobe, and between them a mix by α, as the screen probes' reflection mixes (#253). rgb the
// light, a the share of the cells' light that comes from beyond the ray scene.
vec4 ownReflection(uint slot, vec3 c[9], vec3 d, float alpha)
{
    vec4 cells = ownCellsAround(slot, d);
    float wide = clamp((alpha - OwnCellLobeAlpha) / (1.0 - OwnCellLobeAlpha), 0.0, 1.0);
    return vec4(mix(cells.rgb, harmonicIrradiance(c, d), wide), (1.0 - wide) * cells.a);
}

// The mean light around the lit puff of index `puff` in the frame's puff buffer.
vec3 ownPuffLight(uint puff)
{
    return ProbeVectors(frame.forwardLight.zw).v[puff].rgb;
}

#endif
