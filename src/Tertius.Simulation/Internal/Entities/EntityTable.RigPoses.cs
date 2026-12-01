using System.Runtime.InteropServices;

namespace Tertius.Simulation;

internal sealed partial class EntityTable
{
    // The block of each live slot whose entity spawned with a rig pose, and null for every other slot.
    private readonly SlotColumn<RigPoseBlock?> rigPoses;

    // The blocks of the entities that died, by their shape, for the next spawn of that shape. A world whose posed entities
    // only come and go so allocates nothing once its pool holds every shape.
    private readonly Dictionary<(int Joints, int Weights), Stack<RigPoseBlock>> rigPosePool = [];

    /// <summary>
    /// The rig pose of the live entity <paramref name="entity"/>, which spawned with one, or null for an entity without a
    /// rig pose. The snapshot builder reads the front copy and writes the placed copy. Throws
    /// <see cref="StaleEntityException"/> for a stale handle. Worker-safe.
    /// </summary>
    public RigPoseBlock? RigPoseOf(Entity entity) => rigPoses[LiveSlot(entity)];

    /// <summary>
    /// Gives the live entity <paramref name="entity"/>, which has no rig pose, the rig pose of its spawn: a block of its
    /// shape from the pool, or a new one, with <paramref name="pose"/> in all four copies. Part of a spawn, outside the
    /// gameplay part of a tick. Throws <see cref="StaleEntityException"/> for a stale handle.
    /// </summary>
    public void SetSpawnRigPose(Entity entity, RigPose pose)
    {
        uint slot = LiveSlot(entity);
        Contract.Requires(!GameplayRunning && rigPoses[slot] is null);
        (int Joints, int Weights) shape = (pose.Joints.Length, pose.Weights.Length);
        RigPoseBlock? block = null;
        if (rigPosePool.TryGetValue(shape, out Stack<RigPoseBlock>? pooled))
            pooled.TryPop(out block);
        block ??= new(jointCount: shape.Joints, weightCount: shape.Weights);
        block.Reset(pose);
        rigPoses[slot] = block;
    }

    /// <summary>
    /// The running entity's back rig pose, for writing. It marks the render row dirty, so that the sync point copies the
    /// rig pose with it. Throws <see cref="InvalidOperationException"/> for an entity that spawned without a rig pose, and
    /// <see cref="StaleEntityException"/> for a stale handle. Worker-safe for the running entity.
    /// </summary>
    public RigPoseWriter WritableRigPose(Entity entity)
    {
        uint slot = LiveSlot(entity);
        Contract.Requires(GameplayRunning);
        RigPoseBlock block =
            rigPoses[slot]
            ?? throw new InvalidOperationException(
                $"{entity} spawned without a rig pose, so it has none to write. Give its spawn a SpawnDesc.RigPose."
            );
        MarkDirty(slot, SlotFlags.RenderDirty);
        return new(block.BackJoints, block.BackWeights);
    }

    /// <summary>Returns the block of a slot that the table releases to the pool. Part of <see cref="Release"/>.</summary>
    private void ReturnRigPose(uint slot)
    {
        if (rigPoses[slot] is not { } block)
            return;
        (int Joints, int Weights) shape = (block.JointCount, block.WeightCount);
        if (!rigPosePool.TryGetValue(shape, out Stack<RigPoseBlock>? pooled))
            rigPosePool.Add(shape, pooled = new());
        pooled.Push(block);
    }

    /// <summary>
    /// The invariants of the rig poses: a slot that is not live has no block, no block belongs to two slots or to a slot and
    /// the pool, each pooled block is in the stack of its shape, and a slot whose render row is clean has equal front and
    /// back rig poses. Part of <see cref="AssertInvariants"/>.
    /// </summary>
    private void AssertRigPoseInvariants()
    {
        var owned = new HashSet<RigPoseBlock>(ReferenceEqualityComparer.Instance);
        for (int slot = 0; slot < slotCount; slot++)
        {
            if (rigPoses[slot] is not { } block)
                continue;
            bool firstOwner = owned.Add(block);
            Contract.Invariant(state[slot] == SlotState.Live && firstOwner);
            block.AssertShape();
            if ((flags[slot] & SlotFlags.RenderDirty) == 0)
                Contract.Invariant(block.FrontEqualsBack());
        }

        foreach (((int Joints, int Weights) shape, Stack<RigPoseBlock> pooled) in rigPosePool)
        foreach (RigPoseBlock block in pooled)
        {
            Contract.Invariant(!owned.Contains(block) && (block.JointCount, block.WeightCount) == shape);
            block.AssertShape();
        }
    }

