using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Silk.NET.Vulkan;
using Silk.NET.Vulkan.Extensions.KHR;

namespace Tertius.Rendering;

/// <summary>
/// One instance of the ray scene as the probe shaders read it (ray_hit.glsl, RayInstance), 144 bytes: where a ray's hit
/// finds its triangle, its material and its facts. The custom index of the instance's entry in the top level names it.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GpuRayInstance
{
    /// <summary>The bits of <see cref="Flags"/>.</summary>
    public const uint HoldsLightFlag = 1;
    public const uint CutoutFlag = 2;
    public const uint TwoSidedFlag = 4;

    /// <summary>
    /// The bits of <see cref="Flags"/> that give the mode of <see cref="Hemisphere"/>, as w of
    /// <see cref="GpuInstance.Hemisphere"/> does: up along it, or away from it. Neither bit mixes the sky and the ground
    /// evenly.
    /// </summary>
    public const uint HemisphereAlongFlag = 8;
    public const uint HemisphereAwayFlag = 16;

    /// <summary>
    /// The instance is new, or its mesh deforms (#258): the light that any ray finds on it is new, so a history that holds
    /// it must follow it quickly (screen_probe_temporal.comp, THE MOTION).
    /// </summary>
    public const uint MovedFlag = 32;

    /// <summary>The rows of the camera-relative world-from-mesh matrix, as <see cref="GpuInstance"/> holds them.</summary>
    public Vector4 Row0;
    public Vector4 Row1;
    public Vector4 Row2;

    /// <summary>The device address of the mesh's first index, and of its first vertex.</summary>
    public ulong Indices;
    public ulong Vertices;

    /// <summary>1 / scale², by which the normals transform, as in <see cref="GpuInstance.InverseScaleSquared"/>.</summary>
    public Vector3 InverseScaleSquared;
    public uint Material;
    public uint Flags;

    /// <summary>
    /// The hemisphere ambient light's up, as xyz of <see cref="GpuInstance.Hemisphere"/>: a direction, or the
    /// camera-relative point that up leads away from. The flags give which. A probe's ray that leaves the ray scene reads
    /// the hemisphere by the up of the probe's own instance (issue #229).
    /// </summary>
    public Vector3 Hemisphere;

    /// <summary>
    /// The rows of the instance's step back (<see cref="StepBack"/>): the map from a point's camera-relative place of this
    /// frame to its place of the last frame. A probe's ray finds new light where its hit stepped back apart from its own
    /// surface (#258, THE MOVED HITS in screen_probe_trace.comp). A moved instance holds <see cref="StepBack.None"/>.
    /// </summary>
    public Vector4 BackRow0;
    public Vector4 BackRow1;
    public Vector4 BackRow2;
}

/// <summary>An instance of the top level as Vulkan reads it: VkAccelerationStructureInstanceKHR, 64 bytes.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GpuTopInstance
{
    public Vector4 Row0;
    public Vector4 Row1;
    public Vector4 Row2;

    /// <summary>Bits 0 to 23 the custom index, bits 24 to 31 the mask.</summary>
    public uint CustomIndexAndMask;

    /// <summary>Bits 0 to 23 the binding table offset, bits 24 to 31 the instance flags.</summary>
    public uint OffsetAndFlags;
    public ulong Reference;
}

/// <summary>
/// The ray scene of the screen probes (issue #223): the acceleration structures that the probe rays trace. Each static
/// mesh gets one bottom level, built once when an instance first uses it. Each posed or deformed copy gets one bottom
/// level in every frame, after the deform pass writes its vertices, so movers keep their bounce light. One top level per
/// frame holds every placed instance that draws, but glass, with its camera-relative rows, as the G-buffer draws it.
/// </summary>
/// <remarks>
/// <para>
/// The pass also writes the frame's table of <see cref="GpuRayInstance"/>, whose entry i the top level's instance of
/// custom index i names. A hit reads its triangle through the table's addresses (ray_hit.glsl), and its material from the
/// frame's material buffer.
/// </para>
/// <para>
/// Per-frame resources (the top level, its instances, the table, the deformed bottom levels and the scratch) belong to
/// the frame slot, whose fence the renderer waits for before it records the slot again, so the pass reuses them then.
/// </para>
/// </remarks>
internal sealed unsafe class RayScenePass : RenderPass
{
    /// <summary>
    /// The half side, in m, of the box around the eye in which the batch keeps the lights off the screen
    /// (<see cref="KeepsLight"/>). The rays that trace the ray scene, the reflection rays and the probes' rays, hit surfaces
    /// off the screen near the camera, so the lights that reach those surfaces must stay in the frame. 9.5 m, the half side
    /// of the box that the light volume kept its lights for before its removal (issue #226).
    /// </summary>
    public const float KeptLightHalfSide = 9.5f;

