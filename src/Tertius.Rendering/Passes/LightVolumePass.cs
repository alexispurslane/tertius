using System.Globalization;
using System.Numerics;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>Captures surface paint and a few planes per cell in camera-centered shells with one compute dispatch, shades painted patches and sweeps cell-center light through the grids.</summary>
internal sealed unsafe class LightVolumePass : RenderPass
{
    // The grids' shape, as volume_layout.glsl has it: the cells per axis that each level stores, 16 for the two fine
    // levels and 18 for the outer one. A level's share falls to 0 over its outermost layer of cells, centered on the
    // camera (volume.glsl, shareAt).
    private const int Levels = 3;
    private const int FineSide = 16;
    private const int OuterSide = 18;
    private const int OuterWidth = 1;
    private const int Directions = 32;
    private const int Taps = 27;
    private const int CellCount = (Levels - 1) * FineSide * FineSide * FineSide + OuterSide * OuterSide * OuterSide;

    // The shading pass's raster: one pixel per cell face, FaceColumns to a row (volume_layout.glsl). The row is at most
    // 4,096 pixels: Vulkan guarantees that width (maxFramebufferWidth and maxViewportDimensions[0]) on every device.
    private const int FaceColumns = 4096;
    private const int FaceRows = (CellCount * 6 + FaceColumns - 1) / FaceColumns;

    // How far past its bounding sphere an instance can reach a level's grid, as a share of the level's cell width. Its
    // bins lie within its triangles' bounds, and its samples and its paint lie 1 mm in front of its surface
    // (CaptureInset), less than this.
    private const float CaptureReach = 1f / 64;

    internal const uint CounterOffset = Levels * 16;
    private const uint HeaderBytes = Levels * 16 + 16;
    private const uint SurfaceBytes = CellCount * 6 * 48;

    // The surfaces' places, the plain sums of the lasting surface and the movers' sums, six uvec4 per cell face
    // (LightGrid.surfacePlaces), right after the records.
    private const uint PlaceBytes = CellCount * 6 * 96;

    /// <summary>The planes that each cell keeps (volume.glsl, THE PLANES).</summary>
    internal const int PlanesPerCell = 6;

    // The planes, one packed 64-bit plane per slot (volume.glsl, THE PLANES), right after the places. The reduce pass
    // (volume_planes.comp) writes every slot of every cell in each frame, so the frame's clear leaves them alone.
    internal const uint PlanesOffset = HeaderBytes + SurfaceBytes + PlaceBytes;
    internal const uint PlanesBytes = CellCount * PlanesPerCell * 8;
    private const uint ClearBytes = 16 + SurfaceBytes + PlaceBytes;
    private const uint DirectLightBytes = CellCount * 6 * 32 * 2;
    private const uint VisMaskBytes = CellCount * 6 * 4;

    // The cell faces' records and visibility masks, for the test hook VulkanRenderer.ReadVolumeFaceVisibility.
    internal const uint SurfacesOffset = HeaderBytes;
    internal const uint SurfacesLength = SurfaceBytes;
    internal const uint VisMaskOffset = PlanesOffset + PlanesBytes + DirectLightBytes;
    internal const uint VisMaskLength = VisMaskBytes;
    private const uint TapBytes = CellCount * Taps * 8;
    private const uint SweepPrepBytes = CellCount * Directions * 16;
    private const uint FieldBytes = CellCount * Directions * 8;

    // The taps, the sweep's prepared words and the field, for the test hooks VulkanRenderer.ReadVolumeTaps,
    // ReadVolumeSweepPrep and ReadVolumeField.
    internal const uint TapsOffset = VisMaskOffset + VisMaskBytes;
    internal const uint TapsLength = TapBytes;
    internal const uint SweepPrepOffset = TapsOffset + TapBytes;
    internal const uint SweepPrepLength = SweepPrepBytes;
    internal const uint FieldOffset = SweepPrepOffset + SweepPrepBytes;
    internal const uint FieldLength = FieldBytes;
    private const uint BounceBytes = CellCount * 6 * 16;
    private const uint FilteredBytes = CellCount * 12 * 16;

    /// <summary>The bins of each cell (volume.glsl, THE BINS): six signed facings times three height thirds.</summary>
    internal const int BinsPerCell = 18;

    /// <summary>The words of a bin: the area, three of area times normal, three of area times place, and the mask.</summary>
    internal const int BinWords = 8;

