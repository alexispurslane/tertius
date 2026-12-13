using System.Numerics;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// Renders the cascade sets of the far lights (stage <see cref="FrameGraph.Stage.ShadowMaps"/>).
/// </summary>
/// <remarks>
/// <para><see cref="Prepare"/> runs on the CPU, on the cascade sets that the batcher fitted to this frame's camera, each
/// along its own light's direction (<see cref="ShadowCascades"/>). It writes them into the frame constants, and takes its
/// casters from the frame's placed instances, which the batcher interpolated once (<see cref="PreparedScene.Placed"/>):
/// every one that casts shadows and whose bounding sphere comes within 2 km of the camera, in view or not. Each caster is
/// culled against every cascade box of every set, extruded toward that set's light (<see cref="CascadeMask"/>), and gets
/// one GPU instance per cascade that it touches. The
/// casters are put in mesh order with a counting sort, then each cascade's instances are appended to the frame's instance
/// buffer in that order, the solid casters' run first and the cutout casters' run after it, with one indirect command per
/// stretch of one mesh. All of this is linear in the number of casters, sets and meshes, and allocates nothing in a
/// steady state.</para>
/// <para><see cref="Record"/> draws each cascade into its layer of the <see cref="ShadowMap"/> with a depth-only
/// vkCmdDrawIndexedIndirect per run, from the same global vertex, index and instance buffers as the G-buffer pass. The
/// cutout run's pipeline discards a texel below its material's cutoff (https://github.com/alexispurslane/tertius/wiki/skin-and-hair). It clears the
/// layers of a set without casters too, because the shading passes sample every set that a light names. Depth clamping
/// pancakes casters between a cascade box and its light onto the box's light side. Every face is drawn, so single-sided
/// meshes such as planes cast shadows too.</para>
/// <para>The slope-scaled depth bias goes only where the light can fall (#235, ARCHITECTURE.md, "Shadow bias"). A face of a
/// one-sided material that faces the light takes it, and one that faces away takes none, because the light never falls
/// on that face. So the bias cannot move a caster past its own far side: the map keeps the nearer of the near face moved
/// back and the far face where it is. A face of a two-sided material takes the bias on both sides, because both are
/// lit. The one-sided and the two-sided casters draw in runs of their own, as in the passes that shade.</para>
/// <para>The texel grid passes through the origin of the camera's reference frame, which the snapshot gives as
/// <see cref="RenderSnapshot.OriginInFrame"/> (<see cref="ShadowCascades.Anchor"/>).</para>
/// </remarks>
internal sealed unsafe class ShadowPass : RenderPass
{
    private readonly ShadowMap map;

    /// <summary>The pipelines of the two-sided casters, which draw both faces with the slope-scaled bias.</summary>
    private readonly (Pipeline Solid, Pipeline Cutout) bothFaces;

    /// <summary>The pipelines of the one-sided casters' faces toward the light, with the slope-scaled bias.</summary>
    private readonly (Pipeline Solid, Pipeline Cutout) towardLight;

    /// <summary>The pipelines of the one-sided casters' faces away from the light, without the slope-scaled bias.</summary>
    private readonly (Pipeline Solid, Pipeline Cutout) awayFromLight;

    private Caster[] casters = new Caster[64];
    private int[] order = new int[64];
    private int[] meshStarts = new int[64];

    public ShadowPass(VulkanDevice device, ShaderLibrary shaders, DescriptorLayouts layouts, ShadowMap map)
    {
        this.map = map;
        var desc = new GraphicsPipelineDesc
        {
            Name = "shadow cascades",
            VertexShader = "shadow.vert",
            FragmentShader = null,
            Layout = layouts.SceneLayout,
            ColorFormats = [],
            DepthFormat = map.Format,
            VertexInput = VertexInput.PositionOnly,
            DepthTest = true,
            DepthWrite = true,
            DepthCompare = CompareOp.Greater,
            DepthClamp = true,
            CullMode = CullModeFlags.None,
            // A cascade's clip y follows the light's Y axis and Z points toward the light, but the framebuffer's y points
            // down, so a face toward the light winds clockwise on the map (ShadowCascades.ViewProjection).
            FrontFace = FrontFace.Clockwise,
            // Reversed depth: a negative bias moves casters away from the light.
            DepthBiasSlope = -ShadowBias.SlopeBias,
        };
        bothFaces = CreatePipelines(device: device, shaders: shaders, desc: desc);
        towardLight = CreatePipelines(
            device: device,
            shaders: shaders,
            desc: desc with
            {
                Name = "shadow cascades, toward the light",
                CullMode = CullModeFlags.BackBit,
            }
        );
        awayFromLight = CreatePipelines(
            device: device,
            shaders: shaders,
            desc: desc with
            {
                Name = "shadow cascades, away from the light",
                CullMode = CullModeFlags.FrontBit,
                DepthBiasSlope = 0f,
            }
        );
    }

