#version 460
#extension GL_EXT_samplerless_texture_functions : require
#extension GL_GOOGLE_include_directive : require
#include "bloom.glsl"
#include "bloom_threshold.glsl"

// The prefilter at the output size without jitter: Jimenez's 13 bilinear taps as 36 weighted source texels, each
// thresholded before the weighting. Under temporal upscaling, bloom_prefilter_history.frag prefilters instead.

// The weights of the 6x6 texels, times 128, row by row. They sum to 128.
const float texelWeights[36] = float[36](
    1, 1, 2, 2, 1, 1,
    1, 5, 6, 6, 5, 1,
    2, 6, 8, 8, 6, 2,
    2, 6, 8, 8, 6, 2,
    1, 5, 6, 6, 5, 1,
    1, 1, 2, 2, 1, 1);

void main()
{
    ivec2 last = ivec2(bloom.sourceWidth, bloom.sourceHeight) - 1;
    // The output pixel's center lies between source texels 2p and 2p + 1, so its taps cover texels 2p - 2 to 2p + 3.
    ivec2 first = ivec2(gl_FragCoord.xy) * 2 - 2;
    vec3 sum = vec3(0.0);
    for (int y = 0; y < 6; y++)
        for (int x = 0; x < 6; x++)
        {
            vec3 texel = texelFetch(source, clamp(first + ivec2(x, y), ivec2(0), last), 0).rgb;
            sum += texelWeights[y * 6 + x] * thresholded(texel);
        }
    // The response is at most 256. Divide before the additive up chain; half-float rounding leaves ample room.
    outColor = vec4(sum / (128.0 * float(bloom.levels)), 1.0);
}
