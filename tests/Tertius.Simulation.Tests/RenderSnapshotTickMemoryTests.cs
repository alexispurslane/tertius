using System.Numerics;
using AwesomeAssertions;
using static Tertius.Simulation.Tests.RenderSnapshotSupport;

namespace Tertius.Simulation.Tests;

/// <summary>
/// Builds of one tick count as one build (#107). An instance's previous pose is its pose at the build of the tick before.
/// A second build of the same tick, such as the build of a scripted capture, gives the same previous poses, whatever
/// changed outside a tick. A pose that changed outside a tick and was built is the previous pose at the next tick, because
/// it is the pose that was drawn last. The same holds for the frames, the camera, the lights, the scale and the rig
/// poses.
/// </summary>
public sealed class RenderSnapshotTickMemoryTests
{
    /// <summary>Builds a second snapshot of the tick that the last tick built, as a scripted capture does, and returns it.</summary>
    private static RenderSnapshot BuildAgain(TestWorld test)
    {
        test.World.PublishRenderSnapshot();
        return test.World.Latest();
    }

    // ---- The instances ---------------------------------------------------------------------------------------------

    [Fact]
    public void ASecondBuildOfTheSameTickGivesAMovingInstanceThePreviousPoseOfTheFirstBuild()
    {
        using var test = new TestWorld();
        Entity moving = test.Show(test.Root, TestWorld.At(10, 0, -5), new Mover(new(1, 0, 0)));
        test.World.Camera = test.SpawnCamera(test.Root, DPose.Identity);
        test.Run(2);
        RenderInstance first = test.World.Latest().InstanceOf(moving);

        RenderInstance second = BuildAgain(test).InstanceOf(moving);

        second.Position.Should().Be(first.Position);
        second.PreviousPosition.Should().Be(first.PreviousPosition);
        second.PreviousPosition.Should().NotBe(second.Position, "the instance moved in the last tick");
    }

    [Fact]
    public void ABuildAfterACameraStepWithNoTickKeepsThePreviousPosesOfTheTicksFirstBuild()
    {
        // A script steps to another camera and back, then captures: the camera of the capture is the camera of the tick.
        using var test = new TestWorld();
        Entity moving = test.Show(test.Root, TestWorld.At(10, 0, -5), new Mover(new(1, 0, 0)));
        Entity camera = test.SpawnCamera(test.Root, DPose.Identity);
        Entity other = test.SpawnCamera(test.Root, TestWorld.At(0, 5, 0));
        test.World.Camera = camera;
        test.Run(2);
        RenderInstance first = test.World.Latest().InstanceOf(moving);
        test.World.Camera = other;
        BuildAgain(test);
        test.World.Camera = camera;

        RenderInstance again = BuildAgain(test).InstanceOf(moving);

        again.PreviousPosition.Should().Be(first.PreviousPosition);
        again.PreviousPosition.Should().NotBe(again.Position, "the instance moved in the last tick");
    }

    [Fact]
    public void ABuildFromAnotherCameraAtTheSameTickDoesNotInterpolate()
    {
        // The rule that exists stays: interpolation only for the same camera in the same frame as at the tick before.
        using var test = new TestWorld();
        Entity moving = test.Show(test.Root, TestWorld.At(10, 0, -5), new Mover(new(1, 0, 0)));
        test.World.Camera = test.SpawnCamera(test.Root, DPose.Identity);
        Entity other = test.SpawnCamera(test.Root, TestWorld.At(0, 5, 0));
        test.Run(2);
        test.World.Latest();
        test.World.Camera = other;

        RenderInstance instance = BuildAgain(test).InstanceOf(moving);

        instance.PreviousPosition.Should().Be(instance.Position);
    }

    [Fact]
    public void TheTickAfterACameraStepInterpolatesFromTheTickBeforeWithTheNewCamera()
    {
        using var test = new TestWorld();
        Entity moving = test.Show(test.Root, TestWorld.At(10, 0, -5), new Mover(new(1, 0, 0)));
        test.World.Camera = test.SpawnCamera(test.Root, DPose.Identity);
        Entity other = test.SpawnCamera(test.Root, TestWorld.At(0, 5, 0));
        test.Run(2);
        test.World.Latest();
        test.World.Camera = other;
        BuildAgain(test);

        test.Run(1);

        // After tick 2 the object is at (13, 0, -5), and a tick earlier at (12, 0, -5). The camera is at (0, 5, 0).
        RenderInstance instance = test.World.Latest().InstanceOf(moving);
        instance.Position.Should().Be(new Vector3(13, -5, -5));
        instance.PreviousPosition.Should().Be(new Vector3(12, -5, -5));
    }