    /// <summary>
    /// Whether the batcher keeps a light for the hits of the rays that trace the ray scene: whether its reach sphere, at
    /// camera-relative <paramref name="center"/> with <paramref name="radius"/> in m, comes within
    /// <see cref="KeptLightHalfSide"/> of the eye along every axis.
    /// </summary>
    public static bool KeepsLight(Vector3 center, float radius) =>
        MathF.Max(MathF.Abs(center.X), MathF.Max(MathF.Abs(center.Y), MathF.Abs(center.Z)))
        <= KeptLightHalfSide + radius;

    /// <summary>The alignment of every scratch region, at least the spec's largest minAccelerationStructureScratchOffsetAlignment.</summary>
    private const ulong ScratchAlignment = 256;

    /// <summary>
    /// The instance mask's bit of a drawn instance (<see cref="RenderFlags.Visible"/>), which the probes' rays see. The
    /// same bit is in ray_hit.glsl.
    /// </summary>
    private const uint SeenMask = 1;

    /// <summary>
    /// The instance mask's bit of a shadow caster (<see cref="RenderFlags.CastsShadow"/>), which the shadow rays see, as the
    /// shadow maps draw only the casters. The same bit is in ray_hit.glsl.
    /// </summary>
    private const uint CasterMask = 2;

    private readonly VulkanDevice device;
    private readonly DeviceAllocator allocator;
    private readonly KhrAccelerationStructure api;

    /// <summary>The bottom level of each static mesh that the pass has built or updated.</summary>
    private readonly Dictionary<int, StaticLevel> statics = [];

    /// <summary>
    /// The bottom levels of rebased meshes that a frame replaced, under that frame's number. The frames before it may
    /// still read them, so each one waits until its frame has finished.
    /// </summary>
    private readonly DeferredReleases retired = new();
    private readonly Slot[] slots;

    /// <summary>The static meshes whose new bottom level this frame builds.</summary>
    private readonly List<int> pendingStatics = [];

    /// <summary>The rebased static meshes whose bottom level this frame updates in place from their new vertices.</summary>
    private readonly List<int> pendingUpdates = [];

    public RayScenePass(VulkanDevice device, DeviceAllocator allocator, int framesInFlight)
    {
        this.device = device;
        this.allocator = allocator;
        api =
            device.AccelerationStructures
            ?? throw new NotSupportedException($"{device.DeviceName} has no hardware ray queries.");
        slots = new Slot[framesInFlight];
        for (int i = 0; i < slots.Length; i++)
            slots[i] = new Slot();
    }

    public override string Name => "ray scene";

    /// <summary>The device address of this frame's top level, after <see cref="Record"/>.</summary>
    public ulong TopLevel { get; private set; }

    /// <summary>The device address of this frame's table of <see cref="GpuRayInstance"/>, after <see cref="Prepare"/>.</summary>
    public ulong Instances { get; private set; }

    /// <summary>How many instances this frame's top level holds.</summary>
    public int InstanceCount { get; private set; }

    /// <summary>The bottom levels of the static meshes that the pass has built.</summary>
    public int StaticLevels => statics.Count;

    /// <summary>How many bottom levels of static meshes the pass has recorded builds of.</summary>
    public int StaticBuilds { get; private set; }

    /// <summary>How many times the pass has recorded an update of the bottom level of a rebased mesh in place.</summary>
    public int StaticUpdates { get; private set; }

    /// <summary>
    /// Whether a rebase builds a new bottom level of the mesh, without <see cref="BuildAccelerationStructureFlagsKHR.AllowUpdateBitKhr"/>,
    /// instead of updating the old one in place. A control of the update's trace quality. It applies from the next
    /// rebase on, also to a level built before it was set.
    /// </summary>
    public bool RebuildsRebasedLevels { get; set; }

