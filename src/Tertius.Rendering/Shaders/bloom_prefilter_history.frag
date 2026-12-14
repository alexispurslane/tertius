#version 460
#extension GL_EXT_samplerless_texture_functions : require
#extension GL_GOOGLE_include_directive : require
#include "bloom.glsl"
#include "bloom_threshold.glsl"

// The prefilter under temporal upscaling (ARCHITECTURE.md, "Bloom", issue #6). Each of Jimenez's 13 taps maps output
// coordinates into this draw's jittered source and interpolates four thresholded texels. One draw sees a source under a
// render pixel only in some phases of the jitter cycle, so the level blends this draw into the source history, the last
// draw's level 0 before the up chain, moved by the motion of its light's source. A history texel's alpha holds how many
// draws in a row saw almost none of its light. Its source image holds where that light's source is: rg the source's
// motion, b its distance from the eye and a the offset from the texel to it.

layout(set = 2, binding = 0) uniform texture2D lastHistory;
layout(set = 2, binding = 1) uniform texture2D motionImage;
layout(set = 2, binding = 2) uniform texture2D lastSource;
layout(set = 2, binding = 3) uniform texture2D distanceImage; // the G-buffer distance to the eye, 0 for sky

layout(location = 1) out vec4 outHistory;
layout(location = 2) out vec4 outSource;

// A draw sees almost none of the history's light when its own is below this share of it. A source texel's neighbour
// holds the same source when its light is at least this share of the source texel's.
const float DarkShare = 1.0 / 16.0;

// A draw that sees the history's light keeps the history only while the motion of this draw's source and that of the
// history's differ by at most MotionSlack output pixels a draw plus MotionShare of the faster one: otherwise a
// different light has come to this place.
const float MotionSlack = 0.25;
const float MotionShare = 0.125;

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

// Whether the source of the brightest texel is wide: three of its four neighbours hold the same source. A compact
// source over the samples of three neighbours spans at least a render pixel in both axes, so every draw's samples see
// it. Only a narrower source can the jitter miss, and only its light needs the history. A wide source's light is this
// draw's alone, so a reflection or a particle, whose motion is not its surface's, leaves no trail.
const ivec2 Neighbours[4] = ivec2[4](ivec2(-1, 0), ivec2(1, 0), ivec2(0, -1), ivec2(0, 1));

bool wideSource(ivec2 texel)
{
    ivec2 lastTexel = ivec2(bloom.sourceWidth, bloom.sourceHeight) - 1;
    int same = 0;
    for (int i = 0; i < 4; i++)
    {
        ivec2 neighbour = texel + Neighbours[i];
        if (all(greaterThanEqual(neighbour, ivec2(0))) && all(lessThanEqual(neighbour, lastTexel))
            && brightnessOf(thresholded(texelFetch(source, neighbour, 0).rgb)) >= DarkShare * brightest)
            same++;
    }
    return same >= 3;
}

// Of the four texels of the last draw's history that a bilinear read at place blends, the one whose light weighs most
// in it, or the nearest where none holds light: the dark count and the source kept with that texel go with the light
// that the read takes. The texel that holds the place would put the light of a halo's edge with the state of the texel
// beyond it, where no source was.
ivec2 heaviestTexel(vec2 place, ivec2 levelSize)
{
    vec2 position = place * vec2(levelSize) - 0.5;
    ivec2 first = ivec2(floor(position));
    vec2 fraction = position - vec2(first);
    ivec2 heaviest = ivec2(0);
    float heaviestWeight = -1.0;
    for (int i = 0; i < 4; i++)
    {
        ivec2 corner = ivec2(i & 1, i >> 1);
        ivec2 texel = clamp(first + corner, ivec2(0), levelSize - 1);
        vec2 share = mix(1.0 - fraction, fraction, vec2(corner));
        float weight = share.x * share.y * (brightnessOf(texelFetch(lastHistory, texel, 0).rgb) + 1e-6);
        if (weight > heaviestWeight)
        {
            heaviestWeight = weight;
            heaviest = texel;
        }
    }
    return heaviest;
}

