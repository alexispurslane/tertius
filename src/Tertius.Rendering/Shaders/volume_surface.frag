#version 460
#extension GL_GOOGLE_include_directive : require
#include "frame.glsl"
#define VOLUME_ACCESS
#include "volume.glsl"
layout(location = 0) in vec3 world;
layout(location = 1) in vec2 uv;
layout(location = 2) flat in uint axis;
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
    // The place by which the capture picks the fragment's cells and its place in its cell, just behind its surface.
    vec3 held = world - CaptureInset * n;
    // The capture's hand-over (the share, volume.glsl): a coarser level owns a surface at the weight 1 - share of the
    // next finer level, taken at the center of the finer cell that holds the fragment, and the restriction
    // (volume_restrict.comp) adds the finer level's capture of the same cell at the weight share. So each fragment's
    // weights add up to 1. The owned sums scale with the weighted area. The plain sums of the lasting surface (volume.glsl,
    // SurfacePlaces) take every fragment at rest at its plain area, so a fragment that the finer level owns whole still
    // places it; a mover's such fragment adds nothing.
    float kept = 1.0;
    if (finest > 0)
    {
        vec4 finer = volume.grids[finest - 1];
        kept = 1.0 - cellShare(finest - 1, finer, floor((held - finer.xyz) / finer.w) + 0.5);
    }
    bool owns = kept > 0.0;
    // RESEARCH of #93 (hook 2): every fragment reaches the research sums; the check below moves after them.
    // A level with fewer than MaxSide cells covers only part of the raster (volume_surface.vert): leave before the
    // material's reads.
    vec4 g = draw.grid;
    ivec3 c = ivec3(floor((held - g.xyz) / g.w));
    if (!withinGrid(finest, c))
        return;
    GpuMaterial m = materials[draw.words.y];
    // A fragment that only places the lasting surface needs the base color's texture only for a material's cutoff.
    vec4 base = m.baseColor;
    if (true) // RESEARCH of #93 (hook 2): the paint weights need every fragment's color
        base *= textureGrad(sampler2D(textures[nonuniformEXT(m.baseColorMap)], materialSampler), uv, uvDx, uvDy);
    if (base.a < m.alphaCutoff)
        return;
    float plainArea = length(crossArea) / (g.w * g.w) * 4096.0;
    vec3 local = (held - g.xyz) / g.w - vec3(c);
    int k = bucketIndex(finest, c, side);
    // RESEARCH of #93 (hook 2), never for merge: the extra sums (volume.glsl, SurfacePlaces).
    {
        uvec3 words = surfacePlaceWords(plainArea, local);
        int u = (int(axis) + 1) % 3, v = (int(axis) + 2) % 3;
        int q = int(local[u] >= 0.5) + 2 * int(local[v] >= 0.5);
        atomicAdd(volume.surfacePlaces[k].quad[q].w, uint(round(plainArea)));
        if (!atRest)
            atomicAdd(volume.surfacePlaces[k].moverPlain.w, uint(round(plainArea)));
        float researchMetal =
            m.metallic *
            textureGrad(sampler2D(textures[nonuniformEXT(m.metallicRoughnessMap)], materialSampler), uv, uvDx, uvDy).b;
        vec4 researchPaint = capturedPaint(clamp(base.rgb * (1.0 - researchMetal), 0.0, 1.0));
        float weight =
            plainArea * (dot(researchPaint.rgb, vec3(0.2126, 0.7152, 0.0722)) + researchPaint.w) / ReflectanceScale;
        uvec3 paintWords = surfacePlaceWords(weight, local);
        atomicAdd(volume.surfacePlaces[k].paintPlace.w, uint(round(weight)));
        for (int i = 0; i < 3; ++i)
        {
            atomicAdd(volume.surfacePlaces[k].quad[q][i], words[i]);
            atomicAdd(volume.surfacePlaces[k].quadNormal[q][i], int(round(plainArea * n[i])));
            atomicAdd(volume.surfacePlaces[k].paintPlace[i], paintWords[i]);
            atomicAdd(volume.surfacePlaces[k].paintNormal[i], int(round(weight * n[i])));
            if (!atRest)
            {
                atomicAdd(volume.surfacePlaces[k].moverPlain[i], words[i]);
                atomicAdd(volume.surfacePlaces[k].moverNormal[i], int(round(plainArea * n[i])));
            }
        }
    }
    if (!owns && !atRest)
        return;
    // The plain sums: the coarser levels' fragments at rest, and the finest level's movers (volume.glsl, lastingSums).
    if (atRest == (finest > 0))
    {
        uvec3 place = surfacePlaceWords(plainArea, local);
        atomicAdd(volume.surfacePlaces[k].plain.w, uint(round(plainArea)));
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
    uvec3 place = surfacePlaceWords(area, local);
    atomicAdd(volume.surfaces[k].areaNormal.w, int(round(area)));
    for (int i = 0; i < 3; ++i)
    {
        atomicAdd(volume.surfaces[k].areaNormal[i], int(round(area * n[i])));
        atomicAdd(volume.surfaces[k].color[i], uint(round(area * paint[i])));
        atomicAdd(volume.surfaces[k].source[i], uint(round(area * glow[i] / EmissionScale)));
        atomicAdd(volume.surfacePlaces[k].owned[i], place[i]);
    }
    atomicAdd(volume.surfaces[k].color.w, uint(round(area * paint.w)));
    if (!atRest) // RESEARCH of #93 (hook 2): the movers' paint at the owned weight
        for (int i = 0; i < 4; ++i)
            atomicAdd(volume.surfacePlaces[k].moverColor[i], uint(round(area * paint[i])));
}
