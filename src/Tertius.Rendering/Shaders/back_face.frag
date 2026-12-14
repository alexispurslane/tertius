#version 460
#extension GL_GOOGLE_include_directive : require
#include "frame.glsl"
#include "draw.glsl"
#include "gbuffer_inputs.glsl"
#include "back_face.glsl"

// The back-face pass's solid runs: the fragment rule of back_face.glsl.
void main()
{
    writeBackShare();
}
