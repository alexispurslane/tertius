#version 460
#extension GL_GOOGLE_include_directive : require
#include "frame.glsl"
#include "vectors.glsl"
#include "gbuffer_inputs.glsl"
#include "lighting.glsl"
#include "sky.glsl"
#include "face_surface.glsl"
#include "volume_layout.glsl"

// RESEARCH #74, never for merge: variant F (TERTIUS_FAR_DIFFUSE=F, farDiffuseMode 7). A face's glow is scaled by one minus
// the outer grid's cell share (volume.glsl's shareAt with read span 0) at the texel's place, so the maps leave out the
// emission of surfaces within the volume's reach (0 up to 8 m from the eye by the largest distance along the camera
// frame's axes, full again from 9 m). The share depends on the place relative to the eye alone, not on the grid's snap
// (#75), so the mask needs only the eye at the origin and the camera frame's axes (frame.mapAxes of the near map; the
// served maps are frame.shadowParams.w). A face keeps the mask of the draw that drew it. It masks the glow in every map
// and in the specular chain alike: judge diffuse regions only.
layout(constant_id = 15) const int farDiffuseMode = 0;
// RESEARCH #74, never for merge: variant G (TERTIUS_FAR_DIFFUSE=G, farDiffuseMode 8) lights a face without the highlight
// term of directLight: the diffuse part and the glow alone, the light that does not depend on the eye. It takes the
// highlight out of the specular chain too: judge diffuse regions only.
// TERTIUS_FACE_DEBUG (constant 21) writes one part or one field of the record instead of the light, without the haze:
// 1 the diffuse part, 2 the highlight part, 3 the glow, 4 rgb the base color and a the roughness r0, 5 xyz the place from
// the eye in m (world axes) and a the metallic share, 6 xyz the shading normal and a the reflectance.
layout(constant_id = 21) const int faceDebug = 0;
float researchOuterCellShare(vec3 position)
{
    uint maps = uint(frame.shadowParams.w);
    vec4 q = frame.mapAxes[maps - 1u];
    // World axes to the camera frame's axes: the conjugate rotation.
    vec3 u = -q.xyz;
    vec3 local = position + 2.0 * cross(u, cross(u, position) + q.w * position);
    const float outerWidth = 1.0;  // LightVolumePass: 0.25 m times 2 to the level 2
    vec3 cells = abs(local) / outerWidth;
    return clamp(0.5 * float(sideOf(Levels - 1)) - max(cells.x, max(cells.y, cells.z)), 0.0, 1.0);
}

// The light pass of an environment face (EnvironmentFacePass.cs): one fullscreen triangle over the face, after its
// surfaces wrote the surface record (face_surface.glsl). It writes every texel of the face once.
//
// A texel with a surface takes the light of impostor_capture.frag without the ambient light (https://github.com/alexispurslane/tertius/wiki/environment-map,
// "How a face is lit"): every light, a cascade set by the finest cascade whose box holds the point, and the glow that
// the surface sends, in plain radiance, seen through the atmosphere's haze. Beside the light, it writes the surface's
// inverse distance from the eye to the distance cube (https://github.com/alexispurslane/tertius/wiki/environment-map-distances, "How the capture writes
// it"). A texel without a surface shows the sky without the stars, with an open-sky share of 1. The readers add the
// stars for each pixel (https://github.com/alexispurslane/tertius/wiki/environment-map, "What a face draws"). The sky is infinitely far, so its inverse
// distance is 0 (https://github.com/alexispurslane/tertius/wiki/environment-map-distances, "The quantity").

// FaceLightPushConstants in GpuTypes.cs: the face's basis, forward.w the inverse of the face size, and the face's map.
layout(push_constant, std430) uniform FaceLightPush
{
    vec4 forward;
    vec4 right;
    vec4 up;
    uint map;
} face;

layout(location = 0) out vec4 outColor;              // RGBA16F: plain radiance, the open-sky share
layout(location = 1) out float outInverseDistance;   // R16F: 1000 m over the distance from the eye, in km⁻¹

const float NearPlane = 0.05;   // DepthRanges.NearPlane, in m

void main()
{
    ShadingInput s;
    vec3 glow;
    if (!faceSurfaceAt(ivec2(gl_FragCoord.xy), s, glow))
    {
        vec2 st = gl_FragCoord.xy * face.forward.w;
        vec3 direction = normalize(face.forward.xyz + (2.0 * st.x - 1.0) * face.right.xyz + (1.0 - 2.0 * st.y) * face.up.xyz);
        outColor = vec4(skyRadiance(direction), 1.0);
        outInverseDistance = 0.0;
        return;
    }

    // A face of map i keeps the lights of maps 0 to i: a map leaves out the lamps of the subtree that it leaves out
    // (https://github.com/alexispurslane/tertius/wiki/environment-maps-per-frame, decision 13).
    // A face's eye is the camera's, at the origin. A surface there has no direction toward it (towardEye in draw.glsl).
    vec3 V = normalizedOr(vec3(0.0) - s.position, -frame.cameraForward.xyz);
    if (farDiffuseMode == 7)
        glow *= 1.0 - researchOuterCellShare(s.position);
    if (faceDebug != 0)
    {
        DirectTerms parts = directLight(s, lobesOf(s, V), V, ShadowMapsHolding, face.map);
        outInverseDistance = 1000.0 / max(length(s.position), NearPlane);
        switch (faceDebug)
        {
        case 1: outColor = vec4(parts.diffuse, 0.0); return;
        case 2: outColor = vec4(parts.specular, 0.0); return;
        case 3: outColor = vec4(glow, 0.0); return;
        case 4: outColor = vec4(s.baseColor, s.roughness); return;
        case 5: outColor = vec4(s.position, s.metallic); return;
        default: outColor = vec4(s.normal, s.reflectance); return;
        }
    }
    vec3 radiance;
    if (farDiffuseMode == 8)
        radiance = min(directLight(s, lobesOf(s, V), V, ShadowMapsHolding, face.map).diffuse + glow, vec3(MaxRadiance));
    else
        radiance = directRadiance(s, glow, V, ShadowMapsHolding, face.map);
    // The face sees the surface through the same haze as the main view, from the same eye (https://github.com/alexispurslane/tertius/wiki/atmosphere,
    // "The haze"). Both parts are at most MaxRadiance, and so is their convex sum.
    outColor = vec4(throughAir(radiance, vec3(1.0), s.position, frame.atmosphere.haze.rgb), 0.0);
    // The radial distance along the texel's direction, not the depth along the face's axis, so that both sides of a seam
    // between two faces mean the same. Every surface lies at least NearPlane along its face's axis, so the max only keeps
    // a division by 0 out, and w is at most 20,000 km⁻¹, which a half float holds.
    outInverseDistance = 1000.0 / max(length(s.position), NearPlane);
}
