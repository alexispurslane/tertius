using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Tertius.Simulation;

/// <summary>
/// What a render snapshot shows, apart from the entities: the tick, the camera, the ambient light of the scene, and
/// whether it shows the outlines of the frames (<see cref="World.ShowFrameOutlines"/>). The lights are the entities'.
/// </summary>
internal readonly record struct RenderView(
    long Tick,
    double Time,
    Entity Camera,
    float VerticalFov,
    AmbientLight Ambient,
    bool ShowFrameOutlines
);

/// <summary>
/// Builds render snapshots from the front tables. Every frame's pose relative to the camera's frame is computed in
/// doubles along the frame tree, so an object far away in a sibling frame is as exact as the float result allows, and
/// one near the camera is exact. Instances, lights and occluders are then written relative to the render origin, the
/// camera position at this tick.
/// </summary>
/// <remarks>
/// Builds of one tick count as one build (#107). An instance's previous pose is its pose at the build of the tick
/// before, and a second build of the same tick, such as the build of a scripted capture, gives the same previous poses,
/// whatever changed outside a tick. The builder owns every memory of a pose: of the entities, the frames, the camera, the
/// scales and the rig poses. It interpolates only when the same camera is in the same frame as at the tick before. Runs
/// at the sync point, or on the ticking thread outside a tick. A build of at least <see cref="ParallelThreshold"/> slots
/// runs on the workers, one chunk of the entity table for each work item, and the chunks join in slot order.
/// <para>
/// A generation is one value of the count of ticks that had a build: it advances at a build whose tick differs from the
/// tick of the build before. Each memory holds two generations of its item, the latest and the older one, and shifts by
/// the rule of <see cref="TickStamps"/>. A shift swaps the roles of the item's two copies, so a build writes each item
/// once, as a memory of one build did. On a second build of a tick, the latest value takes the current value. So a
/// pose that changed outside a tick is the previous pose at the next tick, which is the pose that was drawn last. The
/// count of builds advances at every build: it marks the frames that this build placed, and bounds the count of camera
/// cuts. A cut compares the camera with the camera of the build before, which the camera's memory holds as its latest
/// value until this build writes it, because the renderer resets its history between two drawn pictures.
/// </para>
/// <para>
/// <see cref="BuildPuffs"/> (RenderSnapshotBuilder.Puffs.cs) places the puffs of the puff table after a build, through
/// the frame poses of that build. A puff keeps no memory here: its previous place is its place one chord back.
/// </para>
/// <para>
/// <see cref="BuildRigPoses"/> adds the rig poses of the posed instances after the join. The two placed copies of each
/// rig pose in the entity table are the builder's memory of it, as the column of poses is of the transforms.
/// </para>
/// <para>
/// Invariants, checked by <see cref="AssertInvariants"/>:
/// <list type="bullet">
/// <item>Each remembered item holds two generations: its older stamp is below its latest stamp, or both are 0, and no
/// stamp is above the generation.</item>
/// <item>An entity's remembered pose names the frame it was relative to.</item>
/// <item>The memory is a column of the entity table, so a released entity's memory is cleared, and a new entity in a
/// reused slot never interpolates from the old one.</item>
/// <item>The generation and the count of camera cuts are each at most the count of builds.</item>
/// </list>
/// </para>
/// </remarks>
internal sealed partial class RenderSnapshotBuilder
{
    private const int RenderChunkSlots = 1024;

    /// <summary>
    /// The default of <see cref="ParallelThreshold"/>, in slots of the entity table. It comes from the first version of the
    /// builder. Unlike the thresholds of the row copy, the cell search and the routing, ter-sn28 did not measure it again.
    /// </summary>
    internal const int DefaultParallelThreshold = 8192;

    private static readonly Double3 LightForward = new(0, 0, -1);

    /// <summary>The local axis of a tube light's segment in its pose: +Y, so that an unturned tube stands upright.</summary>
    private static readonly Double3 TubeAxis = new(0, 1, 0);

    private readonly EntityTable entities;
    private readonly FrameTree frames;
    private readonly Attachments attachments;
    private readonly ParallelOptions? workers;
    private readonly Action<int> renderChunk;

    // Frame data by dense index, rebuilt at every build.
    private DPose[] relCurrent = new DPose[16];
    private DPose[] relPrevious = new DPose[16];
    private DPose[] localPrevious = new DPose[16];
    private FrameHandle[] denseFrames = new FrameHandle[16];
    private FrameHemisphere[] frameHemisphere = new FrameHemisphere[16];

    // The chain depth of each frame, 0 to 65,535, which BuildChain writes before the instances and puffs read it.
    private int[] chainDepth = new int[16];

    // Frame data by frame index.
    private int[] denseOfFrame = new int[16];
    private uint[] genOfFrame = new uint[16];

    // The build that placed each frame last, by frame index: a frame is placed by this build when it holds builds.
    private long[] frameSeen = new long[16];

    // The local pose of each frame at the two latest built ticks, by frame index.
    private TwoTicks<FrameMemory>[] frameMemory = new TwoTicks<FrameMemory>[16];

    private readonly EntityTable.Column<TwoTicks<PoseMemory>> entityPoses;
    private readonly EntityTable.Column<TwoTicks<Vector3>> entityScales;

    // The count of builds, which advances at every build.
    private long builds;

    // The generation: the count of ticks that had a build. It advances at a build whose tick differs from generationTick.
    private long generation;
    private long generationTick;

    // The camera at the two latest built ticks.
    private TwoTicks<CameraMemory> cameraMemory;

    // The camera discontinuities, which every snapshot carries as RenderSnapshot.CameraCuts.
    private long cameraCuts;

    // Inputs of the per-chunk workers for the build that is running.
    private Double3 renderOrigin;
    private bool renderInterpolate;
    private int renderSlotCount;
    private RefList<RenderInstance>[] instanceChunks = [];
    private RefList<RenderLight>[] lightChunks = [];

    // The posed instances of each chunk, by their index in the chunk, which BuildRigPoses turns into entries of the
    // snapshot after the join; and the index in the joined instances of each chunk's first instance.
    private List<PosedInstance>[] posedChunks = [];
    private int[] chunkInstanceStarts = [];

