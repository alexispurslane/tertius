// The screen probes' light per pixel (issue #223, ARCHITECTURE.md "Screen probes"), which the composite and the screen
// tracer's leaving light and misses read. The probe pass writes it before the tracer and the composite record.
#ifndef TERTIUS_SCREEN_PROBE_LIGHT_GLSL
#define TERTIUS_SCREEN_PROBE_LIGHT_GLSL

#include "frame.glsl"
#include "gbuffer_surface.glsl"
#include "temporal.glsl"
#include "shared_exponent.glsl"

#extension GL_EXT_buffer_reference : require
#extension GL_EXT_buffer_reference_uvec2 : require
// The screen probes' history per pixel (screen_probe_temporal.comp): one vec4 per pixel, rgb the diffuse irradiance
// over π and a the probes' reflection in a shared-exponent word. The frames that it holds lie in a buffer of their own,
// so a reader streams 16 bytes per pixel.
layout(buffer_reference, std430, buffer_reference_align = 16) readonly buffer ScreenProbeLight { vec4 v[]; };

// Whether the screen probes run this frame (RendererOptions.ScreenProbes).
bool screenProbesOn()
{
    return frame.screenProbes.z != 0u;
}

// The probes' light at the pixel (screen_probe_integrate.comp), before the material factors: the diffuse irradiance over
// π, and the reflection, the mean light of the probes' cells over the pixel's specular lobe, in physical units. Only
// while screenProbesOn. The record holds them times this frame's exposure scale (THE STORED UNIT in screen_probe.glsl).
IndirectLight screenProbeLightAt(ivec2 pixel)
{
    uint at = uint(pixel.y) * uint(frame.viewport.x) + uint(pixel.x);
    vec4 record = ScreenProbeLight(frame.screenProbes.xy).v[at];
    float scale = exposureScale();
    IndirectLight light;
    light.diffuse = record.rgb / scale;
    light.specular = unpackSharedExponent(floatBitsToUint(record.a)) / scale;
    return light;
}

// The indirect light of the surface s at the pixel, seen along V, before the material factors: under the probes, their
// diffuse light and their reflection, both found at the surface's own place (#253), and without them the environment's
// closed form. The composite and the screen tracer's leaving light both read it, so a reflected surface shows the light
// that the surface itself shows. A hair pixel's term holds the hair's W itself, as closedFormScene's does.
IndirectLight sceneIndirectLight(ShadingInput s, ivec2 pixel, vec3 V)
{
    if (!screenProbesOn())
        return closedFormScene(withAmbientFootprint(s, pixel), V);
    IndirectLight light = screenProbeLightAt(pixel);
    if (s.model == ShadingHair)
        light.specular *= specularWeight(lobesOf(s, V));
    return light;
}

#endif
