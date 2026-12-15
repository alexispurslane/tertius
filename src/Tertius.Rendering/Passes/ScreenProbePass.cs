using System.Numerics;
using System.Runtime.InteropServices;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// The push constants of every screen probe dispatch, as screen_probe.glsl reads them: exact 256 bytes (within the
/// 256-byte limit offered by desktop Vulkan drivers RADV, NVIDIA, ANV, lavapipe, and MoltenVK; the Vulkan spec minimum
/// is 128 bytes).
/// </summary>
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
    public ulong Points;
    public uint ProbesX;
    public uint ProbesY;
    public uint FrameIndex;
    public uint Flags;
    public ulong Cache;
    public ulong Claims;
    public ulong LastCounts;
    public ulong Counts;
    public uint Reach;
    public uint FilterPass;
    public ulong Moved;
    public ulong LastHolds;
    public ulong Holds;
    public ulong Coverage;
    public uint NoiseSeed;
    public uint MaxOverflow;
    public ulong Lag;
    public uint LagProbesX;
    public uint LagProbesY;
    public ulong Reprojected;
    public ulong LastCellHistory;
    public ulong LastPoints;
    public ulong LastMeta;
    public ulong LastProbeIrr;
    public ulong ProbeIrr;
    public ulong Adaptive;
}

/// <summary>
/// What a shader other than the probes' needs to read the ray scene through ray_hit.glsl in this frame: the top level and
/// the instance table of <see cref="RayScenePass"/>, and the probes' hash grid cache (0 without it) with the frame index
/// that picks its parity. <see cref="None"/> holds zeros, for a pass that traces no ray.
/// </summary>
internal readonly record struct RaySceneReads(ulong TopLevel, ulong Instances, ulong Cache, uint FrameIndex)
{
    public static RaySceneReads None => default;

    /// <summary>
    /// The reads of <paramref name="scene"/> in this frame: with <paramref name="probes"/>, their cache and frame index
    /// (<see cref="ScreenProbePass.Reads"/>); without them, no cache, and frame index 0, which nothing reads.
    /// </summary>
    public static RaySceneReads Of(RayScenePass scene, ScreenProbePass? probes) =>
        probes?.Reads ?? new(TopLevel: scene.TopLevel, Instances: scene.Instances, Cache: 0, FrameIndex: 0);
}

/// <summary>
/// The screen probe gather (issue #223, docs/research/issue-223/README.md): global illumination from probes on the
/// screen that trace hardware rays, after the design of Unreal Engine 5's Lumen as its SIGGRAPH talks describe it. It is
/// the renderer's diffuse light under <see cref="RendererOptions.ScreenProbes"/>.
/// </summary>
/// <remarks>
/// <para>The pass records nine steps, each a compute dispatch (or group of dispatches for adaptive placement), with a timestamp after each under step timestamps:</para>
/// <list type="number">
/// <item>placement (screen_probe_place.comp): a probe on one pixel of each tile of 16 × 16 render pixels, reprojected
/// to a coplanar previous-frame probe (#410);</item>
/// <item>adaptive placement (screen_probe_adaptive_find.comp, screen_probe_adaptive_alloc.comp,
/// screen_probe_adaptive_place.comp, #411): classifies tiles with uncovered corner or silhouette pixels, allocates
/// deterministic overflow slots up to 25 % of base probes, and places adaptive probes into the unified probe
/// arrays;</item>
/// <item>rays (screen_probe_trace.comp): 64 rays per probe, one per cell of its octahedral map, steered by the
/// reprojected previous probe's cells, each hit lit like a pixel (ray_hit.glsl);</item>
/// <item>cell blend (screen_probe_blend.comp, #410): blends each probe's 64 octahedral cells and coverage with its
/// matched previous probe up to ProbeHistoryCap frames, resetting moved and light-switched cells immediately;</item>
/// <item>the spherical harmonics (screen_probe_harmonics.comp), from each probe's blended cells and those of the probes
/// of the tiles up to <see cref="FilterPasses"/> tiles around it, each cell at its luminance-weighted direction;</item>
/// <item>the spatial filter (screen_probe_filter.comp), <see cref="FilterPasses"/> passes over the probes' cells,
/// overlapped with two separable passes of young-probe SH smoothing (screen_probe_harmonics_young.comp, #377);</item>
/// <item>the integration per pixel (screen_probe_integrate.comp);</item>
/// <item>the lag field of the old histories (screen_probe_lag.comp, #327), one workgroup, which the temporal filter's
/// young histories read;</item>
/// <item>the temporal filter per pixel (screen_probe_temporal.comp), whose history the composite reads through
/// <see cref="GpuFrameConstants.ScreenProbes"/>.</item>
/// </list>
/// <para>
/// Under <see cref="CacheBounces"/>, the rays' hits also read the hash grid cache of issue #227 (probe_cache.glsl,
/// docs/research/issue-227/README.md), and two more steps follow the rays: the cache's sweep
/// (screen_probe_cache_sweep.comp), which frees the cells that no ray read and lists the others, and its update
/// (screen_probe_cache.comp), whose rays from each listed cell gather the light of one more bounce.
/// </para>
/// <para>
/// Every buffer is a device address in the push constants, sized for the targets' largest extent. The probe records and
/// the pixel histories alternate by the parity of the drawn frames.
/// </para>
/// <para>
/// The integration reads the contact occlusion pass's open share and blockers' albedo, which the pass writes earlier
/// in the frame, so the composite takes away only the blockers that the probes could not see (THE BLOCKERS THAT THE
/// PROBES SEE in screen_probe_integrate.comp).
/// </para>
/// <para>
/// Invariants, checked by <see cref="AssertInvariants"/>: the probe set binds the contact occlusion pass's current open
/// share and blockers' albedo (or the empty images without that pass); and the lag buffer has room for the samples of
/// the probe grid that the pass names as their writer (THE LAG in screen_probe_lag.comp), which is no grid after the
/// buffer was made or cleared.
/// </para>
/// </remarks>
internal sealed unsafe class ScreenProbePass : RenderPass
{
    /// <summary>The side of a probe's tile, in render pixels.</summary>
    public const int Tile = 16;

    /// <summary>The cells of a probe.</summary>
    public const int Cells = 64;

    /// <summary>
    /// The passes of the spatial filter, chosen by eye: 2, or TERTIUS_PROBE_FILTER_PASSES. The harmonics gather the rays of
    /// the probes as many tiles around, with a tent of weights that equals those of the filter's passes at 2. A test sets 0 to read the raw rays in
    /// <see cref="RawCells"/>.
    /// </summary>
    public int FilterPasses { get; set; } =
        int.TryParse(Environment.GetEnvironmentVariable("TERTIUS_PROBE_FILTER_PASSES"), out int passes) ? passes : 2;

    /// <summary>
    /// The composite's debug view (TERTIUS_PROBE_VIEW): 0 for the full image, 1 for the probes' diffuse light alone, 2 for
    /// the direct light alone, 3 to skip the hit light loop for timing, and 4 for the probes' E / π alone (#248).
    /// </summary>
    public uint DebugView { get; set; } =
        uint.TryParse(Environment.GetEnvironmentVariable("TERTIUS_PROBE_VIEW"), out uint view) ? view : 0u;

    /// <summary>The cells of the hash grid cache's table: 48 MB of cells, as probe_cache.glsl's CacheCells.</summary>
    public const int CacheCells = 262144;

    // The bytes of the cache's header (128 bytes so each 16-key bucket stays 64-byte aligned), of its keys or its list
    // of active cells, of one cell, and of the flat update ray list (probe_cache.glsl).
    private const ulong CacheHeaderBytes = 128;
    private const ulong CacheWordsBytes = 4 * (ulong)CacheCells;
    private const ulong CacheCellBytes = 64 + (32 * (ulong)GuideLobes);
    private const ulong CacheMaxPlannedRays = 2 * (ulong)CacheCells;
    private const ulong CacheUpdateListBytes = 8 * (ulong)CacheCells;
    private const ulong CacheRayJobsBytes = 4 * CacheMaxPlannedRays;
    private const ulong CacheRayLightsBytes = 16 * CacheMaxPlannedRays;

