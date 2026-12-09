#version 460
#extension GL_GOOGLE_include_directive : require
#include "face_light.glsl"

// The far light pass of a face of the camera's frame's environment map (EnvironmentFacePass.cs): one fullscreen triangle
// over the far store's face, after the face's surfaces outside the light volume's box wrote the surface record and before
// the near range draws again over them (https://github.com/alexispurslane/tertius/wiki/environment-map, "The capture").
// Each texel of the far store takes the eye-independent light (face_light.glsl) of the record's texel, with its
// surroundings (THE SURROUNDINGS).

layout(location = 0) out vec4 outFar;   // RGBA16F: the eye-independent light, in plain radiance, the open-sky share

void main()
{
    vec4 full;
    faceTexelLight(ivec2(gl_FragCoord.xy), gl_FragCoord.xy * face.forward.w, true, full, outFar);
}