    /// <summary>
    /// The solid pipeline of a shadow image, <paramref name="desc"/>, and its cutout pipeline: the same, with the
    /// texture coordinate and a fragment stage that discards a texel below the material's cutoff. The cascades and the
    /// local shadow atlas both use it. The device owns both (<see cref="DeviceObjects"/>).
    /// </summary>
    internal static (Pipeline Solid, Pipeline Cutout) CreatePipelines(
        VulkanDevice device,
        ShaderLibrary shaders,
        GraphicsPipelineDesc desc
    ) =>
        (
            desc.Get(device, shaders),
            (
                desc with
                {
                    Name = desc.Name + " cutout",
                    VertexShader = "shadow_cutout.vert",
                    FragmentShader = "shadow_cutout.frag",
                    VertexInput = VertexInput.PositionAndTexCoord,
                }
            ).Get(device, shaders)
        );

    public override string Name => "shadow maps";

    public override void Prepare(FrameContext context)
    {
        PreparedScene scene = context.Scene;
        if (scene.CascadeSetCount == 0)
            return;
        WriteSets(scene);
        ReadOnlySpan<MeshInfo> meshes = context.Scene.Meshes;
        // Without a caster the maps would shadow nothing, so none is drawn and the shaders skip them: the frame
        // constants keep 0 cascades per set.
        if (SelectCasters(scene, out int casterCount) == 0)
        {
            scene.CascadeSetCount = 0;
            scene.HeldCascades = 0;
            return;
        }

        SortByMesh(casterCount, meshes.Length);
        Emit(scene, meshes, casterCount);
        WriteConstants(scene);
    }

    /// <summary>Writes the matrices of every cascade set that the batcher fitted into the frame constants.</summary>
    internal static void WriteSets(PreparedScene scene)
    {
        for (int set = 0; set < scene.CascadeSetCount; set++)
            WriteSet(scene: scene, set: set);
    }

    /// <summary>
    /// The cascades of every set that draw an instance, as a mask with the bit <see cref="ShadowMap.Layer"/> for each
    /// (<see cref="ShadowCascades.SetMask"/>).
    /// </summary>
    internal static int CascadeMask(PreparedScene scene, in PreparedInstance caster)
    {
        int mask = 0;
        for (int set = 0; set < scene.CascadeSetCount; set++)
            mask |= ShadowCascades.SetMask(cascades: scene.CascadeSets[set], caster: caster) << ShadowMap.Layer(set, 0);
        return mask;
    }

    /// <summary>
    /// Finds the casters within 2 km and the cascades each one touches, and keeps those that a drawn layer takes. Returns
    /// the number of casters that the maps hold, held layers included.
    /// </summary>
    private int SelectCasters(PreparedScene scene, out int casterCount)
    {
        int instanceCount = 0,
            mapped = 0;
        casterCount = 0;
        foreach (ref readonly PreparedInstance caster in scene.PlacedSpan)
        {
            int reach = CascadeMask(scene, caster);
            if (reach == 0)
                continue;
            mapped++;
            // A held layer keeps the depth of the frame that drew it (HeldCascades), so it takes no caster.
            int mask = reach & ~scene.HeldCascades;
            if (mask == 0)
                continue;
            if (casterCount == casters.Length)
                Array.Resize(ref casters, casters.Length * 2);
            casters[casterCount++] = new(
                Instance: CasterInstance(caster),
                Mesh: caster.Mesh,
                Cutout: OpaqueRuns.InCutoutRun(caster.Alpha),
                TwoSided: caster.TwoSided,
                Mask: mask
            );
            instanceCount += BitOperations.PopCount((uint)mask);
        }

        scene.ShadowCasters = mapped;
        scene.ShadowInstances = instanceCount;
        return mapped;
    }

