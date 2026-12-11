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
    public ulong Windows;
    public uint ProbesX;
    public uint ProbesY;
    public uint FrameIndex;
    public uint Step;
    public ulong Cache;
    public ulong Claims;
    public ulong LastCounts;
    public ulong Counts;
    public ulong WindowShares;
    public uint Aim;
    public uint AimPadding;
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
/// Under <see cref="CacheBounces"/>, the rays' hits also read the hash grid cache of issue #227 (probe_cache.glsl,
/// docs/research/issue-227/README.md), and two more steps follow the rays: the cache's sweep
/// (screen_probe_cache_sweep.comp), which frees the cells that no ray read and lists the others, and its update
/// (screen_probe_cache.comp), whose rays from each listed cell gather the light of one more bounce.
/// </para>
/// <para>
/// A frame with windows (<see cref="PreparedScene.Windows"/>, issue #219, window_light.glsl) uploads their table. The
/// windows' maps of the outside (screen_probe_window.comp) run beside the rays, and the probes' clear shares of the
/// windows (screen_probe_window_shares.comp) follow them. The harmonics then add each window's light, and the cache's
/// update adds it to its cells.
/// </para>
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

    /// <summary>The cells of the hash grid cache's table: 16 MB of cells, as probe_cache.glsl's CacheCells.</summary>
    public const int CacheCells = 262144;

    // The bytes of the cache's header, of its keys or its list of active cells, and of one cell (probe_cache.glsl).
    private const ulong CacheHeaderBytes = 32;
    private const ulong CacheWordsBytes = 4 * (ulong)CacheCells;
    private const ulong CacheCellBytes = 64;

    // How far the eye can stand from the cache's fixed point along each axis before the cache starts over, in m.
    private const double CacheReach = 64;

    /// <summary>The most windows that a frame gathers, the nearest to the eye: window_light.glsl's MaxWindows.</summary>
    public const int MaxWindows = 64;

    // The bytes of the windows' table: its header, a record of each window, and a map for each slot: the float4 texels of
    // its mip chain, 16 × 16 down to 1 × 1 (window_light.glsl's WindowMapStride).
    private const int WindowRecordBytes = 112;
    private const ulong WindowMapBytes = (16 * 16 + 8 * 8 + 4 * 4 + 2 * 2 + 1) * 16;
    private const ulong WindowTableBytes = 16 + MaxWindows * WindowRecordBytes + MaxWindows * WindowMapBytes;

    /// <summary>
    /// Whether the probes' hits read the hash grid cache of issue #227 for the light of more bounces: on, or off with
    /// TERTIUS_PROBE_CACHE=0, which draws #223's single bounce.
    /// </summary>
    public bool CacheBounces { get; set; } = Environment.GetEnvironmentVariable("TERTIUS_PROBE_CACHE") != "0";

    /// <summary>
    /// The frames of the cache that a cold frame runs inside itself before its own probes' rays (THE CUT'S WARM-UP in
    /// <see cref="WarmCache"/>). Each adds one bounce, and the light of a closed room of albedo 0.8 has 0.8^33 of it left
    /// after them.
    /// </summary>
    private const int CutWarmUpFrames = 32;

    /// <summary>
    /// The first of the <see cref="CutWarmUpFrames"/> that also trace the probes' rays, each with the jitter of its own
    /// frame, so that the cells exist that the rays of the next frames meet. The others run the cache alone. Their
    /// difference stays under CacheDecay (probe_cache.glsl), so that no cell that a probe ray made dies in the warm-up.
    /// </summary>
    private const int CutWarmUpTraces = 8;

    // Whether this frame's cache may hold no light for the view: the frame resets every history, after a camera cut, a
    // change of the camera's frame or of the output size, or at a still's first draw, or the cache started over.
    private bool cacheCold;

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
    private readonly Pipeline cacheSweep;
    private readonly Pipeline cacheUpdate;
    private readonly Pipeline cacheWarmUpdate;
    private readonly Pipeline windowMaps;
    private readonly Pipeline windowShareRays;
    private readonly GpuBuffer windowTable;

    // The windows of this frame: the slot of each one's map, the places of the ones that the table holds, their entities,
    // the table's words, and the hemispheres of their panes.
    private readonly WindowSlots windowSlots = new(MaxWindows);
    private readonly List<int> nearestWindows = [];
    private readonly HashSet<Entity> keptWindows = [];
    private readonly uint[] windowWords = new uint[(16 + MaxWindows * WindowRecordBytes) / 4];
    private Vector4[] paneHemispheres = [];
    private GpuBuffer claims;

    // The clear share of each window slot per tile, in two words by the frame's parity (window_light.glsl, "The shares").
    private GpuBuffer windowShares;
    private bool cacheCleared;

    // THE CACHE'S FIXED POINT (MoveCacheOrigin): a point in the coordinates of the camera's physics home, the home's id and
    // the count of its origin's shifts, and whether a frame placed it yet.
    private Double3 cacheOrigin;
    private long cacheHome;
    private long cacheShifts;
    private bool cacheOriginSet;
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
        Pipeline Kernel(string name, string shader, bool cacheWarmUp = false) =>
            new ComputePipelineDesc
            {
                Name = name,
                Shader = shader,
                Layout = layouts.ScreenProbeLayout,
                Constants = constants with { CacheWarmUp = cacheWarmUp },
            }.Get(device, shaders);

        place = Kernel("probe placement", "screen_probe_place.comp");
        trace = Kernel("probe rays", "screen_probe_trace.comp");
        filter = Kernel("probe filter", "screen_probe_filter.comp");
        harmonics = Kernel("probe harmonics", "screen_probe_harmonics.comp");
        integrate = Kernel("probe integration", "screen_probe_integrate.comp");
        temporal = Kernel("probe temporal", "screen_probe_temporal.comp");
        cacheSweep = Kernel("probe cache sweep", "screen_probe_cache_sweep.comp");
        cacheUpdate = Kernel("probe cache update", "screen_probe_cache.comp");
        cacheWarmUpdate = Kernel("probe cache warm-up update", "screen_probe_cache.comp", cacheWarmUp: true);
        windowMaps = Kernel("probe window maps", "screen_probe_window.comp");
        windowShareRays = Kernel("probe window shares", "screen_probe_window_shares.comp");
        windowTable = GpuBuffer.Create(
            device: device,
            allocator: allocator,
            size: WindowTableBytes,
            usage: BufferUsageFlags.StorageBufferBit
                | BufferUsageFlags.ShaderDeviceAddressBit
                | BufferUsageFlags.TransferDstBit,
            memoryUsage: MemoryUsage.GpuOnly,
            name: "probe windows"
        );
        CacheTable = GpuBuffer.Create(
            device: device,
            allocator: allocator,
            size: CacheHeaderBytes + 2 * CacheWordsBytes + CacheCellBytes * CacheCells,
            usage: BufferUsageFlags.StorageBufferBit
                | BufferUsageFlags.ShaderDeviceAddressBit
                | BufferUsageFlags.TransferDstBit
                | BufferUsageFlags.TransferSrcBit
                | BufferUsageFlags.IndirectBufferBit,
            memoryUsage: MemoryUsage.GpuOnly,
            name: "probe cache"
        );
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
        barriers.Buffer(context.Exposure.Buffer, BufferUse.ShaderRead);
        barriers.Flush(context.Vk, context.CommandBuffer);
        // A frame that resets every history starts the probes from nothing, as the first frame does: the cells of the last
        // frame, which steer this frame's rays, show the view before a camera cut.
        if (!cleared || context.History.Reset)
            Clear(context);
        cacheCold = context.History.Reset;
        if (CacheBounces)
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
        int parity = context.History.Parity;
        placedParity = parity;
        Extent2D extent = context.Extent;
        (uint probesX, uint probesY) = ProbesOf(extent);
        Begin(context);
        int windows = UploadWindows(context);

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
            Cache = CacheBounces ? CacheTable.Address : 0,
            Claims = claims.Address,
            Windows = windows > 0 ? windowTable.Address : 0,
            WindowShares = windowShares.Address,
            Aim = ResearchAim.Word,
        };

        Dispatch(context: context, pipeline: place, push: ref push, x: (probesX + 7) / 8, y: (probesY + 7) / 8);
        context.TimeStep("placement");

        // The windows' maps are few long chains of rays, so they run beside the probes' rays, with no barrier between
        // them, and the GPU fills its idle lanes with the probes' work. Neither writes what the other reads: a map's ray
        // reads the cache and makes no cell, and a cell that a probe ray makes has no anchor and gives no light yet. A
        // cut's warm-up writes the cells' light and reads the maps, so in a cold frame the maps end before it starts.
        push.Filtered = radiance[0].Address;
        bool warm = CacheBounces && cacheCold;
        if (windows > 0 && !ResearchAim.WindowLightsOff)
            Dispatch(context: context, pipeline: windowMaps, push: ref push, x: (uint)windows, y: 1, barrier: warm);
        if (warm)
            WarmCache(context: context, push: ref push, probesX: probesX, probesY: probesY);
        Dispatch(context: context, pipeline: trace, push: ref push, x: probesX, y: probesY);
        context.TimeStep("rays");

        if (windows > 0 && !ResearchAim.WindowLightsOff)
        {
            Dispatch(context: context, pipeline: windowShareRays, push: ref push, x: (probesX + 7) / 8, y: probesY);
            context.TimeStep("window shares");
        }

        if (CacheBounces)
            RecordCache(context, ref push);

        RecordFilter(context: context, push: ref push, probesX: probesX, probesY: probesY);
        Dispatch(context: context, pipeline: harmonics, push: ref push, x: probesX, y: probesY);
        context.TimeStep("harmonics");

        RecordPixels(context: context, push: ref push, extent: extent);
    }

    /// <summary>
    /// Writes the windows' table (window_light.glsl) for this frame: the <see cref="MaxWindows"/> windows nearest the eye,
    /// each with the slot of its map. A window keeps its slot while it stays among them, and a window that takes a free
    /// slot marks it new, so that its map starts over. Returns how many windows the table holds.
    /// </summary>
    private int UploadWindows(FrameContext context)
    {
        List<PreparedWindow> windows = context.Scene.Windows;
        SelectNearestWindows(windows);
        if (nearestWindows.Count == 0)
            return 0;
        FindPaneHemispheres(context.Scene);
        WriteWindowRecords(windows);

        TransferBarrier(context);
        fixed (uint* data = windowWords)
            context.Vk.CmdUpdateBuffer(
                commandBuffer: context.CommandBuffer,
                dstBuffer: windowTable.Handle,
                dstOffset: 0,
                dataSize: (ulong)(16 + nearestWindows.Count * WindowRecordBytes),
                pData: data
            );
        TransferBarrier(context);
        return nearestWindows.Count;
    }

    /// <summary>
    /// Fills <see cref="nearestWindows"/> with the places of the <see cref="MaxWindows"/> windows nearest the eye, and frees
    /// the map slots of the windows that are not among them.
    /// </summary>
    private void SelectNearestWindows(List<PreparedWindow> windows)
    {
        nearestWindows.Clear();
        for (int i = 0; i < windows.Count; i++)
            nearestWindows.Add(i);
        if (nearestWindows.Count > MaxWindows)
        {
            nearestWindows.Sort((a, b) => DistanceOf(windows[a]).CompareTo(DistanceOf(windows[b])));
            nearestWindows.RemoveRange(MaxWindows, nearestWindows.Count - MaxWindows);
        }
        keptWindows.Clear();
        foreach (int i in nearestWindows)
            keptWindows.Add(windows[i].Entity);
        windowSlots.Keep(keptWindows);
    }

    /// <summary>
    /// The hemisphere of each window's pane, by the window's place in the frame's windows: a map's ray that leaves the ray
    /// scene reads it, as a probe's ray reads its own surface's.
    /// </summary>
    private void FindPaneHemispheres(PreparedScene scene)
    {
        if (paneHemispheres.Length < scene.Windows.Count)
            paneHemispheres = new Vector4[scene.Windows.Count];
        Array.Clear(paneHemispheres);
        foreach (ref readonly PreparedInstance p in scene.PlacedSpan)
            if (p.Window is { } pane)
                paneHemispheres[pane] = GpuInstance.HemisphereOf(p.Position, p.Hemisphere);
    }

    /// <summary>Writes the header and a record of each of <see cref="nearestWindows"/> into <see cref="windowWords"/>.</summary>
    private void WriteWindowRecords(List<PreparedWindow> windows)
    {
        windowWords[0] = (uint)nearestWindows.Count;
        Span<float> words = MemoryMarshal.Cast<uint, float>(windowWords);
        for (int k = 0; k < nearestWindows.Count; k++)
        {
            PreparedWindow window = windows[nearestWindows[k]];
            (int slot, bool fresh) = windowSlots.SlotOf(window.Entity);
            int at = (16 + k * WindowRecordBytes) / 4;
            Write(words, at, window.Corner0);
            Write(words, at + 4, window.Corner1);
            Write(words, at + 8, window.Corner2);
            Write(words, at + 12, window.Corner3);
            Write(words, at + 16, window.Front);
            Vector4 hemisphere = paneHemispheres[nearestWindows[k]];
            Write(words, at + 20, new(hemisphere.X, hemisphere.Y, hemisphere.Z));
            words[at + 23] = hemisphere.W;
            windowWords[at + 24] = (uint)slot;
            windowWords[at + 25] = fresh ? 1u : 0u;
        }
    }

    private static void Write(Span<float> words, int at, Vector3 value)
    {
        words[at] = value.X;
        words[at + 1] = value.Y;
        words[at + 2] = value.Z;
    }

    /// <summary>The squared distance of a window's first corner from the eye, by which the nearest windows are kept.</summary>
    private static float DistanceOf(in PreparedWindow window) => window.Corner0.LengthSquared();

    /// <summary>
    /// The spatial filter's passes, which alternate between the two radiance buffers. It leaves the filtered radiance in
    /// <paramref name="push"/>'s <c>Radiance</c>, for the harmonics.
    /// </summary>
    private void RecordFilter(FrameContext context, ref ScreenProbePush push, uint probesX, uint probesY)
    {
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
    }

    // THE CUT'S WARM-UP (issue #234, docs/research/issue-234/README.md). A cache that starts over, or a camera that cuts to
    // a place whose cells the cache lacks, gives the probes' rays no light from the cache. Each frame then adds about one
    // bounce, so the light of a room lit by its bounces fades in over 2 s. A cold frame instead runs CutWarmUpFrames frames
    // of the cache inside itself, before its own probes' rays: each with its own frame index, as the next frame would run
    // them, so that the parity of the cells' light alternates and the sweep frees nothing early. The first
    // CutWarmUpTraces of them trace the probes' rays, which make and claim the cells; the sweep after each trace anchors
    // the claims of that trace alone. Each of these frames' updates replaces the light of every cell with the mean of
    // 4 rays (screen_probe_cache.comp under ShaderConstants.CacheWarmUp), so it adds one whole bounce. Then the frame
    // traces its own rays, which read the warm cache, and runs its own sweep and update.
    private void WarmCache(FrameContext context, ref ScreenProbePush push, uint probesX, uint probesY)
    {
        for (int warm = 1; warm <= CutWarmUpFrames; warm++)
        {
            if (warm <= CutWarmUpTraces)
                Dispatch(context: context, pipeline: trace, push: ref push, x: probesX, y: probesY);
            Dispatch(context: context, pipeline: cacheSweep, push: ref push, x: CacheCells / 64, y: 1);
            DispatchIndirect(context: context, pipeline: cacheWarmUpdate, push: ref push);
            EmptyCacheList(context);
            frameIndex++;
            push.FrameIndex = frameIndex;
        }
    }

    /// <summary>Writes an empty list of active cells into the cache's header, for the next sweep.</summary>
    private void EmptyCacheList(FrameContext context)
    {
        uint* dispatch = stackalloc uint[4] { 0, 1, 1, 0 };
        TransferBarrier(context);
        context.Vk.CmdUpdateBuffer(
            commandBuffer: context.CommandBuffer,
            dstBuffer: CacheTable.Handle,
            dstOffset: 0,
            dataSize: 4 * sizeof(uint),
            pData: dispatch
        );
        TransferBarrier(context);
    }

    /// <summary>The cache's sweep and update (probe_cache.glsl), after the probes' rays.</summary>
    private void RecordCache(FrameContext context, ref ScreenProbePush push)
    {
        Dispatch(context: context, pipeline: cacheSweep, push: ref push, x: CacheCells / 64, y: 1);
        context.TimeStep("cache sweep");
        DispatchIndirect(context: context, pipeline: cacheUpdate, push: ref push);
        context.TimeStep("cache update");
    }

    /// <summary>The steps per pixel: the integration and the temporal filter, whose history the composite reads.</summary>
    private void RecordPixels(FrameContext context, ref ScreenProbePush push, Extent2D extent)
    {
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

    /// <summary>The hash grid cache: its header, keys, list of active cells and cells (probe_cache.glsl).</summary>
    internal GpuBuffer CacheTable { get; }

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
        if (MoveCacheOrigin(eye: eye, home: home) || !cacheCleared)
        {
            context.Vk.CmdFillBuffer(
                commandBuffer: context.CommandBuffer,
                dstBuffer: CacheTable.Handle,
                dstOffset: 0,
                size: Vk.WholeSize,
                data: 0
            );
            TransferBarrier(context);
            cacheCleared = true;
            cacheCold = true;
        }

        Double3 offset = eye - cacheOrigin;
        uint* header = stackalloc uint[8];
        header[0] = 0;
        header[1] = 1;
        header[2] = 1;
        header[3] = 0;
        ((float*)header)[4] = (float)offset.X;
        ((float*)header)[5] = (float)offset.Y;
        ((float*)header)[6] = (float)offset.Z;
        header[7] = 0;
        context.Vk.CmdUpdateBuffer(
            commandBuffer: context.CommandBuffer,
            dstBuffer: CacheTable.Handle,
            dstOffset: 0,
            dataSize: CacheHeaderBytes,
            pData: header
        );
        TransferBarrier(context);
    }

    // THE CACHE'S FIXED POINT: the point of the home's 1 m lattice nearest the eye, held in the home's coordinates. The
    // cells' names are places from it, so they stay while the camera moves. It starts over, and the table with it, on the
    // first frame, when the camera changes home, when the home's origin shifts, and when the eye leaves the box of
    // CacheReach around it, so that a place in the cache keeps a float step of a few µm. Returns whether it started over.
    private bool MoveCacheOrigin(Double3 eye, in RenderHome home)
    {
        Double3 off = eye - cacheOrigin;
        bool stays =
            cacheOriginSet
            && home.Id == cacheHome
            && home.Shifts == cacheShifts
            && Math.Abs(off.X) <= CacheReach
            && Math.Abs(off.Y) <= CacheReach
            && Math.Abs(off.Z) <= CacheReach;
        if (stays)
            return false;
        cacheOrigin = new(Math.Round(eye.X), Math.Round(eye.Y), Math.Round(eye.Z));
        cacheHome = home.Id;
        cacheShifts = home.Shifts;
        cacheOriginSet = true;
        return true;
    }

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

    /// <summary>
    /// Records the cache's update by the indirect dispatch whose arguments the sweep counted in the cache's header, after a
    /// barrier that makes the sweep's writes visible to the dispatch's command, then a barrier before the next reads.
    /// </summary>
    private void DispatchIndirect(FrameContext context, Pipeline pipeline, ref ScreenProbePush push)
    {
        var barrier = new MemoryBarrier2
        {
            SType = StructureType.MemoryBarrier2,
            SrcStageMask = PipelineStageFlags2.ComputeShaderBit,
            SrcAccessMask = AccessFlags2.ShaderWriteBit,
            DstStageMask = PipelineStageFlags2.DrawIndirectBit | PipelineStageFlags2.ComputeShaderBit,
            DstAccessMask =
                AccessFlags2.IndirectCommandReadBit | AccessFlags2.ShaderReadBit | AccessFlags2.ShaderWriteBit,
        };
        var dependency = new DependencyInfo
        {
            SType = StructureType.DependencyInfo,
            MemoryBarrierCount = 1,
            PMemoryBarriers = &barrier,
        };
        context.Vk.CmdPipelineBarrier2(context.CommandBuffer, &dependency);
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
        context.Vk.CmdDispatchIndirect(commandBuffer: context.CommandBuffer, buffer: CacheTable.Handle, offset: 0);
        MemoryBarrier(context, PipelineStageFlags2.ComputeShaderBit);
    }

    /// <summary>
    /// Records one dispatch of <paramref name="pipeline"/>, then a barrier before the next reads its writes. Without
    /// <paramref name="barrier"/>, the next dispatch runs beside this one and must neither read nor write what it writes.
    /// </summary>
    private void Dispatch(
        FrameContext context,
        Pipeline pipeline,
        ref ScreenProbePush push,
        uint x,
        uint y,
        bool barrier = true
    )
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
        if (barrier)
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

    [System.Diagnostics.CodeAnalysis.MemberNotNull(
        nameof(harmonicsBuffer),
        nameof(pixelLight),
        nameof(claims),
        nameof(windowShares)
    )]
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
        claims = Buffer(probes * Cells * 16, "probe cache claims");
        windowShares = Buffer(probes * MaxWindows * 2 * 4, "probe window shares");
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
        claims.Dispose();
        windowShares.Dispose();
    }

    public override void Dispose()
    {
        DestroyBuffers();
        CacheTable.Dispose();
        windowTable.Dispose();
    }
}
