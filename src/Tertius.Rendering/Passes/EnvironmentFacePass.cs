using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// Draws the faces of the environment maps that this frame draws (stage <see cref="FrameGraph.Stage.EnvironmentFaces"/>,
/// https://github.com/alexispurslane/tertius/wiki/environment-map, "The capture"), map by map, into level 0 of each face's layer of the radiance maps and of
/// the eye-independent light cubes. The prefilter pass derives the mips.
/// </summary>
/// <remarks>
/// <para>A face lights each texel once. Its surfaces light nothing: they write the face's surface record
/// (<see cref="FaceSurface"/>), one rendering per depth range, far to near, each with the face's own projection of that
/// range and a freshly cleared depth. So the record of a texel is the nearest surface of the nearest range that covers
/// it. One fullscreen triangle then lights every texel from the record, with every light and no ambient light, and
/// writes the sky where the record holds no surface. A forward face ran the light loop for every fragment of every
/// small triangle, which cost the deck 0.11 ms more of its mean frame (ticket t2-zcr4).</para>
/// <para>A surface adds its emission only when its entity holds no light: the glow of a lamp is its light's face, and the
/// lamp's power reaches the room once, through its light (https://github.com/alexispurslane/tertius/wiki/environment-map, "How a face is lit").</para>
/// <para>The light pass computes a texel's light once and writes two results, as two color attachments: the full light
/// to the radiance map, and its eye-independent light, the diffuse reflection and the glow without the highlight, to the
/// eye-independent light cube. So both describe the surface that the texel shows, or the sky. The irradiance sums the
/// eye-independent light, because a highlight is light toward one eye, and the reflections read the full light
/// (https://github.com/alexispurslane/tertius/wiki/environment-map, "The irradiance").</para>
/// <para>A face looks along its map's axes (https://github.com/alexispurslane/tertius/wiki/environment-maps-per-frame, decision 9), and keeps the lights of
/// its map and the maps outside it (decision 13).</para>
/// <para>A face of the camera's frame's map also writes the far store (<see cref="EnvironmentMap.FarLight"/>) while the
/// light volume is on, as a third output of its light pass: the eye-independent light with the eye's surroundings, black
/// where the eye's first surface lies inside the volume's box (face_light.glsl, THE FAR MASK, #191)
/// (https://github.com/alexispurslane/tertius/wiki/environment-map, "The capture").</para>
/// <para>A face is a mirror image of a right-handed camera, so the surface pipelines' front faces are clockwise. Each range
/// draws its solid run, then its cutout run, whose pipeline discards a texel below its material's cutoff: a face has no
/// transparent pass, so it sees the core of a fringed material alone (https://github.com/alexispurslane/tertius/wiki/skin-and-hair).</para>
/// </remarks>
internal sealed unsafe class EnvironmentFacePass : RenderPass
{
    private readonly EnvironmentMap map;

    private readonly SidedPipeline surfaces;
    private readonly SidedPipeline cutoutSurfaces;
    private readonly Pipeline light;

    // The light pipeline of the camera's frame's map while the light volume is on: the drawn cubes and the far store.
    private readonly Pipeline lightWithFar;

    public EnvironmentFacePass(
        VulkanDevice device,
        ShaderLibrary shaders,
        DescriptorLayouts layouts,
        EnvironmentMap map,
        ShaderConstants constants
    )
    {
        this.map = map;
        var desc = new GraphicsPipelineDesc
        {
            Name = "environment face surfaces",
            VertexShader = "mesh_nomotion.vert",
            FragmentShader = "environment_face.frag",
            Layout = layouts.SceneLayout,
            ColorFormats = FaceSurface.Formats,
            DepthFormat = EnvironmentMap.FaceDepthFormat,
            VertexInput = VertexInput.Mesh,
            Constants = constants,
            DepthTest = true,
            DepthWrite = true,
            DepthCompare = CompareOp.Greater,
            FrontFace = FrontFace.Clockwise,
        };
        surfaces = SidedPipeline.Create(device: device, shaders: shaders, desc: desc);
        cutoutSurfaces = SidedPipeline.Create(
            device: device,
            shaders: shaders,
            desc: desc with
            {
                Name = "environment face surfaces cutout",
                Constants = constants with { CutoutAlpha = true },
            }
        );
        GraphicsPipelineDesc lightDesc = LightDesc(layouts: layouts, map: map, constants: constants);
        light = lightDesc.Get(device, shaders);
        lightWithFar = (
            lightDesc with
            {
                Name = "environment face light with the far store",
                FragmentShader = "environment_face_light_far.frag",
                ColorFormats = [.. lightDesc.ColorFormats, EnvironmentMap.RadianceFormat],
            }
        ).Get(device, shaders);
    }

