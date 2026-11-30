using System.Globalization;
using System.Numerics;
using System.Text;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>Rasterizes surface coverage into camera-centered shells, shades occupied patches and sweeps light through the grids.</summary>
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
    private const int CellCount = (Levels - 1) * FineSide * FineSide * FineSide + OuterSide * OuterSide * OuterSide;

    // The shading pass's raster: one pixel per cell face, FaceColumns to a row (volume_layout.glsl). The row is at most
    // 4,096 pixels: Vulkan guarantees that width (maxFramebufferWidth and maxViewportDimensions[0]) on every device.
    // A copy that differs from volume_layout.glsl's leaves faces unshaded, which the render tests catch, as they catch
    // too few rows.
    private const int FaceColumns = 4096;
    private const int FaceRows = (CellCount * 6 + FaceColumns - 1) / FaceColumns;
    internal const uint CounterOffset = Levels * 16;
    private const uint HeaderBytes = Levels * 16 + 16;
    private const uint SurfaceBytes = CellCount * 6 * 48;

    // The surfaces' places and the plain sums of the lasting surface, three uvec4 per cell face (LightGrid.surfacePlaces),
    // right after the records.
    private const uint PlaceBytes = CellCount * 6 * 48;

    /// <summary>
    /// The size of the volume's buffer in bytes: 21,989,696 (20.97 MiB). Each cell face keeps two vectors of its direct
    /// light, and each cell its surfaces and transport.
    /// </summary>
    internal const uint BufferBytes =
        HeaderBytes + SurfaceBytes + PlaceBytes + 16 * (CellCount * 6 * 2 + CellCount * (Directions + 6 + 12));

    // The debug switch TERTIUS_DEBUG_VOLUME_SNAP (#75): how far each grid's snap moves, in fractions of a cell.
    private readonly float[] snapMoves = DebugVolumeSnap.Selected();
    private readonly VulkanDevice device;
    private readonly DescriptorLayouts layouts;
    private readonly DescriptorSet set;
    private readonly Pipeline geometry;
    private readonly Pipeline shading;
    private readonly Pipeline outgoing;
    private readonly Pipeline restrictSurface;
    private readonly Pipeline source;
    private readonly Pipeline sweep;
    private readonly Pipeline filter;

    private struct Draw
    {
        public Vector4 Row0,
            Row1,
            Row2,
            Grid;
        public uint Level,
            Material,
            HoldsLight,
            Flags;
    }

    // The bits of Draw.Flags, as volume_surface.frag reads them (DrawMirrored and DrawAtRest).
    private const uint MirroredFlag = 1;
    private const uint AtRestFlag = 2;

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
            geometry = Graphics("volume_surface", VertexInput.PositionAndTexCoord);
            shading = Graphics("volume_shade", VertexInput.None);
            outgoing = Compute("volume_outgoing");
            restrictSurface = Compute("volume_restrict");
            source = Compute("volume_source");
            sweep = Compute("volume_sweep");
            filter = Compute("volume_filter");
        }
        catch
        {
            Dispose();
            throw;
        }

        Pipeline Graphics(string name, VertexInput vertices) =>
            new GraphicsPipelineDesc
            {
                Name = name,
                VertexShader = name + ".vert",
                FragmentShader = name + ".frag",
                Layout = layouts.VolumeDrawLayout,
                ColorFormats = [],
                VertexInput = vertices,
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
    // share is 1 (cellShare in volume.glsl): a cell's share is 1 up to (side / 2 - 1) cells at its center, and a fragment
    // lies at most half a cell from its cell's center.
    private static float FullCellShareReach(int level) => SideOf(level) * 0.5f - 1.5f;

    private static uint WorkGroups(int cells) => (uint)(cells + 63) / 64;

    /// <summary>
    /// The names of the steps of each bounce, for the step timings (RendererOptions.StepTimestamps): the source, the sweep
    /// of each level from the outer grid in, and the filter. Made once, so that a frame without step timings allocates
    /// nothing.
    /// </summary>
    private static readonly string[][] BounceSteps =
    [
        .. Enumerable
            .Range(1, 2)
            .Select(bounce =>
                (string[])
                    [
                        $"bounce {bounce} source",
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
            dstOffset: Levels * 16,
            size: SurfaceBytes + PlaceBytes + 16,
            data: 0
        );

        context.Barriers.Buffer(context.Geometry.VertexBuffer, BufferUse.VertexInput);
        context.Barriers.Buffer(context.Geometry.IndexBuffer, BufferUse.VertexInput);
        context.Barriers.Buffer(context.Materials.Buffer, BufferUse.ShaderRead);
        Rasterize(context, grids);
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

        for (uint bounce = 0; bounce <= 1; bounce++)
        {
            string[] steps = BounceSteps[bounce];
            Dispatch(context: context, pipeline: source, index: bounce, x: WorkGroups(CellCount), y: Directions);
            context.TimeStep(steps[0]);
            for (int level = Levels - 1; level >= 0; level--)
            {
                Dispatch(context: context, pipeline: sweep, index: (uint)level, x: Directions, y: 1);
                context.TimeStep(steps[Levels - level]);
            }
            Dispatch(context: context, pipeline: filter, index: bounce, x: WorkGroups(CellCount), y: 6);
            context.TimeStep(steps[^1]);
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
            Vector3 shift = level < ResearchShift.Length ? ResearchShift[level] * width : Vector3.Zero;
            grids[level] = new(
                x: GridOrigin(anchor: anchor.X, width: width, side: side, snap: move) + shift.X,
                y: GridOrigin(anchor: anchor.Y, width: width, side: side, snap: move) + shift.Y,
                z: GridOrigin(anchor: anchor.Z, width: width, side: side, snap: move) + shift.Z,
                w: width
            );
        }
    }

    // RESEARCH hook of #90, never for merge: TERTIUS_DEBUG_VOLUME_SHIFT, "x,y,z" whole cells per grid, finest first,
    // separated by ';'. It moves each grid's placement by whole cells against the camera.
    private static readonly string? ResearchCaptureLog = Environment.GetEnvironmentVariable("TERTIUS_DEBUG_CAPTURE_LOG")
        is { Length: > 0 } captureLog
        ? captureLog
        : null;
    private static readonly bool ResearchNoStop =
        Environment.GetEnvironmentVariable("TERTIUS_DEBUG_CAPTURE_NO_STOP") == "1";
    private static int researchFrame;

    // RESEARCH of #93: TERTIUS_DEBUG_CAPTURE_SKIP_MESHES, mesh indices separated by ',', which the capture leaves out.
    // RESEARCH of #93: TERTIUS_DEBUG_CAPTURE_SKIP_MOVERS=1 leaves every instance that is not at rest out of the capture
    // (design 2).
    private static readonly bool ResearchSkipMovers =
        Environment.GetEnvironmentVariable("TERTIUS_DEBUG_CAPTURE_SKIP_MOVERS") == "1";
    private static readonly int[] ResearchSkipMeshes =
    [
        .. (Environment.GetEnvironmentVariable("TERTIUS_DEBUG_CAPTURE_SKIP_MESHES") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(v => int.Parse(v, CultureInfo.InvariantCulture)),
    ];

    private static readonly Vector3[] ResearchShift =
    [
        .. (Environment.GetEnvironmentVariable("TERTIUS_DEBUG_VOLUME_SHIFT") ?? "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(grid => grid.Split(',').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray())
            .Select(v => new Vector3(v[0], v[1], v[2])),
    ];

    /// <summary>
    /// RESEARCH of #90: the byte offsets of the buffer's arrays, in order: the grids, the surfaces' records, their
    /// places, the faces' light, the field, the bounce light, the filtered lobes and the buffer's end.
    /// </summary>
    internal static string DumpOffsets
    {
        get
        {
            const uint places = HeaderBytes + SurfaceBytes;
            const uint faceLight = places + PlaceBytes;
            const uint transport = faceLight + 32 * CellCount * 6;
            const uint bounce = transport + 16 * CellCount * Directions;
            const uint filtered = bounce + 16 * CellCount * 6;
            return $"0 {HeaderBytes} {places} {faceLight} {transport} {bounce} {filtered} {BufferBytes}";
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

    private void Rasterize(FrameContext context, ReadOnlySpan<Vector4> grids)
    {
        // 4 × 4 pixels per cell. Every level projects its cells into the same OuterSide × OuterSide cells
        // (volume_surface.vert), so the inner levels sample their cells as before at the lower corner.
        BeginRaster(context, geometry, new(OuterSide * 4, OuterSide * 4));
        GeometryPass.BindGeometry(context);
        // RESEARCH of #93, never for merge: the capture's log (TERTIUS_DEBUG_CAPTURE_LOG) and the switch that turns the
        // capture's stop for coarser grids off (TERTIUS_DEBUG_CAPTURE_NO_STOP=1).
        StringBuilder? research = ResearchCaptureLog is null ? null : new StringBuilder();
        research?.Append(CultureInfo.InvariantCulture, $"capture frame {researchFrame++}\n");
        int index = -1;
        foreach (ref readonly PreparedInstance p in context.Scene.PlacedSpan)
        {
            index++;
            if ((p.Flags & RenderFlags.Visible) == 0 || p.Alpha is GlassAlpha || !Intersects(p.Position, p.Radius))
                continue;
            if (Array.IndexOf(ResearchSkipMeshes, p.Mesh) >= 0 || (ResearchSkipMovers && !p.AtRest))
                continue;
            int drawn = 0,
                stopped = -1;
            var draw = new Draw
            {
                Material = p.Material,
                HoldsLight = p.HoldsLight ? 1u : 0u,
                Flags = (p.Scale.X * p.Scale.Y * p.Scale.Z < 0 ? MirroredFlag : 0) | (p.AtRest ? AtRestFlag : 0),
            };
            (draw.Row0, draw.Row1, draw.Row2) = GpuInstance.RowsOf(p.Position, p.Rotation, p.Scale);
            MeshInfo mesh = context.Scene.Meshes[p.Mesh];
            float fromCamera = MathF.Max(
                MathF.Abs(p.Position.X),
                MathF.Max(MathF.Abs(p.Position.Y), MathF.Abs(p.Position.Z))
            );
            for (int level = 0; level < Levels; level++)
            {
                Vector4 grid = grids[level];
                float half = SideOf(level) * 0.5f * grid.W;
                var offset = Vector3.Abs(p.Position - new Vector3(grid.X + half, grid.Y + half, grid.Z + half));
                float distance = MathF.Max(offset.X, MathF.Max(offset.Y, offset.Z));
                if (distance > half + p.Radius)
                    continue;
                draw.Grid = grid;
                draw.Level = (uint)level;
                context.Vk.CmdPushConstants(
                    commandBuffer: context.CommandBuffer,
                    layout: layouts.VolumeDrawLayout,
                    stageFlags: ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit,
                    offset: 0,
                    size: (uint)sizeof(Draw),
                    pValues: &draw
                );
                context.Vk.CmdDrawIndexed(
                    commandBuffer: context.CommandBuffer,
                    indexCount: mesh.IndexCount,
                    instanceCount: 3,
                    firstIndex: mesh.FirstIndex,
                    vertexOffset: mesh.VertexOffset,
                    firstInstance: 0
                );
                drawn |= 1 << level;
                // A coarser level owns a surface only where this level's share is below 1 (volume_surface.frag). It also
                // places the lasting surface of every cell where it owns any surface, so it takes an instance at rest one
                // of its cells further in.
                float placed = p.AtRest && level + 1 < Levels ? grids[level + 1].W : 0;
                if (fromCamera + p.Radius < FullCellShareReach(level) * grid.W - placed)
                {
                    stopped = level;
                    if (!ResearchNoStop)
                        break;
                }
            }
            research?.Append(
                CultureInfo.InvariantCulture,
                $"instance {index} mesh {p.Mesh} material {p.Material} at {p.Position.X:F3} {p.Position.Y:F3} {p.Position.Z:F3} radius {p.Radius:F3} from {fromCamera:F3} drawn {drawn} stop {stopped} rest {(p.AtRest ? 1 : 0)}\n"
            );
        }
        if (research is not null && ResearchCaptureLog is { } captureFile)
            File.AppendAllText(captureFile, research.ToString());
        context.Vk.CmdEndRendering(context.CommandBuffer);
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
        device.Vk.DestroyPipeline(device.Device, filter, null);
        device.Vk.DestroyPipeline(device.Device, sweep, null);
        device.Vk.DestroyPipeline(device.Device, source, null);
        device.Vk.DestroyPipeline(device.Device, restrictSurface, null);
        device.Vk.DestroyPipeline(device.Device, outgoing, null);
        device.Vk.DestroyPipeline(device.Device, shading, null);
        device.Vk.DestroyPipeline(device.Device, geometry, null);
        Buffer.Dispose();
    }
}
