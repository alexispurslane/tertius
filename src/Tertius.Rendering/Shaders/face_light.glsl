// The light of one texel of an environment face (EnvironmentFacePass.cs), from the face's surface record
// (face_surface.glsl). Both light passes of a face use it: environment_face_light.frag, which writes the full store, and
// environment_face_far.frag, which writes the far store of the camera's frame's map.
//
// A texel with a surface takes the light of impostor_capture.frag without the ambient light (https://github.com/alexispurslane/tertius/wiki/environment-map,
// "How a face is lit"): every light, a cascade set by the finest cascade whose box holds the point, and the glow that
// the surface sends, in plain radiance, seen through the atmosphere's haze. A texel without a surface shows the sky
// without the stars, with an open-sky share of 1. The readers add the stars for each pixel (https://github.com/alexispurslane/tertius/wiki/environment-map,
// "What a face draws").
//
// The light comes in two parts. The full light holds the diffuse reflection, the highlight and the glow. The
// eye-independent light holds the diffuse reflection and the glow alone, the light that the surface sends the same way
// in every direction. The map's diffuse light answers what light arrives at a surface from all around, so the irradiance
// pass sums the eye-independent light. A highlight is light toward one eye, and to spread it over every direction would
// be a mistake of meaning (https://github.com/alexispurslane/tertius/wiki/environment-map, "The irradiance"). The
// reflections look toward one eye, so they read the full light. The sky sends the same light to every place, so both
// parts hold it.
#ifndef TERTIUS_FACE_LIGHT_GLSL
#define TERTIUS_FACE_LIGHT_GLSL
#include "frame.glsl"
#include "vectors.glsl"
#include "gbuffer_inputs.glsl"
#include "lighting.glsl"
#include "sky.glsl"
#include "face_surface.glsl"

// FaceLightPushConstants in GpuTypes.cs: the face's basis, forward.w the inverse of the drawn store's face size, and the
// face's map.
layout(push_constant, std430) uniform FaceLightPush
{
    vec4 forward;
    vec4 right;
    vec4 up;
    uint map;
} face;

// The light of the record's texel `texel`, whose direction from the eye is at `st` on the face (0 to 1, from the top
// left): the full light and the eye-independent light, each in plain radiance with the open-sky share in alpha. Both hold
// only the light that reaches the surface straight from a light, and its glow: the far store holds no light from the
// eye's surroundings (#208). The map's irradiance at the eye is the light near the camera, and a far surface lit by it
// took that light to a far place: in the exit cabin, 2.06 of light on a dark far end whose own light is 0.03
// (docs/research/issue-208, "Design D").
void faceTexelLight(ivec2 texel, vec2 st, out vec4 full, out vec4 eyeIndependent)
{
    ShadingInput s;
    vec3 glow;
    if (!faceSurfaceAt(texel, s, glow))
    {
        vec3 direction = normalize(face.forward.xyz + (2.0 * st.x - 1.0) * face.right.xyz + (1.0 - 2.0 * st.y) * face.up.xyz);
        vec3 sky = skyRadiance(direction);
        full = vec4(sky, 1.0);
        eyeIndependent = vec4(sky, 1.0);
        return;
    }

    // A face of map i keeps the lights of maps 0 to i: a map leaves out the lamps of the subtree that it leaves out
    // (https://github.com/alexispurslane/tertius/wiki/environment-maps-per-frame, decision 13).
    // A face's eye is the camera's, at the origin. A surface there has no direction toward it (towardEye in draw.glsl).
    vec3 V = normalizedOr(vec3(0.0) - s.position, -frame.cameraForward.xyz);
    SurfaceLobes lobes = lobesOf(s, V);
    DirectTerms terms = directLight(s, lobes, V, ShadowMapsHolding, face.map);
    // Each result is capped at MaxRadiance (exposure.glsl), as directRadiance caps the full light.
    vec3 radiance = min(directSum(terms) + glow, vec3(MaxRadiance));
    vec3 diffuse = min(terms.diffuse + glow, vec3(MaxRadiance));
    // The face sees the surface through the same haze as the main view, from the same eye (https://github.com/alexispurslane/tertius/wiki/atmosphere,
    // "The haze"). Both parts are at most MaxRadiance, and so is their convex sum.
    full = vec4(throughAir(radiance, vec3(1.0), s.position, frame.atmosphere.haze.rgb), 0.0);
    eyeIndependent = vec4(throughAir(diffuse, vec3(1.0), s.position, frame.atmosphere.haze.rgb), 0.0);
}
#endif