    /// <summary>The desc of the light pipeline: one color output per drawn cube, in the order of the light shader's outputs.</summary>
    private static GraphicsPipelineDesc LightDesc(
        DescriptorLayouts layouts,
        EnvironmentMap map,
        ShaderConstants constants
    )
    {
        var colorFormats = new Format[map.DrawnCubes.Length];
        for (int output = 0; output < colorFormats.Length; output++)
            colorFormats[output] = map.DrawnCubes[output].Image.Format;
        return new()
        {
            Name = "environment face light",
            VertexShader = "fullscreen.vert",
            FragmentShader = "environment_face_light.frag",
            Layout = layouts.FaceLightLayout,
            ColorFormats = colorFormats,
            Constants = constants,
            CullMode = CullModeFlags.None,
        };
    }

    public override string Name => "environment faces";

    /// <summary>The texels of a face, W × W.</summary>
    private Extent2D FaceExtent => new((uint)map.Setting.FaceSize, (uint)map.Setting.FaceSize);

    public override void Record(FrameContext context)
    {
        List<EnvironmentFaceDraw> faces = context.Scene.EnvironmentFaces;
        if (faces.Count == 0)
            return;
        BarrierBatch barriers = context.Barriers;
        barriers.Buffer(context.Geometry.VertexBuffer, BufferUse.VertexInput);
        barriers.Buffer(context.Geometry.IndexBuffer, BufferUse.VertexInput);
        barriers.Buffer(context.Materials.Buffer, BufferUse.ShaderRead);
        barriers.Image(context.Shadows.Image, ImageUse.SampledFragment);
        context.ShadowAtlas?.DeclareSampled(barriers, ImageUse.SampledFragment);
        barriers.Flush(context.Vk, context.CommandBuffer);

        // Sets 0 to 2 of the scene layout, the face's viewport and the geometry, which every face keeps. Set 2 holds the
        // cascades that the light pass samples; its G-buffer bindings hold the targets of the frame before, which no face
        // reads.
        context.BindSceneSets();
        context.SetViewport(FaceExtent);
        GeometryPass.BindGeometry(context);
        // The far store exists while the light volume is on, and follows the camera's frame's map, the last served map.
        int cameraMap = context.Scene.MapCount - 1;
        foreach (EnvironmentFaceDraw face in faces)
        {
            RecordSurfaces(context: context, draw: face);
            RecordLight(context: context, draw: face, far: face.Map == cameraMap ? map.FarLight : null);
        }

        // Level 0 of every drawn face ended read-only for the prefilter, within its readers' use, and the rest of each
        // image stayed in that use since the last frame's prefilter.
        foreach (DrawnCube cube in map.DrawnCubes)
            cube.ReturnToReaders();
    }

    /// <summary>
    /// Records the surfaces of one face into the surface record: the three depth ranges, far to near. The far range
    /// starts the record anew, and each later range draws over the ranges behind it.
    /// </summary>
    private void RecordSurfaces(FrameContext context, in EnvironmentFaceDraw draw)
    {
        for (int range = DepthRanges.Far; range <= DepthRanges.Near; range++)
            RecordRange(context: context, draw: draw, range: range);
    }