    /// <summary>
    /// The ray scene's record of the placed instance <paramref name="p"/>, whose mesh's level 0 lies at
    /// <paramref name="geometry"/>: its rows, its geometry, its material, its flags and its hemisphere.
    /// <paramref name="cutout"/> says whether <paramref name="p"/> is in a cutout run. A null <paramref name="back"/> marks it moved.
    /// </summary>
    private static GpuRayInstance RayInstanceOf(
        in PreparedInstance p,
        (ulong Indices, ulong Vertices) geometry,
        bool cutout,
        StepBack? back
    )
    {
        (Vector4 row0, Vector4 row1, Vector4 row2) = GpuInstance.RowsOf(p.Translation, p.Rotation, p.Scale);
        uint flags =
            (p.HoldsLight ? GpuRayInstance.HoldsLightFlag : 0)
            | (cutout ? GpuRayInstance.CutoutFlag : 0)
            | (p.TwoSided ? GpuRayInstance.TwoSidedFlag : 0)
            | (back is null ? GpuRayInstance.MovedFlag : 0);
        Vector4 hemisphere = GpuInstance.HemisphereOf(p.Position, p.Hemisphere);
        flags |= hemisphere.W switch
        {
            1 => GpuRayInstance.HemisphereAlongFlag,
            2 => GpuRayInstance.HemisphereAwayFlag,
            _ => 0,
        };
        return new GpuRayInstance
        {
            Row0 = row0,
            Row1 = row1,
            Row2 = row2,
            Indices = geometry.Indices,
            Vertices = geometry.Vertices,
            InverseScaleSquared = new(
                1f / (p.Scale.X * p.Scale.X),
                1f / (p.Scale.Y * p.Scale.Y),
                1f / (p.Scale.Z * p.Scale.Z)
            ),
            Material = p.Material,
            Flags = flags,
            Hemisphere = new(hemisphere.X, hemisphere.Y, hemisphere.Z),
            BackRow0 = (back ?? StepBack.None).Row0,
            BackRow1 = (back ?? StepBack.None).Row1,
            BackRow2 = (back ?? StepBack.None).Row2,
        };
    }

    /// <summary>
    /// The step back of <paramref name="p"/> since the last frame, or null for a new instance or a deformed mesh, whose light
    /// any ray finds new (#258, <see cref="StepBack"/>).
    /// </summary>
    private static StepBack? StepBackOf(in PreparedInstance p, PreparedScene scene) =>
        scene.IsDeformed(p.Mesh)
            ? null
            : scene
                .Motions[p.PlacedIndex]
                .StepBackSinceLastFrame(GpuInstance.RowsOf(p.Translation, p.Rotation, p.Scale), scene.PreviousView.Eye);

    public override void Prepare(FrameContext context)
    {
        Slot slot = slots[context.Frame.Index];
        PreparedScene scene = context.Scene;
        ReadOnlySpan<PreparedInstance> placed = scene.PlacedSpan;
        ReadOnlySpan<MeshInfo> meshes = scene.Meshes;
        // The renderer waited for the slot's fence, so every frame up to the slot's last submitted one has finished. A
        // retried frame keeps its number, so the levels that it retired wait for its submission.
        retired.Collect(context.Frame.Number);
        slot.Rays.Clear();
        slot.Tops.Clear();
        slot.Deformed.Clear();
        pendingStatics.Clear();
        pendingUpdates.Clear();
        foreach (ref readonly PreparedInstance p in placed)
        {
            if (!Traces(p))
                continue;
            MeshInfo mesh = meshes[p.Mesh];
            if (mesh.IndexCount == 0)
                continue;
            bool cutout = OpaqueRuns.InCutoutRun(p.Alpha);
            GpuRayInstance ray = RayInstanceOf(
                p: p,
                geometry: context.Geometry.AddressesOf(mesh: mesh),
                cutout: cutout,
                back: StepBackOf(p, scene)
            );
            slot.Rays.Add(ray);
            // Culling stays off: the shaders read each hit's side themselves, and a back-face hit returns black.
            uint instanceFlags = 1u | (cutout ? 8u : 4u);
            int deformed = -1;
            if (scene.IsDeformed(p.Mesh))
            {
                deformed = slot.Deformed.Count;
                slot.Deformed.Add(p.Mesh);
            }
            else if (!pendingStatics.Contains(p.Mesh) && !pendingUpdates.Contains(p.Mesh))
                PlanStatic(mesh: p.Mesh, anchor: mesh.Anchor, frame: context.Number);
            slot.Tops.Add(
                (
                    new GpuTopInstance
                    {
                        Row0 = ray.Row0,
                        Row1 = ray.Row1,
                        Row2 = ray.Row2,
                        CustomIndexAndMask = (uint)(slot.Rays.Count - 1) | (MaskOf(p) << 24),
                        OffsetAndFlags = instanceFlags << 24,
                    },
                    p.Mesh,
                    deformed
                )
            );
        }

        InstanceCount = slot.Tops.Count;
        (GpuBuffer table, _) = slot.EnsureHostBuffers(device, allocator, Math.Max(InstanceCount, 1));
        CollectionsMarshal.AsSpan(slot.Rays).CopyTo(new Span<GpuRayInstance>(table.Mapped, slot.Rays.Count));
        Instances = table.Address;
    }

