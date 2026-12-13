using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// Renders the stale tiles of the near lights into the local shadow atlas, after the cascades in
/// <see cref="FrameGraph.Stage.ShadowMaps"/>, then the bounds of each tile that it drew, and writes every tile view of the
/// frame. A stale tile draws its static depth again when <see cref="ShadowTiles"/> says so, then starts from a copy of it
/// and draws its moving casters over it (#254). A cached tile draws nothing and keeps its bounds. The pipeline, the bias
/// and the casters' commands: ARCHITECTURE.md, "Local shadows".
/// </summary>
internal sealed unsafe class LocalShadowPass : RenderPass
{
    /// <summary>The width and the height of a workgroup of shadow_bounds.comp, its local size.</summary>
    private const uint BoundsGroupSize = 8;

    private readonly ShadowAtlas atlas;
    private readonly Pipeline pipeline;
    private readonly Pipeline cutoutPipeline;
    private readonly Pipeline boundsPipeline;
    private readonly DescriptorLayouts layouts;
    private readonly List<TileView> views = [];
    private readonly List<TileDraw> draws = [];

    /// <summary>One copy region per layer of the atlas, so that a frame's copy allocates nothing.</summary>
    private readonly ImageCopy[] copies;

    public LocalShadowPass(VulkanDevice device, ShaderLibrary shaders, DescriptorLayouts layouts, ShadowAtlas atlas)
    {
        this.atlas = atlas;
        this.layouts = layouts;
        Tiles = new(layers: atlas.Tiles, tileSize: atlas.TileSize);
        copies = new ImageCopy[atlas.Tiles];
        (pipeline, cutoutPipeline) = ShadowPass.CreatePipelines(
            device: device,
            shaders: shaders,
            desc: new()
            {
                Name = "local shadow tiles",
                VertexShader = "shadow.vert",
                FragmentShader = null,
                Layout = layouts.SceneLayout,
                ColorFormats = [],
                DepthFormat = atlas.Format,
                VertexInput = VertexInput.PositionOnly,
                DepthTest = true,
                DepthWrite = true,
                DepthCompare = CompareOp.Greater,
                DepthClamp = true,
                CullMode = CullModeFlags.None,
                // Reversed depth: a negative bias moves casters away from the light.
                DepthBiasSlope = -ShadowBias.TileSlopeBias,
            }
        );
        boundsPipeline = new ComputePipelineDesc
        {
            Name = "local shadow bounds",
            Shader = "shadow_bounds.comp",
            Layout = layouts.ShadowBoundsLayout,
        }.Get(device, shaders);
    }

    public override string Name => "local shadows";

    /// <summary>Which light holds which layer of the atlas, and what each layer holds.</summary>
    public ShadowTiles Tiles { get; }

    public override void Prepare(FrameContext context)
    {
        PreparedScene scene = context.Scene;
        Tiles.Update(
            lights: scene.LightSpan,
            camera: scene.Camera,
            placed: scene.PlacedSpan,
            deformed: scene.Deformed,
            views: views,
            draws: draws
        );
        ReadOnlySpan<PreparedLight> lights = scene.LightSpan;
        foreach (TileView view in views)
            scene.AddShadowTile(GpuShadowTile.Of(light: lights[view.Light], view: view, tileSize: atlas.TileSize));
        ReadOnlySpan<MeshInfo> meshes = context.Scene.Meshes;
        foreach (TileDraw draw in draws)
            scene.DrawnTiles.Add(
                new(
                    View: draw.View,
                    Static: draw.Static is { } still ? Emit(scene: scene, meshes: meshes, run: still) : null,
                    Moving: Emit(scene: scene, meshes: meshes, run: draw.Moving)
                )
            );
    }

    /// <summary>
    /// Appends the casters of <paramref name="run"/>, already in mesh order: the solid run, then the cutout run, as every
    /// opaque pass draws them (https://github.com/alexispurslane/tertius/wiki/skin-and-hair, decision 25), with one indirect command per stretch of one mesh.
    /// </summary>
    private OpaqueRuns Emit(PreparedScene scene, ReadOnlySpan<MeshInfo> meshes, CasterRun run) =>
        new(
            Solid: EmitRun(scene: scene, meshes: meshes, run: run, cutout: false),
            Cutout: EmitRun(scene: scene, meshes: meshes, run: run, cutout: true)
        );

