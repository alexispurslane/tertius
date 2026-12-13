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
    private static readonly bool ForceRefresh = System.Environment.GetEnvironmentVariable("TERTIUS_FORCE_REFRESH") == "1";
    private static readonly string? DumpPath = System.Environment.GetEnvironmentVariable("TERTIUS_DUMP_IRRADIANCE");
    public const Format FaceDepthFormat = Format.D32Sfloat;

    /// <summary>The last level of one map's irradiance cube: <see cref="Irradiance.Texels"/> RGBA16F texels.</summary>
    private const ulong MapReadbackBytes = Rendering.Irradiance.Texels * 4 * sizeof(ushort);

    /// <summary>Each readback buffer: room for every map that the renderer serves (decision 22).</summary>
    private const ulong ReadbackBytes = EnvironmentChain.MaxMaps * MapReadbackBytes;

    private readonly VulkanDevice device;
    private readonly DeviceAllocator allocator;
    private readonly DescriptorLayouts layouts;
    private readonly GpuBuffer[] readbacks;
    private readonly GpuBuffer[] sourceReadbacks; // research #99
    private readonly int[] sourceMap; // research #99: the map whose source each slot copied, or -1
    private const int SourceSize = 32;
    private const ulong SourceBytes = 6UL * SourceSize * SourceSize * 4 * sizeof(ushort);

    /// <summary>The renderer's releases, which keep the images that a growth replaced until no frame reads them.</summary>
    private readonly DeferredReleases releases;

    /// <summary>The served maps of each slot's last submitted frame, whose cubes' last level its readback buffer holds.</summary>
    private readonly int[] readbackMaps;

    private readonly IrradianceReading?[] readings = new IrradianceReading?[EnvironmentChain.MaxMaps];
    private readonly long[] drawnFor = new long[EnvironmentChain.MaxMaps];
    private readonly FaceMask[] facesOfMaps = new FaceMask[EnvironmentChain.MaxMaps];
    private readonly uint[] blendDrawsOfMaps = new uint[EnvironmentChain.MaxMaps];

    /// <summary>
    /// For each served map of the last <see cref="FacesFor"/>, the map of <see cref="CopySource"/> whose content it takes,
    /// or −1 for a map that draws every face.
    /// </summary>
    private readonly int[] sourcesOfMaps = new int[EnvironmentChain.MaxMaps];

    private int servedLength;
    private int drawnForLength;
    private MapImages images;

    /// <summary>
    /// The images that the last growth replaced, which hold the maps of <see cref="DrawnFor"/>, while no submitted frame
    /// has copied them into <see cref="images"/>; null otherwise.
    /// </summary>
    private MapImages? source;

    /// <exception cref="NotSupportedException">
    /// The device cannot draw or sample <see cref="FaceSurface.ImageFormat"/>.
    /// </exception>
    public EnvironmentMap(
        VulkanDevice device,
        DeviceAllocator allocator,
        DescriptorLayouts layouts,
        SceneEnvironmentMap setting,
        int framesInFlight,
        DeferredReleases releases
    )
    {
        this.releases = releases;
        this.device = device;
        this.allocator = allocator;
        this.layouts = layouts;
        Setting = setting;
        Levels = PrefilterLevels.Count(setting.FaceSize);
        readbacks = new GpuBuffer[framesInFlight];
        readbackMaps = new int[framesInFlight];
        sourceReadbacks = new GpuBuffer[framesInFlight];
        sourceMap = new int[framesInFlight];
        System.Array.Fill(sourceMap, -1);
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
            for (int slot = 0; slot < sourceReadbacks.Length; slot++)
                sourceReadbacks[slot] = GpuBuffer.Create(device: device, allocator: allocator, size: SourceBytes, usage: BufferUsageFlags.TransferDstBit, memoryUsage: MemoryUsage.Readback, name: $"frame {slot} research source readback");
            images = new MapImages(
                device: device,
                allocator: allocator,
                layouts: layouts,
                setting: setting,
                levels: Levels,
                maps: 1
            );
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

    /// <summary>
    /// The maps that the images hold: 1 at first, then <see cref="EnvironmentChain.CapacityFor"/> the most served maps of
    /// any frame. It never shrinks.
    /// </summary>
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

    /// <summary>The depth target of a face: D32, reversed, cleared for each depth range. The faces draw one after another.</summary>
    public GpuImage FaceDepth { get; }

    /// <summary>The surface record of a face, which its light pass lights each texel from. The faces draw one after another.</summary>
    public FaceSurface FaceSurface { get; }

    /// <summary>
    /// Set 0 of the prefilter layout: the radiance map, which the specular prefilter reads, the irradiance contributions,
    /// the eye-independent light cubes, which the irradiance pass reads, and the targets of the eased specular levels.
    /// </summary>
    public DescriptorSet PrefilterSet => images.PrefilterSet;

    /// <summary>
    /// The served chain, frame ids root first, that the stored faces were drawn for: the chain of the last submitted frame.
    /// Empty before the first submitted frame. A growth keeps it, because the frame that grows the images copies the kept
    /// maps out of the old ones.
    /// </summary>
    public ReadOnlySpan<long> DrawnFor => drawnFor.AsSpan(0, drawnForLength);

    /// <summary>
    /// The levels set of dispatch <paramref name="dispatch"/> of the specular maps, every layer, written again at each
    /// growth: binding b holds level first + b of <see cref="PrefilterLevels.LevelsOfDispatch"/>, and a binding past the
    /// dispatch's last level holds that last level again, a valid view that the dispatch never writes.
    /// </summary>
    public DescriptorSet SpecularDispatchSet(int dispatch) => images.SpecularDispatchSets[dispatch];

    /// <summary>
    /// The levels set of the irradiance cubes, every layer, written again at each growth: binding b holds level b. The
    /// convolution writes binding 0, and the downsample reads binding 0 and writes the others.
    /// </summary>
    public DescriptorSet IrradianceSet => images.IrradianceSet;

    /// <summary>
    /// The cube arrays that the face pass draws and the downsample levels, in the order of the face shaders' color outputs:
    /// the radiance maps, then the eye-independent light cubes. Made anew at each growth.
    /// </summary>
    public ReadOnlySpan<DrawnCube> DrawnCubes => images.DrawnCubes;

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
    /// <param name="carriesTheCamera">
    /// Whether the draw continues the last drawn frame's axes (<see cref="FrameHistory.PendingFrame.KeepsTheLastAxes"/>),
    /// so that the camera's map can take the last camera's map.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">The served chain has no frame or more than the renderer serves.</exception>
    public ReadOnlyMemory<FaceMask> FacesFor(
        long frame,
        ReadOnlySpan<long> served,
        bool everyFace,
        bool carriesTheCamera
    )
    {
        ArgumentOutOfRangeException.ThrowIfZero(served.Length, nameof(served));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(served.Length, EnvironmentChain.MaxMaps, nameof(served));
        if (served.Length > Capacity)
            Grow(maps: served.Length, frame: frame);
        everyFace |= ForceRefresh; // research #99: the settled control
        Span<FaceMask> faces = facesOfMaps.AsSpan(0, served.Length);
        EnvironmentFaces.InTurn(frame, Setting.FacesPerFrame, faces);
        uint turn = (uint)EnvironmentFaces.TurnDraws(maps: served.Length, facesPerFrame: Setting.FacesPerFrame);
        for (int map = 0; map < faces.Length; map++)
        {
            int from = EnvironmentFaces.SourceOf(
                drawnFor: DrawnFor,
                served: served,
                map: map,
                everyFace: everyFace,
                carriesTheCamera: carriesTheCamera
            );
            bool refreshes = from < 0;
            sourcesOfMaps[map] = from;
            if (refreshes)
                faces[map] = FaceMask.All;
            blendDrawsOfMaps[map] = refreshes ? 1 : turn;
        }
        servedLength = served.Length;
        return facesOfMaps.AsMemory(0, served.Length);
    }

    /// <summary>
    /// The draws over which the faces of map <paramref name="map"/> that the last <see cref="FacesFor"/> chose move its
    /// published light to their capture, the current draw included (face_ease.glsl): the map's diffuse light and its eased
    /// specular levels. An ordinary capture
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
    public void Drew(ReadOnlySpan<long> served, int slot, long frame)
    {
        served.CopyTo(drawnFor);
        drawnForLength = served.Length;
        readbackMaps[slot] = served.Length;
        images.Fresh = false;
        // The frame's copy out of the old images will run, so they retire after it.
        if (source is not null)
            releases.Retire(source, frame);
        source = null;
    }

    /// <summary>The images that hold the maps of <see cref="DrawnFor"/>: the old ones while a growth's copy is pending.</summary>
    private MapImages CopySource => source ?? images;

    /// <summary>The maps that <see cref="RecordMoves"/> copied so far. A test hook.</summary>
    internal int MovesRecorded { get; private set; }

    /// <summary>
    /// Records, before the frame's face pass, the copy of every map that the last <see cref="FacesFor"/> keeps from
    /// another place: from the old images after a growth, every kept map, and in the same images, every map that a
    /// hand-off moved. Each copy takes the map's layers at every level of the four cube arrays, and its end draws and
    /// records in both buffers, so the map carries on its faces, its filters and the moves of its eased light as if
    /// nothing moved. Each image ends in the state that it had before.
    /// </summary>
    public void RecordMoves(CommandBuffer commandBuffer, BarrierBatch barriers)
    {
        // A view spans every layer, the spare maps' of a capacity past the chain included, so every layer of new images
        // starts in the state in which the passes leave it. The flush keeps that transition in a barrier command of its own,
        // because Vulkan does not order two transitions of one image inside one command, and the copies transition again.
        if (images.Fresh)
        {
            images.ToRest(barriers);
            barriers.Flush(device.Vk, commandBuffer);
        }
        MapImages from = CopySource;
        bool inPlace = from == images;
        Span<MapMove> moves = stackalloc MapMove[servedLength];
        int count = EnvironmentChain.OrderMoves(
            sources: sourcesOfMaps.AsSpan(0, servedLength),
            inPlace: inPlace,
            moves: moves
        );
        if (count == 0)
        {
            barriers.Flush(device.Vk, commandBuffer);
            return;
        }

        ReadOnlySpan<(GpuImage From, GpuImage To)> pairs =
        [
            (from.Radiance, images.Radiance),
            (from.EyeIndependentLight, images.EyeIndependentLight),
            (from.Specular, images.Specular),
            (from.Irradiance, images.Irradiance),
        ];
        Span<ResourceState> before = stackalloc ResourceState[2 * pairs.Length];
        for (int pair = 0; pair < pairs.Length; pair++)
        {
            ResourceState kept = pairs[pair].From.State;
            before[2 * pair] = kept;
            // A grown image holds nothing yet, so it ends in the state of the image that it replaces.
            before[2 * pair + 1] = pairs[pair].To.State.Layout == ImageLayout.Undefined ? kept : pairs[pair].To.State;
        }

        for (int index = 0; index < count; index++)
        {
            MapMove move = moves[index];
            // Before the first move this prepares the copies. Between two moves in one image it makes the next move wait
            // for the last, so that no move writes a map before an earlier move has read it.
            if (index == 0 || inPlace)
            {
                PrepareCopies(barriers: barriers, from: from, pairs: pairs);
                barriers.Flush(device.Vk, commandBuffer);
            }
            foreach ((GpuImage source, GpuImage target) in pairs)
                CopyMap(commandBuffer: commandBuffer, from: source, to: target, move: move);
            CopyMapBytes(
                commandBuffer: commandBuffer,
                from: from.IrradianceContributions,
                to: images.IrradianceContributions,
                header: IrradianceCube.ContributionHeaderBytes,
                mapBytes: IrradianceCube.ContributionBytes(1) - IrradianceCube.ContributionHeaderBytes,
                move: move
            );
            ulong targetsHeader = CubeFaces.Count * EnvironmentChain.MaxMaps * sizeof(uint);
            CopyMapBytes(
                commandBuffer: commandBuffer,
                from: from.SpecularTargets,
                to: images.SpecularTargets,
                header: targetsHeader,
                mapBytes: PrefilterLevels.TargetBytes(maps: 1, faceSize: Setting.FaceSize) - targetsHeader,
                move: move
            );
            MovesRecorded++;
        }

        for (int pair = 0; pair < pairs.Length; pair++)
        {
            Restore(barriers: barriers, image: pairs[pair].From, state: before[2 * pair]);
            if (!inPlace)
                Restore(barriers: barriers, image: pairs[pair].To, state: before[2 * pair + 1]);
        }
        barriers.Flush(device.Vk, commandBuffer);
    }

    /// <summary>Puts the images and buffers of both ends of the copies in the copies' state.</summary>
    private void PrepareCopies(BarrierBatch barriers, MapImages from, ReadOnlySpan<(GpuImage From, GpuImage To)> pairs)
    {
        foreach ((GpuImage source, GpuImage target) in pairs)
        {
            barriers.Image(source, ImageUse.TransferGeneral);
            if (target != source)
                barriers.Image(target, ImageUse.TransferGeneral);
        }
        barriers.Buffer(from.IrradianceContributions, BufferUse.TransferReadWrite);
        barriers.Buffer(from.SpecularTargets, BufferUse.TransferReadWrite);
        if (from != images)
        {
            barriers.Buffer(images.IrradianceContributions, BufferUse.TransferReadWrite);
            barriers.Buffer(images.SpecularTargets, BufferUse.TransferReadWrite);
        }
    }

    /// <summary>Copies the six layers of the move's map at every level of <paramref name="from"/> into <paramref name="to"/>.</summary>
    private void CopyMap(CommandBuffer commandBuffer, GpuImage from, GpuImage to, MapMove move)
    {
        Span<ImageCopy> regions = stackalloc ImageCopy[(int)from.MipLevels];
        for (uint level = 0; level < from.MipLevels; level++)
            regions[(int)level] = new()
            {
                SrcSubresource = new(
                    aspectMask: ImageAspectFlags.ColorBit,
                    mipLevel: level,
                    baseArrayLayer: (uint)(CubeFaces.Count * move.From),
                    layerCount: CubeFaces.Count
                ),
                DstSubresource = new(
                    aspectMask: ImageAspectFlags.ColorBit,
                    mipLevel: level,
                    baseArrayLayer: (uint)(CubeFaces.Count * move.To),
                    layerCount: CubeFaces.Count
                ),
                Extent = new(
                    Math.Max(1, from.Extent.Width >> (int)level),
                    Math.Max(1, from.Extent.Height >> (int)level),
                    1
                ),
            };
        fixed (ImageCopy* first = regions)
            device.Vk.CmdCopyImage(
                commandBuffer: commandBuffer,
                srcImage: from.Handle,
                srcImageLayout: ImageLayout.General,
                dstImage: to.Handle,
                dstImageLayout: ImageLayout.General,
                regionCount: (uint)regions.Length,
                pRegions: first
            );
    }

    /// <summary>
    /// Copies the move's map of a buffer whose <paramref name="header"/> holds one uint per layer of every map and whose
    /// maps follow it, <paramref name="mapBytes"/> each.
    /// </summary>
    private void CopyMapBytes(
        CommandBuffer commandBuffer,
        GpuBuffer from,
        GpuBuffer to,
        ulong header,
        ulong mapBytes,
        MapMove move
    )
    {
        const ulong layerBytes = CubeFaces.Count * sizeof(uint);
        Span<BufferCopy> regions =
        [
            new(srcOffset: (ulong)move.From * layerBytes, dstOffset: (ulong)move.To * layerBytes, size: layerBytes),
            new(
                srcOffset: header + (ulong)move.From * mapBytes,
                dstOffset: header + (ulong)move.To * mapBytes,
                size: mapBytes
            ),
        ];
        fixed (BufferCopy* first = regions)
            device.Vk.CmdCopyBuffer(
                commandBuffer: commandBuffer,
                srcBuffer: from.Handle,
                dstBuffer: to.Handle,
                regionCount: (uint)regions.Length,
                pRegions: first
            );
    }

    /// <summary>
    /// Returns every level and layer of <paramref name="image"/> from the copies to <paramref name="state"/>. An image that
    /// no frame used stays in the copies' state, which its next use leaves by its own barrier.
    /// </summary>
    private static void Restore(BarrierBatch barriers, GpuImage image, ResourceState state)
    {
        if (state.Layout == ImageLayout.Undefined)
            return;
        barriers.ImageLevels(
            image: image,
            baseMip: 0,
            mipCount: image.MipLevels,
            oldLayout: ImageLayout.General,
            newLayout: state.Layout,
            srcStages: PipelineStageFlags2.AllTransferBit,
            srcAccess: AccessFlags2.TransferWriteBit,
            dstStages: state.Stages,
            dstAccess: state.Access
        );
        image.State = state;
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

    // Research #99: copies the six faces of map <paramref name="map"/>'s eye-independent light at the irradiance's source level.
    public void RecordSourceCopy(CommandBuffer commandBuffer, BarrierBatch barriers, int slot, int map)
    {
        if (DumpPath is null || map < 0)
            return;
        GpuImage cube = EyeIndependentLight;
        GpuBuffer readback = sourceReadbacks[slot];
        ResourceState before = cube.State;
        uint level = (uint)IrradianceCube.SourceLevel(Setting.FaceSize);
        barriers.ImageLevels(
            image: cube,
            baseMip: level,
            mipCount: 1,
            oldLayout: before.Layout,
            newLayout: ImageLayout.TransferSrcOptimal,
            srcStages: before.Stages | PipelineStageFlags2.AllCommandsBit,
            srcAccess: AccessFlags2.MemoryWriteBit,
            dstStages: PipelineStageFlags2.AllTransferBit,
            dstAccess: AccessFlags2.TransferReadBit
        );
        barriers.Buffer(readback, BufferUse.TransferDestination);
        barriers.Flush(device.Vk, commandBuffer);
        var region = new BufferImageCopy
        {
            ImageSubresource = new(
                aspectMask: ImageAspectFlags.ColorBit,
                mipLevel: level,
                baseArrayLayer: (uint)(CubeFaces.Count * map),
                layerCount: (uint)CubeFaces.Count
            ),
            ImageExtent = new(SourceSize, SourceSize, 1),
        };
        device.Vk.CmdCopyImageToBuffer(
            commandBuffer: commandBuffer,
            srcImage: cube.Handle,
            srcImageLayout: ImageLayout.TransferSrcOptimal,
            dstBuffer: readback.Handle,
            regionCount: 1,
            pRegions: &region
        );
        barriers.Buffer(readback, BufferUse.HostRead);
        barriers.ImageLevels(
            image: cube,
            baseMip: level,
            mipCount: 1,
            oldLayout: ImageLayout.TransferSrcOptimal,
            newLayout: before.Layout,
            srcStages: PipelineStageFlags2.AllTransferBit,
            srcAccess: AccessFlags2.None,
            dstStages: before.Stages | PipelineStageFlags2.AllCommandsBit,
            dstAccess: before.Access
        );
        barriers.Flush(device.Vk, commandBuffer);
        cube.State = before;
        sourceMap[slot] = map;
    }

    /// <summary>Reads the irradiance of the last frame of <paramref name="slot"/>, <paramref name="frame"/>.</summary>
    public void Collect(int slot, long frame)
    {
        if (DumpPath is not null && frame >= 0 && sourceMap[slot] >= 0)
        {
            ReadOnlySpan<byte> bytes = sourceReadbacks[slot].AsSpan<byte>((int)SourceBytes);
            using var file = new System.IO.FileStream(DumpPath + ".source", System.IO.FileMode.Append);
            Span<byte> header = stackalloc byte[16];
            System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(header, frame);
            System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(header[8..], sourceMap[slot]);
            file.Write(header);
            file.Write(bytes);
            sourceMap[slot] = -1;
        }
        if (frame < 0)
            return;
        ReadOnlySpan<Half> texels = readbacks[slot]
            .AsSpan<Half>(EnvironmentChain.MaxMaps * Rendering.Irradiance.Halves);
        if (DumpPath is not null)
        {
            var line = new System.Text.StringBuilder();
            for (int map = 0; map < readbackMaps[slot]; map++)
            {
                line.Append(frame).Append(' ').Append(map).Append(' ').Append(readbackMaps[slot]);
                for (int face = 0; face < 6; face++)
                    for (int c = 0; c < 3; c++)
                    {
                        float sum = 0f;
                        for (int t = 0; t < 4; t++)
                            sum += (float)texels[map * Rendering.Irradiance.Halves + (face * 4 + t) * 4 + c];
                        line.Append(' ').Append((sum / 4f).ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                    }
                line.Append('\n');
            }
            System.IO.File.AppendAllText(DumpPath, line.ToString());
        }
        for (int map = 0; map < readbackMaps[slot]; map++)
            readings[map] = new(
                Frame: frame,
                Irradiance: Rendering.Irradiance.Of(
                    texels.Slice(map * Rendering.Irradiance.Halves, Rendering.Irradiance.Halves)
                )
            );
    }

    /// <summary>
    /// Makes the images hold <see cref="EnvironmentChain.CapacityFor"/> <paramref name="maps"/> maps (decision 23,
    /// #240): makes the cube arrays, their views and their own sets anew, and keeps the old images as
    /// <see cref="source"/>, from which <see cref="RecordMoves"/> copies the maps that the frame keeps. It waits for no
    /// device: a frame in flight reads the old images through the old sets, which nothing rewrites, and
    /// <see cref="Drew"/> retires the old images after the frame that copies them. A growth before that frame keeps the
    /// first source and retires the images that no submitted frame copied into. A growth that throws leaves the images
    /// whole. Each frame slot rewrites its bindings of the specular maps and the irradiance cubes by
    /// <see cref="ImagesVersion"/>.
    /// </summary>
    private void Grow(int maps, long frame)
    {
        var grown = new MapImages(
            device: device,
            allocator: allocator,
            layouts: layouts,
            setting: Setting,
            levels: Levels,
            maps: EnvironmentChain.CapacityFor(maps)
        );
        if (source is null)
            source = images;
        else
            releases.Retire(images, frame);
        images = grown;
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

    public void Dispose()
    {
        images?.Dispose();
        source?.Dispose();
        foreach (GpuBuffer? readback in readbacks)
            readback?.Dispose();
        if (sourceReadbacks is not null)
            foreach (GpuBuffer? readback in sourceReadbacks)
                readback?.Dispose();
        FaceDepth?.Dispose();
        FaceSurface?.Dispose();
    }

    /// <summary>
    /// The cube arrays of <see cref="Capacity"/> maps, their views and the sets that point at them, which a growth makes
    /// anew as one. Map i is layers 6i to 6i + 5 of each image. Each generation of the images has its own sets, so a
    /// growth rewrites no set that a frame in flight reads. The pool holds the sets of
    /// <see cref="EnvironmentChain.Capacities"/> generations, one for each capacity, and frees them when the descriptor
    /// layouts are disposed.
    /// </summary>
    private sealed class MapImages : IDisposable
    {
        private readonly VulkanDevice device;
        private readonly DescriptorLayouts layouts;

        /// <summary>
        /// Makes the cube arrays and their views, then takes and writes the sets. It releases the images and views that it
        /// made when one of them fails.
        /// </summary>
        public MapImages(
            VulkanDevice device,
            DeviceAllocator allocator,
            DescriptorLayouts layouts,
            SceneEnvironmentMap setting,
            int levels,
            int maps
        )
        {
            this.device = device;
            this.layouts = layouts;
            Levels = levels;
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
                    usage: BufferUsageFlags.StorageBufferBit
                        | BufferUsageFlags.TransferSrcBit
                        | BufferUsageFlags.TransferDstBit,
                    memoryUsage: MemoryUsage.GpuOnly,
                    name: "environment irradiance contributions"
                );
                SpecularTargets = GpuBuffer.Create(
                    device: device,
                    allocator: allocator,
                    size: PrefilterLevels.TargetBytes(maps: maps, faceSize: setting.FaceSize),
                    usage: BufferUsageFlags.StorageBufferBit
                        | BufferUsageFlags.TransferSrcBit
                        | BufferUsageFlags.TransferDstBit,
                    memoryUsage: MemoryUsage.GpuOnly,
                    name: "environment specular targets"
                );
                CreateViews();
                // After the images, so a growth that fails for memory takes no set from the pool.
                PrefilterSet = layouts.AllocateEnvironmentPrefilterSet();
                SpecularDispatchSets = AllocateLevelsSets(PrefilterLevels.Dispatches(levels));
                DownsampleSets = AllocateLevelsSets(PrefilterLevels.DownsampleDispatches(radianceLevels));
                EyeIndependentDownsampleSets = AllocateLevelsSets(DownsampleSets.Length);
                IrradianceSet = layouts.AllocateEnvironmentLevelsSet();
                WriteImageSets();
                // The prefilter is the only reader of both: the specular prefilter of the radiance maps, and the
                // irradiance pass of the eye-independent light cubes.
                DrawnCubes =
                [
                    new(
                        image: Radiance,
                        readers: ImageUse.SampledCompute,
                        faceViews: FaceViews,
                        downsampleSets: DownsampleSets
                    ),
                    new(
                        image: EyeIndependentLight,
                        readers: ImageUse.SampledCompute,
                        faceViews: EyeIndependentFaceViews,
                        downsampleSets: EyeIndependentDownsampleSets
                    ),
                ];
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        /// <summary><paramref name="count"/> levels sets from the pool.</summary>
        private DescriptorSet[] AllocateLevelsSets(int count)
        {
            var sets = new DescriptorSet[count];
            for (int set = 0; set < count; set++)
                sets[set] = layouts.AllocateEnvironmentLevelsSet();
            return sets;
        }

        /// <summary>
        /// Points the sets at the images: the radiance maps, the eye-independent light cubes and both buffers in the
        /// prefilter set, the level views of the radiance maps, the eye-independent light cubes and the specular maps in
        /// the levels sets of their dispatches, and those of the irradiance cubes in theirs.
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
            layouts.WriteBuffer(
                set: PrefilterSet,
                binding: 4,
                type: DescriptorType.StorageBuffer,
                buffer: SpecularTargets
            );
            for (int dispatch = 0; dispatch < SpecularDispatchSets.Length; dispatch++)
            {
                (int first, int count) = PrefilterLevels.LevelsOfDispatch(dispatch: dispatch, levels: Levels);
                WriteLevelsSet(set: SpecularDispatchSets[dispatch], views: LevelViews.AsSpan(first, count));
            }

            int radianceLevels = RadianceLevelViews.Length;
            for (int dispatch = 0; dispatch < DownsampleSets.Length; dispatch++)
            {
                (int first, int count) = PrefilterLevels.LevelsOfDownsample(dispatch: dispatch, levels: radianceLevels);
                WriteLevelsSet(set: DownsampleSets[dispatch], views: RadianceLevelViews.AsSpan(first, count + 1));
                WriteLevelsSet(
                    set: EyeIndependentDownsampleSets[dispatch],
                    views: EyeIndependentLevelViews.AsSpan(first, count + 1)
                );
            }

            WriteLevelsSet(set: IrradianceSet, views: IrradianceLevelViews);
        }

        /// <summary>
        /// Writes binding b of the levels set <paramref name="set"/> with view b of <paramref name="views"/>, or with the
        /// last view for a binding past them.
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
                    | ImageUsageFlags.TransferSrcBit
                    | ImageUsageFlags.TransferDstBit,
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
                usage: ImageUsageFlags.StorageBit
                    | ImageUsageFlags.SampledBit
                    | ImageUsageFlags.TransferSrcBit
                    | ImageUsageFlags.TransferDstBit,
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

        /// <summary>L, the levels of the specular maps.</summary>
        public int Levels { get; }

        /// <summary>Set 0 of the prefilter layout for these images.</summary>
        public DescriptorSet PrefilterSet { get; }

        /// <summary>The levels set of each dispatch of the specular maps.</summary>
        public DescriptorSet[] SpecularDispatchSets { get; } = [];

        /// <summary>The levels set of each downsample dispatch of the radiance maps.</summary>
        public DescriptorSet[] DownsampleSets { get; } = [];

        /// <summary>The levels set of each downsample dispatch of the eye-independent light cubes.</summary>
        public DescriptorSet[] EyeIndependentDownsampleSets { get; } = [];

        /// <summary>The levels set of the irradiance cubes.</summary>
        public DescriptorSet IrradianceSet { get; }

        /// <summary>The radiance maps and the eye-independent light cubes, as the face pass draws them.</summary>
        public DrawnCube[] DrawnCubes { get; } = [];

        /// <summary>
        /// Whether no submitted frame has used the images yet, so their layers may still be in no layout. Each frame until
        /// one is submitted moves them again (<see cref="ToRest"/>).
        /// </summary>
        public bool Fresh { get; set; } = true;

        /// <summary>
        /// Moves every layer and level of the four cube arrays, discarding their content, into the state that a frame's
        /// passes leave it in: the drawn cubes in their readers' use, the specular maps sampled by fragments, and the
        /// irradiance cubes by vertices and fragments after the readback.
        /// </summary>
        public void ToRest(BarrierBatch barriers)
        {
            foreach (DrawnCube cube in DrawnCubes)
                barriers.Image(cube.Image, cube.Readers, discard: true);
            barriers.Image(Specular, ImageUse.SampledFragment, discard: true);
            barriers.Image(Irradiance, ImageUse.SampledVertexFragment, discard: true);
        }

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
