#version 460
#extension GL_EXT_samplerless_texture_functions : require
#extension GL_GOOGLE_include_directive : require
#include "bloom.glsl"
#include "bloom_threshold.glsl"

// The prefilter under temporal upscaling (ARCHITECTURE.md, "Bloom", issue #6). Each of Jimenez's 13 taps maps output
// coordinates into this draw's jittered source and interpolates four thresholded texels. One draw sees a source under a
// render pixel only in some phases of the jitter cycle, so the level blends this draw into the source history, the last
// draw's level 0 before the up chain, moved by the motion of the brightest source texel. A history texel's alpha holds
// how many draws in a row saw almost none of its light and the speed of the light that it holds. Its source image holds
// where that light's source is: rg the motion of the brightest source texel among the taps, b its distance from the eye
// and a the offset from the texel to it.

layout(set = 2, binding = 0) uniform texture2D lastHistory;
layout(set = 2, binding = 1) uniform texture2D motionImage;
layout(set = 2, binding = 2) uniform texture2D lastSource;
layout(set = 2, binding = 3) uniform texture2D distanceImage; // the G-buffer distance to the eye, 0 for sky

layout(location = 1) out vec4 outHistory;
layout(location = 2) out vec4 outSource;

// The speed codes per output pixel of motion per draw, and the largest code: speeds from 0 to 15.75 px.
const float SpeedSteps = 4.0;
const float SpeedCodes = 63.0;

// The dark counts below one speed code. Half floats hold every integer to 2,048, and 31 + 32 * 63 is 2,047.
const float DarkCodes = 32.0;

// A draw sees almost none of the history's light when its own is below this share of it.
const float DarkShare = 1.0 / 16.0;

// A history is kept only while the speed of its light and this draw's differ by at most this many output pixels plus a
// quarter of the larger speed: the light at a place that a moving source left keeps that source's speed.
const float SpeedSlack = 1.0;

// A surface hides the history's source when its distance is below this share of the source's. The cage bars of a
// lamp stand a few percent nearer than its bulb, and a sample that falls between them must not count as a hiding one.
const float HiddenShare = 0.9;

// The source offset in half output pixels per axis, packed as x + OffsetCodes * y from -8 to 7.5 px; NoSource where
// no tap held light or the source lies farther. Half floats hold every integer to 2,048. At render scales from 0.5 the
// taps reach a source at most 6 output pixels from the texel's center, with the push past an edge, so only the
// history's own spread puts light farther from its source, and that light has no source to keep it.
const float OffsetSteps = 2.0;
const float OffsetCodes = 32.0;
const float NoSource = -1.0;

// The brightest thresholded texel of the taps, and where it is: the motion of the light that this texel gathers.
float brightest = 0.0;
ivec2 brightestTexel = ivec2(-1);

void consider(vec3 light, ivec2 texel)
{
    float brightness = max(light.r, max(light.g, light.b));
    if (brightness > brightest)
    {
        brightest = brightness;
        brightestTexel = texel;
    }
}

// Bilinear interpolation of already thresholded source texels. Clamp each fetch to the active rectangle, which can be
// smaller than the source allocation after a render-scale change.
vec4 mappedTap(vec2 outputPosition)
{
    vec2 sourcePosition = outputPosition * vec2(bloom.scaleX, bloom.scaleY)
        - vec2(bloom.jitterX, bloom.jitterY) - 0.5;
    ivec2 first = ivec2(floor(sourcePosition));
    vec2 fraction = fract(sourcePosition);
    ivec2 last = ivec2(bloom.sourceWidth, bloom.sourceHeight) - 1;
    ivec2 ta = clamp(first, ivec2(0), last);
    ivec2 tb = clamp(first + ivec2(1, 0), ivec2(0), last);
    ivec2 tc = clamp(first + ivec2(0, 1), ivec2(0), last);
    ivec2 td = clamp(first + ivec2(1, 1), ivec2(0), last);
    vec3 a = thresholded(texelFetch(source, ta, 0).rgb);
    vec3 b = thresholded(texelFetch(source, tb, 0).rgb);
    vec3 c = thresholded(texelFetch(source, tc, 0).rgb);
    vec3 d = thresholded(texelFetch(source, td, 0).rgb);
    consider(a, ta);
    consider(b, tb);
    consider(c, tc);
    consider(d, td);
    return vec4(mix(mix(a, b, fraction.x), mix(c, d, fraction.x), fraction.y), 1.0);
}

float brightnessOf(vec3 light)
{
    return max(light.r, max(light.g, light.b));
}

// The output place of a source texel's center.
vec2 outputPlaceOf(ivec2 texel)
{
    return (vec2(texel) + 0.5 + vec2(bloom.jitterX, bloom.jitterY)) / vec2(bloom.scaleX, bloom.scaleY);
}

float packedOffset(vec2 offset)
{
    vec2 code = round(offset * OffsetSteps) + OffsetCodes / 2.0;
    if (any(lessThan(code, vec2(0.0))) || any(greaterThan(code, vec2(OffsetCodes - 1.0))))
        return NoSource;
    return code.x + OffsetCodes * code.y;
}

