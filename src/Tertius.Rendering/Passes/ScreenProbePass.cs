using System.Numerics;
using System.Runtime.InteropServices;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>The push constants of every screen probe dispatch, as screen_probe.glsl reads them: 120 bytes.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct ScreenProbePush
{
    public ulong TopLevel;
    public ulong Instances;
    public ulong ProbeRecords;
    public ulong Radiance;
    public ulong Filtered;
    public ulong Harmonics;
    public ulong PixelLight;
    public ulong LastHistory;
    public ulong History;
    public ulong LastRecords;
    public ulong LastRadiance;
    public uint ProbesX;
    public uint ProbesY;
    public uint FrameIndex;
    public uint Step;
    public ulong LastCounts;
    public ulong Counts;
}

/// <summary>
/// The screen probe gather (issue #223, docs/research/issue-223/README.md): global illumination from probes on the
/// screen that trace hardware rays, after the design of Unreal Engine 5's Lumen as its SIGGRAPH talks describe it. It is
/// the renderer's diffuse light under <see cref="RendererOptions.ScreenProbes"/>.
/// </summary>
/// <remarks>
/// <para>The pass records seven steps, each a compute dispatch, with a timestamp after each under step timestamps:</para>
/// <list type="number">
/// <item>placement (screen_probe_place.comp): a probe on one pixel of each tile of 16 × 16 render pixels;</item>
/// <item>rays (screen_probe_trace.comp): 64 rays per probe, one per cell of its octahedral map, each hit lit like a pixel
/// (ray_hit.glsl);</item>
/// <item>the spatial filter (screen_probe_filter.comp), <see cref="FilterPasses"/> passes over the probes;</item>
/// <item>the spherical harmonics (screen_probe_harmonics.comp);</item>
/// <item>the integration per pixel (screen_probe_integrate.comp);</item>
/// <item>the temporal filter per pixel (screen_probe_temporal.comp), whose history the composite reads through
/// <see cref="GpuFrameConstants.ScreenProbes"/>.</item>
/// </list>
/// <para>
/// Every buffer is a device address in the push constants, sized for the targets' largest extent. The probe records and
/// the pixel histories alternate by the parity of the drawn frames.
/// </para>
/// </remarks>
internal sealed unsafe class ScreenProbePass : RenderPass
{
    /// <summary>The side of a probe's tile, in render pixels.</summary>
    public const int Tile = 16;

    /// <summary>The cells of a probe.</summary>
    public const int Cells = 64;

    /// <summary>
    /// The half side, in m, of the box around the eye in which the probes keep the lights off the screen (<see cref="KeepsLight"/>).
    /// The probes' rays hit surfaces off the screen near the camera, so the lights that reach those surfaces must stay in
    /// the frame. 9.5 m, the half side of the box that the light volume kept its lights for before its removal (issue #226).
    /// </summary>
    public const float KeptLightHalfSide = 9.5f;

    /// <summary>
    /// Whether the batcher keeps a light for the probes' hits: whether its reach sphere, at camera-relative
    /// <paramref name="center"/> with <paramref name="radius"/> in m, comes within <see cref="KeptLightHalfSide"/> of the
    /// eye along every axis.
    /// </summary>
    public static bool KeepsLight(Vector3 center, float radius) =>
        MathF.Max(MathF.Abs(center.X), MathF.Max(MathF.Abs(center.Y), MathF.Abs(center.Z)))
        <= KeptLightHalfSide + radius;

    /// <summary>
    /// The passes of the spatial filter, chosen by eye: 2, or TERTIUS_PROBE_FILTER_PASSES. A test sets 0 to read the raw
    /// rays in <see cref="RawCells"/>.
    /// </summary>
    public int FilterPasses { get; set; } =
        int.TryParse(Environment.GetEnvironmentVariable("TERTIUS_PROBE_FILTER_PASSES"), out int passes) ? passes : 2;

    /// <summary>
    /// The composite's debug view (TERTIUS_PROBE_VIEW): 0 for the full image, 1 for the probes' diffuse light alone, 2 for
    /// the direct light alone.
    /// </summary>
    public static readonly uint DebugView = uint.TryParse(
        Environment.GetEnvironmentVariable("TERTIUS_PROBE_VIEW"),
        out uint view
    )
        ? view
        : 0u;

