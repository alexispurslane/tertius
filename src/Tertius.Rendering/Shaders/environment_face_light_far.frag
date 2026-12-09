#version 460
#extension GL_GOOGLE_include_directive : require
#include "face_light.glsl"

// The light pass of a face of the camera's frame's environment map while the light volume is on (EnvironmentFacePass.cs):
// the full light pass of environment_face_light.frag, with the far store's face as a third output. The far store holds
// the eye-independent light with the eye's surroundings, black where the eye's first surface lies inside the light
// volume's box (face_light.glsl, THE FAR MASK and THE SURROUNDINGS).

layout(location = 0) out vec4 outColor;            // RGBA16F: plain radiance, the open-sky share
layout(location = 1) out vec4 outEyeIndependent;   // RGBA16F: the eye-independent light, in plain radiance, the open-sky share
layout(location = 2) out vec4 outFar;              // RGBA16F: the far light, in plain radiance, the open-sky share

void main()
{
    faceTexelLight(ivec2(gl_FragCoord.xy), gl_FragCoord.xy * face.forward.w, true, outColor, outEyeIndependent, outFar);
}
