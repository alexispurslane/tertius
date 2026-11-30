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

    /// <summary>The distance cubes: each texel's inverse distance from the eye, in km⁻¹, and its mips, one channel.</summary>
    Distance,
}

/// <summary>
/// RESEARCH (#74, research/issue-74-k, never for merge): the switches of the near map's diffuse capture.
/// TERTIUS_NEAR_DIFFUSE_K = K, 1 to 6, turns the diffuse capture on with K faces per draw; 0 or unset leaves main's map.
/// TERTIUS_NEAR_DIFFUSE_S = S, 32 or 64, its face size. TERTIUS_NEAR_FULL_K = K draws the near map's full capture K faces
/// per draw in its own turn instead, with no diffuse capture.
/// </summary>
internal static class NearCaptureResearch
{
    public static readonly int DiffuseK = Read("TERTIUS_NEAR_DIFFUSE_K", 0);
    public static readonly int DiffuseSize = Read("TERTIUS_NEAR_DIFFUSE_S", 32);
    public static readonly int FullK = Read("TERTIUS_NEAR_FULL_K", 0);

    /// <summary>TERTIUS_FORCE_REFRESH = 1: every draw refreshes every face of every map, the #73 lead's control with no lag.</summary>
    public static readonly bool ForceRefresh = Read("TERTIUS_FORCE_REFRESH", 0) == 1;

    /// <summary>TERTIUS_REFRESH_MAP = i: map i alone refreshes every face on every draw (a diagnostic of which map lags).</summary>
    public static readonly int RefreshMap = Read("TERTIUS_REFRESH_MAP", -1);

    /// <summary>TERTIUS_NEAR_SHARE = a/b: the near map draws one face on a of every b draws (see EnvironmentMap.ShareDraws).</summary>
    public static readonly int ShareA = ReadShare(0);

    /// <summary>The b of TERTIUS_NEAR_SHARE, 0 when the switch is off.</summary>
    public static readonly int ShareB = ReadShare(1);

    /// <summary>TERTIUS_FAR_EVERY = d: the far maps draw one slot on every d-th draw instead of the near map's other draws.</summary>
    public static readonly int FarEvery = Read("TERTIUS_FAR_EVERY", 0);

    private static int ReadShare(int part)
    {
        if (
            Environment.GetEnvironmentVariable("TERTIUS_NEAR_SHARE")?.Split('/') is not [string a, string b]
            || !int.TryParse(a, out int ia)
            || !int.TryParse(b, out int ib)
            || ia <= 0
            || ib < ia
        )
            return 0;
        return part == 0 ? ia : ib;
    }

    /// <summary>TERTIUS_DUMP_MAP = i: each capture saves map i's irradiance and radiance into TERTIUS_DUMP_DIR.</summary>
    public static readonly int DumpMap = Read("TERTIUS_DUMP_MAP", -1);

    /// <summary>TERTIUS_DUMP_DIR: the folder of the saved maps.</summary>
    public static readonly string DumpDir = Environment.GetEnvironmentVariable("TERTIUS_DUMP_DIR") ?? ".";

    private static readonly List<double> batchMilliseconds = [];

    static NearCaptureResearch() =>
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            if (batchMilliseconds.Count == 0)
                return;
            double[] sorted = [.. batchMilliseconds];
            Array.Sort(sorted);
            Console.WriteLine(
                $"CPU batch: median {sorted[sorted.Length / 2]:F3} ms, mean {sorted.Average():F3} ms over {sorted.Length} draws"
            );
        };

    /// <summary>Records the CPU time of one draw's batching, which the process prints at its exit.</summary>
    public static void RecordBatch(TimeSpan elapsed) => batchMilliseconds.Add(elapsed.TotalMilliseconds);

    private static int Read(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), out int value) ? value : fallback;
}