    private int placedParity;
    private readonly VulkanDevice device;
    private readonly DeviceAllocator allocator;
    private readonly DescriptorLayouts layouts;
    private readonly RayScenePass scene;
    private readonly DescriptorSet set;
    private readonly Pipeline place;
    private readonly Pipeline trace;
    private readonly Pipeline filter;
    private readonly Pipeline harmonics;
    private readonly Pipeline integrate;
    private readonly Pipeline temporal;
    private readonly GpuBuffer[] records = new GpuBuffer[2];
    private readonly GpuBuffer[] radiance = new GpuBuffer[2];
    private readonly GpuBuffer[] histories = new GpuBuffer[2];
    private readonly GpuBuffer[] counts = new GpuBuffer[2];
    private GpuBuffer harmonicsBuffer;
    private GpuBuffer pixelLight;
    private RenderTargets targets;
    private SurfaceHistory surfaces;
    private uint frameIndex;
    private bool cleared;

    public ScreenProbePass(
        VulkanDevice device,
        DeviceAllocator allocator,
        ShaderLibrary shaders,
        DescriptorLayouts layouts,
        RenderTargets targets,
        SurfaceHistory surfaces,
        ShaderConstants constants,
        RayScenePass scene
    )
    {
        this.device = device;
        this.allocator = allocator;
        this.layouts = layouts;
        this.targets = targets;
        this.surfaces = surfaces;
        this.scene = scene;
        set = layouts.AllocateScreenProbeSet();
        Pipeline Kernel(string name, string shader) =>
            new ComputePipelineDesc
            {
                Name = name,
                Shader = shader,
                Layout = layouts.ScreenProbeLayout,
                Constants = constants,
            }.Get(device, shaders);
        place = Kernel("probe placement", "screen_probe_place.comp");
        trace = Kernel("probe rays", "screen_probe_trace.comp");
        filter = Kernel("probe filter", "screen_probe_filter.comp");
        harmonics = Kernel("probe harmonics", "screen_probe_harmonics.comp");
        integrate = Kernel("probe integration", "screen_probe_integrate.comp");
        temporal = Kernel("probe temporal", "screen_probe_temporal.comp");
        Create();
    }

    public override string Name => "screen probes";

    /// <summary>The probes across and down the targets' extent.</summary>
    private static (uint X, uint Y) ProbesOf(Extent2D extent) =>
        ((extent.Width + Tile - 1) / Tile, (extent.Height + Tile - 1) / Tile);

    public override void Prepare(FrameContext context)
    {
        ulong address = histories[context.History.Parity].Address;
        context.Scene.Constants.ScreenProbes = new UInt4(
            X: (uint)address,
            Y: (uint)(address >> 32),
            Z: 1,
            W: DebugView
        );
    }

