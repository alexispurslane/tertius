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

// How far the place where a face's light is evaluated stands off its surface along the surface's normal, in cells. The
// stand-off keeps the shadow lookups clear of the surface itself. In #73's replay of the corridor walk, the wrong light
// per grid (0.25, 0.5 and 1 m) was 1%, 2% and 16% at a tenth of a cell, against 2%, 4% and 18% on the surface.
const float SurfaceStandOff = 0.1;

// The light of the cell face `k` (bucketIndex), whose surface the capture stored: the scene's lights at the surface's
// place along the face's axis, at the cell's center along the other two axes, a stand-off along the surface's normal.
FaceLight faceLightAt(int k)
{
    FaceLight none = FaceLight(vec4(0), vec4(0));
    if (frame.counts.x == 0u)
        return none;
    int cell = k / 6, side = k % 6;
    int level = levelOfCell(cell);
    SurfaceBucket bucket = volume.surfaces[k];
    vec4 g = volume.grids[level];
    vec3 local = vec3(coordinates(level, cell - firstCellOf(level))) + 0.5;
    local[side / 2] += surfacePlace(bucket) - 0.5;

    ShadingInput s;
    s.normal = normalizedOr(vec3(bucket.areaNormal.xyz), axisNormal(side));
    s.position = g.xyz + local * g.w + SurfaceStandOff * g.w * s.normal;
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

// One pixel per cell face. Before the restriction, a face's paint and place are those of the surface captured in its
// own cell, so a face without paint there reflects no direct light and needs none.
void main()
{
    int k = int(gl_FragCoord.y) * FaceColumns + int(gl_FragCoord.x);
    if (gl_HelperInvocation || k >= CellCount * 6 || all(equal(volume.surfaces[k].color, uvec4(0))))
        return;
    volume.faceLight[k] = faceLightAt(k);
}