vec2 unpackedOffset(float code)
{
    float y = floor(code / OffsetCodes);
    return (vec2(code - OffsetCodes * y, y) - OffsetCodes / 2.0) / OffsetSteps;
}

void main()
{
    vec2 center = 2.0 * gl_FragCoord.xy;
    vec3 light = jimenez13(
        mappedTap(center + vec2(-2, -2)), mappedTap(center + vec2(0, -2)), mappedTap(center + vec2(2, -2)),
        mappedTap(center + vec2(-1, -1)), mappedTap(center + vec2(1, -1)),
        mappedTap(center + vec2(-2, 0)), mappedTap(center), mappedTap(center + vec2(2, 0)),
        mappedTap(center + vec2(-1, 1)), mappedTap(center + vec2(1, 1)),
        mappedTap(center + vec2(-2, 2)), mappedTap(center + vec2(0, 2)), mappedTap(center + vec2(2, 2))).rgb
        / float(bloom.levels);

    // The motion of the brightest texel, or of the center's texel where no texel holds light. Motion is the last
    // place minus this place, in shares of the image, without jitter.
    ivec2 lastTexel = ivec2(bloom.sourceWidth, bloom.sourceHeight) - 1;
    ivec2 texel = brightestTexel.x >= 0 ? brightestTexel
        : clamp(ivec2(floor(center * vec2(bloom.scaleX, bloom.scaleY) - vec2(bloom.jitterX, bloom.jitterY))),
            ivec2(0), lastTexel);
    vec2 motion = texelFetch(motionImage, texel, 0).xy;
    vec2 outputSize = vec2(bloom.sourceWidth, bloom.sourceHeight) / vec2(bloom.scaleX, bloom.scaleY);
    float speed = min(length(motion * outputSize), SpeedCodes / SpeedSteps);
    ivec2 levelSize = textureSize(lastHistory, 0);
    vec2 lastPlace = gl_FragCoord.xy / vec2(levelSize) + motion;

    // This draw's source: the brightest texel's place and distance, or none.
    // A texel on the active rectangle's border can hold light of a source that the edge cuts, so its source lies one
    // render pixel past the edge: a dark draw after that source has left finds it out of view.
    vec2 outward = vec2(equal(brightestTexel, lastTexel)) - vec2(equal(brightestTexel, ivec2(0)));
    vec4 source = brightestTexel.x >= 0
        ? vec4(motion, texelFetch(distanceImage, brightestTexel, 0).r,
            packedOffset(outputPlaceOf(brightestTexel) + outward / vec2(bloom.scaleX, bloom.scaleY) - center))
        : vec4(motion, 0.0, NoSource);

    vec3 result = light;
    float dark = 0.0;
    if (bloom.keepHistory != 0u && all(greaterThanEqual(lastPlace, vec2(0.0)))
        && all(lessThanEqual(lastPlace, vec2(1.0))))
    {
        vec3 last = textureLod(sampler2D(lastHistory, linearClamp), lastPlace, 0.0).rgb;
        ivec2 historyTexel = min(ivec2(lastPlace * vec2(levelSize)), levelSize - 1);
        float code = texelFetch(lastHistory, historyTexel, 0).a;
        float lastSpeedCode = floor(code / DarkCodes);
        float lastDark = code - DarkCodes * lastSpeedCode;
        float lastSpeed = lastSpeedCode / SpeedSteps;
        bool sameMotion = abs(speed - lastSpeed) <= SpeedSlack + 0.25 * max(speed, lastSpeed);
        dark = brightnessOf(light) >= DarkShare * brightnessOf(last) ? 0.0 : lastDark + 1.0;
        bool keep = sameMotion && dark <= bloom.darkLimit;
        if (keep && dark > 0.0)
        {
            // No sample of this draw saw the light. The jitter misses a source under a render pixel for a few draws in
            // a row, so the history stays while its source is in view and nothing nearer hides it. The source moved by
            // its own motion, which the source image keeps, from the last texel's center.
            vec4 lastSourceAt = texelFetch(lastSource, historyTexel, 0);
            vec2 sourcePlace = (vec2(historyTexel) + 0.5) * outputSize / vec2(levelSize)
                + unpackedOffset(lastSourceAt.a) - lastSourceAt.rg * outputSize;
            ivec2 sourceTexel = ivec2(floor(sourcePlace * vec2(bloom.scaleX, bloom.scaleY)
                - vec2(bloom.jitterX, bloom.jitterY)));
            bool inView = all(greaterThanEqual(sourceTexel, ivec2(0))) && all(lessThanEqual(sourceTexel, lastTexel));
            float distanceThere = inView ? texelFetch(distanceImage, sourceTexel, 0).r : 0.0;
            bool hidden = distanceThere > 0.0 && distanceThere < HiddenShare * lastSourceAt.b;
            keep = lastSourceAt.a != NoSource && inView && !hidden;
            if (keep)
                source = vec4(lastSourceAt.rg, lastSourceAt.b, packedOffset(sourcePlace - center));
        }
        if (keep)
            result = mix(last, light, bloom.historyWeight);
        else
            dark = 0.0;
    }
    outColor = vec4(result, 1.0);
    outHistory = vec4(result, dark + DarkCodes * round(speed * SpeedSteps));
    outSource = source;
}