    // Offsets into CacheHeader for demand and the flat update's indirect dispatches (probe_cache.glsl).
    private const ulong CacheDemandOffset = 48;
    private const ulong CacheRayDispatchOffset = 64;
    private const ulong CacheReduceDispatchOffset = 80;

    /// <summary>The lobes of a cache cell's guide (probe_cache.glsl's GuideLobes).</summary>
    internal const int GuideLobes = 4;

    /// <summary>Where the cells start in the cache's table, in bytes (probe_cache.glsl's cacheCells).</summary>
    internal const ulong CacheCellsOffset = CacheHeaderBytes + 2 * CacheWordsBytes;

    /// <summary>The bytes of the cells array in the cache's table (probe_cache.glsl's cacheCells).</summary>
    internal const ulong CacheCellsBytes = CacheCellBytes * CacheCells;

    /// <summary>The 32-bit words of one cache cell (probe_cache.glsl's CacheCell).</summary>
    internal const int CacheCellWords = (int)(CacheCellBytes / 4);

    // How far the eye can stand from the cache's fixed point along each axis before the cache starts over, in m.
    private const double CacheReach = 64;

    /// <summary>
    /// Whether the probes' hits read the hash grid cache of issue #227 for the light of more bounces: on, or off with
    /// TERTIUS_PROBE_CACHE=0, which draws #223's single bounce.
    /// </summary>
    public bool CacheBounces { get; set; } = Environment.GetEnvironmentVariable("TERTIUS_PROBE_CACHE") != "0";

    /// <summary>
    /// Whether each probe steers its rays toward the cells of the most light (THE RAYS' SHARE in screen_probe_trace.comp):
    /// on, or off with TERTIUS_PROBE_STEERING=0, which traces one ray per cell. A test turns it off to compare the level.
    /// </summary>
    public bool Steering { get; set; } = Environment.GetEnvironmentVariable("TERTIUS_PROBE_STEERING") != "0";

    /// <summary>
    /// Whether the probe rays and the cache's rays aim part of their count by the guide of the cache cell where they
    /// start (issue #243, probe_guide.glsl): on, or off with TERTIUS_PROBE_GUIDING=0. A test turns it off to compare.
    /// </summary>
    public bool Guiding { get; set; } = Environment.GetEnvironmentVariable("TERTIUS_PROBE_GUIDING") != "0";

    // The cache's cells hold the light of the bounces and the guides, so they live under either.
    private bool UsesCache => CacheBounces || Guiding;

    // The bits of the push constants' flags (screen_probe.glsl's ProbeSteering, ProbeGuiding, ProbeBounces, ProbeSelfSteer, ProbeParity, ProbeHistoryReset, ProbeCutWarmup).
    private const uint FlagSteering = 1;
    private const uint FlagGuiding = 2;
    private const uint FlagBounces = 4;
    private const uint FlagSelfSteer = 8;
    private const uint FlagParity = 16;
    private const uint FlagHistoryReset = 32;
    private const uint FlagCutWarmup = 64;

    // Offsets into AdaptiveHeader (80 bytes at start of adaptiveBuffer) for indirect dispatches and section offsets (#411).
    private const ulong AdaptiveHeaderBytes = 80;
    private const ulong AdaptiveProbeDispatchOffset = 0;
    private const ulong AdaptiveYoungDispatchOffset = 16;
    private const ulong AdaptiveLayoutOffset = 32;

    /// <summary>The regions of the lag field (screen_probe.glsl's LagRegionCount).</summary>
    private const uint LagRegionCount = 240;

    /// <summary>
    /// The frames of the cache that a cold frame runs inside itself before its own probes' rays (THE CUT'S WARM-UP in
    /// <see cref="WarmCache"/>). Each early step adds one bounce, and the remaining steps smooth 4-ray warm-up variance
    /// before the post-cache probe sub-frames run.
    /// </summary>
    private const int CutWarmUpFrames = 24;

    /// <summary>
    /// The early bounce-gathering steps of <see cref="WarmCache"/> that replace each cache cell's light with 4 rays so
    /// each step adds one whole bounce; the remaining steps blend into the running mean to average out 4-ray warm-up
    /// variance before frame 0 renders (#402).
    /// </summary>
    private const int CutWarmUpReplaceFrames = 16;

    /// <summary>
    /// The first of the <see cref="CutWarmUpFrames"/> that also trace the probes' rays, each with the jitter of its own
    /// frame, so that the cells exist that the rays of the next frames meet. The others run the cache alone. Their
    /// difference stays under CacheDecay (probe_cache.glsl), so that no cell that a probe ray made dies in the warm-up.
    /// </summary>
    private const int CutWarmUpTraces = 8;

    /// <summary>
    /// The probe-pipeline sub-frames run inside a history-reset frame after <see cref="WarmCache"/> (#402). Twelve
    /// sub-frames fill 12 frames of the long pixel history (three times <c>ShortCap</c> = 4) and advance past
    /// <c>ProbeRevealWarmup</c> (8) plus <c>ProbeHistoryCap</c> (2) so frame 0 opens with warm 64-cell probe history,
    /// filtered ray steering, taught cell guides, and a mature pixel history.
    /// </summary>
    private const int CutWarmUpProbeFrames = 12;

    // Whether this frame's cache may hold no light for the view: the frame resets every history, after a camera cut, a
    // change of the camera's frame into a chain that shares no frame with the last, a change of the output size, or at a
    // still's first draw, or the cache started over.
    private bool cacheCold;

    private int placedParity;
    private readonly VulkanDevice device;
    private readonly DeviceAllocator allocator;
    private readonly DescriptorLayouts layouts;
    private readonly RayScenePass scene;
    private readonly ContactOcclusionPass? contact;
    private readonly GpuImage emptyShare;
    private readonly GpuImage emptyAlbedo;

    /// <summary>The open share that the probe set binds, as <see cref="Create"/> wrote it.</summary>
    private GpuImage boundShare;

    /// <summary>The blockers' albedo that the probe set binds, as <see cref="Create"/> wrote it.</summary>
    private GpuImage boundAlbedo;
    private readonly DescriptorSet set;
    private readonly Pipeline place;
    private readonly Pipeline adaptiveFind;
    private readonly Pipeline adaptiveAlloc;
    private readonly Pipeline adaptivePlace;
    private readonly Pipeline trace;
    private readonly Pipeline blend;
    private readonly Pipeline filter;
    private readonly Pipeline harmonics;
    private readonly Pipeline harmonicsYoung;
    private readonly Pipeline integrate;
    private readonly Pipeline temporal;
    private readonly Pipeline lag;
    private readonly Pipeline cacheSweep;
    private readonly Pipeline cachePlan;
    private readonly Pipeline cacheUpdate;
    private readonly Pipeline cacheReduce;
    private readonly Pipeline cacheWarmUpdate;
    private GpuBuffer claims;

    // The state that the pass carries from frame to frame (#379). The frame being recorded works on `frame`, a copy of
    // `drawn`, and Drew keeps it once the frame is submitted. So a frame that throws before its submission leaves the
    // state of the last submitted frame, and its retry records what the frame would have recorded with no throw.
    private Carried frame;
    private Carried drawn = new() { CacheAxes = DQuaternion.Identity };
    private readonly GpuBuffer[] records = new GpuBuffer[2];
    private readonly GpuBuffer[] cellHistory = new GpuBuffer[2];
    private readonly GpuBuffer[] cellPoints = new GpuBuffer[2];
    private readonly GpuBuffer[] cellMeta = new GpuBuffer[2];
    private readonly GpuBuffer[] probeIrr = new GpuBuffer[2];
    private readonly GpuBuffer[] histories = new GpuBuffer[2];
    private readonly GpuBuffer[] counts = new GpuBuffer[2];
    private readonly GpuBuffer[] holds = new GpuBuffer[2];
    private GpuBuffer radianceScratch;
    private GpuBuffer reprojected;
    private GpuBuffer harmonicsBuffer;
    private GpuBuffer harmonicsScratch;