    public override void Record(FrameContext context)
    {
        int parity = context.History.Parity;
        placedParity = parity;
        Extent2D extent = context.Extent;
        (uint probesX, uint probesY) = ProbesOf(extent);
        BarrierBatch barriers = context.Barriers;
        foreach (
            GpuImage image in (GpuImage[])
                [
                    targets.Distance,
                    targets.Normal,
                    targets.Specular,
                    targets.BaseColor,
                    targets.Emissive,
                    targets.Shading,
                ]
        )
            barriers.Image(image, ImageUse.SampledCompute);
        barriers.Image(context.Shadows.Image, ImageUse.SampledFragmentCompute);
        context.ShadowAtlas?.DeclareSampled(barriers, ImageUse.SampledFragmentCompute);
        ScreenTraceKernel.DeclareEnvironment(context);
        barriers.Image(surfaces.Test, ImageUse.StorageCompute);
        barriers.Image(targets.Motion, ImageUse.StorageCompute);
        barriers.Buffer(context.Exposure.Buffer, BufferUse.ShaderRead);
        barriers.Flush(context.Vk, context.CommandBuffer);
        // A frame that resets every history starts the probes from nothing, as the first frame does: the cells of the last
        // frame, which steer this frame's rays, show the view before a camera cut.
        if (!cleared || context.History.Reset)
            Clear(context);
        DescriptorSet probeSet = set;
        context.Vk.CmdBindDescriptorSets(
            commandBuffer: context.CommandBuffer,
            pipelineBindPoint: PipelineBindPoint.Compute,
            layout: layouts.ScreenProbeLayout,
            firstSet: 3,
            descriptorSetCount: 1,
            pDescriptorSets: &probeSet,
            dynamicOffsetCount: 0,
            pDynamicOffsets: null
        );
        context.BindSceneSets(PipelineBindPoint.Compute, layouts.ScreenProbeLayout);

        frameIndex++;
        var push = new ScreenProbePush
        {
            TopLevel = scene.TopLevel,
            Instances = scene.Instances,
            ProbeRecords = records[parity].Address,
            LastRecords = records[1 - parity].Address,
            Harmonics = harmonicsBuffer.Address,
            PixelLight = pixelLight.Address,
            History = histories[parity].Address,
            LastHistory = histories[1 - parity].Address,
            Counts = counts[parity].Address,
            LastCounts = counts[1 - parity].Address,
            ProbesX = probesX,
            ProbesY = probesY,
            FrameIndex = frameIndex,
        };

        Dispatch(context: context, pipeline: place, push: ref push, x: (probesX + 7) / 8, y: (probesY + 7) / 8);
        context.TimeStep("placement");

        push.Filtered = radiance[0].Address;
        Dispatch(context: context, pipeline: trace, push: ref push, x: probesX, y: probesY);
        context.TimeStep("rays");

        int current = 0;
        for (int pass = 0; pass < FilterPasses; pass++)
        {
            push.Radiance = radiance[current].Address;
            push.Filtered = radiance[1 - current].Address;
            push.Step = (uint)pass;
            Dispatch(context: context, pipeline: filter, push: ref push, x: probesX, y: probesY);
            current = 1 - current;
        }
        context.TimeStep("filter");

        push.Radiance = radiance[current].Address;
        Dispatch(context: context, pipeline: harmonics, push: ref push, x: probesX, y: probesY);
        context.TimeStep("harmonics");

        Dispatch(
            context: context,
            pipeline: integrate,
            push: ref push,
            x: (extent.Width + 7) / 8,
            y: (extent.Height + 7) / 8
        );
        context.TimeStep("integration");

        Dispatch(
            context: context,
            pipeline: temporal,
            push: ref push,
            x: (extent.Width + 7) / 8,
            y: (extent.Height + 7) / 8
        );
        // The composite reads the history in its fragment stage.
        MemoryBarrier(context, PipelineStageFlags2.FragmentShaderBit | PipelineStageFlags2.ComputeShaderBit);
    }

    /// <summary>The probe records that the last frame placed: 2 float4 per probe (see screen_probe.glsl).</summary>
    internal GpuBuffer PlacedRecords => records[placedParity];

    /// <summary>
    /// The cells that the last frame's rays filled, 64 float4 per probe (light, hit distance), while
    /// <see cref="FilterPasses"/> is 0. With filter passes the buffer holds a filtered pass.
    /// </summary>
    internal GpuBuffer RawCells => radiance[0];

    /// <summary>
    /// Fills every probe record, pixel history and cell with zeros: after the buffers are made, so that no reader meets the
    /// garbage of fresh memory, and in a frame that resets every history. A record of distance 0 holds no probe, a history
    /// of count 0 holds nothing, and a cell of no light steers no ray.
    /// </summary>
    private void Clear(FrameContext context)
    {
        // The fills wait for the earlier frames' work on the buffers: the passes' shaders, the composite's reads and a
        // reset's fills.
        Barrier(
            context: context,
            new MemoryBarrier2
            {
                SType = StructureType.MemoryBarrier2,
                SrcStageMask =
                    PipelineStageFlags2.ComputeShaderBit
                    | PipelineStageFlags2.FragmentShaderBit
                    | PipelineStageFlags2.ClearBit
                    | PipelineStageFlags2.TransferBit,
                SrcAccessMask =
                    AccessFlags2.ShaderReadBit | AccessFlags2.ShaderWriteBit | AccessFlags2.TransferWriteBit,
                DstStageMask = PipelineStageFlags2.ClearBit | PipelineStageFlags2.TransferBit,
                DstAccessMask = AccessFlags2.TransferWriteBit,
            }
        );
        foreach (GpuBuffer buffer in records.Concat(histories).Concat(counts).Concat(radiance))
            context.Vk.CmdFillBuffer(
                commandBuffer: context.CommandBuffer,
                dstBuffer: buffer.Handle,
                dstOffset: 0,
                size: Vk.WholeSize,
                data: 0
            );
        Barrier(
            context: context,
            new MemoryBarrier2
            {
                SType = StructureType.MemoryBarrier2,
                SrcStageMask = PipelineStageFlags2.ClearBit | PipelineStageFlags2.TransferBit,
                SrcAccessMask = AccessFlags2.TransferWriteBit,
                DstStageMask = PipelineStageFlags2.ComputeShaderBit,
                DstAccessMask = AccessFlags2.ShaderReadBit | AccessFlags2.ShaderWriteBit,
            }
        );
        cleared = true;
    }

