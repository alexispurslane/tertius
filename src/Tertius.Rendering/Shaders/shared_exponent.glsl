// RGB in one 32-bit word with a shared exponent (the RGB9E5 layout of VK_FORMAT_E5B9G9R9_UFLOAT_PACK32): 9 bits of
// mantissa per channel and 5 bits of exponent. It holds 0 to SharedExponentMax with about 0.2% to 0.4% precision, enough
// for a light that a temporal filter blends. The screen probes' history keeps the probes' reflection in it, beside the
// diffuse irradiance in full floats, so that a pixel's record stays 16 bytes (screen_probe_temporal.comp).
#ifndef TERTIUS_SHARED_EXPONENT_GLSL
#define TERTIUS_SHARED_EXPONENT_GLSL

// The largest value that the layout holds: (2^9 - 1) / 2^9 * 2^16.
const float SharedExponentMax = 65408.0;

// The packed word of rgb, each channel clamped to 0 to SharedExponentMax and rounded to the nearest step.
uint packSharedExponent(vec3 rgb)
{
    vec3 c = clamp(rgb, vec3(0.0), vec3(SharedExponentMax));
    float largest = max(c.r, max(c.g, c.b));
    int exponent = largest > 0.0 ? max(-16, int(floor(log2(largest)))) + 16 : 0;
    float step = exp2(float(exponent - 24));
    if (floor(largest / step + 0.5) >= 512.0)
    {
        exponent++;
        step *= 2.0;
    }
    uvec3 m = uvec3(min(floor(c / step + 0.5), vec3(511.0)));
    return m.r | (m.g << 9) | (m.b << 18) | (uint(exponent) << 27);
}

// The packed word of rgb, each channel clamped as packSharedExponent clamps it and rounded at random (#378): down or up to
// a neighbouring step, up with a chance equal to its distance from the step below, in steps. The word's mean over the
// random bits is then rgb itself. A history that blends a small share of each frame into a word rounded to the nearest
// step keeps its old word while the blend moves it by less than half a step, and so stalls away from its light. One
// random number, the top 24 bits of `random`, rounds all three channels, so their rounding errors move together and
// change the hue less than three numbers would, though two channels can still round apart. The exponent does not depend
// on that number: a largest channel above 511 steps takes the next exponent, where it lies just under 256 steps and no
// rounding can carry it past 511. Were the number to choose the exponent too, only its high values would take the
// coarser step, and the other channels' means would leave their light by up to half a step.
uint packSharedExponentRandomly(vec3 rgb, uint random)
{
    vec3 c = clamp(rgb, vec3(0.0), vec3(SharedExponentMax));
    float largest = max(c.r, max(c.g, c.b));
    int exponent = largest > 0.0 ? max(-16, int(floor(log2(largest)))) + 16 : 0;
    float step = exp2(float(exponent - 24));
    if (largest / step > 511.0)
    {
        exponent++;
        step *= 2.0;
    }
    float u = float(random >> 8) * (1.0 / 16777216.0);
    uvec3 m = uvec3(min(floor(c / step + u), vec3(511.0)));
    return m.r | (m.g << 9) | (m.b << 18) | (uint(exponent) << 27);
}

// The rgb of a packed word.
vec3 unpackSharedExponent(uint word)
{
    uvec3 m = uvec3(word, word >> 9, word >> 18) & 0x1FFu;
    return vec3(m) * exp2(float(int(word >> 27) - 24));
}

#endif
