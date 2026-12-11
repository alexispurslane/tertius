using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>Which cube array of the environment maps a test hook reads.</summary>
internal enum EnvironmentImage
{
    /// <summary>The radiance maps: the drawn faces and their mips, weighted by solid angle.</summary>
    Radiance,

    /// <summary>The specular maps: the GGX-prefiltered levels.</summary>
    Specular,

    /// <summary>The irradiance cubes: D(n), the maps' ambient diffuse radiance, and its mips.</summary>
    Irradiance,

    /// <summary>
    /// The eye-independent light cubes: each texel's diffuse reflection and glow, its open-sky share, and its mips.
    /// </summary>
    EyeIndependentLight,
}

/// <summary>
/// The scene environment maps, one for each served frame of the camera's chain (https://github.com/alexispurslane/tertius/wiki/environment-map, "Images and
/// buffers", and https://github.com/alexispurslane/tertius/wiki/environment-maps-per-frame, "Images, buffers, growth and descriptors"): the radiance maps
/// and the eye-independent light cubes that the face pass draws, the specular maps that the prefilter derives from the
/// radiance maps, the irradiance cubes that it derives from the eye-independent light cubes, one readback
/// buffer per frame slot for the cubes' last level, and the CPU state of which faces a frame draws. Map i, root first, is
/// cube i of each cube array, layers 6i to 6i + 5. One set of maps serves every frame in flight.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Each face of map i holds the frame that last drew it, in the axes of map i's frame, for the served chain of
/// <see cref="DrawnFor"/>.</item>
/// <item>Map i's mips are a pure function of its six faces' level 0, rebuilt in every frame that draws one of its faces.
/// A face's sharp specular levels hold its last draw. Its levels from <see cref="PrefilterLevels.FirstEased"/> on move to
/// that draw's light, which <see cref="SpecularTargets"/> holds, and show it from the face's end draw on. The irradiance
/// cube combines the six contributions to every direction (ARCHITECTURE.md, "The prefilter").</item>
/// <item>Each face's eye-independent light level 0 holds the same draw as its radiance level 0.</item>
/// <item>Map i's eye-independent light levels 1 and up are a pure function of its six faces' level 0 of that cube.</item>
/// <item>The images hold <see cref="Capacity"/> maps, at least the served maps of every frame since the last growth.</item>
/// <item>A slot's readback buffer holds the last level of the irradiance cubes of the served maps of the slot's last
/// submitted frame, once its fence signals.</item>
/// <item><see cref="DrawnFor"/> and each slot's count of maps change only in <see cref="Drew"/>, after a frame's
/// submission, so a frame that throws before it leaves them as they were.</item>
/// </list>
/// </remarks>
internal sealed unsafe class EnvironmentMap : IDisposable
{
    public const Format RadianceFormat = Format.R16G16B16A16Sfloat;
    public const Format FaceDepthFormat = Format.D32Sfloat;

    /// <summary>The last level of one map's irradiance cube: <see cref="Irradiance.Texels"/> RGBA16F texels.</summary>
    private const ulong MapReadbackBytes = Rendering.Irradiance.Texels * 4 * sizeof(ushort);

    /// <summary>Each readback buffer: room for every map that the renderer serves (decision 22).</summary>
    private const ulong ReadbackBytes = EnvironmentChain.MaxMaps * MapReadbackBytes;

    private readonly VulkanDevice device;
    private readonly DeviceAllocator allocator;
    private readonly DescriptorLayouts layouts;
    private readonly DescriptorSet[] specularDispatchSets;
    private readonly DescriptorSet[] downsampleSets;
    private readonly DescriptorSet[] eyeIndependentDownsampleSets;
    private readonly GpuBuffer[] readbacks;

    /// <summary>The served maps of each slot's last submitted frame, whose cubes' last level its readback buffer holds.</summary>
    private readonly int[] readbackMaps;

    /// <summary>The views of <see cref="FarLight"/>'s faces, empty without it.</summary>
    private readonly ImageView[] farFaceViews = [];

    private readonly IrradianceReading?[] readings = new IrradianceReading?[EnvironmentChain.MaxMaps];
    private readonly long[] drawnFor = new long[EnvironmentChain.MaxMaps];
    private readonly FaceMask[] facesOfMaps = new FaceMask[EnvironmentChain.MaxMaps];
    private readonly uint[] blendDrawsOfMaps = new uint[EnvironmentChain.MaxMaps];
    private readonly bool[] heldOfMaps = new bool[EnvironmentChain.MaxMaps];
    private int drawnForLength;
    private MapImages images;
    private DrawnCube[] drawnCubes = [];