    /// <summary>
    /// Records one rendering of range <paramref name="range"/> of a face into the surface record, with the face depth
    /// cleared. The far range starts the record anew, and every later range draws over it.
    /// </summary>
    private void RecordRange(FrameContext context, in EnvironmentFaceDraw draw, int range)
    {
        Vk vk = context.Vk;
        CommandBuffer commandBuffer = context.CommandBuffer;
        Span<RenderingAttachmentInfo> record = stackalloc RenderingAttachmentInfo[FaceSurface.Count];
        map.FaceSurface.DrawnBy(barriers: context.Barriers, attachments: record, anew: range == DepthRanges.Far);
        context.Barriers.Image(map.FaceDepth, ImageUse.DepthAttachment, discard: true);
        context.Barriers.Flush(vk, commandBuffer);
        BeginRange(context: context, range: range, record: record);
        SidedRuns runs = draw[range];
        if (runs.Count > 0)
        {
            GeometryPass.PushDraw(context: context, viewProjection: CubeFaces.ViewProjection(draw.Basis, range));
            GeometryPass.DrawRuns(context: context, runs: runs, solid: surfaces, cutout: cutoutSurfaces);
        }

        vk.CmdEndRendering(commandBuffer);
    }

    /// <summary>
    /// Begins the rendering of one range of a face into the attachments of the surface record,
    /// <paramref name="record"/>, with the face depth cleared to the range's far boundary.
    /// </summary>
    private void BeginRange(FrameContext context, int range, Span<RenderingAttachmentInfo> record)
    {
        var depth = new RenderingAttachmentInfo
        {
            SType = StructureType.RenderingAttachmentInfo,
            ImageView = map.FaceDepth.View,
            ImageLayout = ImageLayout.DepthAttachmentOptimal,
            LoadOp = AttachmentLoadOp.Clear,
            StoreOp = AttachmentStoreOp.DontCare,
            ClearValue = new(depthStencil: new ClearDepthStencilValue(DepthRanges.ClearDepth(range), 0)),
        };
        var rendering = new RenderingInfo
        {
            SType = StructureType.RenderingInfo,
            RenderArea = new(new Offset2D(0, 0), FaceExtent),
            LayerCount = 1,
            ColorAttachmentCount = (uint)record.Length,
            PDepthAttachment = &depth,
        };
        fixed (RenderingAttachmentInfo* colors = record)
        {
            rendering.PColorAttachments = colors;
            context.Vk.CmdBeginRendering(context.CommandBuffer, &rendering);
        }
    }

    /// <summary>
    /// Prepares what both light pipelines read: the surface record, and the irradiance of the map's last capture
    /// (face_light.glsl, THE SURROUNDINGS). Both pipelines bind the irradiance, and only the one with the far store reads
    /// it, but the use is recorded on every draw so that the prefilter's later writes wait for the draw. From the undefined
    /// layout of a new image the use discards nothing that a reader needs.
    /// </summary>
    private void PrepareLightReads(BarrierBatch barriers)
    {
        map.FaceSurface.ReadBy(barriers);
        barriers.Image(map.Irradiance, ImageUse.SampledFragment);
    }

