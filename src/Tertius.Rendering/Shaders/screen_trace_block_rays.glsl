// The block rays of one kind of the screen tracer (https://github.com/alexispurslane/tertius/wiki/temporal-renderer, section 6): each 2 × 2 block's ray from
// its chosen pixel, with the ray's setup, its trace and its light in one invocation (decision 40), into the block's record.
// screen_trace_own_rays.comp traces the listed pixels' own rays. The two stay separate shaders, so that neither pipeline
// binds the other's records and the own dispatch needs no barrier after the block dispatch.
#ifndef TERTIUS_SCREEN_TRACE_BLOCK_RAYS_GLSL
#define TERTIUS_SCREEN_TRACE_BLOCK_RAYS_GLSL

#extension GL_GOOGLE_include_directive : require
#include "screen_trace.glsl"

// 8 × 8 blocks per workgroup.
layout(local_size_x = 8, local_size_y = 8) in;

void main()
{
    ivec2 block = ivec2(gl_GlobalInvocationID.xy);
    if (any(greaterThanEqual(block, ivec2(ceil(frame.viewport.xy * 0.5)))))
        return;
    ivec2 chosen;
    TracingPixel p;
    RayRecord record = noRay();
    bool hasChosen = chosenPixelOf(block, chosen, p);
    if (any(notEqual(trace.blockSenders, uvec2(0u))))
        BlockSenderTable(trace.blockSenders).senders[blockSenderIndex(block)] = hasChosen
            ? packBlockSender(chosen, p)
            : uvec4(0u);
    if (hasChosen)
        record = recordOf(traceFrom(chosen, block, p));
    imageStore(blockLight, block, record.light);
    imageStore(blockRay, block, record.ray);
}

#endif
