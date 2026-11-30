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
#define VOLUME_RESEARCH_LAMPS
#include "lighting.glsl"

// How far the place where a face's light is evaluated stands off its surface along the surface's normal, in meters. The
// stand-off keeps the shadow lookups clear of the surface itself, which is a matter of the shadow map's filtered
// footprint, a length in the world, so it is one length in every grid and does not grow with the cell. #73's replay
// of the three-word place gave the wrong first-bounce light per grid (0.25, 0.5 and 1 m) at 5 cm: 0.8%, 1.5% and
// 14.3% in the corridor at tick 1257, and 18.7%, 2.4% and 12.3% on the deck at tick 399. A tenth of a cell in every
// grid gave 0.8%, 1.5% and 13.9%, and 23.3%, 2.4% and 16.6%.
const float SurfaceStandOff = 0.05;

// The light of the cell face `k` (bucketIndex), whose surface the capture stored: the scene's lights at the area-weighted
// place in its cell of its lasting surface, or of what its grid owns where it has no lasting surface (shadedSurface), a
// stand-off along that surface's normal.
FaceLight faceLightAt(int k)
{
    FaceLight none = FaceLight(vec4(0), vec4(0));
    if (frame.counts.x == 0u)
        return none;
    int cell = k / 6, side = k % 6;
    int level = levelOfCell(cell);
    vec4 g = volume.grids[level];
    ShadedSurface surface = shadedSurface(k);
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
    for (int j = 0; j < 3; ++j)
        researchLamps[j] = vec4(-1.0, 0.0, 0.0, 0.0);
    DirectTerms light = directLight(s, lobesOf(s, s.normal), s.normal, ShadowMapsHolding, (MainView - 1u));
    for (int j = 0; j < 3; ++j)
        volume.researchLight[k].lastingLamps[j] = researchLamps[j];
    return FaceLight(vec4(min(light.diffuse, vec3(MaxRadiance)), 0), vec4(min(light.grayKept, vec3(MaxRadiance)), 0));
}

// RESEARCH of #93 (hook 2), never for merge: the light at one more place of the face `k`, from a place sum (xyz area
// times place in SurfacePlaceScale steps, w the area) and a normal sum; the lamps land in researchLamps.
FaceLight researchSample(int k, uvec4 placeSums, ivec4 normalSums)
{
    for (int j = 0; j < 3; ++j)
        researchLamps[j] = vec4(-1.0, 0.0, 0.0, 0.0);
    if (placeSums.w == 0u)
        return FaceLight(vec4(-1.0), vec4(-1.0));
    int cell = k / 6, side = k % 6;
    int level = levelOfCell(cell);
    vec4 g = volume.grids[level];
    vec3 local = vec3(coordinates(level, cell - firstCellOf(level))) + vec3(placeSums.xyz) / (SurfacePlaceScale * float(placeSums.w));
    ShadingInput s;
    s.normal = normalizedOr(vec3(normalSums.xyz), axisNormal(side));
    s.position = g.xyz + local * g.w + SurfaceStandOff * s.normal;
    s.geometricNormal = s.normal;
    s.metallic = 0;
    s.baseColor = vec3(1);
    s.roughness = 1;
    s.reflectance = 0;
    s.strand = vec3(0);
    s.model = ShadingStandard;
    DirectTerms light = directLight(s, lobesOf(s, s.normal), s.normal, ShadowMapsHolding, (MainView - 1u));
    return FaceLight(vec4(min(light.diffuse, vec3(MaxRadiance)), 0), vec4(min(light.grayKept, vec3(MaxRadiance)), 0));
}
void researchFace(int k)
{
    SurfacePlaces places = volume.surfacePlaces[k];
    // One call site of researchSample, so that the shader inlines directLight once more only.
    for (int t = 0; t < 6; ++t)
    {
        uvec4 placeSums = t == 0 ? places.moverPlain : t == 1 ? places.paintPlace : places.quad[max(t - 2, 0)];
        ivec4 normalSums = t == 0 ? places.moverNormal : t == 1 ? places.paintNormal : places.quadNormal[max(t - 2, 0)];
        FaceLight f = researchSample(k, placeSums, normalSums);
        if (t == 0)
        {
            volume.researchLight[k].moverTotal = f.total;
            volume.researchLight[k].moverGray = f.grayKept;
            for (int j = 0; j < 3; ++j)
                volume.researchLight[k].moverLamps[j] = researchLamps[j];
        }
        else if (t == 1)
        {
            volume.researchLight[k].paintTotal = f.total;
            volume.researchLight[k].paintGray = f.grayKept;
            for (int j = 0; j < 3; ++j)
                volume.researchLight[k].paintLamps[j] = researchLamps[j];
        }
        else
        {
            volume.researchLight[k].quadTotal[t - 2] = f.total;
            volume.researchLight[k].quadGray[t - 2] = f.grayKept;
            for (int j = 0; j < 3; ++j)
                volume.researchLight[k].quadLamps[(t - 2) * 3 + j] = researchLamps[j];
        }
    }
}

// One pixel per cell face. Before the restriction, a face's paint and owned place are those of the surface captured in
// its own cell, so a face without paint there reflects no direct light and needs none.
void main()
{
    int k = int(gl_FragCoord.y) * FaceColumns + int(gl_FragCoord.x);
    if (gl_HelperInvocation || k >= CellCount * 6 || !reflectsDirectLight(k))
        return;
    volume.faceLight[k] = faceLightAt(k);
    researchFace(k);
}