    // The bins live from the capture to the reduce pass. The prep pass writes the sweep's prepared words and the sweeps
    // write the field only after it, and every pass reads both within the frame that wrote them. So the bins share the
    // memory of the prepared words and the field (volume.glsl, LightBins), and the frame clears them before the capture.
    internal const uint BinsOffset = SweepPrepOffset;
    internal const uint BinsBytes = CellCount * BinsPerCell * BinWords * 4;

    // Each cell's field point (volume.glsl, THE FIELD POINT), after the filtered lobes: 36,350,272 bytes in. The reduce
    // pass (volume_planes.comp) writes every cell's in each frame, so the frame's clear leaves them alone.
    internal const uint FieldPointsOffset =
        PlanesOffset
        + PlanesBytes
        + DirectLightBytes
        + VisMaskBytes
        + TapBytes
        + SweepPrepBytes
        + FieldBytes
        + BounceBytes
        + FilteredBytes;
    internal const uint FieldPointsBytes = CellCount * 4;

    /// <summary>
    /// A cell's field point from its packed word (volume.glsl, packFieldPoint): the offset from the cell's center in
    /// cells, three signed 10-bit steps of 1/1024 cell in bits 0 to 9 (x), 10 to 19 (y) and 20 to 29 (z).
    /// </summary>
    internal static Vector3 UnpackFieldPoint(uint word)
    {
        static float Axis(uint word, int shift) => ((int)(word << (22 - shift)) >> 22) / 1024f;
        return new(x: Axis(word, 0), y: Axis(word, 10), z: Axis(word, 20));
    }

    // The list of border taps (LightGrid.borderTaps), after the field points: 36,406,368 bytes in.
    private const uint BorderTapsOffset = FieldPointsOffset + FieldPointsBytes;

    // The tap slot of the vector (0, 0, 0): a cell's own center, which volume_source_border.comp hands off to the coarser
    // grid where the cell's share is below 1.
    private const int HandoffSlot = 13;

    // How near a face, in cells, a cell's share can fall below 1: a grid's corner lies up to half a cell off the camera's
    // middle (GridOrigin), and the snap switch of #75 (DebugVolumeSnap) moves it by less than one cell more.
    private const int FadingShell = 2;

    // vkCmdUpdateBuffer copies at most 65,536 bytes per call.
    private const int UpdateBytes = 65536;

    private static readonly uint[] BorderTapList = BorderTaps();

    /// <summary>
    /// The size of the volume's buffer in bytes: 36,598,784 (34.90 MiB). Holds grid headers, surfaces, surface places,
    /// six packed planes per cell, per-group direct light, 27-bit face visibility masks, 27-tap transfer packs, packed
    /// sweep preparation words and the cell-center field (which the bins share from the capture to the reduce pass),
    /// bounce-1 face radiances, filtered directional lobes, each cell's field point and the list of border taps.
    /// </summary>
    internal static readonly uint BufferBytes = BorderTapsOffset + (uint)BorderTapList.Length * 4;

    // The bits of GpuCaptureJob.Flags, as volume_capture.comp reads them: the instance's facts, then what the job
    // captures on its level.
    private const uint MirroredFlag = 1;
    private const uint AtRestFlag = 2;
    private const uint CutoutFlag = 4;
    private const uint PaintFlag = 8;
    private const uint PlanesFlag = 16;

    // The triangles of one workgroup of the capture (volume_capture.comp, GroupSize).
    private const uint CaptureGroupSize = 64;

    /// <summary>
    /// The largest error of the level of detail that the capture reads on a grid level, times the instance's largest
    /// scale axis, as a share of the width of that grid level's columns (<see cref="CapturedLevelOf"/>). The capture
    /// samples a cell's surface in ColumnsPerSide × ColumnsPerSide columns along each triangle's axis
    /// (volume_capture.comp).
    /// </summary>
    internal const float LodErrorShare = 0.5f;

    /// <summary>The capture's columns along each side of a cell: the paint's samples and the planes' mask bits.</summary>
    private const int ColumnsPerSide = 4;

    /// <summary>
    /// The names of the steps of each bounce, for the step timings (RendererOptions.StepTimestamps): the parallel sweep
    /// prep, the sweep of each level from the outer grid in, and the filter. Made once, so that a frame without step
    /// timings allocates nothing.
    /// </summary>
    private static readonly string[][] BounceSteps =
    [
        .. Enumerable
            .Range(1, 2)
            .Select(bounce =>
                (string[])
                    [
                        $"bounce {bounce} prep",
                        .. Enumerable
                            .Range(0, Levels)
                            .Reverse()
                            .Select(level =>
                                string.Create(
                                    CultureInfo.InvariantCulture,
                                    $"bounce {bounce} sweep of the {0.25 * (1 << level)} m grid"
                                )
                            ),
                        $"bounce {bounce} filter",
                    ]
            ),
    ];

