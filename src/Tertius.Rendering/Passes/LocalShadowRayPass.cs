using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>Push constants for <see cref="LocalShadowRayPass"/>: soft layer light indices and active light counts.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct LocalShadowRayPush
{
    public fixed uint LightIndices[LocalShadowRayPass.MaxSoftLights];
    public uint SoftCount;
    public uint HardCount;
}

/// <summary>
/// Hardware ray shadows for near lights in the main view (#15, #306), in <see cref="FrameGraph.Stage.DirectLight"/>
/// before key and fill and the direct pass. Runs a 4×4 Latin-square coarse pre-trace into its tile visibility image,
/// traces active lights per 8×8 tile with exact tile-AABB and 3×3-dilated visibility culling, and runs a deterministic
/// blocker-distance penumbra filter for the top <see cref="MaxSoftLights"/> sized lights.
/// </summary>
internal sealed unsafe class LocalShadowRayPass : RenderPass
{
    /// <summary>The binding of the 128-bit hard visibility mask in the G-buffer set: localShadowMask in Shaders/gbuffer_inputs.glsl.</summary>
    public const uint MaskBinding = 14;

    /// <summary>The binding of the penumbra-filtered shares in the G-buffer set: localShadowScreen in Shaders/gbuffer_inputs.glsl.</summary>
    public const uint SharesBinding = 15;

    /// <summary>The most main-view near lights held in the soft penumbra layers.</summary>
    public const int MaxSoftLights = 16;

    /// <summary>The most overflow or zero-radius main-view near lights held in the hard visibility mask.</summary>
    public const int MaxMaskLights = 128;

    /// <summary>The storage images bound in <see cref="DescriptorLayouts.LocalShadowRaySet"/>.</summary>
    public const int StorageImageCount = 5;

    private const Format MaskFormat = Format.R32G32B32A32Uint;
    private const Format HitsFormat = Format.R16Sfloat;
    private const Format SharesFormat = Format.R8Unorm;
    private const Format TilesFormat = Format.R32Uint;
    private const uint GroupSize = 8;
    private const uint CoarseTilesPerGroup = 4;

    private readonly VulkanDevice device;
    private readonly DeviceAllocator allocator;
    private readonly DescriptorLayouts layouts;
    private readonly DescriptorSet set;
    private readonly Pipeline coarse;
    private readonly Pipeline trace;
    private readonly Pipeline softFilter;
    private RenderTargets targets;
    private GpuImage mask;
    private GpuImage hits;
    private GpuImage shares;
    private GpuImage tiles;
    private GpuImage tileVis;

    public LocalShadowRayPass(
        VulkanDevice device,
        DeviceAllocator allocator,
        ShaderLibrary shaders,
        DescriptorLayouts layouts,
        RenderTargets targets
    )
    {
        this.device = device;
        this.allocator = allocator;
        this.layouts = layouts;
        this.targets = targets;
        set = layouts.AllocateLocalShadowRaySet();
        CreateImages();
        WriteDescriptors();
        coarse = new ComputePipelineDesc
        {
            Name = "local shadow coarse vis",
            Shader = "local_shadow_coarse.comp",
            Layout = layouts.LocalShadowRayLayout,
        }.Get(device, shaders);
        trace = new ComputePipelineDesc
        {
            Name = "local shadow ray trace",
            Shader = "local_shadow_trace.comp",
            Layout = layouts.LocalShadowRayLayout,
        }.Get(device, shaders);
        softFilter = new ComputePipelineDesc
        {
            Name = "local shadow soft filter",
            Shader = "local_shadow_soft_filter.comp",
            Layout = layouts.LocalShadowRayLayout,
        }.Get(device, shaders);
    }

    public override string Name => "local shadow rays";

    public override void Record(FrameContext context)
    {
        BarrierBatch barriers = context.Barriers;
        int softCount = context.Scene.SoftLocalRayLightCount;
        int hardCount = context.Scene.LocalRayLightCount;
        if (softCount == 0 && hardCount == 0)
        {
            // Keep both G-buffer storage images out of ImageLayout.Undefined when no local ray lights run.
            if (mask.State.Layout == ImageLayout.Undefined)
                barriers.Image(mask, ImageUse.StorageFragment, discard: true);
            if (shares.State.Layout == ImageLayout.Undefined)
                barriers.Image(shares, ImageUse.StorageFragment, discard: true);
            return;
        }

        barriers.Image(targets.Distance, ImageUse.SampledCompute);
        barriers.Image(targets.Normal, ImageUse.SampledCompute);
        barriers.Image(targets.BaseColor, ImageUse.SampledCompute);
        barriers.Image(targets.Shading, ImageUse.SampledCompute);

        Extent2D extent = context.Extent;
        uint groupsX = (extent.Width + GroupSize - 1) / GroupSize;
        uint groupsY = (extent.Height + GroupSize - 1) / GroupSize;

        RecordCoarseAndTrace(
            context: context,
            softCount: softCount,
            hardCount: hardCount,
            groupsX: groupsX,
            groupsY: groupsY
        );
        if (softCount > 0)
            RecordSoftFilter(context: context, softCount: softCount, groupsX: groupsX, groupsY: groupsY);

        // For the corner pass of key and fill and the direct pass, which read both as fragment-only storage images.
        barriers.Image(shares, ImageUse.StorageFragment);
        barriers.Image(mask, ImageUse.StorageFragment);
    }