    // Each probe's masks of its marked cells and of its fast cells this frame, its band change, and its packed diffuse
    // impact and speed (MOVED CELLS in screen_probe.glsl): 6 uints per probe, which the trace writes and the integration
    // reads.
    private GpuBuffer movedCells;
    private GpuBuffer pixelLight;

    // The lag field of the old histories, and after it the samples of the last frame's histories that feed it, 2 per
    // probe (THE LAG in screen_probe_lag.comp).
    private GpuBuffer lagBuffer;

    // Adaptive corner probe header, per-tile candidate/map tables, overflow pixels, and per-probe kept shares (#411).
    private GpuBuffer adaptiveBuffer;
    private AdaptiveLayout adaptiveLayout;
    private RenderTargets targets;
    private SurfaceHistory surfaces;

    public ScreenProbePass(
        VulkanDevice device,
        DeviceAllocator allocator,
        ShaderLibrary shaders,
        DescriptorLayouts layouts,
        RenderTargets targets,
        SurfaceHistory surfaces,
        ShaderConstants constants,
        RayScenePass scene,
        ContactOcclusionPass? contact
    )
    {
        this.device = device;
        this.allocator = allocator;
        this.layouts = layouts;
        this.targets = targets;
        this.surfaces = surfaces;
        this.scene = scene;
        this.contact = contact;
        set = layouts.AllocateScreenProbeSet();
        emptyShare = CreateEmptyImage(ContactOcclusionPass.ShareFormat, "probes' unused open share");
        emptyAlbedo = CreateEmptyImage(ContactOcclusionPass.AlbedoFormat, "probes' unused blockers' albedo");
        Pipeline Kernel(string name, string shader, bool cacheWarmUp = false) =>
            new ComputePipelineDesc
            {
                Name = name,
                Shader = shader,
                Layout = layouts.ScreenProbeLayout,
                Constants = constants with { CacheWarmUp = cacheWarmUp },
            }.Get(device, shaders);

        Contract.Assert(sizeof(ScreenProbePush) <= 256);
        place = Kernel("probe placement", "screen_probe_place.comp");
        adaptiveFind = Kernel("adaptive probe find", "screen_probe_adaptive_find.comp");
        adaptiveAlloc = Kernel("adaptive probe alloc", "screen_probe_adaptive_alloc.comp");
        adaptivePlace = Kernel("adaptive probe place", "screen_probe_adaptive_place.comp");
        trace = Kernel("probe rays", "screen_probe_trace.comp");
        blend = Kernel("probe temporal blend", "screen_probe_blend.comp");
        filter = Kernel("probe filter", "screen_probe_filter.comp");
        harmonics = Kernel("probe harmonics", "screen_probe_harmonics.comp");
        harmonicsYoung = Kernel("probe harmonics young", "screen_probe_harmonics_young.comp");

        integrate = Kernel("probe integration", "screen_probe_integrate.comp");
        temporal = Kernel("probe temporal", "screen_probe_temporal.comp");
        lag = Kernel("probe history lag", "screen_probe_lag.comp");

        cacheSweep = Kernel("probe cache sweep", "screen_probe_cache_sweep.comp");
        cachePlan = Kernel("probe cache plan", "screen_probe_cache_plan.comp");
        cacheUpdate = Kernel("probe cache update", "screen_probe_cache.comp");
        cacheReduce = Kernel("probe cache reduce", "screen_probe_cache_reduce.comp");
        cacheWarmUpdate = Kernel("probe cache warm-up update", "screen_probe_cache.comp", cacheWarmUp: true);

        CacheTable = CreateIndirectStorageBuffer(
            CacheCellsOffset + CacheCellsBytes + CacheUpdateListBytes + CacheRayJobsBytes + CacheRayLightsBytes,
            "probe cache"
        );
        Create();
    }

    private GpuImage CreateEmptyImage(Format format, string name) =>
        CompositePass.CreateEmpty(device: device, allocator: allocator, format: format, name: name);

    private GpuBuffer CreateIndirectStorageBuffer(ulong size, string name) =>
        GpuBuffer.Create(
            device: device,
            allocator: allocator,
            size: size,
            usage: BufferUsageFlags.StorageBufferBit
                | BufferUsageFlags.ShaderDeviceAddressBit
                | BufferUsageFlags.TransferDstBit
                | BufferUsageFlags.TransferSrcBit
                | BufferUsageFlags.IndirectBufferBit,
            memoryUsage: MemoryUsage.GpuOnly,
            name: name
        );

    public override string Name => "screen probes";

    /// <summary>The probes across and down the targets' extent.</summary>
    private static (uint X, uint Y) ProbesOf(Extent2D extent) =>
        ((extent.Width + Tile - 1) / Tile, (extent.Height + Tile - 1) / Tile);

    /// <summary>The 25 % cap on adaptive overflow probes for a base grid of <paramref name="baseProbes"/> tiles (#411).</summary>
    private static uint MaxOverflowOf(uint baseProbes) => (baseProbes + 3) / 4;

    private static uint Align16(uint bytes) => (bytes + 15u) & ~15u;

    public override void Prepare(FrameContext context)
    {
        // A frame that skips the pass runs none of its frames.
        FramesRun = 0;
        ulong address = histories[context.History.Parity].Address;
        context.Scene.Constants.ScreenProbes = new UInt4(
            X: (uint)address,
            Y: (uint)(address >> 32),
            Z: 1,
            W: DebugView
        );
    }

    /// <summary>
    /// Declares the images and buffers that the steps read, clears the buffers once and readies the cache, then binds the
    /// pass's sets.
    /// </summary>
    private void Begin(FrameContext context)
    {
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
        // After the contact occlusion pass's write.
        if (contact is null)
        {
            CompositePass.PrepareEmpty(context: context, image: emptyShare, use: ImageUse.StorageCompute);
            CompositePass.PrepareEmpty(context: context, image: emptyAlbedo, use: ImageUse.StorageCompute);
        }
        else
        {
            barriers.Image(contact.OpenShare, ImageUse.StorageCompute);
            barriers.Image(contact.BlockerAlbedo, ImageUse.StorageCompute);
        }
        barriers.Buffer(context.Exposure.Buffer, BufferUse.ShaderRead);
        barriers.Flush(context.Vk, context.CommandBuffer);
        // A frame that resets every history starts the probes from nothing, as the first frame does: the cells of the last
        // frame, which steer this frame's rays, show the view before a camera cut.
        if (!frame.Cleared || context.History.Reset)
            Clear(context);
        cacheCold = context.History.Reset;
        if (UsesCache)
            StartCache(context);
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
    }

    public override void Record(FrameContext context)
    {
        frame = drawn;
        int parity = context.History.Parity;
        placedParity = parity;
        Extent2D extent = context.Extent;
        WrittenSize = extent;
        (uint probesX, uint probesY) = ProbesOf(extent);
        bool resetThisFrame = !frame.Cleared || context.History.Reset;
        Begin(context);

        uint firstFrame = frame.FrameIndex;
        int probeFrames = resetThisFrame && FilterPasses > 0 ? CutWarmUpProbeFrames : 1;
        for (int sub = 0; sub < probeFrames; sub++)
        {
            RecordSubFrame(
                context: context,
                extent: extent,
                probesX: probesX,
                probesY: probesY,
                stepParity: parity ^ ((probeFrames - 1 - sub) & 1),
                isFirst: sub == 0,
                isLast: sub == probeFrames - 1,
                resetThisFrame: resetThisFrame
            );
        }
        FramesRun = (int)(frame.FrameIndex - firstFrame);
    }

