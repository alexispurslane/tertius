// The bloom pass (ARCHITECTURE.md, "Bloom"): every draw reads one image, the HDR image or a bloom level, through the
// linear clamp sampler (linear, clamped to the edge), and writes the next level.

#include "downsample.glsl"

layout(set = 1, binding = 0) uniform texture2D source;
layout(set = 1, binding = 1) uniform sampler linearClamp;

layout(push_constant, std430) uniform BloomPush
{
    float threshold;   // the brightness after display exposure, as the largest channel, at the center of the soft knee
    float knee;        // the half-width of the soft knee around the threshold, as a fraction of it
    uint levels;       // how many levels the up chain sums into level 0
    uint sourceWidth;
    uint sourceHeight;
    float scaleX;
    float scaleY;
    float jitterX;
    float jitterY;
    float historyWeight; // the share of this draw in the source history, 1 over the jitter cycle's phase count
    uint keepHistory;    // 0 in a draw that resets every history, which then reads none
    float darkLimit;     // the most draws in a row that may see none of the history's light before it is dropped
} bloom;

layout(location = 0) out vec4 outColor;