    /// <summary>
    /// Lights one face from the finished surface record: one fullscreen triangle into level 0 of the face's layer of each
    /// drawn cube, which ends read-only for the prefilter, and, with <paramref name="far"/>, into the face's layer of the
    /// far store, which ends in the use of its readers.
    /// </summary>
    private void RecordLight(FrameContext context, in EnvironmentFaceDraw draw, GpuImage? far)
    {
        Vk vk = context.Vk;
        CommandBuffer commandBuffer = context.CommandBuffer;
        uint layer = (uint)(CubeFaces.Count * draw.Map + (int)draw.Face);
        PrepareLightReads(context.Barriers);
        DiscardFace(barriers: context.Barriers, layer: layer);
        if (far is not null)
            context.Barriers.ImageLevels(
                image: far,
                baseMip: 0,
                mipCount: 1,
                oldLayout: ImageLayout.Undefined,
                newLayout: ImageLayout.ColorAttachmentOptimal,
                srcStages: far.State.Stages,
                srcAccess: AccessFlags2.None,
                dstStages: PipelineStageFlags2.ColorAttachmentOutputBit,
                dstAccess: AccessFlags2.ColorAttachmentWriteBit,
                baseLayer: (uint)draw.Face,
                layerCount: 1
            );
        context.Barriers.Flush(vk, commandBuffer);

        BeginLight(context: context, layer: layer, farFace: far is null ? null : draw.Face);
        DrawLight(context: context, draw: draw, pipeline: far is null ? light : lightWithFar);
        vk.CmdEndRendering(commandBuffer);

        ToPrefilter(context.Barriers, layer);
#if RESEARCH_197_A
        if (far is not null && map.FarPlace is { } place)
            CopyToPlace(context: context, far: far, place: place, draw: in draw);
#else
        if (far is not null)
            ToFarReaders(barriers: context.Barriers, far: far, face: draw.Face);
#endif
        context.Barriers.Flush(vk, commandBuffer);
        far?.State = ResourceUses.Describe(FarReaders);
    }

#if RESEARCH_197_A
    /// <summary>
    /// RESEARCH #197, design A: copies one face of the far store into cube 0 of <paramref name="place"/> and the same face of
    /// the map's eye-independent light into cube 1, fills their lower levels and hands every image to its readers.
    /// </summary>
    private void CopyToPlace(FrameContext context, GpuImage far, GpuImage place, in EnvironmentFaceDraw draw)
    {
        ResourceState readers = ResourceUses.Describe(FarReaders);
        ResourceState drawn = new(
            ImageLayout.ColorAttachmentOptimal,
            PipelineStageFlags2.ColorAttachmentOutputBit,
            AccessFlags2.ColorAttachmentWriteBit
        );
        ResourceState prefilter = new(
            ImageLayout.ShaderReadOnlyOptimal,
            PipelineStageFlags2.ComputeShaderBit,
            AccessFlags2.ShaderSampledReadBit | AccessFlags2.ShaderStorageReadBit
        );
        uint layer = (uint)(CubeFaces.Count * draw.Map + (int)draw.Face);
        context.Barriers.Flush(context.Vk, context.CommandBuffer);
        CopyFace(
            context: context,
            from: (far, (uint)draw.Face),
            to: (place, (uint)draw.Face),
            use: (drawn, readers)
        );
        CopyFace(
            context: context,
            from: (map.EyeIndependentLight, layer),
            to: (place, (uint)(CubeFaces.Count + (int)draw.Face)),
            use: (prefilter, prefilter)
        );
        place.State = readers;
    }

