// The forward objects' own light (issue #261, ForwardLightPass.cs, forward_light.comp): under the screen probes, glass,
// a fringe and a lit puff take their ambient light from their own place, as an opaque surface takes it from the probes,
// and not from the environment map, which holds only the sky there.
//
// THE OWN LIGHT. Each instance that the transparent pass draws, and each lit puff, has light probes of its own: rays from
// a place in its box in fixed directions, 2 × 2 across each cell of an equal-area octahedral map (forward_light.comp),
// which start where they leave the box, so the object does not shade itself. Each hit is lit as a screen probe's hit is
// (ray_hit.glsl), with the hash grid cache's bounces, and a ray that leaves the ray scene reads the distant environment
// (missRadiance). The rays' directions do not change from frame to frame, so the light holds still while the object and
// the scene hold still. A probe traces one of each cell's four rays per frame, in turn, and keeps the other three from
// the last frame, so a change reaches its light within four frames. A probe keeps its OwnCells × OwnCells cells, which
// a reflection reads, and their spherical harmonics, which a diffuse light reads. A lit puff keeps only the mean of its
// PuffCells × PuffCells cells, the light that it scatters.
//
// THE LATTICE (#383). An instance's object has a probe at its box's middle, whose harmonics are its diffuse light. Each
// point of a wide object reflects what lies before that point, not what its middle sees, so an object seen from close
// by has a lattice of probes across its box (ForwardLattice.cs): its reflection at a point blends the cells of the
// lattice's probes around the point, weighted by the point's place between them, as a texture's texels are blended. A
// probe whose rays meet the backs of faces lies inside a mesh, such as a pane's frame, and sees nothing that the pane
// reflects, so the blend leaves it out (ownValidity). An object whose lattice has one probe reflects what its middle
// probe sees.
//
// A probe's record, at OwnRecordVectors vec4 per slot from the address frame.forwardLight.xy: the harmonics in 7 vec4, as
// screen_probe.glsl packs them, with the share of its rays that met a back face in the last w, then the cells, each the
// mean light of its rays in rgb and in a the share of its rays that left the ray scene. An object's GpuForwardObject, one
// per slot from frame.forwardObjects.xy, names its probes. A puff's record, one vec4 per puff from frame.forwardLight.zw,
// in the order of the puffs: the mean light in rgb.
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

// GpuForwardObject: an object's box, xyz each unit axis and w the half extent along it, its middle probe's slot, and its
// lattice, xyz the probes along each axis and w its first probe's slot.
struct ForwardObject
{
    vec3 middle;
    uint middleProbe;
    vec4 axisX;
    vec4 axisY;
    vec4 axisZ;
    vec4 hemisphere;
    uvec4 lattice;
};
layout(buffer_reference, std430, buffer_reference_align = 16) readonly buffer ForwardObjects { ForwardObject o[]; };

// The share of the rays of a probe that met a back face, from 5 % of which the blend of a lattice weighs it less, down to
// none from 30 %. A probe in the open meets few back faces: those of one-sided meshes seen from behind.
const float OwnHiddenShareStart = 0.05;
const float OwnHiddenShareEnd = 0.3;

// Whether the forward objects take their own light this frame: the pass runs under the screen probes.
bool ownLightOn()
{
    return frame.forwardLight.xy != uvec2(0u);
}

// The object in `slot` (GpuInstance.ForwardLight).
ForwardObject ownObject(uint slot)
{
    return ForwardObjects(frame.forwardObjects.xy).o[slot];
}

// The harmonics of the own light of the probe in `slot`.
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

// The 3 × 3 cells of the own map around the unit direction d's cell, each with the Gaussian of its angle to d, as the
// screen probes' reflection weighs its cells (cellsAround in screen_probe_integrate.comp). A cell that the fold at the
// map's border names twice counts once: its second entry has a weight of 0. One kernel serves every probe that a
// fragment reads along d.
struct OwnKernel
{
    uint cells[9];
    float weights[9];
};

OwnKernel ownKernel(vec3 d)
{
    OwnKernel k;
    ivec2 base = min(ivec2(equalAreaSquare(d) * float(OwnCells)), ivec2(OwnCells - 1u));
    float total = 0.0;
    for (int i = 0; i < 9; i++)
    {
        k.cells[i] = ownCellBeside(base, ivec2(i % 3 - 1, i / 3 - 1));
        bool counted = false;
        for (int j = 0; j < i; j++)
            counted = counted || k.cells[j] == k.cells[i];
        ivec2 c = ivec2(k.cells[i] % OwnCells, k.cells[i] / OwnCells);
        vec3 middle = equalAreaDirection((vec2(c) + 0.5) / float(OwnCells));
        k.weights[i] = counted ? 0.0 : exp((dot(middle, d) - 1.0) / (OwnCellKernelWidth * OwnCellKernelWidth));
        total += k.weights[i];
    }
    for (int i = 0; i < 9; i++)
        k.weights[i] /= total;
    return k;
}