    /// <exception cref="NotSupportedException">
    /// The device cannot draw or sample <see cref="FaceSurface.ImageFormat"/>.
    /// </exception>
    public EnvironmentMap(
        VulkanDevice device,
        DeviceAllocator allocator,
        DescriptorLayouts layouts,
        SceneEnvironmentMap setting,
        int framesInFlight,
        bool farLight = false
    )
    {
        this.device = device;
        this.allocator = allocator;
        this.layouts = layouts;
        Setting = setting;
        Levels = PrefilterLevels.Count(setting.FaceSize);
        specularDispatchSets = new DescriptorSet[PrefilterLevels.Dispatches(Levels)];
        downsampleSets = new DescriptorSet[
            PrefilterLevels.DownsampleDispatches(PrefilterLevels.RadianceLevels(setting.FaceSize))
        ];
        eyeIndependentDownsampleSets = new DescriptorSet[downsampleSets.Length];
        readbacks = new GpuBuffer[framesInFlight];
        readbackMaps = new int[framesInFlight];
        try
        {
            FaceDepth = CreateFaceDepth(device: device, allocator: allocator, setting: setting);
            FaceSurface = new FaceSurface(
                device: device,
                allocator: allocator,
                layouts: layouts,
                faceSize: setting.FaceSize
            );
            CreateReadbacks(device: device, allocator: allocator, readbacks: readbacks);
            if (farLight)
            {
                FarLight = CreateFarLight(device: device, allocator: allocator, faceSize: setting.FaceSize);
                farFaceViews = new ImageView[CubeFaces.Count];
                for (int face = 0; face < CubeFaces.Count; face++)
                    farFaceViews[face] = FarLight.CreateLayerView((uint)face);
            }
            images = new MapImages(device: device, allocator: allocator, setting: setting, levels: Levels, maps: 1);
            // The pool frees the sets when the descriptor layouts are disposed.
            PrefilterSet = layouts.AllocateEnvironmentPrefilterSet();
            for (int dispatch = 0; dispatch < specularDispatchSets.Length; dispatch++)
                specularDispatchSets[dispatch] = layouts.AllocateEnvironmentLevelsSet();
            for (int dispatch = 0; dispatch < downsampleSets.Length; dispatch++)
            {
                downsampleSets[dispatch] = layouts.AllocateEnvironmentLevelsSet();
                eyeIndependentDownsampleSets[dispatch] = layouts.AllocateEnvironmentLevelsSet();
            }

            IrradianceSet = layouts.AllocateEnvironmentLevelsSet();
            WriteImageSets();
            drawnCubes = DrawnCubesOf(images);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public SceneEnvironmentMap Setting { get; }

    /// <summary>L, the levels of the specular maps: <see cref="PrefilterLevels.Count"/> of the face size.</summary>
    public int Levels { get; }

    /// <summary>The maps that the images hold: 1 at first, then the most served maps of any frame. It never shrinks.</summary>
    public int Capacity => images.Capacity;

    /// <summary>
    /// Counts the growths of the images, which make <see cref="Specular"/> and <see cref="Irradiance"/> anew. A frame slot
    /// rewrites its bindings of them when its count differs.
    /// </summary>
    public int ImagesVersion { get; private set; }

    /// <summary>
    /// The radiance maps: an RGBA16F cube array of plain radiance and the open-sky share, with its full mip chain, one cube
    /// per map.
    /// </summary>
    public GpuImage Radiance => images.Radiance;

    /// <summary>
    /// The eye-independent light cubes: an RGBA16F cube array with the radiance maps' face size and levels, one cube per
    /// map. Level 0 holds the light that the surface of the radiance map's texel sends the same way in every direction, its
    /// diffuse reflection and its glow, seen through the haze, in plain radiance, and the sky where the texel shows the sky.
    /// Each later level holds the mean of its children over their solid angles, as the radiance maps' mips do. The
    /// irradiance pass is its only reader (https://github.com/alexispurslane/tertius/wiki/environment-map, "The irradiance").
    /// </summary>
    public GpuImage EyeIndependentLight => images.EyeIndependentLight;

    /// <summary>The specular maps: an RGBA16F cube array whose level k holds the lobe of roughness k / (L − 1), one cube per map.</summary>
    public GpuImage Specular => images.Specular;

    /// <summary>
    /// The irradiance cubes: an RGBA16F cube array of <see cref="IrradianceCube.Levels"/> levels, one cube per map, at
    /// binding 14 of every frame set. Level 0 holds D at each texel's direction, the convolution of
    /// <see cref="EyeIndependentLight"/>, alpha the open-sky share that a Lambert surface sees, and each later level the
    /// mean of its children over their solid angles.
    /// </summary>
    public GpuImage Irradiance => images.Irradiance;

    /// <summary>The six capture faces' contributions to every irradiance texel, with the blend end draw of each face.</summary>
    public GpuBuffer IrradianceContributions => images.IrradianceContributions;

    /// <summary>
    /// What the eased levels of <see cref="Specular"/> move to (environment_specular_targets.glsl, THE EASED LEVELS), with the
    /// end draw of each face's move.
    /// </summary>
    public GpuBuffer SpecularTargets => images.SpecularTargets;

    /// <summary>
    /// The far store of the camera's frame's map, while the light volume is on, else null: one RGBA16F cube of the map's
    /// face size and one level. A smaller far store cost the same. Each face holds the eye-independent light of the
    /// fragments that it keeps (volume_layout.glsl, THE FAR BOX), as the face of the camera's frame's map last drew them, and
    /// the sky where no such fragment lies. Alpha holds the inverse of the fragment's distance from the eye in 1/m, 0 for the sky.
    /// So it shows what lies behind a near surface. It is drawn with that map's faces, so a face is as old as that map's
    /// face (https://github.com/alexispurslane/tertius/wiki/environment-map, "The capture"). The places on the
    /// light volume's border read it on their turns (volume.glsl, THE BORDER'S PLACES), and the far lobes read each face on
    /// the draw that captures it (THE FACES' PARTS).
    /// </summary>
    public GpuImage? FarLight { get; }

    /// <summary>The 2D view of face <paramref name="face"/> of <see cref="FarLight"/>: the far light pass's color attachment.</summary>
    public ImageView FarFaceView(CubeFace face) => farFaceViews[(int)face];

    /// <summary>The depth target of a face: D32, reversed, cleared for each depth range. The faces draw one after another.</summary>
    public GpuImage FaceDepth { get; }

    /// <summary>The surface record of a face, which its light pass lights each texel from. The faces draw one after another.</summary>
    public FaceSurface FaceSurface { get; }

    /// <summary>
    /// Set 0 of the prefilter layout: the radiance map, which the specular prefilter reads, the irradiance contributions,
    /// the eye-independent light cubes, which the irradiance pass reads, and the targets of the eased specular levels.
    /// </summary>
    public DescriptorSet PrefilterSet { get; }

    /// <summary>
    /// The served chain, frame ids root first, that the stored faces were drawn for: the chain of the last submitted frame.
    /// Empty before the first submitted frame and after a growth.
    /// </summary>
    public ReadOnlySpan<long> DrawnFor => drawnFor.AsSpan(0, drawnForLength);

    /// <summary>
    /// The levels set of dispatch <paramref name="dispatch"/> of the specular maps, every layer, written again at each
    /// growth: binding b holds level first + b of <see cref="PrefilterLevels.LevelsOfDispatch"/>, and a binding past the
    /// dispatch's last level holds that last level again, a valid view that the dispatch never writes.
    /// </summary>
    public DescriptorSet SpecularDispatchSet(int dispatch) => specularDispatchSets[dispatch];

    /// <summary>
    /// The levels set of the irradiance cubes, every layer, written again at each growth: binding b holds level b. The
    /// convolution writes binding 0, and the downsample reads binding 0 and writes the others.
    /// </summary>
    public DescriptorSet IrradianceSet { get; }

    /// <summary>
    /// The cube arrays that the face pass draws and the downsample levels, in the order of the face shaders' color outputs:
    /// the radiance maps, then the eye-independent light cubes. Made anew at each growth.
    /// </summary>
    public ReadOnlySpan<DrawnCube> DrawnCubes => drawnCubes;

    /// <summary>
    /// The last level of the irradiance cubes of the first <paramref name="maps"/> maps from the last frame whose GPU work
    /// finished, each null before a frame that served it finished.
    /// </summary>
    public ReadOnlyMemory<IrradianceReading?> ReadingsOf(int maps) => readings.AsMemory(0, maps);

    /// <summary>
    /// The one choke point of the maps' automatic machinery (https://github.com/alexispurslane/tertius/wiki/environment-maps-per-frame, "Which faces a frame
    /// draws", decision 26): grows the images when the served chain is longer than ever before, then returns the faces that
    /// drawn frame <paramref name="frame"/> draws of each served map. A map draws every face when it is not kept from
    /// <see cref="DrawnFor"/> or the draw refreshes every face, and its slots in turn otherwise. The returned masks and
    /// <see cref="BlendFrames"/> describe the draw that this call prepares, until the next call.
    /// <see cref="Drew"/> stores the chain after submission.
    /// </summary>
    /// <param name="served">The served chain, frame ids root first: from 1 to <see cref="EnvironmentChain.MaxMaps"/> of them.</param>
    /// <param name="everyFace">
    /// Whether the draw refreshes every face of every map (<see cref="FrameHistory.PendingFrame.RefreshesEveryFace"/>).
    /// </param>
    /// <param name="cut">
    /// Whether the draw cuts the camera (<see cref="FrameHistory.PendingFrame.CutsTheCamera"/>): the maps' last captures
    /// then show another place.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">The served chain has no frame or more than the renderer serves.</exception>
    public ReadOnlyMemory<FaceMask> FacesFor(long frame, ReadOnlySpan<long> served, bool everyFace, bool cut)
    {
        ArgumentOutOfRangeException.ThrowIfZero(served.Length, nameof(served));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(served.Length, EnvironmentChain.MaxMaps, nameof(served));
        if (served.Length > Capacity)
            Grow(served.Length);
        Span<FaceMask> faces = facesOfMaps.AsSpan(0, served.Length);
        EnvironmentFaces.InTurn(frame, Setting.FacesPerFrame, faces);
        uint turn = (uint)EnvironmentFaces.TurnDraws(maps: served.Length, facesPerFrame: Setting.FacesPerFrame);
        for (int map = 0; map < faces.Length; map++)
        {
            bool refreshes = EnvironmentFaces.RefreshesAll(
                drawnFor: DrawnFor,
                served: served,
                map: map,
                everyFace: everyFace
            );
            if (refreshes)
                faces[map] = FaceMask.All;
            blendDrawsOfMaps[map] = refreshes ? 1 : turn;
            heldOfMaps[map] = !cut && EnvironmentChain.Keeps(drawnFor: DrawnFor, served: served, map: map);
        }
        return facesOfMaps.AsMemory(0, served.Length);
    }

    /// <summary>
    /// Whether map <paramref name="map"/>'s irradiance cube holds the light around the eye from an earlier draw, for the
    /// draw that the last <see cref="FacesFor"/> prepares: the last submitted step drew the same chain (it keeps the map,
    /// <see cref="EnvironmentChain.Keeps"/>), and the camera did not cut since. The first draw of a chain, and the first
    /// after a growth, hold none: the cube then holds another map's light or the image's undefined content. The draw of a
    /// cut holds none: the cube then holds the light of the place that the camera left. The first draw of a still keeps
    /// its capture, because the camera moved there without a cut.
    /// </summary>
    public bool HoldsCapture(int map) => heldOfMaps[map];

    /// <summary>
    /// The draws over which the faces of map <paramref name="map"/> that the last <see cref="FacesFor"/> chose move its
    /// published light to their capture, the current draw included (face_ease.glsl): the map's diffuse light, its eased
    /// specular levels, and the far light of the light volume's border for the camera's frame's map. An ordinary capture
    /// takes one turn of the faces (<see cref="EnvironmentFaces.TurnDraws"/>). A refresh takes one draw.
    /// </summary>
    public uint BlendFrames(int map) => blendDrawsOfMaps[map];

    /// <summary>
    /// Records that the drawn frame in frame slot <paramref name="slot"/> was submitted for the served chain
    /// <paramref name="served"/>, with the faces that <see cref="FacesFor"/> chose, so that <see cref="DrawnFor"/> and the
    /// slot's count of maps describe the last finished step. A frame that throws before its submission leaves them as they
    /// were: the next frame draws again every face that it would have refreshed, because a face that no submitted frame
    /// drew holds the image's undefined content, which can be a NaN or an infinity on a Linux driver (ARCHITECTURE.md,
    /// "Portable Vulkan"), and the slot's next <see cref="Collect"/> reads only the maps that its last submitted frame
    /// copied.
    /// </summary>
    public void Drew(ReadOnlySpan<long> served, int slot)
    {
        served.CopyTo(drawnFor);
        drawnForLength = served.Length;
        readbackMaps[slot] = served.Length;
    }

    /// <summary>
    /// Leaves every level of the irradiance cubes read-only for this frame's readers, in
    /// <see cref="ImageUse.SampledVertexFragment"/>, and copies the last level of the first <paramref name="maps"/> maps'
    /// cubes into the readback buffer of <paramref name="slot"/>, right after the prefilter, so that a reading is the
    /// irradiance that this frame's passes use. It starts from the cubes' recorded state: the storage writes of this
    /// frame's prefilter, or the reads of an earlier frame. <see cref="Drew"/> records the count once the frame is
    /// submitted.
    /// </summary>
    public void RecordReadback(CommandBuffer commandBuffer, BarrierBatch barriers, int slot, int maps)
    {
        GpuImage cube = Irradiance;
        GpuBuffer readback = readbacks[slot];
        ResourceState before = cube.State;
        ResourceState sampled = ResourceUses.Describe(ImageUse.SampledVertexFragment);
        AccessFlags2 written = before.Access & ResourceUses.WriteMask;
        const uint last = IrradianceCube.Levels - 1;

        // The copy reads the last level, and this frame's readers read the others.
        barriers.ImageLevels(
            image: cube,
            baseMip: last,
            mipCount: 1,
            oldLayout: before.Layout,
            newLayout: ImageLayout.TransferSrcOptimal,
            srcStages: before.Stages,
            srcAccess: written,
            dstStages: PipelineStageFlags2.AllTransferBit,
            dstAccess: AccessFlags2.TransferReadBit
        );
        barriers.ImageLevels(
            image: cube,
            baseMip: 0,
            mipCount: last,
            oldLayout: before.Layout,
            newLayout: sampled.Layout,
            srcStages: before.Stages,
            srcAccess: written,
            dstStages: sampled.Stages,
            dstAccess: sampled.Access
        );
        barriers.Buffer(readback, BufferUse.TransferDestination);
        barriers.Flush(device.Vk, commandBuffer);
        RecordCopy(commandBuffer: commandBuffer, readback: readback, maps: maps);

        barriers.Buffer(readback, BufferUse.HostRead);
        // A copy only reads, so the layout's change waits for it with no access to make visible.
        barriers.ImageLevels(
            image: cube,
            baseMip: last,
            mipCount: 1,
            oldLayout: ImageLayout.TransferSrcOptimal,
            newLayout: sampled.Layout,
            srcStages: PipelineStageFlags2.AllTransferBit,
            srcAccess: AccessFlags2.None,
            dstStages: sampled.Stages,
            dstAccess: sampled.Access
        );
        barriers.Flush(device.Vk, commandBuffer);
        cube.State = sampled;
    }

    /// <summary>
    /// Copies the last level of the first <paramref name="maps"/> maps' irradiance cubes, in the
    /// <see cref="ImageLayout.TransferSrcOptimal"/> layout, into <paramref name="readback"/>, tightly packed in layer, row
    /// and column order, as <see cref="Collect"/> reads it.
    /// </summary>
    private void RecordCopy(CommandBuffer commandBuffer, GpuBuffer readback, int maps)
    {
        var region = new BufferImageCopy
        {
            ImageSubresource = new(
                aspectMask: ImageAspectFlags.ColorBit,
                mipLevel: IrradianceCube.Levels - 1,
                baseArrayLayer: 0,
                layerCount: (uint)(CubeFaces.Count * maps)
            ),
            ImageExtent = new(IrradianceCube.CoarsestSize, IrradianceCube.CoarsestSize, 1),
        };
        device.Vk.CmdCopyImageToBuffer(
            commandBuffer: commandBuffer,
            srcImage: Irradiance.Handle,
            srcImageLayout: ImageLayout.TransferSrcOptimal,
            dstBuffer: readback.Handle,
            regionCount: 1,
            pRegions: &region
        );
    }

    /// <summary>
    /// Reads the irradiance of the maps that <paramref name="frame"/>, the last frame that <paramref name="slot"/>
    /// submitted, served, once its fence has signaled. A slot that has drawn no frame leaves the readings as they are, and
    /// so does a frame for the maps past the ones that it served.
    /// </summary>
    public void Collect(int slot, long frame)
    {
        if (frame < 0)
            return;
        ReadOnlySpan<Half> texels = readbacks[slot]
            .AsSpan<Half>(EnvironmentChain.MaxMaps * Rendering.Irradiance.Halves);
        for (int map = 0; map < readbackMaps[slot]; map++)
            readings[map] = new(
                Frame: frame,
                Irradiance: Rendering.Irradiance.Of(
                    texels.Slice(map * Rendering.Irradiance.Halves, Rendering.Irradiance.Halves)
                )
            );
    }

    /// <summary>
    /// Makes the images hold <paramref name="maps"/> maps (decision 23): waits for the device, as a resize does, makes the
    /// cube arrays and their views anew, then disposes the old ones, points the map's own sets at the new ones, and empties
    /// <see cref="DrawnFor"/>, because the new images hold no face. A growth that throws leaves the old images whole. Each
    /// frame slot rewrites its bindings of the specular maps and the irradiance cubes by
    /// <see cref="ImagesVersion"/>.
    /// </summary>
    private void Grow(int maps)
    {
        device.WaitIdle();
        var grown = new MapImages(device: device, allocator: allocator, setting: Setting, levels: Levels, maps: maps);
        images.Dispose();
        images = grown;
        WriteImageSets();
        drawnCubes = DrawnCubesOf(images);
        drawnForLength = 0;
        ImagesVersion++;
    }

    /// <summary>The depth target of a face of <paramref name="setting"/>'s face size.</summary>
    private static GpuImage CreateFaceDepth(
        VulkanDevice device,
        DeviceAllocator allocator,
        SceneEnvironmentMap setting
    ) =>
        GpuImage.Create(
            device: device,
            allocator: allocator,
            extent: new((uint)setting.FaceSize, (uint)setting.FaceSize),
            format: FaceDepthFormat,
            usage: ImageUsageFlags.DepthStencilAttachmentBit,
            mipLevels: 1,
            name: "environment face depth"
        );

    /// <summary>
    /// The far store: one cube of <paramref name="faceSize"/> texels a side and one level, which the far light pass draws
    /// face by face, its readers sample, and the test hook copies.
    /// </summary>
    private static GpuImage CreateFarLight(VulkanDevice device, DeviceAllocator allocator, int faceSize) =>
        GpuImage.Create(
            device: device,
            allocator: allocator,
            extent: new((uint)faceSize, (uint)faceSize),
            format: RadianceFormat,
            usage: ImageUsageFlags.ColorAttachmentBit | ImageUsageFlags.SampledBit | ImageUsageFlags.TransferSrcBit,
            mipLevels: 1,
            name: "environment far light",
            arrayLayers: CubeFaces.Count,
            cubeArray: true
        );

    /// <summary>
    /// Fills <paramref name="readbacks"/> with one readback buffer per frame slot. The map's own disposal frees the buffers
    /// made before a failure.
    /// </summary>
    private static void CreateReadbacks(VulkanDevice device, DeviceAllocator allocator, GpuBuffer[] readbacks)
    {
        for (int slot = 0; slot < readbacks.Length; slot++)
            readbacks[slot] = GpuBuffer.Create(
                device: device,
                allocator: allocator,
                size: ReadbackBytes,
                usage: BufferUsageFlags.TransferDstBit,
                memoryUsage: MemoryUsage.Readback,
                name: $"frame {slot} irradiance readback"
            );
    }

    /// <summary>
    /// The drawn cubes of <paramref name="images"/>. The prefilter is the only reader of both: the specular prefilter of the
    /// radiance maps, and the irradiance pass of the eye-independent light cubes.
    /// </summary>
    private DrawnCube[] DrawnCubesOf(MapImages images) =>
        [
            new(
                image: images.Radiance,
                readers: ImageUse.SampledCompute,
                faceViews: images.FaceViews,
                downsampleSets: downsampleSets
            ),
            new(
                image: images.EyeIndependentLight,
                readers: ImageUse.SampledCompute,
                faceViews: images.EyeIndependentFaceViews,
                downsampleSets: eyeIndependentDownsampleSets
            ),
        ];

    /// <summary>
    /// Points the sets at the current images: the radiance maps and the eye-independent light cubes in the prefilter set,
    /// the level views of the radiance maps, the eye-independent light cubes and the specular maps in the levels sets of
    /// their dispatches, and those of the irradiance cubes in theirs.
    /// </summary>
    private void WriteImageSets()
    {
        layouts.WriteImage(set: PrefilterSet, binding: 0, arrayElement: 0, image: Radiance);
        layouts.WriteImage(set: PrefilterSet, binding: 3, arrayElement: 0, image: EyeIndependentLight);
        layouts.WriteBuffer(
            set: PrefilterSet,
            binding: 2,
            type: DescriptorType.StorageBuffer,
            buffer: IrradianceContributions
        );
        layouts.WriteBuffer(set: PrefilterSet, binding: 4, type: DescriptorType.StorageBuffer, buffer: SpecularTargets);
        for (int dispatch = 0; dispatch < specularDispatchSets.Length; dispatch++)
        {
            (int first, int count) = PrefilterLevels.LevelsOfDispatch(dispatch: dispatch, levels: Levels);
            WriteLevelsSet(set: specularDispatchSets[dispatch], views: images.LevelViews.AsSpan(first, count));
        }

        int radianceLevels = images.RadianceLevelViews.Length;
        for (int dispatch = 0; dispatch < downsampleSets.Length; dispatch++)
        {
            (int source, int count) = PrefilterLevels.LevelsOfDownsample(dispatch: dispatch, levels: radianceLevels);
            WriteLevelsSet(set: downsampleSets[dispatch], views: images.RadianceLevelViews.AsSpan(source, count + 1));
            WriteLevelsSet(
                set: eyeIndependentDownsampleSets[dispatch],
                views: images.EyeIndependentLevelViews.AsSpan(source, count + 1)
            );
        }

        WriteLevelsSet(set: IrradianceSet, views: images.IrradianceLevelViews);
    }

    /// <summary>
    /// Writes binding b of the levels set <paramref name="set"/> with view b of <paramref name="views"/>, or with the last
    /// view for a binding past them.
    /// </summary>
    private void WriteLevelsSet(DescriptorSet set, ReadOnlySpan<ImageView> views)
    {
        for (int binding = 0; binding < PrefilterLevels.LevelsPerDispatch; binding++)
            layouts.WriteStorageImage(
                set: set,
                binding: (uint)binding,
                view: views[Math.Min(binding, views.Length - 1)]
            );
    }

    public void Dispose()
    {
        images?.Dispose();
        foreach (ImageView view in farFaceViews)
            if (view.Handle != 0)
                device.Vk.DestroyImageView(device.Device, view, null);
        FarLight?.Dispose();
        foreach (GpuBuffer? readback in readbacks)
            readback?.Dispose();
        FaceDepth?.Dispose();
        FaceSurface?.Dispose();
    }

    /// <summary>
    /// The cube arrays of <see cref="Capacity"/> maps and their views, which a growth makes anew as one. Map i is layers 6i
    /// to 6i + 5 of each.
    /// </summary>
    private sealed class MapImages : IDisposable
    {
        private readonly VulkanDevice device;

        /// <summary>Makes the cube arrays and their views, and releases what it made when one of them fails.</summary>
        public MapImages(
            VulkanDevice device,
            DeviceAllocator allocator,
            SceneEnvironmentMap setting,
            int levels,
            int maps
        )
        {
            this.device = device;
            Capacity = maps;
            var extent = new Extent2D((uint)setting.FaceSize, (uint)setting.FaceSize);
            uint layers = (uint)(CubeFaces.Count * maps);
            int radianceLevels = PrefilterLevels.RadianceLevels(setting.FaceSize);

            FaceViews = new ImageView[layers];
            EyeIndependentFaceViews = new ImageView[layers];
            LevelViews = new ImageView[levels];
            RadianceLevelViews = new ImageView[radianceLevels];
            EyeIndependentLevelViews = new ImageView[radianceLevels];
            IrradianceLevelViews = new ImageView[IrradianceCube.Levels];
            try
            {
                Radiance = CreateDrawn(
                    device: device,
                    allocator: allocator,
                    extent: extent,
                    format: RadianceFormat,
                    layers: layers,
                    name: "environment radiance"
                );
                EyeIndependentLight = CreateDrawn(
                    device: device,
                    allocator: allocator,
                    extent: extent,
                    format: RadianceFormat,
                    layers: layers,
                    name: "environment eye-independent light"
                );
                Specular = WrittenCubes(
                    device: device,
                    allocator: allocator,
                    extent: extent,
                    levels: levels,
                    layers: layers,
                    name: "environment specular"
                );
                Irradiance = WrittenCubes(
                    device: device,
                    allocator: allocator,
                    extent: new(IrradianceCube.FaceSize, IrradianceCube.FaceSize),
                    levels: IrradianceCube.Levels,
                    layers: layers,
                    name: "environment irradiance"
                );
                IrradianceContributions = GpuBuffer.Create(
                    device: device,
                    allocator: allocator,
                    size: IrradianceCube.ContributionBytes(maps),
                    usage: BufferUsageFlags.StorageBufferBit,
                    memoryUsage: MemoryUsage.GpuOnly,
                    name: "environment irradiance contributions"
                );
                SpecularTargets = GpuBuffer.Create(
                    device: device,
                    allocator: allocator,
                    size: PrefilterLevels.TargetBytes(maps: maps, faceSize: setting.FaceSize),
                    usage: BufferUsageFlags.StorageBufferBit,
                    memoryUsage: MemoryUsage.GpuOnly,
                    name: "environment specular targets"
                );
                CreateViews();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        /// <summary>Fills the arrays of views with the views of the images.</summary>
        private void CreateViews()
        {
            for (int layer = 0; layer < FaceViews.Length; layer++)
            {
                FaceViews[layer] = Radiance.CreateLayerView((uint)layer);
                EyeIndependentFaceViews[layer] = EyeIndependentLight.CreateLayerView((uint)layer);
            }

            CreateLevelViews(Specular, LevelViews);
            CreateLevelViews(Radiance, RadianceLevelViews);
            CreateLevelViews(EyeIndependentLight, EyeIndependentLevelViews);
            CreateLevelViews(Irradiance, IrradianceLevelViews);
        }

        /// <summary>
        /// A cube array that the face pass draws at level 0 and the downsample writes level by level, with the full mip
        /// chain of its face size: a color attachment, sampled, storage for its mips, and a transfer source for the test
        /// hook that reads a level back.
        /// </summary>
        private static GpuImage CreateDrawn(
            VulkanDevice device,
            DeviceAllocator allocator,
            Extent2D extent,
            Format format,
            uint layers,
            string name
        ) =>
            GpuImage.Create(
                device: device,
                allocator: allocator,
                extent: extent,
                format: format,
                usage: ImageUsageFlags.ColorAttachmentBit
                    | ImageUsageFlags.SampledBit
                    | ImageUsageFlags.StorageBit
                    | ImageUsageFlags.TransferSrcBit,
                mipLevels: (uint)PrefilterLevels.RadianceLevels((int)extent.Width),
                name: name,
                arrayLayers: layers,
                cubeArray: true
            );

        /// <summary>
        /// A cube array that compute shaders write level by level and the readers sample: storage and sampled, and a
        /// transfer source for the test hook that reads a level back and for the irradiance's readback.
        /// </summary>
        private static GpuImage WrittenCubes(
            VulkanDevice device,
            DeviceAllocator allocator,
            Extent2D extent,
            int levels,
            uint layers,
            string name
        ) =>
            GpuImage.Create(
                device: device,
                allocator: allocator,
                extent: extent,
                format: RadianceFormat,
                usage: ImageUsageFlags.StorageBit | ImageUsageFlags.SampledBit | ImageUsageFlags.TransferSrcBit,
                mipLevels: (uint)levels,
                name: name,
                arrayLayers: layers,
                cubeArray: true
            );

        /// <summary>Fills <paramref name="views"/> with a view of each level of <paramref name="image"/>, from 0.</summary>
        private static void CreateLevelViews(GpuImage image, ImageView[] views)
        {
            for (int level = 0; level < views.Length; level++)
                views[level] = image.CreateLevelView((uint)level);
        }

        /// <summary>The maps that the cube arrays hold.</summary>
        public int Capacity { get; }

        public GpuImage Radiance { get; }
        public GpuImage EyeIndependentLight { get; }
        public GpuImage Specular { get; }
        public GpuImage Irradiance { get; }
        public GpuBuffer IrradianceContributions { get; }
        public GpuBuffer SpecularTargets { get; }

        /// <summary>The 2D view of level 0 of each layer of <see cref="Radiance"/>, in layer order.</summary>
        public ImageView[] FaceViews { get; }

        /// <summary>The 2D view of level 0 of each layer of <see cref="EyeIndependentLight"/>, in layer order.</summary>
        public ImageView[] EyeIndependentFaceViews { get; }

        /// <summary>The view of each level of <see cref="Specular"/>, every layer.</summary>
        public ImageView[] LevelViews { get; }

        /// <summary>The view of each level of <see cref="Radiance"/>, every layer.</summary>
        public ImageView[] RadianceLevelViews { get; }

        /// <summary>The view of each level of <see cref="EyeIndependentLight"/>, every layer.</summary>
        public ImageView[] EyeIndependentLevelViews { get; }

        /// <summary>The view of each level of <see cref="Irradiance"/>, every layer.</summary>
        public ImageView[] IrradianceLevelViews { get; }

        public void Dispose()
        {
            DestroyViews(LevelViews);
            DestroyViews(RadianceLevelViews);
            DestroyViews(EyeIndependentLevelViews);
            DestroyViews(IrradianceLevelViews);
            DestroyViews(FaceViews);
            DestroyViews(EyeIndependentFaceViews);
            SpecularTargets?.Dispose();
            IrradianceContributions?.Dispose();
            Irradiance?.Dispose();
            Specular?.Dispose();
            EyeIndependentLight?.Dispose();
            Radiance?.Dispose();
        }

        /// <summary>Destroys the views that were made. A view that was not made is a null handle.</summary>
        private void DestroyViews(ImageView[] views)
        {
            foreach (ImageView view in views)
                if (view.Handle != 0)
                    device.Vk.DestroyImageView(device.Device, view, null);
            Array.Clear(views);
        }
    }
}

/// <summary>
/// One cube array of the environment maps that the face pass draws as a color attachment and the downsample levels
/// (ARCHITECTURE.md, "The environment map"): its image, the views and sets that the two passes bind,
/// and the use of its readers.
/// </summary>
internal sealed class DrawnCube(GpuImage image, ImageUse readers, ImageView[] faceViews, DescriptorSet[] downsampleSets)
{
    /// <summary>The cube array, with the radiance maps' face size and levels, one cube per map.</summary>
    public GpuImage Image => image;

    /// <summary>
    /// The use of the image's readers, from the end of a frame's prefilter until the next frame's face pass discards a
    /// face: the state that both passes leave the image in (<see cref="ReturnToReaders"/>), and the use whose stages each
    /// discard waits for.
    /// </summary>
    public ImageUse Readers => readers;

    /// <summary>The 2D view of level 0 of layer <paramref name="layer"/>: the face pass's color attachment for that face.</summary>
    public ImageView FaceView(int layer) => faceViews[layer];

    /// <summary>
    /// The levels set of downsample dispatch <paramref name="dispatch"/>, every layer, written again at each growth: binding
    /// 0 holds the level that it reads, and binding b ≥ 1 level source + b of <see cref="PrefilterLevels.LevelsOfDownsample"/>.
    /// A binding past the dispatch's last level holds that last level again, a valid view that the dispatch never writes.
    /// </summary>
    public DescriptorSet DownsampleSet(int dispatch) => downsampleSets[dispatch];

    /// <summary>
    /// Records that every layer of the image is in the layout of <see cref="Readers"/>, last used by at most its stages and
    /// accesses, which the next barrier of the image waits for.
    /// </summary>
    public void ReturnToReaders() => image.State = ResourceUses.Describe(readers);
}
