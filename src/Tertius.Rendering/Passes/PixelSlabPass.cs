using System.Diagnostics;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// The pixel slab pass, under <see cref="ScreenTrace"/> (https://github.com/alexispurslane/tertius/wiki/back-face-depth-layer, "The model"): one dispatch of
/// pixel_slab.comp writes each pixel's slab into <see cref="RenderTargets.Slabs"/>, from the pixel's surface, which the
/// distance target and the normals target's geometric normals give, and the back share of <see cref="BackFacePass"/>.
/// Contact occlusion reads the slabs.
/// </summary>
internal sealed unsafe class PixelSlabPass(VulkanDevice device, ShaderLibrary shaders, DescriptorLayouts layouts)
    : RenderPass
{
    /// <summary>The width and the height of a workgroup, the shader's local size.</summary>
    private const uint GroupSize = 8;

    private readonly Pipeline pipeline = new ComputePipelineDesc
    {
        Name = "pixel slabs",
        Shader = "pixel_slab.comp",
        Layout = layouts.PixelSlabLayout,
    }.Get(device, shaders);

    public override string Name => "pixel slabs";

    public override void Record(FrameContext context)
    {
        RenderTargets targets = context.Targets;
        GpuImage slabs = targets.Slabs ?? throw new UnreachableException("The screen tracer's targets hold the slabs.");
        DescriptorSet set =
            targets.SlabSet ?? throw new UnreachableException("The screen tracer's targets hold the slab set.");
        context.Barriers.Image(targets.Distance, ImageUse.SampledCompute);
        context.Barriers.Image(targets.Normal, ImageUse.SampledCompute);
        context.Barriers.Image(
            targets.BackShare ?? throw new UnreachableException("The screen tracer's targets hold the back share."),
            ImageUse.SampledCompute
        );
        // Discards the last frame's slabs, after the last frame's reads of them.
        context.Barriers.Image(slabs, ImageUse.StorageCompute, discard: true);
        context.BindSceneSets(PipelineBindPoint.Compute, layouts.PixelSlabLayout);

        Vk vk = context.Vk;
        CommandBuffer commandBuffer = context.CommandBuffer;
        context.Barriers.Flush(vk, commandBuffer);
        vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Compute, pipeline);
        vk.CmdBindDescriptorSets(
            commandBuffer: commandBuffer,
            pipelineBindPoint: PipelineBindPoint.Compute,
            layout: layouts.PixelSlabLayout,
            firstSet: 3,
            descriptorSetCount: 1,
            pDescriptorSets: &set,
            dynamicOffsetCount: 0,
            pDynamicOffsets: null
        );
        vk.CmdDispatch(
            commandBuffer: commandBuffer,
            groupCountX: (slabs.Extent.Width + GroupSize - 1) / GroupSize,
            groupCountY: (slabs.Extent.Height + GroupSize - 1) / GroupSize,
            groupCountZ: 1
        );
    }
}
