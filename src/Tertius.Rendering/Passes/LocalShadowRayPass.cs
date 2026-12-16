using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>Push constants for <see cref="LocalShadowRayPass"/>: soft layer light indices, counts, and tile tables.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct LocalShadowRayPush
{
    public fixed uint LightIndices[LocalShadowRayPass.MaxSoftLights];
    public uint SoftCount;
    public uint HardCount;
    public ulong TileOcc;
    public ulong PrevFullOcc;
    public ulong CurrFullOcc;
    public ulong StationaryHardMask;
    public uint StationarySoftMask;
    public uint QueenFrame;
}

/// <summary>
/// Hardware ray shadows for near lights in the main view (#15, #306), in <see cref="FrameGraph.Stage.DirectLight"/>
/// before key and fill and the direct pass. Runs a 4×4 Latin-square coarse pre-trace into its tile visibility image,
/// traces active lights per 8×8 tile with exact tile-AABB and 3×3-dilated visibility culling (plus rotating 8-Queens
/// unoccluded-tile certification on the first 32 lanes, guarded by previous-frame full 64-pixel tile occlusion), and
/// runs a deterministic blocker-distance penumbra filter for the top <see cref="MaxSoftLights"/> sized lights.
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

    private const int MaxTrackedHardLights = 64;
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
    private readonly GpuBuffer[] tileOcc = new GpuBuffer[2];
    private readonly GpuBuffer[] fullTileOcc = new GpuBuffer[2];

    private readonly GpuLight[] committedSoft = new GpuLight[MaxSoftLights];
    private readonly GpuLight[] pendingSoft = new GpuLight[MaxSoftLights];
    private readonly GpuLight[] committedHard = new GpuLight[MaxTrackedHardLights];
    private readonly GpuLight[] pendingHard = new GpuLight[MaxTrackedHardLights];
    private int committedSoftCount;
    private int pendingSoftCount;
    private ulong committedHardValid;
    private ulong pendingHardValid;
    private Quaternion committedCameraRotation;
    private Quaternion pendingCameraRotation;
    private Extent2D committedExtent;
    private Extent2D pendingExtent;
    private bool hasCommittedHistory;
    private bool pendingRan;

    private RenderTargets targets;
    private GpuImage mask;
    private GpuImage hits;
    private GpuImage shares;
    private GpuImage tiles;
    private GpuImage tileVis;
    private ulong tileCount;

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

    /// <summary>Whether the last recorded frame bound previous-frame full-tile occlusion history. A test hook.</summary>
    internal bool LastUsedPrevFullOcc { get; private set; }

    public override void Prepare(FrameContext context) => pendingRan = false;

    public override void Record(FrameContext context)
    {
        BarrierBatch barriers = context.Barriers;
        int softCount = context.Scene.SoftLocalRayLightCount;
        int hardCount = context.Scene.LocalRayLightCount;
        if (softCount == 0 && hardCount == 0)
        {
            LastUsedPrevFullOcc = false;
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

        barriers.Image(shares, ImageUse.StorageFragment);
        barriers.Image(mask, ImageUse.StorageFragment);
        pendingRan = true;
    }

    public override void Drew()
    {
        if (!pendingRan)
        {
            hasCommittedHistory = false;
            return;
        }
        pendingSoft.AsSpan(0, pendingSoftCount).CopyTo(committedSoft);
        committedSoftCount = pendingSoftCount;
        pendingHard.AsSpan().CopyTo(committedHard);
        committedHardValid = pendingHardValid;
        committedCameraRotation = pendingCameraRotation;
        committedExtent = pendingExtent;
        hasCommittedHistory = true;
    }

    private void RecordCoarseAndTrace(FrameContext context, int softCount, int hardCount, uint groupsX, uint groupsY)
    {
        BarrierBatch barriers = context.Barriers;
        int parity = context.History.Parity;
        (uint statSoft, ulong statHard, bool canUsePrevOcc) = StageAndClassifyStationaryLights(
            context: context,
            softCount: softCount,
            hardCount: hardCount
        );
        LastUsedPrevFullOcc = canUsePrevOcc;

        LocalShadowRayPush push = default;
        for (int i = 0; i < softCount; i++)
            push.LightIndices[i] = context.Scene.SoftLocalRayLights[i];
        push.SoftCount = (uint)softCount;
        push.HardCount = (uint)hardCount;
        push.TileOcc = tileOcc[parity].Address;
        push.PrevFullOcc = canUsePrevOcc ? fullTileOcc[1 - parity].Address : 0UL;
        push.CurrFullOcc = fullTileOcc[parity].Address;
        push.StationaryHardMask = statHard;
        push.StationarySoftMask = statSoft;
        push.QueenFrame = context.History.NoiseIndex & 7u;

        barriers.Image(tileVis, ImageUse.StorageCompute, discard: true);
        barriers.Buffer(tileOcc[parity], BufferUse.ComputeWrite);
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
        barriers.Buffer(tileOcc[parity], BufferUse.ComputeRead);
        if (canUsePrevOcc)
            barriers.Buffer(fullTileOcc[1 - parity], BufferUse.ComputeRead);
        barriers.Buffer(fullTileOcc[parity], BufferUse.ComputeWrite);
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

    private (uint SoftMask, ulong HardMask, bool ValidPrev) StageAndClassifyStationaryLights(
        FrameContext context,
        int softCount,
        int hardCount
    )
    {
        StagePendingLights(scene: context.Scene, extent: context.Extent, softCount: softCount, hardCount: hardCount);
        if (ReusableOcclusionHistoryEye(context) is not { } prevEye)
            return (0u, 0UL, false);

        uint softMask = ClassifyStationarySoft(softCount, prevEye);
        ulong hardMask = ClassifyStationaryHard(hardCount, prevEye);
        return (softMask, hardMask, true);
    }

    private void StagePendingLights(PreparedScene scene, Extent2D extent, int softCount, int hardCount)
    {
        ReadOnlySpan<PreparedLight> lights = scene.Lights.AsSpan(0, scene.LightCount);
        pendingSoftCount = softCount;
        for (int l = 0; l < softCount; l++)
            pendingSoft[l] = GpuLight.From(lights[(int)scene.SoftLocalRayLights[l]]);

        pendingHardValid = 0UL;
        if (hardCount is > 0 and <= MaxTrackedHardLights)
        {
            for (int i = 0; i < lights.Length; i++)
            {
                var gl = GpuLight.From(lights[i]);
                if (
                    gl.Shadow.X == GpuLight.LocalRayShadowSlot
                    && gl.Shadow.Z == 0u
                    && gl.Shadow.Y < MaxTrackedHardLights
                )
                {
                    pendingHard[gl.Shadow.Y] = gl;
                    pendingHardValid |= 1UL << (int)gl.Shadow.Y;
                }
            }
        }
        pendingCameraRotation = scene.Camera.Rotation;
        pendingExtent = extent;
    }

    private Vector3? ReusableOcclusionHistoryEye(FrameContext context)
    {
        PreparedScene scene = context.Scene;
        if (
            context.History.Reset
            || !hasCommittedHistory
            || context.Extent.Width != committedExtent.Width
            || context.Extent.Height != committedExtent.Height
            || scene.Constants.PreviousTurn.W < 0.9999f
        )
            return null;

        Vector4 pe = scene.Constants.PreviousEye;
        var prevEye = new Vector3(pe.X, pe.Y, pe.Z);
        float dotQ = Math.Clamp(MathF.Abs(Quaternion.Dot(committedCameraRotation, pendingCameraRotation)), 0f, 1f);
        float sinHalf = MathF.Sqrt(MathF.Max(0f, 1f - dotQ * dotQ));
        float pixelAngle = MathF.Max(scene.Camera.PixelAngle, 1e-5f);
        return (2f * sinHalf + prevEye.Length() / 1.5f) / pixelAngle <= 6.5f ? prevEye : null;
    }

    private uint ClassifyStationarySoft(int softCount, Vector3 prevEye)
    {
        uint softMask = 0u;
        int compareSoft = Math.Min(softCount, committedSoftCount);
        for (int l = 0; l < compareSoft; l++)
            if (SameWorldLight(prev: in committedSoft[l], curr: in pendingSoft[l], prevEye: prevEye))
                softMask |= 1u << l;
        return softMask;
    }

    private ulong ClassifyStationaryHard(int hardCount, Vector3 prevEye)
    {
        if (hardCount is <= 0 or > MaxTrackedHardLights)
            return 0UL;
        ulong hardMask = 0UL;
        ulong both = pendingHardValid & committedHardValid;
        for (int b = 0; b < MaxTrackedHardLights; b++)
            if (
                ((both >> b) & 1UL) != 0UL
                && SameWorldLight(prev: in committedHard[b], curr: in pendingHard[b], prevEye: prevEye)
            )
                hardMask |= 1UL << b;
        return hardMask;
    }

    private static bool SameWorldLight(in GpuLight prev, in GpuLight curr, Vector3 prevEye)
    {
        if (MathF.Abs(prev.IntensityKind.W - curr.IntensityKind.W) > 0.1f)
            return false;
        if (MathF.Abs(prev.PositionReach.W - curr.PositionReach.W) > 1e-2f)
            return false;
        if (MathF.Abs(prev.SpotRadius.Y - curr.SpotRadius.Y) > 1e-4f)
            return false;
        Vector3 expectedPos = new Vector3(prev.PositionReach.X, prev.PositionReach.Y, prev.PositionReach.Z) + prevEye;
        var currPos = new Vector3(curr.PositionReach.X, curr.PositionReach.Y, curr.PositionReach.Z);
        if (Vector3.DistanceSquared(expectedPos, currPos) > 1e-4f)
            return false;
        if (Vector4.DistanceSquared(prev.DirectionCosOuter, curr.DirectionCosOuter) > 1e-5f)
            return false;
        if (Vector4.DistanceSquared(prev.HalfHeight, curr.HalfHeight) > 1e-5f)
            return false;
        return true;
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

    /// <summary>Rebuilds screen-sized local shadow images and tile buffers for <paramref name="resized"/> after device idle.</summary>
    public void Resize(RenderTargets resized)
    {
        DestroyImages();
        targets = resized;
        hasCommittedHistory = false;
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
        tileCount = Math.Max(1UL, (ulong)tileExtent.Width * tileExtent.Height);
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
        for (int i = 0; i < 2; i++)
        {
            tileOcc[i] = GpuBuffer.Create(
                device: device,
                allocator: allocator,
                size: tileCount * 16UL,
                usage: BufferUsageFlags.StorageBufferBit | BufferUsageFlags.ShaderDeviceAddressBit,
                memoryUsage: MemoryUsage.GpuOnly,
                name: $"local shadow tile occ {i}"
            );
            fullTileOcc[i] = GpuBuffer.Create(
                device: device,
                allocator: allocator,
                size: tileCount * 16UL,
                usage: BufferUsageFlags.StorageBufferBit | BufferUsageFlags.ShaderDeviceAddressBit,
                memoryUsage: MemoryUsage.GpuOnly,
                name: $"local shadow full tile occ {i}"
            );
        }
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
        tileOcc[0].Dispose();
        tileOcc[1].Dispose();
        fullTileOcc[0].Dispose();
        fullTileOcc[1].Dispose();
    }
}
