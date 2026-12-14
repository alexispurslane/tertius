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
    // Before the discard below, so implicit derivatives stay defined for the whole quad.
    SurfaceSample s = sampleMaterial(inInstanceWords.x, inTexCoord, inNormal, inTangent, V);
    ShadingInput shading = forwardShading(s, position, inHemisphere, inInstanceWords.y, inForwardLight, V);

    // The hardware depth buffer only holds the nearest depth range, so occlusion by opaque surfaces uses the
    // G-buffer distance, which covers all ranges.
    ivec2 pixel = ivec2(gl_FragCoord.xy);
    float opaqueDistance = texelFetch(gbufferDistance, pixel, 0).r;
    float distanceToEye = length(position);
    if (opaqueDistance > 0.0 && distanceToEye > opaqueDistance)
        discard;

    // The reflection happens at the surface, whatever the glass lets through, so the specular part and the emission add
    // in full. Only the opacity's share of the light enters the material and scatters, so only the diffuse part scales.
    float opacity = clamp(s.baseColor.a, 0.0, 1.0);
    SurfaceLobes lobes = lobesOf(shading, V);
    lobes.diffuseColor *= opacity;
    // The glass lets through what it neither reflects nor scatters: T = (1 − opacity)(1 − E · c), per channel.
    vec3 transmittance = clamp((1.0 - opacity) * (1.0 - specularWeight(lobes)), 0.0, 1.0);
    // Scene-referred forward light. This bound exceeds the supported opaque source range and keeps
    // arbitrary transmittance blends finite; it is independent of exposure and display compression.
    vec3 radiance = min(lobesRadiance(shading, lobes, s.emissive, V, ShadowMapsMainView),
        SceneRadianceLimit * (1.0 - transmittance));
    vec3 seen = throughAir(radiance, 1.0 - transmittance, position, frame.atmosphere.haze.rgb);
    float reactive = layerReactive(pixel, inMotionNow, inMotionLast, seen, transmittance);
    outColor = vec4(seen, reactive);
    outTransmittance = vec4(transmittance, 0.0);
}
