using System.Numerics;
using AwesomeAssertions;
using static Tertius.Simulation.Tests.RenderSnapshotSupport;

namespace Tertius.Simulation.Tests;

/// <summary>
/// The camera's chain in a render snapshot, and the chain depth of each object (https://github.com/alexispurslane/tertius/wiki/environment-maps-per-frame,
/// "The snapshot: the chain and the chain depths"). The chain runs from the camera's frame through its semantic parents to
/// the root. An object's chain depth is the depth of the nearest chain frame at or above the frame that holds it.
/// </summary>
public sealed class RenderSnapshotChainTests
{
    private static readonly DQuaternion QuarterTurnAboutY = DQuaternion.FromAxisAngle(Double3.UnitY, Math.PI / 2);
    private static readonly DQuaternion TiltAboutX = DQuaternion.FromAxisAngle(Double3.UnitX, 0.4);
    private static readonly DQuaternion TiltAboutZ = DQuaternion.FromAxisAngle(Double3.UnitZ, -0.7);

    /// <summary>
    /// The chain of the cabin camera in demo-surface, in small: the root stands for the sun, then earth, earth-surface and
    /// the shuttle, each turned in its parent. The camera sits in the shuttle.
    /// </summary>
    private sealed record CabinChain(FrameHandle Sun, FrameHandle Earth, FrameHandle Surface, FrameHandle Shuttle)
    {
        /// <summary>The chain's frames, camera first.</summary>
        public FrameHandle[] CameraFirst => [Shuttle, Surface, Earth, Sun];
    }

    private static CabinChain SpawnCabinChain(TestWorld test, FrameHandle? earth = null)
    {
        FrameHandle earthFrame =
            earth ?? test.SpawnStaticFrame(new(new(1e6, 0, 0), QuarterTurnAboutY), radius: 1e5f, parent: test.Root);
        FrameHandle surface = test.SpawnStaticFrame(new(new(0, 6e4, 0), TiltAboutX), radius: 1e4f, parent: earthFrame);
        FrameHandle shuttle = test.SpawnStaticFrame(new(new(30, 2, -5), TiltAboutZ), radius: 50, parent: surface);
        test.World.Camera = test.SpawnCamera(shuttle, new(new(1, 1, 0), QuarterTurnAboutY));
        return new(Sun: test.Root, Earth: earthFrame, Surface: surface, Shuttle: shuttle);
    }

    private static void ExpectSame(DQuaternion actual, DQuaternion expected)
    {
        // Two axes pin a rotation down.
        foreach (Double3 axis in (Double3[])[Double3.UnitX, Double3.UnitY])
            Vector3
                .Distance(actual.Rotate(axis).ToVector3(), expected.Rotate(axis).ToVector3())
                .Should()
                .BeLessThan(1e-6f, $"{actual} does not turn {axis} as {expected} does");
    }

    // ---- The chain -------------------------------------------------------------------------------------------------

    [Fact]
    public void TheChainRunsFromTheCamerasFrameThroughItsSemanticParentsToTheRoot()
    {
        using var test = new TestWorld();
        CabinChain chain = SpawnCabinChain(test);

        test.Run(1);

        test.World.Latest().Chain.Select(frame => frame.FrameId).Should().Equal(chain.CameraFirst.Select(IdOf));
    }

    [Fact]
    public void TheCamerasFrameLiesInItsOwnAxes()
    {
        using var test = new TestWorld();
        SpawnCabinChain(test);

        test.Run(1);

        test.World.Latest().Chain[0].Rotation.Should().Be(DQuaternion.Identity);
    }

    [Fact]
    public void EachChainFramesRotationTurnsItsAxesIntoTheAxesOfTheCamerasFrame()
    {
        using var test = new TestWorld();
        SpawnCabinChain(test);

        test.Run(1);

        // The shuttle's axes are earth's turned by the surface's tilt and then by the shuttle's. Earth's axes, seen from the
        // shuttle, are turned back by both.
        ExpectSame(test.World.Latest().Chain[2].Rotation, (TiltAboutX * TiltAboutZ).Conjugate());
    }

    [Fact]
    public void TheRootRotationIsTheLastFrameOfTheChain()
    {
        using var test = new TestWorld();
        SpawnCabinChain(test);

        test.Run(1);
        RenderSnapshot snapshot = test.World.Latest();

        snapshot
            .RootRotation.Should()
            .Be((Quaternion)snapshot.Chain[^1].Rotation, "the root's axes, narrowed to float");
        ExpectSame(snapshot.RootRotation, (QuarterTurnAboutY * TiltAboutX * TiltAboutZ).Conjugate());
    }

