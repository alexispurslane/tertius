using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// Captures surface paint and a few planes per cell in camera-centered shells with one compute dispatch, shades painted
/// patches and sweeps cell-center light through the grids.
/// <para>Invariant, checked by <see cref="AssertLookInvariant"/>: a bin without area holds no look (volume.glsl, THE
/// PLANES' LOOK).</para>
/// </summary>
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

    /// <summary>The planes that each cell keeps (volume.glsl, THE PLANES).</summary>
    internal const int PlanesPerCell = 6;

    // The shading pass's raster: one pixel per plane slot, PlaneColumns to a row (volume_layout.glsl). The row is at most
    // 4,096 pixels: Vulkan guarantees that width (maxFramebufferWidth and maxViewportDimensions[0]) on every device.
    private const int PlaneColumns = 4096;
    private const int PlaneRows = (CellCount * PlanesPerCell + PlaneColumns - 1) / PlaneColumns;

    // How far past its bounding sphere an instance can reach a level's grid, as a share of the level's cell width. Its
    // bins and its look lie within its triangles' bounds, and its samples lie 1 mm in front of its surface
    // (CaptureInset), less than this.
    private const float CaptureReach = 1f / 64;

    internal const uint CounterOffset = Levels * 16;
    private const uint HeaderBytes = Levels * 16 + 16;

    // The planes' records (volume.glsl, THE PLANE'S SURFACE), four vec4 per plane slot, right after the header, and their
    // outgoing light, one vec4 per slot. The reduce pass writes the record of every kept slot and the outgoing pass its
    // light in each frame, and a reader reads only kept slots, so the frame's clear leaves them alone.
    internal const uint PlaneSurfacesOffset = HeaderBytes;
    internal const uint PlaneSurfacesBytes = CellCount * PlanesPerCell * 64;
    internal const uint PlaneSentOffset = PlaneSurfacesOffset + PlaneSurfacesBytes;
    internal const uint PlaneSentBytes = CellCount * PlanesPerCell * 16;

    // The planes, one packed 64-bit plane per slot (volume.glsl, THE PLANES), right after the planes' outgoing light. The
    // reduce pass (volume_planes.comp) writes every slot of every cell in each frame, so the frame's clear leaves them
    // alone.
    internal const uint PlanesOffset = PlaneSentOffset + PlaneSentBytes;
    internal const uint PlanesBytes = CellCount * PlanesPerCell * 8;

    // The words that the frame clears before the capture, besides the bins: the counters of the header.
    private const uint ClearBytes = 16;

    // The direct light of each plane slot's two groups (volume.glsl, GroupLight), and the planes' visibility masks.
    private const uint DirectLightBytes = CellCount * PlanesPerCell * 32 * 2;
    private const uint VisMaskBytes = CellCount * PlanesPerCell * 4;

    // The planes' visibility masks, for the test hook VulkanRenderer.ReadVolumePlaneVisibility.
    internal const uint VisMaskOffset = PlanesOffset + PlanesBytes + DirectLightBytes;
    internal const uint VisMaskLength = VisMaskBytes;
    private const uint TapBytes = CellCount * Taps * 8;
    private const uint SweepPrepBytes = CellCount * Directions * 16;
    private const uint FieldBytes = CellCount * Directions * 8;

    // The taps, the sweep's prepared words and the field, for the test hooks VulkanRenderer.ReadVolumeTaps,
    // ReadVolumeSweepPrep and ReadVolumeField.
    internal const uint TapsOffset = VisMaskOffset + VisMaskBytes;
    internal const uint TapsLength = TapBytes;
    internal const uint SweepPrepOffset = TapsOffset + TapBytes;
    internal const uint SweepPrepLength = SweepPrepBytes;
    internal const uint FieldOffset = SweepPrepOffset + SweepPrepBytes;
    internal const uint FieldLength = FieldBytes;
    private const uint BounceBytes = CellCount * PlanesPerCell * 16;

    // The filtered lobes (volume.glsl, volume.filtered), for the test hook VulkanRenderer.ReadVolumeFiltered: twelve vec4
    // per cell, the six diffuse lobes and the six broad specular lobes, after the bounce lights.
    internal const uint FilteredOffset = FieldOffset + FieldBytes + BounceBytes;
    internal const uint FilteredBytes = CellCount * 12 * 16;

    /// <summary>The bins of each cell (volume.glsl, THE BINS): six signed facings times three height thirds.</summary>
    internal const int BinsPerCell = 18;

    /// <summary>The words of a bin: the area, three of area times normal, three of area times place, and the mask.</summary>
    internal const int BinWords = 8;

    // The bins live from the capture to the reduce pass. The prep pass writes the sweep's prepared words and the sweeps
    // write the field only after it, and every pass reads both within the frame that wrote them. So the bins share the
    // memory of the prepared words and the field (volume.glsl, LightBins), and the frame clears them before the capture.
    internal const uint BinsOffset = SweepPrepOffset;
    internal const uint BinsBytes = CellCount * BinsPerCell * BinWords * 4;

    // The masks of the bins' movers (volume.glsl, MoversMaskWords), one word per bin after the bins, in the same shared memory.
    private const uint MoversMasksBytes = CellCount * BinsPerCell * 4;

    // Each cell's field point (volume.glsl, THE FIELD POINT), after the filtered lobes: 30,965,056 bytes in. The reduce
    // pass (volume_planes.comp) writes every cell's in each frame, so the frame's clear leaves them alone.
    internal const uint FieldPointsOffset = FilteredOffset + FilteredBytes;
    internal const uint FieldPointsBytes = CellCount * 4;

    /// <summary>
    /// A cell's field point from its packed word (volume.glsl, packFieldPoint): the offset from the cell's center in
    /// cells, three signed 10-bit steps of 1/1024 cell in bits 0 to 9 (x), 10 to 19 (y) and 20 to 29 (z).
    /// </summary>
    internal static Vector3 UnpackFieldPoint(uint word)
    {
        static float Axis(uint word, int shift) => ((int)(word << (22 - shift)) >> 22) / 1024f;
        return new(x: Axis(word, 0), y: Axis(word, 10), z: Axis(word, 20));
    }

    // The planes' center masks (volume.glsl, THE PLANES and THE TWO MASKS), two 16-bit masks to a word, three words per
    // cell, after the field points: 31,021,152 bytes in. The reduce pass writes every word in each frame.
    internal const uint PlaneCentersOffset = FieldPointsOffset + FieldPointsBytes;
    internal const uint PlaneCentersBytes = CellCount * 3 * 4;

    /// <summary>The groups of the look (volume.glsl, THE PLANES' LOOK): 0 the surfaces at rest, 1 the movers.</summary>
    internal const int LookGroups = 2;

    /// <summary>
    /// The words of one block of a bin's look: of a group's look four of paint and three of glow, and of the movers'
    /// shape one of area, three of area times normal and three of area times place.
    /// </summary>
    internal const int LookWords = 7;

    /// <summary>The blocks of the bins' looks: the two groups' looks, then the movers' shape (volume.glsl, MoversShapeBlock).</summary>
    internal const int LookBlocks = 3;

    // The bins' looks (volume.glsl, THE PLANES' LOOK), after the planes' center masks: 31,189,440 bytes in, 21,204,288
    // bytes. The looks of the group at rest for every bin of every cell, then those of the movers, then the movers'
    // shapes. The capture and the restriction sum into them, and the reduce pass copies the kept planes' looks and shapes
    // out and zeroes every bin's with area, so the next frame starts from zero without a fill. Only a frame that stops
    // before the reduce pass leaves them dirty (StartFrame).
    internal const uint LooksOffset = PlaneCentersOffset + PlaneCentersBytes;
    internal const uint LooksBytes = CellCount * BinsPerCell * LookBlocks * LookWords * 4;

    // The planes' looks (volume.glsl, THE PLANES' LOOK), after the bins' looks: 52,393,728 bytes in, 4,712,064 bytes. Both
    // groups' looks of each plane slot of each cell, which the reduce pass copies from the slot's bin.
    internal const uint PlaneLooksOffset = LooksOffset + LooksBytes;
    internal const uint PlaneLooksBytes = CellCount * PlanesPerCell * LookGroups * LookWords * 4;

    // The far light at the eye of each direction's cone on each of the twelve lobes (volume.glsl, THE FAR LOBES), after the planes'
    // looks: 57,105,792 bytes in, twelve vec4 per part of each direction's cone (THE TURNED LINES), which volume_border.comp
    // writes each frame. It ends before the
    // border taps, the buffer's last region, so it moves no region that a shader places by a fixed offset (the bins).
    internal const uint BorderLightOffset = PlaneLooksOffset + PlaneLooksBytes;

    /// <summary>The lobes of each direction in the far lobes: six diffuse, then six glossy.</summary>
    internal const int BorderLobes = 12;

    internal const uint BorderLightBytes = Directions * FarLightParts.MaxParts * BorderLobes * 16;

    // The outer grid's cells: the last level's, after the finer levels' cells.
    private const int OuterCells = OuterSide * OuterSide * OuterSide;
    private const int FirstOuterCell = CellCount - OuterCells;

    // The outer grid's lobes that the last frame showed (volume.glsl, THE SNAP BLEND), after the far lobes: 57,161,088
    // bytes in, twelve vec4 per outer cell.
    private const uint SnapHistoryOffset = BorderLightOffset + BorderLightBytes;
    private const uint SnapHistoryBytes = OuterCells * 12 * 16;

    // Each plane slot's plane of its surfaces at rest alone (volume.glsl, THE GROUPS' PLANES), after the outer grid's last
    // lobes: 58,280,832 bytes in. Then each cell's planes of its movers alone, up to eight of three words, and three words
    // with the center masks of its surfaces at rest: 58,953,984 bytes in.
    private const uint RestPlanesOffset = SnapHistoryOffset + SnapHistoryBytes;
    private const uint MoverPlanesOffset = RestPlanesOffset + PlanesBytes;
    private const uint MoverPlanesBytes = CellCount * (8 * 3 + 3) * 4;

    // What the movers do to each tap (volume_movers.glsl, THE MOVERS' BUNDLE), two words per tap, after the movers' planes:
    // 60,468,576 bytes in. Then the radiance of each slot's movers in both bounces: 63,497,760 bytes in.
    private const uint MoverTapsOffset = MoverPlanesOffset + MoverPlanesBytes;
    private const uint MoversRadianceOffset = MoverTapsOffset + TapBytes;
    private const uint MoversRadianceBytes = CellCount * PlanesPerCell * 2 * 8;

    // The lists of the taps near movers (LightGrid.moverList), after the movers' radiances: 64,844,064 bytes in. They start
    // with the arguments and the count of each list's indirect dispatch. The first list holds at most one tap of each pair
    // of opposite taps, and the second at most every border tap.
    internal const int ListedBorderTaps = 48104;
    private const uint MoverListOffset = MoversRadianceOffset + MoversRadianceBytes;
    private const uint MoverListBytes = (8 + CellCount * (Taps / 2) + ListedBorderTaps) * 4;

    // The far lobes' sums per face of the far store (volume.glsl, THE FACES' SUMS), after the list of the movers' taps:
    // 65,765,760 bytes in, a multiple of 16 as vec4 needs. 32 bytes for each of 7 sums on each of the 3 faces of each part
    // of each direction's cone. Then the mean far light of each part at the eye, one vec4 per part: 65,959,296 bytes in.
    // Then each part's line (THE TURNED LINES), one vec4 per part: 65,963,904 bytes in.
    private const uint FaceSumsOffset = MoverListOffset + MoverListBytes;
    private const uint FaceSumsBytes = Directions * FarLightParts.MaxParts * 3 * 7 * 32;
    internal const uint ConeLightOffset = FaceSumsOffset + FaceSumsBytes;
    internal const uint ConeLightBytes = Directions * FarLightParts.MaxParts * 16;
    private const uint FarLinesOffset = ConeLightOffset + ConeLightBytes;
    private const uint FarLinesBytes = Directions * FarLightParts.MaxParts * 16;

    // The far light at each cell and direction (volume.glsl, THE FAR FIELD), after the parts' lines: 65,968,512 bytes in.
    internal const uint FarFieldOffset = FarLinesOffset + FarLinesBytes;

    // The far lobes of each cell's last frames (volume.glsl, THE FAR WINDOW), half4 for each slot of each lobe of each
    // cell, after the far field: 69,558,656 bytes in, 12,116,736 bytes.
    private const uint FarWindowOffset = FarFieldOffset + FieldBytes;
    private const uint FarWindowBytes = CellCount * 12 * FarLightParts.MaxParts * 8;

    // The sum of each lobe's far window, a float4 for each lobe of each cell, after the far window: 81,675,392 bytes in.
    private const uint FarWindowSumsOffset = FarWindowOffset + FarWindowBytes;
    private const uint FarWindowSumsBytes = CellCount * 12 * 16;

    // THE BORDER'S PLACES (volume_far_places.glsl), a buffer of 4,510,096 bytes: the ring's slot of the outer grid's low cell,
    // a word for each outer cell's field point, and for each place a word, the far light that each part of each of its cones
    // shows and the far light that each part last read, 8 bytes each (THE TURNED LINES).
    private const int FarPlaces = 6 * OuterSide * OuterSide;
    private const int FarConesPerPlace = Directions / 2;
    private const uint FarPlacesBytes =
        16 + OuterCells * 4 + FarPlaces * (4 + FarConesPerPlace * FarLightParts.MaxParts * 2 * 8);

    // The list of border taps (LightGrid.borderTaps), after the far window's sums: 84,368,000 bytes in.
    private const uint BorderTapsOffset = FarWindowSumsOffset + FarWindowSumsBytes;

    // THE SNAP BLEND: the frames over which the outer grid's lobes move from the last frame's to the new ones after a snap.
    private const uint SnapBlendFrames = 8;

    // The tap slot of the vector (0, 0, 0): a cell's own center, which volume_source_border.comp hands off to the coarser
    // grid where the cell's share is below 1.
    private const int HandoffSlot = 13;

    // How near a face, in cells, a cell's share can fall below 1: a grid's corner lies up to half a cell off the camera's
    // middle (GridOrigin), and the snap switch of #75 (DebugVolumeSnap) moves it by less than one cell more.
    private const int FadingShell = 2;

    // vkCmdUpdateBuffer copies at most 65,536 bytes per call.
    private const int UpdateBytes = 65536;

    private static readonly uint[] BorderTapList = BorderTaps();

    /// <summary>
    /// The size of the volume's buffer in bytes: 81,867,808 (78.08 MiB). Holds grid headers, the planes' records and
    /// outgoing light, six packed planes per cell, per-group direct light, 27-bit plane visibility masks, 27-tap transfer
    /// packs, packed sweep preparation words and the cell-center field (which the bins share from the capture to the
    /// reduce pass), bounce-1 plane radiances, filtered directional lobes, each cell's field point, the planes' center
    /// masks, the bins' looks and movers' shapes, the planes' looks, the far lobes, the outer grid's last shown lobes,
    /// the two groups' planes, the movers' taps, the far lobes' sums per face, the parts' light and lines, the far field,
    /// the far window and the list of border taps.
    /// </summary>
    internal static readonly uint BufferBytes = BorderTapsOffset + (uint)BorderTapList.Length * 4;

    // The bits of GpuCaptureJob.Flags, as volume_capture.comp reads them: the instance's facts, then what the job
    // captures on its level.
    private const uint MirroredFlag = 1;
    private const uint AtRestFlag = 2;
    private const uint CutoutFlag = 4;
    private const uint PlanesFlag = 16;

    // A job of a surface at rest in a frame that starts from the rest cache: it writes only the cells that the cache does
    // not give (volume_rest_cache.glsl, restCacheGives).
    private const uint BandFlag = 32;

    // The modes of volume_capture.comp (CapturePushConstants.Mode): a frame's capture into the volume, and the weight-1
    // capture of the surfaces at rest into the rest cache's dirty slots.
    private const uint CaptureFrame = 0;
    private const uint CaptureRest = 1;

    // The triangles of one workgroup of the capture (volume_capture.comp, GroupSize).
    private const uint CaptureGroupSize = 64;

    /// <summary>
    /// The largest error of the level of detail that the capture reads on a grid level, times the instance's largest
    /// scale axis, as a share of the width of that grid level's columns (<see cref="CapturedLevelOf"/>). The capture
    /// samples a cell's surface in ColumnsPerSide × ColumnsPerSide columns along each triangle's axis
    /// (volume_capture.comp).
    /// </summary>
    internal const float LodErrorShare = 0.5f;

    /// <summary>The capture's columns along each side of a cell: the paint's samples and the planes' mask bits.</summary>
    private const int ColumnsPerSide = 4;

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

    // How far the eye can stand from the anchor along each axis before the anchor moves (MoveAnchor), in meters.
    private const double AnchorReach = 16;

    // THE ANCHOR (MoveAnchor): the lattice point in the coordinates of the camera's physics home, the home's id, the count
    // of the home's origin shifts that the anchor has followed (RenderHome.Shifts), and whether a frame placed it yet.
    private Double3 anchor;
    private long anchorHome;
    private long anchorShifts;
    private bool anchored;

    // The frame's capture jobs, reused from frame to frame, which grows when a frame needs more.
    private GpuCaptureJob[] captureJobs = new GpuCaptureJob[64];

    // THE REST CACHE (LightVolumeRestCache), and the frame's captured surfaces at rest: each one's job before it names a
    // level, its mesh, scale and radius, and its key in the cache's ledger.
    private readonly LightVolumeRestCache restCache;
    private readonly List<RestSurface> restSurfaces = [];
    private readonly List<RestKey> restKeys = [];
    private readonly GpuGridCells[] lastCells = new GpuGridCells[Levels];

    // This frame's grids, finest first, as Prepare placed them (PlaceGrids), and whether the anchor started over or stepped.
    private readonly Vector4[] frameGrids = new Vector4[Levels];
    private readonly GpuGridCells[] frameCells = new GpuGridCells[Levels];
    private bool frameRenamed;

    // Whether the buffer holds the list of border taps, which the first frame writes and no frame clears.
    private bool borderTapsWritten;

    // Whether the bins' looks are zero at the start of this frame: the reduce pass of the last frame zeroed them. False on
    // the first frame and after a frame that stopped before the reduce pass (KeepCapture).
    private bool looksZero;
    private readonly DescriptorLayouts layouts;
    private readonly DescriptorSet set;
    private readonly Pipeline capture;
    private readonly Pipeline cacheClear;
    private readonly Pipeline cacheStart;
    private readonly Pipeline shading;
    private readonly Pipeline outgoing;
    private readonly Pipeline restrictSurface;
    private readonly Pipeline planes;
    private readonly Pipeline visibility;
    private readonly Pipeline source;
    private readonly Pipeline sourceBorder;
    private readonly Pipeline separation;
    private readonly Pipeline prep;
    private readonly Pipeline sweep;
    private readonly Pipeline farSweep;
    private readonly Pipeline filter;
    private readonly Pipeline bounce;
    private readonly Pipeline border;
    private readonly Pipeline farBorder;
    private readonly Pipeline moverSteps;
    private readonly Pipeline movers;
    private readonly Pipeline moversBorder;
    private readonly Pipeline snapBlend;

    // THE SNAP BLEND: the outer grid's place in the last frame that stored its lobes, in cells from this frame's anchor
    // (MoveAnchor), whether the history holds them, and the frames of the blend left, the frame of the snap included.
    private GpuGridCells lastOuterCells;
    private bool snapHistory;
    private uint snapBlendLeft;

    // THE BORDER'S PLACES (volume.glsl): their buffer, the slot of the outer grid's low cell along each axis, from 0 to
    // OuterSide − 1, and whether the places hold the far light of the frame that stored lastOuterCells.
    private readonly GpuBuffer farPlaces;
    private (int X, int Y, int Z) farRing;
    private bool farPlacesHeld;

    // THE TURNED LINES and THE FAR WINDOW (volume.glsl): the parts per axis of each far cone, the lines of its parts, the
    // frame's push constants of the sweep layout (the window's phase, its filled frames, and each grid's ring and move), each
    // grid's place in the frame that last wrote the window, in cells from the anchor, and whether the window holds that
    // frame's far lobes.
    private readonly int farPartsPerAxis;
    private readonly FarLightParts.Line[] farLines;
    private VolumeSweepPushConstants sweepPush;
    private readonly GpuGridCells[] windowCells = new GpuGridCells[Levels];
    private bool windowHeld;

    public LightVolumePass(
        VulkanDevice device,
        DeviceAllocator allocator,
        DescriptorLayouts layouts,
        ShaderLibrary shaders,
        ShaderConstants constants,
        GpuImage? farLight
    )
    {
        this.layouts = layouts;
        farPartsPerAxis = constants.FarLightPartsPerAxis;
        farLines = FarLightParts.Lines(farPartsPerAxis);
        // The volume's compute shaders read the parts per axis, and dropsFibers and carriesFarLight keep their defaults.
        ShaderConstants volumeConstants = new(EnvironmentMap: false) { FarLightPartsPerAxis = farPartsPerAxis };
        Buffer = GpuBuffer.Create(
            device: device,
            allocator: allocator,
            size: BufferBytes,
            // The capture writes the bins and their looks through their addresses, so that the
            // same capture fills the rest cache.
            usage: BufferUsageFlags.StorageBufferBit
                | BufferUsageFlags.ShaderDeviceAddressBit
                | BufferUsageFlags.IndirectBufferBit
                | BufferUsageFlags.TransferDstBit
                | BufferUsageFlags.TransferSrcBit,
            memoryUsage: MemoryUsage.GpuOnly,
            name: "directional light volume"
        );
        try
        {
            restCache = new LightVolumeRestCache(device: device, allocator: allocator, reach: CaptureReach);
            set = layouts.AllocateVolumeSet();
            layouts.WriteBuffer(set: set, binding: 0, type: DescriptorType.StorageBuffer, buffer: Buffer);
            farPlaces = GpuBuffer.Create(
                device: device,
                allocator: allocator,
                size: FarPlacesBytes,
                usage: BufferUsageFlags.StorageBufferBit | BufferUsageFlags.TransferDstBit,
                memoryUsage: MemoryUsage.GpuOnly,
                name: "light volume's border places"
            );
            layouts.WriteBuffer(
                set: set,
                binding: DescriptorLayouts.VolumeFarPlacesBinding,
                type: DescriptorType.StorageBuffer,
                buffer: farPlaces
            );
            if (farLight is not null)
                layouts.WriteImage(
                    set: set,
                    binding: DescriptorLayouts.VolumeFarLightBinding,
                    arrayElement: 0,
                    image: farLight
                );

            // The capture reads each mesh's corners through the geometry buffers' addresses.
            capture = new ComputePipelineDesc
            {
                Name = "volume_capture",
                Shader = "volume_capture.comp",
                Layout = layouts.VolumeCaptureLayout,
            }.Get(device, shaders);
            cacheClear = CacheCompute("volume_cache_clear");
            cacheStart = CacheCompute("volume_cache_start");
            shading = Graphics("volume_shade");

            outgoing = Compute("volume_outgoing");
            restrictSurface = Compute("volume_restrict");
            planes = Compute("volume_planes");
            visibility = Compute("volume_vis");
            source = Compute("volume_source");
            sourceBorder = Compute("volume_source_border");
            moverSteps = Compute("volume_mover_steps");
            movers = Compute("volume_movers");
            moversBorder = Compute("volume_movers_border");
            separation = Compute("volume_separation");
            prep = Compute("volume_prep");
            sweep = Compute("volume_sweep");
            farSweep = Compute(
                "volume_sweep",
                volumeConstants with
                {
                    EnvironmentMap = true,
                    CarriesFarLight = true,
                }
            );
            filter = Compute("volume_filter");
            bounce = Compute("volume_bounce");
            border = CacheCompute("volume_border");
            farBorder = CacheCompute("volume_far_border");
            snapBlend = Compute("volume_snap_blend");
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
                Layout = layouts.VolumeShadeLayout,
                ColorFormats = [],
                VertexInput = VertexInput.None,
                CullMode = CullModeFlags.None,
                Constants = constants,
            }.Get(device, shaders);
        Pipeline Compute(string name, ShaderConstants? constants = null) =>
            new ComputePipelineDesc
            {
                Name = name,
                Shader = name + ".comp",
                Layout = layouts.VolumeSweepLayout,
                Constants = constants ?? volumeConstants,
            }.Get(device, shaders);
        Pipeline CacheCompute(string name) =>
            new ComputePipelineDesc
            {
                Name = name,
                Shader = name + ".comp",
                Layout = layouts.VolumeCaptureLayout,
                Constants = volumeConstants,
            }.Get(device, shaders);
    }

    public override string Name => "directional light volume";
    public GpuBuffer Buffer { get; }

    /// <summary>
    /// Whether the pass stops after the reduce pass, so that the bins stay in their memory for a test to read
    /// (VulkanRenderer.KeepVolumeBins).
    /// </summary>
    internal bool KeepBins { get; set; }

    /// <summary>
    /// Whether the pass stops right after the capture, so that a test reads the capture's own words: the bins and their
    /// looks before the restriction (VulkanRenderer.KeepVolumeCapture).
    /// </summary>
    internal bool KeepCapture { get; set; }

    /// <summary>
    /// Whether the capture starts from the rest cache (THE REST CACHE, LightVolumeRestCache): on by default. Without it,
    /// each frame captures every surface, and the cache forgets what it held (VulkanRenderer.UseRestCache).
    /// </summary>
    internal bool UseRestCache { get; set; } = true;

    /// <summary>
    /// Whether each frame also fills the cache's scratch buffer with a fresh weight-1 capture of every slot, which
    /// <see cref="AssertRestCacheInvariants"/> compares with the cache. A debug switch.
    /// </summary>
    internal bool CheckRestCache { get; set; }

    /// <summary>
    /// Whether the capture spreads a cluster's columns over several workgroups (WorkgroupsOfCluster): on by default. Off,
    /// each cluster takes one workgroup (VulkanRenderer.SpreadCaptureColumns).
    /// </summary>
    internal bool SpreadCaptureColumns { get; set; } = true;

    /// <summary>The workgroups of the last frame's capture of its jobs into the volume.</summary>
    internal uint FrameCaptureWorkgroups { get; private set; }

    /// <summary>The most workgroups that share one cluster's columns.</summary>
    internal const uint MostWorkgroupsPerCluster = 32;

    /// <summary>
    /// The workgroups that share the columns of <paramref name="cluster"/>, placed by the rows, in a job of a level of
    /// cells <paramref name="width"/> meters wide whose box runs from <paramref name="low"/> to <paramref name="high"/>
    /// (THE SPREAD in volume_capture.comp). A cluster's triangles walk the sub-voxel columns, a quarter of a cell wide,
    /// across their axes, so their columns follow the largest face of the cluster's box: the job gives the cluster one
    /// workgroup per 64 columns of that face inside the job's box, one column per invocation, at least 1 and at most
    /// <see cref="MostWorkgroupsPerCluster"/>.
    /// </summary>
    internal static uint WorkgroupsOfCluster(
        in ClusterBox cluster,
        Vector4 row0,
        Vector4 row1,
        Vector4 row2,
        Vector3 low,
        Vector3 high,
        float width
    )
    {
        (Vector3 placedLow, Vector3 placedHigh) = PlacedBoxOf(cluster: cluster, row0: row0, row1: row1, row2: row2);
        Vector3 from = Vector3.Max(placedLow, low) * (4 / width);
        Vector3 to = Vector3.Min(placedHigh, high) * (4 / width);
        if (!Vector3.LessThanOrEqualAll(from, to))
            return 1;
        // The columns that the box touches along each axis, counted on the lattice of the anchor.
        var columns = new Vector3(
            MathF.Floor(to.X) - MathF.Floor(from.X) + 1,
            MathF.Floor(to.Y) - MathF.Floor(from.Y) + 1,
            MathF.Floor(to.Z) - MathF.Floor(from.Z) + 1
        );
        float face = MathF.Max(columns.X * columns.Y, MathF.Max(columns.Y * columns.Z, columns.Z * columns.X));
        return (uint)Math.Clamp(MathF.Ceiling(face / CaptureGroupSize), 1, MostWorkgroupsPerCluster);
    }

    /// <summary>The slots of the rest cache that the last frame cleared and captured again, or 0 without the cache.</summary>
    internal int RestCacheUpdatedSlots => UseRestCache ? restCache.UpdatedSlots : 0;

    /// <summary>
    /// Checks the rest cache's invariants (LightVolumeRestCache) against the words of the cache and of the scratch buffer
    /// of the last frame, which <paramref name="read"/> reads from a buffer's first byte. The last frame must have run with
    /// <see cref="CheckRestCache"/> and the cache.
    /// </summary>
    internal void AssertRestCacheInvariants(Func<GpuBuffer, ulong, uint[]> read)
    {
        Contract.Assert(restCache.Scratch is not null, "the last frame filled the scratch buffer (CheckRestCache)");
        restCache.AssertInvariants(
            words: read(restCache.Buffer, LightVolumeRestCache.CheckedBytes),
            fresh: read(restCache.Scratch, LightVolumeRestCache.CheckedBytes),
            cells: lastCells
        );
    }

    /// <summary>
    /// Checks the invariant of the bins' looks (volume.glsl, THE PLANES' LOOK) against the words of the volume's buffer,
    /// which <paramref name="read"/> reads from a buffer's first byte: a bin without area holds no look and no movers'
    /// shape. The capture adds a look and a movers' shape only with its area, the restriction carries a child bin's look
    /// and movers' shape only with its shape, and the reduce pass zeroes the look and movers' shape of every bin with area, so the invariant holds after every pass. A test hook, for
    /// any build.
    /// </summary>
    internal void AssertLookInvariant(Func<GpuBuffer, ulong, uint[]> read)
    {
        uint[] words = read(Buffer, LooksOffset + LooksBytes);
        for (int cell = 0; cell < CellCount; cell++)
        for (int bin = 0; bin < BinsPerCell; bin++)
        {
            if (words[BinsOffset / 4 + (cell * BinsPerCell + bin) * BinWords] != 0)
                continue;
            for (int block = 0; block < LookBlocks; block++)
            {
                int at = (int)(LooksOffset / 4) + ((block * CellCount + cell) * BinsPerCell + bin) * LookWords;
                for (int word = 0; word < LookWords; word++)
                    Contract.Invariant(words[at + word] == 0, "a bin without area holds no look");
            }
        }
    }

    /// <summary>
    /// Whether a sphere, camera-relative, can reach a cell of the outer grid. The grid's center lies at most half a cell
    /// from the camera along any axis, so the grid lies within (OuterSide + 1) / 2 cells of the camera.
    /// </summary>
    public static bool Intersects(Vector3 center, float radius) =>
        MathF.Max(MathF.Abs(center.X), MathF.Max(MathF.Abs(center.Y), MathF.Abs(center.Z)))
        <= (OuterSide + 1) * 0.5f * OuterWidth + radius;

    // The cells per axis that a level stores.
    private static int SideOf(int level) => level == Levels - 1 ? OuterSide : FineSide;

    private static uint WorkGroups(int cells) => (uint)(cells + 63) / 64;

    /// <summary>
    /// The taps that volume_source_border.comp computes, one entry each, cell | slot &lt;&lt; 16. The list holds each tap
    /// whose source cell lies outside its grid, and the handoff tap of each cell within <see cref="FadingShell"/> cells of
    /// a face of a grid that has a coarser one. The shader still checks each tap's share, so a handoff tap whose share is 1
    /// in a frame does nothing. The entries go slot by slot, so the invocations of one wave march alike rays.
    /// </summary>
    internal static uint[] BorderTaps()
    {
        var taps = new List<uint>();
        for (int slot = 0; slot < Taps; slot++)
        {
            (int X, int Y, int Z) v = (slot % 3 - 1, slot / 3 % 3 - 1, slot / 9 - 1);
            int first = 0;
            for (int level = 0; level < Levels; level++)
            {
                int side = SideOf(level);
                for (int i = 0; i < side * side * side; i++)
                {
                    (int X, int Y, int Z) c = (i % side, i / side % side, i / (side * side));
                    bool listed =
                        slot == HandoffSlot
                            ? level + 1 < Levels && NearFace(c: c, side: side)
                            : !Inside(c: (c.X - v.X, c.Y - v.Y, c.Z - v.Z), side: side);
                    if (listed)
                        taps.Add((uint)(first + i) | ((uint)slot << 16));
                }
                first += side * side * side;
            }
        }
        return [.. taps];

        static bool Inside((int X, int Y, int Z) c, int side) =>
            c.X >= 0 && c.Y >= 0 && c.Z >= 0 && c.X < side && c.Y < side && c.Z < side;
        static bool NearFace((int X, int Y, int Z) c, int side) =>
            !Inside(c: (c.X - FadingShell, c.Y - FadingShell, c.Z - FadingShell), side: side - 2 * FadingShell);
    }

    /// <summary>
    /// The low corner of a grid along one axis, in camera-relative meters: the grid's cells lie on the lattice of
    /// <paramref name="width"/> through the lattice's origin at <paramref name="latticeOrigin"/>, and its middle is the
    /// lattice point nearest the camera, so the grid snaps by one cell when the camera crosses the middle between two
    /// lattice points. <paramref name="snap"/> moves that crossing by its fraction of a cell (DebugVolumeSnap), and 0
    /// keeps it.
    /// </summary>
    internal static float GridOrigin(double latticeOrigin, float width, int side, double snap) =>
        (float)(Math.IEEERemainder(latticeOrigin - snap * width, width) + snap * width) - side / 2 * width;

    /// <summary>
    /// The cell of <see cref="GridOrigin"/>'s corner along one axis, counted in the grid's cells from the lattice's
    /// origin. The width is a power of two, so the quotient is exact, and Math.Round takes the even one of two halves, as
    /// Math.IEEERemainder does: the corner and the cell always name the same lattice point.
    /// </summary>
    internal static double GridLowCell(double latticeOrigin, float width, int side, double snap) =>
        -Math.Round((latticeOrigin - snap * width) / width) - side / 2;

    /// <summary>
    /// Places this frame's grids around the eye, before any pass records, and writes the outer grid's box into the frame
    /// constants (<see cref="GpuFrameConstants.VolumeBox"/>): the environment faces, which record before this pass, keep
    /// the far store's fragments by it (volume_layout.glsl, THE FAR BOX).
    /// </summary>
    public override void Prepare(FrameContext context)
    {
        frameRenamed = PlaceGrids(context, frameGrids, frameCells);
        Vector4 outer = frameGrids[Levels - 1];
        context.Scene.Constants.VolumeBox = new(x: outer.X, y: outer.Y, z: outer.Z, w: OuterSide * outer.W);
    }

    public override void Record(FrameContext context)
    {
        ReadOnlySpan<Vector4> grids = frameGrids;
        ReadOnlySpan<GpuGridCells> cells = frameCells;
        bool far = FarStoreOf(context) is not null;
        // A frame that a debug switch ends early reads no place and stores no grid cells.
        bool farHeld = farPlacesHeld && snapHistory;
        farPlacesHeld = false;
        bool windowKept = windowHeld;
        windowHeld = false;
        (int X, int Y, int Z) moved = OuterMove(frameCells[Levels - 1]);
        if (farHeld)
            farRing = (Ring(farRing.X + moved.X), Ring(farRing.Y + moved.Y), Ring(farRing.Z + moved.Z));
        StartFrame(context, grids);
        // Before a debug switch can end the pass, because the far lobes' parts must take every redrawn face.
        RecordBorder(context);
        context.TimeStep("border");

        Capture(context: context, grids: grids, cells: cells, renamed: frameRenamed);
        context.TimeStep("capture");
        if (KeepCapture)
        {
            looksZero = false;
            snapHistory = false;
            return;
        }
        // The restriction adds each finer cell's bins and looks into the coarser grids, and the reduce pass fits each
        // cell's planes and writes their records and looks (THE PLANES), which every later pass reads.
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
        context.Barriers.Buffer(farPlaces, BufferUse.ComputeWrite);
        Dispatch(context: context, pipeline: planes, index: 0, x: WorkGroups(CellCount), y: 1);
        context.TimeStep("planes");
        looksZero = true;
        if (KeepBins)
        {
            snapHistory = false;
            return;
        }

        ShadePlanes(context);
        context.TimeStep("shading");
        Dispatch(context: context, pipeline: outgoing, index: 0, x: WorkGroups(CellCount), y: PlanesPerCell);
        context.TimeStep("outgoing light");
        Dispatch(context: context, pipeline: visibility, index: 0, x: WorkGroups(CellCount), y: PlanesPerCell);
        context.TimeStep("plane visibility");
        // The far light at the border's places runs beside the tap visibility: one barrier comes before both, and they share no
        // buffer. Most of the read's time is the latency of one march's texture reads, one after another, while most of the GPU
        // is free: half as many reading places took 0.137 ms in place of 0.152 on aleph. So the read starts first. After the
        // tap visibility it cost the exit cabin 0.05 ms more (docs/research/issue-208).
        context.Barriers.Buffer(farPlaces, BufferUse.ComputeWrite);
        Use(context, BufferUse.ComputeWrite);
        RecordFarPlaces(context: context, moved: moved, held: farHeld);
        farPlacesHeld = far;
        DispatchAfterBarrier(context: context, pipeline: source, index: 0, x: WorkGroups(CellCount), y: Taps);
        // One invocation per listed tap: most taps lie inside their grid and belong to volume_source.comp, so a dispatch
        // over every cell and slot would leave most lanes of a wave idle while a few march their rays.
        uint borderTaps = (uint)BorderTapList.Length;
        Dispatch(context: context, pipeline: sourceBorder, index: borderTaps, x: WorkGroups((int)borderTaps), y: 1);
        // THE SEPARATED TAP (volume_separation.comp): once per frame after every pass share, for both bounces' prep.
        Dispatch(context: context, pipeline: separation, index: 0, x: WorkGroups(CellCount), y: Taps);
        context.TimeStep("tap visibility and far light at the border");
        DispatchMoverTaps(context);
        context.TimeStep("movers' border taps");
        PlaceWindow(context: context, far: far, held: windowKept);
        RecordBounces(context, carriesFar: far);
        windowHeld = far;
        RecordSnapBlend(context, frameCells[Levels - 1]);

        static int Ring(int cell) => (cell % OuterSide + OuterSide) % OuterSide;
    }

    // THE FAR WINDOW (volume.glsl): the frame's phase, filled frames, rings and moves for the sweeps and the filter. The
    // window keeps its frames when the last frame wrote it, the frame has a far light, the history goes on and no grid
    // moved by its whole side. Then each grid's ring follows its move. Otherwise the window starts over: the phase 0, one
    // filled frame, the rings and the moves 0. `held` says whether the last frame wrote the window.
    private void PlaceWindow(FrameContext context, bool far, bool held)
    {
        int parts = farPartsPerAxis * farPartsPerAxis;
        Span<GpuGridCells> moves = stackalloc GpuGridCells[Levels];
        bool kept = held && far && !context.History.Reset;
        for (int level = 0; level < Levels; level++)
        {
            int side = SideOf(level);
            GpuGridCells now = frameCells[level],
                last = windowCells[level];
            moves[level] = new() { X = now.X - last.X, Y = now.Y - last.Y, Z = now.Z - last.Z };
            kept &= Math.Abs(moves[level].X) < side && Math.Abs(moves[level].Y) < side && Math.Abs(moves[level].Z) < side;
            windowCells[level] = now;
        }
        if (!kept)
        {
            sweepPush = new() { Filled = 1, Whole = 1 };
            return;
        }
        sweepPush.Phase++;
        sweepPush.Whole = 0;
        sweepPush.Filled = (uint)Math.Min(parts, (int)sweepPush.Filled + 1);
        sweepPush.Ring0 = Rung(sweepPush.Ring0, moves[0], SideOf(0));
        sweepPush.Ring1 = Rung(sweepPush.Ring1, moves[1], SideOf(1));
        sweepPush.Ring2 = Rung(sweepPush.Ring2, moves[2], SideOf(2));
        sweepPush.Move0 = moves[0];
        sweepPush.Move1 = moves[1];
        sweepPush.Move2 = moves[2];

        static GpuGridCells Rung(GpuGridCells ring, GpuGridCells move, int side) =>
            new()
            {
                X = ((ring.X + move.X) % side + side) % side,
                Y = ((ring.Y + move.Y) % side + side) % side,
                Z = ((ring.Z + move.Z) % side + side) % side,
            };
    }

    // The outer grid's move since the last frame that stored its place (RecordSnapBlend), in cells.
    private (int X, int Y, int Z) OuterMove(GpuGridCells cells) =>
        (cells.X - lastOuterCells.X, cells.Y - lastOuterCells.Y, cells.Z - lastOuterCells.Z);

    // THE SNAP BLEND (volume_snap_blend.comp): after the outer grid snaps, its lobes move from the lobes that the last
    // frame showed at each place to the new ones over SnapBlendFrames frames, and then each frame stores the lobes that
    // it shows. A snap during a blend starts a whole blend from the lobes shown at that moment. A frame that resets every
    // history (FrameHistory.PendingFrame.Reset: a camera cut, another camera frame, the first draw of a still), one whose
    // anchor started over (MoveAnchor) and one after a jump of more than one cell show their own lobes, and end a blend.
    private void RecordSnapBlend(FrameContext context, GpuGridCells cells)
    {
        (int dx, int dy, int dz) = OuterMove(cells);
        bool near = Math.Abs(dx) <= 1 && Math.Abs(dy) <= 1 && Math.Abs(dz) <= 1;
        bool kept = snapHistory && near && !context.History.Reset;
        if (!kept)
            snapBlendLeft = 0;
        else if (dx != 0 || dy != 0 || dz != 0)
            snapBlendLeft = SnapBlendFrames;
        if (snapBlendLeft > 0)
        {
            uint word = (uint)(dx + 1) | (uint)(dy + 1) << 2 | (uint)(dz + 1) << 4 | snapBlendLeft << 8;
            Dispatch(context: context, pipeline: snapBlend, index: word, x: WorkGroups(OuterCells), y: 12);
            snapBlendLeft--;
        }
        Dispatch(context: context, pipeline: snapBlend, index: 0, x: WorkGroups(OuterCells), y: 12);
        context.TimeStep("snap blend");
        lastOuterCells = cells;
        snapHistory = true;
    }

    // The far store of the camera's frame's map, once a frame drew it, or null: without the environment map, and before the
    // far store's first face.
    private static GpuImage? FarStoreOf(FrameContext context) =>
        context.Environment is { FarLight: { } far } && far.State.Layout != ImageLayout.Undefined ? far : null;

    // THE BORDER'S PLACES (volume.glsl): reads the far light of the places whose turn it is, one workgroup per place, and
    // moves what each place shows. `moved` is the outer grid's move since the last frame, and `held` whether the places hold
    // that frame's light. A refresh of every face of the far store has a move of one draw (EnvironmentMap.BlendFrames), and
    // then every place reads and shows its light at once. The far store's first draw takes every face, and so does the first
    // draw of another camera frame's map, so no place keeps the light of another map. Without a far store the places stay as
    // they are, and no sweep reads them. Record has placed the barrier on the places' buffer, and RecordBorder the one on the
    // far store.
    private void RecordFarPlaces(FrameContext context, (int X, int Y, int Z) moved, bool held)
    {
        if (context.Environment is not { } map || FarStoreOf(context) is null)
            return;
        context.BeginComputePass(pipeline: farBorder, layout: layouts.VolumeCaptureLayout, passSet: set);
        var push = new VolumeFarBorderPushConstants
        {
            MoveX = moved.X,
            MoveY = moved.Y,
            MoveZ = moved.Z,
            Draw = unchecked((uint)context.Number),
            TurnDraws = held ? map.BlendFrames(context.Scene.CameraMap) : 1,
        };
        context.Vk.CmdPushConstants(
            commandBuffer: context.CommandBuffer,
            layout: layouts.VolumeCaptureLayout,
            stageFlags: ShaderStageFlags.ComputeBit,
            offset: 0,
            size: (uint)sizeof(VolumeFarBorderPushConstants),
            pValues: &push
        );
        context.Vk.CmdDispatch(
            commandBuffer: context.CommandBuffer,
            groupCountX: FarPlaces,
            groupCountY: 1,
            groupCountZ: 1
        );
    }

    // THE FAR LOBES (volume.glsl): writes the far light at the eye that each direction's cone gives each lobe, one workgroup per
    // direction, from the faces of the far store that the environment faces pass drew earlier in the frame and the parts
    // of the others (THE FACES' PARTS). The far store's first draw takes every face, and so does the first draw of another
    // camera frame's map, so every part has a capture of the map that serves the volume. The parts and their end draws
    // live on the GPU alone, so a frame that throws before its submission leaves them as they were. Without a far store, or
    // before the far store's first face, the border is dark: every entry is 0, its w too.
    private void RecordBorder(FrameContext context)
    {
        if (context.Environment is not { } map || FarStoreOf(context) is not { } far)
        {
            Use(context, BufferUse.TransferDestination);
            context.Vk.CmdFillBuffer(
                commandBuffer: context.CommandBuffer,
                dstBuffer: Buffer.Handle,
                dstOffset: BorderLightOffset,
                size: BorderLightBytes,
                data: 0
            );
            return;
        }
        Use(context, BufferUse.ComputeWrite);
        context.Barriers.Image(far, ImageUse.SampledFragmentCompute);
        context.BeginComputePass(pipeline: border, layout: layouts.VolumeCaptureLayout, passSet: set);
        PreparedScene scene = context.Scene;
        var push = new VolumeBorderPushConstants
        {
            Faces = (uint)scene.DrawnFacesOf(scene.CameraMap),
            Draw = unchecked((uint)context.Number),
            BlendFrames = map.BlendFrames(scene.CameraMap),
        };
        context.Vk.CmdPushConstants(
            commandBuffer: context.CommandBuffer,
            layout: layouts.VolumeCaptureLayout,
            stageFlags: ShaderStageFlags.ComputeBit,
            offset: 0,
            size: (uint)sizeof(VolumeBorderPushConstants),
            pValues: &push
        );
        context.Vk.CmdDispatch(
            commandBuffer: context.CommandBuffer,
            groupCountX: Directions,
            groupCountY: (uint)(farPartsPerAxis * farPartsPerAxis),
            groupCountZ: 1
        );
    }

    // Writes the grids of this frame into the buffer's header, the border taps on the first frame and the ring of THE
    // BORDER'S PLACES into their buffer, and clears the words that the frame sums into: the header's counters, the bins, and
    // the bins' looks when the last frame did not zero them.
    private void StartFrame(FrameContext context, ReadOnlySpan<Vector4> grids)
    {
        context.Barriers.Buffer(farPlaces, BufferUse.TransferDestination);
        Use(context, BufferUse.TransferDestination);
        fixed (Vector4* data = grids)
            context.Vk.CmdUpdateBuffer(
                commandBuffer: context.CommandBuffer,
                dstBuffer: Buffer.Handle,
                dstOffset: 0,
                dataSize: Levels * 16,
                pData: data
            );
        if (!borderTapsWritten)
        {
            WriteBorderTaps(context);
            WriteFarLines(context);
            borderTapsWritten = true;
        }
        uint* ring = stackalloc uint[4] { (uint)farRing.X, (uint)farRing.Y, (uint)farRing.Z, 0 };
        context.Vk.CmdUpdateBuffer(
            commandBuffer: context.CommandBuffer,
            dstBuffer: farPlaces.Handle,
            dstOffset: 0,
            dataSize: 16,
            pData: ring
        );
        Clear(CounterOffset, ClearBytes);
        Clear(BinsOffset, BinsBytes + MoversMasksBytes);
        uint* emptyLists = stackalloc uint[8] { 0, 1, 1, 0, 0, 1, 1, 0 };
        context.Vk.CmdUpdateBuffer(
            commandBuffer: context.CommandBuffer,
            dstBuffer: Buffer.Handle,
            dstOffset: MoverListOffset,
            dataSize: 32,
            pData: emptyLists
        );
        if (!looksZero)
            Clear(LooksOffset, LooksBytes);

        void Clear(uint offset, uint bytes) =>
            context.Vk.CmdFillBuffer(
                commandBuffer: context.CommandBuffer,
                dstBuffer: Buffer.Handle,
                dstOffset: offset,
                size: bytes,
                data: 0
            );
    }

    // The sweeps of the first bounce also carry the far light when the border has one (volume.glsl, THE FAR FIELD).
    private void RecordBounces(FrameContext context, bool carriesFar)
    {
        context.Barriers.Buffer(farPlaces, BufferUse.ComputeRead);
        for (uint bouncePass = 0; bouncePass <= 1; bouncePass++)
        {
            string[] steps = BounceSteps[bouncePass];
            Dispatch(context: context, pipeline: prep, index: bouncePass, x: WorkGroups(CellCount), y: Directions);
            context.TimeStep(steps[0]);
            for (int level = Levels - 1; level >= 0; level--)
            {
                Dispatch(
                    context: context,
                    pipeline: carriesFar && bouncePass == 0 ? farSweep : sweep,
                    index: (uint)level,
                    x: Directions,
                    y: 1
                );
                context.TimeStep(steps[1 + Levels - 1 - level]);
            }
            Dispatch(context: context, pipeline: filter, index: bouncePass, x: WorkGroups(CellCount), y: 6);
            context.TimeStep(steps[^1]);
            if (bouncePass == 0)
            {
                Dispatch(context: context, pipeline: bounce, index: 0, x: WorkGroups(CellCount), y: PlanesPerCell);
                context.TimeStep("bounce 1 bounce");
            }
        }
    }

    // The grids of this frame, finest first: each one's low corner in camera-relative meters and its cell width in w,
    // which every pass reads from the buffer's header, and each one's low cell from the anchor, which the capture reads
    // (THE ANCHOR, MoveAnchor). The grids' lattices run through the anchor, and both come from one quotient (GridLowCell),
    // so they name the same lattice point. Returns whether the anchor started over or stepped (MoveAnchor).
    private bool PlaceGrids(FrameContext context, Span<Vector4> grids, Span<GpuGridCells> cells)
    {
        RenderHome home = context.Snapshot.Home;
        Double3 eye = home.Origin + (Double3)context.Scene.Camera.Offset;
        bool renamed = MoveAnchor(eye: eye, home: home);
        Double3 latticeOrigin = anchor - eye;
        for (int level = 0; level < Levels; level++)
        {
            float width = 0.25f * (1 << level);
            int side = SideOf(level);
            float move = snapMoves[level];
            grids[level] = new(
                x: GridOrigin(latticeOrigin: latticeOrigin.X, width: width, side: side, snap: move),
                y: GridOrigin(latticeOrigin: latticeOrigin.Y, width: width, side: side, snap: move),
                z: GridOrigin(latticeOrigin: latticeOrigin.Z, width: width, side: side, snap: move),
                w: width
            );
            cells[level] = new()
            {
                X = (int)GridLowCell(latticeOrigin: latticeOrigin.X, width: width, side: side, snap: move),
                Y = (int)GridLowCell(latticeOrigin: latticeOrigin.Y, width: width, side: side, snap: move),
                Z = (int)GridLowCell(latticeOrigin: latticeOrigin.Z, width: width, side: side, snap: move),
                // A grid's middle lies within half a cell of the camera, so every cell but its outermost layer has a share
                // of 1. The snap switch moves the middle up to a cell further, and then the second layer can fall below 1.
                InnerFrom = move == 0 ? 1 : FadingShell,
            };
        }
        return renamed;
    }

    // THE ANCHOR (#151): a point that the light volume holds from frame to frame in the coordinates of the camera's
    // physics home (RenderHome), through which every grid's lattice runs. The capture computes every coordinate from it,
    // so the capture of a still surface depends on the surface and the lattice alone, not on the eye. The home lies near
    // the camera, so the places in it are exact however far the camera's frame reaches.
    //
    // The anchor starts at the point of the home's 1 m lattice nearest the eye: on the first frame, when the camera
    // changes home, and when the home's origin shifted more than once since the frame before, so that the last shift
    // alone does not say where the anchor went. One shift (a recenter, or a jump of a following frame) takes its move
    // from every coordinate in the home, and the anchor loses it too: the lattice stays fixed to the home's contents.
    // When the eye leaves the box of AnchorReach around the anchor along any axis, the anchor steps by whole meters to
    // the lattice point nearest the eye, so the lattice stays. A place up to AnchorReach plus half the outer grid from
    // the anchor keeps a float step of at most 2 µm.
    //
    // Returns whether the anchor started over or stepped: then every lattice cell has a new name, and the rest cache
    // holds nothing that the frame can use. The snap blend's history (RecordSnapBlend) keeps its lobes across a step,
    // which renames their cells, and loses them when the anchor starts over.
    private bool MoveAnchor(Double3 eye, in RenderHome home)
    {
        bool sameHome = anchored && home.Id == anchorHome;
        bool renamed = false;
        if (sameHome && home.Shifts == anchorShifts + 1)
            anchor -= home.LastShift;
        else if (!sameHome || home.Shifts != anchorShifts)
        {
            anchor = new(Math.Round(eye.X), Math.Round(eye.Y), Math.Round(eye.Z));
            snapHistory = false;
            windowHeld = false;
            renamed = true;
        }
        anchorHome = home.Id;
        anchorShifts = home.Shifts;
        anchored = true;

        Double3 off = eye - anchor;
        if (Math.Abs(off.X) > AnchorReach || Math.Abs(off.Y) > AnchorReach || Math.Abs(off.Z) > AnchorReach)
        {
            var step = new Double3(Math.Round(off.X), Math.Round(off.Y), Math.Round(off.Z));
            anchor += step;
            // An outer cell is 1 m wide, so the step in meters is the change of the cells' names.
            lastOuterCells.X -= (int)step.X;
            lastOuterCells.Y -= (int)step.Y;
            lastOuterCells.Z -= (int)step.Z;
            // A grid's cell is 2^level quarters of a meter wide, so a step of n meters renames its cells by 4n / 2^level.
            for (int level = 0; level < Levels; level++)
            {
                int perMeter = 4 >> level;
                windowCells[level].X -= (int)step.X * perMeter;
                windowCells[level].Y -= (int)step.Y * perMeter;
                windowCells[level].Z -= (int)step.Z * perMeter;
            }
            renamed = true;
        }
        return renamed;
    }

    // Evaluates the lights once per group with paint of each kept plane (volume_shade.frag).
    private void ShadePlanes(FrameContext context)
    {
        context.Barriers.Image(context.Shadows.Image, ImageUse.SampledFragment);
        context.ShadowAtlas?.DeclareSampled(context.Barriers, ImageUse.SampledFragment);
        BeginRaster(context, shading, new(PlaneColumns, PlaneRows));
        context.Vk.CmdDraw(
            commandBuffer: context.CommandBuffer,
            vertexCount: 3,
            instanceCount: 1,
            firstVertex: 0,
            firstInstance: 0
        );
        context.Vk.CmdEndRendering(context.CommandBuffer);
    }

    // Takes the bins and their looks of every captured instance (volume_capture.comp). Without the rest cache, one dispatch
    // over the frame's jobs. With it (THE REST CACHE, LightVolumeRestCache): the cache marks its dirty slots, a dispatch
    // clears them (volume_cache_clear.comp) and a rest capture fills them again; the frame starts from the cache
    // (volume_cache_start.comp); and the frame's capture adds the movers everywhere and the surfaces at rest in the cells
    // that the cache does not give. The jobs of every dispatch share the frame's one job table, and each dispatch counts
    // its workgroups from its own first job.
    private void Capture(
        FrameContext context,
        ReadOnlySpan<Vector4> grids,
        ReadOnlySpan<GpuGridCells> cells,
        bool renamed
    )
    {
        bool cached = UseRestCache;
        restSurfaces.Clear();
        restKeys.Clear();
        int count = 0;
        JobRange frame = CaptureJobsOf(context: context, grids: grids, cells: cells, cached: cached, count: ref count);
        FrameCaptureWorkgroups = frame.Groups;
        JobRange fill = default;
        JobRange check = default;
        if (cached)
        {
            restCache.Mark(cells: cells, renamed: renamed, atRest: CollectionsMarshal.AsSpan(restKeys));
            fill = RestJobsOf(context: context, cells: cells, dirtyOnly: true, count: ref count);
            if (CheckRestCache)
                check = RestJobsOf(context: context, cells: cells, dirtyOnly: false, count: ref count);
        }
        else
            restCache.Forget();
        cells.CopyTo(lastCells);
        HostArray<GpuCaptureJob> table = context.Frame.CaptureJobs;
        table.Write(captureJobs.AsSpan(0, count));
        context.Barriers.Buffer(context.Geometry.VertexBuffer, BufferUse.ComputeRead);
        context.Barriers.Buffer(context.Geometry.IndexBuffer, BufferUse.ComputeRead);
        context.Barriers.Buffer(context.Materials.Buffer, BufferUse.ComputeRead);
        // Every dispatch binds the volume's descriptor set, so each one waits for the volume's clears. The cache's buffers
        // are reached through their addresses alone, so the validation layers do not see their hazards: a barrier goes
        // before each dispatch that writes one.
        Use(context, BufferUse.ComputeWrite);
        var push = new CapturePushConstants { Cache = restCache.Buffer.Address };
        for (int level = 0; level < Levels; level++)
            push.Cells[level] = cells[level];

        if (cached)
        {
            if (restCache.RecordDirtyUpload(context))
            {
                context.Barriers.Buffer(restCache.Buffer, BufferUse.ComputeWrite);
                DispatchCells(context: context, pipeline: cacheClear, push: push);
                context.Barriers.Buffer(restCache.Buffer, BufferUse.ComputeWrite);
                DispatchJobs(context: context, push: RestTargets(push, restCache.Buffer), range: fill, table: table);
            }
            context.Barriers.Buffer(restCache.Buffer, BufferUse.ComputeRead);
            DispatchCells(context: context, pipeline: cacheStart, push: VolumeTargets(push));
            context.Barriers.Buffer(Buffer, BufferUse.ComputeWrite);
        }

        DispatchJobs(context: context, push: VolumeTargets(push), range: frame, table: table);

        if (cached && CheckRestCache)
        {
            GpuBuffer scratch = restCache.RecordScratchClear(context);
            context.Barriers.Buffer(scratch, BufferUse.ComputeWrite);
            DispatchJobs(
                context: context,
                push: RestTargets(push, scratch) with
                {
                    Cache = scratch.Address,
                },
                range: check,
                table: table
            );
        }
    }

    // The push constants of a frame's capture into the volume's words.
    private CapturePushConstants VolumeTargets(in CapturePushConstants push) =>
        push with
        {
            Bins = Buffer.Address + BinsOffset,
            Look = Buffer.Address + LooksOffset,
            Mode = CaptureFrame,
        };

    // The push constants of a rest capture into `cache`, a buffer of the rest cache's layout.
    private static CapturePushConstants RestTargets(in CapturePushConstants push, GpuBuffer cache) =>
        push with
        {
            Bins = cache.Address + LightVolumeRestCache.BinsOffset,
            Look = cache.Address + LightVolumeRestCache.LooksOffset,
            Mode = CaptureRest,
        };

    // Records one dispatch of volume_capture.comp over the jobs of `range` in the frame's job table, or nothing when the
    // range has no workgroup.
    private void DispatchJobs(
        FrameContext context,
        CapturePushConstants push,
        JobRange range,
        HostArray<GpuCaptureJob> table
    )
    {
        if (range.Groups == 0)
            return;
        push.Jobs = table.Buffer.Address + (ulong)(range.First * sizeof(GpuCaptureJob));
        push.JobCount = (uint)range.Count;
        push.Groups = range.Groups;
        context.BeginComputePass(pipeline: capture, layout: layouts.VolumeCaptureLayout, passSet: set);
        Push(context, push);
        (uint x, uint y) = ComputeLimits.Grid(range.Groups);
        context.Vk.CmdDispatch(commandBuffer: context.CommandBuffer, groupCountX: x, groupCountY: y, groupCountZ: 1);
    }

    // Records one dispatch of a rest cache pass with one workgroup per cell of the volume.
    private void DispatchCells(FrameContext context, Pipeline pipeline, CapturePushConstants push)
    {
        context.BeginComputePass(pipeline: pipeline, layout: layouts.VolumeCaptureLayout, passSet: set);
        Push(context, push);
        context.Vk.CmdDispatch(
            commandBuffer: context.CommandBuffer,
            groupCountX: CellCount,
            groupCountY: 1,
            groupCountZ: 1
        );
    }

    private void Push(FrameContext context, CapturePushConstants push) =>
        context.Vk.CmdPushConstants(
            commandBuffer: context.CommandBuffer,
            layout: layouts.VolumeCaptureLayout,
            stageFlags: ShaderStageFlags.ComputeBit,
            offset: 0,
            size: (uint)sizeof(CapturePushConstants),
            pValues: &push
        );

    // A run of jobs in captureJobs, from `First`, and the workgroups of its dispatch.
    private readonly record struct JobRange(int First, int Count, uint Groups);

    // A captured surface at rest of the frame (THE REST CACHE): its job before it names a level, its mesh, its scale, its
    // radius and its place from the anchor.
    private readonly record struct RestSurface(
        GpuCaptureJob Job,
        int Mesh,
        Vector3 Scale,
        float Radius,
        Vector3 FromAnchor
    );

    // Adds the jobs of a rest capture to captureJobs and returns their range: each captured surface at rest on every level
    // whose cells it can write into, with its bins and their look, for the cells of the level's dirty slots, or for the
    // whole grid when `dirtyOnly` is false (the invariant check's fresh capture).
    private JobRange RestJobsOf(FrameContext context, ReadOnlySpan<GpuGridCells> cells, bool dirtyOnly, ref int count)
    {
        int first = count;
        uint groups = 0;
        foreach (RestSurface s in restSurfaces)
        {
            MeshInfo mesh = context.Scene.Meshes[s.Mesh];
            for (int level = 0; level < Levels; level++)
            {
                CellBox target = dirtyOnly
                    ? restCache.DirtyBoxOf(level)
                    : LightVolumeRestCache.GridBoxOf(level, cells[level]);
                float width = 0.25f * (1 << level);
                CellBox reach = LightVolumeRestCache.SurfaceBoxOf(
                    level: level,
                    fromAnchor: s.FromAnchor,
                    radius: s.Radius,
                    reach: CaptureReach
                );
                if (reach.Within(target).IsEmpty)
                    continue;
                (Vector3 low, Vector3 high) = ReachOf(box: target, width: width);
                AddLevelJobs(
                    context: context,
                    instance: s.Job,
                    mesh: mesh,
                    scale: s.Scale,
                    level: level,
                    width: width,
                    takes: PlanesFlag,
                    box: new ReachBox(low: low, high: high),
                    count: ref count,
                    groups: ref groups
                );
            }
        }
        return new(First: first, Count: count - first, Groups: groups);
    }

    // The cells of `level` that the rest cache does not give (volume_rest_cache.glsl, restCacheGives), in its grid: those
    // whose closed box touches the closed box of the next finer grid. A cell `a` spans the finer cells from 2a to 2a + 2,
    // so it touches the finer grid from `finer` to `finer + side` when 2a <= finer + side and 2a + 2 >= finer.
    private static CellBox BandOf(int level, ReadOnlySpan<GpuGridCells> cells)
    {
        GpuGridCells finer = cells[level - 1];
        int side = SideOf(level - 1);
        var band = new CellBox(
            X0: (finer.X - 1) >> 1,
            Y0: (finer.Y - 1) >> 1,
            Z0: (finer.Z - 1) >> 1,
            X1: (finer.X + side) >> 1,
            Y1: (finer.Y + side) >> 1,
            Z1: (finer.Z + side) >> 1
        );
        return band.Within(LightVolumeRestCache.GridBoxOf(level, cells[level]));
    }

    // The cells of `level` inside the next finer grid's inner cells, whose share is 1: the frame's capture writes nothing
    // there (volume_capture.comp, binColumn), and the restriction fills them. A cell `a` holds the finer
    // cells 2a - finer and 2a + 1 - finer of the finer grid, and its inner cells run from InnerFrom to side - 1 - InnerFrom.
    private static CellBox InnerOf(int level, ReadOnlySpan<GpuGridCells> cells)
    {
        GpuGridCells finer = cells[level - 1];
        int from = finer.InnerFrom;
        int last = SideOf(level - 1) - 2 - from;
        return new(
            X0: (finer.X + from + 1) >> 1,
            Y0: (finer.Y + from + 1) >> 1,
            Z0: (finer.Z + from + 1) >> 1,
            X1: (finer.X + last) >> 1,
            Y1: (finer.Y + last) >> 1,
            Z1: (finer.Z + last) >> 1
        );
    }

    // The box that a band job's clusters must reach: the band's cells, `width` meters wide, grown by the reach of a
    // triangle's samples, less the inner cells shrunk by it. A cluster wholly inside the inner cells writes nothing.
    private static ReachBox BandReachOf(CellBox band, CellBox inner, float width)
    {
        (Vector3 low, Vector3 high) = ReachOf(box: band, width: width);
        var shrink = new Vector3(CaptureReach * width);
        return new ReachBox(
            Low: low,
            High: high,
            HoleLow: new Vector3(inner.X0, inner.Y0, inner.Z0) * width + shrink,
            HoleHigh: new Vector3(inner.X1 + 1, inner.Y1 + 1, inner.Z1 + 1) * width - shrink
        );
    }

    // The box that a job's clusters must reach, from Low to High in meters from the anchor, less its hole: a cluster that
    // lies wholly inside the hole, from HoleLow to HoleHigh, writes nothing. A box without a hole has HoleLow above
    // HoleHigh.
    private readonly record struct ReachBox(Vector3 Low, Vector3 High, Vector3 HoleLow, Vector3 HoleHigh)
    {
        public ReachBox(Vector3 low, Vector3 high)
            : this(
                Low: low,
                High: high,
                HoleLow: new Vector3(float.PositiveInfinity),
                HoleHigh: new Vector3(float.NegativeInfinity)
            ) { }
    }

    // The box of the cells of `box`, `width` meters wide, in meters from the anchor, grown by the reach of a triangle's
    // samples past it.
    private static (Vector3 Low, Vector3 High) ReachOf(CellBox box, float width)
    {
        var grow = new Vector3(CaptureReach * width);
        return (
            new Vector3(box.X0, box.Y0, box.Z0) * width - grow,
            new Vector3(box.X1 + 1, box.Y1 + 1, box.Z1 + 1) * width + grow
        );
    }

    // Adds to captureJobs the jobs of each captured instance and level, in instance order, and returns their range: one
    // job per run of the mesh's clusters that reach the level's grid (NextReachingRun), or one job of all its triangles
    // for a mesh without cluster boxes. An instance takes each level that it reaches, from the finest, and each job says
    // what the level takes from it. Its bins and their look stop after the first level that holds it whole:
    // volume_restrict.comp adds that level's bins and looks into every coarser one at the weight 1 (THE PLANES' LOOK in
    // volume.glsl). Every test of a place against a grid runs from the anchor (THE ANCHOR), as the capture does.
    //
    // With the rest cache (`cached`), an instance at rest joins the frame's surfaces at rest, and its jobs write only the
    // cells that the cache does not give (BandFlag): none on the finest level, and on a coarser level the cells that touch
    // the finer grid (BandOf). Its stops stay as they are: past a stop, its samples lie in cells that touch the finer grid.
    // Of those cells, the frame's capture writes nothing in the inner cells (InnerOf), so a job skips the clusters that lie
    // wholly inside them, and an instance that lies wholly inside them takes no job.
    private JobRange CaptureJobsOf(
        FrameContext context,
        ReadOnlySpan<Vector4> grids,
        ReadOnlySpan<GpuGridCells> cells,
        bool cached,
        ref int count
    )
    {
        int first = count;
        uint groups = 0;
        Span<CellBox> bands = stackalloc CellBox[Levels];
        Span<CellBox> inners = stackalloc CellBox[Levels];
        for (int level = 1; level < Levels; level++)
        {
            bands[level] = BandOf(level: level, cells: cells);
            inners[level] = InnerOf(level: level, cells: cells);
        }
        foreach (ref readonly PreparedInstance p in context.Scene.PlacedSpan)
        {
            if (!Captures(p))
                continue;
            MeshInfo mesh = context.Scene.Meshes[p.Mesh];
            var fromAnchor = (p.PositionInHome - anchor).ToVector3();
            GpuCaptureJob instance = InstanceJobOf(context: context, p: p, mesh: mesh, fromAnchor: fromAnchor);
            bool band = cached && p.AtRest;
            // The game can set a bounding radius smaller than the mesh. The cache and the band jobs reach every cell that
            // the mesh can write into, so they take the mesh's own extent when that is larger.
            float radius = MathF.Max(p.Radius, SceneBatcher.MeshExtent(scale: p.Scale, mesh: mesh));
            if (band)
            {
                restSurfaces.Add(
                    new(Job: instance, Mesh: p.Mesh, Scale: p.Scale, Radius: radius, FromAnchor: fromAnchor)
                );
                restKeys.Add(RestKey.Of(job: instance, mesh: p.Mesh, scale: p.Scale, radius: radius));
            }
            uint takes = PlanesFlag;
            for (int level = 0; level < Levels && takes != 0; level++)
            {
                float width = grids[level].W;
                var grid = new Vector4(
                    x: cells[level].X * width,
                    y: cells[level].Y * width,
                    z: cells[level].Z * width,
                    w: width
                );
                int side = SideOf(level);
                if (!ReachesGrid(position: fromAnchor, radius: p.Radius, grid: grid, side: side))
                    continue;
                if (!band)
                {
                    // The grid's box, grown by the reach of a triangle's samples past it.
                    Vector3 low = new Vector3(grid.X, grid.Y, grid.Z) - new Vector3(CaptureReach * grid.W);
                    Vector3 high = low + new Vector3((side + 2 * CaptureReach) * grid.W);
                    AddLevelJobs(
                        context: context,
                        instance: instance,
                        mesh: mesh,
                        scale: p.Scale,
                        level: level,
                        width: width,
                        takes: takes,
                        box: new ReachBox(low: low, high: high),
                        count: ref count,
                        groups: ref groups
                    );
                }
                else if (level > 0)
                {
                    CellBox reach = LightVolumeRestCache.SurfaceBoxOf(
                        level: level,
                        fromAnchor: fromAnchor,
                        radius: radius,
                        reach: CaptureReach
                    );
                    if (!reach.Within(bands[level]).IsEmpty && !reach.LiesIn(inners[level]))
                        AddLevelJobs(
                            context: context,
                            instance: instance,
                            mesh: mesh,
                            scale: p.Scale,
                            level: level,
                            width: width,
                            takes: takes | BandFlag,
                            box: BandReachOf(band: bands[level], inner: inners[level], width: width),
                            count: ref count,
                            groups: ref groups
                        );
                }
                if (InsideGrid(position: fromAnchor, radius: p.Radius, grid: grid, side: side))
                    takes &= ~PlanesFlag;
            }
        }

        return new(First: first, Count: count - first, Groups: groups);
    }

    // Adds the jobs of `instance` on `level`, whose cells are `width` meters wide, with the flags `takes`: one job per run
    // of the clusters of the mesh's level of detail that the level reads (CapturedLevelOf) that reach `box`, or one job of
    // all its triangles for a mesh without cluster boxes.
    private void AddLevelJobs(
        FrameContext context,
        in GpuCaptureJob instance,
        in MeshInfo mesh,
        Vector3 scale,
        int level,
        float width,
        uint takes,
        in ReachBox box,
        ref int count,
        ref uint groups
    )
    {
        int lod = CapturedLevelOf(mesh: mesh, scale: scale, gridLevel: level, cellWidth: width);
        (ulong indices, _) = context.Geometry.AddressesOf(mesh: mesh, level: lod);
        GpuCaptureJob job = instance with { Indices = indices, Level = (uint)level, Flags = instance.Flags | takes };
        ClusterBox[]? clusters = mesh.ClustersOf(lod);
        uint triangles = mesh.RangeOf(lod).IndexCount / 3;
        if (clusters is null)
        {
            AddJob(
                job: job with
                {
                    ClusterWorkgroups = 1,
                },
                first: 0,
                end: triangles,
                count: ref count,
                groups: ref groups
            );
            return;
        }

        (int First, int End) run = (0, 0);
        while (true)
        {
            run = NextReachingRun(
                clusters: clusters,
                row0: job.Row0,
                row1: job.Row1,
                row2: job.Row2,
                box: box,
                from: run.End
            );
            if (run.First == clusters.Length)
                break;
            // Each part of the run whose clusters take the same workgroups is one job.
            for (int part = run.First; part < run.End; )
            {
                uint workgroups = ClusterWorkgroupsOf(cluster: clusters[part], job: job, box: box, width: width);
                int end = part + 1;
                while (
                    end < run.End
                    && ClusterWorkgroupsOf(cluster: clusters[end], job: job, box: box, width: width) == workgroups
                )
                    end++;
                AddJob(
                    job: job with
                    {
                        ClusterWorkgroups = workgroups,
                    },
                    first: (uint)(part * MeshClusters.Triangles),
                    end: Math.Min(triangles, (uint)(end * MeshClusters.Triangles)),
                    count: ref count,
                    groups: ref groups
                );
                part = end;
            }
        }
    }

    // The workgroups that share the columns of `cluster` in `job`, whose box is `box` (WorkgroupsOfCluster), or 1 when
    // the capture does not spread a cluster's columns (SpreadCaptureColumns).
    private uint ClusterWorkgroupsOf(in ClusterBox cluster, in GpuCaptureJob job, in ReachBox box, float width) =>
        SpreadCaptureColumns
            ? WorkgroupsOfCluster(
                cluster: cluster,
                row0: job.Row0,
                row1: job.Row1,
                row2: job.Row2,
                low: box.Low,
                high: box.High,
                width: width
            )
            : 1;

    // Adds `job` for its triangles from `first` to before `end` to the frame's jobs, from the frame's next workgroup: its
    // clusters' workgroups (GpuCaptureJob.ClusterWorkgroups) for each cluster.
    private void AddJob(in GpuCaptureJob job, uint first, uint end, ref int count, ref uint groups)
    {
        if (count == captureJobs.Length)
            Array.Resize(ref captureJobs, count * 2);
        captureJobs[count++] = job with { FirstTriangle = first, EndTriangle = end, FirstGroup = groups };
        groups += (end - first + CaptureGroupSize - 1) / CaptureGroupSize * job.ClusterWorkgroups;
    }

    private static bool Captures(in PreparedInstance p) =>
        (p.Flags & RenderFlags.Visible) != 0 && p.Alpha is not GlassAlpha && Intersects(p.Position, p.Radius);

    /// <summary>
    /// The level of detail of <paramref name="mesh"/> (<see cref="MeshInfo.RangeOf"/>) that the capture reads on grid
    /// level <paramref name="gridLevel"/>, of cells <paramref name="cellWidth"/> meters wide, for an instance of
    /// <paramref name="scale"/>. The finest grid reads 0, the mesh itself. A coarser grid reads the coarsest level whose
    /// error, times the largest scale axis, is at most <see cref="LodErrorShare"/> of the grid level's column width, or 0
    /// when no level is.
    /// </summary>
    internal static int CapturedLevelOf(in MeshInfo mesh, Vector3 scale, int gridLevel, float cellWidth)
    {
        // The bins depend on the triangulation as well as the surface: a triangle's normal picks its facing bin, and its
        // plane picks its height third. So a level within its error can still change which 6 bins a cell keeps, and the
        // reader then opens or closes whole corners. On the finest grid, next to the camera, that showed as hard dark
        // patches that moved on the cabin's seated person (#130).
        if (gridLevel == 0)
            return 0;
        float limit = LodErrorShare * cellWidth / ColumnsPerSide;
        float largest = MathF.Max(MathF.Abs(scale.X), MathF.Max(MathF.Abs(scale.Y), MathF.Abs(scale.Z)));
        ReadOnlySpan<LodRange> lods = mesh.Lods.Span;
        for (int level = lods.Length; level >= 1; level--)
            if (lods[level - 1].Error * largest <= limit)
                return level;
        return 0;
    }

    // The fields of a job that every level of the instance shares: its vertices, its rows, its material and its facts.
    // The rows place the instance at `fromAnchor`, its place from the anchor (THE ANCHOR).
    // CaptureJobsOf adds the indices of the level of detail that a job reads, and AddJob its run of triangles.
    private static GpuCaptureJob InstanceJobOf(
        FrameContext context,
        in PreparedInstance p,
        in MeshInfo mesh,
        Vector3 fromAnchor
    )
    {
        (_, ulong vertices) = context.Geometry.AddressesOf(mesh: mesh, level: 0);
        var job = new GpuCaptureJob
        {
            Vertices = vertices,
            Material = p.Material,
            Flags =
                (p.Scale.X * p.Scale.Y * p.Scale.Z < 0 ? MirroredFlag : 0)
                | (p.AtRest ? AtRestFlag : 0)
                | (OpaqueRuns.InCutoutRun(p.Alpha) ? CutoutFlag : 0),
            HoldsLight = p.HoldsLight ? 1u : 0u,
        };
        (job.Row0, job.Row1, job.Row2) = GpuInstance.RowsOf(fromAnchor, p.Rotation, p.Scale);
        return job;
    }

    /// <summary>
    /// The next run of clusters, from cluster <paramref name="from"/> on, whose boxes reach the box from
    /// <paramref name="low"/> to <paramref name="high"/> once the rows place them: the run's first cluster and the cluster
    /// after its last, or the cluster count twice when no cluster is left that reaches it. A cluster whose box touches the
    /// box reaches it.
    /// </summary>
    internal static (int First, int End) NextReachingRun(
        ReadOnlySpan<ClusterBox> clusters,
        Vector4 row0,
        Vector4 row1,
        Vector4 row2,
        Vector3 low,
        Vector3 high,
        int from
    ) =>
        NextReachingRun(
            clusters: clusters,
            row0: row0,
            row1: row1,
            row2: row2,
            box: new ReachBox(low: low, high: high),
            from: from
        );

    // The next run of clusters that reach `box`, as above, where a cluster that lies wholly inside the box's hole does not
    // reach it.
    private static (int First, int End) NextReachingRun(
        ReadOnlySpan<ClusterBox> clusters,
        Vector4 row0,
        Vector4 row1,
        Vector4 row2,
        in ReachBox box,
        int from
    )
    {
        int first = from;
        while (
            first < clusters.Length && !Reaches(cluster: clusters[first], row0: row0, row1: row1, row2: row2, box: box)
        )
            first++;
        int end = first;
        while (end < clusters.Length && Reaches(cluster: clusters[end], row0: row0, row1: row1, row2: row2, box: box))
            end++;
        return (first, end);
    }

    // Whether the box of the cluster, placed by the rows, reaches `box` and does not lie wholly inside its hole: the
    // placed box of its corners is the placed center plus or minus the half extent through the rows' magnitudes.
    private static bool Reaches(in ClusterBox cluster, Vector4 row0, Vector4 row1, Vector4 row2, in ReachBox box)
    {
        (Vector3 low, Vector3 high) = PlacedBoxOf(cluster: cluster, row0: row0, row1: row1, row2: row2);
        return Vector3.LessThanOrEqualAll(low, box.High)
            && Vector3.GreaterThanOrEqualAll(high, box.Low)
            && !(Vector3.GreaterThanAll(low, box.HoleLow) && Vector3.LessThanAll(high, box.HoleHigh));
    }

    // The box of the cluster's corners once the rows place them: the placed center plus or minus the half extent through
    // the rows' magnitudes.
    private static (Vector3 Low, Vector3 High) PlacedBoxOf(
        in ClusterBox cluster,
        Vector4 row0,
        Vector4 row1,
        Vector4 row2
    )
    {
        Vector3 center = 0.5f * (cluster.Min + cluster.Max);
        Vector3 half = 0.5f * (cluster.Max - cluster.Min);
        var placed = new Vector3(
            Vector3.Dot(row0.AsVector3(), center) + row0.W,
            Vector3.Dot(row1.AsVector3(), center) + row1.W,
            Vector3.Dot(row2.AsVector3(), center) + row2.W
        );
        var reach = new Vector3(
            Vector3.Dot(Vector3.Abs(row0.AsVector3()), half),
            Vector3.Dot(Vector3.Abs(row1.AsVector3()), half),
            Vector3.Dot(Vector3.Abs(row2.AsVector3()), half)
        );
        return (placed - reach, placed + reach);
    }

    private static bool ReachesGrid(Vector3 position, float radius, Vector4 grid, int side)
    {
        float half = side * 0.5f * grid.W;
        var offset = Vector3.Abs(position - new Vector3(grid.X + half, grid.Y + half, grid.Z + half));
        return MathF.Max(offset.X, MathF.Max(offset.Y, offset.Z)) <= half + radius + CaptureReach * grid.W;
    }

    private static bool InsideGrid(Vector3 position, float radius, Vector4 grid, int side)
    {
        float half = side * 0.5f * grid.W;
        var offset = Vector3.Abs(position - new Vector3(grid.X + half, grid.Y + half, grid.Z + half));
        return MathF.Max(offset.X, MathF.Max(offset.Y, offset.Z)) + radius + CaptureReach * grid.W <= half;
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
        context.BindSceneSets(PipelineBindPoint.Graphics, layouts.VolumeShadeLayout);
        Bind(context: context, point: PipelineBindPoint.Graphics, layout: layouts.VolumeShadeLayout, slot: 3);
        context.SetViewport(size);
    }

    private void Dispatch(FrameContext context, Pipeline pipeline, uint index, uint x, uint y)
    {
        Use(context, BufferUse.ComputeWrite);
        DispatchAfterBarrier(context: context, pipeline: pipeline, index: index, x: x, y: y);
    }

    // Records a pass over the buffer whose barrier the caller has placed.
    private void DispatchAfterBarrier(FrameContext context, Pipeline pipeline, uint index, uint x, uint y)
    {
        PipelineLayout layout = layouts.VolumeSweepLayout;
        context.Vk.CmdBindPipeline(context.CommandBuffer, PipelineBindPoint.Compute, pipeline);
        Bind(context: context, point: PipelineBindPoint.Compute, layout: layout, slot: 0);
        VolumeSweepPushConstants push = sweepPush;
        push.Index = index;
        context.Vk.CmdPushConstants(
            commandBuffer: context.CommandBuffer,
            layout: layout,
            stageFlags: ShaderStageFlags.ComputeBit,
            offset: 0,
            size: (uint)sizeof(VolumeSweepPushConstants),
            pValues: &push
        );
        context.Vk.CmdDispatch(commandBuffer: context.CommandBuffer, groupCountX: x, groupCountY: y, groupCountZ: 1);
    }

    // THE MOVERS' BUNDLE (volume_movers.glsl): what the movers do to the taps that the taps' passes listed, by the dispatch
    // arguments that those passes counted. First the lines of each step, then the taps inside a grid, then the border taps.
    private void DispatchMoverTaps(FrameContext context)
    {
        Use(context, BufferUse.ComputeIndirectWrite);
        Bind(context: context, point: PipelineBindPoint.Compute, layout: layouts.VolumeSweepLayout, slot: 0);
        context.Vk.CmdBindPipeline(context.CommandBuffer, PipelineBindPoint.Compute, moverSteps);
        context.Vk.CmdDispatchIndirect(context.CommandBuffer, Buffer.Handle, MoverListOffset);
        context.TimeStep("movers' tap steps");
        Use(context, BufferUse.ComputeIndirectWrite);
        context.Vk.CmdBindPipeline(context.CommandBuffer, PipelineBindPoint.Compute, movers);
        context.Vk.CmdDispatchIndirect(context.CommandBuffer, Buffer.Handle, MoverListOffset);
        context.TimeStep("movers' taps");
        Use(context, BufferUse.ComputeIndirectWrite);
        context.Vk.CmdBindPipeline(context.CommandBuffer, PipelineBindPoint.Compute, moversBorder);
        context.Vk.CmdDispatchIndirect(context.CommandBuffer, Buffer.Handle, MoverListOffset + 16);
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

    // Copies the list of border taps into the buffer, in calls of at most UpdateBytes. The buffer must be a transfer
    // destination.
    // Writes the line of each part of each far cone (THE TURNED LINES): x and y its sweep's shifts, z its share of the
    // cone's solid angle.
    private void WriteFarLines(FrameContext context)
    {
        Vector4* lines = stackalloc Vector4[farLines.Length];
        for (int i = 0; i < farLines.Length; i++)
            lines[i] = new(x: farLines[i].ShiftU, y: farLines[i].ShiftV, z: farLines[i].Share, w: 0);
        context.Vk.CmdUpdateBuffer(
            commandBuffer: context.CommandBuffer,
            dstBuffer: Buffer.Handle,
            dstOffset: FarLinesOffset,
            dataSize: FarLinesBytes,
            pData: lines
        );
    }

    private void WriteBorderTaps(FrameContext context)
    {
        const int perCall = UpdateBytes / sizeof(uint);
        fixed (uint* data = BorderTapList)
            for (int start = 0; start < BorderTapList.Length; start += perCall)
            {
                int count = Math.Min(perCall, BorderTapList.Length - start);
                context.Vk.CmdUpdateBuffer(
                    commandBuffer: context.CommandBuffer,
                    dstBuffer: Buffer.Handle,
                    dstOffset: BorderTapsOffset + (ulong)start * sizeof(uint),
                    dataSize: (ulong)count * sizeof(uint),
                    pData: data + start
                );
            }
    }

    private void Use(FrameContext context, BufferUse usage)
    {
        context.Barriers.Buffer(Buffer, usage);
        context.Barriers.Flush(context.Vk, context.CommandBuffer);
    }

    public override void Dispose()
    {
        Buffer.Dispose();
        farPlaces?.Dispose();
        restCache?.Dispose();
    }
}