    // The debug switch TERTIUS_DEBUG_VOLUME_SNAP (#75): how far each grid's snap moves, in fractions of a cell.
    private readonly float[] snapMoves = DebugVolumeSnap.Selected();

    // The frame's capture jobs, reused from frame to frame, which grows when a frame needs more.
    private GpuCaptureJob[] captureJobs = new GpuCaptureJob[64];

    // Whether the buffer holds the list of border taps, which the first frame writes and no frame clears.
    private bool borderTapsWritten;
    private readonly DescriptorLayouts layouts;
    private readonly DescriptorSet set;
    private readonly Pipeline capture;
    private readonly Pipeline shading;
    private readonly Pipeline outgoing;
    private readonly Pipeline restrictSurface;
    private readonly Pipeline planes;
    private readonly Pipeline visibility;
    private readonly Pipeline source;
    private readonly Pipeline sourceBorder;
    private readonly Pipeline prep;
    private readonly Pipeline sweep;
    private readonly Pipeline filter;
    private readonly Pipeline bounce;

    public LightVolumePass(
        VulkanDevice device,
        DeviceAllocator allocator,
        DescriptorLayouts layouts,
        ShaderLibrary shaders,
        ShaderConstants constants
    )
    {
        this.layouts = layouts;
        Buffer = GpuBuffer.Create(
            device: device,
            allocator: allocator,
            size: BufferBytes,
            usage: BufferUsageFlags.StorageBufferBit
                | BufferUsageFlags.TransferDstBit
                | BufferUsageFlags.TransferSrcBit,
            memoryUsage: MemoryUsage.GpuOnly,
            name: "directional light volume"
        );
        try
        {
            set = layouts.AllocateVolumeSet();
            layouts.WriteBuffer(set: set, binding: 0, type: DescriptorType.StorageBuffer, buffer: Buffer);

            // The capture reads each mesh's corners through the geometry buffers' addresses.
            capture = new ComputePipelineDesc
            {
                Name = "volume_capture",
                Shader = "volume_capture.comp",
                Layout = layouts.VolumeCaptureLayout,
            }.Get(device, shaders);
            shading = Graphics("volume_shade");

            outgoing = Compute("volume_outgoing");
            restrictSurface = Compute("volume_restrict");
            planes = Compute("volume_planes");
            visibility = Compute("volume_vis");
            source = Compute("volume_source");
            sourceBorder = Compute("volume_source_border");
            prep = Compute("volume_prep");
            sweep = Compute("volume_sweep");
            filter = Compute("volume_filter");
            bounce = Compute("volume_bounce");
        }
        catch
        {
            Dispose();
            throw;
        }

        Pipeline Graphics(string name) =>
            new GraphicsPipelineDesc
            {
                Name = name,
                VertexShader = name + ".vert",
                FragmentShader = name + ".frag",
                Layout = layouts.VolumeShadeLayout,
                ColorFormats = [],
                VertexInput = VertexInput.None,
                CullMode = CullModeFlags.None,
                Constants = constants,
            }.Get(device, shaders);
        Pipeline Compute(string name) =>
            new ComputePipelineDesc
            {
                Name = name,
                Shader = name + ".comp",
                Layout = layouts.VolumeSweepLayout,
            }.Get(device, shaders);
    }

    public override string Name => "directional light volume";
    public GpuBuffer Buffer { get; }

    /// <summary>
    /// Whether the pass stops after the reduce pass, so that the bins stay in their memory for a test to read
    /// (VulkanRenderer.KeepVolumeBins).
    /// </summary>
    internal bool KeepBins { get; set; }

    /// <summary>
    /// Whether a sphere, camera-relative, can reach a cell of the outer grid. The grid's center lies at most half a cell
    /// from the camera along any axis, so the grid lies within (OuterSide + 1) / 2 cells of the camera.
    /// </summary>
    public static bool Intersects(Vector3 center, float radius) =>
        MathF.Max(MathF.Abs(center.X), MathF.Max(MathF.Abs(center.Y), MathF.Abs(center.Z)))
        <= (OuterSide + 1) * 0.5f * OuterWidth + radius;

    // The cells per axis that a level stores.
    private static int SideOf(int level) => level == Levels - 1 ? OuterSide : FineSide;

    // How far from the camera, in the level's cells along the camera frame's axes, every fragment lies in a cell whose
    // share is 1 (cellShare in volume.glsl).
    private static float FullCellShareReach(int level) => SideOf(level) * 0.5f - 1.5f;