    [Fact]
    public void TheOriginFrameIdIsTheFirstFrameOfTheChain()
    {
        using var test = new TestWorld();
        CabinChain chain = SpawnCabinChain(test);

        test.Run(1);
        RenderSnapshot snapshot = test.World.Latest();

        snapshot.OriginFrameId.Should().Be(snapshot.Chain[0].FrameId).And.Be(IdOf(chain.Shuttle));
    }

    [Fact]
    public void ASnapshotWithoutACameraHasNoChain()
    {
        using var test = new TestWorld();
        SpawnCabinChain(test);
        test.Run(1);
        test.World.Latest();
        test.World.Camera = Entity.Null;

        test.Run(1);
        RenderSnapshot snapshot = test.World.Latest();

        snapshot.Chain.Should().BeEmpty();
        (snapshot.OriginFrameId, snapshot.RootRotation).Should().Be((0L, Quaternion.Identity));
    }

    [Fact]
    public void TheChainsPreviousRotationsAreItsRotationsWhenTheBuildDoesNotInterpolate()
    {
        using var test = new TestWorld();
        FrameHandle spinningEarth = SpawnSpinningEarth(test);
        SpawnCabinChain(test, earth: spinningEarth);

        // The first build has no build before it to interpolate from.
        test.Run(1);

        test.World.Latest()
            .Chain.Should()
            .AllSatisfy(frame => frame.PreviousRotation.Should().Be(frame.Rotation))
            .And.Contain(frame => frame.Rotation != DQuaternion.Identity, "the frames above the shuttle are turned");
    }

    [Fact]
    public void AFrameThatTurnedSinceTheLastBuildCarriesItsLastRotationInTheChain()
    {
        using var test = new TestWorld();
        FrameHandle spinningEarth = SpawnSpinningEarth(test);
        SpawnCabinChain(test, earth: spinningEarth);
        test.Run(1);
        DQuaternion[] before = [.. test.World.Latest().Chain.Select(frame => frame.Rotation)];

        test.Run(1);
        RenderSnapshot after = test.World.Latest();

        after.Chain.Select(frame => frame.PreviousRotation).Should().Equal(before);
        after.Chain[^1].Rotation.Should().NotBe(before[^1], "earth turned by 1 rad/s for one tick under the shuttle");
    }

    private static void ExpectSame(Double3 actual, Double3 expected, string what) =>
        (actual - expected).Length.Should().BeLessThan(1e-6, $"{what}: {actual} is not {expected}");

    [Fact]
    public void TheCamerasFrameHasItsOriginOppositeTheEye()
    {
        using var test = new TestWorld();
        SpawnCabinChain(test);

        test.Run(1);

        // The camera stands at (1, 1, 0) in the shuttle, so the shuttle's origin lies at (-1, -1, 0) from the eye.
        ExpectSame(test.World.Latest().Chain[0].Origin, new(-1, -1, 0), "the shuttle's origin");
    }

    [Fact]
    public void EachChainFramesOriginIsItsPlaceRelativeToTheEyeInTheAxesOfTheCamerasFrame()
    {
        using var test = new TestWorld();
        SpawnCabinChain(test);

        test.Run(1);

        // The shuttle stands at (30, 2, -5) in the surface, turned by TiltAboutZ, so the surface's origin lies at
        // TiltAboutZ⁻¹ (-30, -2, 5) in the shuttle's axes, less the eye at (1, 1, 0).
        Double3 surface = TiltAboutZ.Conjugate().Rotate(new Double3(-30, -2, 5)) - new Double3(1, 1, 0);
        ExpectSame(test.World.Latest().Chain[1].Origin, surface, "the surface's origin");
    }

    [Fact]
    public void TheChainsPreviousOriginsAreItsOriginsWhenTheBuildDoesNotInterpolate()
    {
        using var test = new TestWorld();
        SpawnCabinChain(test, earth: SpawnSpinningEarth(test));

        test.Run(1);

        test.World.Latest().Chain.Should().AllSatisfy(frame => frame.PreviousOrigin.Should().Be(frame.Origin));
    }