    private void RecordCoarseAndTrace(FrameContext context, int softCount, int hardCount, uint groupsX, uint groupsY)
    {
        BarrierBatch barriers = context.Barriers;
        LocalShadowRayPush push = default;
        for (int i = 0; i < softCount; i++)
            push.LightIndices[i] = context.Scene.SoftLocalRayLights[i];
        push.SoftCount = (uint)softCount;
        push.HardCount = (uint)hardCount;

        barriers.Image(tileVis, ImageUse.StorageCompute, discard: true);
        context.BeginComputePass(pipeline: coarse, layout: layouts.LocalShadowRayLayout, passSet: set);
        context.Vk.CmdPushConstants(
            commandBuffer: context.CommandBuffer,
            layout: layouts.LocalShadowRayLayout,
            stageFlags: ShaderStageFlags.ComputeBit,
            offset: 0,
            size: (uint)sizeof(LocalShadowRayPush),
            pValues: &push
        );
        context.Vk.CmdDispatch(
            commandBuffer: context.CommandBuffer,
            groupCountX: (groupsX + CoarseTilesPerGroup - 1) / CoarseTilesPerGroup,
            groupCountY: (groupsY + CoarseTilesPerGroup - 1) / CoarseTilesPerGroup,
            groupCountZ: 1
        );
        context.TimeStep("coarse");

        barriers.Image(tileVis, ImageUse.StorageCompute);
        barriers.Image(hits, ImageUse.StorageCompute, discard: true);
        barriers.Image(shares, ImageUse.StorageCompute, discard: true);
        barriers.Image(tiles, ImageUse.StorageCompute, discard: true);
        barriers.Image(mask, ImageUse.StorageCompute, discard: true);
        barriers.Flush(context.Vk, context.CommandBuffer);
        context.Vk.CmdBindPipeline(context.CommandBuffer, PipelineBindPoint.Compute, trace);
        context.Vk.CmdDispatch(
            commandBuffer: context.CommandBuffer,
            groupCountX: groupsX,
            groupCountY: groupsY,
            groupCountZ: 1
        );
        context.TimeStep("trace");
    }

    private void RecordSoftFilter(FrameContext context, int softCount, uint groupsX, uint groupsY)
    {
        BarrierBatch barriers = context.Barriers;
        barriers.Image(hits, ImageUse.StorageCompute);
        barriers.Image(shares, ImageUse.StorageCompute);
        barriers.Image(tiles, ImageUse.StorageCompute);
        barriers.Flush(context.Vk, context.CommandBuffer);
        context.Vk.CmdBindPipeline(context.CommandBuffer, PipelineBindPoint.Compute, softFilter);
        context.Vk.CmdDispatch(
            commandBuffer: context.CommandBuffer,
            groupCountX: groupsX,
            groupCountY: groupsY,
            groupCountZ: (uint)softCount
        );
        context.TimeStep("filter");
    }

    /// <summary>
    /// Recreates the images at the size of <paramref name="resized"/> and rewrites the pass set and the G-buffer set's
    /// bindings. The device must be idle, and the targets resized first.
    /// </summary>
    public void Resize(RenderTargets resized)
    {
        DestroyImages();
        targets = resized;
        CreateImages();
        WriteDescriptors();
    }

    public override void Dispose() => DestroyImages();

    [MemberNotNull(nameof(mask), nameof(hits), nameof(shares), nameof(tiles), nameof(tileVis))]
    private void CreateImages()
    {
        Extent2D tileExtent = new(
            (targets.Extent.Width + GroupSize - 1) / GroupSize,
            (targets.Extent.Height + GroupSize - 1) / GroupSize
        );
        mask = GpuImage.Create(
            device: device,
            allocator: allocator,
            extent: targets.Extent,
            format: MaskFormat,
            usage: ImageUsageFlags.StorageBit,
            mipLevels: 1,
            name: "local shadow ray mask"
        );
        hits = CreateArrayImage(format: HitsFormat, extent: targets.Extent, name: "local shadow hits");
        shares = CreateArrayImage(format: SharesFormat, extent: targets.Extent, name: "local shadow shares");
        tiles = CreateArrayImage(format: TilesFormat, extent: tileExtent, name: "local shadow tiles");
        tileVis = GpuImage.Create(
            device: device,
            allocator: allocator,
            extent: tileExtent,
            format: MaskFormat,
            usage: ImageUsageFlags.StorageBit,
            mipLevels: 1,
            name: "local shadow tile vis"
        );
    }

    private void WriteDescriptors()
    {
        layouts.WriteStorageImage(set: set, binding: 0, image: mask);
        layouts.WriteStorageImage(set: set, binding: 1, image: hits);
        layouts.WriteStorageImage(set: set, binding: 2, image: shares);
        layouts.WriteStorageImage(set: set, binding: 3, image: tiles);
        layouts.WriteStorageImage(set: set, binding: 4, image: tileVis);
        layouts.WriteStorageImage(set: targets.GBufferSet, binding: MaskBinding, image: mask);
        layouts.WriteStorageImage(set: targets.GBufferSet, binding: SharesBinding, image: shares);
    }

    private GpuImage CreateArrayImage(Format format, Extent2D extent, string name) =>
        GpuImage.Create(
            device: device,
            allocator: allocator,
            extent: extent,
            format: format,
            usage: ImageUsageFlags.StorageBit,
            mipLevels: 1,
            name: name,
            arrayLayers: MaxSoftLights,
            arrayView: true
        );

    private void DestroyImages()
    {
        mask.Dispose();
        hits.Dispose();
        shares.Dispose();
        tiles.Dispose();
        tileVis.Dispose();
    }
}
