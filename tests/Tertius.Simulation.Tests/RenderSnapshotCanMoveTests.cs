using System.Numerics;
using AwesomeAssertions;
using static Tertius.Simulation.Tests.RenderSnapshotSupport;

namespace Tertius.Simulation.Tests;

/// <summary>
/// Which objects of a render snapshot can move on their own (<see cref="RenderFlags.CanMove"/>, #191). The light volume treats
/// those as movers in every frame, so the answer says what the object can do, not what it did in the last tick.
/// </summary>
public sealed class RenderSnapshotCanMoveTests
{
    private static readonly Double3 Ahead = new(0, 0, -5);

    private static TestWorld NewWorld()
    {
        var test = TestWorld.OnJolt(faults: out _);
        test.World.Camera = test.SpawnCamera(test.Root, DPose.Identity);
        return test;
    }

    private static Entity Spawn(TestWorld test, BodyMotion motion, Double3 velocity = default) =>
        test.World.Spawn(
            new()
            {
                Frame = test.Root,
                Pose = new(Ahead, DQuaternion.Identity),
                Render = Visible(),
                Body = new(
                    Shape: motion == BodyMotion.Character
                        ? new CapsuleShapeDesc(0.5f, 0.3f)
                        : new BoxShapeDesc(new(0.5f)),
                    Motion: motion,
                    Mass: 70
                ),
                LinearVelocity = velocity,
            }
        );

    private static Entity Attach(TestWorld test, Entity parent) =>
        test.World.Spawn(
            new()
            {
                AttachTo = parent,
                AttachOffset = new(new(0, 0, 1), Quaternion.Identity),
                Render = Visible(),
            }
        );

    private static bool CanMove(RenderSnapshot snapshot, Entity entity) =>
        (snapshot.InstanceOf(entity).Flags & RenderFlags.CanMove) != 0;

    private static bool KeepsItsPose(RenderInstance instance) =>
        instance.Position == instance.PreviousPosition && instance.Rotation == instance.PreviousRotation;

    [Theory]
    [InlineData(BodyMotion.Dynamic)]
    [InlineData(BodyMotion.Kinematic)]
    [InlineData(BodyMotion.Character)]
    public void AnObjectWithABodyThatIsNotStaticCanMoveWhileItLiesStill(BodyMotion motion)
    {
        using TestWorld test = NewWorld();
        Entity crate = Spawn(test, motion);

        test.Run(3);
        RenderSnapshot snapshot = test.World.Latest();

        KeepsItsPose(snapshot.InstanceOf(crate)).Should().BeTrue("nothing pushes it");
        CanMove(snapshot, crate).Should().BeTrue();
    }

    [Fact]
    public void ACrateThatMovesCanMove()
    {
        using TestWorld test = NewWorld();
        Entity crate = Spawn(test, BodyMotion.Dynamic, velocity: new(1, 0, 0));

        test.Run(3);
        RenderSnapshot snapshot = test.World.Latest();

        KeepsItsPose(snapshot.InstanceOf(crate)).Should().BeFalse("it flies at 1 m/s");
        CanMove(snapshot, crate).Should().BeTrue();
    }

    [Fact]
    public void AStaticWallCannotMove()
    {
        using TestWorld test = NewWorld();
        Entity wall = Spawn(test, BodyMotion.Static);

        test.Run(3);

        CanMove(test.World.Latest(), wall).Should().BeFalse();
    }

    [Fact]
    public void ADrawnThingWithoutABodyCanMoveOnlyWhenItsRenderRowSaysSo()
    {
        using TestWorld test = NewWorld();
        Entity plain = test.Show(test.Root, new(Ahead, DQuaternion.Identity));
        RenderData row = Visible();
        row.Flags |= RenderFlags.CanMove;
        Entity animated = test.World.Spawn(
            new()
            {
                Frame = test.Root,
                Pose = new(Ahead, DQuaternion.Identity),
                Render = row,
            }
        );

        test.Run(3);
        RenderSnapshot snapshot = test.World.Latest();

        CanMove(snapshot, plain).Should().BeFalse();
        CanMove(snapshot, animated).Should().BeTrue();
    }

    [Theory]
    [InlineData(BodyMotion.Dynamic, true)]
    [InlineData(BodyMotion.Kinematic, true)]
    [InlineData(BodyMotion.Static, false)]
    public void WhatIsAttachedToABodyCanMoveWhenTheBodyCan(BodyMotion motion, bool canMove)
    {
        using TestWorld test = NewWorld();
        Entity handle = Attach(test, Spawn(test, motion));
        Entity lampOnTheHandle = Attach(test, handle);

        test.Run(3);
        RenderSnapshot snapshot = test.World.Latest();

        CanMove(snapshot, handle).Should().Be(canMove);
        CanMove(snapshot, lampOnTheHandle).Should().Be(canMove);
    }

    /// <summary>
    /// A dynamic ship flies and turns with the camera inside it. Its hull, the art attached to the hull and a wall in its
    /// frame stay at rest, although the hull's body is dynamic.
    /// </summary>
    [Fact]
    public void TheInteriorOfAShipThatFliesStaysAtRestForACameraInsideIt()
    {
        using var test = TestWorld.OnJolt(faults: out _);
        Entity hull = test.World.Spawn(
            new()
            {
                Frame = test.Root,
                Pose = new(new(100, 0, 0), DQuaternion.Identity),
                Render = Visible(),
                Body = new(Shape: new BoxShapeDesc(new(4)), Motion: BodyMotion.Dynamic, Mass: 1000),
                AsFrame = new(FrameBounds.Sphere(10)),
                LinearVelocity = new(30, 0, 5),
                AngularVelocity = new(0, 0.3f, 0),
            }
        );
        FrameHandle cabin = test.World.GetOwnedFrame(hull);
        Entity art = Attach(test, hull);
        Entity wall = test.Show(cabin, new(new(0, 0, -2), DQuaternion.Identity));
        Entity outside = test.Show(test.Root, new(new(120, 0, 0), DQuaternion.Identity));
        test.World.Camera = test.SpawnCamera(cabin, DPose.Identity);

        test.Run(3);
        RenderSnapshot snapshot = test.World.Latest();

        KeepsItsPose(snapshot.InstanceOf(outside)).Should().BeFalse("the ship flies past it");
        foreach (Entity part in (Entity[])[hull, art, wall])
        {
            CanMove(snapshot, part).Should().BeFalse();
            KeepsItsPose(snapshot.InstanceOf(part)).Should().BeTrue();
        }
    }
}
