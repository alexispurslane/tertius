#version 460
#extension GL_GOOGLE_include_directive : require
#include "frame.glsl"
#include "vectors.glsl"
#include "gbuffer_inputs.glsl"
#include "lighting.glsl"
#include "sky.glsl"
#include "face_surface.glsl"

// The light pass of an environment face (EnvironmentFacePass.cs): one fullscreen triangle over the face, after its
// surfaces wrote the surface record (face_surface.glsl). It writes every texel of the face once.
//
// A texel with a surface takes the light of impostor_capture.frag without the ambient light (https://github.com/alexispurslane/tertius/wiki/environment-map,
// "How a face is lit"): every light, a cascade set by the finest cascade whose box holds the point, and the glow that
// the surface sends, in plain radiance, seen through the atmosphere's haze. A texel without a surface shows the sky
// without the stars, with an open-sky share of 1. The readers add the stars for each pixel (https://github.com/alexispurslane/tertius/wiki/environment-map,
// "What a face draws").
//
// The pass computes the light once and writes two results. The radiance cube gets the full light: the diffuse
// reflection, the highlight and the glow. The eye-independent light cube gets the diffuse reflection and the glow alone,
// the light that the surface sends the same way in every direction. The map's diffuse light answers what light arrives
// at a surface from all around, so the irradiance pass sums the eye-independent light. A highlight is light toward one
// eye, and to spread it over every direction would be a mistake of meaning (https://github.com/alexispurslane/tertius/wiki/environment-map,
// "The irradiance"). The reflections look toward one eye, so they read the radiance cube with its highlights. The sky
// sends the same light to every place, so both cubes hold it.

// FaceLightPushConstants in GpuTypes.cs: the face's basis, forward.w the inverse of the face size, and the face's map.
layout(push_constant, std430) uniform FaceLightPush
{
    vec4 forward;
    vec4 right;
    vec4 up;
    uint map;
} face;

layout(location = 0) out vec4 outColor;            // RGBA16F: plain radiance, the open-sky share
layout(location = 1) out vec4 outEyeIndependent;   // RGBA16F: the eye-independent light, in plain radiance, the open-sky share

void main()
{
    ShadingInput s;
    vec3 glow;
    if (!faceSurfaceAt(ivec2(gl_FragCoord.xy), s, glow))
    {
        vec2 st = gl_FragCoord.xy * face.forward.w;
        vec3 direction = normalize(face.forward.xyz + (2.0 * st.x - 1.0) * face.right.xyz + (1.0 - 2.0 * st.y) * face.up.xyz);
        vec3 sky = skyRadiance(direction);
        outColor = vec4(sky, 1.0);
        outEyeIndependent = vec4(sky, 1.0);
        return;
    }

    // A face of map i keeps the lights of maps 0 to i: a map leaves out the lamps of the subtree that it leaves out
    // (https://github.com/alexispurslane/tertius/wiki/environment-maps-per-frame, decision 13).
    // A face's eye is the camera's, at the origin. A surface there has no direction toward it (towardEye in draw.glsl).
    vec3 V = normalizedOr(vec3(0.0) - s.position, -frame.cameraForward.xyz);
    DirectTerms terms = directLight(s, lobesOf(s, V), V, ShadowMapsHolding, face.map);
    // Each result is capped at MaxRadiance (exposure.glsl), as directRadiance caps the full light.
    vec3 radiance = min(directSum(terms) + glow, vec3(MaxRadiance));
    vec3 eyeIndependent = min(terms.diffuse + glow, vec3(MaxRadiance));
    // The face sees the surface through the same haze as the main view, from the same eye (https://github.com/alexispurslane/tertius/wiki/atmosphere,
    // "The haze"). Both parts are at most MaxRadiance, and so is their convex sum.
    outColor = vec4(throughAir(radiance, vec3(1.0), s.position, frame.atmosphere.haze.rgb), 0.0);
    outEyeIndependent = vec4(throughAir(eyeIndependent, vec3(1.0), s.position, frame.atmosphere.haze.rgb), 0.0);
}
