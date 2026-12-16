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
    /// The instance is new or has no invertible step back (#258, #403): the light that any ray finds on it is new, so a
    /// history that holds it must follow it quickly (screen_probe_temporal.comp, THE MOTION).
    /// </summary>
    public const uint MovedFlag = 32;

    /// <summary>
    /// The instance's mesh deforms this frame (#403): its vertices move by a small limb-swing margin beyond its rigid
    /// root's <see cref="BackRow0"/> step back (THE MOVED HITS in screen_probe_trace.comp).
    /// </summary>
    public const uint DeformedFlag = 64;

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
/// mesh group gets one cached bottom level, built once when first used. Each posed or deformed group caches one bottom
/// level per frame slot, skipping builds when unchanged and refitting with UpdateKhr while pose drift stays small. One
/// top level per frame holds every placed instance that draws, except glass, with its camera-relative rows.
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
/// <para>
/// A static level counts as built once the frame that recorded its build is submitted (<see cref="Drew"/>). A level of a
/// frame that threw before its submission was never built, so the next frame destroys it and builds the mesh again
/// (#368, ARCHITECTURE.md, "A frame that throws").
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

    /// <summary>
    /// The bottom level of each static geometry group that the pass has recorded a build of, keyed by its exact member
    /// meshes, anchors and relative transforms, with whether the frame of the build was submitted.
    /// </summary>
    private readonly Dictionary<GroupKey, StaticLevel> statics = [with(GroupKeyComparer.Instance)];
    private readonly Dictionary<EntityStaticKey, GroupKey> entityStaticKeys = [];

    /// <summary>
    /// The bottom levels of rebased or replaced static groups that a frame retired, under that frame's number. The frames
    /// before it may still read them, so each one waits until its frame has finished.
    /// </summary>
    private readonly DeferredReleases retired = new();
    private readonly Slot[] slots;
    private readonly List<PendingStaticBuild> pendingStatics = [];
    private readonly HashSet<GroupKey> pendingKeys = [with(GroupKeyComparer.Instance)];
    private readonly List<GroupKey> staleKeys = [];
    private readonly List<EntityStaticKey> staleEntityKeys = [];
    private readonly Dictionary<MergeBucketKey, (int Head, int Tail)> bucketRanges = [];
    private readonly List<int> bucketHeads = [];
    private readonly List<int> nextMember = [];
    private readonly List<int> memberScratch = [];
    private readonly List<GeometrySpec> specScratch = [];
    private readonly List<GroupMember> keyMemberScratch = [];
    private readonly List<DeformedMember> deformedMemberScratch = [];
    private readonly List<Vector4> poseScratch = [];
    private Slot? activeSlot;
    private AccelerationStructureGeometryKHR[] buildGeometries = [];
    private AccelerationStructureBuildGeometryInfoKHR[] buildInfos = [];
    private AccelerationStructureBuildRangeInfoKHR[] buildRanges = [];
    private int[] buildGeomOffsets = [];
    private ulong[] buildScratchSizes = [];
    private Level[] buildTargets = [];
    private uint[] buildPrimCounts = [];
    private readonly bool shadows;
    private readonly ulong staticScratchBudget;

    /// <param name="shadows">
    /// True under <see cref="RendererOptions.RayShadows"/>: the pass writes the addresses of the frame's top level and
    /// table into <see cref="GpuFrameConstants.RayScene"/>, where every shader that shadows a cascaded light with a ray reads
    /// them (#325).
    /// </param>
    /// <param name="staticScratchBudget">
    /// Byte limit on the one-frame scratch buffer shared across static bottom-level build batches (#393).
    /// </param>
    public RayScenePass(
        VulkanDevice device,
        DeviceAllocator allocator,
        int framesInFlight,
        bool shadows,
        ulong staticScratchBudget
    )
    {
        ArgumentOutOfRangeException.ThrowIfZero(staticScratchBudget);
        this.device = device;
        this.allocator = allocator;
        this.shadows = shadows;
        this.staticScratchBudget = staticScratchBudget;
        api =
            device.AccelerationStructures
            ?? throw new NotSupportedException($"{device.DeviceName} has no hardware ray queries.");
        slots = new Slot[framesInFlight];
        for (int i = 0; i < slots.Length; i++)
            slots[i] = new Slot();
    }

    public override string Name => "ray scene";

    /// <summary>The device address of this frame's top level, after <see cref="Prepare"/>, which allocates it.</summary>
    public ulong TopLevel { get; private set; }

    /// <summary>The device address of this frame's table of <see cref="GpuRayInstance"/>, after <see cref="Prepare"/>.</summary>
    public ulong Instances { get; private set; }

    /// <summary>How many instances this frame's top level holds.</summary>
    public int InstanceCount { get; private set; }

    /// <summary>The bottom levels of the static meshes that the pass has recorded a build of.</summary>
    public int StaticLevels => statics.Count;

    /// <summary>The bytes of build scratch that the pass holds over its frame slots. A test hook.</summary>
    public ulong ScratchBytes => slots.Aggregate(0ul, (sum, slot) => sum + slot.ScratchBytes);

    /// <summary>The deformed bottom-level builds or updates recorded in the last prepared frame. A test hook.</summary>
    internal int LastDeformedBuilds { get; private set; }

    /// <summary>The in-place UpdateKhr deformed bottom-level refits recorded in the last prepared frame. A test hook.</summary>
    internal int LastDeformedUpdates { get; private set; }

    /// <summary>The persistent deformed bottom levels cached across all frame slots. A test hook.</summary>
    internal int CachedDeformedLevels => slots.Sum(slot => slot.DeformedCache.Count);

    /// <summary>
    /// The ray scene's record of the placed instance <paramref name="p"/>, whose mesh's level 0 lies at
    /// <paramref name="geometry"/>: its rows, its geometry, its material, its flags and its hemisphere.
    /// <paramref name="cutout"/> says whether <paramref name="p"/> is in a cutout run, <paramref name="deformed"/>
    /// whether its mesh deforms this frame, and a null <paramref name="back"/> marks it moved.
    /// </summary>
    private static GpuRayInstance RayInstanceOf(
        in PreparedInstance p,
        (Vector4 Row0, Vector4 Row1, Vector4 Row2) rows,
        (ulong Indices, ulong Vertices) geometry,
        bool cutout,
        bool deformed,
        StepBack? back
    )
    {
        uint flags =
            (p.HoldsLight ? GpuRayInstance.HoldsLightFlag : 0)
            | (cutout ? GpuRayInstance.CutoutFlag : 0)
            | (p.TwoSided ? GpuRayInstance.TwoSidedFlag : 0)
            | (back is null ? GpuRayInstance.MovedFlag : 0)
            | (deformed ? GpuRayInstance.DeformedFlag : 0);
        Vector4 hemisphere = GpuInstance.HemisphereOf(p.Position, p.Hemisphere);
        flags |= hemisphere.W switch
        {
            1 => GpuRayInstance.HemisphereAlongFlag,
            2 => GpuRayInstance.HemisphereAwayFlag,
            _ => 0,
        };
        return new GpuRayInstance
        {
            Row0 = rows.Row0,
            Row1 = rows.Row1,
            Row2 = rows.Row2,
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
    /// The step back of <paramref name="p"/>'s rigid root since the last frame, or null for a new instance or one whose
    /// transform does not invert (#258, #403, <see cref="StepBack"/>).
    /// </summary>
    private static StepBack? StepBackOf(
        in PreparedInstance p,
        (Vector4 Row0, Vector4 Row1, Vector4 Row2) rows,
        PreparedScene scene
    ) => scene.Motions[p.PlacedIndex].StepBackSinceLastFrame(rows, scene.PreviousView.Eye);

    public override void Prepare(FrameContext context)
    {
        Slot slot = slots[context.Frame.Index];
        activeSlot = slot;
        // The renderer has waited for the slot's fence, so the commands of its last frame are done.
        slot.ReleaseRetired();
        PreparedScene scene = context.Scene;
        // The renderer waited for the slot's fence, so every frame up to the slot's last submitted one has finished. A
        // retried frame keeps its number, so the levels that it retired wait for its submission.
        retired.Collect(context.Frame.Number);

        slot.Rays.Clear();
        slot.Tops.Clear();
        slot.Deformed.Clear();
        slot.DeformedGeometries.Clear();
        slot.DirtyDeformed.Clear();
        slot.DeformedOccurrences.Clear();
        pendingStatics.Clear();
        pendingKeys.Clear();
        CollectPlacedInstances(context: context, slot: slot, scene: scene);

        LastDeformedBuilds = slot.Deformed.Count;
        int deformedUpdates = 0;
        foreach (DeformedBuild build in slot.Deformed)
            if (build.IsUpdate)
                deformedUpdates++;
        LastDeformedUpdates = deformedUpdates;
        InstanceCount = slot.Tops.Count;
        (GpuBuffer table, _) = slot.EnsureHostBuffers(device, allocator);
        CollectionsMarshal.AsSpan(slot.Rays).CopyTo(new Span<GpuRayInstance>(table.Mapped, slot.Rays.Count));
        Instances = table.Address;
        // Here and not in Record, so that the frame constants, which every shading pass reads, hold the top level's address.
        TopLevel = PrepareTopLevel(slot).Address;
        if (shadows)
            context.Scene.Constants.RayScene = new UInt4(
                X: (uint)TopLevel,
                Y: (uint)(TopLevel >> 32),
                Z: (uint)Instances,
                W: (uint)(Instances >> 32)
            );
    }

    private void CollectPlacedInstances(FrameContext context, Slot slot, PreparedScene scene)
    {
        ReadOnlySpan<PreparedInstance> placed = scene.PlacedSpan;
        ReadOnlySpan<MeshInfo> meshes = scene.Meshes;
        DeformedMeshes deformedMeshes = scene.Deformed;
        slot.Collected.Clear();

        foreach (ref readonly PreparedInstance p in placed)
        {
            if (!Traces(p))
                continue;
            MeshInfo mesh = meshes[p.Mesh];
            if (mesh.IndexCount == 0)
                continue;
            bool cutout = OpaqueRuns.InCutoutRun(p.Alpha);
            bool isDeformed = deformedMeshes.IsDeformed(p.Mesh);
            int sourceMesh = deformedMeshes.SourceOf(p.Mesh);
            Double3? anchor = meshes[sourceMesh].Anchor;
            (Vector4 Row0, Vector4 Row1, Vector4 Row2) rows = GpuInstance.RowsOf(p.Translation, p.Rotation, p.Scale);
            GpuRayInstance ray = RayInstanceOf(
                p: p,
                rows: rows,
                geometry: context.Geometry.AddressesOf(mesh: mesh),
                cutout: cutout,
                deformed: isDeformed,
                back: StepBackOf(p: p, rows: rows, scene: scene)
            );
            slot.Collected.Add(
                new CollectedItem(
                    Mesh: p.Mesh,
                    SourceMesh: sourceMesh,
                    Part: p.Part,
                    Anchor: anchor,
                    Entity: p.Entity,
                    OriginInHome: OriginInHomeOf(p: p, anchor: anchor),
                    Rotation: p.Rotation,
                    Scale: p.Scale,
                    Row0: rows.Row0,
                    Row1: rows.Row1,
                    Row2: rows.Row2,
                    Mask: MaskOf(p),
                    Cutout: cutout,
                    Deformed: isDeformed,
                    Ray: ray
                )
            );
        }

        EmitMerged(slot: slot, scene: scene, frame: context.Number);
        RetireStaleStatics(meshes: meshes, frame: context.Number);
        slot.RetireStaleDeformed(pass: this, meshes: meshes);
    }

    /// <summary>
    /// Groups collected primitives into per-entity multi-geometry BLAS instances (#15): deformed primitives sharing
    /// (Mask, Cutout, Row0..2) merge with no transform data (M1); static primitives sharing (Entity, Mask, Cutout) merge
    /// with zero transform data when every member shares one transform (M1) or with per-geometry 3×4 transforms relative
    /// to member 0 (M2), falling back to single-member instances when entity is default or member 0 is non-invertible.
    /// </summary>
    private void EmitMerged(Slot slot, PreparedScene scene, long frame)
    {
        bucketRanges.Clear();
        bucketHeads.Clear();
        nextMember.Clear();

        for (int i = 0; i < slot.Collected.Count; i++)
        {
            nextMember.Add(-1);
            MergeBucketKey bucket = BucketFor(item: slot.Collected[i], index: i);
            if (!bucketRanges.TryGetValue(bucket, out (int Head, int Tail) range))
            {
                bucketRanges[bucket] = (Head: i, Tail: i);
                bucketHeads.Add(i);
            }
            else
            {
                nextMember[range.Tail] = i;
                bucketRanges[bucket] = (range.Head, Tail: i);
            }
        }

        foreach (int head in bucketHeads)
        {
            memberScratch.Clear();
            for (int cursor = head; cursor >= 0; cursor = nextMember[cursor])
                memberScratch.Add(cursor);
            EmitGroup(slot: slot, scene: scene, members: memberScratch, frame: frame);
        }
    }

    private void EmitGroup(Slot slot, PreparedScene scene, List<int> members, long frame)
    {
        CollectedItem first = slot.Collected[members[0]];
        if (members.Count == 1)
        {
            EmitSingleMember(slot: slot, scene: scene, item: first, frame: frame);
            return;
        }

        bool needsEntityTransforms = !first.Deformed && !AllShareTransform(slot.Collected, members);
        Matrix4x4 invH0 = Matrix4x4.Identity;
        if (needsEntityTransforms)
        {
            (Vector4 h0, Vector4 h1, Vector4 h2) = GpuInstance.RowsOf(Vector3.Zero, first.Rotation, first.Scale);
            if (InvertLinear(GpuMotion.MatrixOf(h0, h1, h2)) is not { } inverse)
            {
                foreach (int idx in members)
                    EmitSingleMember(slot: slot, scene: scene, item: slot.Collected[idx], frame: frame);
                return;
            }
            invH0 = inverse;
        }

        int baseRayIndex = slot.Rays.Count;
        CollectGroupGeometries(
            slot: slot,
            first: first,
            members: members,
            needsEntityTransforms: needsEntityTransforms,
            invH0: invH0
        );
        EmitResolvedGroup(
            slot: slot,
            scene: scene,
            first: first,
            specs: CollectionsMarshal.AsSpan(specScratch),
            members: CollectionsMarshal.AsSpan(keyMemberScratch),
            deformedMembers: CollectionsMarshal.AsSpan(deformedMemberScratch),
            baseRayIndex: baseRayIndex,
            hasTransforms: needsEntityTransforms,
            frame: frame
        );
    }

    private void CollectGroupGeometries(
        Slot slot,
        in CollectedItem first,
        List<int> members,
        bool needsEntityTransforms,
        in Matrix4x4 invH0
    )
    {
        specScratch.Clear();
        keyMemberScratch.Clear();
        deformedMemberScratch.Clear();
        for (int g = 0; g < members.Count; g++)
        {
            CollectedItem member = slot.Collected[members[g]];
            slot.Rays.Add(member.Ray);
            bool hasTransform = needsEntityTransforms && g > 0 && !SameTransform(first, member);
            GpuTransform3x4 localXform = hasTransform
                ? RelativeTransform(first: first, member: member, invH0: invH0)
                : default;
            specScratch.Add(new GeometrySpec(Mesh: member.Mesh, HasTransform: hasTransform, Transform: localXform));
            keyMemberScratch.Add(
                new GroupMember(
                    Mesh: member.Mesh,
                    Anchor: member.Anchor,
                    HasTransform: hasTransform,
                    Row0: localXform.Row0,
                    Row1: localXform.Row1,
                    Row2: localXform.Row2
                )
            );
            if (first.Deformed)
                deformedMemberScratch.Add(
                    new DeformedMember(Part: member.Part, SourceMesh: member.SourceMesh, Anchor: member.Anchor)
                );
        }
    }

    private void EmitSingleMember(Slot slot, PreparedScene scene, in CollectedItem item, long frame)
    {
        int rayIndex = slot.Rays.Count;
        slot.Rays.Add(item.Ray);
        GeometrySpec singleSpec = new(Mesh: item.Mesh, HasTransform: false, Transform: default);
        GroupMember singleMember = new(
            Mesh: item.Mesh,
            Anchor: item.Anchor,
            HasTransform: false,
            Row0: default,
            Row1: default,
            Row2: default
        );
        DeformedMember singleDeformed = new(Part: item.Part, SourceMesh: item.SourceMesh, Anchor: item.Anchor);
        EmitResolvedGroup(
            slot: slot,
            scene: scene,
            first: item,
            specs: MemoryMarshal.CreateReadOnlySpan(ref singleSpec, 1),
            members: MemoryMarshal.CreateReadOnlySpan(ref singleMember, 1),
            deformedMembers: MemoryMarshal.CreateReadOnlySpan(ref singleDeformed, 1),
            baseRayIndex: rayIndex,
            hasTransforms: false,
            frame: frame
        );
    }

    private void EmitResolvedGroup(
        Slot slot,
        PreparedScene scene,
        in CollectedItem first,
        ReadOnlySpan<GeometrySpec> specs,
        ReadOnlySpan<GroupMember> members,
        ReadOnlySpan<DeformedMember> deformedMembers,
        int baseRayIndex,
        bool hasTransforms,
        long frame
    )
    {
        // Culling stays off: the shaders read each hit's side themselves, and a back-face hit returns black.
        uint instanceFlags = 1u | (first.Cutout ? 8u : 4u);
        int deformed = -1;
        ulong staticAddress;
        GroupKey? pendingStaticKey = null;
        if (first.Deformed)
        {
            (staticAddress, deformed) = ResolveDeformedGroup(
                slot: slot,
                scene: scene,
                first: first,
                specs: specs,
                deformedMembers: deformedMembers
            );
        }
        else
        {
            (staticAddress, pendingStaticKey) = ResolveStaticGroup(
                entity: first.Entity,
                mask: first.Mask,
                cutout: first.Cutout,
                members: members,
                specs: specs,
                hasTransforms: hasTransforms,
                frame: frame
            );
        }

        slot.Tops.Add(
            new TopEntry(
                Top: new GpuTopInstance
                {
                    Row0 = first.Row0,
                    Row1 = first.Row1,
                    Row2 = first.Row2,
                    CustomIndexAndMask = (uint)baseRayIndex | (first.Mask << 24),
                    OffsetAndFlags = instanceFlags << 24,
                },
                StaticAddress: staticAddress,
                PendingStaticKey: pendingStaticKey,
                Deformed: deformed
            )
        );
    }

    private (ulong CachedAddress, int BuildIndex) ResolveDeformedGroup(
        Slot slot,
        PreparedScene scene,
        in CollectedItem first,
        ReadOnlySpan<GeometrySpec> specs,
        ReadOnlySpan<DeformedMember> deformedMembers
    )
    {
        DeformedMeshes deformedMeshes = scene.Deformed;
        ReadOnlySpan<MeshInfo> meshes = scene.Meshes;
        poseScratch.Clear();
        for (int g = 0; g < specs.Length; g++)
            poseScratch.AddRange(deformedMeshes.PoseOf(specs[g].Mesh));
        ReadOnlySpan<Vector4> currentPoses = CollectionsMarshal.AsSpan(poseScratch);

        var occKey = new DeformedOccurrenceKey(
            Entity: first.Entity,
            Mask: first.Mask,
            Cutout: first.Cutout,
            FirstPart: deformedMembers[0].Part,
            FirstSourceMesh: deformedMembers[0].SourceMesh
        );
        int occurrence = slot.DeformedOccurrences.TryGetValue(occKey, out int existingOcc) ? existingOcc + 1 : 0;
        slot.DeformedOccurrences[occKey] = occurrence;

        var lookupKey = new DeformedLookupKey(
            entity: first.Entity,
            mask: first.Mask,
            cutout: first.Cutout,
            occurrence: occurrence,
            members: deformedMembers
        );
        Dictionary<DeformedGroupKey, CachedDeformedLevel>.AlternateLookup<DeformedLookupKey> lookup =
            slot.DeformedCache.GetAlternateLookup<DeformedLookupKey>();

        if (lookup.TryGetValue(lookupKey, out DeformedGroupKey? cachedKey, out CachedDeformedLevel? entry))
        {
            if (
                entry.Submitted
                && entry.Level is { } level
                && !cachedKey.HasRebasedMember(meshes)
                && entry.ClassifyPose(currentPoses, maxUpdateDriftSq: 1.5f) is var match
                && match != DeformedPoseMatch.Mismatch
            )
            {
                entry.LastUsedRun = slot.RunCount;
                if (match == DeformedPoseMatch.Same)
                    return (CachedAddress: level.Address, BuildIndex: -1);

                return (
                    CachedAddress: 0,
                    BuildIndex: QueueDeformedBuild(
                        slot: slot,
                        target: entry,
                        poses: currentPoses,
                        specs: specs,
                        isUpdate: match == DeformedPoseMatch.Refit
                    )
                );
            }

            if (entry.Level is { } oldLevel)
                Destroy(oldLevel);
            slot.DeformedCache.Remove(cachedKey);
        }

        var fresh = new CachedDeformedLevel { LastUsedRun = slot.RunCount };
        slot.DeformedCache[new DeformedGroupKey(lookupKey)] = fresh;
        return (
            CachedAddress: 0,
            BuildIndex: QueueDeformedBuild(
                slot: slot,
                target: fresh,
                poses: currentPoses,
                specs: specs,
                isUpdate: false
            )
        );
    }

    private static int QueueDeformedBuild(
        Slot slot,
        CachedDeformedLevel target,
        ReadOnlySpan<Vector4> poses,
        ReadOnlySpan<GeometrySpec> specs,
        bool isUpdate
    )
    {
        target.StagePoses(poses, fullBuild: !isUpdate);
        slot.DirtyDeformed.Add(target);
        int buildIndex = slot.Deformed.Count;
        int start = slot.DeformedGeometries.Count;
        slot.DeformedGeometries.AddRange(specs);
        slot.Deformed.Add(new DeformedBuild(Start: start, Count: specs.Length, Target: target, IsUpdate: isUpdate));
        return buildIndex;
    }

    /// <summary>
    /// Resolves a static geometry group against the submitted cache or this frame's pending builds without allocating on
    /// steady-state cache hits.
    /// </summary>
    private (ulong StaticAddress, GroupKey? PendingStaticKey) ResolveStaticGroup(
        Entity entity,
        uint mask,
        bool cutout,
        ReadOnlySpan<GroupMember> members,
        ReadOnlySpan<GeometrySpec> specs,
        bool hasTransforms,
        long frame
    )
    {
        EntityStaticKey? entityKey =
            hasTransforms && entity != default ? new EntityStaticKey(entity, mask, cutout) : null;
        Dictionary<GroupKey, StaticLevel>.AlternateLookup<ReadOnlySpan<GroupMember>> staticsLookup =
            statics.GetAlternateLookup<ReadOnlySpan<GroupMember>>();
        if (staticsLookup.TryGetValue(members, out GroupKey? cachedKey, out StaticLevel built))
        {
            if (built.Submitted)
            {
                statics[cachedKey] = built with { LastUsedFrame = frame };
                if (entityKey is { } refreshKey)
                    entityStaticKeys[refreshKey] = cachedKey;
                return (StaticAddress: built.Level.Address, PendingStaticKey: null);
            }
            Destroy(built.Level);
            statics.Remove(cachedKey);
        }

        if (
            entityKey is { } lookupEntityKey
            && ResolveTolerantStaticGroup(lookupEntityKey, members, frame) is { } tolAddress
        )
            return (StaticAddress: tolAddress, PendingStaticKey: null);

        HashSet<GroupKey>.AlternateLookup<ReadOnlySpan<GroupMember>> pendingLookup = pendingKeys.GetAlternateLookup<
            ReadOnlySpan<GroupMember>
        >();
        if (pendingLookup.TryGetValue(members, out GroupKey? existingPending))
            return (StaticAddress: 0, PendingStaticKey: existingPending);

        var key = new GroupKey(members);
        pendingKeys.Add(key);
        pendingStatics.Add(
            new PendingStaticBuild(
                Key: key,
                Geometries: specs.ToArray(),
                HasTransforms: hasTransforms,
                EntityKey: entityKey
            )
        );
        return (StaticAddress: 0, PendingStaticKey: key);
    }

    private ulong? ResolveTolerantStaticGroup(EntityStaticKey entityKey, ReadOnlySpan<GroupMember> members, long frame)
    {
        if (
            entityStaticKeys.TryGetValue(entityKey, out GroupKey? tolKey)
            && statics.TryGetValue(tolKey, out StaticLevel tolBuilt)
            && tolBuilt.Submitted
            && tolKey.MatchesWithinTolerance(members)
        )
        {
            statics[tolKey] = tolBuilt with { LastUsedFrame = frame };
            return tolBuilt.Level.Address;
        }
        return null;
    }

    private static MergeBucketKey BucketFor(in CollectedItem item, int index)
    {
        if (item.Deformed)
            return new MergeBucketKey(
                Mask: item.Mask,
                Cutout: item.Cutout,
                Deformed: true,
                Entity: item.Entity,
                Row0: item.Row0,
                Row1: item.Row1,
                Row2: item.Row2,
                FallbackIndex: item.Entity == default ? index + 1 : 0
            );
        return new MergeBucketKey(
            Mask: item.Mask,
            Cutout: item.Cutout,
            Deformed: false,
            Entity: item.Entity,
            Row0: default,
            Row1: default,
            Row2: default,
            FallbackIndex: item.Entity == default ? index + 1 : 0
        );
    }

    private static bool AllShareTransform(List<CollectedItem> collected, List<int> members)
    {
        CollectedItem first = collected[members[0]];
        for (int i = 1; i < members.Count; i++)
            if (!SameTransform(first, collected[members[i]]))
                return false;
        return true;
    }

    private static bool SameTransform(in CollectedItem a, in CollectedItem b) =>
        a.OriginInHome == b.OriginInHome && a.Rotation == b.Rotation && a.Scale == b.Scale;

    private static GpuTransform3x4 RelativeTransform(
        in CollectedItem first,
        in CollectedItem member,
        in Matrix4x4 invH0
    )
    {
        var localPos = (member.OriginInHome - first.OriginInHome).ToVector3();
        (Vector4 r0, Vector4 r1, Vector4 r2) = GpuInstance.RowsOf(localPos, member.Rotation, member.Scale);
        var local = Matrix4x4.Multiply(invH0, GpuMotion.MatrixOf(r0, r1, r2));
        return new GpuTransform3x4
        {
            Row0 = new(x: local.M11, y: local.M12, z: local.M13, w: local.M14),
            Row1 = new(x: local.M21, y: local.M22, z: local.M23, w: local.M24),
            Row2 = new(x: local.M31, y: local.M32, z: local.M33, w: local.M34),
        };
    }

    private static Double3 OriginInHomeOf(in PreparedInstance p, Double3? anchor)
    {
        if (anchor is not { } a)
            return p.PositionInHome;
        (Vector4 r0, Vector4 r1, Vector4 r2) = GpuInstance.RowsOf(Vector3.Zero, p.Rotation, p.Scale);
        return p.PositionInHome + SceneBatcher.Turned(row0: r0, row1: r1, row2: r2, v: a);
    }

    private static Matrix4x4? InvertLinear(in Matrix4x4 m)
    {
        if (!Matrix4x4.Invert(m, out Matrix4x4 inverse))
            return null;
        bool finite =
            IsFiniteRow(inverse.M11, inverse.M12, inverse.M13)
            && IsFiniteRow(inverse.M21, inverse.M22, inverse.M23)
            && IsFiniteRow(inverse.M31, inverse.M32, inverse.M33);
        return finite ? inverse : null;
    }

    private static bool IsFiniteRow(float a, float b, float c) =>
        float.IsFinite(a) && float.IsFinite(b) && float.IsFinite(c);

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
            // The puffs' vertex stage, the faces', the forward passes' and the direct pass's fragments trace it too (#325).
            targetStage: PipelineStageFlags2.ComputeShaderBit
                | PipelineStageFlags2.VertexShaderBit
                | PipelineStageFlags2.FragmentShaderBit,
            targetAccess: AccessFlags2.AccelerationStructureReadBitKhr | AccessFlags2.ShaderReadBit
        );
    }

    /// <summary>
    /// Destroys unsubmitted static levels from thrown frames (#368) and retires static levels whose member meshes were
    /// rebased (#97) or whose multi-transform group has gone unused past the frames-in-flight window.
    /// </summary>
    private void RetireStaleStatics(ReadOnlySpan<MeshInfo> meshes, long frame)
    {
        staleKeys.Clear();
        foreach (KeyValuePair<GroupKey, StaticLevel> pair in statics)
        {
            StaticLevel built = pair.Value;
            if (!built.Submitted)
            {
                Destroy(built.Level);
                staleKeys.Add(pair.Key);
                continue;
            }

            bool rebased = pair.Key.HasRebasedMember(meshes);
            bool staleTransformGroup = built.HasTransforms && frame - built.LastUsedFrame >= slots.Length;
            if (rebased || staleTransformGroup)
            {
                retired.Retire(new Retirement(this, built.Level), frame);
                staleKeys.Add(pair.Key);
            }
        }

        foreach (GroupKey key in staleKeys)
            statics.Remove(key);
        if (staleKeys.Count > 0 && entityStaticKeys.Count > 0)
            PruneStaleEntityStaticKeys();
    }

    private void PruneStaleEntityStaticKeys()
    {
        staleEntityKeys.Clear();
        foreach (KeyValuePair<EntityStaticKey, GroupKey> pair in entityStaticKeys)
            if (!statics.ContainsKey(pair.Value))
                staleEntityKeys.Add(pair.Key);
        foreach (EntityStaticKey eKey in staleEntityKeys)
            entityStaticKeys.Remove(eKey);
    }

    /// <summary>
    /// The frame that recorded the builds of <see cref="pendingStatics"/> is submitted, so their levels are built from now
    /// on.
    /// </summary>
    public override void Drew()
    {
        foreach (PendingStaticBuild pending in pendingStatics)
        {
            statics[pending.Key] = statics[pending.Key] with { Submitted = true };
            if (pending.EntityKey is { } entityKey)
                entityStaticKeys[entityKey] = pending.Key;
        }
        if (activeSlot is { } slot)
        {
            foreach (CachedDeformedLevel dirty in slot.DirtyDeformed)
                dirty.Commit();
            slot.DirtyDeformed.Clear();
            slot.RunCount++;
        }
    }

    /// <summary>Whether the probe rays see an instance: it draws, and it is no glass, which lets light through.</summary>
    private static bool Traces(in PreparedInstance p) => MaskOf(p) != 0 && p.Alpha is not GlassAlpha;

    private static uint MaskOf(in PreparedInstance p) =>
        ((p.Flags & RenderFlags.Visible) != 0 ? SeenMask : 0) | (p.CastsShadow ? CasterMask : 0);

    private void BuildBottomLevels(FrameContext context, Slot slot, PreparedScene scene)
    {
        int builds = pendingStatics.Count + slot.Deformed.Count;
        if (builds == 0)
        {
            ResolveReferences(slot);
            return;
        }

        BottomLevelBatch batch = PrepareBottomLevelBuilds(
            context: context,
            slot: slot,
            meshes: scene.Meshes,
            builds: builds
        );

        // The static levels are built once, in batches sharing one one-frame scratch buffer bounded by
        // staticScratchBudget (ARCHITECTURE.md, "Screen probes").
        int staticCount = pendingStatics.Count;
        Span<ulong> scratches = stackalloc ulong[builds];
        Span<(int Start, int Count)> staticBatches = stackalloc (int Start, int Count)[staticCount];
        int batchCount = PlaceStaticScratch(
            slot: slot,
            sizes: batch.ScratchSizes.AsSpan(0, staticCount),
            addresses: scratches[..staticCount],
            batches: staticBatches
        );
        PlaceDeformedScratch(
            slot: slot,
            sizes: batch.ScratchSizes.AsSpan(staticCount, slot.Deformed.Count),
            addresses: scratches[staticCount..]
        );
        fixed (AccelerationStructureGeometryKHR* geometryPointer = batch.Geometries)
        fixed (AccelerationStructureBuildGeometryInfoKHR* infoPointer = batch.Infos)
        fixed (AccelerationStructureBuildRangeInfoKHR* rangePointer = batch.Ranges)
        {
            AccelerationStructureBuildRangeInfoKHR** rangePointers =
                stackalloc AccelerationStructureBuildRangeInfoKHR*[builds];
            for (int i = 0; i < builds; i++)
            {
                infoPointer[i].PGeometries = geometryPointer + batch.GeomOffsets[i];
                infoPointer[i].DstAccelerationStructure = batch.Targets[i].Handle;
                infoPointer[i].ScratchData = new DeviceOrHostAddressKHR { DeviceAddress = scratches[i] };
                rangePointers[i] = rangePointer + batch.GeomOffsets[i];
            }

            RecordBottomLevelBatches(
                context: context,
                infoPointer: infoPointer,
                rangePointers: rangePointers,
                staticBatches: staticBatches[..batchCount],
                deformedStart: staticCount,
                deformedCount: slot.Deformed.Count
            );
        }

        ResolveReferences(slot);
    }

    private BottomLevelBatch PrepareBottomLevelBuilds(
        FrameContext context,
        Slot slot,
        ReadOnlySpan<MeshInfo> meshes,
        int builds
    )
    {
        (int totalGeoms, int totalTransforms) = CountPendingGeometries(slot, builds);
        ulong transformBase = 0;
        GpuTransform3x4* transformDest = null;
        if (totalTransforms > 0)
        {
            (ulong baseAddress, nint mapped) = slot.OneFrameTransforms(
                device: device,
                allocator: allocator,
                count: totalTransforms
            );
            transformBase = baseAddress;
            transformDest = (GpuTransform3x4*)mapped;
        }

        AccelerationStructureGeometryKHR[] geometries = EnsureCapacity(ref buildGeometries, totalGeoms);
        AccelerationStructureBuildGeometryInfoKHR[] infos = EnsureCapacity(ref buildInfos, builds);
        AccelerationStructureBuildRangeInfoKHR[] ranges = EnsureCapacity(ref buildRanges, totalGeoms);
        int[] geomOffsets = EnsureCapacity(ref buildGeomOffsets, builds);
        ulong[] scratchSizes = EnsureCapacity(ref buildScratchSizes, builds);
        Level[] targets = EnsureCapacity(ref buildTargets, builds);

        int gCursor = 0;
        int tCursor = 0;
        for (int i = 0; i < builds; i++)
        {
            ReadOnlySpan<GeometrySpec> specs = BuildGeometriesOf(slot: slot, build: i);
            int gStart = gCursor;
            geomOffsets[i] = gStart;
            uint[] primCounts = EnsureCapacity(ref buildPrimCounts, specs.Length);

            for (int g = 0; g < specs.Length; g++)
            {
                GeometrySpec spec = specs[g];
                MeshInfo info = meshes[spec.Mesh];
                (ulong indices, ulong vertices) = context.Geometry.AddressesOf(mesh: info);
                ulong xformAddress = 0;
                if (spec.HasTransform)
                {
                    transformDest[tCursor] = spec.Transform;
                    xformAddress = transformBase + (ulong)(tCursor * Unsafe.SizeOf<GpuTransform3x4>());
                    tCursor++;
                }

                geometries[gCursor] = TrianglesOf(
                    mesh: info,
                    indices: indices,
                    vertices: vertices,
                    transformAddress: xformAddress
                );
                uint primitives = info.IndexCount / 3;
                primCounts[g] = primitives;
                ranges[gCursor] = new AccelerationStructureBuildRangeInfoKHR { PrimitiveCount = primitives };
                gCursor++;
            }

            if (i < pendingStatics.Count)
            {
                ConfigureStaticBuild(
                    build: i,
                    frame: context.Number,
                    geometries: geometries.AsSpan(gStart, specs.Length),
                    primitives: primCounts.AsSpan(0, specs.Length),
                    info: out infos[i],
                    scratchSize: out scratchSizes[i],
                    target: out targets[i]
                );
            }
            else
            {
                ConfigureDeformedBuild(
                    db: slot.Deformed[i - pendingStatics.Count],
                    geometries: geometries.AsSpan(gStart, specs.Length),
                    primitives: primCounts.AsSpan(0, specs.Length),
                    info: out infos[i],
                    scratchSize: out scratchSizes[i],
                    target: out targets[i]
                );
            }
        }

        return new BottomLevelBatch(
            Geometries: geometries,
            Infos: infos,
            Ranges: ranges,
            GeomOffsets: geomOffsets,
            ScratchSizes: scratchSizes,
            Targets: targets
        );
    }

    private (int TotalGeometries, int TotalTransforms) CountPendingGeometries(Slot slot, int builds)
    {
        int totalGeoms = 0;
        int totalTransforms = 0;
        for (int i = 0; i < builds; i++)
        {
            ReadOnlySpan<GeometrySpec> specs = BuildGeometriesOf(slot: slot, build: i);
            totalGeoms += specs.Length;
            foreach (ref readonly GeometrySpec spec in specs)
                if (spec.HasTransform)
                    totalTransforms++;
        }
        return (totalGeoms, totalTransforms);
    }

    private void ConfigureStaticBuild(
        int build,
        long frame,
        ReadOnlySpan<AccelerationStructureGeometryKHR> geometries,
        ReadOnlySpan<uint> primitives,
        out AccelerationStructureBuildGeometryInfoKHR info,
        out ulong scratchSize,
        out Level target
    )
    {
        info = new AccelerationStructureBuildGeometryInfoKHR
        {
            SType = StructureType.AccelerationStructureBuildGeometryInfoKhr,
            Type = AccelerationStructureTypeKHR.BottomLevelKhr,
            Flags = BuildAccelerationStructureFlagsKHR.PreferFastTraceBitKhr,
            Mode = BuildAccelerationStructureModeKHR.BuildKhr,
            GeometryCount = (uint)geometries.Length,
        };
        AccelerationStructureBuildSizesInfoKHR sizes = SizesOf(
            info: ref info,
            geometries: geometries,
            primitives: primitives
        );
        scratchSize = sizes.BuildScratchSize;
        target = TargetOf(build: build, size: sizes.AccelerationStructureSize, frame: frame);
    }

    private void ConfigureDeformedBuild(
        DeformedBuild db,
        ReadOnlySpan<AccelerationStructureGeometryKHR> geometries,
        ReadOnlySpan<uint> primitives,
        out AccelerationStructureBuildGeometryInfoKHR info,
        out ulong scratchSize,
        out Level target
    )
    {
        CachedDeformedLevel cacheEntry = db.Target;
        const BuildAccelerationStructureFlagsKHR BuildFlags =
            BuildAccelerationStructureFlagsKHR.PreferFastTraceBitKhr
            | BuildAccelerationStructureFlagsKHR.AllowUpdateBitKhr;
        if (!cacheEntry.HasCachedSizes)
        {
            var queryInfo = new AccelerationStructureBuildGeometryInfoKHR
            {
                SType = StructureType.AccelerationStructureBuildGeometryInfoKhr,
                Type = AccelerationStructureTypeKHR.BottomLevelKhr,
                Flags = BuildFlags,
                Mode = BuildAccelerationStructureModeKHR.BuildKhr,
                GeometryCount = (uint)geometries.Length,
            };
            AccelerationStructureBuildSizesInfoKHR queried = SizesOf(
                info: ref queryInfo,
                geometries: geometries,
                primitives: primitives
            );
            cacheEntry.SetSizes(
                accelSize: queried.AccelerationStructureSize,
                buildScratch: queried.BuildScratchSize,
                updateScratch: queried.UpdateScratchSize
            );
        }

        target = cacheEntry.EnsureLevel(this);
        info = new AccelerationStructureBuildGeometryInfoKHR
        {
            SType = StructureType.AccelerationStructureBuildGeometryInfoKhr,
            Type = AccelerationStructureTypeKHR.BottomLevelKhr,
            Flags = BuildFlags,
            Mode = db.IsUpdate
                ? BuildAccelerationStructureModeKHR.UpdateKhr
                : BuildAccelerationStructureModeKHR.BuildKhr,
            SrcAccelerationStructure = db.IsUpdate ? target.Handle : default,
            GeometryCount = (uint)geometries.Length,
        };
        scratchSize = db.IsUpdate ? cacheEntry.UpdateScratchSize : cacheEntry.BuildScratchSize;
    }

    private static T[] EnsureCapacity<T>(ref T[] buffer, int needed)
    {
        if (buffer.Length < needed)
            buffer = new T[Math.Max(needed, buffer.Length * 2)];
        return buffer;
    }

    private ReadOnlySpan<GeometrySpec> BuildGeometriesOf(Slot slot, int build)
    {
        if (build < pendingStatics.Count)
            return pendingStatics[build].Geometries;
        DeformedBuild deformed = slot.Deformed[build - pendingStatics.Count];
        return CollectionsMarshal.AsSpan(slot.DeformedGeometries).Slice(deformed.Start, deformed.Count);
    }

    /// <summary>
    /// Packs static builds of scratch <paramref name="sizes"/> into contiguous batches that share one scratch buffer within
    /// <paramref name="budget"/> bytes (including alignment padding), or of the largest single build when one exceeds it.
    /// </summary>
    /// <param name="sizes">Unaligned scratch sizes, in bytes, of each static build in submission order.</param>
    /// <param name="budget">Byte limit on the shared scratch buffer, including its base alignment padding.</param>
    /// <param name="offsets">Receives each build's 256-byte-aligned offset within its batch; length at least <paramref name="sizes"/>.</param>
    /// <param name="batches">Receives contiguous (Start, Count) batch ranges; length at least <paramref name="sizes"/>.</param>
    /// <returns>The usable scratch bytes needed and the number of batches written to <paramref name="batches"/>.</returns>
    internal static (ulong ScratchBytes, int BatchCount) PlanStaticScratch(
        ReadOnlySpan<ulong> sizes,
        ulong budget,
        Span<ulong> offsets,
        Span<(int Start, int Count)> batches
    )
    {
        if (sizes.IsEmpty)
            return (ScratchBytes: 0, BatchCount: 0);

        ulong maxAligned = 0;
        foreach (ulong size in sizes)
            maxAligned = Math.Max(maxAligned, Align(size));
        if (maxAligned == 0)
        {
            offsets.Clear();
            batches[0] = (Start: 0, Count: sizes.Length);
            return (ScratchBytes: 0, BatchCount: 1);
        }

        // OneFrameScratch adds ScratchAlignment bytes so the buffer's base address can align up to ScratchAlignment.
        ulong usableBudget = budget > ScratchAlignment ? budget - ScratchAlignment : 0;
        ulong batchLimit = Math.Max(usableBudget, maxAligned);
        ulong needed = 0;
        int batchCount = 0;
        int start = 0;
        while (start < sizes.Length)
        {
            ulong offset = 0;
            int end = start;
            while (end < sizes.Length)
            {
                ulong aligned = Align(sizes[end]);
                if (end > start && offset > batchLimit - aligned)
                    break;
                offsets[end] = offset;
                offset += aligned;
                end++;
            }

            batches[batchCount++] = (Start: start, Count: end - start);
            needed = Math.Max(needed, offset);
            start = end;
        }

        return (ScratchBytes: needed, BatchCount: batchCount);
    }

    /// <summary>
    /// Plans the static builds into batches sharing one one-frame scratch buffer within <see cref="staticScratchBudget"/>
    /// and writes each build's scratch address into <paramref name="addresses"/>.
    /// </summary>
    private int PlaceStaticScratch(
        Slot slot,
        ReadOnlySpan<ulong> sizes,
        Span<ulong> addresses,
        Span<(int Start, int Count)> batches
    )
    {
        (ulong scratchBytes, int batchCount) = PlanStaticScratch(
            sizes: sizes,
            budget: staticScratchBudget,
            offsets: addresses,
            batches: batches
        );
        if (scratchBytes == 0)
            return batchCount;

        ulong baseAddress = slot.OneFrameScratch(
            device: device,
            allocator: allocator,
            size: scratchBytes,
            alignment: ScratchAlignment
        );
        for (int i = 0; i < addresses.Length; i++)
            addresses[i] += baseAddress;
        return batchCount;
    }

    /// <summary>
    /// Lays deformed builds of scratch <paramref name="sizes"/> one after another in the slot's kept scratch buffer and
    /// writes each build's scratch address into <paramref name="addresses"/>.
    /// </summary>
    private void PlaceDeformedScratch(Slot slot, ReadOnlySpan<ulong> sizes, Span<ulong> addresses)
    {
        ulong total = 0;
        foreach (ulong size in sizes)
            total += Align(size);
        if (total == 0)
        {
            addresses.Clear();
            return;
        }

        ulong address = slot.EnsureScratch(
            device: device,
            allocator: allocator,
            size: total,
            alignment: ScratchAlignment
        );
        for (int i = 0; i < sizes.Length; i++)
        {
            addresses[i] = address;
            address += Align(sizes[i]);
        }
    }

    /// <summary>
    /// Records each static build batch separated by an acceleration-structure build barrier so batches reuse one scratch
    /// buffer safely, then records the deformed builds which use the slot's kept scratch buffer.
    /// </summary>
    private void RecordBottomLevelBatches(
        FrameContext context,
        AccelerationStructureBuildGeometryInfoKHR* infoPointer,
        AccelerationStructureBuildRangeInfoKHR** rangePointers,
        ReadOnlySpan<(int Start, int Count)> staticBatches,
        int deformedStart,
        int deformedCount
    )
    {
        for (int b = 0; b < staticBatches.Length; b++)
        {
            if (b > 0)
                // The next static batch reuses the same one-frame scratch buffer that the previous batch wrote.
                Barrier(
                    context: context,
                    sourceStage: PipelineStageFlags2.AccelerationStructureBuildBitKhr,
                    sourceAccess: AccessFlags2.AccelerationStructureWriteBitKhr,
                    targetStage: PipelineStageFlags2.AccelerationStructureBuildBitKhr,
                    targetAccess: AccessFlags2.AccelerationStructureReadBitKhr
                        | AccessFlags2.AccelerationStructureWriteBitKhr
                );
            (int start, int count) = staticBatches[b];
            api.CmdBuildAccelerationStructures(
                commandBuffer: context.CommandBuffer,
                infoCount: (uint)count,
                pInfos: infoPointer + start,
                ppBuildRangeInfos: rangePointers + start
            );
        }

        if (deformedCount > 0)
            api.CmdBuildAccelerationStructures(
                commandBuffer: context.CommandBuffer,
                infoCount: (uint)deformedCount,
                pInfos: infoPointer + deformedStart,
                ppBuildRangeInfos: rangePointers + deformedStart
            );
    }

    /// <summary>
    /// The level that build <paramref name="build"/> of the frame writes, of <paramref name="size"/> bytes: a new static
    /// group level or the slot's deformed level.
    /// </summary>
    private Level TargetOf(int build, ulong size, long frame)
    {
        PendingStaticBuild pending = pendingStatics[build];
        Level level = CreateLevel(
            size,
            AccelerationStructureTypeKHR.BottomLevelKhr,
            $"static group {pending.Geometries.Length}"
        );
        statics[pending.Key] = new(
            Level: level,
            Submitted: false,
            HasTransforms: pending.HasTransforms,
            LastUsedFrame: frame
        );
        return level;
    }

    /// <summary>Fills each top-level instance's reference with the address of its bottom level.</summary>
    private void ResolveReferences(Slot slot)
    {
        (_, GpuBuffer topBuffer) = slot.EnsureHostBuffers(device, allocator);
        var tops = new Span<GpuTopInstance>(topBuffer.Mapped, slot.Tops.Count);
        for (int i = 0; i < slot.Tops.Count; i++)
        {
            TopEntry entry = slot.Tops[i];
            GpuTopInstance top = entry.Top;
            top.Reference = ReferenceOf(slot: slot, entry: entry);
            tops[i] = top;
        }
    }

    private ulong ReferenceOf(Slot slot, in TopEntry entry)
    {
        if (entry.StaticAddress != 0)
            return entry.StaticAddress;
        if (entry.PendingStaticKey is { } pendingKey)
            return statics[pendingKey].Level.Address;
        return slot.Deformed[entry.Deformed].Target.Level is { } level
            ? level.Address
            : throw new InvalidOperationException("Deformed bottom level was not prepared.");
    }

    /// <summary>The geometry and the build info of a top level over the instances in <paramref name="topBuffer"/>.</summary>
    private static (
        AccelerationStructureGeometryKHR Geometry,
        AccelerationStructureBuildGeometryInfoKHR Info
    ) TopLevelBuild(GpuBuffer topBuffer) =>
        (
            new AccelerationStructureGeometryKHR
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
            },
            new AccelerationStructureBuildGeometryInfoKHR
            {
                SType = StructureType.AccelerationStructureBuildGeometryInfoKhr,
                Type = AccelerationStructureTypeKHR.TopLevelKhr,
                Flags = BuildAccelerationStructureFlagsKHR.PreferFastTraceBitKhr,
                Mode = BuildAccelerationStructureModeKHR.BuildKhr,
                GeometryCount = 1,
            }
        );

    /// <summary>
    /// Grows the top level of <paramref name="slot"/> to hold this frame's instances and keeps the sizes of its build, so
    /// that its address is known before any pass records.
    /// </summary>
    private Level PrepareTopLevel(Slot slot)
    {
        (_, GpuBuffer topBuffer) = slot.EnsureHostBuffers(device, allocator);
        (AccelerationStructureGeometryKHR geometry, AccelerationStructureBuildGeometryInfoKHR info) = TopLevelBuild(
            topBuffer
        );
        slot.TopSizes = SizesOf(ref info, ref geometry, (uint)slot.Tops.Count);
        return slot.TopLevel(this, slot.TopSizes.AccelerationStructureSize);
    }

    private void BuildTopLevel(FrameContext context, Slot slot)
    {
        uint count = (uint)slot.Tops.Count;
        (_, GpuBuffer topBuffer) = slot.EnsureHostBuffers(device, allocator);
        (AccelerationStructureGeometryKHR geometry, AccelerationStructureBuildGeometryInfoKHR info) = TopLevelBuild(
            topBuffer
        );
        Level top = slot.TopLevel(this, slot.TopSizes.AccelerationStructureSize);
        ulong scratch = slot.EnsureScratch(
            device: device,
            allocator: allocator,
            size: Align(slot.TopSizes.BuildScratchSize),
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
    }

    private static AccelerationStructureGeometryKHR TrianglesOf(
        in MeshInfo mesh,
        ulong indices,
        ulong vertices,
        ulong transformAddress
    ) =>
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
                    TransformData = new DeviceOrHostAddressConstKHR { DeviceAddress = transformAddress },
                },
            },
        };

    private AccelerationStructureBuildSizesInfoKHR SizesOf(
        ref AccelerationStructureBuildGeometryInfoKHR info,
        ReadOnlySpan<AccelerationStructureGeometryKHR> geometries,
        ReadOnlySpan<uint> primitives
    )
    {
        var sizes = new AccelerationStructureBuildSizesInfoKHR
        {
            SType = StructureType.AccelerationStructureBuildSizesInfoKhr,
        };
        fixed (AccelerationStructureGeometryKHR* g = geometries)
        fixed (uint* p = primitives)
        fixed (AccelerationStructureBuildGeometryInfoKHR* i = &info)
        {
            i->PGeometries = g;
            api.GetAccelerationStructureBuildSizes(
                device: device.Device,
                buildType: AccelerationStructureBuildTypeKHR.DeviceKhr,
                pBuildInfo: i,
                pMaxPrimitiveCounts: p,
                pSizeInfo: &sizes
            );
            i->PGeometries = null;
        }

        return sizes;
    }

    private AccelerationStructureBuildSizesInfoKHR SizesOf(
        ref AccelerationStructureBuildGeometryInfoKHR info,
        ref AccelerationStructureGeometryKHR geometry,
        uint primitives
    ) =>
        SizesOf(
            info: ref info,
            geometries: MemoryMarshal.CreateReadOnlySpan(ref geometry, 1),
            primitives: [primitives]
        );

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
        foreach (StaticLevel level in statics.Values)
            Destroy(level.Level);
        statics.Clear();
        entityStaticKeys.Clear();
        retired.Dispose();
        foreach (Slot slot in slots)
            slot.Dispose(this);
    }

    /// <summary>One acceleration structure, the buffer that holds it, its size in bytes and its device address.</summary>
    private sealed record Level(AccelerationStructureKHR Handle, GpuBuffer Buffer, ulong Size, ulong Address);

    /// <summary>
    /// The bottom level of a static geometry group, whether the frame that recorded its build was submitted, whether it
    /// uses per-geometry relative transforms, and the latest frame number that referenced it.
    /// </summary>
    private readonly record struct StaticLevel(Level Level, bool Submitted, bool HasTransforms, long LastUsedFrame);

    [StructLayout(LayoutKind.Sequential)]
    private struct GpuTransform3x4
    {
        public Vector4 Row0;
        public Vector4 Row1;
        public Vector4 Row2;
    }

    private readonly record struct GeometrySpec(int Mesh, bool HasTransform, GpuTransform3x4 Transform);

    private readonly record struct PendingStaticBuild(
        GroupKey Key,
        GeometrySpec[] Geometries,
        bool HasTransforms,
        EntityStaticKey? EntityKey
    );

    private readonly record struct BottomLevelBatch(
        AccelerationStructureGeometryKHR[] Geometries,
        AccelerationStructureBuildGeometryInfoKHR[] Infos,
        AccelerationStructureBuildRangeInfoKHR[] Ranges,
        int[] GeomOffsets,
        ulong[] ScratchSizes,
        Level[] Targets
    );

    private readonly record struct DeformedBuild(int Start, int Count, CachedDeformedLevel Target, bool IsUpdate);

    private readonly record struct TopEntry(
        GpuTopInstance Top,
        ulong StaticAddress,
        GroupKey? PendingStaticKey,
        int Deformed
    );

    private readonly record struct CollectedItem(
        int Mesh,
        int SourceMesh,
        ushort Part,
        Double3? Anchor,
        Entity Entity,
        Double3 OriginInHome,
        Quaternion Rotation,
        Vector3 Scale,
        Vector4 Row0,
        Vector4 Row1,
        Vector4 Row2,
        uint Mask,
        bool Cutout,
        bool Deformed,
        GpuRayInstance Ray
    );

    private readonly record struct DeformedMember(ushort Part, int SourceMesh, Double3? Anchor);

    private readonly record struct DeformedOccurrenceKey(
        Entity Entity,
        uint Mask,
        bool Cutout,
        ushort FirstPart,
        int FirstSourceMesh
    );

    private readonly ref struct DeformedLookupKey(
        Entity entity,
        uint mask,
        bool cutout,
        int occurrence,
        ReadOnlySpan<DeformedMember> members
    )
    {
        public readonly Entity Entity = entity;
        public readonly uint Mask = mask;
        public readonly bool Cutout = cutout;
        public readonly int Occurrence = occurrence;
        public readonly ReadOnlySpan<DeformedMember> Members = members;
    }

    private sealed class DeformedGroupKey : IEquatable<DeformedGroupKey>
    {
        private readonly Entity entity;
        private readonly uint mask;
        private readonly bool cutout;
        private readonly int occurrence;
        private readonly DeformedMember[] members;
        private readonly int hash;

        public DeformedGroupKey(DeformedLookupKey lookup)
        {
            entity = lookup.Entity;
            mask = lookup.Mask;
            cutout = lookup.Cutout;
            occurrence = lookup.Occurrence;
            members = lookup.Members.ToArray();
            hash = DeformedGroupKeyComparer.Instance.GetHashCode(lookup);
        }

        public bool HasRebasedMember(ReadOnlySpan<MeshInfo> meshes)
        {
            foreach (DeformedMember m in members)
                if ((uint)m.SourceMesh < (uint)meshes.Length && meshes[m.SourceMesh].Anchor != m.Anchor)
                    return true;
            return false;
        }

        public bool Equals(DeformedLookupKey other)
        {
            if (
                entity != other.Entity
                || mask != other.Mask
                || cutout != other.Cutout
                || occurrence != other.Occurrence
                || members.Length != other.Members.Length
            )
                return false;
            for (int i = 0; i < members.Length; i++)
                if (members[i] != other.Members[i])
                    return false;
            return true;
        }

        public bool Equals(DeformedGroupKey? other) =>
            other is not null
            && hash == other.hash
            && Equals(
                new DeformedLookupKey(
                    entity: other.entity,
                    mask: other.mask,
                    cutout: other.cutout,
                    occurrence: other.occurrence,
                    members: other.members
                )
            );

        public override bool Equals(object? obj) => obj is DeformedGroupKey other && Equals(other);

        public override int GetHashCode() => hash;
    }

    private sealed class DeformedGroupKeyComparer
        : IEqualityComparer<DeformedGroupKey>,
            IAlternateEqualityComparer<DeformedLookupKey, DeformedGroupKey>
    {
        public static readonly DeformedGroupKeyComparer Instance = new();

        public bool Equals(DeformedGroupKey? x, DeformedGroupKey? y) =>
            ReferenceEquals(x, y) || (x is not null && x.Equals(y));

        public int GetHashCode(DeformedGroupKey obj) => obj.GetHashCode();

        public bool Equals(DeformedLookupKey alternate, DeformedGroupKey other) => other.Equals(alternate);

        public int GetHashCode(DeformedLookupKey alternate)
        {
            var hc = new HashCode();
            hc.Add(alternate.Entity);
            hc.Add(alternate.Mask);
            hc.Add(alternate.Cutout);
            hc.Add(alternate.Occurrence);
            hc.Add(alternate.Members.Length);
            foreach (ref readonly DeformedMember m in alternate.Members)
                hc.Add(m);
            return hc.ToHashCode();
        }

        public DeformedGroupKey Create(DeformedLookupKey alternate) => new(alternate);
    }

    private enum DeformedPoseMatch
    {
        Mismatch,
        Same,
        Refit,
        Rebuild,
    }

    private sealed class CachedDeformedLevel
    {
        private Vector4[] committedPoses = [];
        private Vector4[] lastBuiltPoses = [];
        private Vector4[] pendingPoses = [];
        private int poseLength;
        private int pendingPoseLength;
        private bool pendingFullBuild;

        public Level? Level { get; private set; }
        public bool HasCachedSizes { get; private set; }
        public ulong AccelSize { get; private set; }
        public ulong BuildScratchSize { get; private set; }
        public ulong UpdateScratchSize { get; private set; }
        public bool Submitted { get; private set; }
        public long LastUsedRun { get; set; }

        public DeformedPoseMatch ClassifyPose(ReadOnlySpan<Vector4> current, float maxUpdateDriftSq)
        {
            if (poseLength != current.Length)
                return DeformedPoseMatch.Mismatch;
            if (
                MemoryMarshal
                    .Cast<Vector4, uint>(committedPoses.AsSpan(0, poseLength))
                    .SequenceEqual(MemoryMarshal.Cast<Vector4, uint>(current))
            )
                return DeformedPoseMatch.Same;

            ReadOnlySpan<Vector4> built = lastBuiltPoses.AsSpan(0, poseLength);
            for (int i = 0; i < built.Length; i++)
                if (!(Vector4.DistanceSquared(built[i], current[i]) <= maxUpdateDriftSq))
                    return DeformedPoseMatch.Rebuild;
            return DeformedPoseMatch.Refit;
        }

        public void SetSizes(ulong accelSize, ulong buildScratch, ulong updateScratch)
        {
            AccelSize = accelSize;
            BuildScratchSize = buildScratch;
            UpdateScratchSize = updateScratch;
            HasCachedSizes = true;
        }

        public Level EnsureLevel(RayScenePass pass)
        {
            if (Level is null || Level.Size < AccelSize)
            {
                if (Level is not null)
                    pass.Destroy(Level);
                Level = pass.CreateLevel(
                    size: AccelSize,
                    type: AccelerationStructureTypeKHR.BottomLevelKhr,
                    name: "deformed cached level"
                );
            }
            return Level;
        }

        public void StagePoses(ReadOnlySpan<Vector4> poses, bool fullBuild)
        {
            if (pendingPoses.Length < poses.Length)
                pendingPoses = new Vector4[Math.Max(poses.Length, pendingPoses.Length * 2)];
            poses.CopyTo(pendingPoses);
            pendingPoseLength = poses.Length;
            pendingFullBuild = fullBuild;
        }

        public void Commit()
        {
            if (committedPoses.Length < pendingPoseLength)
                committedPoses = new Vector4[Math.Max(pendingPoseLength, committedPoses.Length * 2)];
            pendingPoses.AsSpan(0, pendingPoseLength).CopyTo(committedPoses);
            if (pendingFullBuild)
            {
                if (lastBuiltPoses.Length < pendingPoseLength)
                    lastBuiltPoses = new Vector4[Math.Max(pendingPoseLength, lastBuiltPoses.Length * 2)];
                pendingPoses.AsSpan(0, pendingPoseLength).CopyTo(lastBuiltPoses);
            }
            poseLength = pendingPoseLength;
            Submitted = true;
        }
    }

    private readonly record struct MergeBucketKey(
        uint Mask,
        bool Cutout,
        bool Deformed,
        Entity Entity,
        Vector4 Row0,
        Vector4 Row1,
        Vector4 Row2,
        int FallbackIndex
    );

    private readonly record struct EntityStaticKey(Entity Entity, uint Mask, bool Cutout);

    private readonly record struct GroupMember(
        int Mesh,
        Double3? Anchor,
        bool HasTransform,
        Vector4 Row0,
        Vector4 Row1,
        Vector4 Row2
    );

    private sealed class GroupKey : IEquatable<GroupKey>
    {
        private readonly GroupMember[] members;
        private readonly int hash;

        public GroupKey(ReadOnlySpan<GroupMember> span)
        {
            members = span.ToArray();
            hash = GroupKeyComparer.Instance.GetHashCode(span);
        }

        public bool HasRebasedMember(ReadOnlySpan<MeshInfo> meshes)
        {
            foreach (GroupMember m in members)
                if ((uint)m.Mesh < (uint)meshes.Length && meshes[m.Mesh].Anchor != m.Anchor)
                    return true;
            return false;
        }

        public bool MatchesWithinTolerance(ReadOnlySpan<GroupMember> other)
        {
            if (members.Length != other.Length)
                return false;
            for (int i = 0; i < members.Length; i++)
            {
                ref readonly GroupMember a = ref members[i];
                ref readonly GroupMember b = ref other[i];
                if (a.Mesh != b.Mesh || a.Anchor != b.Anchor || a.HasTransform != b.HasTransform)
                    return false;
                if (a.HasTransform)
                {
                    float scaleSq = MathF.Max(
                        1f,
                        a.Row0.LengthSquared() + a.Row1.LengthSquared() + a.Row2.LengthSquared()
                    );
                    float limitSq = 4e-12f * scaleSq;
                    if (
                        !(Vector4.DistanceSquared(a.Row0, b.Row0) <= limitSq)
                        || !(Vector4.DistanceSquared(a.Row1, b.Row1) <= limitSq)
                        || !(Vector4.DistanceSquared(a.Row2, b.Row2) <= limitSq)
                    )
                        return false;
                }
            }
            return true;
        }

        public bool Equals(ReadOnlySpan<GroupMember> other)
        {
            if (members.Length != other.Length)
                return false;
            for (int i = 0; i < members.Length; i++)
                if (members[i] != other[i])
                    return false;
            return true;
        }

        public bool Equals(GroupKey? other) => other is not null && hash == other.hash && Equals(other.members);

        public override bool Equals(object? obj) => obj is GroupKey other && Equals(other);

        public override int GetHashCode() => hash;
    }

    private sealed class GroupKeyComparer
        : IEqualityComparer<GroupKey>,
            IAlternateEqualityComparer<ReadOnlySpan<GroupMember>, GroupKey>
    {
        public static readonly GroupKeyComparer Instance = new();

        public bool Equals(GroupKey? x, GroupKey? y) => ReferenceEquals(x, y) || (x is not null && x.Equals(y));

        public int GetHashCode(GroupKey obj) => obj.GetHashCode();

        public bool Equals(ReadOnlySpan<GroupMember> alternate, GroupKey other) => other.Equals(alternate);

        public int GetHashCode(ReadOnlySpan<GroupMember> alternate)
        {
            var hc = new HashCode();
            hc.Add(alternate.Length);
            foreach (ref readonly GroupMember m in alternate)
                hc.Add(m);
            return hc.ToHashCode();
        }

        public GroupKey Create(ReadOnlySpan<GroupMember> alternate) => new(alternate);
    }

    /// <summary>A retired bottom level, which the pass destroys when <see cref="DeferredReleases"/> releases it.</summary>
    private sealed class Retirement(RayScenePass pass, Level level) : IDisposable
    {
        public void Dispose() => pass.Destroy(level);
    }

    /// <summary>The resources of one frame slot.</summary>
    private sealed class Slot
    {
        public readonly List<CollectedItem> Collected = [];
        public readonly List<GpuRayInstance> Rays = [];
        public readonly List<TopEntry> Tops = [];
        public readonly List<DeformedBuild> Deformed = [];
        public readonly List<GeometrySpec> DeformedGeometries = [];
        public readonly Dictionary<DeformedGroupKey, CachedDeformedLevel> DeformedCache =
        [
            with(DeformedGroupKeyComparer.Instance),
        ];
        public readonly Dictionary<DeformedOccurrenceKey, int> DeformedOccurrences = [];
        public readonly List<CachedDeformedLevel> DirtyDeformed = [];
        private readonly List<DeformedGroupKey> staleDeformed = [];
        public long RunCount;
        public GpuBuffer? RayTable { get; private set; }
        public GpuBuffer? TopBuffer { get; private set; }
        private GpuBuffer? scratch;

        /// <summary>The scratch buffers that the slot's last frame used for the last time, which it frees after its fence.</summary>
        private readonly List<GpuBuffer> retired = [];

        /// <summary>The one-frame BLAS transform upload buffers that the slot frees after its fence.</summary>
        private readonly List<GpuBuffer> retiredTransforms = [];
        private Level? top;

        /// <summary>The sizes of this frame's top level build, which <see cref="PrepareTopLevel"/> found.</summary>
        public AccelerationStructureBuildSizesInfoKHR TopSizes { get; set; }
        private int capacity;

        /// <summary>The bytes of build scratch that the slot holds.</summary>
        public ulong ScratchBytes => retired.Aggregate(scratch?.Size ?? 0, (sum, buffer) => sum + buffer.Size);

        /// <summary>Frees the buffers that the slot's last frame used for the last time. Call it after the slot's fence.</summary>
        public void ReleaseRetired()
        {
            foreach (GpuBuffer buffer in retired)
                buffer.Dispose();
            retired.Clear();
            foreach (GpuBuffer buffer in retiredTransforms)
                buffer.Dispose();
            retiredTransforms.Clear();
        }

        /// <summary>The ray table and the top level's instances, sized for this frame's rays and top-level instances.</summary>
        public (GpuBuffer Table, GpuBuffer Tops) EnsureHostBuffers(VulkanDevice device, DeviceAllocator allocator)
        {
            int count = Math.Max(Math.Max(Rays.Count, Tops.Count), 1);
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

        /// <summary>
        /// The address of a scratch region of at least <paramref name="size"/> bytes, aligned to <paramref name="alignment"/>,
        /// that the slot keeps for later frames. A larger one retires the old one.
        /// </summary>
        public ulong EnsureScratch(VulkanDevice device, DeviceAllocator allocator, ulong size, ulong alignment)
        {
            if (scratch is null || scratch.Size < size + alignment)
            {
                if (scratch is not null)
                    retired.Add(scratch);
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

        /// <summary>
        /// The address of a retired scratch region of <paramref name="size"/> bytes, aligned to
        /// <paramref name="alignment"/>, for this frame's builds only.
        /// </summary>
        public ulong OneFrameScratch(VulkanDevice device, DeviceAllocator allocator, ulong size, ulong alignment)
        {
            var buffer = GpuBuffer.CreateTransient(
                device: device,
                allocator: allocator,
                size: size + alignment,
                usage: BufferUsageFlags.StorageBufferBit | BufferUsageFlags.ShaderDeviceAddressBit,
                memoryUsage: MemoryUsage.GpuOnly,
                name: "ray scene static scratch"
            );
            retired.Add(buffer);
            return (buffer.Address + alignment - 1) / alignment * alignment;
        }

        /// <summary>
        /// A retired upload buffer of <paramref name="count"/> 16-byte-aligned 3×4 transform matrices for this frame's
        /// static BLAS builds (VUID-vkCmdBuildAccelerationStructuresKHR-pInfos-03810).
        /// </summary>
        public (ulong BaseAddress, nint Mapped) OneFrameTransforms(
            VulkanDevice device,
            DeviceAllocator allocator,
            int count
        )
        {
            const ulong TransformAlignment = 16;
            var buffer = GpuBuffer.Create(
                device: device,
                allocator: allocator,
                size: (ulong)(count * Unsafe.SizeOf<GpuTransform3x4>()) + TransformAlignment,
                usage: BufferUsageFlags.AccelerationStructureBuildInputReadOnlyBitKhr
                    | BufferUsageFlags.ShaderDeviceAddressBit,
                memoryUsage: MemoryUsage.Upload,
                name: "ray scene blas transforms"
            );
            retiredTransforms.Add(buffer);
            ulong aligned = (buffer.Address + TransformAlignment - 1) / TransformAlignment * TransformAlignment;
            ulong pad = aligned - buffer.Address;
            return (aligned, (nint)((byte*)buffer.Mapped + pad));
        }

        public void RetireStaleDeformed(RayScenePass pass, ReadOnlySpan<MeshInfo> meshes)
        {
            staleDeformed.Clear();
            foreach (KeyValuePair<DeformedGroupKey, CachedDeformedLevel> pair in DeformedCache)
            {
                CachedDeformedLevel entry = pair.Value;
                // Keep entries touched this frame (in DirtyDeformed or with LastUsedRun == RunCount).
                if (entry.LastUsedRun == RunCount)
                    continue;
                if (!entry.Submitted || pair.Key.HasRebasedMember(meshes) || RunCount - entry.LastUsedRun >= 2)
                {
                    if (entry.Level is { } level)
                        pass.Destroy(level);
                    staleDeformed.Add(pair.Key);
                }
            }

            foreach (DeformedGroupKey key in staleDeformed)
                DeformedCache.Remove(key);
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
            foreach (CachedDeformedLevel entry in DeformedCache.Values)
                if (entry.Level is { } level)
                    pass.Destroy(level);
            DeformedCache.Clear();
            if (top is not null)
                pass.Destroy(top);
            RayTable?.Dispose();
            TopBuffer?.Dispose();
            scratch?.Dispose();
            ReleaseRetired();
        }
    }
}