    [Fact]
    public void AFrameThatMovedSinceTheLastBuildCarriesItsLastOriginInTheChain()
    {
        using var test = new TestWorld();
        SpawnCabinChain(test, earth: SpawnSpinningEarth(test));
        test.Run(1);
        Double3[] before = [.. test.World.Latest().Chain.Select(frame => frame.Origin)];

        test.Run(1);
        RenderSnapshot after = test.World.Latest();

        // The camera stands still in the shuttle, so the render origin keeps its place, and the sun's origin, seen from the
        // shuttle on the spinning earth, moved.
        for (int i = 0; i < before.Length; i++)
            ExpectSame(after.Chain[i].PreviousOrigin, before[i], $"chain frame {i}'s last origin");
        (after.Chain[^1].Origin - before[^1])
            .Length.Should()
            .BeGreaterThan(1, "earth turned by 1 rad/s under the shuttle");
    }

    /// <summary>An entity at <paramref name="pose"/> in <paramref name="frame"/> that carries <paramref name="light"/> and draws nothing.</summary>
    private static void SpawnLight(TestWorld test, FrameHandle frame, DPose pose, LightData light) =>
        test.World.Spawn(
            new()
            {
                Frame = frame,
                Pose = pose,
                Render = new() { Light = light },
            }
        );

    /// <summary>The chain depth of a snapshot's light, whatever its case.</summary>
    private static ushort DepthOf(RenderLight light) =>
        light switch
        {
            PointRenderLight { ChainDepth: var depth } => depth,
            SpotRenderLight { ChainDepth: var depth } => depth,
            TubeRenderLight { ChainDepth: var depth } => depth,
            RectRenderLight { ChainDepth: var depth } => depth,
            null => ushort.MaxValue,
        };

    /// <summary>A frame in the root that spins at 1 rad/s about +Y, to stand for earth.</summary>
    private static FrameHandle SpawnSpinningEarth(TestWorld test) =>
        test.World.GetOwnedFrame(
            test.World.Spawn(
                new SpawnDesc
                {
                    Frame = test.Root,
                    Pose = new(new(1e6, 0, 0), DQuaternion.Identity),
                    AsFrame = new(FrameBounds.Sphere(1e5f)),
                }.Spinning(test.World, new(Tilt: DQuaternion.Identity, Rate: 1))
            )
        );

    // ---- The chain depths ----------------------------------------------------------------------------------------

    [Fact]
    public void AnInstanceInTheCamerasFrameHasDepthZero()
    {
        using var test = new TestWorld();
        CabinChain chain = SpawnCabinChain(test);
        Entity seat = test.Show(chain.Shuttle, TestWorld.At(0, -1, 0));

        test.Run(1);

        test.World.Latest().InstanceOf(seat).ChainDepth.Should().Be(0);
    }

    [Fact]
    public void AnInstanceInAnAncestorOnTheChainHasThatAncestorsDepth()
    {
        using var test = new TestWorld();
        CabinChain chain = SpawnCabinChain(test);
        Entity moon = test.Show(chain.Earth, TestWorld.At(4e5, 0, 0));
        Entity tower = test.Show(chain.Surface, TestWorld.At(100, 0, 0));
        Entity sunSphere = test.Show(chain.Sun, DPose.Identity);

        test.Run(1);
        RenderSnapshot snapshot = test.World.Latest();

        (snapshot.InstanceOf(tower).ChainDepth, snapshot.InstanceOf(moon).ChainDepth)
            .Should()
            .Be(((ushort)1, (ushort)2));
        snapshot.InstanceOf(sunSphere).ChainDepth.Should().Be(3);
    }

    [Fact]
    public void AnInstanceInAFrameOffTheChainTakesTheDepthOfItsNearestAncestorOnTheChain()
    {
        using var test = new TestWorld();
        CabinChain chain = SpawnCabinChain(test);
        // Another ship beside the shuttle, in earth-surface, with a hold of its own.
        FrameHandle ship = test.SpawnStaticFrame(new(new(-60, 2, 0), TiltAboutX), radius: 50, parent: chain.Surface);
        FrameHandle hold = test.SpawnStaticFrame(TestWorld.At(0, -3, 0), radius: 10, parent: ship);
        Entity crate = test.Show(hold, TestWorld.At(1, 0, 0));

        test.Run(1);

        test.World.Latest().InstanceOf(crate).ChainDepth.Should().Be(1, "earth-surface holds the ship");
    }

    [Fact]
    public void AFrameOwnerTakesTheDepthOfTheFrameThatItOwns()
    {
        using var test = new TestWorld();
        CabinChain chain = SpawnCabinChain(test);
        Entity hull = test.World.Spawn(
            new()
            {
                Frame = chain.Surface,
                Pose = TestWorld.At(-30, 2, 5),
                AsFrame = new(FrameBounds.Sphere(50)),
                Render = Visible(),
            }
        );
        test.World.Camera = test.SpawnCamera(test.World.GetOwnedFrame(hull), TestWorld.At(0, 1, 0));

        test.Run(1);

        test.World.Latest()
            .InstanceOf(hull)
            .ChainDepth.Should()
            .Be(0, "the hull, seen from its cabin, is in the cabin");
    }

