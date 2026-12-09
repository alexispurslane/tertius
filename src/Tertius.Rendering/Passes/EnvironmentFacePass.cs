using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// Which fragments an environment face's surface pipeline keeps against the light volume's box
/// (<see cref="GpuFrameConstants.VolumeBox"/>), as environment_face.frag's specialization constant faceClip reads it.
/// </summary>
internal enum FaceClip
{
    /// <summary>Every fragment: the faces of every map but the camera's frame's, and every face without the light volume.</summary>
    All = 0,

    /// <summary>Only the fragments outside the box: the first rendering of the near range, which the far store lights.</summary>
    OutsideBox = 1,

    /// <summary>Only the fragments inside the box: the second rendering of the near range, on top of the first.</summary>
    InsideBox = 2,
}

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
/// light volume is on: its near range draws twice into the one record and depth. The first rendering keeps only the
/// fragments outside the volume's box, and the far light pass lights that record into the far store's face. The second
/// keeps only the fragments inside the box and draws them on top. The box is convex and holds the eye, so along each ray
/// every fragment inside it lies nearer than every fragment outside it: the record ends as one rendering of every
/// fragment leaves it, and the full light pass writes the full store as before
/// (https://github.com/alexispurslane/tertius/wiki/environment-map, "The capture").</para>
/// <para>A face is a mirror image of a right-handed camera, so the surface pipelines' front faces are clockwise. Each range
/// draws its solid run, then its cutout run, whose pipeline discards a texel below its material's cutoff: a face has no
/// transparent pass, so it sees the core of a fringed material alone (https://github.com/alexispurslane/tertius/wiki/skin-and-hair).</para>
/// </remarks>
internal sealed unsafe class EnvironmentFacePass : RenderPass
{
    private readonly EnvironmentMap map;