    private static uint WorkGroups(int cells) => (uint)(cells + 63) / 64;

    /// <summary>
    /// The taps that volume_source_border.comp computes, one entry each, cell | slot &lt;&lt; 16. The list holds each tap
    /// whose source cell lies outside its grid, and the handoff tap of each cell within <see cref="FadingShell"/> cells of
    /// a face of a grid that has a coarser one. The shader still checks each tap's share, so a handoff tap whose share is 1
    /// in a frame does nothing. The entries go slot by slot, so the invocations of one wave march alike rays.
    /// </summary>
    internal static uint[] BorderTaps()
    {
        var taps = new List<uint>();
        for (int slot = 0; slot < Taps; slot++)
        {
            (int X, int Y, int Z) v = (slot % 3 - 1, slot / 3 % 3 - 1, slot / 9 - 1);
            int first = 0;
            for (int level = 0; level < Levels; level++)
            {
                int side = SideOf(level);
                for (int i = 0; i < side * side * side; i++)
                {
                    (int X, int Y, int Z) c = (i % side, i / side % side, i / (side * side));
                    bool listed =
                        slot == HandoffSlot
                            ? level + 1 < Levels && NearFace(c: c, side: side)
                            : !Inside(c: (c.X - v.X, c.Y - v.Y, c.Z - v.Z), side: side);
                    if (listed)
                        taps.Add((uint)(first + i) | ((uint)slot << 16));
                }
                first += side * side * side;
            }
        }
        return [.. taps];

        static bool Inside((int X, int Y, int Z) c, int side) =>
            c.X >= 0 && c.Y >= 0 && c.Z >= 0 && c.X < side && c.Y < side && c.Z < side;
        static bool NearFace((int X, int Y, int Z) c, int side) =>
            !Inside(c: (c.X - FadingShell, c.Y - FadingShell, c.Z - FadingShell), side: side - 2 * FadingShell);
    }

    /// <summary>
    /// The low corner of a grid along one axis, in camera-relative meters: the grid's cells lie on the lattice of
    /// <paramref name="width"/> through the camera frame's origin at <paramref name="anchor"/>, and its middle is the
    /// lattice point nearest the camera, so the grid snaps by one cell when the camera crosses the middle between two
    /// lattice points. <paramref name="snap"/> moves that crossing by its fraction of a cell (DebugVolumeSnap), and 0
    /// keeps it.
    /// </summary>
    internal static float GridOrigin(double anchor, float width, int side, double snap) =>
        (float)(Math.IEEERemainder(anchor - snap * width, width) + snap * width) - side / 2 * width;

    public override void Record(FrameContext context)
    {
        Span<Vector4> grids = stackalloc Vector4[Levels];
        PlaceGrids(context, grids);
        Use(context, BufferUse.TransferDestination);
        fixed (Vector4* data = grids)
            context.Vk.CmdUpdateBuffer(
                commandBuffer: context.CommandBuffer,
                dstBuffer: Buffer.Handle,
                dstOffset: 0,
                dataSize: Levels * 16,
                pData: data
            );
        if (!borderTapsWritten)
        {
            WriteBorderTaps(context);
            borderTapsWritten = true;
        }
        context.Vk.CmdFillBuffer(
            commandBuffer: context.CommandBuffer,
            dstBuffer: Buffer.Handle,
            dstOffset: CounterOffset,
            size: ClearBytes,
            data: 0
        );
        context.Vk.CmdFillBuffer(
            commandBuffer: context.CommandBuffer,
            dstBuffer: Buffer.Handle,
            dstOffset: BinsOffset,
            size: BinsBytes,
            data: 0
        );

        Capture(context, grids);
        context.TimeStep("capture");
        // Before restriction, each cell face sees only the surface captured in its own cell.
        ShadeFaces(context);
        context.TimeStep("shading");
        Dispatch(context: context, pipeline: outgoing, index: 0, x: WorkGroups(CellCount), y: 6);
        context.TimeStep("outgoing light");
        for (uint parent = 1; parent < Levels; parent++)
        {
            int side = SideOf((int)parent);
            Dispatch(
                context: context,
                pipeline: restrictSurface,
                index: parent,
                x: WorkGroups(side * side * side),
                y: 6
            );
        }
        context.TimeStep("transfer to the coarser grids");
        Dispatch(context: context, pipeline: planes, index: 0, x: WorkGroups(CellCount), y: 1);
        context.TimeStep("planes");
        if (KeepBins)
            return;

        Dispatch(context: context, pipeline: visibility, index: 0, x: WorkGroups(CellCount), y: 6);
        context.TimeStep("face visibility");
        Dispatch(context: context, pipeline: source, index: 0, x: WorkGroups(CellCount), y: Taps);
        // One invocation per listed tap: most taps lie inside their grid and belong to volume_source.comp, so a dispatch
        // over every cell and slot would leave most lanes of a wave idle while a few march their rays.
        uint borderTaps = (uint)BorderTapList.Length;
        Dispatch(context: context, pipeline: sourceBorder, index: borderTaps, x: WorkGroups((int)borderTaps), y: 1);
        context.TimeStep("tap visibility");
        RecordBounces(context);
    }