    public override void Record(FrameContext context)
    {
        Slot slot = slots[context.Frame.Index];
        PreparedScene scene = context.Scene;
        context.Barriers.Flush(context.Vk, context.CommandBuffer);
        // Every write before the pass (the uploads, the deform pass) becomes visible to the builds.
        Barrier(
            context: context,
            sourceStage: PipelineStageFlags2.AllCommandsBit,
            sourceAccess: AccessFlags2.MemoryWriteBit,
            targetStage: PipelineStageFlags2.AccelerationStructureBuildBitKhr,
            targetAccess: AccessFlags2.AccelerationStructureReadBitKhr
                | AccessFlags2.AccelerationStructureWriteBitKhr
                | AccessFlags2.ShaderReadBit
        );
        BuildBottomLevels(context, slot, scene);
        context.TimeStep("bottom levels");
        Barrier(
            context: context,
            sourceStage: PipelineStageFlags2.AccelerationStructureBuildBitKhr,
            sourceAccess: AccessFlags2.AccelerationStructureWriteBitKhr,
            targetStage: PipelineStageFlags2.AccelerationStructureBuildBitKhr,
            // The top level reads the bottom levels and writes the scratch that their builds wrote.
            targetAccess: AccessFlags2.AccelerationStructureReadBitKhr | AccessFlags2.AccelerationStructureWriteBitKhr
        );
        BuildTopLevel(context, slot);
        Barrier(
            context: context,
            sourceStage: PipelineStageFlags2.AccelerationStructureBuildBitKhr,
            sourceAccess: AccessFlags2.AccelerationStructureWriteBitKhr,
            targetStage: PipelineStageFlags2.ComputeShaderBit,
            targetAccess: AccessFlags2.AccelerationStructureReadBitKhr | AccessFlags2.ShaderReadBit
        );
    }

    /// <summary>
    /// Plans this frame's work on the bottom level of static mesh <paramref name="mesh"/>, whose vertices lie relative to
    /// <paramref name="anchor"/>. A level that holds them needs none. A mesh with no level gets a new one. A level built
    /// from another anchor, before a rebase of the mesh (#97), is updated in place from the new vertices (#374). A rebase
    /// only moves every vertex by one vector, so the update keeps the tree's shape and its trace. A level built without
    /// <see cref="BuildAccelerationStructureFlagsKHR.AllowUpdateBitKhr"/>, or any level under <see cref="RebuildsRebasedLevels"/>, goes to the retired levels under frame
    /// <paramref name="frame"/>, which the pass destroys when that frame has finished, and the mesh gets a new level.
    /// </summary>
    private void PlanStatic(int mesh, Double3? anchor, long frame)
    {
        if (!statics.TryGetValue(mesh, out StaticLevel built))
        {
            pendingStatics.Add(mesh);
            return;
        }
        if (built.Anchor == anchor)
            return;
        if (built.Updatable && !RebuildsRebasedLevels)
        {
            pendingUpdates.Add(mesh);
            return;
        }
        retired.Retire(new Retirement(this, built.Level), frame);
        statics.Remove(mesh);
        pendingStatics.Add(mesh);
    }

    /// <summary>Whether the probe rays see an instance: it draws, and it is no glass, which lets light through.</summary>
    private static bool Traces(in PreparedInstance p) => MaskOf(p) != 0 && p.Alpha is not GlassAlpha;

    private static uint MaskOf(in PreparedInstance p) =>
        ((p.Flags & RenderFlags.Visible) != 0 ? SeenMask : 0) | (p.CastsShadow ? CasterMask : 0);

