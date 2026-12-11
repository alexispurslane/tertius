// The screen probes' light per pixel (issue #223, ARCHITECTURE.md "Screen probes"), which the composite and the screen
// tracer's leaving light and misses read. The probe pass writes it before the tracer and the composite record.
#ifndef TERTIUS_SCREEN_PROBE_LIGHT_GLSL
#define TERTIUS_SCREEN_PROBE_LIGHT_GLSL

#include "frame.glsl"
#include "gbuffer_surface.glsl"
#include "temporal.glsl"

#extension GL_EXT_buffer_reference : require
#extension GL_EXT_buffer_reference_uvec2 : require
// The screen probes' history per pixel (screen_probe_temporal.comp): one vec4 per pixel, rgb the diffuse irradiance
// over π and a the reflection's share. The frames that it holds lie in a buffer of their own, so a reader streams
// 16 bytes per pixel.
layout(buffer_reference, std430, buffer_reference_align = 16) readonly buffer ScreenProbeLight { vec4 v[]; };

// Whether the screen probes run this frame (RendererOptions.ScreenProbes).
bool screenProbesOn()
{
    return frame.screenProbes.z != 0u;
}

// The probes' light at the pixel: rgb the diffuse irradiance over π, and a the share of the environment's reflection that
// the pixel keeps (screen_probe_integrate.comp). Only while screenProbesOn.
vec4 screenProbeLightAt(ivec2 pixel)
{
    uint at = uint(pixel.y) * uint(frame.viewport.x) + uint(pixel.x);
    return ScreenProbeLight(frame.screenProbes.xy).v[at];
}

// The indirect light of the surface s at the pixel, seen along V, before the material factors: under the probes, their
// diffuse light and the environment's reflection times their share, and without them the environment's closed form.
// The composite and the screen tracer's leaving light both read it, so a reflected surface shows the light that the
// surface itself shows.
IndirectLight sceneIndirectLight(ShadingInput s, ivec2 pixel, vec3 V)
{
    IndirectLight light = closedFormScene(withAmbientFootprint(s, pixel), V);
    if (screenProbesOn())
    {
        vec4 probes = screenProbeLightAt(pixel);
        light.diffuse = probes.rgb;
        light.specular *= probes.a;
    }
    return light;
}

#endif