    private void RecordBounces(FrameContext context)
    {
        for (uint bouncePass = 0; bouncePass <= 1; bouncePass++)
        {
            string[] steps = BounceSteps[bouncePass];
            Dispatch(context: context, pipeline: prep, index: bouncePass, x: WorkGroups(CellCount), y: Directions);
            context.TimeStep(steps[0]);
            for (int level = Levels - 1; level >= 0; level--)
            {
                Dispatch(context: context, pipeline: sweep, index: (uint)level, x: Directions, y: 1);
                context.TimeStep(steps[1 + Levels - 1 - level]);
            }
            Dispatch(context: context, pipeline: filter, index: bouncePass, x: WorkGroups(CellCount), y: 6);
            context.TimeStep(steps[^1]);
            if (bouncePass == 0)
            {
                Dispatch(context: context, pipeline: bounce, index: 0, x: WorkGroups(CellCount), y: 6);
                context.TimeStep("bounce 1 bounce");
            }
        }
    }

    // The grids of this frame, finest first: each one's low corner in camera-relative meters and its cell width in w.
    private void PlaceGrids(FrameContext context, Span<Vector4> grids)
    {
        Double3 anchor = ShadowCascades.Anchor(context.Snapshot.OriginInFrame, context.Scene.Camera.Offset);
        for (int level = 0; level < Levels; level++)
        {
            float width = 0.25f * (1 << level);
            int side = SideOf(level);
            float move = snapMoves[level];
            grids[level] = new(
                x: GridOrigin(anchor: anchor.X, width: width, side: side, snap: move),
                y: GridOrigin(anchor: anchor.Y, width: width, side: side, snap: move),
                z: GridOrigin(anchor: anchor.Z, width: width, side: side, snap: move),
                w: width
            );
        }
    }

    // Evaluates the lights once per cell face with paint (volume_shade.frag).
    private void ShadeFaces(FrameContext context)
    {
        context.Barriers.Image(context.Shadows.Image, ImageUse.SampledFragment);
        context.ShadowAtlas?.DeclareSampled(context.Barriers, ImageUse.SampledFragment);
        BeginRaster(context, shading, new(FaceColumns, FaceRows));
        context.Vk.CmdDraw(
            commandBuffer: context.CommandBuffer,
            vertexCount: 3,
            instanceCount: 1,
            firstVertex: 0,
            firstInstance: 0
        );
        context.Vk.CmdEndRendering(context.CommandBuffer);
    }

    // Takes the paint and the bins of every captured instance with one dispatch of volume_capture.comp over the
    // frame's job table.
    private void Capture(FrameContext context, ReadOnlySpan<Vector4> grids)
    {
        int count = CaptureJobsOf(context, grids, out uint groups);
        if (groups == 0)
            return;
        HostArray<GpuCaptureJob> table = context.Frame.CaptureJobs;
        table.Write(captureJobs.AsSpan(0, count));

        context.Barriers.Buffer(context.Geometry.VertexBuffer, BufferUse.ComputeRead);
        context.Barriers.Buffer(context.Geometry.IndexBuffer, BufferUse.ComputeRead);
        context.Barriers.Buffer(context.Materials.Buffer, BufferUse.ComputeRead);
        context.Barriers.Buffer(Buffer, BufferUse.ComputeWrite);
        PipelineLayout layout = layouts.VolumeCaptureLayout;
        context.BeginComputePass(pipeline: capture, layout: layout, passSet: set);
        var push = new CapturePushConstants
        {
            Jobs = table.Buffer.Address,
            JobCount = (uint)count,
            Groups = groups,
        };
        context.Vk.CmdPushConstants(
            commandBuffer: context.CommandBuffer,
            layout: layout,
            stageFlags: ShaderStageFlags.ComputeBit,
            offset: 0,
            size: (uint)sizeof(CapturePushConstants),
            pValues: &push
        );
        (uint x, uint y) = ComputeLimits.Grid(groups);
        context.Vk.CmdDispatch(commandBuffer: context.CommandBuffer, groupCountX: x, groupCountY: y, groupCountZ: 1);
    }

