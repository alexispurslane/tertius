using System.Globalization;
using System.Numerics;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>Rasterizes surface coverage into camera-centered shells, shades occupied patches and sweeps light through the grids.</summary>
internal sealed unsafe class LightVolumePass : RenderPass
{
    // The grids' shape, as volume_layout.glsl has it: each level's receivers use a reach of 16 cells per axis, and the
    // outer level also stores a guard of one cell on each face, 18 cells per axis.
    private const int Levels = 3;
    private const int Reach = 16;
    private const int OuterSide = Reach + 2;
    private const int OuterWidth = 1;
    private const int Directions = 32;
    private const int CellCount = (Levels - 1) * Reach * Reach * Reach + OuterSide * OuterSide * OuterSide;
    private const int OuterTilesPerAxis = 6;
    private const int TileCount = (Levels - 1) * 64 + OuterTilesPerAxis * OuterTilesPerAxis * OuterTilesPerAxis;
    internal const uint CounterOffset = Levels * 16;
    private const uint HeaderBytes = Levels * 16 + 16;
    private const uint SurfaceBytes = CellCount * 6 * 64;

    /// <summary>
    /// The byte offset of the filtered lobes (volume.glsl, LightGrid.filtered): 12 vec4 per cell, the six diffuse lobes
    /// first, in the order of the signed axes (+x, −x, +y, −y, +z, −z).
    /// </summary>
    internal const uint FilteredOffset =
        HeaderBytes + SurfaceBytes + 16 * (TileCount * 6 * 2 + CellCount * (Directions + 6));

    /// <summary>The byte offsets of the surface buckets, the field and the bounce, for the tests' reads of the buffer.</summary>
    internal const uint SurfacesOffset = HeaderBytes;

    internal const uint FieldOffset = HeaderBytes + SurfaceBytes + 16 * TileCount * 6 * 2;

    internal const uint BounceOffset = FieldOffset + 16 * CellCount * Directions;

    /// <summary>The bytes of the filtered lobes.</summary>
    internal const uint FilteredBytes = 16 * CellCount * 12;

    /// <summary>
    /// The byte offset of the link store (volume.glsl, LightGrid.links): 27 entries of 16 bytes per cell, 6,058,368 bytes.
    /// </summary>
    internal const uint LinksOffset = FilteredOffset + FilteredBytes;

    // The occupied bits, one per cell, in 440 words (volume_layout.glsl, OccupiedWords).
    private const uint OccupiedOffset = LinksOffset + 16 * CellCount * 27;
    private const uint OccupiedBytes = 440 * 4;

    /// <summary>
    /// The byte offset of the plate facts (volume.glsl, LightGrid.plateFacts): one word per cell. The plate counts follow
    /// them, a uvec4 at <see cref="PlateCountsOffset"/>.
    /// </summary>
    internal const uint PlateFactsOffset = OccupiedOffset + OccupiedBytes;

    /// <summary>
    /// The byte offset of the plates' extents that the plate pass decides (volume.glsl, LightGrid.plateExtents): 16 bytes
    /// per bucket, 1,346,304 bytes.
    /// </summary>
    internal const uint PlateExtentsOffset = PlateFactsOffset + 4 * CellCount;

    /// <summary>
    /// The byte offset of the debug plate counts (volume.glsl, LightGrid.plateCounts), two uvec4 of the last frame: lit
    /// plates that send nothing, their area, lit plates, their area, in the first bounce; then plates with a moved edge,
    /// moved edges and plates, of the plate pass.
    /// </summary>
    internal const uint PlateCountsOffset = PlateExtentsOffset + 16 * CellCount * 6;

    /// <summary>
    /// The capture's samples per cell along each axis of a cell face (volume_layout.glsl, CaptureSamplesPerCell). The
    /// plate pass takes a plate's edges to be known to one sample.
    /// </summary>
    private const int CaptureSamplesPerCell = 4;

    /// <summary>
    /// The size of the volume's buffer in bytes: 24,133,088 (23.02 MiB). Each lighting group and side keeps two vectors
    /// of its direct light, and each cell its surfaces, transport, links and plate facts and extents.
    /// </summary>
    internal const uint BufferBytes = PlateCountsOffset + 32;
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
    private readonly Pipeline plates;
    private readonly Pipeline link;
    private readonly Pipeline linkCheck;

    private struct Draw
    {
        public Vector4 Row0,
            Row1,
            Row2,
            Grid;
        public uint Level,
            Material,
            HoldsLight,
            Mirrored;
    }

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
            plates = Compute("volume_plates");
            link = Compute("volume_link");
            linkCheck = Compute("volume_link_check");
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
    /// Whether the next frame checks the link store's invariant after the link pass (volume_link_check.comp): every
    /// stored link equals the link that the surfaces give directly. The check counts the links that differ in the
    /// header's word stats.w (<see cref="CounterOffset"/> + 12), and the frame clears this flag. Tests set it.
    /// </summary>
    internal bool CheckLinks { get; set; }

    /// <summary>
    /// Whether a sphere, camera-relative, can reach a cell of the outer grid. The grid's center lies at most half a cell
    /// from the camera along any axis, so the grid lies within (OuterSide + 1) / 2 cells of the camera.
    /// </summary>
    public static bool Intersects(Vector3 center, float radius) =>
        MathF.Max(MathF.Abs(center.X), MathF.Max(MathF.Abs(center.Y), MathF.Abs(center.Z)))
        <= (OuterSide + 1) * 0.5f * OuterWidth + radius;