/// <summary>
/// The scene environment maps, one for each served frame of the camera's chain (https://github.com/alexispurslane/tertius/wiki/environment-map, "Images and
/// buffers", and https://github.com/alexispurslane/tertius/wiki/environment-maps-per-frame, "Images, buffers, growth and descriptors"): the radiance maps
/// and the distance cubes that the face pass draws (https://github.com/alexispurslane/tertius/wiki/environment-map-distances, "The distance store"), the
/// specular maps and the irradiance cubes that the prefilter derives from the radiance maps, one readback
/// buffer per frame slot for the cubes' last level, and the CPU state of which faces a frame draws. Map i, root first, is
/// cube i of each cube array, layers 6i to 6i + 5. One set of maps serves every frame in flight.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Each face of map i holds the frame that last drew it, in the axes of map i's frame, for the served chain of
/// <see cref="DrawnFor"/>.</item>
/// <item>Map i's mips are a pure function of its six faces' level 0, rebuilt in every frame that draws one of its faces.
/// A face's specular levels use its last draw. The irradiance cube combines the six contributions to every direction
/// (ARCHITECTURE.md, "The prefilter").</item>
/// <item>Each face's distance level 0 holds the same draw as its radiance level 0.</item>
/// <item>Map i's distance levels 1 and up are a pure function of its six faces' distance level 0.</item>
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

    /// <summary>
    /// The format of the distance cubes: one half float, which Vulkan requires as a filtered sampled image and a color
    /// attachment, and as a storage image under shaderStorageImageExtendedFormats.
    /// </summary>
    public const Format DistanceFormat = Format.R16Sfloat;

    /// <summary>
    /// Why a device whose optimal tiling of <see cref="DistanceFormat"/> offers <paramref name="features"/> cannot hold the
    /// distance cubes, or null when it can: the face pass draws level 0, the readers filter it, and the downsample writes
    /// the other levels as storage images.
    /// </summary>
    internal static string? DistanceFormatProblem(FormatFeatureFlags features)
    {
        const FormatFeatureFlags needed =
            FormatFeatureFlags.ColorAttachmentBit
            | FormatFeatureFlags.SampledImageBit
            | FormatFeatureFlags.SampledImageFilterLinearBit
            | FormatFeatureFlags.StorageImageBit;
        FormatFeatureFlags missing = needed & ~features;
        return missing == 0 ? null : $"{DistanceFormat} lacks {missing} in optimal tiling.";
    }

    /// <summary>The last level of one map's irradiance cube: <see cref="Irradiance.Texels"/> RGBA16F texels.</summary>
    private const ulong MapReadbackBytes = Rendering.Irradiance.Texels * 4 * sizeof(ushort);

    /// <summary>Each readback buffer: room for every map that the renderer serves (decision 22).</summary>
    private const ulong ReadbackBytes = EnvironmentChain.MaxMaps * MapReadbackBytes;

    private readonly VulkanDevice device;
    private readonly DeviceAllocator allocator;
    private readonly DescriptorLayouts layouts;
    private readonly DescriptorSet[] specularDispatchSets;
    private readonly DescriptorSet[] downsampleSets;
    private readonly DescriptorSet[] distanceDownsampleSets;
    private readonly GpuBuffer[] readbacks;

    /// <summary>The served maps of each slot's last submitted frame, whose cubes' last level its readback buffer holds.</summary>
    private readonly int[] readbackMaps;

    private readonly IrradianceReading?[] readings = new IrradianceReading?[EnvironmentChain.MaxMaps];
    private readonly long[] drawnFor = new long[EnvironmentChain.MaxMaps];
    private readonly FaceMask[] facesOfMaps = new FaceMask[EnvironmentChain.MaxMaps];
    private readonly uint[] blendDrawsOfMaps = new uint[EnvironmentChain.MaxMaps];
    private int drawnForLength;
    private FaceMask diffuseFaces;
    private MapImages images;
    private DrawnCube[] drawnCubes = [];

    /// <exception cref="NotSupportedException">
    /// The device cannot draw, filter or store <see cref="DistanceFormat"/>, or cannot draw or sample
    /// <see cref="FaceSurface.ImageFormat"/>.
    /// </exception>
    public EnvironmentMap(
        VulkanDevice device,
        DeviceAllocator allocator,
        DescriptorLayouts layouts,
        SceneEnvironmentMap setting,
        int framesInFlight
    )
    {
        if (DistanceFormatProblem(device.FormatProperties(DistanceFormat).OptimalTilingFeatures) is { } format)
            throw new NotSupportedException($"{format} ({device.DeviceName})");
        this.device = device;
        this.allocator = allocator;
        this.layouts = layouts;
        Setting = setting;
        Levels = PrefilterLevels.Count(setting.FaceSize);
        specularDispatchSets = new DescriptorSet[PrefilterLevels.Dispatches(Levels)];
        downsampleSets = new DescriptorSet[
            PrefilterLevels.DownsampleDispatches(PrefilterLevels.RadianceLevels(setting.FaceSize))
        ];
        distanceDownsampleSets = new DescriptorSet[downsampleSets.Length];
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
            images = new MapImages(device: device, allocator: allocator, setting: setting, levels: Levels, maps: 1);
            // The pool frees the sets when the descriptor layouts are disposed.
            PrefilterSet = layouts.AllocateEnvironmentPrefilterSet();
            for (int dispatch = 0; dispatch < specularDispatchSets.Length; dispatch++)
                specularDispatchSets[dispatch] = layouts.AllocateEnvironmentLevelsSet();
            for (int dispatch = 0; dispatch < downsampleSets.Length; dispatch++)
            {
                downsampleSets[dispatch] = layouts.AllocateEnvironmentLevelsSet();
                distanceDownsampleSets[dispatch] = layouts.AllocateEnvironmentLevelsSet();
            }

            IrradianceSet = layouts.AllocateEnvironmentLevelsSet();
            if (NearCaptureResearch.DiffuseK > 0)
                Diffuse = new DiffuseCapture(device: device, allocator: allocator, layouts: layouts, faceSize: NearCaptureResearch.DiffuseSize);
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

    /// <summary>RESEARCH (#74): the near map's diffuse capture, or null when it is off.</summary>
    public DiffuseCapture? Diffuse { get; }

    /// <summary>RESEARCH (#74): the faces of the diffuse capture that the last <see cref="FacesFor"/> chose.</summary>
    public FaceMask DiffuseFaces => diffuseFaces;

    /// <summary>L, the levels of the specular maps: <see cref="PrefilterLevels.Count"/> of the face size.</summary>
    public int Levels { get; }

    /// <summary>The maps that the images hold: 1 at first, then the most served maps of any frame. It never shrinks.</summary>
    public int Capacity => images.Capacity;

    /// <summary>
    /// Counts the growths of the images, which make <see cref="Specular"/>, <see cref="Irradiance"/> and
    /// <see cref="Distance"/> anew. A frame slot rewrites its bindings of them when its count differs.
    /// </summary>
    public int ImagesVersion { get; private set; }

    /// <summary>
    /// The radiance maps: an RGBA16F cube array of plain radiance and the open-sky share, with its full mip chain, one cube
    /// per map.
    /// </summary>
    public GpuImage Radiance => images.Radiance;

    /// <summary>
    /// The distance cubes (https://github.com/alexispurslane/tertius/wiki/environment-map-distances, "The distance store"): an R16F cube array with the
    /// radiance maps' face size and levels, one cube per map. Level 0 holds w = 1000 m over the distance from the eye to the
    /// surface that the radiance map's texel shows, along the texel's direction, in km⁻¹, and 0 for the sky. Each later
    /// level holds the mean of its children over their solid angles, as the radiance maps' mips do.
    /// </summary>
    public GpuImage Distance => images.Distance;

    /// <summary>The specular maps: an RGBA16F cube array whose level k holds the lobe of roughness k / (L − 1), one cube per map.</summary>
    public GpuImage Specular => images.Specular;

    /// <summary>
    /// The irradiance cubes: an RGBA16F cube array of <see cref="IrradianceCube.Levels"/> levels, one cube per map, at
    /// binding 14 of every frame set. Level 0 holds D at each texel's direction, alpha the open-sky share that a Lambert
    /// surface sees, and each later level the mean of its children over their solid angles.
    /// </summary>
    public GpuImage Irradiance => images.Irradiance;

    /// <summary>The six capture faces' contributions to every irradiance texel, with the blend end draw of each face.</summary>
    public GpuBuffer IrradianceContributions => images.IrradianceContributions;

    /// <summary>The depth target of a face: D32, reversed, cleared for each depth range. The faces draw one after another.</summary>
    public GpuImage FaceDepth { get; }

    /// <summary>The surface record of a face, which its light pass lights each texel from. The faces draw one after another.</summary>
    public FaceSurface FaceSurface { get; }

    /// <summary>Set 0 of the prefilter layout, with the radiance map and irradiance contributions.</summary>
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
    /// the radiance maps, then the distance cubes. Made anew at each growth.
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
    /// <see cref="IrradianceBlendFrames"/> describe the draw that this call prepares, until the next call.
    /// <see cref="Drew"/> stores the chain after submission.
    /// </summary>
    /// <param name="served">The served chain, frame ids root first: from 1 to <see cref="EnvironmentChain.MaxMaps"/> of them.</param>
    /// <param name="everyFace">
    /// Whether the draw refreshes every face of every map (<see cref="FrameHistory.PendingFrame.RefreshesEveryFace"/>).
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">The served chain has no frame or more than the renderer serves.</exception>
    public ReadOnlyMemory<FaceMask> FacesFor(long frame, ReadOnlySpan<long> served, bool everyFace)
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
            refreshes |= map == NearCaptureResearch.RefreshMap;
            if (refreshes)
                faces[map] = FaceMask.All;
            blendDrawsOfMaps[map] = refreshes ? 1 : turn;
        }

        // RESEARCH (#74): the near map's own schedule, of the diffuse capture or of its full capture.
        int near = served.Length - 1;
        bool nearRefreshes = EnvironmentFaces.RefreshesAll(drawnFor: DrawnFor, served: served, map: near, everyFace: everyFace);
        diffuseFaces = FaceMask.None;
        int nearK = Diffuse is not null ? NearCaptureResearch.DiffuseK : NearCaptureResearch.FullK;
        if (nearK > 0)
        {
            Span<FaceMask> own = stackalloc FaceMask[1];
            EnvironmentFaces.InTurn(frame, nearK, own);
            FaceMask nearFaces = nearRefreshes ? FaceMask.All : own[0];
            blendDrawsOfMaps[near] = nearRefreshes ? 1 : (uint)EnvironmentFaces.TurnDraws(maps: 1, facesPerFrame: nearK);
            if (Diffuse is not null)
                diffuseFaces = nearFaces;
            else
                faces[near] |= nearFaces;
        }
        if (NearCaptureResearch.ShareB > 0)
            ShareDraws(frame: frame, served: served, everyFace: everyFace, faces: faces);
        return facesOfMaps.AsMemory(0, served.Length);
    }

    /// <summary>
    /// RESEARCH (#74): the near map's share of the draws. The near map draws one face on the draws whose number mod b is
    /// below a (TERTIUS_NEAR_SHARE = a/b), its faces in turn, so its turn is 6b/a draws. The far maps draw one slot of their
    /// shared turn on the other draws, so their turn is 6(M − 1)b/(b − a) draws; with TERTIUS_FAR_EVERY = d they draw one
    /// slot on every d-th draw instead, whether the near map draws or not. Each map eases over its own turn, and a map that
    /// refreshes keeps every face and a blend of one draw.
    /// </summary>
    private void ShareDraws(long frame, ReadOnlySpan<long> served, bool everyFace, Span<FaceMask> faces)
    {
        int maps = served.Length,
            near = maps - 1;
        long a = NearCaptureResearch.ShareA,
            b = NearCaptureResearch.ShareB,
            d = NearCaptureResearch.FarEvery;
        bool nearDraws = frame % b < a;
        long nearCount = frame / b * a + Math.Min(frame % b, a);
        bool farDraws = d > 0 ? frame % d == 0 : !nearDraws;
        long farCount = d > 0 ? frame / d : frame / b * (b - a) + Math.Max(0, frame % b - a);
        uint nearTurn = (uint)((CubeFaces.Count * b + a - 1) / a);
        long farSlots = (long)CubeFaces.Count * near;
        uint farTurn = d > 0 ? (uint)(farSlots * d) : (uint)((farSlots * b + (b - a) - 1) / Math.Max(1, b - a));
        Span<bool> refreshes = stackalloc bool[maps];
        for (int map = 0; map < maps; map++)
        {
            refreshes[map] =
                EnvironmentFaces.RefreshesAll(drawnFor: DrawnFor, served: served, map: map, everyFace: everyFace)
                || map == NearCaptureResearch.RefreshMap;
            faces[map] = refreshes[map] ? FaceMask.All : FaceMask.None;
            if (refreshes[map])
                blendDrawsOfMaps[map] = 1;
            else
                blendDrawsOfMaps[map] = map == near ? nearTurn : farTurn;
        }
        if (nearDraws && !refreshes[near])
            faces[near] |= CubeFaces.Of((CubeFace)(nearCount % CubeFaces.Count));
        if (farDraws && farSlots > 0)
        {
            int slot = (int)(farCount % farSlots);
            if (!refreshes[slot / CubeFaces.Count])
                faces[slot / CubeFaces.Count] |= CubeFaces.Of((CubeFace)(slot % CubeFaces.Count));
        }
    }

    /// <summary>
    /// The draws over which the faces of map <paramref name="map"/> that the last <see cref="FacesFor"/> chose move its
    /// published diffuse light to their capture, the current draw included. An ordinary capture takes one turn of the
    /// faces (<see cref="EnvironmentFaces.TurnDraws"/>). A refresh takes one draw.
    /// </summary>
    public uint IrradianceBlendFrames(int map) => blendDrawsOfMaps[map];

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
    /// frame slot rewrites its bindings of the specular maps, the irradiance cubes and the distance cubes by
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
    /// The drawn cubes of <paramref name="images"/>. The prefilter is the only reader of the radiance maps, and the shading
    /// passes read the distance cubes in the fragment and compute stages.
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
                image: images.Distance,
                readers: ImageUse.SampledFragmentCompute,
                faceViews: images.DistanceFaceViews,
                downsampleSets: distanceDownsampleSets
            ),
        ];

    /// <summary>
    /// Points the sets at the current images: the radiance maps in the prefilter set, the level views of the radiance maps,
    /// the distance cubes and the specular maps in the levels sets of their dispatches, and those of the irradiance cubes in
    /// theirs.
    /// </summary>
    private void WriteImageSets()
    {
        layouts.WriteImage(set: PrefilterSet, binding: 0, arrayElement: 0, image: Radiance);
        layouts.WriteBuffer(
            set: PrefilterSet,
            binding: 2,
            type: DescriptorType.StorageBuffer,
            buffer: IrradianceContributions
        );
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
                set: distanceDownsampleSets[dispatch],
                views: images.DistanceLevelViews.AsSpan(source, count + 1)
            );
        }

        WriteLevelsSet(set: IrradianceSet, views: images.IrradianceLevelViews);
        if (Diffuse is { } diffuse)
        {
            layouts.WriteImage(set: diffuse.PrefilterSet, binding: 0, arrayElement: 0, image: diffuse.Radiance);
            layouts.WriteBuffer(
                set: diffuse.PrefilterSet,
                binding: 2,
                type: DescriptorType.StorageBuffer,
                buffer: IrradianceContributions
            );
        }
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
        Diffuse?.Dispose();
        images?.Dispose();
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
            DistanceFaceViews = new ImageView[layers];
            LevelViews = new ImageView[levels];
            RadianceLevelViews = new ImageView[radianceLevels];
            DistanceLevelViews = new ImageView[radianceLevels];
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
                Distance = CreateDrawn(
                    device: device,
                    allocator: allocator,
                    extent: extent,
                    format: DistanceFormat,
                    layers: layers,
                    name: "environment distance"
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
                DistanceFaceViews[layer] = Distance.CreateLayerView((uint)layer);
            }

            CreateLevelViews(Specular, LevelViews);
            CreateLevelViews(Radiance, RadianceLevelViews);
            CreateLevelViews(Distance, DistanceLevelViews);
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
        public GpuImage Distance { get; }
        public GpuImage Specular { get; }
        public GpuImage Irradiance { get; }
        public GpuBuffer IrradianceContributions { get; }

        /// <summary>The 2D view of level 0 of each layer of <see cref="Radiance"/>, in layer order.</summary>
        public ImageView[] FaceViews { get; }

        /// <summary>The 2D view of level 0 of each layer of <see cref="Distance"/>, in layer order.</summary>
        public ImageView[] DistanceFaceViews { get; }

        /// <summary>The view of each level of <see cref="Specular"/>, every layer.</summary>
        public ImageView[] LevelViews { get; }

        /// <summary>The view of each level of <see cref="Radiance"/>, every layer.</summary>
        public ImageView[] RadianceLevelViews { get; }

        /// <summary>The view of each level of <see cref="Distance"/>, every layer.</summary>
        public ImageView[] DistanceLevelViews { get; }

        /// <summary>The view of each level of <see cref="Irradiance"/>, every layer.</summary>
        public ImageView[] IrradianceLevelViews { get; }

        public void Dispose()
        {
            DestroyViews(LevelViews);
            DestroyViews(RadianceLevelViews);
            DestroyViews(DistanceLevelViews);
            DestroyViews(IrradianceLevelViews);
            DestroyViews(FaceViews);
            DestroyViews(DistanceFaceViews);
            IrradianceContributions?.Dispose();
            Irradiance?.Dispose();
            Specular?.Dispose();
            Distance?.Dispose();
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
/// (https://github.com/alexispurslane/tertius/wiki/environment-map-distances, "The flow of a frame"): its image, the views and sets that the two passes bind,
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

/// <summary>
/// RESEARCH (#74): the near map's diffuse capture, one cube of S texels per face in the near map's axes: a radiance cube
/// with its levels down to the irradiance's source of 32 texels, and a distance cube of one level that only the light
/// pipeline's second output needs.
/// </summary>
internal sealed unsafe class DiffuseCapture : IDisposable
{
    private readonly VulkanDevice device;
    private readonly ImageView[] radianceFaceViews = new ImageView[CubeFaces.Count];
    private readonly ImageView[] distanceFaceViews = new ImageView[CubeFaces.Count];
    private readonly ImageView[] radianceLevelViews;

    public DiffuseCapture(VulkanDevice device, DeviceAllocator allocator, DescriptorLayouts layouts, int faceSize)
    {
        this.device = device;
        FaceSize = faceSize;
        Levels = System.Numerics.BitOperations.Log2((uint)(faceSize / IrradianceCube.SourceFaceSize)) + 1;
        var extent = new Extent2D((uint)faceSize, (uint)faceSize);
        Radiance = Create(
            device: device,
            allocator: allocator,
            extent: extent,
            format: EnvironmentMap.RadianceFormat,
            levels: (uint)Levels,
            name: "diffuse capture radiance"
        );
        Distance = Create(
            device: device,
            allocator: allocator,
            extent: extent,
            format: EnvironmentMap.DistanceFormat,
            levels: 1,
            name: "diffuse capture distance"
        );
        for (int layer = 0; layer < CubeFaces.Count; layer++)
        {
            radianceFaceViews[layer] = Radiance.CreateLayerView((uint)layer);
            distanceFaceViews[layer] = Distance.CreateLayerView((uint)layer);
        }
        radianceLevelViews = new ImageView[Levels];
        for (int level = 0; level < Levels; level++)
            radianceLevelViews[level] = Radiance.CreateLevelView((uint)level);
        PrefilterSet = layouts.AllocateEnvironmentPrefilterSet();
        DownsampleSet = layouts.AllocateEnvironmentLevelsSet();
        for (int binding = 0; binding < PrefilterLevels.LevelsPerDispatch; binding++)
            layouts.WriteStorageImage(
                set: DownsampleSet,
                binding: (uint)binding,
                view: radianceLevelViews[Math.Min(binding, Levels - 1)]
            );
        DrawnCubes =
        [
            new(image: Radiance, readers: ImageUse.SampledCompute, faceViews: radianceFaceViews, downsampleSets: [DownsampleSet]),
            new(image: Distance, readers: ImageUse.SampledFragmentCompute, faceViews: distanceFaceViews, downsampleSets: []),
        ];
    }

    private static GpuImage Create(VulkanDevice device, DeviceAllocator allocator, Extent2D extent, Format format, uint levels, string name) =>
        GpuImage.Create(
            device: device,
            allocator: allocator,
            extent: extent,
            format: format,
            usage: ImageUsageFlags.ColorAttachmentBit
                | ImageUsageFlags.SampledBit
                | ImageUsageFlags.StorageBit
                | ImageUsageFlags.TransferSrcBit,
            mipLevels: levels,
            name: name,
            arrayLayers: CubeFaces.Count,
            cubeArray: true
        );

    /// <summary>S, the texels along one side of a face.</summary>
    public int FaceSize { get; }

    /// <summary>The radiance cube's levels: 1 at S = 32, 2 at S = 64.</summary>
    public int Levels { get; }

    public GpuImage Radiance { get; }
    public GpuImage Distance { get; }

    /// <summary>Set 0 of the prefilter layout with the diffuse capture's radiance at binding 0.</summary>
    public DescriptorSet PrefilterSet { get; }

    /// <summary>The levels set of the radiance cube's one downsample: binding b holds level b.</summary>
    public DescriptorSet DownsampleSet { get; }

    /// <summary>The cubes that the face pass draws, in the order of the light shader's outputs.</summary>
    public DrawnCube[] DrawnCubes { get; }

    public void Dispose()
    {
        foreach (ImageView[] views in new[] { radianceFaceViews, distanceFaceViews, radianceLevelViews })
            foreach (ImageView view in views ?? [])
                if (view.Handle != 0)
                    device.Vk.DestroyImageView(device.Device, view, null);
        Radiance?.Dispose();
        Distance?.Dispose();
    }
}