    /// <summary>Fills <see cref="order"/> with the caster indices in mesh order, keeping snapshot order within a mesh.</summary>
    private void SortByMesh(int casterCount, int meshCount)
    {
        if (order.Length < casterCount)
            Array.Resize(ref order, Math.Max(casterCount, order.Length * 2));
        if (meshStarts.Length < meshCount + 1)
            Array.Resize(ref meshStarts, Math.Max(meshCount + 1, meshStarts.Length * 2));
        Span<int> starts = meshStarts.AsSpan(0, meshCount + 1);
        starts.Clear();
        for (int i = 0; i < casterCount; i++)
            starts[casters[i].Mesh + 1]++;
        for (int m = 1; m <= meshCount; m++)
            starts[m] += starts[m - 1];
        for (int i = 0; i < casterCount; i++)
            order[starts[casters[i].Mesh]++] = i;
    }

    /// <summary>
    /// The GPU instance of a caster in a shadow image: its transform and its material, whose cutoff the cutout pipeline
    /// reads. The shadow images read no map.
    /// </summary>
    internal static GpuInstance CasterInstance(in PreparedInstance caster) =>
        GpuInstance.From(
            position: caster.Position,
            rotation: caster.Rotation,
            scale: caster.Scale,
            material: caster.Material,
            map: 0,
            holdsLight: caster.HoldsLight,
            // A shadow image writes no card code.
            placedIndex: 0
        );

    /// <summary>
    /// For each cascade of each set, appends the instances of its four runs in mesh order, with one indirect command per
    /// stretch of one mesh in each run: the one-sided casters' solid and cutout runs, then the two-sided casters'.
    /// </summary>
    private void Emit(PreparedScene scene, ReadOnlySpan<MeshInfo> meshes, int casterCount)
    {
        for (int layer = 0; layer < scene.CascadeSetCount * ShadowCascades.Count; layer++)
        {
            scene.ShadowCommands[layer] = new(
                OneSided: EmitRuns(
                    scene: scene,
                    meshes: meshes,
                    layer: layer,
                    twoSided: false,
                    casterCount: casterCount
                ),
                TwoSided: EmitRuns(scene: scene, meshes: meshes, layer: layer, twoSided: true, casterCount: casterCount)
            );
        }
    }

    /// <summary>Appends the solid run, then the cutout run, of the casters of <paramref name="twoSided"/> in <paramref name="layer"/>.</summary>
    private OpaqueRuns EmitRuns(
        PreparedScene scene,
        ReadOnlySpan<MeshInfo> meshes,
        int layer,
        bool twoSided,
        int casterCount
    ) =>
        new(
            Solid: EmitRun(
                scene: scene,
                meshes: meshes,
                run: new(Layer: layer, Cutout: false, TwoSided: twoSided),
                casterCount: casterCount
            ),
            Cutout: EmitRun(
                scene: scene,
                meshes: meshes,
                run: new(Layer: layer, Cutout: true, TwoSided: twoSided),
                casterCount: casterCount
            )
        );

    /// <summary>One run of a layer: the casters of <see cref="Cutout"/> and <see cref="TwoSided"/> that touch <see cref="Layer"/>.</summary>
    private readonly record struct Run(int Layer, bool Cutout, bool TwoSided);

    /// <summary>Appends the instances of the casters of <paramref name="run"/>, in mesh order, and their commands.</summary>
    private CommandRange EmitRun(PreparedScene scene, ReadOnlySpan<MeshInfo> meshes, Run run, int casterCount)
    {
        int bit = 1 << run.Layer,
            currentMesh = -1,
            first = scene.CommandCount;
        foreach (int index in order.AsSpan(0, casterCount))
        {
            ref readonly Caster caster = ref casters[index];
            if ((caster.Mask & bit) == 0 || caster.Cutout != run.Cutout || caster.TwoSided != run.TwoSided)
                continue;
            AppendCaster(
                scene: scene,
                meshes: meshes,
                instance: caster.Instance,
                mesh: caster.Mesh,
                currentMesh: ref currentMesh
            );
        }

        return new(first, scene.CommandCount - first);
    }

