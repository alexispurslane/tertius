// Causal reactive weights for transparent layers and puffs (#401). Needs frame.glsl and exposure.glsl, plus
// motion.glsl and gbufferMotion when TERTIUS_GBUFFER_MOTION is defined.
#ifndef TERTIUS_REACTIVE_GLSL
#define TERTIUS_REACTIVE_GLSL

// Matches AMD FSR's sample binary reactive weight so moving transparent layers drop temporal accumulation without
// pinning to 1.0.
const float MaxReactive = 0.9;

// Matches AMD FSR's tone-mapped luminance difference threshold (Fsr3ReactiveConstants.Sample.Threshold).
const float ReactiveRadianceThreshold = 0.2;

// Visual weight in [0, 1] from added scene radiance, reaching 1 at ReactiveRadianceThreshold after Reinhard tone
// mapping of the pre-exposed peak channel.
float radianceReactiveWeight(vec3 sceneRadiance)
{
    vec3 exposedColor = preExposed(max(sceneRadiance, vec3(0.0)));
    float peak = max(exposedColor.r, max(exposedColor.g, exposedColor.b));
    float tone = peak / (peak + 1.0);
    // Avoid clamp(NaN, 0, 1), which is undefined outside Metal; fail safe to 0.
    return tone > 0.0 ? min(tone / ReactiveRadianceThreshold, 1.0) : 0.0;
}

// Reactive weight for an additive puff: scales up to MaxReactive from its pre-exposed added radiance.
float puffReactive(vec3 addedRadiance)
{
    return MaxReactive * radianceReactiveWeight(addedRadiance);
}

#ifdef TERTIUS_GBUFFER_MOTION
// Whether this transparent fragment's screen-space motion diverges from the background motion written to the G-buffer
// motion target by at least LeastMotion pixels (and beyond half-float rounding), or has no prior motion history.
bool motionMismatchesBackground(ivec2 pixel, vec3 motionNow, vec3 motionLast)
{
    // Negated > comparisons fail safe to true when clip w or motion divergence is NaN.
    if (!(motionLast.z > 0.0 && motionNow.z > 0.0))
        return true;
    vec2 surfaceMotion = motionOf(motionNow, motionLast).xy;
    vec2 backgroundMotion = imageLoad(gbufferMotion, pixel).xy;
    float apart = length((surfaceMotion - backgroundMotion) * frame.viewport.xy);
    float rounding = MotionRounding * max(length(surfaceMotion * frame.viewport.xy),
                                          length(backgroundMotion * frame.viewport.xy));
    return !(apart < max(LeastMotion, rounding));
}

// Causal reactive weight for a glass or fringe layer: 0 when its motion matches the background, else up to MaxReactive
// scaled by the layer's opacity coverage or exposed added radiance.
float layerReactive(ivec2 pixel, vec3 motionNow, vec3 motionLast, vec3 seenRadiance, vec3 transmittance)
{
    if (!motionMismatchesBackground(pixel, motionNow, motionLast))
        return 0.0;
    float cover = 1.0 - min(transmittance.r, min(transmittance.g, transmittance.b));
    float visualWeight = max(cover, radianceReactiveWeight(seenRadiance));
    float clamped = visualWeight > 0.0 ? min(visualWeight, 1.0) : 0.0;
    return MaxReactive * clamped;
}
#endif

#endif
