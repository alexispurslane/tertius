using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// Builds the glow of the HDR image's bright light in the levels of <see cref="RenderTargets.Glow"/>, so that level 0
/// ends holding every level summed, for the tone map to add. ARCHITECTURE.md, "Bloom", gives the steps.
/// </summary>
internal sealed unsafe class BloomPass : RenderPass
{
    private readonly VulkanDevice device;
    private readonly DescriptorLayouts layouts;
    private readonly Bloom bloom;
    private readonly Pipeline prefilter;

    /// <summary>The prefilter under temporal upscaling, which also writes the source history.</summary>
    private readonly Pipeline historyPrefilter;
    private readonly Pipeline down;
    private readonly Pipeline up;

    public BloomPass(VulkanDevice device, ShaderLibrary shaders, DescriptorLayouts layouts, Bloom bloom)
    {
        this.device = device;
        this.layouts = layouts;
        this.bloom = bloom;
        prefilter = Fullscreen(shaders, "bloom_prefilter.frag", BlendMode.None);
        historyPrefilter = new GraphicsPipelineDesc
        {
            Name = "bloom_prefilter_history.frag",
            VertexShader = "fullscreen.vert",
            FragmentShader = "bloom_prefilter_history.frag",
            Layout = layouts.BloomHistoryLayout,
            ColorFormats = [RenderTargets.GlowFormat, RenderTargets.GlowFormat, RenderTargets.GlowFormat],
            Blend = BlendMode.None,
            CullMode = CullModeFlags.None,
        }.Get(device, shaders);
        down = Fullscreen(shaders, "bloom_down.frag", BlendMode.None);
        up = Fullscreen(shaders, "bloom_up.frag", BlendMode.Additive);
    }

    public override string Name => "bloom";

    public override void Record(FrameContext context)
    {
        RenderTargets targets = context.Targets;
        GpuImage[] levels = targets.Glow;
        // Under temporal upscaling the history spans one jitter cycle: each phase weighs as much as the others.
        int phases = Fsr3Upscaler.JitterPhaseCount(context.Extent.Width, targets.OutputExtent.Width);
        // The prefilter exposes original scene texels before applying this display threshold.
        var push = new BloomPushConstants
        {
            Threshold = bloom.Threshold,
            Knee = bloom.Knee,
            Levels = (uint)bloom.Levels,
            SourceWidth = context.Extent.Width,
            SourceHeight = context.Extent.Height,
            ScaleX = context.Extent.Width / (float)targets.OutputExtent.Width,
            ScaleY = context.Extent.Height / (float)targets.OutputExtent.Height,
            JitterX = context.Scene.Constants.RenderParams.Y,
            JitterY = context.Scene.Constants.RenderParams.Z,
            HistoryWeight = 1f / phases,
            KeepHistory = context.History.Reset ? 0u : 1u,
            DarkLimit = phases / 2,
        };
        // Both layouts have the same push constant range, so the constants serve every draw of the pass.
        context.Vk.CmdPushConstants(
            commandBuffer: context.CommandBuffer,
            layout: layouts.BloomLayout,
            stageFlags: ShaderStageFlags.FragmentBit,
            offset: 0,
            size: (uint)sizeof(BloomPushConstants),
            pValues: &push
        );

        if (targets.GlowHistory.Length == 0)
            Draw(
                context: context,
                pipeline: prefilter,
                sources: [targets.Hdr],
                sets: [targets.GlowSources[0]],
                outputs: [levels[0]],
                add: false
            );
        else
        {
            int parity = context.History.Parity;
            Draw(
                context: context,
                pipeline: historyPrefilter,
                sources:
                [
                    targets.Hdr,
                    targets.GlowHistory[1 - parity],
                    targets.Motion,
                    targets.GlowHistorySource[1 - parity],
                    targets.Distance,
                    targets.Emissive,
                    targets.Normal,
                ],
                sets: [targets.GlowSources[0], targets.GlowHistorySets[parity]],
                outputs: [levels[0], targets.GlowHistory[parity], targets.GlowHistorySource[parity]],
                add: false
            );
        }
        for (int i = 1; i < levels.Length; i++)
            Draw(
                context: context,
                pipeline: down,
                sources: [levels[i - 1]],
                sets: [targets.GlowSources[i]],
                outputs: [levels[i]],
                add: false
            );
        // From the smallest level up, so that each level adds a level that already holds every smaller one.
        for (int i = levels.Length - 2; i >= 0; i--)
            Draw(
                context: context,
                pipeline: up,
                sources: [levels[i + 1]],
                sets: [targets.GlowSources[i + 2]],
                outputs: [levels[i]],
                add: true
            );
    }