    /// <summary>
    /// Appends one caster of a run in mesh order: its instance, and either one more instance on the run's last indirect
    /// command, when its mesh is <paramref name="currentMesh"/>, or a new command for its mesh, which becomes the current one.
    /// </summary>
    internal static void AppendCaster(
        PreparedScene scene,
        ReadOnlySpan<MeshInfo> meshes,
        in GpuInstance instance,
        int mesh,
        ref int currentMesh
    )
    {
        int gpuIndex = scene.AppendInstance(instance);
        if (mesh == currentMesh)
        {
            scene.Commands[scene.CommandCount - 1].InstanceCount++;
            return;
        }

        currentMesh = mesh;
        MeshInfo info = meshes[mesh];
        scene.AppendCommand(
            new()
            {
                IndexCount = info.IndexCount,
                InstanceCount = 1,
                FirstIndex = info.FirstIndex,
                VertexOffset = info.VertexOffset,
                FirstInstance = (uint)gpuIndex,
            }
        );
    }

    /// <summary>Writes the matrices of one cascade set into the frame constants.</summary>
    private static void WriteSet(PreparedScene scene, int set)
    {
        ref ShadowCascadeArray cascades = ref scene.CascadeSets[set];
        ref GpuCascadeSet gpu = ref scene.Constants.CascadeSets[set];
        for (int i = 0; i < ShadowCascades.Count; i++)
            gpu.ViewProj[i] = cascades[i].ViewProjection;
    }

    /// <summary>Writes what every cascade set shares into the frame constants: the splits, the texels and the biases.</summary>
    private void WriteConstants(PreparedScene scene)
    {
        ref GpuFrameConstants constants = ref scene.Constants;
        // Every set is fitted to the same camera with the same map, so the slices and the texels are the same in each.
        ref ShadowCascadeArray cascades = ref scene.CascadeSets[0];
        constants.Counts = constants.Counts with { Z = ShadowCascades.Count };
        constants.ShadowSplits = new(
            x: ShadowCascades.Split(0),
            y: ShadowCascades.Split(1),
            z: ShadowCascades.Split(2),
            w: ShadowCascades.Split(3)
        );
        constants.ShadowBlendStart = new(
            x: ShadowCascades.BlendStart(0),
            y: ShadowCascades.BlendStart(1),
            z: ShadowCascades.BlendStart(2),
            w: ShadowCascades.BlendStart(3)
        );
        constants.ShadowTexel = new(
            x: cascades[0].TexelSize,
            y: cascades[1].TexelSize,
            z: cascades[2].TexelSize,
            w: cascades[3].TexelSize
        );
        float depthPerUv = cascades[0].HalfExtent / cascades[0].DepthHalfRange;
        // One texel of world distance along the light is depthPerUv / size in [0, 1] depth units. The batcher writes the
        // normal offset, y, in every frame, because the tiles take it too.
        constants.ShadowParams.X = 1f / map.Size;
        constants.ShadowParams.Z = ShadowBias.ConstantBiasTexels * depthPerUv / map.Size;
    }