    private static void Barrier(FrameContext context, MemoryBarrier2 barrier)
    {
        var dependency = new DependencyInfo
        {
            SType = StructureType.DependencyInfo,
            MemoryBarrierCount = 1,
            PMemoryBarriers = &barrier,
        };
        context.Vk.CmdPipelineBarrier2(context.CommandBuffer, &dependency);
    }

    /// <summary>Records one dispatch of <paramref name="pipeline"/>, then a barrier before the next reads its writes.</summary>
    private void Dispatch(FrameContext context, Pipeline pipeline, ref ScreenProbePush push, uint x, uint y)
    {
        context.Vk.CmdBindPipeline(context.CommandBuffer, PipelineBindPoint.Compute, pipeline);
        fixed (ScreenProbePush* p = &push)
            context.Vk.CmdPushConstants(
                commandBuffer: context.CommandBuffer,
                layout: layouts.ScreenProbeLayout,
                stageFlags: ShaderStageFlags.ComputeBit,
                offset: 0,
                size: (uint)sizeof(ScreenProbePush),
                pValues: p
            );
        context.Vk.CmdDispatch(commandBuffer: context.CommandBuffer, groupCountX: x, groupCountY: y, groupCountZ: 1);
        MemoryBarrier(context, PipelineStageFlags2.ComputeShaderBit);
    }

    private static void MemoryBarrier(FrameContext context, PipelineStageFlags2 targetStages) =>
        Barrier(
            context: context,
            new MemoryBarrier2
            {
                SType = StructureType.MemoryBarrier2,
                SrcStageMask = PipelineStageFlags2.ComputeShaderBit,
                SrcAccessMask = AccessFlags2.ShaderWriteBit,
                DstStageMask = targetStages,
                DstAccessMask = AccessFlags2.ShaderReadBit | AccessFlags2.ShaderWriteBit,
            }
        );

    /// <summary>Recreates the buffers at the size of <paramref name="resized"/>, and rewrites the set. The device must be idle.</summary>
    public void Resize(RenderTargets resized, SurfaceHistory resizedSurfaces)
    {
        DestroyBuffers();
        cleared = false;
        targets = resized;
        surfaces = resizedSurfaces;
        Create();
    }

    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(harmonicsBuffer), nameof(pixelLight))]
    private void Create()
    {
        Extent2D extent = targets.Extent;
        (uint x, uint y) = ProbesOf(extent);
        ulong probes = x * (ulong)y;
        ulong pixels = extent.Width * (ulong)extent.Height;
        for (int i = 0; i < 2; i++)
        {
            records[i] = Buffer(probes * 32, $"probe records {i}");
            radiance[i] = Buffer(probes * Cells * 16, $"probe cells {i}");
            histories[i] = Buffer(pixels * 16, $"probe history {i}");
            counts[i] = Buffer(pixels * 4, $"probe history frames {i}");
        }

        harmonicsBuffer = Buffer(probes * 7 * 16, "probe harmonics");
        pixelLight = Buffer(pixels * 16, "probe light per pixel");
        layouts.WriteStorageImage(set: set, binding: 0, image: surfaces.Test);
        layouts.WriteStorageImage(set: set, binding: 1, image: targets.Motion);
    }

    private GpuBuffer Buffer(ulong size, string name) =>
        GpuBuffer.Create(
            device: device,
            allocator: allocator,
            size: Math.Max(size, 16),
            usage: BufferUsageFlags.StorageBufferBit
                | BufferUsageFlags.ShaderDeviceAddressBit
                | BufferUsageFlags.TransferSrcBit
                | BufferUsageFlags.TransferDstBit,
            memoryUsage: MemoryUsage.GpuOnly,
            name: name
        );

    private void DestroyBuffers()
    {
        foreach (GpuBuffer buffer in records.Concat(radiance).Concat(histories).Concat(counts))
            buffer.Dispose();
        harmonicsBuffer.Dispose();
        pixelLight.Dispose();
    }

    public override void Dispose() => DestroyBuffers();
}