    private void RecordSubFrame(
        FrameContext context,
        Extent2D extent,
        uint probesX,
        uint probesY,
        int stepParity,
        bool isFirst,
        bool isLast,
        bool resetThisFrame
    )
    {
        frame.FrameIndex++;
        ScreenProbePush push = PushOf(
            parity: stepParity,
            probesX: probesX,
            probesY: probesY,
            noiseSeed: context.History.NoiseSeed,
            historyReset: isFirst && resetThisFrame,
            cutWarmup: !isFirst
        );
        RecordPlacement(context: context, push: ref push, probesX: probesX, probesY: probesY, timeStep: isLast);

        push.Radiance = LastSteeringCellsAddress(stepParity);
        push.Filtered = radianceScratch.Address;
        if (isFirst && CacheBounces && cacheCold)
            WarmCache(context: context, push: ref push, parity: stepParity);
        DispatchProbes(context: context, pipeline: trace, push: ref push);
        push.Flags &= ~FlagSelfSteer;
        TimeStepIf(context, "rays", isLast);

        if (UsesCache)
        {
            RecordCache(context: context, push: ref push, timeStep: isLast);
            if (!isLast)
                ResetCacheDispatches(context);
        }

        // Blend each probe's 64 octahedral cells with its motion-reprojected previous probe before harmonics and
        // spatial filtering (#410). Raw traced rays remain intact in radianceScratch when FilterPasses is 0.
        push.Radiance = radianceScratch.Address;
        push.Filtered = cellHistory[stepParity].Address;
        DispatchProbes(context: context, pipeline: blend, push: ref push);
        TimeStepIf(context, "cell blend", isLast);

        // The harmonics project the temporally blended cells of this probe and its neighbors
        // (screen_probe_harmonics.comp). The filter then smooths the cells for this frame's reflection in the
        // integration (#253).
        push.Radiance = cellHistory[stepParity].Address;
        push.Reach = (uint)Math.Max(FilterPasses, 0);
        DispatchProbes(context: context, pipeline: harmonics, push: ref push);
        TimeStepIf(context, "harmonics", isLast);

        RecordFilter(context: context, push: ref push, parity: stepParity, timeStep: isLast);
        RecordPixels(context: context, push: ref push, extent: extent, isLast: isLast);
    }

    private static void TimeStepIf(FrameContext context, string name, bool record)
    {
        if (record)
            context.TimeStep(name);
    }

    private void DispatchProbes(FrameContext context, Pipeline pipeline, ref ScreenProbePush push) =>
        DispatchIndirect(
            context: context,
            pipeline: pipeline,
            push: ref push,
            indirectBuffer: adaptiveBuffer,
            offset: AdaptiveProbeDispatchOffset
        );

    private void RecordPlacement(
        FrameContext context,
        ref ScreenProbePush push,
        uint probesX,
        uint probesY,
        bool timeStep
    )
    {
        Dispatch(context: context, pipeline: place, push: ref push, x: (probesX + 7) / 8, y: (probesY + 7) / 8);
        if (timeStep)
            context.TimeStep("placement");

        // Classify corner and silhouette gaps per tile, allocate deterministic overflow slots (capped at 25 % of base
        // probes), and place adaptive probes into the unified probe arrays (#411).
        Dispatch(context: context, pipeline: adaptiveFind, push: ref push, x: probesX, y: probesY);
        Dispatch(context: context, pipeline: adaptiveAlloc, push: ref push, x: 1, y: 1);
        Dispatch(context: context, pipeline: adaptivePlace, push: ref push, x: (push.MaxOverflow + 63) / 64, y: 1);
        if (timeStep)
            context.TimeStep("adaptive placement");
    }

    /// <summary>
    /// Smooths the probe cells and overlaps the two separable young-probe SH passes (#377) with the first two cell
    /// filter passes so both share barriers. Skipping when <see cref="FilterPasses"/> is 0 keeps raw rays ungathered.
    /// Starts in <c>radianceScratch</c> when <see cref="FilterPasses"/> is even and in <c>cellHistory[1 - parity]</c>
    /// when odd, alternating so every <see cref="FilterPasses"/> &gt;= 1 lands its final filtered output in
    /// <c>cellHistory[1 - parity]</c> (already consumed by trace and blend; untouched if a frame throws before submit)
    /// and never aliases <c>radianceScratch</c> during next frame's <c>trace</c>.
    /// </summary>
    private void RecordFilter(FrameContext context, ref ScreenProbePush push, int parity, bool timeStep)
    {
        if (FilterPasses <= 0)
        {
            push.Filtered = cellHistory[parity].Address;
            if (timeStep)
                context.TimeStep("filter");
            return;
        }
        ulong source = cellHistory[parity].Address;
        ulong alternate = cellHistory[1 - parity].Address;
        ulong target = (FilterPasses & 1) == 0 ? radianceScratch.Address : alternate;
        for (int pass = 0; pass < FilterPasses; pass++)
        {
            if (pass < 2)
                DispatchYoungHarmonics(context: context, push: push, pass: (uint)pass);
            push.Radiance = source;
            push.Filtered = target;
            push.FilterPass = (uint)pass;
            DispatchIndirectWithoutBarrier(
                context: context,
                pipeline: filter,
                push: ref push,
                indirectBuffer: adaptiveBuffer,
                offset: AdaptiveProbeDispatchOffset
            );
            MemoryBarrier(context, PipelineStageFlags2.ComputeShaderBit | PipelineStageFlags2.DrawIndirectBit);
            source = target;
            target = target == radianceScratch.Address ? alternate : radianceScratch.Address;
        }
        if (FilterPasses == 1)
        {
            DispatchYoungHarmonics(context: context, push: push, pass: 1);
            MemoryBarrier(context, PipelineStageFlags2.ComputeShaderBit);
        }
        push.Filtered = source;
        if (timeStep)
            context.TimeStep("filter");
    }

    // Returns the buffer holding the previous frame's final cells for ray steering. For every FilterPasses >= 1,
    // RecordFilter lands the previous frame's final filtered pass in cellHistory[parity] (the opposite of last frame's
    // parity), which trace reads before blend overwrites cellHistory[parity] with this frame's blended cells.
    private ulong LastSteeringCellsAddress(int parity) =>
        FilterPasses <= 0 ? cellHistory[1 - parity].Address : cellHistory[parity].Address;

    // The push constants of this frame's dispatches, before the steps that set their own fields.
    private ScreenProbePush PushOf(
        int parity,
        uint probesX,
        uint probesY,
        uint noiseSeed,
        bool historyReset,
        bool cutWarmup
    ) =>
        new()
        {
            TopLevel = scene.TopLevel,
            Instances = scene.Instances,
            ProbeRecords = records[parity].Address,
            LastRecords = records[1 - parity].Address,
            Harmonics = harmonicsBuffer.Address,
            Points = cellPoints[parity].Address,
            Coverage = cellMeta[parity].Address,
            Moved = movedCells.Address,
            PixelLight = pixelLight.Address,
            History = histories[parity].Address,
            LastHistory = histories[1 - parity].Address,
            Counts = counts[parity].Address,
            LastCounts = counts[1 - parity].Address,
            Holds = holds[parity].Address,
            LastHolds = holds[1 - parity].Address,
            ProbesX = probesX,
            ProbesY = probesY,
            FrameIndex = frame.FrameIndex,
            Cache = UsesCache ? CacheTable.Address : 0,
            Flags =
                (Steering ? FlagSteering : 0)
                | (Guiding ? FlagGuiding : 0)
                | (CacheBounces ? FlagBounces : 0)
                | (parity != 0 ? FlagParity : 0)
                | (historyReset ? FlagHistoryReset : 0)
                | (cutWarmup ? FlagCutWarmup : 0),
            Claims = claims.Address,
            NoiseSeed = noiseSeed,
            MaxOverflow = MaxOverflowOf(probesX * probesY),
            Lag = lagBuffer.Address,
            LagProbesX = frame.LagGrid.X,
            LagProbesY = frame.LagGrid.Y,
            Reprojected = reprojected.Address,
            LastCellHistory = cellHistory[1 - parity].Address,
            LastPoints = cellPoints[1 - parity].Address,
            LastMeta = cellMeta[1 - parity].Address,
            LastProbeIrr = probeIrr[1 - parity].Address,
            ProbeIrr = probeIrr[parity].Address,
            Adaptive = adaptiveBuffer.Address,
        };

