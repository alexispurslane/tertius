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

// How far the place where a plane's light is evaluated stands off its surface along the surface's normal, in meters. The
// stand-off keeps the shadow lookups clear of the surface itself, which is a matter of the shadow map's filtered
// footprint, a length in the world, so it is one length in every grid and does not grow with the cell. #73's replay
// of the three-word place gave the wrong first-bounce light per grid (0.25, 0.5 and 1 m) at 5 cm: 0.8%, 1.5% and
// 14.3% in the corridor at tick 1257, and 18.7%, 2.4% and 12.3% on the deck at tick 399. A tenth of a cell in every
// grid gave 0.8%, 1.5% and 13.9%, and 23.3%, 2.4% and 16.6%.
const float SurfaceStandOff = 0.05;

// The light of one group of plane slot `k` (planeSlotIndex): the scene's lights at the area-weighted place in its cell
// of the group's surface (groupSurface), a stand-off along that surface's normal.
GroupLight groupLightAt(int k, int group)
{
    GroupLight none = GroupLight(vec4(0), vec4(0));
    if (frame.counts.x == 0u)
        return none;
    int cell = k / PlanesPerCell;
    int level = levelOfCell(cell);
    vec4 g = volume.grids[level];
    ivec3 c = coordinates(level, cell - firstCellOf(level));
    GroupSurface surface = groupSurface(k, group);
    vec3 n = normalizedOr(surface.normalSums, planeNormalOf(volume.planes[k]));
    vec3 lit = vec3(c) + surface.place + (SurfaceStandOff / g.w) * n;

    ShadingInput s;
    s.normal = n;
    s.position = g.xyz + lit * g.w;
    s.geometricNormal = s.normal;
    s.metallic = 0;
    s.baseColor = vec3(1);
    s.roughness = 1;
    s.reflectance = 0;
    s.strand = vec3(0);
    s.model = ShadingStandard;
    atomicAdd(volume.stats.x, 1u);
    DirectTerms light = directLight(s, lobesOf(s, s.normal), s.normal, ShadowMapsHolding, (MainView - 1u));
    return GroupLight(vec4(min(light.diffuse, vec3(MaxRadiance)), 0), vec4(min(light.grayKept, vec3(MaxRadiance)), 0));
}

// One pixel per plane slot. The shading pass runs after the reduce pass (THE PLANES), so each kept plane holds its
// record and its look. A slot without a plane and a group without paint reflect no direct light and need none. Each
// group that holds paint gets its own light (THE TWO GROUPS); a plane with no movers runs one evaluation. The loop keeps
// one call site of directLight, which the shader inlines.
void main()
{
    int k = int(gl_FragCoord.y) * PlaneColumns + int(gl_FragCoord.x);
    if (gl_HelperInvocation || k >= CellCount * PlanesPerCell || planeMaskOf(volume.planes[k]) == 0u)
        return;
    for (int group = LastingGroup; group <= MoversGroup; ++group)
    {
        if (!holdsPaint(groupPaint(k, group)))
            continue;
        GroupLight light = groupLightAt(k, group);
        if (group == MoversGroup)
            volume.moversLight[k] = light;
        else
            volume.lastingLight[k] = light;
    }
}