// The light of the probe in `slot` by kernel k: rgb the light, a the share of it that comes from beyond the ray scene.
vec4 ownCellsBy(uint slot, OwnKernel k)
{
    ProbeVectors h = ProbeVectors(frame.forwardLight.xy);
    uint at = slot * OwnRecordVectors + OwnHarmonicVectors;
    vec4 sum = vec4(0.0);
    for (int i = 0; i < 9; i++)
        sum += k.weights[i] * h.v[at + k.cells[i]];
    return sum;
}

// How much the probe in `slot` counts in its lattice's blend: 1 in the open, and 0 inside a mesh, by the share of its rays
// that met a back face.
float ownValidity(uint slot)
{
    float hidden = ProbeVectors(frame.forwardLight.xy).v[slot * OwnRecordVectors + OwnHarmonicVectors - 1u].w;
    return 1.0 - smoothstep(OwnHiddenShareStart, OwnHiddenShareEnd, hidden);
}

// The cells around the unit direction d of the probes of object o's lattice around `position`, blended by the
// position's place between their places, each also weighted by its validity. Where every probe around it lies inside a
// mesh, the blend takes them by place alone. rgb the light, a the share of it that comes from beyond the ray scene.
vec4 ownLatticeCells(ForwardObject o, vec3 position, vec3 d)
{
    uvec3 n = o.lattice.xyz;
    OwnKernel kernel = ownKernel(d);
    if (n == uvec3(1u))
        return ownCellsBy(o.middleProbe, kernel);
    vec3 offset = position - o.middle;
    vec3 halfExtent = vec3(o.axisX.w, o.axisY.w, o.axisZ.w);
    vec3 along = vec3(dot(offset, o.axisX.xyz), dot(offset, o.axisY.xyz), dot(offset, o.axisZ.xyz));
    // The probes sit at the middles of n equal parts along each axis (ForwardLattice.ProbeOffset). A thin surface's
    // lattice keeps 1 probe along its thinnest axis, so at most four probes around `position` have a non-zero weight.
    vec3 f = clamp((along + halfExtent) / max(2.0 * halfExtent, vec3(1e-6)) * vec3(n) - 0.5, vec3(0.0), vec3(n - 1u));
    uvec3 low = uvec3(f);
    uvec3 high = min(low + 1u, n - 1u);
    vec3 t = f - vec3(low);
    uint slots[4];
    float plain[4];
    float valid[4];
    uint count = 0u;
    float total = 0.0;
    for (uint k = 0u; k < 8u; k++)
    {
        bvec3 up = bvec3((k & 1u) != 0u, (k & 2u) != 0u, (k & 4u) != 0u);
        vec3 w = mix(1.0 - t, t, up);
        float weight = w.x * w.y * w.z;
        if (weight <= 0.0 || count == 4u)
            continue;
        uvec3 i = mix(low, high, up);
        uint probe = o.lattice.w + i.x + n.x * (i.y + n.y * i.z);
        float v = weight * ownValidity(probe);
        slots[count] = probe;
        plain[count] = weight;
        valid[count] = v;
        total += v;
        count++;
    }
    vec4 sum = vec4(0.0);
    bool useValid = total > 1e-3;
    float invTotal = useValid ? 1.0 / total : 1.0;
    for (uint k = 0u; k < count; k++)
    {
        float w = useValid ? valid[k] * invTotal : plain[k];
        if (w > 0.0)
            sum += w * ownCellsBy(slots[k], kernel);
    }
    return sum;
}

// The light that object o reflects at `position` along the lobe of GGX α `alpha` around the unit dominant direction d,
// before the specular weight: the cells of its lattice around d for a lobe about as narrow as a cell, the harmonics'
// irradiance over π around d for the widest lobe, and between them a mix by α, as the screen probes' reflection mixes
// (#253). `c` holds its middle probe's harmonics. rgb the light, a the share of the cells' light that comes from beyond
// the ray scene.
vec4 ownReflection(ForwardObject o, vec3 position, vec3 c[9], vec3 d, float alpha)
{
    float wide = clamp((alpha - OwnCellLobeAlpha) / (1.0 - OwnCellLobeAlpha), 0.0, 1.0);
    if (wide >= 1.0)
        return vec4(harmonicIrradiance(c, d), 0.0);
    vec4 cells = ownLatticeCells(o, position, d);
    return vec4(mix(cells.rgb, harmonicIrradiance(c, d), wide), (1.0 - wide) * cells.a);
}

// The mean light around the lit puff of index `puff` in the frame's puff buffer.
vec3 ownPuffLight(uint puff)
{
    return ProbeVectors(frame.forwardLight.zw).v[puff].rgb;
}

#endif