    public override void Record(FrameContext context)
    {
        PreparedScene scene = context.Scene;
        if (scene.CascadeSetCount == 0)
            return;
        Vk vk = context.Vk;
        CommandBuffer commandBuffer = context.CommandBuffer;
        BarrierBatch barriers = context.Barriers;
        BarrierCasterInputs(context);
        // A held layer keeps its depth, so the image keeps its contents then.
        barriers.Image(map.Image, ImageUse.DepthAttachment, discard: scene.HeldCascades == 0);
        barriers.Flush(vk, commandBuffer);

        var extent = new Extent2D((uint)map.Size, (uint)map.Size);
        for (int layer = 0; layer < scene.CascadeSetCount * ShadowCascades.Count; layer++)
        {
            if ((scene.HeldCascades & (1 << layer)) != 0)
                continue;
            (int set, int cascade) = Math.DivRem(layer, ShadowCascades.Count);
            var depth = new RenderingAttachmentInfo
            {
                SType = StructureType.RenderingAttachmentInfo,
                ImageView = map.LayerView(set, cascade),
                ImageLayout = ImageLayout.DepthAttachmentOptimal,
                LoadOp = AttachmentLoadOp.Clear,
                StoreOp = AttachmentStoreOp.Store,
                // Reversed depth: 0 is the far side of the cascade, so an empty texel shadows nothing. A set without
                // casters is cleared too, because its light's slot names it.
                ClearValue = new(depthStencil: new ClearDepthStencilValue(0f, 0)),
            };
            var rendering = new RenderingInfo
            {
                SType = StructureType.RenderingInfo,
                RenderArea = new(new Offset2D(0, 0), extent),
                LayerCount = 1,
                PDepthAttachment = &depth,
            };
            vk.CmdBeginRendering(commandBuffer, &rendering);
            // Every layer shares the sets, the viewport and the geometry, which stay bound. Layer 0 is a near cascade,
            // which no frame holds.
            if (layer == 0)
                BindDepthOnly(context: context, extent: extent);

            SidedRuns runs = scene.ShadowCommands[layer];
            if (runs.Count > 0)
            {
                GeometryPass.PushDraw(context: context, viewProjection: scene.CascadeSets[set][cascade].ViewProjection);
                DrawCasters(context: context, runs: runs);
            }

            vk.CmdEndRendering(commandBuffer);
        }
    }

    /// <summary>
    /// Draws one layer's casters: the one-sided casters' faces toward the light and the two-sided casters' faces with the
    /// slope-scaled bias, solid runs before cutout runs, then the one-sided casters' faces away from the light without it.
    /// </summary>
    private void DrawCasters(FrameContext context, SidedRuns runs)
    {
        GeometryPass.DrawRuns(
            context: context,
            first: runs.OneSided,
            second: runs.TwoSided,
            solid: (First: towardLight.Solid, Second: bothFaces.Solid),
            cutout: (First: towardLight.Cutout, Second: bothFaces.Cutout)
        );
        GeometryPass.DrawRuns(
            context: context,
            runs: runs.OneSided,
            solid: awayFromLight.Solid,
            cutout: awayFromLight.Cutout
        );
    }

    /// <summary>
    /// Adds the barriers for what the casters of a depth-only shadow pass read: the geometry, and the materials, whose
    /// cutoffs the cutout casters' fragment stage reads. The cascades and the local shadow atlas both use it.
    /// </summary>
    internal static void BarrierCasterInputs(FrameContext context)
    {
        BarrierBatch barriers = context.Barriers;
        barriers.Buffer(context.Geometry.VertexBuffer, BufferUse.VertexInput);
        barriers.Buffer(context.Geometry.IndexBuffer, BufferUse.VertexInput);
        barriers.Buffer(context.Materials.Buffer, BufferUse.ShaderRead);
    }

    /// <summary>
    /// Binds what every layer of a depth-only shadow image shares: the frame set and the textures, which the cutout
    /// pipeline samples, a viewport of <paramref name="extent"/> and the geometry. The cascades and the local shadow atlas
    /// both use it, and their runs bind their pipelines.
    /// </summary>
    internal static void BindDepthOnly(FrameContext context, Extent2D extent)
    {
        Vk vk = context.Vk;
        CommandBuffer commandBuffer = context.CommandBuffer;
        // Not the G-buffer set: it holds this very image as a sampled descriptor.
        DescriptorSet* sets = stackalloc[] { context.Frame.FrameSet, context.Frame.TextureSet };
        vk.CmdBindDescriptorSets(
            commandBuffer: commandBuffer,
            pipelineBindPoint: PipelineBindPoint.Graphics,
            layout: context.Layouts.SceneLayout,
            firstSet: 0,
            descriptorSetCount: 2,
            pDescriptorSets: sets,
            dynamicOffsetCount: 0,
            pDynamicOffsets: null
        );
        context.SetViewport(extent);
        GeometryPass.BindGeometry(context);
    }

    /// <summary>
    /// A selected caster: its GPU instance, its mesh, whether it draws in the cutout run and in a two-sided run, and a bit for each cascade of each
    /// set that it touches.
    /// </summary>
    private readonly record struct Caster(GpuInstance Instance, int Mesh, bool Cutout, bool TwoSided, int Mask);
}