    /// <summary>Copies level 0 of one layer into another image's layer and fills the lower levels there. <paramref name="use"/> is the source's use before and after.</summary>
    private static void CopyFace(
        FrameContext context,
        (GpuImage Image, uint Layer) from,
        (GpuImage Image, uint Layer) to,
        (ResourceState Before, ResourceState After) use
    )
    {
        ResourceState readers = ResourceUses.Describe(FarReaders);
        ResourceState source = new(
            ImageLayout.TransferSrcOptimal,
            PipelineStageFlags2.AllTransferBit,
            AccessFlags2.TransferReadBit
        );
        ResourceState target = new(
            ImageLayout.TransferDstOptimal,
            PipelineStageFlags2.AllTransferBit,
            AccessFlags2.TransferWriteBit
        );
        Move(from, 0, (use.Before, source));
        int side = (int)to.Image.Extent.Width;
        for (uint level = 0; level < to.Image.MipLevels; level++)
        {
            Move(to, level, (new(ImageLayout.Undefined, readers.Stages, AccessFlags2.None), target));
            context.Barriers.Flush(context.Vk, context.CommandBuffer);
            (GpuImage Image, uint Layer) above = level == 0 ? from : to;
            int aboveSide = level == 0 ? side : side >> ((int)level - 1);
            ImageBlit blit = new()
            {
                SrcSubresource = new(
                    aspectMask: ImageAspectFlags.ColorBit,
                    mipLevel: level == 0 ? 0 : level - 1,
                    baseArrayLayer: above.Layer,
                    layerCount: 1
                ),
                DstSubresource = new(
                    aspectMask: ImageAspectFlags.ColorBit,
                    mipLevel: level,
                    baseArrayLayer: to.Layer,
                    layerCount: 1
                ),
            };
            blit.SrcOffsets[1] = new(aboveSide, aboveSide, 1);
            blit.DstOffsets[1] = new(side >> (int)level, side >> (int)level, 1);
            context.Vk.CmdBlitImage(
                commandBuffer: context.CommandBuffer,
                srcImage: above.Image.Handle,
                srcImageLayout: ImageLayout.TransferSrcOptimal,
                dstImage: to.Image.Handle,
                dstImageLayout: ImageLayout.TransferDstOptimal,
                regionCount: 1,
                pRegions: &blit,
                filter: Filter.Linear
            );
            Move(to, level, (target, source));
        }
        context.Barriers.Flush(context.Vk, context.CommandBuffer);
        Move(from, 0, (source, use.After));
        for (uint level = 0; level < to.Image.MipLevels; level++)
            Move(to, level, (source, readers));
        context.Barriers.Flush(context.Vk, context.CommandBuffer);

        void Move((GpuImage Image, uint Layer) image, uint level, (ResourceState From, ResourceState To) change) =>
            context.Barriers.ImageLevels(
                image: image.Image,
                baseMip: level,
                mipCount: 1,
                oldLayout: change.From.Layout,
                newLayout: change.To.Layout,
                srcStages: change.From.Stages,
                srcAccess: change.From.Access,
                dstStages: change.To.Stages,
                dstAccess: change.To.Access,
                baseLayer: image.Layer,
                layerCount: 1
            );
    }
#endif

    /// <summary>Makes the far store's face <paramref name="face"/> ready for its readers, after the light pass's color writes.</summary>
    private static void ToFarReaders(BarrierBatch barriers, GpuImage far, CubeFace face)
    {
        ResourceState readers = ResourceUses.Describe(FarReaders);
        barriers.ImageLevels(
            image: far,
            baseMip: 0,
            mipCount: 1,
            oldLayout: ImageLayout.ColorAttachmentOptimal,
            newLayout: readers.Layout,
            srcStages: PipelineStageFlags2.ColorAttachmentOutputBit,
            srcAccess: AccessFlags2.ColorAttachmentWriteBit,
            dstStages: readers.Stages,
            dstAccess: readers.Access,
            baseLayer: (uint)face,
            layerCount: 1
        );
    }

    /// <summary>The use of the far store's readers, which every face of it ends in.</summary>
    private const ImageUse FarReaders = ImageUse.SampledFragmentCompute;

