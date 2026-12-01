#version 460
#extension GL_GOOGLE_include_directive : require
#include "frame.glsl"
#define VOLUME_ACCESS
#include "volume.glsl"
layout(location = 0) in vec3 world;
layout(location = 1) in vec2 uv;
layout(location = 2) flat in uint axis;
// The same place as world, taken at the fragment's sample, which the triangle covers.
layout(location = 3) sample in vec3 inside;
layout(push_constant) uniform VolumeDraw
{
    vec4 row0;
    vec4 row1;
    vec4 row2;
    vec4 grid;
    uvec4 words;
}
draw;
// The bits of draw.words.w, as LightVolumePass's Draw.Flags writes them: the instance's scale mirrors its mesh, and the
// instance is at rest in the lattice (PreparedInstance.AtRest).
const uint DrawMirrored = 1u;
const uint DrawAtRest = 2u;
void main()
{
    vec2 uvDx = dFdx(uv), uvDy = dFdy(uv);
    vec3 crossArea = cross(dFdx(world), dFdy(world));
    vec3 a = abs(crossArea);
    uint dominant = a.x >= max(a.y, a.z) ? 0u : a.y >= a.z ? 1u : 2u;
    if (axis != dominant || a[axis] <= 0.0)
        return;
    vec3 n = normalize(crossArea) * (gl_FrontFacing ? -1.0 : 1.0) * ((draw.words.w & DrawMirrored) != 0u ? -1.0 : 1.0);
    int side = int(axis) * 2 + int(n[axis] < 0.0);
    int finest = int(draw.words.x);
    bool atRest = (draw.words.w & DrawAtRest) != 0u;
    // The place by which the capture picks the fragment's cells and its place in its cell, just in front of its surface.
    // The capture runs one fragment per covered sample, and the pixel's center can lie off the triangle: the capture
    // takes the place at the sample.
    vec3 capturePlace = inside + CaptureInset * n;
    // The capture's hand-over (the share, volume.glsl): a coarser level owns a surface at the weight 1 - share of the
    // next finer level, taken at the center of the finer cell that holds the fragment, and the restriction
    // (volume_restrict.comp) adds the finer level's capture of the same cell at the weight share. So each fragment's
    // weights add up to 1. The owned sums scale with the weighted area. The plain sums of the lasting surface (volume.glsl,
    // SurfacePlaces) take every fragment at rest at its plain area, so a fragment that the finer level owns whole still
    // places it; a mover's such fragment adds nothing, to its face's paint nor to its movers' group.
    float kept = 1.0;
    if (finest > 0)
    {
        vec4 finer = volume.grids[finest - 1];
        kept = 1.0 - cellShare(finest - 1, finer, floor((capturePlace - finer.xyz) / finer.w) + 0.5);
    }
    bool owns = kept > 0.0;
    if (!owns && !atRest)
        return;
    // A level with fewer than MaxSide cells covers only part of the raster (volume_surface.vert): leave before the
    // material's reads.
    vec4 g = draw.grid;
    ivec3 c = ivec3(floor((capturePlace - g.xyz) / g.w));
    if (!withinGrid(finest, c))
        return;
    GpuMaterial m = materials[draw.words.y];
    // A fragment that only places the lasting surface needs the base color's texture only for a material's cutoff.
    vec4 base = m.baseColor;
    if (owns || m.alphaCutoff > 0.0)
        base *= textureGrad(sampler2D(textures[nonuniformEXT(m.baseColorMap)], materialSampler), uv, uvDx, uvDy);
    if (base.a < m.alphaCutoff)
        return;
    // The surface's area under the pixel, shared among the pixel's samples (#104). Each covered sample runs its own
    // fragment (LightVolumePass's capture shades per sample), so a triangle's fragments add up to its area within one
    // sample row along its edges, where whole pixels added up to its area within one pixel row. The share does not read
    // gl_SampleMaskIn: MoltenVK ran one fragment per covered sample and gave each the mask of every covered sample.
    float plainArea = length(crossArea) / (g.w * g.w) * 4096.0 / float(CaptureSamples);
    vec3 local = (capturePlace - g.xyz) / g.w - vec3(c);
    int k = bucketIndex(finest, c, side);
    // The lasting surface's plain sums, in the coarser levels (volume.glsl, lastingSums).
    if (atRest && finest > 0)
    {
        float plainWord = round(plainArea);
        uvec3 place = surfacePlaceWords(plainWord, local);
        atomicAdd(volume.surfacePlaces[k].plain.w, uint(plainWord));
        for (int i = 0; i < 3; ++i)
        {
            atomicAdd(volume.surfacePlaces[k].plain[i], place[i]);
            atomicAdd(volume.surfacePlaces[k].plainNormal[i], int(round(plainArea * n[i])));
        }
    }
    if (!owns)
        return;
    float metal =
        m.metallic *
        textureGrad(sampler2D(textures[nonuniformEXT(m.metallicRoughnessMap)], materialSampler), uv, uvDx, uvDy).b;
    vec3 diffuse = clamp(base.rgb * (1.0 - metal), 0.0, 1.0);
    vec4 paint = capturedPaint(diffuse);
    vec3 glow = min(glowSent(m.emissive, draw.words.z), vec3(32256));
    float area = kept * plainArea;
    // Each place sum weighs a fragment by the area word that its area sum adds, so a group's place, the place sums over
    // the area sum, is a mean of places in the cell. A fragment of the hand-over's band with a capture weight under
    // about 1/500 adds an area word of 0 and paint that is not 0; weighed by its unrounded area, it put its group's
    // place outside the cell (#93's hardening).
    float areaWord = round(area);
    uvec3 place = surfacePlaceWords(areaWord, local);
    // The face's sums and the movers' sums add the same words, so the lasting group's normal and paint, the face's less
    // the movers', can never fall below 0 (volume.glsl, lastingSums and groupPaint).
    ivec3 normalWords = ivec3(round(area * n));
    uvec4 paintWords = uvec4(round(area * paint));
    atomicAdd(volume.surfaces[k].areaNormal.w, int(areaWord));
    for (int i = 0; i < 3; ++i)
    {
        atomicAdd(volume.surfaces[k].areaNormal[i], normalWords[i]);
        atomicAdd(volume.surfaces[k].source[i], uint(round(area * glow[i] / EmissionScale)));
    }
    for (int i = 0; i < 4; ++i)
        atomicAdd(volume.surfaces[k].color[i], paintWords[i]);
    // Only the finest grid's lasting surface reads the owned place sums (volume.glsl, lastingSums).
    if (finest == 0)
    {
        for (int i = 0; i < 3; ++i)
            atomicAdd(volume.surfacePlaces[k].owned[i], place[i]);
    }
    // The movers' group (volume.glsl, THE TWO GROUPS OF A FACE): the same owned sums once more, so that the group's
    // paint is exactly its part of the face's paint and its place is where that paint lies.
    if (atRest)
        return;
    atomicAdd(volume.surfacePlaces[k].movers.w, uint(areaWord));
    for (int i = 0; i < 3; ++i)
    {
        atomicAdd(volume.surfacePlaces[k].movers[i], place[i]);
        atomicAdd(volume.surfacePlaces[k].moversNormal[i], normalWords[i]);
    }
    for (int i = 0; i < 4; ++i)
        atomicAdd(volume.surfacePlaces[k].moversPaint[i], paintWords[i]);
}
