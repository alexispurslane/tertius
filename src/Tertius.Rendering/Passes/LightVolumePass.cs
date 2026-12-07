using System.Globalization;
using System.Numerics;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>Rasterizes surface coverage and computes conservative sub-voxel occupancy in camera-centered shells, shades occupied patches and sweeps cell-center light through the grids.</summary>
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
    private const float CaptureInset = 0.001f;

    internal const uint CounterOffset = Levels * 16;
    private const uint HeaderBytes = Levels * 16 + 16;
    private const uint SurfaceBytes = CellCount * 6 * 48;

    // The surfaces' places, the plain sums of the lasting surface and the movers' sums, six uvec4 per cell face
    // (LightGrid.surfacePlaces), right after the records.
    private const uint PlaceBytes = CellCount * 6 * 96;

    // 64-bit (4 x 4 x 4) sub-voxel occupancy mask per cell, cleared together with stats, surfaces and surfacePlaces.
    internal const uint OccupancyOffset = HeaderBytes + SurfaceBytes + PlaceBytes;
    internal const uint OccupancyBytes = CellCount * 2 * 4;
    private const uint ClearBytes = 16 + SurfaceBytes + PlaceBytes + OccupancyBytes;
    private const uint DirectLightBytes = CellCount * 6 * 32 * 2;
    private const uint VisMaskBytes = CellCount * 6 * 4;
    private const uint TapBytes = CellCount * Taps * 8;
    private const uint SweepPrepBytes = CellCount * Directions * 16;
    private const uint FieldBytes = CellCount * Directions * 8;
    private const uint BounceBytes = CellCount * 6 * 16;
    private const uint FilteredBytes = CellCount * 12 * 16;

    /// <summary>
    /// The size of the volume's buffer in bytes: 35,789,312 (34.13 MiB). Holds grid headers, surfaces, surface places,
    /// 64-bit sub-voxel occupancy masks, per-group direct light, 27-bit face visibility masks, 27-tap transfer packs,
    /// packed sweep preparation words, cell-center field, bounce-1 face radiances and filtered directional lobes.
    /// </summary>
    internal const uint BufferBytes =
        OccupancyOffset
        + OccupancyBytes
        + DirectLightBytes
        + VisMaskBytes
        + TapBytes
        + SweepPrepBytes
        + FieldBytes
        + BounceBytes
        + FilteredBytes;

    // The bits of VolumeDrawPushConstants.Flags and GpuOccupancyJob.Flags, as volume_surface.frag and
    // volume_occupancy.comp read them.
    private const uint MirroredFlag = 1;
    private const uint AtRestFlag = 2;
    private const uint CutoutFlag = 4;

    // The triangles of one workgroup of the occupancy capture (volume_occupancy.comp, GroupSize).
    private const uint OccupancyGroupSize = 64;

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

    // The frame's occupancy jobs, reused from frame to frame, which grows when a frame needs more.
    private GpuOccupancyJob[] occupancyJobs = new GpuOccupancyJob[64];
    private readonly VulkanDevice device;
    private readonly DescriptorLayouts layouts;
    private readonly DescriptorSet set;
    private readonly Pipeline geometry;
    private readonly Pipeline occupancy;
    private readonly Pipeline shading;
    private readonly Pipeline outgoing;
    private readonly Pipeline restrictSurface;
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
        this.device = device;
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

            // Both captures read each mesh's corners through the geometry buffers' addresses.
            geometry = Graphics("volume_surface");
            occupancy = new ComputePipelineDesc
            {
                Name = "volume_occupancy",
                Shader = "volume_occupancy.comp",
                Layout = layouts.VolumeOccupancyLayout,
            }.Create(device, shaders);
            shading = Graphics("volume_shade");

            outgoing = Compute("volume_outgoing");
            restrictSurface = Compute("volume_restrict");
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
                Layout = layouts.VolumeDrawLayout,
                ColorFormats = [],
                VertexInput = VertexInput.None,
                CullMode = CullModeFlags.None,
                Constants = constants,
            }.Create(device, shaders);
        Pipeline Compute(string name) =>
            new ComputePipelineDesc
            {
                Name = name,
                Shader = name + ".comp",
                Layout = layouts.VolumeSweepLayout,
            }.Create(device, shaders);
    }

    public override string Name => "directional light volume";
    public GpuBuffer Buffer { get; }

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
        context.Vk.CmdFillBuffer(
            commandBuffer: context.CommandBuffer,
            dstBuffer: Buffer.Handle,
            dstOffset: CounterOffset,
            size: ClearBytes,
            data: 0
        );

        context.Barriers.Buffer(context.Geometry.VertexBuffer, BufferUse.ShaderRead);
        context.Barriers.Buffer(context.Geometry.IndexBuffer, BufferUse.ShaderRead);
        context.Barriers.Buffer(context.Materials.Buffer, BufferUse.ShaderRead);
        CaptureOccupancy(context, grids);
        RasterizeSurfaces(context, grids);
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

        Dispatch(context: context, pipeline: visibility, index: 0, x: WorkGroups(CellCount), y: 6);
        context.TimeStep("face visibility");
        Dispatch(context: context, pipeline: source, index: 0, x: WorkGroups(CellCount), y: Taps);
        Dispatch(context: context, pipeline: sourceBorder, index: 0, x: WorkGroups(CellCount), y: Taps);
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

    private void RasterizeSurfaces(FrameContext context, ReadOnlySpan<Vector4> grids)
    {
        // 4 × 4 pixels per cell, in a 72 × 72 dynamic render pass.
        BeginRaster(context, geometry, new(OuterSide * 4, OuterSide * 4));
        foreach (ref readonly PreparedInstance p in context.Scene.PlacedSpan)
        {
            if (Captures(p))
                RasterizeSurface(context, p, grids);
        }
        context.Vk.CmdEndRendering(context.CommandBuffer);
    }

    // Sets the occupancy bits of every captured instance with one dispatch of volume_occupancy.comp over the frame's
    // job table. Its writes and those of the surface capture fall in disjoint parts of the buffer.
    private void CaptureOccupancy(FrameContext context, ReadOnlySpan<Vector4> grids)
    {
        int count = OccupancyJobsOf(context, grids, out uint groups);
        if (groups == 0)
            return;
        HostArray<GpuOccupancyJob> table = context.Frame.OccupancyJobs;
        table.Write(occupancyJobs.AsSpan(0, count));

        context.Barriers.Buffer(context.Geometry.VertexBuffer, BufferUse.ComputeRead);
        context.Barriers.Buffer(context.Geometry.IndexBuffer, BufferUse.ComputeRead);
        context.Barriers.Buffer(context.Materials.Buffer, BufferUse.ComputeRead);
        context.Barriers.Buffer(Buffer, BufferUse.ComputeWrite);
        PipelineLayout layout = layouts.VolumeOccupancyLayout;
        context.BeginComputePass(pipeline: occupancy, layout: layout, passSet: set);
        var push = new OccupancyCapturePushConstants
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
            size: (uint)sizeof(OccupancyCapturePushConstants),
            pValues: &push
        );
        (uint x, uint y) = ComputeLimits.Grid(groups);
        context.Vk.CmdDispatch(commandBuffer: context.CommandBuffer, groupCountX: x, groupCountY: y, groupCountZ: 1);
    }

    // Fills occupancyJobs with one job per captured instance and level, in instance order, and returns their count. An
    // instance takes each level that it reaches, from the finest, up to the first that holds it whole: volume_restrict.comp
    // ORs that level's bits into every coarser one.
    private int OccupancyJobsOf(FrameContext context, ReadOnlySpan<Vector4> grids, out uint groups)
    {
        int count = 0;
        groups = 0;
        foreach (ref readonly PreparedInstance p in context.Scene.PlacedSpan)
        {
            if (!Captures(p))
                continue;
            VolumeDrawPushConstants draw = DrawConstantsOf(context, p, out uint indexCount);
            uint triangles = indexCount / 3;
            for (int level = 0; level < Levels; level++)
            {
                Vector4 grid = grids[level];
                int side = SideOf(level);
                if (!ReachesGrid(position: p.Position, radius: p.Radius, grid: grid, side: side))
                    continue;
                if (count == occupancyJobs.Length)
                    Array.Resize(ref occupancyJobs, count * 2);
                occupancyJobs[count++] = new GpuOccupancyJob
                {
                    Row0 = draw.Row0,
                    Row1 = draw.Row1,
                    Row2 = draw.Row2,
                    Grid = grid,
                    FinerGrid = level > 0 ? grids[level - 1] : default,
                    Indices = draw.Indices,
                    Vertices = draw.Vertices,
                    Level = (uint)level,
                    Material = draw.Material,
                    Flags = draw.Flags,
                    Triangles = triangles,
                    FirstGroup = groups,
                };
                groups += (triangles + OccupancyGroupSize - 1) / OccupancyGroupSize;
                if (InsideGrid(position: p.Position, radius: p.Radius, grid: grid, side: side))
                    break;
            }
        }

        return count;
    }

    private static bool Captures(in PreparedInstance p) =>
        (p.Flags & RenderFlags.Visible) != 0 && p.Alpha is not GlassAlpha && Intersects(p.Position, p.Radius);

    private static VolumeDrawPushConstants DrawConstantsOf(
        FrameContext context,
        in PreparedInstance p,
        out uint indicesCount
    )
    {
        MeshInfo mesh = context.Scene.Meshes[p.Mesh];
        indicesCount = mesh.IndexCount;
        (ulong indices, ulong vertices) = context.Geometry.AddressesOf(mesh);
        var draw = new VolumeDrawPushConstants
        {
            Material = p.Material,
            HoldsLight = p.HoldsLight ? 1u : 0u,
            Flags =
                (p.Scale.X * p.Scale.Y * p.Scale.Z < 0 ? MirroredFlag : 0)
                | (p.AtRest ? AtRestFlag : 0)
                | (OpaqueRuns.InCutoutRun(p.Alpha) ? CutoutFlag : 0),
            Indices = indices,
            Vertices = vertices,
        };
        (draw.Row0, draw.Row1, draw.Row2) = GpuInstance.RowsOf(p.Position, p.Rotation, p.Scale);
        return draw;
    }

    private void RasterizeSurface(FrameContext context, in PreparedInstance p, ReadOnlySpan<Vector4> grids)
    {
        VolumeDrawPushConstants draw = DrawConstantsOf(context, p, out uint indexCount);
        float fromCamera = MathF.Max(
            MathF.Abs(p.Position.X),
            MathF.Max(MathF.Abs(p.Position.Y), MathF.Abs(p.Position.Z))
        );
        for (int level = 0; level < Levels; level++)
        {
            Vector4 grid = grids[level];
            if (!ReachesGrid(position: p.Position, radius: p.Radius, grid: grid, side: SideOf(level)))
                continue;
            PushAndDraw(context: context, draw: ref draw, grid: grid, level: level, vertexCount: indexCount);
            float lastingReach = p.AtRest && level + 1 < Levels ? grids[level + 1].W : 0;
            if (fromCamera + p.Radius < FullCellShareReach(level) * grid.W - lastingReach)
                break;
        }
    }

    private void PushAndDraw(
        FrameContext context,
        ref VolumeDrawPushConstants draw,
        Vector4 grid,
        int level,
        uint vertexCount
    )
    {
        draw.Grid = grid;
        draw.Level = (uint)level;
        fixed (VolumeDrawPushConstants* ptr = &draw)
            context.Vk.CmdPushConstants(
                commandBuffer: context.CommandBuffer,
                layout: layouts.VolumeDrawLayout,
                stageFlags: ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit,
                offset: 0,
                size: (uint)sizeof(VolumeDrawPushConstants),
                pValues: ptr
            );
        context.Vk.CmdDraw(
            commandBuffer: context.CommandBuffer,
            vertexCount: vertexCount,
            instanceCount: 1,
            firstVertex: 0,
            firstInstance: 0
        );
    }

    private static bool ReachesGrid(Vector3 position, float radius, Vector4 grid, int side)
    {
        float half = side * 0.5f * grid.W;
        var offset = Vector3.Abs(position - new Vector3(grid.X + half, grid.Y + half, grid.Z + half));
        return MathF.Max(offset.X, MathF.Max(offset.Y, offset.Z)) <= half + radius + CaptureInset;
    }

    private static bool InsideGrid(Vector3 position, float radius, Vector4 grid, int side)
    {
        float half = side * 0.5f * grid.W;
        var offset = Vector3.Abs(position - new Vector3(grid.X + half, grid.Y + half, grid.Z + half));
        return MathF.Max(offset.X, MathF.Max(offset.Y, offset.Z)) + radius + CaptureInset <= half;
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
        context.BindSceneSets(PipelineBindPoint.Graphics, layouts.VolumeDrawLayout);
        Bind(context: context, point: PipelineBindPoint.Graphics, layout: layouts.VolumeDrawLayout, slot: 3);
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

    private void Use(FrameContext context, BufferUse usage)
    {
        context.Barriers.Buffer(Buffer, usage);
        context.Barriers.Flush(context.Vk, context.CommandBuffer);
    }

    public override void Dispose()
    {
        device.Vk.DestroyPipeline(device.Device, bounce, null);
        device.Vk.DestroyPipeline(device.Device, filter, null);
        device.Vk.DestroyPipeline(device.Device, sweep, null);
        device.Vk.DestroyPipeline(device.Device, prep, null);
        device.Vk.DestroyPipeline(device.Device, sourceBorder, null);
        device.Vk.DestroyPipeline(device.Device, source, null);
        device.Vk.DestroyPipeline(device.Device, visibility, null);
        device.Vk.DestroyPipeline(device.Device, restrictSurface, null);
        device.Vk.DestroyPipeline(device.Device, outgoing, null);

        device.Vk.DestroyPipeline(device.Device, shading, null);
        device.Vk.DestroyPipeline(device.Device, occupancy, null);
        device.Vk.DestroyPipeline(device.Device, geometry, null);
        Buffer.Dispose();
    }
}