    // Fills captureJobs with the jobs of each captured instance and level, in instance order, and returns their count: one
    // job per run of the mesh's clusters that reach the level's grid (NextReachingRun), or one job of all its triangles
    // for a mesh without cluster boxes. An instance takes each level that it reaches, from the finest, and each job says
    // what the level takes from it. Its bins stop after the first level that holds it whole: volume_restrict.comp adds
    // that level's bins into every coarser one. Its paint stops after the first level whose cells of share 1 hold it
    // whole (FullCellShareReach), less one cell of the next coarser level for an instance at rest, whose lasting surface
    // that level also places.
    private int CaptureJobsOf(FrameContext context, ReadOnlySpan<Vector4> grids, out uint groups)
    {
        int count = 0;
        groups = 0;
        foreach (ref readonly PreparedInstance p in context.Scene.PlacedSpan)
        {
            if (!Captures(p))
                continue;
            MeshInfo mesh = context.Scene.Meshes[p.Mesh];
            GpuCaptureJob instance = InstanceJobOf(context, p, mesh);
            float fromCamera = MathF.Max(
                MathF.Abs(p.Position.X),
                MathF.Max(MathF.Abs(p.Position.Y), MathF.Abs(p.Position.Z))
            );
            uint takes = PaintFlag | PlanesFlag;
            for (int level = 0; level < Levels && takes != 0; level++)
            {
                Vector4 grid = grids[level];
                int side = SideOf(level);
                if (!ReachesGrid(position: p.Position, radius: p.Radius, grid: grid, side: side))
                    continue;
                int lod = CapturedLevelOf(mesh: mesh, scale: p.Scale, gridLevel: level, cellWidth: grid.W);
                (ulong indices, _) = context.Geometry.AddressesOf(mesh: mesh, level: lod);
                GpuCaptureJob job = instance with
                {
                    Indices = indices,
                    Grid = grid,
                    FinerGrid = level > 0 ? grids[level - 1] : default,
                    Level = (uint)level,
                    Flags = instance.Flags | takes,
                };
                AddLevelJobs(
                    job: job,
                    clusters: mesh.ClustersOf(lod),
                    triangles: mesh.RangeOf(lod).IndexCount / 3,
                    side: side,
                    count: ref count,
                    groups: ref groups
                );
                if (InsideGrid(position: p.Position, radius: p.Radius, grid: grid, side: side))
                    takes &= ~PlanesFlag;
                float lastingReach = p.AtRest && level + 1 < Levels ? grids[level + 1].W : 0;
                if (fromCamera + p.Radius < FullCellShareReach(level) * grid.W - lastingReach)
                    takes &= ~PaintFlag;
            }
        }

        return count;
    }

    // Adds the jobs of `job` on its level: one job per run of the `clusters` of the level of detail that it reads that
    // reach the level's grid, or one job of all its `triangles` when the clusters are null.
    private void AddLevelJobs(
        in GpuCaptureJob job,
        ClusterBox[]? clusters,
        uint triangles,
        int side,
        ref int count,
        ref uint groups
    )
    {
        if (clusters is null)
        {
            AddJob(job: job, first: 0, end: triangles, count: ref count, groups: ref groups);
            return;
        }

        // The grid's box, grown by the reach of a triangle's samples past it.
        Vector4 grid = job.Grid;
        Vector3 low = new Vector3(grid.X, grid.Y, grid.Z) - new Vector3(CaptureReach * grid.W);
        Vector3 high = low + new Vector3((side + 2 * CaptureReach) * grid.W);
        (int First, int End) run = (0, 0);
        while (true)
        {
            run = NextReachingRun(
                clusters: clusters,
                row0: job.Row0,
                row1: job.Row1,
                row2: job.Row2,
                low: low,
                high: high,
                from: run.End
            );
            if (run.First == clusters.Length)
                break;
            AddJob(
                job: job,
                first: (uint)(run.First * MeshClusters.Triangles),
                end: Math.Min(triangles, (uint)(run.End * MeshClusters.Triangles)),
                count: ref count,
                groups: ref groups
            );
        }
    }

    // Adds `job` for its triangles from `first` to before `end` to the frame's jobs, from the frame's next workgroup.
    private void AddJob(in GpuCaptureJob job, uint first, uint end, ref int count, ref uint groups)
    {
        if (count == captureJobs.Length)
            Array.Resize(ref captureJobs, count * 2);
        captureJobs[count++] = job with { FirstTriangle = first, EndTriangle = end, FirstGroup = groups };
        groups += (end - first + CaptureGroupSize - 1) / CaptureGroupSize;
    }