    [Fact]
    public void LivePlayWithOneBuildPerTickGivesThePoseOfTheTickBefore()
    {
        using var test = new TestWorld();
        Entity moving = test.Show(test.Root, TestWorld.At(10, 0, -5), new Mover(new(1, 0, 0)));
        test.World.Camera = test.SpawnCamera(test.Root, DPose.Identity);

        for (int tick = 0; tick < 4; tick++)
        {
            test.Run(1);
            RenderInstance instance = test.World.Latest().InstanceOf(moving);
            // After tick t the object is at x = 11 + t.
            instance.Position.Should().Be(new Vector3(11 + tick, 0, -5));
            instance.PreviousPosition.Should().Be(tick == 0 ? instance.Position : new Vector3(10 + tick, 0, -5));
        }
    }

    // ---- The frames, the camera, the lights, the scale and the rig poses -------------------------------------------

    [Fact]
    public void ASecondBuildOfTheSameTickGivesAnObjectInAMovingFrameThePreviousPoseOfTheFirstBuild()
    {
        using var test = new TestWorld();
        FrameHandle hangar = test.World.GetOwnedFrame(
            test.World.Spawn(
                new()
                {
                    Frame = test.Root,
                    AsFrame = new(FrameBounds.Sphere(100)),
                    Components = [new Mover(new(1, 0, 0))],
                }
            )
        );
        Entity crate = test.Show(hangar, TestWorld.At(0, 0, -10));
        test.World.Camera = test.SpawnCamera(test.Root, DPose.Identity);
        test.Run(2);
        test.World.Latest();

        RenderInstance instance = BuildAgain(test).InstanceOf(crate);

        // The frame moved from x = 1 to x = 2 in the last tick, and the crate with it.
        instance.Position.Should().Be(new Vector3(2, 0, -10));
        instance.PreviousPosition.Should().Be(new Vector3(1, 0, -10));
    }

    [Fact]
    public void ASecondBuildOfTheSameTickGivesAMovingCameraThePreviousPoseOfTheFirstBuild()
    {
        using var test = new TestWorld();
        test.World.Camera = test.SpawnCamera(test.Root, DPose.Identity, new Mover(new(0, 1, 0)));
        test.Run(2);
        test.World.Latest();

        RenderSnapshot snapshot = BuildAgain(test);

        snapshot.Camera.Position.Should().Be(Vector3.Zero);
        snapshot.Camera.PreviousPosition.Should().Be(new Vector3(0, -1, 0));
    }

    [Fact]
    public void ASecondBuildOfTheSameTickGivesAMovingLightThePreviousPlaceOfTheFirstBuild()
    {
        using var test = new TestWorld();
        RenderData lamp = Visible();
        lamp.Light = new PointLightData(
            Offset: Pose.Identity,
            Color: new(1, 1, 1),
            Power: 1,
            Radius: 0.2f,
            CastsShadow: true
        );
        test.World.Spawn(
            new()
            {
                Frame = test.Root,
                Pose = TestWorld.At(10, 0, -5),
                Render = lamp,
                Components = [new Mover(new(1, 0, 0))],
            }
        );
        test.World.Camera = test.SpawnCamera(test.Root, DPose.Identity);
        test.Run(2);
        test.World.Latest();

        RenderSnapshot snapshot = BuildAgain(test);

        snapshot.Lights.Should().ContainSingle();
        snapshot.Lights[0].TryGetValue(out PointRenderLight light).Should().BeTrue();
        light.Position.Should().Be(new Vector3(12, 0, -5));
        light.PreviousPosition.Should().Be(new Vector3(11, 0, -5));
    }

    [Fact]
    public void ASecondBuildOfTheSameTickGivesAGrowingObjectThePreviousScaleOfTheFirstBuild()
    {
        using var test = new TestWorld();
        Entity growing = test.Show(
            test.Root,
            TestWorld.At(0, 0, -10),
            Lambda.OnTick((self, scoped ref events, scoped ref outbox) => self.Render.Scale = new(1 + self.Tick))
        );
        test.World.Camera = test.SpawnCamera(test.Root, DPose.Identity);
        test.Run(2);
        test.World.Latest();

        RenderInstance instance = BuildAgain(test).InstanceOf(growing);

        // Tick 0 set the scale to 1 and tick 1 to 2.
        instance.Scale.Should().Be(new Vector3(2));
        instance.PreviousScale.Should().Be(new Vector3(1));
    }