    /// <summary>
    /// A hull in earth-surface that owns a cabin, with the camera in the cabin, as the shuttle of demo-surface. Returns the
    /// hull and the cabin.
    /// </summary>
    private static (Entity Hull, FrameHandle Cabin) SpawnHullWithCameraInside(TestWorld test, CabinChain chain)
    {
        Entity hull = SpawnHull(test, chain.Surface, TestWorld.At(-30, 2, 5));
        FrameHandle cabin = test.World.GetOwnedFrame(hull);
        test.World.Camera = test.SpawnCamera(cabin, TestWorld.At(0, 1, 0));
        return (hull, cabin);
    }

    /// <summary>A hull at <paramref name="pose"/> in <paramref name="frame"/> that owns a frame and draws nothing, as the shuttle's hull with its art.</summary>
    private static Entity SpawnHull(TestWorld test, FrameHandle frame, DPose pose) =>
        test.World.Spawn(
            new()
            {
                Frame = frame,
                Pose = pose,
                AsFrame = new(FrameBounds.Sphere(50)),
            }
        );

    /// <summary>A visible entity attached to <paramref name="parent"/>, as the shuttle's art is attached to its hull.</summary>
    private static Entity Attach(TestWorld test, Entity parent, RenderData? render = null) =>
        test.World.Spawn(
            new()
            {
                AttachTo = parent,
                AttachOffset = new(new(0, 0, 1), Quaternion.Identity),
                Render = render ?? Visible(),
            }
        );

    [Fact]
    public void AnEntityAttachedToAFrameOwnerTakesTheDepthOfTheFrameThatItsRootOwns()
    {
        using var test = new TestWorld();
        CabinChain chain = SpawnCabinChain(test);
        (Entity hull, _) = SpawnHullWithCameraInside(test, chain);
        Entity art = Attach(test, hull);

        test.Run(1);

        test.World.Latest()
            .InstanceOf(art)
            .ChainDepth.Should()
            .Be(0, "the hull's art, seen from its cabin, is in the cabin, as the hull is");
    }

    [Fact]
    public void ALightAttachedToAFrameOwnerTakesTheDepthOfTheFrameThatItsRootOwns()
    {
        using var test = new TestWorld();
        CabinChain chain = SpawnCabinChain(test);
        (Entity hull, _) = SpawnHullWithCameraInside(test, chain);
        Attach(
            test: test,
            parent: hull,
            render: new RenderData
            {
                Light = new PointLightData(
                    Offset: Pose.Identity,
                    Color: Vector3.One,
                    Power: 40,
                    Radius: 0.05f,
                    CastsShadow: false
                ),
            }
        );

        test.Run(1);

        test.World.Latest()
            .Lights.Select(DepthOf)
            .Should()
            .Equal([(ushort)0], "a lamp on the hull lights the cabin's map");
    }

    [Fact]
    public void AnEntityAttachedToAnAttachedEntityTakesTheDepthOfTheFrameThatTheChainsRootOwns()
    {
        using var test = new TestWorld();
        CabinChain chain = SpawnCabinChain(test);
        (Entity hull, _) = SpawnHullWithCameraInside(test, chain);
        Entity door = Attach(test, Attach(test, hull));

        test.Run(1);

        test.World.Latest().InstanceOf(door).ChainDepth.Should().Be(0, "the chain's root is the hull");
    }

    [Fact]
    public void AnEntityAttachedToTheOwnerOfAFrameOffTheChainTakesTheDepthThatTheOwnerTakes()
    {
        using var test = new TestWorld();
        CabinChain chain = SpawnCabinChain(test);
        // Another ship beside the shuttle, in earth-surface, which draws itself. Its hold is off the camera's chain.
        Entity ship = test.World.Spawn(
            new()
            {
                Frame = chain.Surface,
                Pose = TestWorld.At(-60, 2, 0),
                AsFrame = new(FrameBounds.Sphere(50)),
                Render = Visible(),
            }
        );
        Entity art = Attach(test, ship);

        test.Run(1);
        RenderSnapshot snapshot = test.World.Latest();

        (snapshot.InstanceOf(art).ChainDepth, snapshot.InstanceOf(ship).ChainDepth)
            .Should()
            .Be(((ushort)1, (ushort)1), "earth-surface is the hold's nearest frame on the chain");
    }