// Whether two motions, in shares of the image a draw, are one light's.
bool sameMotion(vec2 a, vec2 b, vec2 outputSize)
{
    float faster = max(length(a * outputSize), length(b * outputSize));
    return length((a - b) * outputSize) <= MotionSlack + MotionShare * faster;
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

// Where the source kept with a history texel stands in this draw, in output pixels: its place in the last draw moved
// by its own motion.
vec2 movedSourcePlace(ivec2 historyTexel, vec4 kept, vec2 outputSize, ivec2 levelSize)
{
    return (vec2(historyTexel) + 0.5) * outputSize / vec2(levelSize) + unpackedOffset(kept.a) - kept.rg * outputSize;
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
    bool seen = brightestTexel.x >= 0;
    ivec2 texel = seen ? brightestTexel
        : clamp(ivec2(floor(center * vec2(bloom.scaleX, bloom.scaleY) - vec2(bloom.jitterX, bloom.jitterY))),
            ivec2(0), lastTexel);
    vec2 motion = texelFetch(motionImage, texel, 0).xy;
    vec2 outputSize = vec2(bloom.sourceWidth, bloom.sourceHeight) / vec2(bloom.scaleX, bloom.scaleY);
    ivec2 levelSize = textureSize(lastHistory, 0);
    vec2 here = gl_FragCoord.xy / vec2(levelSize);
    bool wide = seen && wideSource(brightestTexel);

    // This draw's source: the brightest texel's place and distance, or none.
    // A texel on the active rectangle's border can hold light of a source that the edge cuts, so its source lies one
    // render pixel past the edge: a dark draw after that source has left finds it out of view.
    vec2 outward = vec2(equal(brightestTexel, lastTexel)) - vec2(equal(brightestTexel, ivec2(0)));
    vec4 source = seen && !wide
        ? vec4(motion, texelFetch(distanceImage, brightestTexel, 0).r,
            packedOffset(outputPlaceOf(brightestTexel) + outward / vec2(bloom.scaleX, bloom.scaleY) - center))
        : vec4(motion, 0.0, NoSource);

    vec3 result = light;
    float dark = 0.0;
    if (bloom.keepHistory != 0u && !wide)
    {
        vec2 lastPlace = here + motion;
        ivec2 historyTexel = heaviestTexel(lastPlace, levelSize);
        vec3 last = textureLod(sampler2D(lastHistory, linearClamp), lastPlace, 0.0).rgb;
        vec4 lastSourceAt = texelFetch(lastSource, historyTexel, 0);
        if (brightnessOf(light) < DarkShare * brightnessOf(last) || !seen)
        {
            // This draw's samples saw little of the history's light here, so this draw's motion need not be that
            // light's: the light that comes here moved with its own source. Of the sources kept at the last texel and
            // at the texels two away, which the light of a source that moves up to about 4 px a draw left, the one
            // whose moved place is nearest gives the motion, and the history is read where its light was.
            vec2 sourceMotion = lastSourceAt.rg;
            float nearest = lastSourceAt.a != NoSource
                ? distance(movedSourcePlace(historyTexel, lastSourceAt, outputSize, levelSize), center) : 1e9;
            for (int i = 0; i < 4; i++)
            {
                ivec2 candidateTexel = clamp(historyTexel + 2 * Neighbours[i], ivec2(0), levelSize - 1);
                vec4 candidate = texelFetch(lastSource, candidateTexel, 0);
                float away = distance(movedSourcePlace(candidateTexel, candidate, outputSize, levelSize), center);
                if (candidate.a != NoSource && away < nearest)
                {
                    nearest = away;
                    sourceMotion = candidate.rg;
                }
            }
            lastPlace = here + sourceMotion;
            historyTexel = heaviestTexel(lastPlace, levelSize);
            last = textureLod(sampler2D(lastHistory, linearClamp), lastPlace, 0.0).rgb;
            lastSourceAt = texelFetch(lastSource, historyTexel, 0);
        }
        dark = brightnessOf(light) >= DarkShare * brightnessOf(last)
            ? 0.0 : texelFetch(lastHistory, historyTexel, 0).a + 1.0;
        bool keep = all(greaterThanEqual(lastPlace, vec2(0.0))) && all(lessThanEqual(lastPlace, vec2(1.0)))
            && dark <= bloom.darkLimit;
        if (keep && dark == 0.0)
            keep = sameMotion(motion, lastSourceAt.rg, outputSize);
        else if (keep)
        {
            // No sample of this draw saw the light. The jitter misses a source under a render pixel for a few draws in
            // a row, so the history stays while its source is in view and nothing nearer hides it. The source moved by
            // its own motion from the last texel's center.
            vec2 sourcePlace = movedSourcePlace(historyTexel, lastSourceAt, outputSize, levelSize);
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
    outHistory = vec4(result, dark);
    outSource = source;
}