    /// <summary>
    /// One fullscreen draw into <paramref name="outputs"/>, color attachments 0 on, that reads
    /// <paramref name="sources"/> through <paramref name="sets"/>, sets 1 on. With <paramref name="add"/>, the draw
    /// blends into what the outputs hold; otherwise it replaces every pixel. Every output has the size of the first.
    /// </summary>
    private void Draw(
        FrameContext context,
        Pipeline pipeline,
        ReadOnlySpan<GpuImage> sources,
        ReadOnlySpan<DescriptorSet> sets,
        ReadOnlySpan<GpuImage> outputs,
        bool add
    )
    {
        Vk vk = context.Vk;
        CommandBuffer commandBuffer = context.CommandBuffer;
        context.Barriers.Buffer(context.Exposure.Buffer, BufferUse.ShaderRead);
        foreach (GpuImage source in sources)
            context.Barriers.Image(source, ImageUse.SampledFragment);
        foreach (GpuImage output in outputs)
            context.Barriers.Image(output, ImageUse.ColorAttachment, discard: !add);
        context.Barriers.Flush(vk, commandBuffer);

        RenderingAttachmentInfo* colors = stackalloc RenderingAttachmentInfo[outputs.Length];
        for (int i = 0; i < outputs.Length; i++)
            colors[i] = new RenderingAttachmentInfo
            {
                SType = StructureType.RenderingAttachmentInfo,
                ImageView = outputs[i].View,
                ImageLayout = ImageLayout.ColorAttachmentOptimal,
                LoadOp = add ? AttachmentLoadOp.Load : AttachmentLoadOp.DontCare,
                StoreOp = AttachmentStoreOp.Store,
            };
        Extent2D extent = outputs[0].Extent;
        var rendering = new RenderingInfo
        {
            SType = StructureType.RenderingInfo,
            RenderArea = new(new Offset2D(0, 0), extent),
            LayerCount = 1,
            ColorAttachmentCount = (uint)outputs.Length,
            PColorAttachments = colors,
        };

        vk.CmdBeginRendering(commandBuffer, &rendering);
        vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, pipeline);
        DescriptorSet* bound = stackalloc DescriptorSet[sets.Length + 1];
        bound[0] = context.Frame.FrameSet;
        sets.CopyTo(new Span<DescriptorSet>(bound + 1, sets.Length));
        vk.CmdBindDescriptorSets(
            commandBuffer: commandBuffer,
            pipelineBindPoint: PipelineBindPoint.Graphics,
            layout: sets.Length > 1 ? layouts.BloomHistoryLayout : layouts.BloomLayout,
            firstSet: 0,
            descriptorSetCount: (uint)sets.Length + 1,
            pDescriptorSets: bound,
            dynamicOffsetCount: 0,
            pDynamicOffsets: null
        );

        var viewport = new Viewport(x: 0, y: 0, width: extent.Width, height: extent.Height, minDepth: 0, maxDepth: 1);
        var scissor = new Rect2D(new Offset2D(0, 0), extent);
        vk.CmdSetViewport(commandBuffer: commandBuffer, firstViewport: 0, viewportCount: 1, pViewports: &viewport);
        vk.CmdSetScissor(commandBuffer: commandBuffer, firstScissor: 0, scissorCount: 1, pScissors: &scissor);

        vk.CmdDraw(commandBuffer: commandBuffer, vertexCount: 3, instanceCount: 1, firstVertex: 0, firstInstance: 0);
        vk.CmdEndRendering(commandBuffer);
    }

    /// <summary>A pipeline of one fullscreen triangle into an HDR image, named after its fragment shader.</summary>
    private Pipeline Fullscreen(ShaderLibrary shaders, string fragmentShader, BlendMode blend) =>
        new GraphicsPipelineDesc
        {
            Name = fragmentShader,
            VertexShader = "fullscreen.vert",
            FragmentShader = fragmentShader,
            Layout = layouts.BloomLayout,
            ColorFormats = [RenderTargets.GlowFormat],
            Blend = blend,
            CullMode = CullModeFlags.None,
        }.Get(device, shaders);
}