    private static bool Captures(in PreparedInstance p) =>
        (p.Flags & RenderFlags.Visible) != 0 && p.Alpha is not GlassAlpha && Intersects(p.Position, p.Radius);

    /// <summary>
    /// The level of detail of <paramref name="mesh"/> (<see cref="MeshInfo.RangeOf"/>) that the capture reads on grid
    /// level <paramref name="gridLevel"/>, of cells <paramref name="cellWidth"/> meters wide, for an instance of
    /// <paramref name="scale"/>. The finest grid reads 0, the mesh itself. A coarser grid reads the coarsest level whose
    /// error, times the largest scale axis, is at most <see cref="LodErrorShare"/> of the grid level's column width, or 0
    /// when no level is.
    /// </summary>
    internal static int CapturedLevelOf(in MeshInfo mesh, Vector3 scale, int gridLevel, float cellWidth)
    {
        // The bins depend on the triangulation as well as the surface: a triangle's normal picks its facing bin, and its
        // plane picks its height third. So a level within its error can still change which 6 bins a cell keeps, and the
        // reader then opens or closes whole corners. On the finest grid, next to the camera, that showed as hard dark
        // patches that moved on the cabin's seated person (#130).
        if (gridLevel == 0)
            return 0;
        float limit = LodErrorShare * cellWidth / ColumnsPerSide;
        float largest = MathF.Max(MathF.Abs(scale.X), MathF.Max(MathF.Abs(scale.Y), MathF.Abs(scale.Z)));
        ReadOnlySpan<LodRange> lods = mesh.Lods.Span;
        for (int level = lods.Length; level >= 1; level--)
            if (lods[level - 1].Error * largest <= limit)
                return level;
        return 0;
    }

    // The fields of a job that every level of the instance shares: its vertices, its rows, its material and its facts.
    // CaptureJobsOf adds the indices of the level of detail that a job reads, and AddJob its run of triangles.
    private static GpuCaptureJob InstanceJobOf(FrameContext context, in PreparedInstance p, in MeshInfo mesh)
    {
        (_, ulong vertices) = context.Geometry.AddressesOf(mesh: mesh, level: 0);
        var job = new GpuCaptureJob
        {
            Vertices = vertices,
            Material = p.Material,
            Flags =
                (p.Scale.X * p.Scale.Y * p.Scale.Z < 0 ? MirroredFlag : 0)
                | (p.AtRest ? AtRestFlag : 0)
                | (OpaqueRuns.InCutoutRun(p.Alpha) ? CutoutFlag : 0),
            HoldsLight = p.HoldsLight ? 1u : 0u,
        };
        (job.Row0, job.Row1, job.Row2) = GpuInstance.RowsOf(p.Position, p.Rotation, p.Scale);
        return job;
    }

    /// <summary>
    /// The next run of clusters, from cluster <paramref name="from"/> on, whose boxes reach the box from
    /// <paramref name="low"/> to <paramref name="high"/> once the rows place them: the run's first cluster and the cluster
    /// after its last, or the cluster count twice when no cluster is left that reaches it. A cluster whose box touches the
    /// box reaches it.
    /// </summary>
    internal static (int First, int End) NextReachingRun(
        ReadOnlySpan<ClusterBox> clusters,
        Vector4 row0,
        Vector4 row1,
        Vector4 row2,
        Vector3 low,
        Vector3 high,
        int from
    )
    {
        int first = from;
        while (
            first < clusters.Length
            && !Reaches(cluster: clusters[first], row0: row0, row1: row1, row2: row2, low: low, high: high)
        )
            first++;
        int end = first;
        while (
            end < clusters.Length
            && Reaches(cluster: clusters[end], row0: row0, row1: row1, row2: row2, low: low, high: high)
        )
            end++;
        return (first, end);
    }