    private void BuildBottomLevels(FrameContext context, Slot slot, PreparedScene scene)
    {
        ReadOnlySpan<MeshInfo> meshes = scene.Meshes;
        int newStatics = pendingStatics.Count;
        int updates = pendingUpdates.Count;
        int builds = newStatics + updates + slot.Deformed.Count;
        if (builds == 0)
        {
            ResolveReferences(slot);
            return;
        }

        var geometries = new AccelerationStructureGeometryKHR[builds];
        var infos = new AccelerationStructureBuildGeometryInfoKHR[builds];
        var ranges = new AccelerationStructureBuildRangeInfoKHR[builds];
        ulong[] scratchSizes = new ulong[builds];
        var targets = new Level[builds];
        (BuildKind Kind, int Mesh)[] work =
        [
            .. pendingStatics.Select(mesh => (BuildKind.NewStatic, mesh)),
            .. pendingUpdates.Select(mesh => (BuildKind.Update, mesh)),
            .. slot.Deformed.Select(mesh => (BuildKind.Deformed, mesh)),
        ];
        for (int i = 0; i < builds; i++)
        {
            (BuildKind kind, int mesh) = work[i];
            MeshInfo info = meshes[mesh];
            (ulong indices, ulong vertices) = context.Geometry.AddressesOf(mesh: info);
            geometries[i] = TrianglesOf(info, indices, vertices);
            infos[i] = new AccelerationStructureBuildGeometryInfoKHR
            {
                SType = StructureType.AccelerationStructureBuildGeometryInfoKhr,
                Type = AccelerationStructureTypeKHR.BottomLevelKhr,
                Flags = FlagsOf(kind, info),
                Mode =
                    kind == BuildKind.Update
                        ? BuildAccelerationStructureModeKHR.UpdateKhr
                        : BuildAccelerationStructureModeKHR.BuildKhr,
                GeometryCount = 1,
            };
            uint primitives = info.IndexCount / 3;
            ranges[i] = new AccelerationStructureBuildRangeInfoKHR { PrimitiveCount = primitives };
            AccelerationStructureBuildSizesInfoKHR sizes = SizesOf(ref infos[i], ref geometries[i], primitives);
            scratchSizes[i] = kind == BuildKind.Update ? sizes.UpdateScratchSize : sizes.BuildScratchSize;
            targets[i] = kind switch
            {
                BuildKind.NewStatic => NewStaticLevel(mesh: mesh, info: info, size: sizes.AccelerationStructureSize),
                BuildKind.Update => UpdatedLevel(mesh: mesh, info: info),
                BuildKind.Deformed => slot.DeformedLevel(
                    this,
                    i - newStatics - updates,
                    sizes.AccelerationStructureSize
                ),
            };
        }

        ulong scratch = slot.EnsureScratch(
            device: device,
            allocator: allocator,
            size: scratchSizes.Aggregate(0ul, (total, size) => total + Align(size)),
            alignment: ScratchAlignment
        );
        fixed (AccelerationStructureGeometryKHR* geometryPointer = geometries)
        fixed (AccelerationStructureBuildGeometryInfoKHR* infoPointer = infos)
        fixed (AccelerationStructureBuildRangeInfoKHR* rangePointer = ranges)
        {
            AccelerationStructureBuildRangeInfoKHR** rangePointers =
                stackalloc AccelerationStructureBuildRangeInfoKHR*[builds];
            ulong offset = 0;
            for (int i = 0; i < builds; i++)
            {
                infoPointer[i].PGeometries = geometryPointer + i;
                infoPointer[i].DstAccelerationStructure = targets[i].Handle;
                // An update writes the level in place. The barrier before the builds waits for every earlier command,
                // so the frames before it have finished tracing the old level.
                if (infoPointer[i].Mode == BuildAccelerationStructureModeKHR.UpdateKhr)
                    infoPointer[i].SrcAccelerationStructure = targets[i].Handle;
                infoPointer[i].ScratchData = new DeviceOrHostAddressKHR { DeviceAddress = scratch + offset };
                offset += Align(scratchSizes[i]);
                rangePointers[i] = rangePointer + i;
            }

            api.CmdBuildAccelerationStructures(
                commandBuffer: context.CommandBuffer,
                infoCount: (uint)builds,
                pInfos: infoPointer,
                ppBuildRangeInfos: rangePointers
            );
        }

        ResolveReferences(slot);
    }

    /// <summary>The kinds of the bottom-level work of a frame, in the order of the frame's builds.</summary>
    private enum BuildKind
    {
        NewStatic,
        Update,
        Deformed,
    }

    /// <summary>
    /// Whether a new level of <paramref name="info"/>'s mesh is built so that a rebase can update it in place: the mesh is
    /// anchored, and <see cref="RebuildsRebasedLevels"/> is off.
    /// </summary>
    private bool UpdatesAtRebase(in MeshInfo info) => info.Anchor is not null && !RebuildsRebasedLevels;

    /// <summary>
    /// The build flags of bottom-level work of <paramref name="kind"/> on <paramref name="info"/>'s mesh. A static level
    /// prefers a fast trace, and one that a rebase updates allows the update, whose flags must be those of the level's
    /// build. A deformed copy, built anew in every frame, prefers a fast build.
    /// </summary>
    private BuildAccelerationStructureFlagsKHR FlagsOf(BuildKind kind, in MeshInfo info) =>
        kind switch
        {
            BuildKind.NewStatic when UpdatesAtRebase(info) => BuildAccelerationStructureFlagsKHR.PreferFastTraceBitKhr
                | BuildAccelerationStructureFlagsKHR.AllowUpdateBitKhr,
            BuildKind.NewStatic => BuildAccelerationStructureFlagsKHR.PreferFastTraceBitKhr,
            BuildKind.Update => BuildAccelerationStructureFlagsKHR.PreferFastTraceBitKhr
                | BuildAccelerationStructureFlagsKHR.AllowUpdateBitKhr,
            BuildKind.Deformed => BuildAccelerationStructureFlagsKHR.PreferFastBuildBitKhr,
        };

