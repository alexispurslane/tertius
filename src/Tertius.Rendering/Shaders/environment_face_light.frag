#version 460
#extension GL_GOOGLE_include_directive : require
#include "face_light.glsl"

// The full light pass of an environment face (EnvironmentFacePass.cs): one fullscreen triangle over the face, after its
// surfaces wrote the surface record (face_surface.glsl). It writes every texel of the face once, into the full store: the
// radiance cube gets the full light, and the eye-independent light cube the eye-independent light (face_light.glsl).

layout(location = 0) out vec4 outColor;            // RGBA16F: plain radiance, the open-sky share
layout(location = 1) out vec4 outEyeIndependent;   // RGBA16F: the eye-independent light, in plain radiance, the open-sky share

void main()
{
    vec4 unusedFar;
    faceTexelLight(ivec2(gl_FragCoord.xy), gl_FragCoord.xy * face.forward.w, false, outColor, outEyeIndependent, unusedFar);
}