    // Whether the box of the cluster, placed by the rows, reaches the box from low to high: the placed box of its corners
    // is the placed center plus or minus the half extent through the rows' magnitudes.
    private static bool Reaches(
        in ClusterBox cluster,
        Vector4 row0,
        Vector4 row1,
        Vector4 row2,
        Vector3 low,
        Vector3 high
    )
    {
        Vector3 center = 0.5f * (cluster.Min + cluster.Max);
        Vector3 half = 0.5f * (cluster.Max - cluster.Min);
        var placed = new Vector3(
            Vector3.Dot(row0.AsVector3(), center) + row0.W,
            Vector3.Dot(row1.AsVector3(), center) + row1.W,
            Vector3.Dot(row2.AsVector3(), center) + row2.W
        );
        var reach = new Vector3(
            Vector3.Dot(Vector3.Abs(row0.AsVector3()), half),
            Vector3.Dot(Vector3.Abs(row1.AsVector3()), half),
            Vector3.Dot(Vector3.Abs(row2.AsVector3()), half)
        );
        return Vector3.LessThanOrEqualAll(placed - reach, high) && Vector3.GreaterThanOrEqualAll(placed + reach, low);
    }

    private static bool ReachesGrid(Vector3 position, float radius, Vector4 grid, int side)
    {
        float half = side * 0.5f * grid.W;
        var offset = Vector3.Abs(position - new Vector3(grid.X + half, grid.Y + half, grid.Z + half));
        return MathF.Max(offset.X, MathF.Max(offset.Y, offset.Z)) <= half + radius + CaptureReach * grid.W;
    }

    private static bool InsideGrid(Vector3 position, float radius, Vector4 grid, int side)
    {
        float half = side * 0.5f * grid.W;
        var offset = Vector3.Abs(position - new Vector3(grid.X + half, grid.Y + half, grid.Z + half));
        return MathF.Max(offset.X, MathF.Max(offset.Y, offset.Z)) + radius + CaptureReach * grid.W <= half;
    }

    private void BeginRaster(FrameContext context, Pipeline pipeline, Extent2D size)
    {
        Use(context, BufferUse.FragmentWrite);
        var info = new RenderingInfo
        {
            SType = StructureType.RenderingInfo,
            RenderArea = new Rect2D(default, size),
            LayerCount = 1,
        };
        context.Vk.CmdBeginRendering(context.CommandBuffer, &info);
        context.Vk.CmdBindPipeline(context.CommandBuffer, PipelineBindPoint.Graphics, pipeline);
        context.BindSceneSets(PipelineBindPoint.Graphics, layouts.VolumeShadeLayout);
        Bind(context: context, point: PipelineBindPoint.Graphics, layout: layouts.VolumeShadeLayout, slot: 3);
        context.SetViewport(size);
    }

    private void Dispatch(FrameContext context, Pipeline pipeline, uint index, uint x, uint y)
    {
        Use(context, BufferUse.ComputeWrite);
        PipelineLayout layout = layouts.VolumeSweepLayout;
        context.Vk.CmdBindPipeline(context.CommandBuffer, PipelineBindPoint.Compute, pipeline);
        Bind(context: context, point: PipelineBindPoint.Compute, layout: layout, slot: 0);
        context.Vk.CmdPushConstants(
            commandBuffer: context.CommandBuffer,
            layout: layout,
            stageFlags: ShaderStageFlags.ComputeBit,
            offset: 0,
            size: 4,
            pValues: &index
        );
        context.Vk.CmdDispatch(commandBuffer: context.CommandBuffer, groupCountX: x, groupCountY: y, groupCountZ: 1);
    }

    private void Bind(FrameContext context, PipelineBindPoint point, PipelineLayout layout, uint slot)
    {
        DescriptorSet bound = set;
        context.Vk.CmdBindDescriptorSets(
            commandBuffer: context.CommandBuffer,
            pipelineBindPoint: point,
            layout: layout,
            firstSet: slot,
            descriptorSetCount: 1,
            pDescriptorSets: &bound,
            dynamicOffsetCount: 0,
            pDynamicOffsets: null
        );
    }

    // Copies the list of border taps into the buffer, in calls of at most UpdateBytes. The buffer must be a transfer
    // destination.
    private void WriteBorderTaps(FrameContext context)
    {
        const int perCall = UpdateBytes / sizeof(uint);
        fixed (uint* data = BorderTapList)
            for (int start = 0; start < BorderTapList.Length; start += perCall)
            {
                int count = Math.Min(perCall, BorderTapList.Length - start);
                context.Vk.CmdUpdateBuffer(
                    commandBuffer: context.CommandBuffer,
                    dstBuffer: Buffer.Handle,
                    dstOffset: BorderTapsOffset + (ulong)start * sizeof(uint),
                    dataSize: (ulong)count * sizeof(uint),
                    pData: data + start
                );
            }
    }

    private void Use(FrameContext context, BufferUse usage)
    {
        context.Barriers.Buffer(Buffer, usage);
        context.Barriers.Flush(context.Vk, context.CommandBuffer);
    }

    public override void Dispose() => Buffer.Dispose();
}