    /// <summary>
    /// A new static level of <paramref name="mesh"/>, of <paramref name="size"/> bytes, which the pass keeps with the
    /// anchor of the mesh's vertices.
    /// </summary>
    private Level NewStaticLevel(int mesh, in MeshInfo info, ulong size)
    {
        Level level = CreateLevel(size, AccelerationStructureTypeKHR.BottomLevelKhr, $"static level {mesh}");
        statics[mesh] = new(level, info.Anchor, Updatable: UpdatesAtRebase(info));
        StaticBuilds++;
        return level;
    }

    /// <summary>The static level of <paramref name="mesh"/>, which an update moves to the anchor of the mesh's new vertices.</summary>
    private Level UpdatedLevel(int mesh, in MeshInfo info)
    {
        StaticLevel built = statics[mesh];
        statics[mesh] = built with { Anchor = info.Anchor };
        StaticUpdates++;
        return built.Level;
    }

    /// <summary>Fills each top-level instance's reference with the address of its bottom level.</summary>
    private void ResolveReferences(Slot slot)
    {
        (_, GpuBuffer topBuffer) = slot.EnsureHostBuffers(device, allocator, Math.Max(slot.Tops.Count, 1));
        var tops = new Span<GpuTopInstance>(topBuffer.Mapped, slot.Tops.Count);
        for (int i = 0; i < slot.Tops.Count; i++)
        {
            (GpuTopInstance top, int mesh, int deformed) = slot.Tops[i];
            top.Reference = deformed >= 0 ? slot.DeformedLevels[deformed].Address : statics[mesh].Level.Address;
            tops[i] = top;
        }
    }

    private void BuildTopLevel(FrameContext context, Slot slot)
    {
        uint count = (uint)slot.Tops.Count;
        (_, GpuBuffer topBuffer) = slot.EnsureHostBuffers(device, allocator, Math.Max(slot.Tops.Count, 1));
        var geometry = new AccelerationStructureGeometryKHR
        {
            SType = StructureType.AccelerationStructureGeometryKhr,
            GeometryType = GeometryTypeKHR.InstancesKhr,
            Geometry = new AccelerationStructureGeometryDataKHR
            {
                Instances = new AccelerationStructureGeometryInstancesDataKHR
                {
                    SType = StructureType.AccelerationStructureGeometryInstancesDataKhr,
                    ArrayOfPointers = false,
                    Data = new DeviceOrHostAddressConstKHR { DeviceAddress = topBuffer.Address },
                },
            },
        };
        var info = new AccelerationStructureBuildGeometryInfoKHR
        {
            SType = StructureType.AccelerationStructureBuildGeometryInfoKhr,
            Type = AccelerationStructureTypeKHR.TopLevelKhr,
            Flags = BuildAccelerationStructureFlagsKHR.PreferFastTraceBitKhr,
            Mode = BuildAccelerationStructureModeKHR.BuildKhr,
            GeometryCount = 1,
        };
        AccelerationStructureBuildSizesInfoKHR sizes = SizesOf(ref info, ref geometry, count);
        Level top = slot.TopLevel(this, sizes.AccelerationStructureSize);
        ulong scratch = slot.EnsureScratch(
            device: device,
            allocator: allocator,
            size: Align(sizes.BuildScratchSize),
            alignment: ScratchAlignment
        );
        info.PGeometries = &geometry;
        info.DstAccelerationStructure = top.Handle;
        info.ScratchData = new DeviceOrHostAddressKHR { DeviceAddress = scratch };
        var range = new AccelerationStructureBuildRangeInfoKHR { PrimitiveCount = count };
        AccelerationStructureBuildRangeInfoKHR* rangePointer = &range;
        api.CmdBuildAccelerationStructures(
            commandBuffer: context.CommandBuffer,
            infoCount: 1,
            pInfos: &info,
            ppBuildRangeInfos: &rangePointer
        );
        TopLevel = top.Address;
    }

