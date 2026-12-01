#version 460
#extension GL_GOOGLE_include_directive : require
#include "frame.glsl"
#include "vectors.glsl"
#include "gbuffer_inputs.glsl"
#define VOLUME_ACCESS
#include "volume.glsl"
// directLight also returns what gray paint keeps of each lamp alone, in DirectTerms.grayKept (volume.glsl, the
// restraint).
#define VOLUME_JUDGES_LAMPS
#include "lighting.glsl"

// How far the place where a face's light is evaluated stands off its surface along the surface's normal, in meters. The
// stand-off keeps the shadow lookups clear of the surface itself, which is a matter of the shadow map's filtered
// footprint, a length in the world, so it is one length in every grid and does not grow with the cell. #73's replay
// of the three-word place gave the wrong first-bounce light per grid (0.25, 0.5 and 1 m) at 5 cm: 0.8%, 1.5% and
// 14.3% in the corridor at tick 1257, and 18.7%, 2.4% and 12.3% on the deck at tick 399. A tenth of a cell in every
// grid gave 0.8%, 1.5% and 13.9%, and 23.3%, 2.4% and 16.6%.
const float SurfaceStandOff = 0.05;

// The light of one group of the cell face `k` (bucketIndex), whose surface the capture stored: the scene's lights at
// the area-weighted place in its cell of the group's surface (groupSurface), a stand-off along that surface's normal.
FaceLight groupLightAt(int k, int group)
{
    FaceLight none = FaceLight(vec4(0), vec4(0));
    if (frame.counts.x == 0u)
        return none;
    int cell = k / 6, side = k % 6;
    int level = levelOfCell(cell);
    vec4 g = volume.grids[level];
    GroupSurface surface = groupSurface(k, group);
    vec3 local = vec3(coordinates(level, cell - firstCellOf(level))) + surface.place;

    ShadingInput s;
    s.normal = normalizedOr(surface.normalSums, axisNormal(side));
    s.position = g.xyz + local * g.w + SurfaceStandOff * s.normal;
    s.geometricNormal = s.normal;
    s.metallic = 0;
    s.baseColor = vec3(1);
    s.roughness = 1;
    s.reflectance = 0;
    s.strand = vec3(0);
    s.model = ShadingStandard;
    atomicAdd(volume.stats.x, 1u);
    DirectTerms light = directLight(s, lobesOf(s, s.normal), s.normal, ShadowMapsHolding, (MainView - 1u));
    return FaceLight(vec4(min(light.diffuse, vec3(MaxRadiance)), 0), vec4(min(light.grayKept, vec3(MaxRadiance)), 0));
}

// One pixel per cell face. Before the restriction, a face's paint and places are those of the surface captured in its
// own cell, so a face without paint there reflects no direct light and needs none. Each group that holds paint gets
// its own light (volume.glsl, THE TWO GROUPS OF A FACE); a face with no movers runs one evaluation, as before the
// groups. The loop keeps one call site of directLight, which the shader inlines.
void main()
{
    int k = int(gl_FragCoord.y) * FaceColumns + int(gl_FragCoord.x);
    if (gl_HelperInvocation || k >= CellCount * 6 || !reflectsDirectLight(k))
        return;
    for (int group = LastingGroup; group <= MoversGroup; ++group)
    {
        if (!holdsPaint(groupPaint(k, group)))
            continue;
        FaceLight light = groupLightAt(k, group);
        if (group == MoversGroup)
            volume.moversLight[k] = light;
        else
            volume.lastingLight[k] = light;
    }
}
