using System.Reflection;
using AwesomeAssertions;

namespace Tertius.Simulation.Tests;

/// <summary>
/// The render snapshot builder's invariant check refuses each invariant of its documented list when it breaks (#107):
/// a memory whose two stamps break the rule of two generations, a remembered entity pose that names no frame, and a
/// generation or a count of camera cuts above the count of builds. The rig pose block's shape check refuses a block of
/// the wrong shape. No operation of the builder can make such a state, so the tests damage the private memory on
/// purpose by reflection, as <see cref="Inside"/> does for the world's subsystems. Each test damages an entry past the
/// slots in use, whose values are all zeros, so that only the damage can fail the check.
/// </summary>
public sealed class RenderSnapshotBuilderInvariantTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [Theory]
    [InlineData("entityPoses")]
    [InlineData("entityScales")]
    [InlineData("frameMemory")]
    [InlineData("cameraMemory")]
    public void AMemoryWhoseOlderStampIsNotBelowItsLatestFailsTheCheck(string memory)
    {
        using var test = new TestWorld();
        RenderSnapshotBuilder builder = BuilderAfterTwoTicks(test);

        SetStamps(builder, memory, new TickStamps { Latest = 1, Older = 1 });

        builder.Invoking(b => b.AssertInvariants()).Should().Throw<ContractException>();
    }

    [Fact]
    public void ARememberedEntityPoseThatNamesNoFrameFailsTheCheck()
    {
        // The stamps are valid, so only the pose without its frame breaks an invariant.
        using var test = new TestWorld();
        RenderSnapshotBuilder builder = BuilderAfterTwoTicks(test);

        SetStamps(builder, "entityPoses", new TickStamps { Latest = 1, Older = 0 });

        builder.Invoking(b => b.AssertInvariants()).Should().Throw<ContractException>();
    }

    [Theory]
    [InlineData("generation")]
    [InlineData("cameraCuts")]
    public void AGenerationOrACountOfCutsAboveTheCountOfBuildsFailsTheCheck(string count)
    {
        using var test = new TestWorld();
        RenderSnapshotBuilder builder = BuilderAfterTwoTicks(test);
        long builds = (long)typeof(RenderSnapshotBuilder).GetField("builds", Private)!.GetValue(builder)!;

        typeof(RenderSnapshotBuilder).GetField(count, Private)!.SetValue(builder, builds + 1);

        builder.Invoking(b => b.AssertInvariants()).Should().Throw<ContractException>();
    }

    [Fact]
    public void ARigPoseBlockWithoutFourCopiesOfItsJointsFailsItsShapeCheck()
    {
        var block = new EntityTable.RigPoseBlock(jointCount: 2, weightCount: 1);
        block.AssertShape();

        typeof(EntityTable.RigPoseBlock).GetField("joints", Private)!.SetValue(block, new Pose[3 * 2]);

        block.Invoking(b => b.AssertShape()).Should().Throw<ContractException>();
    }

    /// <summary>
    /// The builder of a world with one visible entity and a camera after two ticks, whose invariants hold, so that a test's
    /// damage alone can fail the check.
    /// </summary>
    private static RenderSnapshotBuilder BuilderAfterTwoTicks(TestWorld test)
    {
        test.Show(test.Root, TestWorld.At(0, 0, -10));
        test.World.Camera = test.SpawnCamera(test.Root, DPose.Identity);
        test.Run(2);
        test.World.Latest();
        RenderSnapshotBuilder builder = Inside.RenderBuilderOf(test.World);
        builder.AssertInvariants();
        return builder;
    }

    /// <summary>
    /// Writes <paramref name="stamps"/> into the last entry of the builder's memory named <paramref name="memory"/>: an
    /// entity table column, the array of the frames' memory, or the camera's memory.
    /// </summary>
    private static void SetStamps(RenderSnapshotBuilder builder, string memory, TickStamps stamps)
    {
        FieldInfo field = typeof(RenderSnapshotBuilder).GetField(memory, Private)!;
        object holder = field.GetValue(builder)!;
        switch (holder)
        {
            case Array frames:
                frames.SetValue(WithStamps(frames.GetValue(frames.Length - 1)!, stamps), frames.Length - 1);
                break;
            case ValueType camera:
                field.SetValue(builder, WithStamps(camera, stamps));
                break;
            default:
                var items = (Array)holder.GetType().GetField("items", Private)!.GetValue(holder)!;
                items.SetValue(WithStamps(items.GetValue(items.Length - 1)!, stamps), items.Length - 1);
                break;
        }
    }

    /// <summary>The boxed memory item <paramref name="item"/> with its stamps set to <paramref name="stamps"/>.</summary>
    private static object WithStamps(object item, TickStamps stamps)
    {
        item.GetType().GetField("Stamps")!.SetValue(item, stamps);
        return item;
    }
}
