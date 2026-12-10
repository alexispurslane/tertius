// The light of one texel of an environment face (EnvironmentFacePass.cs), from the face's surface record
// (face_surface.glsl). The light pass of a face uses it: environment_face_light.frag writes the full store, and
// environment_face_light_far.frag, for a face of the camera's frame's map while the light volume is on, writes the far
// store too.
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
#ifdef TERTIUS_RESEARCH_197_A
#include "far_walk.glsl"
#endif

// Whether the camera-relative place p lies inside the light volume's box, frame.volumeBox. The box is half open, as its
// cells are.
bool insideVolumeBox(vec3 p)
{
    vec3 q = p - frame.volumeBox.xyz;
    return all(greaterThanEqual(q, vec3(0.0))) && all(lessThan(q, vec3(frame.volumeBox.w)));
}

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
// left): the full light and the eye-independent light, each in plain radiance with the open-sky share in alpha. With
// `withFar`, also the far light, the far store's texel; without it, `far` is 0.
//
// THE FAR MASK (#191): the far light is the eye-independent light, black where the eye's first surface lies inside the
// light volume's box. The volume holds the light inside its box, and its border (volume_border.comp) takes the far light
// that enters the box. The store is centered on the eye, and the border gives each direction one value for every border
// cell. A store that showed what lies behind a near surface gave that light to the border cells in front of the surface
// too: a closed hall took the light of a glowing ground below its floor, red 34 of the ground's 10,000 on the floor
// (TheFloorOfAClosedHallTakesNoLightFromABrightGroundBelowIt), and the orbit cabin flooded with Earth's light. The mask
// loses the light behind a near surface instead, also for the border cells behind it.
//
// THE SURROUNDINGS (#191): the far light of a surface also takes the diffuse reflection of the map's irradiance at its
// normal, from the map's last capture (environmentDiffuse): the light that the eye's own surroundings send. The light
// volume lights a surface inside its box with the sky and the other surfaces around it, and the far store must light a
// surface outside the box alike, or the surface loses that light when it leaves the box.
// The map knows no occluder at the surface, so it lights the surface as if it stood at the eye. A surface in the eye's
// enclosure takes that enclosure's light. A surface seen through an opening, outdoors from inside, takes the darker
// light of the inside, and loses light. The rule never adds the outside's light to the walls of a closed room around the
// eye, because the eye inside sees no outside. Only the far store takes it: the irradiance sums the full store, so the
// surroundings never feed back into the irradiance that they read.
void faceTexelLight(ivec2 texel, vec2 st, bool withFar, out vec4 full, out vec4 eyeIndependent, out vec4 far)
{
    ShadingInput s;
    vec3 glow;
    if (!faceSurfaceAt(texel, s, glow))
    {
        vec3 direction = normalize(face.forward.xyz + (2.0 * st.x - 1.0) * face.right.xyz + (1.0 - 2.0 * st.y) * face.up.xyz);
        vec3 sky = skyRadiance(direction);
        full = vec4(sky, 1.0);
        eyeIndependent = vec4(sky, 1.0);
        far = withFar ? eyeIndependent : vec4(0.0);
#ifdef TERTIUS_RESEARCH_197_A
        far.a = 0.0;
#endif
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
    far = vec4(0.0);
#ifdef TERTIUS_RESEARCH_197_A
    // RESEARCH #197, design A: the far store holds every surface, with its inverse distance in alpha. The border masks the
    // surfaces inside the box (volume_border.comp).
    if (withFar)
#else
    if (withFar && !insideVolumeBox(s.position))
#endif
    {
#ifdef TERTIUS_RESEARCH_197_A
        // RESEARCH #197, design A: the surroundings of a far surface are those of its own place, from the last capture's
        // direct light, so a far surface sends direct light and one bounce, as the light volume's surfaces do. P1 1 keeps
        // the eye's surroundings, as #191 has them, 2 leaves them out, and 3 feeds every bounce back.
        vec3 around = vec3(0.0);
        if (face.surroundings != 0u && researchP1 != 2.0)
            around = lobes.diffuseColor
                * (researchP1 == 1.0 ? environmentDiffuse(face.map, s.normal) : farAround(s.position, s.normal, researchP1 == 3.0 ? 0 : 1));
#else
        vec3 around = face.surroundings != 0u ? lobes.diffuseColor * environmentDiffuse(face.map, s.normal) : vec3(0.0);
#endif
        vec3 farDiffuse = min(terms.diffuse + around + glow, vec3(MaxRadiance));
        far = vec4(throughAir(farDiffuse, vec3(1.0), s.position, frame.atmosphere.haze.rgb), 0.0);
#ifdef TERTIUS_RESEARCH_197_A
        far.a = 1.0 / max(length(s.position), 0.01);
#endif
    }
}
#endif