    /// <summary>Appends the casters of <paramref name="run"/> that draw in the cutout run, or those that do not, and their commands.</summary>
    private CommandRange EmitRun(PreparedScene scene, ReadOnlySpan<MeshInfo> meshes, CasterRun run, bool cutout)
    {
        int first = scene.CommandCount,
            currentMesh = -1;
        ReadOnlySpan<PreparedInstance> placed = scene.PlacedSpan;
        for (int i = run.First; i < run.First + run.Count; i++)
        {
            ref readonly PreparedInstance caster = ref placed[Tiles.CasterIndices[i]];
            if (OpaqueRuns.InCutoutRun(caster.Alpha) != cutout)
                continue;
            ShadowPass.AppendCaster(
                scene: scene,
                meshes: meshes,
                instance: ShadowPass.CasterInstance(caster),
                mesh: caster.Mesh,
                currentMesh: ref currentMesh
            );
        }

        return new(first, scene.CommandCount - first);
    }

    public override void Record(FrameContext context)
    {
        PreparedScene scene = context.Scene;
        if (scene.DrawnTiles.Count == 0)
            return;
        Vk vk = context.Vk;
        CommandBuffer commandBuffer = context.CommandBuffer;
        BarrierBatch barriers = context.Barriers;
        ShadowPass.BarrierCasterInputs(context);
        // Not discarded: the layers of cached views keep what earlier frames drew.
        barriers.Image(atlas.StaticImage, ImageUse.DepthAttachment);
        barriers.Flush(vk, commandBuffer);
        ShadowPass.BindDepthOnly(context: context, extent: new((uint)atlas.TileSize, (uint)atlas.TileSize));
        foreach (TileCommands drawn in scene.DrawnTiles)
            if (drawn.Static is { } still)
                DrawLayer(context: context, drawn: drawn, runs: still, intoStatic: true);

        CopyStaticDepths(context);
        barriers.Image(atlas.Image, ImageUse.DepthAttachment);
        barriers.Flush(vk, commandBuffer);
        foreach (TileCommands drawn in scene.DrawnTiles)
            if (drawn.Moving.Count > 0)
                DrawLayer(context: context, drawn: drawn, runs: drawn.Moving, intoStatic: false);

        RecordBounds(context);
    }

    /// <summary>
    /// Draws <paramref name="runs"/> into the tile's static depth from a clear when <paramref name="intoStatic"/> holds, else
    /// into its layer of the atlas over the copy of the static depth that the layer holds.
    /// </summary>
    private void DrawLayer(FrameContext context, TileCommands drawn, OpaqueRuns runs, bool intoStatic)
    {
        ref readonly GpuShadowTile tile = ref context.Scene.ShadowTiles[drawn.View];
        var extent = new Extent2D((uint)atlas.TileSize, (uint)atlas.TileSize);
        var depth = new RenderingAttachmentInfo
        {
            SType = StructureType.RenderingAttachmentInfo,
            ImageView = intoStatic ? atlas.StaticLayerView((int)tile.Layer) : atlas.LayerView((int)tile.Layer),
            ImageLayout = ImageLayout.DepthAttachmentOptimal,
            LoadOp = intoStatic ? AttachmentLoadOp.Clear : AttachmentLoadOp.Load,
            StoreOp = AttachmentStoreOp.Store,
            // Reversed depth: 0 is infinitely far from the light, so an empty texel shadows nothing.
            ClearValue = new(depthStencil: new ClearDepthStencilValue(0f, 0)),
        };
        var rendering = new RenderingInfo
        {
            SType = StructureType.RenderingInfo,
            RenderArea = new(new Offset2D(0, 0), extent),
            LayerCount = 1,
            PDepthAttachment = &depth,
        };
        context.Vk.CmdBeginRendering(context.CommandBuffer, &rendering);
        if (runs.Count > 0)
        {
            GeometryPass.PushDraw(context: context, viewProjection: tile.ViewProjection);
            GeometryPass.DrawRuns(context: context, runs: runs, solid: pipeline, cutout: cutoutPipeline);
        }

        context.Vk.CmdEndRendering(context.CommandBuffer);
    }