    // The cells per axis that a level stores.
    private static int SideOf(int level) => level == Levels - 1 ? OuterSide : Reach;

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

    public override void Record(FrameContext context)
    {
        // The header: the grids, then the counters (zero).
        Span<Vector4> grids = stackalloc Vector4[Levels + 1];
        Double3 anchor = ShadowCascades.Anchor(context.Snapshot.OriginInFrame, context.Scene.Camera.Offset);
        for (int level = 0; level < Levels; level++)
        {
            float width = 0.25f * (1 << level);
            int side = SideOf(level);
            float Origin(double x) => (float)Math.IEEERemainder(x, width) - side / 2 * width;
            grids[level] = new(x: Origin(anchor.X), y: Origin(anchor.Y), z: Origin(anchor.Z), w: width);
        }
        grids[Levels] = default;
        Use(context, BufferUse.TransferDestination);
        fixed (Vector4* data = grids)
            context.Vk.CmdUpdateBuffer(
                commandBuffer: context.CommandBuffer,
                dstBuffer: Buffer.Handle,
                dstOffset: 0,
                dataSize: HeaderBytes,
                pData: data
            );
        context.Vk.CmdFillBuffer(
            commandBuffer: context.CommandBuffer,
            dstBuffer: Buffer.Handle,
            dstOffset: HeaderBytes,
            size: SurfaceBytes,
            data: 0
        );
        context.Vk.CmdFillBuffer(
            commandBuffer: context.CommandBuffer,
            dstBuffer: Buffer.Handle,
            dstOffset: OccupiedOffset,
            size: OccupiedBytes + 4 * CellCount,
            data: 0
        );
        context.Vk.CmdFillBuffer(
            commandBuffer: context.CommandBuffer,
            dstBuffer: Buffer.Handle,
            dstOffset: PlateCountsOffset,
            size: BufferBytes - PlateCountsOffset,
            data: 0
        );

        context.Barriers.Buffer(context.Geometry.VertexBuffer, BufferUse.VertexInput);
        context.Barriers.Buffer(context.Geometry.IndexBuffer, BufferUse.VertexInput);
        context.Barriers.Buffer(context.Materials.Buffer, BufferUse.ShaderRead);
        Rasterize(context, grids[..Levels]);
        context.TimeStep("capture");
        // Before restriction, each lighting group sees only geometry captured at its own resolution.
        ShadeGroups(context);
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
        Dispatch(context: context, pipeline: plates, index: 0, x: WorkGroups(CellCount), y: 1);
        context.TimeStep("plate extents");
        Dispatch(context: context, pipeline: link, index: 0, x: WorkGroups(CellCount), y: 1);
        context.TimeStep("links");
        if (CheckLinks)
        {
            Dispatch(context: context, pipeline: linkCheck, index: 0, x: WorkGroups(CellCount), y: 1);
            CheckLinks = false;
        }

        for (uint bounce = 0; bounce <= 1; bounce++)
        {
            string[] steps = BounceSteps[bounce];
            Dispatch(context: context, pipeline: source, index: bounce, x: WorkGroups(CellCount), y: Directions);
            context.TimeStep(steps[0]);
            for (int level = Levels - 1; level >= 0; level--)
            {
                Dispatch(context: context, pipeline: sweep, index: (uint)level | bounce << 8, x: Directions, y: 1);
                context.TimeStep(steps[Levels - level]);
            }
            Dispatch(context: context, pipeline: filter, index: bounce, x: WorkGroups(CellCount), y: 6);
            context.TimeStep(steps[^1]);
        }
    }

    // Evaluates the lights once per lighting group and side (volume_shade.frag).
    private void ShadeGroups(FrameContext context)
    {
        context.Barriers.Image(context.Shadows.Image, ImageUse.SampledFragment);
        context.ShadowAtlas?.DeclareSampled(context.Barriers, ImageUse.SampledFragment);
        // One pixel per lighting group and side, one row per level: the outer level's groups set the width.
        BeginRaster(context, shading, new(OuterTilesPerAxis * OuterTilesPerAxis * OuterTilesPerAxis * 6, Levels));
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
        // CaptureSamplesPerCell × CaptureSamplesPerCell pixels per cell. Every level projects its cells into the same
        // OuterSide × OuterSide cells (volume_surface.vert), so the inner levels sample their cells as before at the lower
        // corner.
        BeginRaster(
            context,
            geometry,
            new((uint)(OuterSide * CaptureSamplesPerCell), (uint)(OuterSide * CaptureSamplesPerCell))
        );
        GeometryPass.BindGeometry(context);
        foreach (ref readonly PreparedInstance p in context.Scene.PlacedSpan)
        {
            if ((p.Flags & RenderFlags.Visible) == 0 || p.Alpha is GlassAlpha || !Intersects(p.Position, p.Radius))
                continue;
            var draw = new Draw
            {
                Material = p.Material,
                HoldsLight = p.HoldsLight ? 1u : 0u,
                Mirrored = p.Scale.X * p.Scale.Y * p.Scale.Z < 0 ? 1u : 0u,
            };
            (draw.Row0, draw.Row1, draw.Row2) = GpuInstance.RowsOf(p.Position, p.Rotation, p.Scale);
            MeshInfo mesh = context.Scene.Meshes[p.Mesh];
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
                if (distance + p.Radius < half)
                    break;
            }
        }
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
        device.Vk.DestroyPipeline(device.Device, linkCheck, null);
        device.Vk.DestroyPipeline(device.Device, link, null);
        device.Vk.DestroyPipeline(device.Device, plates, null);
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