    [Fact]
    public void AnEntityAttachedToARootThatOwnsNoFrameTakesTheDepthOfItsFrame()
    {
        using var test = new TestWorld();
        CabinChain chain = SpawnCabinChain(test);
        Entity cart = test.Show(chain.Surface, TestWorld.At(100, 0, 0));
        Entity crate = Attach(test, cart);

        test.Run(1);

        test.World.Latest()
            .InstanceOf(crate)
            .ChainDepth.Should()
            .Be(1, "the cart owns no frame, so the crate stays in earth-surface");
    }

    [Fact]
    public void ABodyInANumericFrameTakesTheDepthOfItsSemanticFrame()
    {
        using var test = TestWorld.OnJolt(
            faults: out _,
            configure: options => options.NumericFrames = NumericFrameTesting.EveryGroupFalls
        );
        CabinChain chain = SpawnCabinChain(test);
        Entity crate = test.World.Spawn(
            new()
            {
                Frame = chain.Surface,
                Pose = TestWorld.At(100, 0, 0),
                Body = TestWorld.Ball,
                Render = Visible(),
            }
        );
        test.Run(2);
        test.World.Frames.IsNumeric(test.World.PhysicsHomeOf(crate)).Should().BeTrue("every group falls");

        test.Run(1);

        test.World.Latest()
            .InstanceOf(crate)
            .ChainDepth.Should()
            .Be(1, "earth-surface holds the crate's falling frame");
    }

    [Fact]
    public void AnInstanceInAnotherTreeTakesTheDepthOfTheRoot()
    {
        using var test = new TestWorld();
        SpawnCabinChain(test);
        FrameHandle otherRoot = test.World.CreateRootFrame(new(FrameBounds.Sphere(1e6f)));
        Entity probe = test.Show(otherRoot, TestWorld.At(5, 0, 0));

        test.Run(1);

        test.World.Latest().InstanceOf(probe).ChainDepth.Should().Be(3, "the chain of four frames ends at depth 3");
    }

    [Fact]
    public void ALightTakesTheDepthOfTheEntityThatCarriesIt()
    {
        using var test = new TestWorld();
        CabinChain chain = SpawnCabinChain(test);
        // A lamp over the apron, one frame above the camera's.
        SpawnLight(
            test: test,
            frame: chain.Surface,
            pose: TestWorld.At(0, 10, 0),
            light: new PointLightData(
                Offset: Pose.Identity,
                Color: Vector3.One,
                Power: 40,
                Radius: 0.05f,
                CastsShadow: false
            )
        );
        // A searchlight in earth, two frames above the camera's.
        SpawnLight(
            test: test,
            frame: chain.Earth,
            pose: TestWorld.At(0, 7e4, 0),
            light: new SpotLightData(
                Offset: Pose.Identity,
                Color: Vector3.One,
                Power: 500,
                Radius: 0.1f,
                CastsShadow: false,
                InnerConeAngle: 0.5f,
                OuterConeAngle: 0.8f
            )
        );
        // A glowing bar in the sun's frame, three frames above the camera's.
        SpawnLight(
            test: test,
            frame: chain.Sun,
            pose: TestWorld.At(0, 0, 1e5),
            light: new TubeLightData(
                Offset: Pose.Identity,
                Color: Vector3.One,
                Power: 30,
                Radius: 0.1f,
                Length: 2,
                CastsShadow: false
            )
        );

        test.Run(1);

        // The lights keep the slot order: the apron's lamp, the searchlight, then the bar.
        test.World.Latest().Lights.Select(DepthOf).Should().Equal(1, 2, 3);
    }

    [Fact]
    public void APuffTakesTheDepthOfTheFrameOfItsRange()
    {
        using var test = TestWorld.OnJolt(faults: out _);
        CabinChain chain = SpawnCabinChain(test);
        test.World.Spawn(
            new()
            {
                Frame = chain.Surface,
                Pose = TestWorld.At(20, 0, 0),
                Render = new RenderData
                {
                    Emitter = new(
                        Rate: 60,
                        Speed: 10,
                        Spread: 0,
                        Look: new(
                            Life: 2,
                            StartRadius: 0.5f,
                            EndRadius: 2,
                            TemperatureRatio: 3,
                            Shading: PuffShading.Glow(new(4, 2, 1))
                        )
                    ),
                },
            }
        );

        test.Run(5);

        test.World.Latest()
            .Puffs.Should()
            .NotBeEmpty()
            .And.AllSatisfy(puff => puff.ChainDepth.Should().Be(1, "the emitter's puffs are in earth-surface"));
    }
}