    // THE CUT'S WARM-UP (issues #234, #402, docs/research/issue-234/README.md). A cache that starts over, or a camera
    // that cuts to a place whose cells the cache lacks, gives the probes' rays no light from the cache. Each frame then
    // adds about one bounce, so the light of a room lit by its bounces fades in over 2 s. A cold frame instead runs
    // CutWarmUpFrames frames of the cache inside itself, before its own probes' rays: each with its own frame index, as
    // the next frame would run them, so that the parity of the cells' light alternates and the sweep frees nothing
    // early. The first CutWarmUpTraces of them trace the probes' rays, which make and claim the cells and teach cell
    // guides; the sweep after each trace anchors the claims of that trace alone. The first CutWarmUpReplaceFrames steps
    // replace each cell's light with the mean of 4 rays (samples = 1.0, filterPass == 0) so each step adds one whole
    // bounce; the remaining steps blend into the running mean up to CacheMaxSamples (filterPass != 0) to smooth 4-ray
    // warm-up variance before the post-cache probe sub-frames run.
    private void WarmCache(FrameContext context, ref ScreenProbePush push, int parity)
    {
        uint baseFlags = push.Flags;
        for (int warm = 1; warm <= CutWarmUpFrames; warm++)
        {
            if (warm <= CutWarmUpTraces)
            {
                bool writeHistory = ((CutWarmUpTraces - warm) & 1) == 0;
                push.Radiance = writeHistory ? radianceScratch.Address : cellHistory[parity].Address;
                push.Filtered = writeHistory ? cellHistory[parity].Address : radianceScratch.Address;
                push.Flags = warm > 1 ? (baseFlags | FlagSelfSteer) : baseFlags;
                DispatchIndirect(
                    context: context,
                    pipeline: trace,
                    push: ref push,
                    indirectBuffer: adaptiveBuffer,
                    offset: AdaptiveProbeDispatchOffset
                );
            }
            Dispatch(context: context, pipeline: cacheSweep, push: ref push, x: CacheCells / 64, y: 1);
            push.FilterPass = warm > CutWarmUpReplaceFrames ? 1u : 0u;
            DispatchIndirect(
                context: context,
                pipeline: cacheWarmUpdate,
                push: ref push,
                indirectBuffer: CacheTable,
                offset: 0
            );
            push.FilterPass = 0;
            ResetCacheDispatches(context);
            frame.FrameIndex++;
            push.FrameIndex = frame.FrameIndex;
        }
        // Final warm-up trace landed in cellHistory[parity]; steer the real frame's trace from it.
        push.Radiance = cellHistory[parity].Address;
        push.Filtered = radianceScratch.Address;
        push.Flags = baseFlags | FlagSelfSteer;
    }

    /// <summary>
    /// Resets the cache header's active-cell dispatch, demand sum, and flat update indirect dispatches before another
    /// sweep and update pass runs in the same frame.
    /// </summary>
    private void ResetCacheDispatches(FrameContext context)
    {
        uint* dispatch = stackalloc uint[4] { 0, 1, 1, 0 };
        uint* tail = stackalloc uint[12] { 0, 0, 0, 0, 0, 1, 1, 0, 0, 1, 1, 0 };
        TransferBarrier(context);
        context.Vk.CmdUpdateBuffer(
            commandBuffer: context.CommandBuffer,
            dstBuffer: CacheTable.Handle,
            dstOffset: 0,
            dataSize: 4 * sizeof(uint),
            pData: dispatch
        );
        context.Vk.CmdUpdateBuffer(
            commandBuffer: context.CommandBuffer,
            dstBuffer: CacheTable.Handle,
            dstOffset: CacheDemandOffset,
            dataSize: 12 * sizeof(uint),
            pData: tail
        );
        TransferBarrier(context);
    }

    /// <summary>The cache's sweep and update (probe_cache.glsl), after the probes' rays.</summary>
    private void RecordCache(FrameContext context, ref ScreenProbePush push, bool timeStep)
    {
        Dispatch(context: context, pipeline: cacheSweep, push: ref push, x: CacheCells / 64, y: 1);
        if (timeStep)
            context.TimeStep("cache sweep");
        DispatchIndirect(context: context, pipeline: cachePlan, push: ref push, indirectBuffer: CacheTable, offset: 0);
        DispatchIndirect(
            context: context,
            pipeline: cacheUpdate,
            push: ref push,
            indirectBuffer: CacheTable,
            offset: CacheRayDispatchOffset
        );
        DispatchIndirect(
            context: context,
            pipeline: cacheReduce,
            push: ref push,
            indirectBuffer: CacheTable,
            offset: CacheReduceDispatchOffset
        );
        if (timeStep)
            context.TimeStep("cache update");
    }

    /// <summary>The steps per pixel: the integration, then the lag field and the temporal filter, whose history the composite reads.</summary>
    private void RecordPixels(FrameContext context, ref ScreenProbePush push, Extent2D extent, bool isLast)
    {
        Dispatch(
            context: context,
            pipeline: integrate,
            push: ref push,
            x: (extent.Width + 7) / 8,
            y: (extent.Height + 7) / 8
        );
        if (isLast)
            context.TimeStep("integration");

        if (isLast)
        {
            // The lag field of the last frame's histories, which this frame's young histories read (THE LAG). The temporal
            // filter then writes this frame's samples in this frame's grid.
            Contract.Requires(SamplesFit(frame.LagGrid));
            Dispatch(context: context, pipeline: lag, push: ref push, x: 1, y: 1);
            context.TimeStep("lag");
        }
        Dispatch(
            context: context,
            pipeline: temporal,
            push: ref push,
            x: (extent.Width + 7) / 8,
            y: (extent.Height + 7) / 8
        );
        if (isLast)
        {
            frame.LagGrid = ProbesOf(extent);
            Contract.Ensures(SamplesFit(frame.LagGrid));
            // The composite reads the history in its fragment stage.
            MemoryBarrier(context, PipelineStageFlags2.FragmentShaderBit | PipelineStageFlags2.ComputeShaderBit);
        }
    }

    /// <summary>The probe records that the last frame placed: 2 float4 per probe (see screen_probe.glsl).</summary>
    internal GpuBuffer PlacedRecords => records[placedParity];

    /// <summary>
    /// The pixel histories that the last frame wrote: the probes' diffuse light per render pixel, a float4 each, in rows of
    /// <see cref="WrittenSize"/>'s width (screen_probe_temporal.comp). The buffer has room for the targets' full extent.
    /// </summary>
    internal GpuBuffer WrittenHistory => histories[placedParity];

    /// <summary>
    /// The pixel counts records that the last frame wrote: 4 uints per render pixel, in rows of <see cref="WrittenSize"/>'s
    /// width (THE COUNTS RECORD in screen_probe_temporal.comp).
    /// </summary>
    internal GpuBuffer WrittenCounts => counts[placedParity];

    /// <summary>
    /// The probes' light of the last frame per render pixel, before the temporal filter: a float4 each, the diffuse light
    /// in rgb with the follow weights in the low bits of red and green (takeFollowWeights in screen_probe.glsl), and the
    /// reflection's shared-exponent word in alpha, in rows of <see cref="WrittenSize"/>'s width.
    /// </summary>
    internal GpuBuffer FreshLight => pixelLight;

    /// <summary>The render size of the last frame, whose pixels <see cref="WrittenHistory"/> holds.</summary>
    internal Extent2D WrittenSize { get; private set; }

    /// <summary>
    /// The probes' frames that the last <see cref="Record"/> ran: its own, and the warm-up's before it.
    /// </summary>
    internal int FramesRun { get; private set; }