    private static AccelerationStructureGeometryKHR TrianglesOf(in MeshInfo mesh, ulong indices, ulong vertices) =>
        new()
        {
            SType = StructureType.AccelerationStructureGeometryKhr,
            GeometryType = GeometryTypeKHR.TrianglesKhr,
            // Opaque: a cutout instance turns it off with its instance flag, and its rays test the texels.
            Flags = GeometryFlagsKHR.OpaqueBitKhr,
            Geometry = new AccelerationStructureGeometryDataKHR
            {
                Triangles = new AccelerationStructureGeometryTrianglesDataKHR
                {
                    SType = StructureType.AccelerationStructureGeometryTrianglesDataKhr,
                    VertexFormat = Format.R32G32B32Sfloat,
                    VertexData = new DeviceOrHostAddressConstKHR { DeviceAddress = vertices },
                    VertexStride = (ulong)Unsafe.SizeOf<GpuVertex>(),
                    MaxVertex = Math.Max(mesh.VertexCount, 1) - 1,
                    IndexType = IndexType.Uint32,
                    IndexData = new DeviceOrHostAddressConstKHR { DeviceAddress = indices },
                },
            },
        };

    private AccelerationStructureBuildSizesInfoKHR SizesOf(
        ref AccelerationStructureBuildGeometryInfoKHR info,
        ref AccelerationStructureGeometryKHR geometry,
        uint primitives
    )
    {
        var sizes = new AccelerationStructureBuildSizesInfoKHR
        {
            SType = StructureType.AccelerationStructureBuildSizesInfoKhr,
        };
        fixed (AccelerationStructureGeometryKHR* g = &geometry)
        fixed (AccelerationStructureBuildGeometryInfoKHR* i = &info)
        {
            i->PGeometries = g;
            api.GetAccelerationStructureBuildSizes(
                device: device.Device,
                buildType: AccelerationStructureBuildTypeKHR.DeviceKhr,
                pBuildInfo: i,
                pMaxPrimitiveCounts: &primitives,
                pSizeInfo: &sizes
            );
            i->PGeometries = null;
        }

        return sizes;
    }

    private static ulong Align(ulong size) => (size + ScratchAlignment - 1) / ScratchAlignment * ScratchAlignment;

    private static void Barrier(
        FrameContext context,
        PipelineStageFlags2 sourceStage,
        AccessFlags2 sourceAccess,
        PipelineStageFlags2 targetStage,
        AccessFlags2 targetAccess
    )
    {
        var barrier = new MemoryBarrier2
        {
            SType = StructureType.MemoryBarrier2,
            SrcStageMask = sourceStage,
            SrcAccessMask = sourceAccess,
            DstStageMask = targetStage,
            DstAccessMask = targetAccess,
        };
        var dependency = new DependencyInfo
        {
            SType = StructureType.DependencyInfo,
            MemoryBarrierCount = 1,
            PMemoryBarriers = &barrier,
        };
        context.Vk.CmdPipelineBarrier2(context.CommandBuffer, &dependency);
    }

    /// <summary>A new acceleration structure of <paramref name="size"/> bytes in a buffer of its own.</summary>
    private Level CreateLevel(ulong size, AccelerationStructureTypeKHR type, string name)
    {
        var buffer = GpuBuffer.Create(
            device: device,
            allocator: allocator,
            size: Math.Max(size, 256),
            usage: BufferUsageFlags.AccelerationStructureStorageBitKhr | BufferUsageFlags.ShaderDeviceAddressBit,
            memoryUsage: MemoryUsage.GpuOnly,
            name: name
        );
        var create = new AccelerationStructureCreateInfoKHR
        {
            SType = StructureType.AccelerationStructureCreateInfoKhr,
            Buffer = buffer.Handle,
            Size = size,
            Type = type,
        };
        api.CreateAccelerationStructure(
                device: device.Device,
                pCreateInfo: &create,
                pAllocator: null,
                pAccelerationStructure: out AccelerationStructureKHR handle
            )
            .Check("vkCreateAccelerationStructureKHR");
        var addressInfo = new AccelerationStructureDeviceAddressInfoKHR
        {
            SType = StructureType.AccelerationStructureDeviceAddressInfoKhr,
            AccelerationStructure = handle,
        };
        ulong address = api.GetAccelerationStructureDeviceAddress(device.Device, &addressInfo);
        return new Level(Handle: handle, Buffer: buffer, Size: size, Address: address);
    }

    private void Destroy(Level level)
    {
        api.DestroyAccelerationStructure(device.Device, level.Handle, null);
        level.Buffer.Dispose();
    }

    public override void Dispose()
    {
        foreach (StaticLevel built in statics.Values)
            Destroy(built.Level);
        statics.Clear();
        retired.Dispose();
        foreach (Slot slot in slots)
            slot.Dispose(this);
    }

    /// <summary>One acceleration structure, the buffer that holds it, its size in bytes and its device address.</summary>
    private sealed record Level(AccelerationStructureKHR Handle, GpuBuffer Buffer, ulong Size, ulong Address);

