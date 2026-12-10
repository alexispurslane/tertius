// What the temporal signals share (https://github.com/alexispurslane/tertius/wiki/temporal-renderer, sections 1 and 8): the material factors, by which a
// producer divides its light and the composite multiplies it back in (decision 18), and the test of a neighbor's surface,
// which the accumulator's fix and clamp read.
#ifndef TERTIUS_TEMPORAL_GLSL
#define TERTIUS_TEMPORAL_GLSL

#include "frame.glsl"
#include "gbuffer_inputs.glsl"
#include "lighting.glsl"
#include "octahedral.glsl"
#include "screen.glsl"
#include "exposure.glsl"

// The least material factor, 2^-14: a factor below it divides as this, so that the quotient stays finite and a black
// material's history holds its light at a scale that the composite gives back.
const float LeastFactor = 0.00006103515625;

// The factors of a surface's two parts: the diffuse color and the compensated specular albedo W (specularWeight). A hair
// fiber's specular lobes hold their own color and weight, so its specular factor is 1. Its diffuse color is its base color,
// because hair has no metal.
struct MaterialFactors
{
    vec3 diffuse;
    vec3 specular;
};

MaterialFactors materialFactors(ShadingInput s, SurfaceLobes lobes)
{
    MaterialFactors f;
    f.diffuse = lobes.diffuseColor;
    f.specular = s.model == ShadingHair ? vec3(1.0) : specularWeight(lobes);
    return f;
}

// Radiance divided by its factor and pre-exposed by `k`, at most MaxRadiance per channel: a producer's sample.
vec3 demodulated(vec3 radiance, vec3 factor, float k)
{
    return exposed(radiance / max(factor, vec3(LeastFactor)), k);
}

// The bounds of sameSurface: a view depth within 10 % and normals within 25°.
const float SameDepthShare = 0.1;
const float SameNormalCosine = 0.906307787;

// What sameSurface compares at a pixel: its view depth in m, 0 for sky, its geometric normal and its shading model.
struct SurfaceKey
{
    float depth;
    vec3 normal;
    uint model;
};

// The key of a pixel inside the G-buffer.
SurfaceKey surfaceKeyAt(ivec2 pixel)
{
    SurfaceKey key;
    // The view ray's component along forward is 1, so the view depth is the distance over its length.
    key.depth = texelFetch(gbufferDistance, pixel, 0).r / length(viewRayThrough(vec2(pixel) + 0.5));
    key.normal = octDecode(texelFetch(gbufferNormal, pixel, 0).ba);
    key.model = modelOfWord(texelFetch(gbufferShading, pixel, 0).a);
    return key;
}

// Whether a neighbor shows the same surface as a pixel (section 8, "The fix"): it holds a surface, its view depth lies
// within 10 % of the pixel's, its normal within 25° and its model is the pixel's.
bool sameSurface(SurfaceKey pixel, SurfaceKey neighbor)
{
    return neighbor.depth > 0.0 && abs(neighbor.depth - pixel.depth) <= SameDepthShare * pixel.depth
        && dot(neighbor.normal, pixel.normal) >= SameNormalCosine && neighbor.model == pixel.model;
}

// The light of both indirect signals at a surface, demodulated. The producing helper names its exposure encoding.
struct IndirectLight
{
    vec3 diffuse;
    vec3 specular;
};

// ShaderConstants.ScreenTraceOn: whether the screen tracer's signals hold the indirect light, so that the composite reads
// their slow histories rather than the closed form.
layout(constant_id = 5) const float maxTraceRoughness = 0.5;

// ScreenTrace.HandOverWidth, in perceptual roughness units.
float glossyShare(float roughness)
{
    return clamp((maxTraceRoughness - flooredRoughness(roughness)) / 0.1, 0.0, 1.0);
}

layout(constant_id = 6) const bool screenTraceOn = false;

// The environment's closed form at a surface, with every direction open (https://github.com/alexispurslane/tertius/wiki/temporal-renderer, section 8,
// "The zero cases"): the irradiance term at the shading normal and the specular term along the lobe's dominant direction,
// from the map while it is on and from the hemisphere while it is off, in scene units. A pixel without a sample and without
// a history takes it, and so does a tracer's hit whose surface has no history. It is demodulated: the specular term is
// the incoming light, which the factor W of materialFactors weights again, except at a hair pixel, whose factor is 1, so
// the term holds the hair's W itself, as the forward passes' ambientTerms weights it.
IndirectLight closedFormScene(ShadingInput s, vec3 V)
{
    IndirectLight light;
    if (environmentMapOn)
    {
        light.diffuse = environmentDiffuse(s.map, s.normal);
        light.specular = environmentSpecular(
            s.map, s.position, ambientSpecularDirection(s, V), s.geometricNormal,
            flooredRoughness(s.roughness), s.reflectionFootprint);
    }
    else
    {
        light.diffuse = mix(frame.ambientGround.rgb, frame.ambientSky.rgb, s.skyFraction);
        light.specular = mix(frame.ambientGround.rgb, frame.ambientSky.rgb, s.lobeSkyFraction);
    }
    if (s.model == ShadingHair)
        light.specular *= specularWeight(lobesOf(s, V));
    return light;
}

// The environment's light around the direction at which closedFormScene reads its specular term: the irradiance over π of
// a surface that faces along it, with every direction open, in scene units. The hemisphere's is the specular term itself.
vec3 environmentAroundReflection(ShadingInput s, vec3 V)
{
    return environmentMapOn
        ? environmentDiffuseInMapAxes(
            s.map, environmentLookup(s.map, s.position, ambientSpecularDirection(s, V), s.geometricNormal))
        : mix(frame.ambientGround.rgb, frame.ambientSky.rgb, s.lobeSkyFraction);
}

// The closed form in the bounded, pre-exposed encoding of indirect samples and histories.
IndirectLight closedForm(ShadingInput s, vec3 V)
{
    IndirectLight light = closedFormScene(s, V);
    float k = exposureScale();
    light.diffuse = exposed(light.diffuse, k);
    light.specular = exposed(light.specular, k);
    return light;
}

// Whether every channel of a sample is finite: isnan and isinf test it, because a clamp or a min of NaN has no defined
// result in Vulkan.
bool finiteSample(vec3 v)
{
    return !any(isnan(v)) && !any(isinf(v));
}

#endif