    // What the placement of the puffs knows of the build that is running: whether the build placed a camera, and whether
    // it interpolates from a build of the tick before, so that a puff's place one chord back is its previous place.
    private bool renderHasCamera;
    private bool renderFollowsTick;

    // What the outline build knows of each frame, by dense index, during one build with outlines.
    private OutlineFrame[] outlineFrames = [];

    /// <param name="entities">The entity table whose front rows the builds read.</param>
    /// <param name="frames">The frame tree whose poses the builds compose.</param>
    /// <param name="attachments">The attachment chains, whose roots decide the chain depth of an attached entity.</param>
    /// <param name="workers">The workers on which a large build runs, or null to run every build on the calling thread.</param>
    public RenderSnapshotBuilder(
        EntityTable entities,
        FrameTree frames,
        Attachments attachments,
        ParallelOptions? workers = null
    )
    {
        this.entities = entities;
        this.frames = frames;
        this.attachments = attachments;
        this.workers = workers;
        renderChunk = BuildChunk;
        entityPoses = entities.AddColumn<TwoTicks<PoseMemory>>();
        entityScales = entities.AddColumn<TwoTicks<Vector3>>();
    }

    /// <summary>
    /// The fewest slots of the entity table for which a build runs on the workers. 1 or more. Both paths fill the same
    /// snapshot, so only tests change it: at 1, every build takes the workers.
    /// </summary>
    internal int ParallelThreshold
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            field = value;
        }
    } = DefaultParallelThreshold;

    /// <summary>
    /// What a frame's gravity field means for the hemisphere ambient light, at this build. <see cref="Up"/> is the up of
    /// every entity in the frame, but a point field's center depends on the entity, and a uniform field holds only inside
    /// <see cref="Region"/> when <see cref="HasRegion"/> is set. The snapshot build reads it once per instance, so it
    /// holds no nullable box to copy.
    /// </summary>
    private struct FrameHemisphere
    {
        public HemisphereUp Up;
        public bool HasRegion;
        public BoundingBox Region;
    }

    /// <summary>
    /// The value of one remembered item at the two latest built ticks that wrote it, in two copies. A shift swaps the
    /// roles of the two copies, as the rig pose block does with its placed copies, so a write copies the current value
    /// once and a read of the older value copies nothing. All zeros is an item with no remembered value.
    /// </summary>
    private struct TwoTicks<T>
        where T : struct
    {
        public TickStamps Stamps;
        private T first;
        private T second;

        // True when second holds the latest value and first the older one.
        private bool secondIsLatest;

        /// <summary>The value at the latest generation that wrote the item.</summary>
        [UnscopedRef]
        public readonly ref readonly T Latest => ref secondIsLatest ? ref second : ref first;

        /// <summary>
        /// The value at the generation before the latest that wrote the item. After a <see cref="Write"/> that returned
        /// true, it is the item's value at the generation before.
        /// </summary>
        [UnscopedRef]
        public readonly ref readonly T Older => ref secondIsLatest ? ref first : ref second;

        /// <summary>
        /// Records <paramref name="now"/> as the value at <paramref name="generation"/>, by the rule of
        /// <see cref="TickStamps"/>. True when <see cref="Older"/> then holds the item's value at the generation before.
        /// </summary>
        public bool Write(long generation, in T now)
        {
            if (Stamps.Write(generation))
                secondIsLatest = !secondIsLatest;
            if (secondIsLatest)
                second = now;
            else
                first = now;
            return Stamps.HasPrevious(generation);
        }
    }

    /// <summary>The pose of one entity at a build that placed it, relative to its physics home then.</summary>
    private struct PoseMemory
    {
        public DPose Pose;
        public FrameHandle Frame;
    }

    /// <summary>
    /// The local pose of one frame at a build, relative to <see cref="Parent"/>, its parent in the tree as it was stored,
    /// and the frame's handle, so that a frame in a reused index never reads the old one.
    /// </summary>
    private struct FrameMemory
    {
        public DPose Local;
        public FrameHandle Frame;
        public FrameHandle Parent;
    }

    /// <summary>
    /// The camera of one build, or <see cref="Entity.Null"/> for a build without one, with its semantic frame, its physics
    /// home and its eye pose in each, and the build's tick.
    /// </summary>
    private struct CameraMemory
    {
        public Entity Camera;
        public FrameHandle Frame;
        public FrameHandle Home;
        public DPose InHome;
        public DPose InFrame;
        public long Tick;
    }

    /// <summary>A posed instance of one chunk: its index among the chunk's instances, and its entity's rig pose.</summary>
    private readonly record struct PosedInstance(int Instance, EntityTable.RigPoseBlock RigPose);

    /// <summary>What the outline build knows of one frame, by dense index.</summary>
    private struct OutlineFrame
    {
        /// <summary>How the frame moves as a numeric frame: <see cref="NumericMode.None"/> for a semantic frame.</summary>
        public NumericMode Mode;

        /// <summary>The dense index of the frame's parent in the tree as it is stored, or -1 for a root frame.</summary>
        public int Parent;

        /// <summary>
        /// The radius of the frame's outline sphere so far, in meters. For a semantic frame, it is the largest radius of the
        /// bubble from the start. For a numeric frame, it is the radius of the contents sphere: it starts at 0 and grows to
        /// the farthest reach of what the frame holds.
        /// </summary>
        public double Sphere;
    }

    /// <summary>
    /// Fills <paramref name="snapshot"/> with the current state: the instances, the lights, the atmosphere, the frame
    /// outlines when the view shows them, and the puffs of <paramref name="puffs"/>, placed after the instances through the same frame poses.
    /// Without a live camera, the snapshot has the view settings but nothing in it, and the next build does not interpolate.
    /// </summary>
    public void Build(RenderSnapshot snapshot, in RenderView view, in PuffView puffs)
    {
        CountBuild(view.Tick);
        ClearToView(snapshot, view);
        snapshot.CameraCuts = cameraCuts;
        renderHasCamera = renderFollowsTick = false;

        if (CameraPoseOf(view.Camera) is not (var cameraFrame, var cameraHome, var eyeInFrame, var cameraPose))
        {
            cameraMemory.Write(generation, default);
            return;
        }

        // Interpolate only when the same camera is in the same frame as at the tick before. Everything is placed relative
        // to the camera's physics home, which has the axes of the camera's frame: far from that frame's origin, the home is
        // near the camera, so positions near the camera stay exact. Every build writes the camera's memory, so its latest
        // value is the camera of the build before until this build writes it.
        Entity cameraOfBuildBefore = cameraMemory.Latest.Camera;
        bool hasTickBefore = cameraMemory.Write(
            generation,
            new()
            {
                Camera = view.Camera,
                Frame = cameraFrame,
                Home = cameraHome,
                InHome = cameraPose,
                InFrame = eyeInFrame,
                Tick = view.Tick,
            }
        );
        ref readonly CameraMemory before = ref cameraMemory.Older;
        bool interpolate = hasTickBefore && before.Camera == view.Camera && before.Frame == cameraFrame;
        PrepareFramePoses(cameraHome, interpolate);
        renderInterpolate = interpolate;
        if (cameraOfBuildBefore != view.Camera)
            snapshot.CameraCuts = ++cameraCuts;
        renderOrigin = cameraPose.Position;
        renderHasCamera = true;
        renderFollowsTick = interpolate && view.Tick == before.Tick + 1;

        DPose previousCamera = interpolate ? PreviousCameraPose(before, cameraFrame, cameraHome) : cameraPose;
        snapshot.Camera = new()
        {
            Position = Vector3.Zero,
            Rotation = cameraPose.Rotation.ToQuaternion(),
            PreviousPosition = (previousCamera.Position - renderOrigin).ToVector3(),
            PreviousRotation = previousCamera.Rotation.ToQuaternion(),
            VerticalFov = view.VerticalFov,
        };
        snapshot.OriginInFrame = eyeInFrame.Position;
        (long shifts, Double3 lastShift) = frames.OriginShiftsOf(cameraHome);
        snapshot.Home = new()
        {
            Id = cameraHome.Id,
            Origin = renderOrigin,
            Shifts = shifts,
            LastShift = lastShift,
        };

        // The instances and the puffs read the depths, so the chain comes first.
        BuildChain(snapshot, cameraFrame);
        BuildInstances(snapshot);
        // After the lights, among which it chooses the planet's sun.
        BuildAtmosphere(snapshot, cameraFrame);
        if (view.ShowFrameOutlines)
            BuildOutlines(snapshot);
        BuildPuffs(snapshot, puffs);
    }

    /// <summary>
    /// Counts one more build, of the tick <paramref name="tick"/>, and one more generation when the tick differs from the
    /// tick of the build before, or when no build came before.
    /// </summary>
    private void CountBuild(long tick)
    {
        builds++;
        if (generation != 0 && tick == generationTick)
            return;
        generation++;
        generationTick = tick;
    }

    /// <summary>
    /// Empties <paramref name="snapshot"/> and gives it the tick, the time, the ambient light and the field of view of
    /// <paramref name="view"/>, with a camera at the origin that has not turned.
    /// </summary>
    private static void ClearToView(RenderSnapshot snapshot, in RenderView view)
    {
        snapshot.Clear();
        snapshot.Tick = view.Tick;
        snapshot.Time = view.Time;
        snapshot.Ambient = view.Ambient;
        snapshot.Camera = new()
        {
            Rotation = Quaternion.Identity,
            PreviousRotation = Quaternion.Identity,
            VerticalFov = view.VerticalFov,
        };
        snapshot.OriginInFrame = Double3.Zero;
        snapshot.Home = default;
    }

    /// <summary>
    /// The pose of the camera of <paramref name="tickBefore"/> at the build of the tick before, relative to
    /// <paramref name="cameraHome"/> as it stood then, for a build that interpolates from it. Reads the frame poses of this
    /// build.
    /// </summary>
    private DPose PreviousCameraPose(in CameraMemory tickBefore, FrameHandle cameraFrame, FrameHandle cameraHome)
    {
        // The previous pose from the previous home, which stays exact near the camera. When a numeric update collected
        // that home, the camera's semantic frame, which is the same, places it, rounded only far from that frame's origin.
        if (tickBefore.Home == cameraHome)
            return tickBefore.InHome;
        if (FrameSeen(tickBefore.Home))
            return DPose.ComposeUnitParent(relPrevious[denseOfFrame[tickBefore.Home.Index]], tickBefore.InHome);
        return DPose.ComposeUnitParent(relPrevious[denseOfFrame[cameraFrame.Index]], tickBefore.InFrame);
    }

    /// <summary>
    /// Writes the chain of <paramref name="cameraFrame"/> into <paramref name="snapshot"/>, camera first, and the chain
    /// depth of every frame by dense index (https://github.com/alexispurslane/tertius/wiki/environment-maps-per-frame, decision 17).
    /// </summary>
    /// <remarks>
    /// A frame off the chain takes its tree parent's depth, which the dense order gives first, and a root of another tree
    /// takes the root's. A numeric frame so passes its semantic frame's depth on to the frames below it.
    /// </remarks>
    private void BuildChain(RenderSnapshot snapshot, FrameHandle cameraFrame)
    {
        Span<int> depths = chainDepth.AsSpan(0, frames.Count);
        // -1 marks a frame off the chain until the pass below gives it its depth.
        depths.Fill(-1);
        int depth = 0;
        for (FrameHandle frame = cameraFrame; !frame.IsNull; frame = frames.Parent(frame))
        {
            int dense = denseOfFrame[frame.Index];
            // PrepareFramePoses gives the previous poses, which are the current ones when the build does not interpolate.
            snapshot.Chain.Add(
                new(
                    FrameId: frame.Id,
                    Rotation: relCurrent[dense].Rotation.ToQuaternion(),
                    PreviousRotation: relPrevious[dense].Rotation.ToQuaternion()
                )
            );
            depths[dense] = Math.Min(depth++, ushort.MaxValue);
        }

        int rootDepth = Math.Min(depth - 1, ushort.MaxValue);
        for (int i = 0; i < depths.Length; i++)
        {
            if (depths[i] >= 0)
                continue;
            FrameHandle parent = frames.TreeParent(denseFrames[i]);
            depths[i] = parent.IsNull ? rootDepth : depths[denseOfFrame[parent.Index]];
        }
    }

    /// <summary>
    /// The camera's frame and physics home, and its eye pose in each: the entity pose composed with its view offset.
    /// Null if the camera is not live or owns no frame.
    /// </summary>
    private (FrameHandle Frame, FrameHandle Home, DPose InFrame, DPose InHome)? CameraPoseOf(Entity camera)
    {
        if (!entities.IsAlive(camera))
            return null;
        ref readonly TransformRow row = ref entities.FrontRow(camera);
        FrameHandle frame = row.Frame,
            home = row.PhysicsHome;
        DPose entityPose = row.Pose,
            homePose = row.HomePose;
        if (frame.IsNull)
        {
            // The owner of a root frame looks out from its own frame's origin.
            frame = home = entities.OwnedFrame(camera);
            entityPose = homePose = DPose.Identity;
            if (frame.IsNull)
                return null;
        }

        var view = Poses.Safe(entities.FrontRender(camera).ViewOffset).ToDPose();
        var inFrame = DPose.Compose(entityPose, view);
        return (frame, home, inFrame, home == frame ? inFrame : DPose.Compose(homePose, view));
    }

    /// <summary>
    /// Fills the current and previous pose of every frame relative to <paramref name="reference"/>, the camera's physics
    /// home, by dense index, and records this build's local poses in the frames' memory. The previous poses use the local
    /// poses of the build of the tick before. The poses compose along the tree from the reference, so frames near it are
    /// exact however far they are from the root.
    /// </summary>
    private void PrepareFramePoses(FrameHandle reference, bool interpolate)
    {
        int n = frames.Count;
        EnsureDenseFrameArrays(n);
        frames.ComputeRelativeTo(reference, relCurrent.AsSpan(0, n));

        for (int i = 0; i < n; i++)
        {
            FrameHandle frame = frames.AtDense(i);
            EnsureFrameIndexArrays(frame.Index);
            denseFrames[i] = frame;
            denseOfFrame[frame.Index] = i;
            genOfFrame[frame.Index] = frame.Generation;
            frameSeen[frame.Index] = builds;
        }

        ReadOnlySpan<DPose> locals = frames.LocalPosesDense;
        bool anyMoved = false;
        for (int i = 0; i < n; i++)
        {
            FrameHandle frame = denseFrames[i];
            // The local poses are relative to the parent in the tree as it is stored, numeric frames included.
            FrameHandle parent = frames.TreeParent(frame);
            DPose local = locals[i];
            // A frame that is new, or that changed parent, has no usable previous local pose.
            ref TwoTicks<FrameMemory> memory = ref frameMemory[frame.Index];
            bool hasTickBefore = memory.Write(
                generation,
                new()
                {
                    Local = local,
                    Frame = frame,
                    Parent = parent,
                }
            );
            ref readonly FrameMemory before = ref memory.Older;
            bool known = hasTickBefore && before.Frame == frame && before.Parent == parent;
            localPrevious[i] = known ? before.Local : local;
            anyMoved |= !Poses.BitEquals(localPrevious[i], local);
            frameHemisphere[i] = HemisphereOfFrame(frame, relCurrent[i].Rotation);
        }

        // The previous poses use this build's tree with the local poses of the tick before: a frame that moved since carries
        // its contents along, and equal local poses give bit-identical results.
        if (interpolate && anyMoved)
            frames.ComputeRelativeTo(reference, localPrevious.AsSpan(0, n), relPrevious.AsSpan(0, n));
        else
            relCurrent.AsSpan(0, n).CopyTo(relPrevious);
    }

    private void BuildInstances(RenderSnapshot snapshot)
    {
        renderSlotCount = entities.SlotCount;
        int chunkCount = (renderSlotCount + RenderChunkSlots - 1) / RenderChunkSlots;
        if (instanceChunks.Length < chunkCount)
        {
            int old = instanceChunks.Length;
            Array.Resize(ref instanceChunks, chunkCount);
            Array.Resize(ref lightChunks, chunkCount);
            Array.Resize(ref posedChunks, chunkCount);
            Array.Resize(ref chunkInstanceStarts, chunkCount);
            for (int i = old; i < chunkCount; i++)
            {
                instanceChunks[i] = new(64);
                lightChunks[i] = new(4);
                posedChunks[i] = [];
            }
        }

        if (workers != null && renderSlotCount >= ParallelThreshold)
            Parallel.For(fromInclusive: 0, toExclusive: chunkCount, parallelOptions: workers, body: renderChunk);
        else
            for (int c = 0; c < chunkCount; c++)
                BuildChunk(c);

        // Join the chunks in order, so that the instance order does not depend on threads.
        int instances = 0,
            lights = 0;
        for (int c = 0; c < chunkCount; c++)
        {
            instances += instanceChunks[c].Count;
            lights += lightChunks[c].Count;
        }

        CollectionsMarshal.SetCount(snapshot.Instances, instances);
        CollectionsMarshal.SetCount(snapshot.Lights, lights);
        Span<RenderInstance> instanceSpan = CollectionsMarshal.AsSpan(snapshot.Instances);
        Span<RenderLight> lightSpan = CollectionsMarshal.AsSpan(snapshot.Lights);
        for (int c = 0; c < chunkCount; c++)
        {
            chunkInstanceStarts[c] = instances - instanceSpan.Length;
            instanceChunks[c].AsSpan().CopyTo(instanceSpan);
            instanceSpan = instanceSpan[instanceChunks[c].Count..];
            lightChunks[c].AsSpan().CopyTo(lightSpan);
            lightSpan = lightSpan[lightChunks[c].Count..];
            instanceChunks[c].Clear();
            lightChunks[c].Clear();
        }

        BuildRigPoses(snapshot, chunkCount);
    }

    /// <summary>
    /// Adds the rig pose of every posed instance to <paramref name="snapshot"/>, and places it in the rig pose's memory
    /// (https://github.com/alexispurslane/tertius/wiki/skinning-and-morphs, "The rig pose in the snapshot"). The previous rig pose follows the rule of the
    /// previous transforms: the placed copy of the tick before when the build interpolates, and the current one otherwise.
    /// </summary>
    /// <remarks>
    /// It runs after the join, because an entry names its instance by its index in the joined list, and on the calling
    /// thread in chunk order, so that the entries come in instance order whatever threads built the chunks.
    /// </remarks>
    private void BuildRigPoses(RenderSnapshot snapshot, int chunkCount)
    {
        for (int c = 0; c < chunkCount; c++)
        {
            foreach (PosedInstance posed in posedChunks[c])
            {
                EntityTable.RigPoseBlock rigPose = posed.RigPose;
                // Every build places the rig pose, also one that does not interpolate, so that the next tick finds it.
                bool placedAtTickBefore = rigPose.Place(generation);
                bool fromTickBefore = renderInterpolate && placedAtTickBefore;
                ReadOnlySpan<Pose> joints = rigPose.FrontJoints;
                ReadOnlySpan<float> weights = rigPose.FrontWeights;
                snapshot.AddRigPose(
                    instance: chunkInstanceStarts[c] + posed.Instance,
                    joints: joints,
                    previousJoints: fromTickBefore ? rigPose.PreviousJoints : joints,
                    weights: weights,
                    previousWeights: fromTickBefore ? rigPose.PreviousWeights : weights
                );
            }

            posedChunks[c].Clear();
        }
    }

    private void BuildChunk(int chunk)
    {
        RefList<RenderInstance> instances = instanceChunks[chunk];
        RefList<RenderLight> lights = lightChunks[chunk];
        List<PosedInstance> posed = posedChunks[chunk];
        int start = chunk * RenderChunkSlots;
        int end = Math.Min(start + RenderChunkSlots, renderSlotCount);
        Double3 origin = renderOrigin;
        foreach (Entity entity in entities.LiveEntitiesIn(start, end - start))
        {
            ref readonly RenderData render = ref entities.FrontRender(entity);
            bool visible = Draws(render);
            if (!visible && !render.Light.HasValue)
                continue;
            if (
                !TryGetRenderPoses(
                    entity: entity,
                    current: out DPose current,
                    previous: out DPose previous,
                    dense: out int dense,
                    place: out Vector3 place
                )
            )
                continue;

            ushort depth = ChainDepthOf(entity, dense);
            if (visible)
            {
                // One render row per entity, so every instance is part 0. The renderer numbers the parts of a model.
                ref RenderInstance instance = ref instances.AddRef();
                instance = RenderInstance.Create(
                    mesh: render.Mesh,
                    material: render.Material,
                    position: (current.Position - origin).ToVector3(),
                    rotation: current.Rotation.ToQuaternion(),
                    scale: render.Scale,
                    boundingRadius: render.BoundingRadius,
                    hemisphere: HemisphereOf(dense, place, current.Position),
                    chainDepth: depth,
                    flags: CanMove(entity) ? render.Flags | RenderFlags.CanMove : render.Flags,
                    entityIndex: entity.Index,
                    part: 0,
                    entityGeneration: entity.Generation,
                    positionInHome: current.Position
                );
                instance.Model = render.Model;
                instance.PreviousPosition = (previous.Position - origin).ToVector3();
                instance.PreviousRotation = previous.Rotation.ToQuaternion();
                instance.PreviousScale = PreviousScaleOf(entity, render.Scale);
                if (entities.RigPoseOf(entity) is { } rigPose)
                    posed.Add(new(Instance: instances.Count - 1, RigPose: rigPose));
            }

            AddLight(
                lights: lights,
                entity: entity,
                light: render.Light,
                current: current,
                previous: previous,
                origin: origin,
                chainDepth: depth
            );
        }
    }

    /// <summary>
    /// Whether <paramref name="render"/> draws an instance: it has <see cref="RenderFlags.Visible"/> and a mesh or a model.
    /// A default mesh and model are none, so a row that never set either draws nothing even with Visible set.
    /// </summary>
    private static bool Draws(in RenderData render)
    {
        bool hasVisible = (render.Flags & RenderFlags.Visible) != 0;
        bool hasShape = !render.Mesh.IsNone || !render.Model.IsNone;
        return hasVisible && hasShape;
    }

    /// <summary>
    /// The scale of <paramref name="entity"/> at the tick before, by the rule of the previous transforms: the remembered
    /// scale when this build interpolates and the build of the tick before drew the entity, and <paramref name="scale"/>
    /// otherwise. Remembers <paramref name="scale"/> as the scale of this tick.
    /// </summary>
    private Vector3 PreviousScaleOf(Entity entity, Vector3 scale)
    {
        ref TwoTicks<Vector3> memory = ref entityScales[entity];
        bool hasTickBefore = memory.Write(generation, scale);
        return renderInterpolate && hasTickBefore ? memory.Older : scale;
    }

    /// <summary>
    /// Adds the <see cref="RenderLight"/> of <paramref name="light"/>, carried by <paramref name="entity"/> at
    /// <paramref name="current"/> and at <paramref name="previous"/> in the camera's frame, relative to
    /// <paramref name="origin"/>, with the entity's <paramref name="chainDepth"/>. The default light holds no case, so the
    /// entity adds no light.
    /// </summary>
    private static void AddLight(
        RefList<RenderLight> lights,
        Entity entity,
        in LightData light,
        in DPose current,
        in DPose previous,
        Double3 origin,
        ushort chainDepth
    )
    {
        switch (light)
        {
            case PointLightData
            {
                Offset: var offset,
                Color: var color,
                Power: var power,
                Radius: var radius,
                CastsShadow: var castsShadow
            }:
                lights.AddRef() = new PointRenderLight(
                    EntityIndex: entity.Index,
                    EntityGeneration: entity.Generation,
                    Position: (LightPose(current, offset).Position - origin).ToVector3(),
                    PreviousPosition: (LightPose(previous, offset).Position - origin).ToVector3(),
                    Color: color,
                    Power: power,
                    Radius: radius,
                    CastsShadow: castsShadow,
                    ChainDepth: chainDepth
                );
                break;
            case SpotLightData
            {
                Offset: var offset,
                Color: var color,
                Power: var power,
                Radius: var radius,
                CastsShadow: var castsShadow,
                InnerConeAngle: var innerConeAngle,
                OuterConeAngle: var outerConeAngle
            }:
            {
                DPose pose = LightPose(current, offset);
                DPose previousPose = LightPose(previous, offset);
                lights.AddRef() = new SpotRenderLight(
                    EntityIndex: entity.Index,
                    EntityGeneration: entity.Generation,
                    Position: (pose.Position - origin).ToVector3(),
                    PreviousPosition: (previousPose.Position - origin).ToVector3(),
                    Direction: pose.Rotation.Rotate(LightForward).ToVector3(),
                    PreviousDirection: previousPose.Rotation.Rotate(LightForward).ToVector3(),
                    Color: color,
                    Power: power,
                    Radius: radius,
                    CastsShadow: castsShadow,
                    InnerConeAngle: innerConeAngle,
                    OuterConeAngle: outerConeAngle,
                    ChainDepth: chainDepth
                );
                break;
            }
            case TubeLightData
            {
                Offset: var offset,
                Color: var color,
                Power: var power,
                Radius: var radius,
                Length: var length,
                CastsShadow: var castsShadow
            }:
            {
                DPose pose = LightPose(current, offset);
                DPose previousPose = LightPose(previous, offset);
                lights.AddRef() = new TubeRenderLight(
                    EntityIndex: entity.Index,
                    EntityGeneration: entity.Generation,
                    Position: (pose.Position - origin).ToVector3(),
                    PreviousPosition: (previousPose.Position - origin).ToVector3(),
                    Axis: pose.Rotation.Rotate(TubeAxis).ToVector3(),
                    PreviousAxis: previousPose.Rotation.Rotate(TubeAxis).ToVector3(),
                    Color: color,
                    Power: power,
                    Radius: radius,
                    Length: length,
                    CastsShadow: castsShadow,
                    ChainDepth: chainDepth
                );
                break;
            }
            case RectLightData
            {
                Offset: var offset,
                Color: var color,
                Power: var power,
                Width: var width,
                Height: var height,
                CastsShadow: var castsShadow
            }:
            {
                DPose pose = LightPose(current, offset);
                DPose previousPose = LightPose(previous, offset);
                lights.AddRef() = new RectRenderLight(
                    EntityIndex: entity.Index,
                    EntityGeneration: entity.Generation,
                    Position: (pose.Position - origin).ToVector3(),
                    PreviousPosition: (previousPose.Position - origin).ToVector3(),
                    Rotation: pose.Rotation.ToQuaternion(),
                    PreviousRotation: previousPose.Rotation.ToQuaternion(),
                    Color: color,
                    Power: power,
                    Width: width,
                    Height: height,
                    CastsShadow: castsShadow,
                    ChainDepth: chainDepth
                );
                break;
            }
            case WindowLightData
            {
                Offset: var offset,
                Corner0: var corner0,
                Corner1: var corner1,
                Corner2: var corner2,
                Corner3: var corner3
            }:
            {
                DPose pose = LightPose(current, offset);
                DPose previousPose = LightPose(previous, offset);
                lights.AddRef() = new WindowRenderLight(
                    EntityIndex: entity.Index,
                    EntityGeneration: entity.Generation,
                    Position: (pose.Position - origin).ToVector3(),
                    PreviousPosition: (previousPose.Position - origin).ToVector3(),
                    Rotation: pose.Rotation.ToQuaternion(),
                    PreviousRotation: previousPose.Rotation.ToQuaternion(),
                    Corner0: new(corner0, 0),
                    Corner1: new(corner1, 0),
                    Corner2: new(corner2, 0),
                    Corner3: new(corner3, 0),
                    ChainDepth: chainDepth
                );
                break;
            }
            case null:
                break;
            default:
                throw new UnreachableException($"The light {light} has a case that the snapshot does not draw.");
        }
    }

    /// <summary>
    /// The pose of a light in the camera's frame: the pose of the entity that carries it, composed with the light's offset.
    /// A zeroed rotation in the offset, as in a defaulted pose, counts as the identity.
    /// </summary>
    private static DPose LightPose(in DPose carrier, Pose offset) =>
        // The rotation of the carrier is unit length, because TryGetRenderPoses gives the pose of a frame or the result of
        // ComposeUnitParent.
        DPose.ComposeUnitParent(carrier, Poses.Safe(offset).ToDPose());

    /// <summary>
    /// The chain depth of <paramref name="entity"/>, whose own frame has the dense index <paramref name="dense"/>
    /// (https://github.com/alexispurslane/tertius/wiki/environment-maps-per-frame, "The snapshot: the chain and the chain
    /// depths"). An attached entity is part of its chain's root for the chain: when the root owns a frame, the entity
    /// takes that frame's depth, as the root does. So the art attached to a ship's hull takes the cabin's map from inside.
    /// Any other entity takes the depth of its own frame.
    /// </summary>
    private ushort ChainDepthOf(Entity entity, int dense)
    {
        Entity root = attachments.RootOf(entity);
        FrameHandle owned = root.IsNull ? FrameHandle.Null : entities.OwnedFrame(root);
        if (!owned.IsNull && FrameSeen(owned))
            dense = denseOfFrame[owned.Index];
        return (ushort)chainDepth[dense];
    }

    /// <summary>
    /// Whether <paramref name="entity"/> can move on its own in the frame that holds it (<see cref="RenderFlags.CanMove"/>):
    /// its body, or the body of its attachment chain's root, is not static. A root that owns a frame cannot: its hull moves
    /// with its frame, so it stays at rest for a camera on board, as everything else in the frame does.
    /// </summary>
    private bool CanMove(Entity entity)
    {
        Entity root = attachments.RootOf(entity);
        Entity carrier = root.IsNull ? entity : root;
        return entities.OwnedFrame(carrier).IsNull && entities.Body(carrier) is { Motion: not BodyMotion.Static };
    }

    /// <summary>
    /// The entity's pose relative to the camera frame now and at the tick before. A frame owner uses its frame's
    /// pose. Any other entity composes its frame's pose with its own; its previous pose uses the frame it was in then,
    /// so a hand-off interpolates smoothly. False for an entity whose frame this build did not place. After a sync point
    /// every live entity is in a live frame, so that only guards against a broken table.
    /// </summary>
    /// <param name="dense">The dense index of the entity's own frame: the frame that it owns, or else the frame that it
    /// is in.</param>
    /// <param name="place">The entity's position in that frame: zero for a frame owner, which is its frame's origin.</param>
    // Kept as a Try method: RenderSnapshotBenchmarks.Build (Release, short job, in-process) took 914,002 ns (flat) and
    // 950,777 ns (frames1000) with this out form, and 1,099,087 ns and 1,142,552 ns when the method returned a nullable
    // tuple of about 140 bytes.
    private bool TryGetRenderPoses(
        Entity entity,
        out DPose current,
        out DPose previous,
        out int dense,
        out Vector3 place
    )
    {
        FrameHandle own = entities.OwnedFrame(entity);
        if (!own.IsNull)
        {
            if (!FrameSeen(own))
            {
                current = previous = default;
                (dense, place) = (0, Vector3.Zero);
                return false;
            }

            dense = denseOfFrame[own.Index];
            place = Vector3.Zero;
            current = relCurrent[dense];
            previous = renderInterpolate ? relPrevious[dense] : current;
            return true;
        }

        ref readonly TransformRow row = ref entities.FrontRow(entity);
        if (!FrameSeen(row.Frame))
        {
            current = previous = default;
            (dense, place) = (0, Vector3.Zero);
            return false;
        }

        dense = denseOfFrame[row.Frame.Index];
        place = row.Pose.Position.ToVector3();
        // The entity is placed from its physics home, which is in the tree below its frame, so a position near the camera
        // stays exact far from the frame's origin. Numeric frames do not rotate, so the pose in the home has the row's rotation.
        FrameHandle home = row.PhysicsHome;
        DPose inHome = row.HomePose;
        // The parent of each composition is the pose of a frame relative to the camera's home. ComputeRelativeTo gives the
        // identity or a result of DPose.Compose for it, and Compose normalizes the rotation of its result, so the parent is
        // unit length. The rotation of the entity's own pose is not always, because a program wrote it or Jolt gave it, and
        // the result is normalized in any case. ComposeUnitParent skips the division that DPose.Compose spends on every
        // entity to normalize the parent. In a build with contracts, it checks that the parent is unit length.
        current = DPose.ComposeUnitParent(relCurrent[denseOfFrame[home.Index]], inHome);
        previous = current;
        ref TwoTicks<PoseMemory> memory = ref entityPoses[entity];
        bool hasTickBefore = memory.Write(generation, new() { Pose = inHome, Frame = home });
        ref readonly PoseMemory before = ref memory.Older;
        if (renderInterpolate && hasTickBefore && FrameSeen(before.Frame))
            previous = DPose.ComposeUnitParent(relPrevious[denseOfFrame[before.Frame.Index]], before.Pose);
        return true;
    }

    /// <summary>
    /// What a frame's gravity field means for the hemisphere ambient light: a uniform field points up against its
    /// acceleration, turned by <paramref name="rotation"/> into the axes of the camera's frame; a point field leads up
    /// away from the frame's origin; no field, or one that pulls nowhere, mixes evenly. The frame's proper acceleration
    /// does not count, so thrust never turns the up. (User)
    /// </summary>
    private FrameHemisphere HemisphereOfFrame(FrameHandle frame, DQuaternion rotation) =>
        frames.Gravity(frame) switch
        {
            UniformGravity { Acceleration: var acceleration, Region: var region } when acceleration != Vector3.Zero =>
                new()
                {
                    Up = HemisphereUp.Along(rotation.Rotate((Double3)(-acceleration)).Normalized().ToVector3()),
                    HasRegion = region.HasValue,
                    Region = region.GetValueOrDefault(),
                },
            PointGravity { Mu: > 0 } => new() { Up = HemisphereUp.AwayFrom(Vector3.Zero) },
            // A field without a pull, and no field, give the even mix.
            UniformGravity or PointGravity or null => default,
        };

    /// <summary>
    /// Which way is up for the hemisphere ambient light of a placed entity: its own frame's, at its place. A frame owner
    /// is its frame, so it takes its frame's up at the frame's origin; any other entity takes the up of the frame that it
    /// is in. A uniform field holds only inside its region.
    /// </summary>
    /// <param name="dense">The dense index of the entity's own frame.</param>
    /// <param name="place">The entity's position in that frame.</param>
    /// <param name="position">The entity's position relative to the camera's physics home, which a point field's center
    /// is given relative to.</param>
    private HemisphereUp HemisphereOf(int dense, Vector3 place, Double3 position)
    {
        ref readonly FrameHemisphere frame = ref frameHemisphere[dense];
        if (frame.Up is UpAwayFrom)
            return HemisphereUp.AwayFrom((relCurrent[dense].Position - position).ToVector3());
        if (frame.HasRegion && !frame.Region.Contains(place))
            return HemisphereUp.Even;
        return frame.Up;
    }

    /// <summary>True for a live frame that this build has placed.</summary>
    private bool FrameSeen(FrameHandle frame) =>
        !frame.IsNull
        && (uint)frame.Index < (uint)frameSeen.Length
        && frameSeen[frame.Index] == builds
        && genOfFrame[frame.Index] == frame.Generation;

    /// <summary>
    /// Adds the outline of each frame that has a parent to <paramref name="snapshot"/>, in the dense order of the tree, on
    /// the calling thread: a semantic frame's bubble, and a numeric frame's contents sphere. A root frame has no outline,
    /// because nothing enters or leaves it. Each center and rotation is the frame's pose relative to the camera's physics
    /// home, which also places the instances, less the render origin.
    /// </summary>
    /// <remarks>
    /// The contents sphere of a numeric frame is the smallest sphere centred on its origin that holds the bounding sphere of
    /// each body whose physics home it is and the outline sphere of each frame whose parent in the tree, as the tree stores
    /// it, is this frame. The outline sphere of a frame is the smallest sphere centred on its origin that holds its outline:
    /// the largest radius of the bubble for a semantic frame, and the contents sphere for a numeric frame. A largest value
    /// does not depend on the order of the bodies, but the list does, so it keeps the dense order, which every run shares.
    /// The radii are doubles until each narrows to a float in its outline.
    /// </remarks>
    private void BuildOutlines(RenderSnapshot snapshot)
    {
        int n = frames.Count;
        if (outlineFrames.Length < n)
            outlineFrames = new OutlineFrame[Math.Max(n, outlineFrames.Length * 2)];
        Span<OutlineFrame> outline = outlineFrames.AsSpan(0, n);
        for (int i = 0; i < n; i++)
        {
            FrameHandle frame = denseFrames[i];
            FrameHandle parent = frames.TreeParent(frame);
            NumericMode mode = frames.Numeric(frame);
            outline[i] = new()
            {
                Mode = mode,
                Parent = parent.IsNull ? -1 : denseOfFrame[parent.Index],
                Sphere = mode == NumericMode.None ? frames.Bounds(frame).MaxRadius : 0,
            };
        }

        GrowNumericFramesByBodies(outline);
        GrowNumericFramesByChildren(outline);
        AddOutlines(snapshot, outline);
    }

    /// <summary>
    /// Grows the contents sphere of each numeric physics home in <paramref name="outline"/> to the far side of the bounding
    /// sphere of each body in it: its position in the home plus the radius that the entity table kept at its spawn.
    /// </summary>
    private void GrowNumericFramesByBodies(Span<OutlineFrame> outline)
    {
        foreach (Entity entity in entities.BodyEntities)
        {
            ref readonly TransformRow row = ref entities.FrontRow(entity);
            FrameHandle home = row.PhysicsHome;
            if (!FrameSeen(home))
                continue;
            ref OutlineFrame frame = ref outline[denseOfFrame[home.Index]];
            if (frame.Mode != NumericMode.None)
                frame.Sphere = Math.Max(frame.Sphere, row.HomePosition.Length + entities.BodyBoundingRadius(entity));
        }
    }

    /// <summary>
    /// Grows the contents sphere of each numeric frame in <paramref name="outline"/> to the far side of the outline sphere of
    /// each of its children.
    /// </summary>
    private void GrowNumericFramesByChildren(Span<OutlineFrame> outline)
    {
        // A semantic frame's sphere stays its bubble, so what reaches out of a bubble grows nothing. A parent comes before
        // its children in the dense order, so the walk from the last frame to the first finishes each frame's sphere before
        // its parent reads it.
        ReadOnlySpan<DPose> locals = frames.LocalPosesDense;
        for (int i = outline.Length - 1; i >= 0; i--)
        {
            ref readonly OutlineFrame frame = ref outline[i];
            if (frame.Parent < 0)
                continue;
            ref OutlineFrame parent = ref outline[frame.Parent];
            if (parent.Mode != NumericMode.None)
                parent.Sphere = Math.Max(parent.Sphere, locals[i].Position.Length + frame.Sphere);
        }
    }

    /// <summary>Adds the outline of each frame in <paramref name="outline"/> that has a parent to <paramref name="snapshot"/>.</summary>
    private void AddOutlines(RenderSnapshot snapshot, ReadOnlySpan<OutlineFrame> outline)
    {
        Double3 origin = renderOrigin;
        for (int i = 0; i < outline.Length; i++)
        {
            ref readonly OutlineFrame frame = ref outline[i];
            if (frame.Parent < 0)
                continue;
            ref readonly DPose pose = ref relCurrent[i];
            var center = (pose.Position - origin).ToVector3();
            float radius = (float)frame.Sphere;
            snapshot.Outlines.Add(
                frame.Mode switch
                {
                    NumericMode.None => new SemanticOutline(
                        center,
                        pose.Rotation.ToQuaternion(),
                        frames.Bounds(denseFrames[i]).Radii
                    ),
                    NumericMode.Falling => new FallingOutline(center, radius),
                    NumericMode.Resting => new RestingOutline(center, radius),
                    NumericMode.Nesting => new NestingOutline(center, radius),
                    NumericMode.Following => new FollowingOutline(center, radius),
                }
            );
        }
    }

    private void EnsureDenseFrameArrays(int n)
    {
        if (relCurrent.Length >= n)
            return;
        int size = Math.Max(n, relCurrent.Length * 2);
        Array.Resize(ref relCurrent, size);
        Array.Resize(ref relPrevious, size);
        Array.Resize(ref localPrevious, size);
        Array.Resize(ref denseFrames, size);
        Array.Resize(ref frameHemisphere, size);
        Array.Resize(ref chainDepth, size);
    }

    private void EnsureFrameIndexArrays(int index)
    {
        if (index < denseOfFrame.Length)
            return;
        int size = Math.Max(index + 1, denseOfFrame.Length * 2);
        Array.Resize(ref denseOfFrame, size);
        Array.Resize(ref genOfFrame, size);
        Array.Resize(ref frameSeen, size);
        Array.Resize(ref frameMemory, size);
    }

    /// <summary>
    /// Checks the invariants in the class comment. O(capacity): a pass over the whole memory columns, the frames' memory
    /// and the rig poses of the live entities.
    /// </summary>
    internal void AssertInvariants()
    {
        AssertEntityMemoryInvariants();
        foreach (ref readonly TwoTicks<FrameMemory> memory in frameMemory.AsSpan())
            Contract.Invariant(memory.Stamps.Holds(generation));
        Contract.Invariant(cameraMemory.Stamps.Holds(generation));
        Contract.Invariant(generation >= 0 && generation <= builds && cameraCuts >= 0 && cameraCuts <= builds);
    }

    /// <summary>
    /// Checks the two generations of the entities' memories, the poses, the scales and the placed rig poses, and that each
    /// remembered pose names its frame. Part of <see cref="AssertInvariants"/>.
    /// </summary>
    private void AssertEntityMemoryInvariants()
    {
        foreach (ref readonly TwoTicks<PoseMemory> memory in entityPoses.AsSpan())
        {
            bool framesNamed =
                (memory.Stamps.Latest == 0 || !memory.Latest.Frame.IsNull)
                && (memory.Stamps.Older == 0 || !memory.Older.Frame.IsNull);
            Contract.Invariant(memory.Stamps.Holds(generation) && framesNamed);
        }

        foreach (ref readonly TwoTicks<Vector3> memory in entityScales.AsSpan())
            Contract.Invariant(memory.Stamps.Holds(generation));
        foreach (Entity entity in entities.LiveEntitiesIn(0, entities.SlotCount))
            if (entities.RigPoseOf(entity) is { } rigPose)
                Contract.Invariant(rigPose.PlacedStamps.Holds(generation));
    }
}