    [Fact]
    public void ASecondBuildOfTheSameTickGivesAPosedObjectThePreviousRigPoseOfTheFirstBuild()
    {
        using var test = new TestWorld();
        Entity posed = test.World.Spawn(
            new()
            {
                Frame = test.Root,
                Render = Visible(),
                RigPose = RigPoseAt(-1),
                Components = [RigPoser()],
            }
        );
        test.World.Camera = test.SpawnCamera(test.Root, TestWorld.At(0, 0, 10));
        test.Run(2);
        test.World.Latest();

        RenderSnapshot snapshot = BuildAgain(test);

        RenderRigPose entry = snapshot
            .RigPoses.Should()
            .ContainSingle(pose => snapshot.Instances[pose.Instance].EntityIndex == posed.Index)
            .Subject;
        snapshot.JointsOf(entry).ToArray().Should().Equal(RigPoseAt(1).Joints);
        snapshot.PreviousJointsOf(entry).ToArray().Should().Equal(RigPoseAt(0).Joints);
        snapshot.PreviousWeightsOf(entry).ToArray().Should().Equal(RigPoseAt(0).Weights);
    }

    [Fact]
    public void ARigPoseKeepsThePoseOfTheTickBeforeAcrossTicksThatEachHaveASecondBuild()
    {
        // The two placed copies swap their roles at each new tick and keep them at a second build of the tick.
        using var test = new TestWorld();
        Entity posed = test.World.Spawn(
            new()
            {
                Frame = test.Root,
                Render = Visible(),
                RigPose = RigPoseAt(-1),
                Components = [RigPoser()],
            }
        );
        test.World.Camera = test.SpawnCamera(test.Root, TestWorld.At(0, 0, 10));
        test.Run(2);
        BuildAgain(test);
        test.Run(1);
        BuildAgain(test);
        test.Run(1);

        RenderSnapshot snapshot = BuildAgain(test);

        RenderRigPose entry = snapshot
            .RigPoses.Should()
            .ContainSingle(pose => snapshot.Instances[pose.Instance].EntityIndex == posed.Index)
            .Subject;
        snapshot.JointsOf(entry).ToArray().Should().Equal(RigPoseAt(3).Joints);
        snapshot.PreviousJointsOf(entry).ToArray().Should().Equal(RigPoseAt(2).Joints);
        snapshot.PreviousWeightsOf(entry).ToArray().Should().Equal(RigPoseAt(2).Weights);
    }

    /// <summary>A rig pose of two joints and one weight that differs at every tick <paramref name="tick"/>.</summary>
    private static RigPose RigPoseAt(long tick) =>
        new(
            [
                new(new(tick, 0, 0), Quaternion.Identity),
                new(new(0, tick, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitY, tick * 0.1f)),
            ],
            [tick * 0.5f]
        );

    /// <summary>Writes <see cref="RigPoseAt"/> of the tick into the rig pose of its entity.</summary>
    private static Lambda RigPoser() =>
        Lambda.OnTick(
            (self, scoped ref _, scoped ref _) =>
            {
                RigPose pose = RigPoseAt(self.Tick);
                RigPoseWriter writer = self.RigPose;
                pose.Joints.AsSpan().CopyTo(writer.Joints);
                pose.Weights.AsSpan().CopyTo(writer.Weights);
            }
        );

    // ---- Before the first tick and the camera cuts -----------------------------------------------------------------

    [Fact]
    public void TwoBuildsBeforeTheFirstTickGiveEqualSnapshots()
    {
        using var test = new TestWorld();
        test.Show(test.Root, TestWorld.At(10, 0, -5), new Mover(new(1, 0, 0)));
        test.World.Camera = test.SpawnCamera(test.Root, TestWorld.At(0, 1, 0));
        test.World.PublishRenderSnapshot();
        RenderSnapshot first = test.World.Latest();
        RenderInstance[] instances = [.. first.Instances];
        RenderCamera camera = first.Camera;
        long cuts = first.CameraCuts;

        RenderSnapshot second = BuildAgain(test);

        second.Instances.Should().Equal(instances);
        second.Camera.Should().Be(camera);
        second.CameraCuts.Should().Be(cuts);
    }