    /// <summary>
    /// The cells that the last frame's rays filled, 64 float4 per probe (light, hit distance), while
    /// <see cref="FilterPasses"/> is 0. With steering on, a merged block's ray lights each cell of the block on its
    /// side of the probe's plane by the cell's share (THE BLOCK'S SPREAD in screen_probe_trace.comp), so a test that
    /// reads single cells turns steering off. With filter passes the buffer holds a filtered pass.
    /// </summary>
    internal GpuBuffer RawCells => radianceScratch;

    /// <summary>The hash grid cache: its header, keys, list of active cells and cells (probe_cache.glsl).</summary>
    internal GpuBuffer CacheTable { get; }

    /// <summary>The adaptive corner probe header, tile maps, overflow pixel list, and per-probe kept shares (#411).</summary>
    internal GpuBuffer AdaptiveBuffer => adaptiveBuffer;

    /// <summary>The base probe count of the last rendered frame.</summary>
    internal uint LastBaseProbeCount
    {
        get
        {
            (uint x, uint y) = ProbesOf(WrittenSize);
            return x * y;
        }
    }

    /// <summary>
    /// The ray scene and the cache as this frame's probes read them, for the passes after this one in the frame: the
    /// screen tracer's reflection rays.
    /// </summary>
    public RaySceneReads Reads =>
        new(
            TopLevel: scene.TopLevel,
            Instances: scene.Instances,
            Cache: CacheBounces ? CacheTable.Address : 0,
            FrameIndex: frame.FrameIndex
        );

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
                    | PipelineStageFlags2.DrawIndirectBit
                    | PipelineStageFlags2.FragmentShaderBit
                    | PipelineStageFlags2.ClearBit
                    | PipelineStageFlags2.TransferBit,
                SrcAccessMask =
                    AccessFlags2.ShaderReadBit | AccessFlags2.ShaderWriteBit | AccessFlags2.TransferWriteBit,
                DstStageMask = PipelineStageFlags2.ClearBit | PipelineStageFlags2.TransferBit,
                DstAccessMask = AccessFlags2.TransferWriteBit,
            }
        );
        foreach (GpuBuffer buffer in ClearableBuffers())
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
                DstStageMask = PipelineStageFlags2.TransferBit,
                DstAccessMask = AccessFlags2.TransferWriteBit,
            }
        );
        adaptiveLayout.WriteHeader(context, adaptiveBuffer);
        Barrier(
            context: context,
            new MemoryBarrier2
            {
                SType = StructureType.MemoryBarrier2,
                SrcStageMask = PipelineStageFlags2.ClearBit | PipelineStageFlags2.TransferBit,
                SrcAccessMask = AccessFlags2.TransferWriteBit,
                DstStageMask = PipelineStageFlags2.ComputeShaderBit | PipelineStageFlags2.DrawIndirectBit,
                DstAccessMask =
                    AccessFlags2.ShaderReadBit | AccessFlags2.ShaderWriteBit | AccessFlags2.IndirectCommandReadBit,
            }
        );
        frame.Cleared = true;
        frame.LagGrid = default;
    }

    private IEnumerable<GpuBuffer> ClearableBuffers() =>
        records
            .Concat(histories)
            .Concat(counts)
            .Concat(holds)
            .Concat(cellHistory)
            .Concat(cellPoints)
            .Concat(cellMeta)
            .Concat(probeIrr)
            .Append(radianceScratch)
            .Append(reprojected)
            .Append(lagBuffer)
            .Append(adaptiveBuffer);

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

    /// <summary>
    /// Readies the hash grid cache for this frame: clears the whole table when it is new or when its fixed point started
    /// over (<see cref="MoveCacheOrigin"/>), then writes its header: an empty list of active cells, and the offset from a
    /// camera-relative place to a place from the fixed point.
    /// </summary>
    private void StartCache(FrameContext context)
    {
        RenderHome home = context.Snapshot.Home;
        Double3 eye = home.Origin + (Double3)context.Scene.Camera.Offset;
        TransferBarrier(context);
        CarryCacheFrame(eye: eye, home: home, previous: context.Scene.PreviousView, reset: context.History.Reset);
        bool startsOver = MoveCacheOrigin(eye: eye, home: home);
        frame.CacheEye = eye;
        if (startsOver || !frame.CacheCleared)
        {
            context.Vk.CmdFillBuffer(
                commandBuffer: context.CommandBuffer,
                dstBuffer: CacheTable.Handle,
                dstOffset: 0,
                size: Vk.WholeSize,
                data: 0
            );
            TransferBarrier(context);
            frame.CacheCleared = true;
            cacheCold = true;
        }

        // The eye's place in the cache, and the cache's axes, as the shaders read them (probe_cache.glsl's CacheHeader).
        Double3 offset = frame.CacheAxes.Rotate(eye - frame.CacheOrigin);
        var axes = frame.CacheAxes.ToQuaternion();
        uint* header = stackalloc uint[32];
        header[0] = 0;
        header[1] = 1;
        header[2] = 1;
        header[3] = 0;
        ((float*)header)[4] = (float)offset.X;
        ((float*)header)[5] = (float)offset.Y;
        ((float*)header)[6] = (float)offset.Z;
        header[7] = 0;
        ((float*)header)[8] = axes.X;
        ((float*)header)[9] = axes.Y;
        ((float*)header)[10] = axes.Z;
        ((float*)header)[11] = axes.W;
        // Word 12 is the sum of the active cells' demand, which the sweep adds up from 0.
        header[12] = header[13] = header[14] = header[15] = 0;
        // Words 16..19 are rayDispatch and words 20..23 are reduceDispatch, which cachePlan fills from 0.
        header[16] = 0;
        header[17] = 1;
        header[18] = 1;
        header[19] = 0;
        header[20] = 0;
        header[21] = 1;
        header[22] = 1;
        header[23] = 0;
        for (int pad = 24; pad < 32; pad++)
            header[pad] = 0;
        context.Vk.CmdUpdateBuffer(
            commandBuffer: context.CommandBuffer,
            dstBuffer: CacheTable.Handle,
            dstOffset: 0,
            dataSize: CacheHeaderBytes,
            pData: header
        );
        TransferBarrier(context);
    }

    // THE CACHE'S FIXED POINT: a point near the eye, held in the home's coordinates, at first the point of the home's 1 m
    // lattice nearest the eye, and the cache's axes, at first the home's. The cells' names are places from the point along
    // the axes, so they stay while the camera moves. A change of the coordinates that keeps the world carries both
    // (CarryCacheFrame). It starts over, and the table with it, on the first frame, when the camera changes home or the
    // home's origin shifts without a carry, and when the eye leaves the box of CacheReach around the point along the
    // cache's axes, so that a place in the cache keeps a float step of a few µm. Returns whether it started over.
    private bool MoveCacheOrigin(Double3 eye, in RenderHome home)
    {
        Double3 off = frame.CacheAxes.Rotate(eye - frame.CacheOrigin);
        bool stays =
            frame.CacheOriginSet
            && home.Id == frame.CacheHome
            && home.Shifts == frame.CacheShifts
            && Math.Abs(off.X) <= CacheReach
            && Math.Abs(off.Y) <= CacheReach
            && Math.Abs(off.Z) <= CacheReach;
        if (stays)
            return false;
        frame.CacheOrigin = new(Math.Round(eye.X), Math.Round(eye.Y), Math.Round(eye.Z));
        frame.CacheAxes = DQuaternion.Identity;
        frame.CacheHome = home.Id;
        frame.CacheShifts = home.Shifts;
        frame.CacheOriginSet = true;
        return true;
    }

    // THE CARRY: a hand-off of the camera into another frame, or a shift of its home's origin, changes the coordinates and
    // not the world. The fixed point keeps its place in the world, so its new coordinates are the last eye's place in the
    // new coordinates, from the frame history's previous view, plus the fixed point's place from the last eye, turned by
    // the hand-off's turn of the axes. The cache's axes keep their directions in the world, so they turn against it. The
    // cells keep their names, and the table its light, at any turn (#241). The frame history gives the last eye only while
    // the camera's frame continues without a reset.
    private void CarryCacheFrame(Double3 eye, in RenderHome home, in PreviousView previous, bool reset)
    {
        bool changed =
            home.Id != frame.CacheHome || home.Shifts != frame.CacheShifts || previous.Turn != Quaternion.Identity;
        if (!frame.CacheOriginSet || !changed || reset)
            return;
        frame.CacheOrigin = CarriedCacheOrigin(
            origin: frame.CacheOrigin,
            lastEye: frame.CacheEye,
            eye: eye,
            lastEyeFromEye: previous.Eye,
            turn: previous.Turn
        );
        frame.CacheAxes = CarriedCacheAxes(axes: frame.CacheAxes, turn: previous.Turn);
        frame.CacheHome = home.Id;
        frame.CacheShifts = home.Shifts;
    }

    /// <summary>
    /// The fixed point at <paramref name="origin"/> in the last frame's coordinates, carried into this frame's: the eye at
    /// <paramref name="eye"/>, plus the last eye's place from it, plus the point's place from the last eye at
    /// <paramref name="lastEye"/>, turned by <paramref name="turn"/> from the last frame's axes into this one's.
    /// </summary>
    internal static Double3 CarriedCacheOrigin(
        Double3 origin,
        Double3 lastEye,
        Double3 eye,
        Vector3 lastEyeFromEye,
        Quaternion turn
    ) => eye + (Double3)lastEyeFromEye + DQuaternion.FromQuaternion(turn).Normalized().Rotate(origin - lastEye);

    /// <summary>
    /// The cache's axes <paramref name="axes"/>, a turn from the last frame's axes into the cache's, carried into this
    /// frame's: a direction in the world keeps its coordinates in the cache's axes across the turn <paramref name="turn"/>
    /// from the last frame's axes into this one's.
    /// </summary>
    internal static DQuaternion CarriedCacheAxes(DQuaternion axes, Quaternion turn) =>
        (axes * DQuaternion.FromQuaternion(turn).Normalized().Conjugate()).Normalized();

    /// <summary>
    /// A barrier between every use of the cache: its clear and its header's write, the shaders that read and write it, and
    /// the indirect dispatch that reads its header, in the frame and across frames.
    /// </summary>
    private static void TransferBarrier(FrameContext context)
    {
        const PipelineStageFlags2 stages =
            PipelineStageFlags2.ClearBit
            | PipelineStageFlags2.TransferBit
            | PipelineStageFlags2.ComputeShaderBit
            | PipelineStageFlags2.DrawIndirectBit;
        const AccessFlags2 access =
            AccessFlags2.TransferWriteBit
            | AccessFlags2.ShaderReadBit
            | AccessFlags2.ShaderWriteBit
            | AccessFlags2.IndirectCommandReadBit;
        var barrier = new MemoryBarrier2
        {
            SType = StructureType.MemoryBarrier2,
            SrcStageMask = stages,
            SrcAccessMask = access,
            DstStageMask = stages,
            DstAccessMask = access,
        };
        var dependency = new DependencyInfo
        {
            SType = StructureType.DependencyInfo,
            MemoryBarrierCount = 1,
            PMemoryBarriers = &barrier,
        };
        context.Vk.CmdPipelineBarrier2(context.CommandBuffer, &dependency);
    }

    private void BindDispatch(FrameContext context, Pipeline pipeline, ref ScreenProbePush push)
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
    }

    /// <summary>
    /// Records an indirect compute dispatch from <paramref name="indirectBuffer"/> at <paramref name="offset"/>,
    /// without emitting a barrier after it.
    /// </summary>
    private void DispatchIndirectWithoutBarrier(
        FrameContext context,
        Pipeline pipeline,
        ref ScreenProbePush push,
        GpuBuffer indirectBuffer,
        ulong offset
    )
    {
        BindDispatch(context: context, pipeline: pipeline, push: ref push);
        context.Vk.CmdDispatchIndirect(
            commandBuffer: context.CommandBuffer,
            buffer: indirectBuffer.Handle,
            offset: offset
        );
    }

    /// <summary>
    /// Records an indirect compute dispatch from <paramref name="indirectBuffer"/> at <paramref name="offset"/>, after
    /// a barrier that makes prior writes visible to the indirect command and compute stages, then a barrier before the
    /// next reads.
    /// </summary>
    private void DispatchIndirect(
        FrameContext context,
        Pipeline pipeline,
        ref ScreenProbePush push,
        GpuBuffer indirectBuffer,
        ulong offset
    )
    {
        MemoryBarrier(context, PipelineStageFlags2.ComputeShaderBit | PipelineStageFlags2.DrawIndirectBit);
        DispatchIndirectWithoutBarrier(
            context: context,
            pipeline: pipeline,
            push: ref push,
            indirectBuffer: indirectBuffer,
            offset: offset
        );
        MemoryBarrier(context, PipelineStageFlags2.ComputeShaderBit | PipelineStageFlags2.DrawIndirectBit);
    }

    /// <summary>Records one pass of young-probe SH smoothing without a barrier, for overlap with the cell filter (#377).</summary>
    private void DispatchYoungHarmonics(FrameContext context, ScreenProbePush push, uint pass)
    {
        push.Radiance = pass == 0 ? harmonicsBuffer.Address : harmonicsScratch.Address;
        push.Filtered = pass == 0 ? harmonicsScratch.Address : harmonicsBuffer.Address;
        push.FilterPass = pass;
        DispatchIndirectWithoutBarrier(
            context: context,
            pipeline: harmonicsYoung,
            push: ref push,
            indirectBuffer: adaptiveBuffer,
            offset: AdaptiveYoungDispatchOffset
        );
    }

    /// <summary>Records one dispatch of <paramref name="pipeline"/> without emitting a barrier after it.</summary>
    private void DispatchWithoutBarrier(
        FrameContext context,
        Pipeline pipeline,
        ref ScreenProbePush push,
        uint x,
        uint y
    )
    {
        BindDispatch(context: context, pipeline: pipeline, push: ref push);
        context.Vk.CmdDispatch(commandBuffer: context.CommandBuffer, groupCountX: x, groupCountY: y, groupCountZ: 1);
    }

    /// <summary>Records one dispatch of <paramref name="pipeline"/>, then a barrier before the next reads its writes.</summary>
    private void Dispatch(FrameContext context, Pipeline pipeline, ref ScreenProbePush push, uint x, uint y)
    {
        DispatchWithoutBarrier(context: context, pipeline: pipeline, push: ref push, x: x, y: y);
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
                DstAccessMask =
                    AccessFlags2.ShaderReadBit
                    | AccessFlags2.ShaderWriteBit
                    | (
                        (targetStages & PipelineStageFlags2.DrawIndirectBit) != 0
                            ? AccessFlags2.IndirectCommandReadBit
                            : 0
                    ),
            }
        );

    /// <summary>Recreates the buffers at the size of <paramref name="resized"/>, and rewrites the set. The device must be idle.</summary>
    public void Resize(RenderTargets resized, SurfaceHistory resizedSurfaces)
    {
        DestroyBuffers();
        drawn.Cleared = false;
        targets = resized;
        surfaces = resizedSurfaces;
        Create();
    }

    [System.Diagnostics.CodeAnalysis.MemberNotNull(
        nameof(radianceScratch),
        nameof(reprojected),
        nameof(harmonicsBuffer),
        nameof(harmonicsScratch),
        nameof(movedCells),
        nameof(pixelLight),
        nameof(lagBuffer),
        nameof(adaptiveBuffer),
        nameof(claims),
        nameof(boundShare),
        nameof(boundAlbedo)
    )]
    private void Create()
    {
        Extent2D extent = targets.Extent;
        (uint x, uint y) = ProbesOf(extent);
        uint baseProbes = x * y;
        uint maxOverflowCap = MaxOverflowOf(baseProbes);
        ulong probes = baseProbes + (ulong)maxOverflowCap;
        ulong pixels = extent.Width * (ulong)extent.Height;
        for (int i = 0; i < 2; i++)
        {
            records[i] = Buffer(probes * 32, $"probe records {i}");
            cellHistory[i] = Buffer(probes * Cells * 16, $"probe cell history {i}");
            cellPoints[i] = Buffer(probes * Cells * 4, $"probe cell points {i}");
            cellMeta[i] = Buffer(probes * Cells * 4, $"probe cell metadata {i}");
            probeIrr[i] = Buffer(probes * 8, $"probe irradiance {i}");
            histories[i] = Buffer(pixels * 16, $"probe history {i}");
            counts[i] = Buffer(pixels * 16, $"probe counts records {i}");
            holds[i] = Buffer(pixels * 4, $"probe holds {i}");
        }

        radianceScratch = Buffer(probes * Cells * 16, "probe cells scratch");
        reprojected = Buffer(probes * 4, "probe reprojected indices");
        harmonicsBuffer = Buffer(probes * 7 * 16, "probe harmonics");
        harmonicsScratch = Buffer(probes * 7 * 16, "probe harmonics scratch");
        movedCells = Buffer(probes * 24, "probe moved cells");

        adaptiveLayout = AdaptiveLayout.Of(baseProbes, maxOverflowCap);
        adaptiveBuffer = CreateIndirectStorageBuffer(adaptiveLayout.TotalBytes, "probe adaptive tables");
        // A claim per probe ray, then one per probe for the cell of its guide (probe_guide.glsl's guideCell).
        claims = Buffer(probes * (Cells + 1) * 16, "probe cache claims");
        pixelLight = Buffer(pixels * 16, "probe light per pixel");
        lagBuffer = Buffer((LagRegionCount + 2 * (ulong)baseProbes) * 16, "probe history lag");
        drawn.LagGrid = default;

        BindImages();
        Contract.Ensures(BindsOpenShare());
    }

    // Writes the probes' set's images: the surface test, the motion and contact occlusion's two images, or the empty
    // ones when the renderer makes no contact occlusion.
    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(boundShare), nameof(boundAlbedo))]
    private void BindImages()
    {
        layouts.WriteStorageImage(set: set, binding: 0, image: surfaces.Test);
        layouts.WriteStorageImage(set: set, binding: 1, image: targets.Motion);

        boundShare = contact?.OpenShare ?? emptyShare;
        layouts.WriteStorageImage(
            set: set,
            binding: DescriptorLayouts.ScreenProbeSetOpenShareBinding,
            image: boundShare
        );
        boundAlbedo = contact?.BlockerAlbedo ?? emptyAlbedo;
        layouts.WriteStorageImage(
            set: set,
            binding: DescriptorLayouts.ScreenProbeSetBlockerAlbedoBinding,
            image: boundAlbedo
        );
    }

    /// <summary>Checks the invariants in the class remarks.</summary>
    internal void AssertInvariants() => Contract.Invariant(BindsOpenShare() && SamplesFit(drawn.LagGrid));

    private bool SamplesFit((uint X, uint Y) grid) =>
        (LagRegionCount + 2 * (ulong)grid.X * grid.Y) * 16 <= lagBuffer.Size;

    private bool BindsOpenShare() =>
        boundShare == (contact?.OpenShare ?? emptyShare) && boundAlbedo == (contact?.BlockerAlbedo ?? emptyAlbedo);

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
        foreach (
            GpuBuffer buffer in records
                .Concat(cellHistory)
                .Concat(cellPoints)
                .Concat(cellMeta)
                .Concat(probeIrr)
                .Concat(histories)
                .Concat(counts)
                .Concat(holds)
        )
            buffer.Dispose();
        radianceScratch.Dispose();
        reprojected.Dispose();
        harmonicsBuffer.Dispose();
        harmonicsScratch.Dispose();
        movedCells.Dispose();
        adaptiveBuffer.Dispose();
        pixelLight.Dispose();
        lagBuffer.Dispose();
        claims.Dispose();
    }

    public override void Drew() => drawn = frame;

    /// <summary>The state that the pass carries from frame to frame: see <see cref="frame"/> and <see cref="drawn"/>.</summary>
    private struct Carried
    {
        // The count of the frames of the cache, which the shaders read as the frame index: one per frame, and one per
        // frame of a cut's warm-up.
        public uint FrameIndex;

        // Whether a frame cleared the probe records, pixel histories and cells since the buffers were made.
        public bool Cleared;

        // Whether a frame cleared the hash grid cache since it was made.
        public bool CacheCleared;

        // THE CACHE'S FIXED POINT (MoveCacheOrigin): a point in the coordinates of the camera's physics home, the cache's
        // axes (a turn from the home's axes into the cache's), the eye of the last frame in those coordinates, the home's
        // id and the count of its origin's shifts, and whether a frame placed it yet.
        public Double3 CacheOrigin;
        public DQuaternion CacheAxes;
        public Double3 CacheEye;
        public long CacheHome;
        public long CacheShifts;
        public bool CacheOriginSet;

        // The probe grid of the frame whose temporal filter wrote the lag buffer's samples, or no grid while the buffer
        // holds none: after it is made and after a clear. The lag pass reads the samples in this grid's rows.
        public (uint X, uint Y) LagGrid;
    }

    public override void Dispose()
    {
        DestroyBuffers();
        CacheTable.Dispose();
        emptyShare.Dispose();
        emptyAlbedo.Dispose();
    }

    /// <summary>Byte offsets and capacities of <see cref="adaptiveBuffer"/>, mirrored into AdaptiveHeader (#411).</summary>
    private readonly record struct AdaptiveLayout(
        uint CandidatesOff,
        uint PixelsOff,
        uint Kept0Off,
        uint Kept1Off,
        uint KeptGatheredOff,
        uint TileMap0Off,
        uint TileMap1Off,
        uint MaxBase,
        uint MaxOverflowCap,
        ulong TotalBytes
    )
    {
        public static AdaptiveLayout Of(uint baseProbes, uint maxOverflowCap)
        {
            ulong probes = baseProbes + (ulong)maxOverflowCap;
            uint candidatesOff = (uint)AdaptiveHeaderBytes;
            uint pixelsOff = Align16(candidatesOff + baseProbes * 4u);
            uint kept0Off = Align16(pixelsOff + maxOverflowCap * 4u);
            uint kept1Off = Align16(kept0Off + (uint)probes * 8u);
            uint keptGatheredOff = Align16(kept1Off + (uint)probes * 8u);
            uint tileMap0Off = Align16(keptGatheredOff + (uint)probes * 8u);
            uint tileMap1Off = Align16(tileMap0Off + baseProbes * 4u);
            ulong totalBytes = Math.Max(Align16(tileMap1Off + baseProbes * 4u), AdaptiveHeaderBytes);
            return new(
                CandidatesOff: candidatesOff,
                PixelsOff: pixelsOff,
                Kept0Off: kept0Off,
                Kept1Off: kept1Off,
                KeptGatheredOff: keptGatheredOff,
                TileMap0Off: tileMap0Off,
                TileMap1Off: tileMap1Off,
                MaxBase: baseProbes,
                MaxOverflowCap: maxOverflowCap,
                TotalBytes: totalBytes
            );
        }

        public void WriteHeader(FrameContext context, GpuBuffer buffer)
        {
            // Write fixed section byte offsets into AdaptiveHeader (words 8..19) so shaders address every section
            // cleanly even under dynamic render scale changes (#411).
            uint* words = stackalloc uint[12]
            {
                CandidatesOff,
                PixelsOff,
                Kept0Off,
                MaxBase,
                TileMap0Off,
                TileMap1Off,
                MaxOverflowCap,
                Kept1Off,
                KeptGatheredOff,
                0,
                0,
                0,
            };
            context.Vk.CmdUpdateBuffer(
                commandBuffer: context.CommandBuffer,
                dstBuffer: buffer.Handle,
                dstOffset: AdaptiveLayoutOffset,
                dataSize: 12 * sizeof(uint),
                pData: words
            );
        }
    }
}
