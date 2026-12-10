#version 460
#extension GL_GOOGLE_include_directive : require
#include "face_light.glsl"

// The far light pass of a face of the camera's frame's environment map (EnvironmentFacePass.cs): one fullscreen triangle
// over the far store's face, after the surfaces that the far store keeps (volume_layout.glsl, THE FAR BOX) wrote the surface record
// and before the near range draws again over them (https://github.com/alexispurslane/tertius/wiki/environment-map,
// "The capture"). Each texel of the far store takes the eye-independent light (face_light.glsl) of the record's texel,
// with its surroundings (THE SURROUNDINGS), and the place of its surface: the inverse of its distance from the eye. The
// far light at a place (far_light.glsl) ends its lines on these surfaces.

layout(location = 0) out vec4 outFar;   // RGBA16F: the eye-independent light, in plain radiance, the inverse distance in 1/m

// The least inverse distance of a surface, 2⁻¹⁴ per meter, the least normal half: a surface past 16 km stands at 16 km,
// because an inverse distance of 0 marks the sky.
const float LeastInverseDistance = 1.0 / 16384.0;

void main()
{
    ivec2 texel = ivec2(gl_FragCoord.xy);
    vec4 full;
    faceTexelLight(texel, gl_FragCoord.xy * face.forward.w, true, full, outFar);
    vec4 positionModel = texelFetch(faceSurface, ivec3(texel, FacePositionModel), 0);
    outFar.a = positionModel.w == 0.0 ? 0.0 : max(1.0 / length(positionModel.xyz), LeastInverseDistance);
}