    /// <summary>Copies the static depth of each tile that the frame draws into its layer of the atlas, in one copy.</summary>
    private void CopyStaticDepths(FrameContext context)
    {
        List<TileCommands> drawn = context.Scene.DrawnTiles;
        BarrierBatch barriers = context.Barriers;
        barriers.Image(atlas.StaticImage, ImageUse.TransferSource);
        barriers.Image(atlas.Image, ImageUse.TransferDestination);
        barriers.Flush(context.Vk, context.CommandBuffer);
        // A frame draws each layer at most once, so the atlas's layers bound the regions.
        Span<ImageCopy> regions = copies.AsSpan(0, drawn.Count);
        for (int i = 0; i < drawn.Count; i++)
        {
            var layer = new ImageSubresourceLayers(
                aspectMask: ImageAspectFlags.DepthBit,
                mipLevel: 0,
                baseArrayLayer: context.Scene.ShadowTiles[drawn[i].View].Layer,
                layerCount: 1
            );
            regions[i] = new()
            {
                SrcSubresource = layer,
                DstSubresource = layer,
                Extent = new((uint)atlas.TileSize, (uint)atlas.TileSize, 1),
            };
        }

        fixed (ImageCopy* first = regions)
            context.Vk.CmdCopyImage(
                commandBuffer: context.CommandBuffer,
                srcImage: atlas.StaticImage.Handle,
                srcImageLayout: ImageLayout.TransferSrcOptimal,
                dstImage: atlas.Image.Handle,
                dstImageLayout: ImageLayout.TransferDstOptimal,
                regionCount: (uint)regions.Length,
                pRegions: first
            );
    }

    /// <summary>
    /// Writes the bounds of each tile that <see cref="Record"/> drew into its own layer, after its depth writes, in one
    /// dispatch per <see cref="ShadowBoundsPushConstants.MaxLayers"/> tiles. The other layers keep the bounds of the tiles
    /// that they hold. Each dispatch waits for the one before it: they write disjoint layers, but through one view of every
    /// layer, which the barriers track as one image.
    /// </summary>
    private void RecordBounds(FrameContext context)
    {
        Vk vk = context.Vk;
        CommandBuffer commandBuffer = context.CommandBuffer;
        BarrierBatch barriers = context.Barriers;
        barriers.Image(atlas.Image, ImageUse.SampledCompute);
        vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Compute, boundsPipeline);
        DescriptorSet set = atlas.BoundsSet;
        vk.CmdBindDescriptorSets(
            commandBuffer: commandBuffer,
            pipelineBindPoint: PipelineBindPoint.Compute,
            layout: layouts.ShadowBoundsLayout,
            firstSet: 0,
            descriptorSetCount: 1,
            pDescriptorSets: &set,
            dynamicOffsetCount: 0,
            pDynamicOffsets: null
        );
        uint groups = ((uint)atlas.BoundsSize + BoundsGroupSize - 1) / BoundsGroupSize;
        PreparedScene scene = context.Scene;
        List<TileCommands> drawn = scene.DrawnTiles;
        for (int first = 0; first < drawn.Count; first += ShadowBoundsPushConstants.MaxLayers)
        {
            int count = Math.Min(ShadowBoundsPushConstants.MaxLayers, drawn.Count - first);
            var push = new ShadowBoundsPushConstants();
            for (int i = 0; i < count; i++)
                push.Layers[i] = scene.ShadowTiles[drawn[first + i].View].Layer;
            barriers.Image(atlas.Bounds, ImageUse.StorageCompute);
            barriers.Flush(vk, commandBuffer);
            vk.CmdPushConstants(
                commandBuffer: commandBuffer,
                layout: layouts.ShadowBoundsLayout,
                stageFlags: ShaderStageFlags.ComputeBit,
                offset: 0,
                size: (uint)sizeof(ShadowBoundsPushConstants),
                pValues: &push
            );
            vk.CmdDispatch(
                commandBuffer: commandBuffer,
                groupCountX: groups,
                groupCountY: groups,
                groupCountZ: (uint)count
            );
        }
    }
}