    [Fact]
    public void ACameraStepAtTheSameTickCountsOneCutAndABuildAgainFromThatCameraNoMore()
    {
        using var test = new TestWorld();
        test.World.Camera = test.SpawnCamera(test.Root, DPose.Identity);
        Entity other = test.SpawnCamera(test.Root, TestWorld.At(0, 5, 0));
        test.Run(2);
        long before = test.World.Latest().CameraCuts;
        test.World.Camera = other;

        long afterStep = BuildAgain(test).CameraCuts;
        long afterAgain = BuildAgain(test).CameraCuts;

        afterStep.Should().Be(before + 1, "the drawn picture jumps to another camera");
        afterAgain.Should().Be(afterStep, "the camera did not change since the last build");
    }

    [Fact]
    public void ManyCameraStepsInOneTickKeepTheBuildersInvariants()
    {
        // The cuts of the camera steps outnumber the ticks that had a build, and are at most the count of builds.
        using var test = new TestWorld();
        Entity camera = test.SpawnCamera(test.Root, DPose.Identity);
        Entity other = test.SpawnCamera(test.Root, TestWorld.At(0, 5, 0));
        test.World.Camera = camera;
        test.Run(1);
        test.World.Latest();
        long cuts = 0;
        for (int step = 0; step < 6; step++)
        {
            test.World.Camera = step % 2 == 0 ? other : camera;
            cuts = BuildAgain(test).CameraCuts;
        }

        Action check = Inside.RenderBuilderOf(test.World).AssertInvariants;

        check.Should().NotThrow();
        cuts.Should().Be(7, "the first build and each of the six camera steps is a cut");
    }

    // ---- A change outside a tick, through the builder alone --------------------------------------------------------

    [Fact]
    public void APoseThatChangedOutsideATickIsTheCurrentPoseAndThePoseOfTheTickBeforeIsThePrevious()
    {
        var h = new Harness();
        FrameHandle door = h.AddVisibleFrame(At(1));
        Entity camera = h.AddCamera();
        h.Build(1, camera);
        h.Move(door, At(2));
        h.Build(2, camera);
        h.Move(door, At(5));

        RenderInstance instance = h.Build(2, camera).Instances.Should().ContainSingle().Subject;

        instance.Position.X.Should().Be(5);
        instance.PreviousPosition.X.Should().Be(1, "the door was at x = 1 at the build of the tick before");
    }

    [Fact]
    public void APoseThatChangedOutsideATickAndWasBuiltIsThePreviousPoseOfTheNextTick()
    {
        // On a second build of a tick, the memory's latest value takes the current value, so that the previous pose of the
        // next tick is the pose that was drawn last.
        var h = new Harness();
        FrameHandle door = h.AddVisibleFrame(At(1));
        Entity camera = h.AddCamera();
        h.Build(1, camera);
        h.Move(door, At(2));
        h.Build(2, camera);
        h.Move(door, At(5));
        h.Build(2, camera);
        h.Move(door, At(6));

        RenderInstance instance = h.Build(3, camera).Instances.Should().ContainSingle().Subject;

        instance.Position.X.Should().Be(6);
        instance.PreviousPosition.X.Should().Be(5, "x = 5 is the place that the last build of tick 2 drew");
    }

    [Fact]
    public void AnInstanceDrawnOnlyInASecondBuildOfATickTakesItsPoseOfTheTickBeforeAsThePrevious()
    {
        var h = new Harness();
        FrameHandle door = h.AddVisibleFrame(At(1));
        Entity camera = h.AddCamera();
        h.Build(1, camera);
        h.Move(door, At(2));
        h.Build(2, camera, drawn: false);

        RenderInstance instance = h.Build(2, camera).Instances.Should().ContainSingle().Subject;

        instance.PreviousPosition.X.Should().Be(1);
    }

