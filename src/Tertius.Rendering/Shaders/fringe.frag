#version 460
#extension GL_GOOGLE_include_directive : require
#define TERTIUS_GBUFFER_MOTION
#include "frame.glsl"
#include "draw.glsl"
#include "gbuffer_inputs.glsl"
#include "material.glsl"
#include "lighting.glsl"
#include "motion.glsl"
#include "reactive.glsl"
#include "main_view_point.glsl"

// The fringe of a fringed material in the transparent pass (https://github.com/alexispurslane/tertius/wiki/skin-and-hair, "The fringe"): transparent.frag
// with coverage in place of opacity. A texel whose alpha a is above 0 and below the cutoff covers a share a of its pixel,
// Porter and Duff's "over": the target becomes a · L + (1 − a) · target. The core drew in the G-buffer pass.

layout(location = 1) in vec3 inNormal;
layout(location = 2) in vec4 inTangent;
layout(location = 3) in vec2 inTexCoord;
layout(location = 4) flat in uvec3 inInstanceWords;  // x: the material. y: the instance's map. z: GpuInstance.holdsLight
                                                     // (mesh_vertex.glsl)
layout(location = 5) flat in vec4 inHemisphere;
layout(location = 6) in vec3 inMotionNow;            // this frame's and the last frame's motion clip x, y and w
layout(location = 7) in vec3 inMotionLast;
layout(location = 8) flat in uint inForwardLight;  // the slot of the instance's own light (mesh_vertex.glsl)

// Dual-source blending (BlendMode.Transmittance): color becomes outColor.rgb + target.rgb · outTransmittance.rgb, and
// alpha becomes max(outColor.a, target.a) to carry the causal reactive weight into fsr_input.comp (#401).
layout(location = 0, index = 0) out vec4 outColor;
layout(location = 0, index = 1) out vec4 outTransmittance;

void main()
{
    // The fragment's point from the rasterizer's depth, as the G-buffer's (main_view_point.glsl).
    vec3 position = mainViewPoint();
    vec3 V = towardEye(position);
    // Before the discards below, so implicit derivatives stay defined for the whole quad.
    SurfaceSample s = sampleMaterial(inInstanceWords.x, inTexCoord, inNormal, inTangent, V);
    ShadingInput shading = forwardShading(s, position, inHemisphere, inInstanceWords.y, inForwardLight, V);
    float coverage = s.baseColor.a;
    // The core drew in the G-buffer pass, and a clear texel covers nothing.
    if (reachesCutoff(coverage, materials[inInstanceWords.x].alphaCutoff) || coverage <= 0.0)
        discard;
    // The G-buffer distance covers every depth range, as in transparent.frag.
    ivec2 pixel = ivec2(gl_FragCoord.xy);
    float opaqueDistance = texelFetch(gbufferDistance, pixel, 0).r;
    if (opaqueDistance > 0.0 && length(position) > opaqueDistance)
        discard;
    // surfaceRadiance caps the light at MaxRadiance, so the fringe writes at most MaxRadiance · a = MaxRadiance · (1 − T):
    // the glass's bound, which keeps the blend inside the half float's range (ARCHITECTURE.md, "Portable Vulkan").
    vec3 radiance = surfaceRadiance(shading, s.emissive, V, ShadowMapsMainView);
    // The haze between the eye and the fringe stands in for the share that it covers, as for a pane
    // (https://github.com/alexispurslane/tertius/wiki/atmosphere, "The haze"). This is a convex mixture in scene units.
    vec3 seen = throughAir(radiance * coverage, vec3(coverage), position, frame.atmosphere.haze.rgb);
    vec3 transmittance = vec3(1.0 - coverage);
    float reactive = layerReactive(pixel, inMotionNow, inMotionLast, seen, transmittance);
    outColor = vec4(seen, reactive);
    outTransmittance = vec4(transmittance, 0.0);
}