    // The surface pipelines of each FaceClip, indexed by its value: solid, and cutout.
    private readonly SidedPipeline[] surfaces = new SidedPipeline[3];
    private readonly SidedPipeline[] cutoutSurfaces = new SidedPipeline[3];
    private readonly Pipeline light;
    private readonly Pipeline farLight;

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
        foreach (FaceClip clip in (ReadOnlySpan<FaceClip>)[FaceClip.All, FaceClip.OutsideBox, FaceClip.InsideBox])
        {
            surfaces[(int)clip] = SidedPipeline.Create(
                device: device,
                shaders: shaders,
                desc: desc with
                {
                    Name = $"environment face surfaces, {clip}",
                    Constants = constants with { FaceClip = clip },
                }
            );
            cutoutSurfaces[(int)clip] = SidedPipeline.Create(
                device: device,
                shaders: shaders,
                desc: desc with
                {
                    Name = $"environment face surfaces cutout, {clip}",
                    Constants = constants with { CutoutAlpha = true, FaceClip = clip },
                }
            );
        }
        light = LightDesc(layouts: layouts, map: map, constants: constants).Get(device, shaders);
        farLight = (
            LightDesc(layouts: layouts, map: map, constants: constants) with
            {
                Name = "environment face far light",
                FragmentShader = "environment_face_far.frag",
                ColorFormats = [EnvironmentMap.RadianceFormat],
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

    /// <summary>The texels of a face of the far store.</summary>
    private Extent2D FarExtent => new((uint)map.FarLightFaceSize, (uint)map.FarLightFaceSize);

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
        // The far store follows the camera's frame's map, the last served map, while the frame has the light volume's box.
        GpuImage? far = context.Scene.Constants.VolumeBox.W > 0 ? map.FarLight : null;
        int cameraMap = context.Scene.MapCount - 1;
        foreach (EnvironmentFaceDraw face in faces)
        {
            RecordSurfaces(context: context, draw: face, far: face.Map == cameraMap ? far : null);
            RecordLight(context, face);
        }

        // Level 0 of every drawn face ended read-only for the prefilter, within its readers' use, and the rest of each
        // image stayed in that use since the last frame's prefilter.
        foreach (DrawnCube cube in map.DrawnCubes)
            cube.ReturnToReaders();
    }

    /// <summary>
    /// Records the surfaces of one face into the surface record: the three depth ranges, far to near. The far range
    /// starts the record anew, and each later range draws over the ranges behind it. With a far store <paramref name="far"/>,
    /// the near range keeps only the fragments outside the light volume's box, the far light pass lights the record into
    /// the far store, and a second rendering of the near range draws the fragments inside the box on top, with the same
    /// depth.
    /// </summary>
    private void RecordSurfaces(FrameContext context, in EnvironmentFaceDraw draw, GpuImage? far)
    {
        for (int range = DepthRanges.Far; range <= DepthRanges.Near; range++)
        {
            bool split = far is not null && range == DepthRanges.Near;
            RecordRange(
                context: context,
                draw: draw,
                range: range,
                clip: split ? FaceClip.OutsideBox : FaceClip.All,
                depth: split ? DepthKept.Stored : DepthKept.None
            );
        }

        if (far is null)
            return;
        RecordFarLight(context: context, draw: draw, far: far);
        RecordRange(
            context: context,
            draw: draw,
            range: DepthRanges.Near,
            clip: FaceClip.InsideBox,
            depth: DepthKept.Loaded
        );
    }

    /// <summary>What a rendering of one range does with the face's depth: clears it and drops it, clears it and keeps it for a later rendering, or goes on from the kept depth.</summary>
    private enum DepthKept
    {
        None,
        Stored,
        Loaded,
    }

    /// <summary>
    /// Records one rendering of range <paramref name="range"/> of a face into the surface record, with the pipelines of
    /// <paramref name="clip"/>. The far range starts the record anew, and every other rendering draws over it.
    /// </summary>
    private void RecordRange(
        FrameContext context,
        in EnvironmentFaceDraw draw,
        int range,
        FaceClip clip,
        DepthKept depth
    )
    {
        Vk vk = context.Vk;
        CommandBuffer commandBuffer = context.CommandBuffer;
        Span<RenderingAttachmentInfo> record = stackalloc RenderingAttachmentInfo[FaceSurface.Count];
        map.FaceSurface.DrawnBy(barriers: context.Barriers, attachments: record, anew: range == DepthRanges.Far);
        context.Barriers.Image(map.FaceDepth, ImageUse.DepthAttachment, discard: depth != DepthKept.Loaded);
        context.Barriers.Flush(vk, commandBuffer);
        BeginRange(context: context, range: range, record: record, depth: depth);
        SidedRuns runs = draw[range];
        if (runs.Count > 0)
        {
            GeometryPass.PushDraw(context: context, viewProjection: CubeFaces.ViewProjection(draw.Basis, range));
            GeometryPass.DrawRuns(
                context: context,
                runs: runs,
                solid: surfaces[(int)clip],
                cutout: cutoutSurfaces[(int)clip]
            );
        }

        vk.CmdEndRendering(commandBuffer);
    }

    /// <summary>
    /// Begins the rendering of one range of a face into the attachments of the surface record,
    /// <paramref name="record"/>, with the face depth cleared to the range's far boundary or loaded, as
    /// <paramref name="depth"/> says.
    /// </summary>
    private void BeginRange(FrameContext context, int range, Span<RenderingAttachmentInfo> record, DepthKept depth)
    {
        var depthAttachment = new RenderingAttachmentInfo
        {
            SType = StructureType.RenderingAttachmentInfo,
            ImageView = map.FaceDepth.View,
            ImageLayout = ImageLayout.DepthAttachmentOptimal,
            LoadOp = depth == DepthKept.Loaded ? AttachmentLoadOp.Load : AttachmentLoadOp.Clear,
            StoreOp = depth == DepthKept.Stored ? AttachmentStoreOp.Store : AttachmentStoreOp.DontCare,
            ClearValue = new(depthStencil: new ClearDepthStencilValue(DepthRanges.ClearDepth(range), 0)),
        };
        var rendering = new RenderingInfo
        {
            SType = StructureType.RenderingInfo,
            RenderArea = new(new Offset2D(0, 0), FaceExtent),
            LayerCount = 1,
            ColorAttachmentCount = (uint)record.Length,
            PDepthAttachment = &depthAttachment,
        };
        fixed (RenderingAttachmentInfo* colors = record)
        {
            rendering.PColorAttachments = colors;
            context.Vk.CmdBeginRendering(context.CommandBuffer, &rendering);
        }
    }

    /// <summary>
    /// Lights one face from the finished surface record: one fullscreen triangle into level 0 of the face's layer of each
    /// drawn cube, which ends read-only for the prefilter.
    /// </summary>
    private void RecordLight(FrameContext context, in EnvironmentFaceDraw draw)
    {
        Vk vk = context.Vk;
        CommandBuffer commandBuffer = context.CommandBuffer;
        uint layer = (uint)(CubeFaces.Count * draw.Map + (int)draw.Face);
        map.FaceSurface.ReadBy(context.Barriers);
        DiscardFace(barriers: context.Barriers, layer: layer);
        context.Barriers.Flush(vk, commandBuffer);

        BeginLight(context, layer);
        DrawLight(context: context, draw: draw, pipeline: light, faceSize: map.Setting.FaceSize);
        vk.CmdEndRendering(commandBuffer);

        ToPrefilter(context.Barriers, layer);
        context.Barriers.Flush(vk, commandBuffer);
    }

    /// <summary>
    /// Lights the far store's face of <paramref name="draw"/> from the surface record of the fragments outside the light
    /// volume's box: one fullscreen triangle into the face's layer of the far store <paramref name="far"/>, which ends in
    /// the use of its readers.
    /// </summary>
    private void RecordFarLight(FrameContext context, in EnvironmentFaceDraw draw, GpuImage far)
    {
        Vk vk = context.Vk;
        CommandBuffer commandBuffer = context.CommandBuffer;
        uint layer = (uint)draw.Face;
        map.FaceSurface.ReadBy(context.Barriers);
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
            baseLayer: layer,
            layerCount: 1
        );
        context.Barriers.Flush(vk, commandBuffer);

        var color = new RenderingAttachmentInfo
        {
            SType = StructureType.RenderingAttachmentInfo,
            ImageView = map.FarFaceView(draw.Face),
            ImageLayout = ImageLayout.ColorAttachmentOptimal,
            LoadOp = AttachmentLoadOp.DontCare,
            StoreOp = AttachmentStoreOp.Store,
        };
        var rendering = new RenderingInfo
        {
            SType = StructureType.RenderingInfo,
            RenderArea = new(new Offset2D(0, 0), FarExtent),
            LayerCount = 1,
            ColorAttachmentCount = 1,
            PColorAttachments = &color,
        };
        context.SetViewport(FarExtent);
        vk.CmdBeginRendering(commandBuffer, &rendering);
        DrawLight(context: context, draw: draw, pipeline: farLight, faceSize: map.FarLightFaceSize);
        vk.CmdEndRendering(commandBuffer);
        context.SetViewport(FaceExtent);

        ResourceState readers = ResourceUses.Describe(FarReaders);
        context.Barriers.ImageLevels(
            image: far,
            baseMip: 0,
            mipCount: 1,
            oldLayout: ImageLayout.ColorAttachmentOptimal,
            newLayout: readers.Layout,
            srcStages: PipelineStageFlags2.ColorAttachmentOutputBit,
            srcAccess: AccessFlags2.ColorAttachmentWriteBit,
            dstStages: readers.Stages,
            dstAccess: readers.Access,
            baseLayer: layer,
            layerCount: 1
        );
        context.Barriers.Flush(vk, commandBuffer);
        far.State = readers;
    }

