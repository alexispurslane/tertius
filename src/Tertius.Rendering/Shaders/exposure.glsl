// The exposure of the frame and pre-exposure (https://github.com/alexispurslane/tertius/wiki/auto-exposure, "Pre-exposure").
#ifndef TERTIUS_EXPOSURE_GLSL
#define TERTIUS_EXPOSURE_GLSL

#include "frame.glsl"
#include "meter.glsl"

// The retained half-float indirect-estimator budget per channel. Original scene radiance uses RGBA32F,
// without this cap. ShaderInput.MaxRadiance is the CPU copy for the retained estimator helpers.
const float MaxRadiance = 32256.0;

// Raw source bound, above the supported light-buffer sum (storage.md). No exposure enters this bound.
const float SceneRadianceLimit = 1329227995784915872903807060280344576.0; // 2^120
// Glossy recursion has a scene-unit numerical guard above the supported physical source sum (< 2^119).
// A ray weight of at most four leaves samples below 2^126, with headroom for filtering and composition.
const float GlossyRadianceLimit = 16.0 * SceneRadianceLimit; // 2^124 W/(m² sr)
const float GlossyEstimateLimit = 4.0 * GlossyRadianceLimit; // 2^126 W/(m² sr)
// Downstream only: the meter and bloom keep the original scene source.
const float SceneDisplayLimit = 281474976710656.0; // 2^48

// R_cut = 2^−13: a pre-exposed radiance that both tone curves show below half an 8-bit step, so a light below it changes no
// pixel. LightUnits.CutoffRadiance is the C# copy.
const float CutoffRadiance = 1.0 / 8192.0;

// The factor by which this frame's passes multiply radiance: 2 to the power of the exposure in stops.
float exposureScale()
{
    return exp2(exposureStops);
}

// A finite nonnegative value times a finite nonnegative scale, bounded before any overflowing product or quotient.
// Scale at most 1 permits the product first; a larger scale permits cap / scale first. Shared by display exposure,
// bounded estimators, light falloff and bloom strength (ARCHITECTURE.md, "Portable Vulkan").
vec3 exposed(vec3 value, float scale, float cap)
{
    if (scale <= 1.0)
        return min(value * scale, vec3(cap));
    return min(value, vec3(cap / scale)) * scale;
}

// Radiance times `exposure`, at most MaxRadiance per channel.
vec3 exposed(vec3 radiance, float exposure)
{
    return exposed(radiance, exposure, MaxRadiance);
}

// Radiance times this frame's exposure, at most MaxRadiance per channel.
vec3 preExposed(vec3 radiance)
{
    return exposed(radiance, exposureScale());
}

// The weight of a sample of light `light` against sparkles: 1 / (1 + its luminance at the frame's exposure), after Karis
// (2014). A mean by these weights keeps the mean of equal samples, and a few rays that met a small bright light, the
// sparkles, count about as much as a sample at 1 on the display, so they do not light the samples around them. Samples
// that differ near and above a level of 1 lose some of their mean to the dark ones.
float sparkleWeight(vec3 light)
{
    return 1.0 / (1.0 + luminance(light) * exposureScale());
}

// Apply display exposure after metering, bounding the operand before its potentially overflowing product.
vec3 displayExposed(vec3 sceneRadiance, float stops)
{
    return exposed(sceneRadiance, exp2(stops), SceneDisplayLimit);
}

#endif
