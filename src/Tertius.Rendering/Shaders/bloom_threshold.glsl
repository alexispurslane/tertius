// The bloom's response to one original scene texel (ARCHITECTURE.md, "Bloom"), which both prefilters apply to each source
// texel before interpolation. Exposure affects only this derived response. Ordinary excess light keeps its amplitude.
// Above 128, a C1 rational response approaches 256. This is an artistic extreme-glare response, separate from the
// optical reference for normal glow.
#ifndef TERTIUS_BLOOM_THRESHOLD_GLSL
#define TERTIUS_BLOOM_THRESHOLD_GLSL

#include "frame.glsl"
#include "exposure.glsl"

vec3 thresholded(vec3 sourceColor)
{
    vec3 color = displayExposed(sourceColor, exposureStops);
    float brightness = max(color.r, max(color.g, color.b));
    float width = bloom.threshold * bloom.knee;
    float delta = brightness - bloom.threshold;
    float excess = max(delta, 0.0);
    // A subnormal knee cannot reach a half-float bloom texel. Skip it before any driver can flush its divisor to zero.
    if (width >= 1.17549435e-38 && delta > -width && delta < width)
    {
        float normalized = delta / width + 1.0;
        float soft = (width / (4.0 + 1e-5 / width)) * normalized * normalized;
        excess = max(excess, min(soft, brightness));
    }
    if (excess > 128.0)
    {
        float extreme = excess - 128.0;
        excess = 128.0 + 128.0 * (extreme / (128.0 + extreme));
    }
    return (color / max(brightness, 1e-5)) * excess;
}

#endif