    [Fact]
    public void ABuildAfterATickWithoutABuildInterpolatesFromTheLastBuiltTick()
    {
        // A generation counts the ticks that had a build, so the generation before is the last tick that had one. The sync
        // point builds every tick, so only a caller of the builder alone can leave a tick out.
        var h = new Harness();
        FrameHandle door = h.AddVisibleFrame(At(1));
        Entity camera = h.AddCamera();
        h.Build(1, camera);
        h.Build(1, camera);
        h.Move(door, At(3));

        RenderInstance instance = h.Build(3, camera).Instances.Should().ContainSingle().Subject;

        instance.Position.X.Should().Be(3);
        instance.PreviousPosition.X.Should().Be(1, "tick 1 is the last tick that had a build");
    }

    [Fact]
    public void AFrameGoneSinceTheFirstBuildOfTheTickIsNotPlacedByTheSecond()
    {
        // The mark of a placed frame belongs to one build, not to one tick: a range in a frame that a change outside the
        // tick removed adds no puffs.
        var h = new Harness();
        FrameHandle gone = h.AddVisibleFrame(At(100));
        Entity camera = h.AddCamera();
        Puff[] rows = [new() { Place = new(1, 0, 0) }, new() { Place = new(2, 0, 0) }];
        var puffs = new PuffView(rows: rows, ranges: [new(gone, 0, 1), new(h.Root, 1, 1)], looks: [default], step: 0.1);
        h.Build(1, camera, puffs);
        h.Frames.Destroy(gone);
        h.Frames.Update();

        RenderSnapshot snapshot = h.Build(1, camera, puffs);

        snapshot.Puffs.Select(p => p.Position.X).Should().Equal(2);
    }

    [Fact]
    public void AFrameAtTheIndexOfAGoneFrameHasNoPreviousPose()
    {
        // The memory of a frame index belongs to the frame that wrote it. A new frame that takes a gone frame's index,
        // under the same parent, does not take the gone frame's pose as its previous pose.
        var h = new Harness();
        FrameHandle gone = h.AddVisibleFrame(At(1));
        Entity camera = h.AddCamera();
        h.Build(1, camera);
        h.Frames.Destroy(gone);
        h.Frames.Update();
        FrameHandle reused = h.AddVisibleFrame(At(5));
        reused.Index.Should().Be(gone.Index, "the test needs the new frame at the gone frame's index");

        RenderSnapshot snapshot = h.Build(2, camera);

        RenderInstance instance = snapshot.Instances.Should().ContainSingle(i => i.Position.X == 5).Subject;
        instance.PreviousPosition.X.Should().Be(5, "the new frame was not drawn at the tick before");
    }