    /// <summary>
    /// The rig pose of one posed entity, in four copies of its J joint poses and W weights (https://github.com/alexispurslane/tertius/wiki/skinning-and-morphs,
    /// "The rig pose in the simulation"): the back, which the entity writes in its tick, the front, which the sync point
    /// copies from the back, and two placed copies, which are the snapshot builder's memory of the rig pose at the two
    /// latest built ticks that placed it (#107).
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>Each kind of value lives in one array of four copies, back, front and the two placed copies, each of the
    /// block's count.</item>
    /// <item><see cref="PlacedStamps"/> holds the generations of the two placed copies, by the rule of
    /// <see cref="TickStamps"/>. A shift swaps the roles of the two placed copies, so that a placement copies the front
    /// once, as with one placed copy.</item>
    /// </list>
    /// </remarks>
    internal sealed class RigPoseBlock(int jointCount, int weightCount)
    {
        // The copies in each array: back, front, then the two placed copies.
        private const int Copies = 4;
        private const int FirstPlaced = 2;

        private readonly Pose[] joints = new Pose[Copies * jointCount];
        private readonly float[] weights = new float[Copies * weightCount];
        private TickStamps placedStamps;

        // The copy that holds the latest placement, FirstPlaced or FirstPlaced + 1. The other placed copy holds the older.
        private int latestCopy = FirstPlaced;

        public int JointCount { get; } = jointCount;
        public int WeightCount { get; } = weightCount;

        /// <summary>The generations that wrote the two placed copies, or zeros when no build has since the spawn.</summary>
        public TickStamps PlacedStamps => placedStamps;

        public Span<Pose> BackJoints => joints.AsSpan(0, JointCount);
        public Span<float> BackWeights => weights.AsSpan(0, WeightCount);
        public ReadOnlySpan<Pose> FrontJoints => joints.AsSpan(JointCount, JointCount);
        public ReadOnlySpan<float> FrontWeights => weights.AsSpan(WeightCount, WeightCount);

        /// <summary>
        /// The joint poses of the older placed copy: after a <see cref="Place"/> that returned true, the joint poses at the
        /// generation before.
        /// </summary>
        public ReadOnlySpan<Pose> PreviousJoints => joints.AsSpan(OlderCopy * JointCount, JointCount);

        /// <summary>The morph weights of the older placed copy, as <see cref="PreviousJoints"/>.</summary>
        public ReadOnlySpan<float> PreviousWeights => weights.AsSpan(OlderCopy * WeightCount, WeightCount);

        private int OlderCopy => 2 * FirstPlaced + 1 - latestCopy;

        /// <summary>Writes <paramref name="pose"/>, of the block's shape, into all four copies, with no build's stamp.</summary>
        public void Reset(RigPose pose)
        {
            Contract.Requires(pose.Joints.Length == JointCount && pose.Weights.Length == WeightCount);
            for (int copy = 0; copy < Copies; copy++)
            {
                pose.Joints.AsSpan().CopyTo(joints.AsSpan(copy * JointCount, JointCount));
                pose.Weights.AsSpan().CopyTo(weights.AsSpan(copy * WeightCount, WeightCount));
            }

            placedStamps = default;
            latestCopy = FirstPlaced;
        }

        /// <summary>Copies the back copy into the front copy: step 8 of the sync point, with the render row.</summary>
        public void CopyBackToFront()
        {
            joints.AsSpan(0, JointCount).CopyTo(joints.AsSpan(JointCount, JointCount));
            weights.AsSpan(0, WeightCount).CopyTo(weights.AsSpan(WeightCount, WeightCount));
        }

        /// <summary>
        /// Copies the front copy into the latest placed copy at the generation <paramref name="generation"/>, by the rule of
        /// <see cref="TickStamps"/>. True when <see cref="PreviousJoints"/> and <see cref="PreviousWeights"/> then hold the
        /// rig pose at the generation before.
        /// </summary>
        public bool Place(long generation)
        {
            if (placedStamps.Write(generation))
                latestCopy = OlderCopy;
            FrontJoints.CopyTo(joints.AsSpan(latestCopy * JointCount, JointCount));
            FrontWeights.CopyTo(weights.AsSpan(latestCopy * WeightCount, WeightCount));
            return placedStamps.HasPrevious(generation);
        }

        /// <summary>True when the front copy equals the back copy bit for bit.</summary>
        public bool FrontEqualsBack() => BitEquals(BackJoints, FrontJoints) && BitEquals(BackWeights, FrontWeights);

        /// <summary>
        /// Checks that the arrays hold four copies of the block's counts, that the latest placed copy is one of the two, and
        /// that the older placed stamp is below the latest. The snapshot builder checks the stamps against its generation.
        /// </summary>
        public void AssertShape() =>
            // Stryker disable once Logical : judgment call, only a bug fails this check, and no test can build a block whose private fields break it.
            Contract.Invariant(
                joints.Length == Copies * JointCount
                    && weights.Length == Copies * WeightCount
                    && latestCopy is FirstPlaced or FirstPlaced + 1
                    && placedStamps.Holds(placedStamps.Latest)
            );

        private static bool BitEquals<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b)
            where T : unmanaged => MemoryMarshal.AsBytes(a).SequenceEqual(MemoryMarshal.AsBytes(b));
    }
}
