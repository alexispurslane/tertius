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

// FaceLightPushConstants in GpuTypes.cs: the face's basis, forward.w the inverse of the drawn store's face size, the
// face's map, and whether the map's irradiance holds an earlier capture of it.
layout(push_constant, std430) uniform FaceLightPush
{
    vec4 forward;
    vec4 right;
    vec4 up;
    uint map;
    uint surroundings;
} face;

// The light of the record's texel `texel`, whose direction from the eye is at `st` on the face (0 to 1, from the top
// left): the full light and the eye-independent light, each in plain radiance with the open-sky share in alpha.
//
// THE SURROUNDINGS (#191): with `surroundings`, a surface's eye-independent light also takes the diffuse reflection of
// the map's irradiance at its normal, from the map's last capture (environmentDiffuse): the light that the eye's own
// surroundings send. The light volume lights a surface inside its box with the sky and the other surfaces around it,
// and the far store must light a surface outside the box alike, or the surface loses that light when it leaves the box.
// The map knows no occluder at the surface, so it lights the surface as if it stood at the eye. A surface in the eye's
// enclosure takes that enclosure's light. A surface seen through an opening, outdoors from inside, takes the darker
// light of the inside, and loses light. The rule never adds the outside's light to the walls of a closed room around the
// eye, because the eye inside sees no outside. After a camera cut, the last capture shows the place that the camera left,
// so the draw of a cut leaves the term out (EnvironmentMap.HoldsCapture). Only the far store takes it: the irradiance sums the full store, so the
// surroundings never feed back into the irradiance that they read.
void faceTexelLight(ivec2 texel, vec2 st, bool surroundings, out vec4 full, out vec4 eyeIndependent)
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
    vec3 around = surroundings && face.surroundings != 0u
        ? lobes.diffuseColor * environmentDiffuse(face.map, s.normal)
        : vec3(0.0);
    // Each result is capped at MaxRadiance (exposure.glsl), as directRadiance caps the full light.
    vec3 radiance = min(directSum(terms) + glow, vec3(MaxRadiance));
    vec3 diffuse = min(terms.diffuse + around + glow, vec3(MaxRadiance));
    // The face sees the surface through the same haze as the main view, from the same eye (https://github.com/alexispurslane/tertius/wiki/atmosphere,
    // "The haze"). Both parts are at most MaxRadiance, and so is their convex sum.
    full = vec4(throughAir(radiance, vec3(1.0), s.position, frame.atmosphere.haze.rgb), 0.0);
    eyeIndependent = vec4(throughAir(diffuse, vec3(1.0), s.position, frame.atmosphere.haze.rgb), 0.0);
}
#endif