    /// <summary>The use of the far store's readers, which every face of it ends in.</summary>
    private const ImageUse FarReaders = ImageUse.SampledFragmentCompute;

    /// <summary>
    /// Draws the fullscreen triangle of one face's light pass with <paramref name="pipeline"/>, inside its rendering: the
    /// face's surface record as set 3, and the face's basis, the inverse of the drawn store's face size
    /// <paramref name="faceSize"/> and the face's map as push constants.
    /// </summary>
    private void DrawLight(FrameContext context, in EnvironmentFaceDraw draw, Pipeline pipeline, int faceSize)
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
            Forward = new(draw.Basis.Forward, 1f / faceSize),
            Right = new(draw.Basis.Right, 0),
            Up = new(draw.Basis.Up, 0),
            Map = (uint)draw.Map,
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
    /// Begins the light rendering of one face: level 0 of its layer in each drawn cube, whose every texel the fullscreen
    /// triangle writes.
    /// </summary>
    private void BeginLight(FrameContext context, uint layer)
    {
        ReadOnlySpan<DrawnCube> cubes = map.DrawnCubes;
        RenderingAttachmentInfo* colors = stackalloc RenderingAttachmentInfo[cubes.Length];
        for (int output = 0; output < cubes.Length; output++)
            colors[output] = new()
            {
                SType = StructureType.RenderingAttachmentInfo,
                ImageView = cubes[output].FaceView((int)layer),
                ImageLayout = ImageLayout.ColorAttachmentOptimal,
                LoadOp = AttachmentLoadOp.DontCare,
                StoreOp = AttachmentStoreOp.Store,
            };
        var rendering = new RenderingInfo
        {
            SType = StructureType.RenderingInfo,
            RenderArea = new(new Offset2D(0, 0), FaceExtent),
            LayerCount = 1,
            ColorAttachmentCount = (uint)cubes.Length,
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