    /// <summary>
    /// Draws the fullscreen triangle of one face's light pass with <paramref name="pipeline"/>, inside its rendering: the
    /// face's surface record as set 3, and the face's basis and map as push constants.
    /// </summary>
    private void DrawLight(FrameContext context, in EnvironmentFaceDraw draw, Pipeline pipeline)
    {
        Vk vk = context.Vk;
        CommandBuffer commandBuffer = context.CommandBuffer;
        vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, pipeline);
        // Compatible with the scene layout for sets 0 to 2, so those stay bound.
        DescriptorSet record = map.FaceSurface.Set;
        vk.CmdBindDescriptorSets(
            commandBuffer: commandBuffer,
            pipelineBindPoint: PipelineBindPoint.Graphics,
            layout: context.Layouts.FaceLightLayout,
            firstSet: 3,
            descriptorSetCount: 1,
            pDescriptorSets: &record,
            dynamicOffsetCount: 0,
            pDynamicOffsets: null
        );
        var push = new FaceLightPushConstants
        {
            Forward = new(draw.Basis.Forward, 1f / map.Setting.FaceSize),
            Right = new(draw.Basis.Right, 0),
            Up = new(draw.Basis.Up, 0),
            Map = (uint)draw.Map,
            Surroundings = map.HoldsCapture(draw.Map) ? 1u : 0u,
        };
        vk.CmdPushConstants(
            commandBuffer: commandBuffer,
            layout: context.Layouts.FaceLightLayout,
            stageFlags: ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit,
            offset: 0,
            size: (uint)sizeof(FaceLightPushConstants),
            pValues: &push
        );
        vk.CmdDraw(commandBuffer: commandBuffer, vertexCount: 3, instanceCount: 1, firstVertex: 0, firstInstance: 0);
    }

    /// <summary>
    /// Discards the old content of level 0 of one face in each drawn cube, for the color attachments. The face is drawn
    /// anew, after the last frame's readers of each image finished reading it: their recorded stages, which change only
    /// after the last face.
    /// </summary>
    private void DiscardFace(BarrierBatch barriers, uint layer)
    {
        foreach (DrawnCube cube in map.DrawnCubes)
            barriers.ImageLevels(
                image: cube.Image,
                baseMip: 0,
                mipCount: 1,
                oldLayout: ImageLayout.Undefined,
                newLayout: ImageLayout.ColorAttachmentOptimal,
                srcStages: cube.Image.State.Stages,
                srcAccess: AccessFlags2.None,
                dstStages: PipelineStageFlags2.ColorAttachmentOutputBit,
                dstAccess: AccessFlags2.ColorAttachmentReadBit | AccessFlags2.ColorAttachmentWriteBit,
                baseLayer: layer,
                layerCount: 1
            );
    }

    /// <summary>
    /// Begins the light rendering of one face: level 0 of its layer in each drawn cube, and with <paramref name="farFace"/>
    /// that face of the far store, whose every texel the fullscreen triangle writes.
    /// </summary>
    private void BeginLight(FrameContext context, uint layer, CubeFace? farFace)
    {
        ReadOnlySpan<DrawnCube> cubes = map.DrawnCubes;
        int count = cubes.Length + (farFace is null ? 0 : 1);
        RenderingAttachmentInfo* colors = stackalloc RenderingAttachmentInfo[count];
        for (int output = 0; output < cubes.Length; output++)
            colors[output] = new()
            {
                SType = StructureType.RenderingAttachmentInfo,
                ImageView = cubes[output].FaceView((int)layer),
                ImageLayout = ImageLayout.ColorAttachmentOptimal,
                LoadOp = AttachmentLoadOp.DontCare,
                StoreOp = AttachmentStoreOp.Store,
            };
        if (farFace is CubeFace face)
            colors[cubes.Length] = new()
            {
                SType = StructureType.RenderingAttachmentInfo,
                ImageView = map.FarFaceView(face),
                ImageLayout = ImageLayout.ColorAttachmentOptimal,
                LoadOp = AttachmentLoadOp.DontCare,
                StoreOp = AttachmentStoreOp.Store,
            };
        var rendering = new RenderingInfo
        {
            SType = StructureType.RenderingInfo,
            RenderArea = new(new Offset2D(0, 0), FaceExtent),
            LayerCount = 1,
            ColorAttachmentCount = (uint)count,
            PColorAttachments = colors,
        };
        context.Vk.CmdBeginRendering(context.CommandBuffer, &rendering);
    }

    /// <summary>
    /// Makes level 0 of one face of each drawn cube read-only for the prefilter, after the light pass's color writes.
    /// </summary>
    private void ToPrefilter(BarrierBatch barriers, uint layer)
    {
        foreach (DrawnCube cube in map.DrawnCubes)
            barriers.ImageLevels(
                image: cube.Image,
                baseMip: 0,
                mipCount: 1,
                oldLayout: ImageLayout.ColorAttachmentOptimal,
                newLayout: ImageLayout.ShaderReadOnlyOptimal,
                srcStages: PipelineStageFlags2.ColorAttachmentOutputBit,
                srcAccess: AccessFlags2.ColorAttachmentWriteBit,
                dstStages: PipelineStageFlags2.ComputeShaderBit,
                dstAccess: AccessFlags2.ShaderSampledReadBit | AccessFlags2.ShaderStorageReadBit,
                baseLayer: layer,
                layerCount: 1
            );
    }
}
