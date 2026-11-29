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
void main()
{
    vec2 uvDx = dFdx(uv), uvDy = dFdy(uv);
    vec3 crossArea = cross(dFdx(world), dFdy(world));
    vec3 a = abs(crossArea);
    uint dominant = a.x >= max(a.y, a.z) ? 0u : a.y >= a.z ? 1u : 2u;
    if (axis != dominant || a[axis] <= 0.0)
        return;
    vec3 n = normalize(crossArea) * (gl_FrontFacing ? -1.0 : 1.0) * (draw.words.w != 0u ? -1.0 : 1.0);
    int side = int(axis) * 2 + int(n[axis] < 0.0);
    int finest = int(draw.words.x);
    if (finest > 0)
    {
        vec4 finer = volume.grids[finest - 1];
        if (withinGrid(finest - 1, ivec3(floor((world - finer.xyz) / finer.w))))
            return;
    }
    // A level with fewer than MaxSide cells covers only part of the raster (volume_surface.vert): leave before the
    // material's reads.
    vec4 g = draw.grid;
    ivec3 c = ivec3(floor((world - g.xyz) / g.w));
    if (!withinGrid(finest, c))
        return;
    GpuMaterial m = materials[draw.words.y];
    vec4 base =
        m.baseColor * textureGrad(sampler2D(textures[nonuniformEXT(m.baseColorMap)], materialSampler), uv, uvDx, uvDy);
    if (base.a < m.alphaCutoff)
        return;
    float metal =
        m.metallic *
        textureGrad(sampler2D(textures[nonuniformEXT(m.metallicRoughnessMap)], materialSampler), uv, uvDx, uvDy).b;
    vec3 diffuse = clamp(base.rgb * (1.0 - metal), 0.0, 1.0);
    vec3 glow = min(glowSent(m.emissive, draw.words.z), vec3(32256));
    if (!glowInFull())
        glow = restrainNeutral(glow);
    // RESEARCH of #47, the switch of #20 (tools/nose-glow-switch.patch on the #20 branch): the shuttle art's nose lamps lie
    // ahead of and below the camera with emission above 4 (glow0 4.45, glow1 11.28, glow2 17.8, glow3 51.65). N0: they
    // send no glow. N1: only their front sides send it; glow3 faces forward (-z), glow1 down, glow0 and glow2 up.
    float e = max(m.emissive.r, max(m.emissive.g, m.emissive.b));
    if ((volume.stats.w & (NoseGlowNoneFlag | NoseGlowFrontFlag)) != 0u && world.z < -4.0 && world.y < -1.5 && e > 4.0)
    {
        bool front = e > 40.0 ? n.z < 0.0 : (abs(e - 11.28) < 1.0 ? n.y < 0.0 : n.y > 0.0);
        if ((volume.stats.w & NoseGlowNoneFlag) != 0u || !front)
            glow = vec3(0);
    }
    float area = length(crossArea) / (g.w * g.w) * 4096.0;
    int k = (firstCellOf(finest) + cellIndex(finest, c)) * 6 + side;
    vec3 place = (world - g.xyz) / g.w - vec3(c);
    atomicAdd(volume.surfaces[k].areaNormal.w, int(round(area)));
    for (int i = 0; i < 3; ++i)
    {
        atomicAdd(volume.surfaces[k].areaNormal[i], int(round(area * n[i])));
        atomicAdd(volume.surfaces[k].color[i], uint(round(area * diffuse[i])));
        atomicAdd(volume.surfaces[k].emission[i], uint(round(area * glow[i] / EmissionScale)));
        atomicAdd(volume.surfaces[k].moment[i], int(round(area * place[i] * 256.0)));
    }
}