    /// <summary>
    /// The bottom level of a static mesh, with the anchor of the mesh's vertices that it holds (<see cref="MeshInfo.Anchor"/>),
    /// and whether it was built with <see cref="BuildAccelerationStructureFlagsKHR.AllowUpdateBitKhr"/>, so that a rebase
    /// updates it in place.
    /// </summary>
    private readonly record struct StaticLevel(Level Level, Double3? Anchor, bool Updatable);

    /// <summary>A retired bottom level, which the pass destroys when <see cref="DeferredReleases"/> releases it.</summary>
    private sealed class Retirement(RayScenePass pass, Level level) : IDisposable
    {
        public void Dispose() => pass.Destroy(level);
    }

    /// <summary>The resources of one frame slot.</summary>
    private sealed class Slot
    {
        public readonly List<GpuRayInstance> Rays = [];
        public readonly List<(GpuTopInstance Top, int Mesh, int Deformed)> Tops = [];
        public readonly List<int> Deformed = [];
        public readonly List<Level> DeformedLevels = [];
        public GpuBuffer? RayTable { get; private set; }
        public GpuBuffer? TopBuffer { get; private set; }
        private GpuBuffer? scratch;
        private Level? top;
        private int capacity;

        /// <summary>The ray table and the top level's instances, grown to hold at least <paramref name="count"/> instances.</summary>
        public (GpuBuffer Table, GpuBuffer Tops) EnsureHostBuffers(
            VulkanDevice device,
            DeviceAllocator allocator,
            int count
        )
        {
            if (count <= capacity && RayTable is { } table && TopBuffer is { } tops)
                return (table, tops);
            RayTable?.Dispose();
            TopBuffer?.Dispose();
            capacity = Math.Max(count, capacity * 2);
            RayTable = GpuBuffer.Create(
                device: device,
                allocator: allocator,
                size: (ulong)(capacity * Unsafe.SizeOf<GpuRayInstance>()),
                usage: BufferUsageFlags.StorageBufferBit | BufferUsageFlags.ShaderDeviceAddressBit,
                memoryUsage: MemoryUsage.Upload,
                name: "ray instances"
            );
            TopBuffer = GpuBuffer.Create(
                device: device,
                allocator: allocator,
                size: (ulong)(capacity * Unsafe.SizeOf<GpuTopInstance>()),
                usage: BufferUsageFlags.AccelerationStructureBuildInputReadOnlyBitKhr
                    | BufferUsageFlags.ShaderDeviceAddressBit,
                memoryUsage: MemoryUsage.Upload,
                name: "top level instances"
            );
            return (RayTable, TopBuffer);
        }

        /// <summary>The address of a scratch region of at least <paramref name="size"/> bytes, aligned to <paramref name="alignment"/>.</summary>
        public ulong EnsureScratch(VulkanDevice device, DeviceAllocator allocator, ulong size, ulong alignment)
        {
            if (scratch is null || scratch.Size < size + alignment)
            {
                scratch?.Dispose();
                scratch = GpuBuffer.Create(
                    device: device,
                    allocator: allocator,
                    size: Math.Max(size + alignment, (scratch?.Size ?? 0) * 2),
                    usage: BufferUsageFlags.StorageBufferBit | BufferUsageFlags.ShaderDeviceAddressBit,
                    memoryUsage: MemoryUsage.GpuOnly,
                    name: "ray scene scratch"
                );
            }

            return (scratch.Address + alignment - 1) / alignment * alignment;
        }

        public Level DeformedLevel(RayScenePass pass, int index, ulong size)
        {
            while (DeformedLevels.Count <= index)
                DeformedLevels.Add(
                    pass.CreateLevel(size, AccelerationStructureTypeKHR.BottomLevelKhr, "deformed level")
                );
            if (DeformedLevels[index].Size < size)
            {
                pass.Destroy(DeformedLevels[index]);
                DeformedLevels[index] = pass.CreateLevel(
                    size * 3 / 2,
                    AccelerationStructureTypeKHR.BottomLevelKhr,
                    "deformed level"
                );
            }

            return DeformedLevels[index];
        }

        public Level TopLevel(RayScenePass pass, ulong size)
        {
            if (top is null || top.Size < size)
            {
                if (top is not null)
                    pass.Destroy(top);
                top = pass.CreateLevel(
                    Math.Max(size, (top?.Size ?? 0) * 2),
                    AccelerationStructureTypeKHR.TopLevelKhr,
                    "top level"
                );
            }

            return top;
        }

        public void Dispose(RayScenePass pass)
        {
            foreach (Level level in DeformedLevels)
                pass.Destroy(level);
            DeformedLevels.Clear();
            if (top is not null)
                pass.Destroy(top);
            RayTable?.Dispose();
            TopBuffer?.Dispose();
            scratch?.Dispose();
        }
    }
}