    [Fact]
    public void ATickWhoseLastBuildHadNoCameraGivesTheNextTickNoPreviousPose()
    {
        // On a second build of a tick, the camera's memory also takes the current value. When the last build of a tick drew
        // nothing, the next tick has no drawn picture to continue, so it does not interpolate.
        var h = new Harness();
        FrameHandle door = h.AddVisibleFrame(At(1));
        Entity camera = h.AddCamera();
        h.Build(1, camera);
        h.Build(1, camera, drawn: false);
        h.Move(door, At(2));

        RenderSnapshot snapshot = h.Build(2, camera);

        RenderInstance instance = snapshot.Instances.Should().ContainSingle().Subject;
        instance.PreviousPosition.Should().Be(instance.Position);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void AnyRunOfBuildsGivesThePreviousPoseOfTheLastBuildOfTheTickBefore(int seed)
    {
        // A random run of builds, checked against a reference model of the rule, with the builder's invariants checked after
        // every build. Each step builds the same tick again, the next tick, or the tick after the next, from one of two
        // cameras or from none, and moves the door or leaves it. The model remembers only the camera and the door's place at
        // the last build of each built tick:
        // - A build interpolates when the last build of the tick built before was from the same camera.
        // - Then the previous place is the door's place at that build. Otherwise it is the current place.
        // - A build from a camera counts a cut when the build before was not from that camera.
        var random = new Random(seed);
        var h = new Harness();
        FrameHandle door = h.AddVisibleFrame(At(0));
        Entity[] cameras = [h.AddCamera(), h.AddCamera(), Entity.Null];
        long tick = 1,
            cuts = 0;
        double x = 0;
        Entity lastBuildCamera = Entity.Null;
        (Entity Camera, double X)? lastOfTickBefore = null,
            lastOfThisTick = null;
        for (int step = 0; step < 300; step++)
        {
            string because = $"seed {seed}, step {step}";
            int advance = step == 0 ? 0 : random.Next(3);
            if (advance > 0)
            {
                tick += advance;
                lastOfTickBefore = lastOfThisTick;
            }

            Entity camera = cameras[random.Next(cameras.Length)];
            if (random.Next(2) == 0)
            {
                x = step + 1;
                h.Move(door, At(x));
            }

            RenderSnapshot snapshot = h.Build(tick, camera, drawn: !camera.IsNull);

            if (!camera.IsNull && camera != lastBuildCamera)
                cuts++;
            snapshot.CameraCuts.Should().Be(cuts, because);
            lastBuildCamera = camera;
            lastOfThisTick = (camera, x);
            if (camera.IsNull)
            {
                snapshot.Instances.Should().BeEmpty(because);
                continue;
            }

            double previous = lastOfTickBefore is { } before && before.Camera == camera ? before.X : x;
            RenderInstance instance = snapshot.Instances.Should().ContainSingle(because).Subject;
            instance.Position.X.Should().Be((float)x, because);
            instance.PreviousPosition.X.Should().Be((float)previous, because);
        }
    }

    private static DPose At(double x) => new(new(x, 0, 0), DQuaternion.Identity);

    /// <summary>
    /// An entity table and a frame tree with a root frame, and a builder over them with no workers. A visible frame is a
    /// frame whose owner draws: its instance's pose is the frame's pose, which a test can change between any two builds.
    /// </summary>
    private sealed class Harness
    {
        private readonly EntityTable entities;

        public Harness()
        {
            EngineEvents.Register();
            entities = new(chunkSize: 64, initialCapacity: 16);
            Frames = new();
            Root = AddFrame(FrameHandle.Null, DPose.Identity, new());
            Builder = new(entities: entities, frames: Frames, attachments: new(entities));
        }

        public FrameTree Frames { get; }
        public FrameHandle Root { get; }
        public RenderSnapshotBuilder Builder { get; }

        /// <summary>A frame in the root at <paramref name="local"/>, whose owner draws.</summary>
        public FrameHandle AddVisibleFrame(DPose local) => AddFrame(Root, local, Visible());

        /// <summary>A camera at the origin of the root.</summary>
        public Entity AddCamera()
        {
            Entity camera = entities.Reserve();
            entities.Activate(
                entity: camera,
                row: new() { Frame = Root, PhysicsHome = Root },
                render: new(),
                components: [],
                wants: [],
                body: null,
                bodyCenterOfMass: Vector3.Zero,
                ownedFrame: FrameHandle.Null
            );
            return camera;
        }

        /// <summary>Changes the local pose of <paramref name="frame"/>, as a tick or a change outside a tick does.</summary>
        public void Move(FrameHandle frame, DPose local)
        {
            Frames.SetLocalPose(frame, local);
            Frames.Update();
        }

        /// <summary>
        /// Builds a snapshot of tick <paramref name="tick"/> from <paramref name="camera"/>. With <paramref name="drawn"/>
        /// false, the build has no camera, so it draws nothing.
        /// </summary>
        public RenderSnapshot Build(long tick, Entity camera, bool drawn = true) =>
            Build(tick, drawn ? camera : Entity.Null, default(PuffView));

        /// <summary>Builds a snapshot of tick <paramref name="tick"/> from <paramref name="camera"/>, with the puffs of <paramref name="puffs"/>.</summary>
        public RenderSnapshot Build(long tick, Entity camera, in PuffView puffs)
        {
            var snapshot = new RenderSnapshot();
            Builder.Build(
                snapshot,
                new(
                    Tick: tick,
                    Time: tick * 0.1,
                    Camera: camera,
                    VerticalFov: 1,
                    Ambient: new(),
                    ShowFrameOutlines: false
                ),
                puffs
            );
            Builder.AssertInvariants();
            return snapshot;
        }

        private FrameHandle AddFrame(FrameHandle parent, DPose local, RenderData render)
        {
            Entity owner = entities.Reserve();
            FrameHandle frame = Frames.Create(
                frameOwner: owner,
                parent: parent,
                localPose: local,
                frameBounds: FrameBounds.Sphere(1e9f)
            );
            entities.Activate(
                entity: owner,
                row: new()
                {
                    Frame = parent,
                    PhysicsHome = parent,
                    Pose = local,
                },
                render: render,
                components: [],
                wants: [],
                body: null,
                bodyCenterOfMass: Vector3.Zero,
                ownedFrame: frame
            );
            Frames.Update();
            return frame;
        }
    }
}
