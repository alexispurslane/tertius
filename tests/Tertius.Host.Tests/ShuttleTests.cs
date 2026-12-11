using System.Numerics;
using Tertius.Demo;
using Tertius.Simulation;
using static Tertius.Testing.WorldTesting;
using DemoSurface = Tertius.Demo.DemoScenes.DemoSurface;
using Shuttle = Tertius.Demo.DemoScenes.Shuttle;

namespace Tertius.Host.Tests;

/// <summary>
/// The parked shuttle of the demo (<see cref="Shuttle"/>), on the World and the real Jolt backend. It stands at Earth's
/// north pole in a root frame with Earth's point gravity, unturned, so its +Y is up.
/// </summary>
public sealed class ShuttleTests : IDisposable
{
    private readonly World world = HostTesting.NewJoltWorld();

    public void Dispose() => world.Dispose();

    /// <summary>
    /// The porch's lip reaches over the boarding stair's landing, across the gap, and its underside keeps 5 mm of air above
    /// the landing's top, which lies <see cref="BoardingStair.LipDrop"/> under the porch's floor. So the person steps
    /// 3.5 cm down onto the landing, and the lip never rests in the landing.
    /// </summary>
    /// <summary>
    /// Each pane carries the light of its window: a convex quad in the hull's outer skin whose front faces into the cabin, from
    /// the hole's outer corners toward its inner ones (ARCHITECTURE.md, "Window lights").
    /// </summary>
    [Fact]
    public void EveryWindowIsAConvexQuadInTheOuterSkinThatFacesIntoTheCabin()
    {
        foreach (HullPane pane in Shuttle.Glass)
        {
            WindowLightData window = Shuttle.WindowOf(pane);
            Vector2[] corners = [window.Corner0, window.Corner1, window.Corner2, window.Corner3];
            for (int i = 0; i < 4; i++)
            {
                Vector2 edge = corners[(i + 1) % 4] - corners[i];
                Vector2 next = corners[(i + 2) % 4] - corners[(i + 1) % 4];
                (edge.X * next.Y - edge.Y * next.X)
                    .Should()
                    .BePositive($"{pane.Id} turns left at each corner, seen from its front");
            }
            var front = Vector3.Transform(Vector3.UnitZ, window.Offset.Rotation);
            Vector3.Dot(front, pane.Inner[0] - pane.Outer[0]).Should().BePositive($"{pane.Id} faces into the cabin");
            Vector3 middle = pane.Center + window.Offset.Position;
            foreach (Vector3 corner in pane.Outer)
                Vector3
                    .Dot(corner - middle, front)
                    .Should()
                    .BeApproximately(0, 1e-4f, $"{pane.Id} lies in the outer skin");
        }
    }

    [Fact]
    public void ThePorchsLipReachesOverTheLandingWithAirUnderIt()
    {
        float landingTop = Shuttle.Hatch.Min.Y - BoardingStair.LipDrop,
            overLanding = Shuttle.Hull.Max.X + BoardingStair.Gap;
        Vector3[] lip = [.. Shuttle.Walkway.Where(corner => corner.X > overLanding)];

        lip.Should().NotBeEmpty("the walkway reaches beyond the gap");
        lip.Max(corner => corner.X)
            .Should()
            .BeApproximately(overLanding + BoardingStair.LipOverlap, 1e-5f, "the lip reaches 0.3 m over the landing");
        lip.Min(corner => corner.Y).Should().BeApproximately(landingTop + 0.005f, 1e-5f, "5 mm of air under the lip");
        lip.Max(corner => corner.Y)
            .Should()
            .BeApproximately(Shuttle.Hatch.Min.Y, 1e-5f, "the lip is the porch's floor");
    }

    /// <summary>
    /// The shuttle's bubble, an ellipsoid round its origin, holds the hull's box grown by 2 m on every side. So it holds the
    /// porch's lip, 0.6 m beyond the starboard face, and a person who stands on it, with room to spare.
    /// </summary>
    [Fact]
    public void TheBubbleHoldsTheHullsBoxGrownByTwoMeters()
    {
        Vector3 grown = Vector3.Max(-Shuttle.Hull.Min, Shuttle.Hull.Max) + new Vector3(2),
            inBubble = grown / Shuttle.Bubble;
        inBubble
            .LengthSquared()
            .Should()
            .BeLessThanOrEqualTo(1 + 1e-5f, "the grown box's far corner lies in the bubble");
        (Shuttle.Bubble - new Vector3(15.45f, 11.95f, 29.48f)).Length().Should().BeLessThan(0.01f);
    }

    /// <summary>
    /// A ball is let go 1.5 m above the cabin floor. The shuttle's frame has no gravity field of its own, so the ball
    /// feels only the opposite of the frame's proper acceleration, which the engine derives from the parked hull's rest
    /// (ARCHITECTURE.md, "How a frame moves"). Over 15 ticks it gains the velocity of a fall with the gravity at the
    /// shuttle's place, G·M / r², about 9.82 m/s² down. A new frame reads no proper acceleration during its first step,
    /// so the measure starts after two ticks.
    /// </summary>
    [Fact]
    public void ABallInTheParkedCabinFallsWithThePlanetsGravity()
    {
        FrameHandle earth = world.CreateRootFrame(
            new(FrameBounds.Sphere(1e7f), GravityField.Point(DemoScenes.EarthMu))
        );
        double r = DemoScenes.EarthRadius - Shuttle.Hull.Min.Y;
        FrameHandle cabin = world.GetOwnedFrame(
            Shuttle.Park(world: world, frame: earth, pose: new(new(0, r, 0), DQuaternion.Identity))
        );
        Entity ball = world.Spawn(
            new()
            {
                Frame = cabin,
                Pose = At(0, -Shuttle.Cabin.Y + 1.5),
                Body = Ball(0.1f),
            }
        );
        Tick(world, 2);
        Double3 before = world.VelocityIn(ball, cabin);

        const int ticks = 15;
        Tick(world, ticks);
        Double3 acceleration = (world.VelocityIn(ball, cabin) - before) / (ticks * world.DeltaTime);

        double g = DemoScenes.EarthMu / (r * r);
        acceleration.Y.Should().BeApproximately(-g, 0.01, "the cabin's contents have the weight of the ground");
        Math.Abs(acceleration.X).Should().BeLessThan(0.01);
        Math.Abs(acceleration.Z).Should().BeLessThan(0.01);
    }

    /// <summary>
    /// Physics keeps the glass solid, as in the orbit scene's ship: the interior shape is the drawn hull's solid with the
    /// glass in it. A crate thrown at 5 m/s from 1 m inside the middle of each pane toward it stays in the cabin, on the
    /// inner side of that pane's hole. Through a hole it would be 1.5 m past the glass after 0.5 s.
    /// </summary>
    [Fact]
    public void TheInteriorStaysSolidAtTheGlass()
    {
        FrameHandle space = world.CreateRootFrame(new(FrameBounds.Sphere(1e4f)));
        FrameHandle cabin = world.GetOwnedFrame(Shuttle.Park(world: world, frame: space, pose: DPose.Identity));
        Shuttle.Glass.Should().HaveCount(21);
        (HullPane Pane, Entity Crate)[] crates =
        [
            .. Shuttle.Glass.Select(pane =>
                (
                    pane,
                    world.Spawn(
                        new()
                        {
                            Frame = cabin,
                            Pose = new(pane.Center - PaneChecks.Normal(pane), DQuaternion.Identity),
                            LinearVelocity = PaneChecks.Normal(pane) * 5,
                            Body = new(
                                Shape: new BoxShapeDesc(new(0.15f)),
                                Mass: 5,
                                LinearDamping: 0,
                                AngularDamping: 0
                            ),
                        }
                    )
                )
            ),
        ];
        Tick(world, 30);

        foreach ((HullPane pane, Entity crate) in crates)
        {
            world.GetFrame(crate).Should().Be(cabin);
            Double3 place = world.PoseIn(crate, cabin).Position;
            Double3
                .Dot(PaneChecks.Normal(pane), place - pane.Inner[0])
                .Should()
                .BeLessThan(
                    0,
                    $"the glass of {pane.Id}, like the wall, keeps the crate in the cabin, but it is at {place}"
                );
        }
    }

    /// <summary>
    /// In the scene <c>demo-surface</c>, each of the 40 panes of <see cref="Shuttle.Glass"/> is an entity with the pane's
    /// scene id, in the shuttle's frame at the pane's center, unturned. Its material is glass, it casts no shadow, as the orbit
    /// scene's panes are, and it has no body, because the interior shape is solid at the glass.
    /// </summary>
    [Fact]
    public void EachPaneIsGlassThatCastsNoShadow()
    {
        var resources = new RecordingResources();
        SceneInstance scene = DemoScenes.All.Single(s => s.Name == "demo-surface").Build(world, resources);
        FrameHandle cabin = world.GetOwnedFrame(scene["shuttle"]);

        Shuttle.Glass.Should().HaveCount(21);
        foreach (HullPane pane in Shuttle.Glass)
        {
            Entity entity = scene[pane.Id];
            world.GetFrame(entity).Should().Be(cabin, pane.Id);
            DPose pose = world.PoseIn(entity, cabin);
            (pose.Position - pane.Center).Length.Should().BeLessThan(1e-4, $"{pane.Id} stands at its center");
            Math.Abs(pose.Rotation.W)
                .Should()
                .BeGreaterThan(1 - 1e-9, $"{pane.Id} is unturned, so its mesh lies in its hole");
            world.GetRender(entity).Flags.Should().Be(RenderFlags.Visible, pane.Id);
            MaterialDesc glass = resources.Materials[world.GetRender(entity).Material];
            glass.Alpha.Should().Be(new AlphaMode(new GlassAlpha()));
            glass.BaseColor.W.Should().Be(0, "a clear canopy transmits sunlight without diffuse scattering");
            glass.Reflectance.Should().BeGreaterThan(0, "the coating still reflects light");
            world.GetBody(entity).Should().BeNull(pane.Id);
        }
    }

    /// <summary>
    /// The drawn hull of the shuttle in <c>demo-surface</c> is never an impostor: a flat picture of the hull alone cannot hold
    /// the person inside at its depth.
    /// </summary>
    [Fact]
    public void TheDrawnHullIsNeverAnImpostor()
    {
        SceneInstance scene = DemoScenes.All.Single(s => s.Name == "demo-surface").Build(world, RenderResources.None);

        world
            .GetRender(scene["shuttle"])
            .Flags.Should()
            .Be(RenderFlags.Visible | RenderFlags.CastsShadow | RenderFlags.NoImpostor);
    }

    /// <summary>
    /// The clip holds the pen on the port structural rib at z = -6.40 m, clear of every window opening: the line from
    /// each end and from the middle of the pen out through the port wall crosses no pane's hole.
    /// </summary>
    [Fact]
    public void ThePenHangsOnThePortPillar()
    {
        Double3 pen = DemoSurface.PenClip.Position;
        double half = DemoSurface.PenHalf.Z;

        Shuttle.InsideCabin(pen, margin: 0.01).Should().BeTrue("the clipped pen rests inside the fitted cabin");
        foreach (double z in new[] { pen.Z - half, pen.Z, pen.Z + half })
        {
            Double3 start = pen with { Z = z },
                end = start with { X = Shuttle.Hull.Min.X - 0.5 };
            Shuttle
                .Glass.Should()
                .NotContain(
                    pane =>
                        PaneChecks.CrossesTheHole(pane.Outer, start, end)
                        || PaneChecks.CrossesTheHole(pane.Inner, start, end),
                    $"the wall behind the pen at z = {z} is solid"
                );
        }
    }

    /// <summary>
    /// Four lamps hang on the port and starboard structural ribs at z = -5.0 m and 0.2 m, at y = 1.25 m on the solid
    /// lower walls cleanly below the side windows: each a glowing panel 0.05 m thick, 0.5 m tall and 0.15 m wide. The line
    /// from each lamp's middle out through the wall crosses no pane's hole.
    /// </summary>
    [Fact]
    public void TheLampsHangOnPillarsClearOfTheGlass()
    {
        SceneInstance scene = DemoScenes.All.Single(s => s.Name == "demo-surface").Build(world, RenderResources.None);
        FrameHandle cabin = world.GetOwnedFrame(scene["shuttle"]);

        Shuttle.Lamps.Should().HaveCount(4);
        Shuttle
            .Lamps.Select(lamp => (Math.Sign(lamp.Panel.Center.X), lamp.Panel.Center.Z))
            .Should()
            .BeEquivalentTo([(-1, -5.0f), (-1, 0.2f), (1, -5.0f), (1, 0.2f)]);
        foreach ((string id, BoundingBox panel) in Shuttle.Lamps)
        {
            float side = MathF.Sign(panel.Center.X),
                rib = panel.Center.Z;
            (panel.Max - panel.Min - new Vector3(0.05f, 0.8f, 0.16f))
                .Length()
                .Should()
                .BeLessThan(1e-5f, $"{id} is 0.05 m thick, 0.8 m tall and 0.16 m wide");
            float expectedWall = Shuttle.CabinHalfWidth(rib, panel.Center.Y) - 0.08f;
            (side > 0 ? panel.Max.X : -panel.Min.X)
                .Should()
                .BeApproximately(expectedWall, 1e-4f, $"{id} mounts on the interior wall rib");
            panel.Center.Y.Should().BeApproximately(1.25f, 1e-5f, $"{id} sits cleanly below the upper window shoulder");
            panel.Min.Z.Should().BeGreaterThanOrEqualTo(rib - 0.1f, $"{id} lies within its rib");
            panel.Max.Z.Should().BeLessThanOrEqualTo(rib + 0.1f, $"{id} lies within its rib");
            Double3 middle = panel.Center,
                outside = middle with { X = side * (Shuttle.Hull.Max.X + 0.5) };
            Shuttle
                .Glass.Should()
                .NotContain(
                    pane =>
                        PaneChecks.CrossesTheHole(pane.Outer, middle, outside)
                        || PaneChecks.CrossesTheHole(pane.Inner, middle, outside),
                    $"the solid wall hides {id} from outside"
                );

            Entity lamp = scene[id];
            world.GetFrame(lamp).Should().Be(cabin);
            DPose pose = world.PoseIn(lamp, cabin);
            (pose.Position - panel.Center).Length.Should().BeLessThan(1e-5, id);
            RectLightData light = world.GetRender(lamp).Light is RectLightData face ? face : default;
            light.Power.Should().Be(4, $"{id} carries a 4 W diffused wall sconce");
            light.CastsShadow.Should().BeTrue($"the light of {id} casts shadows; its panel does not darken it");
            (light.Offset.Position - new Double3(-side * 0.025, 0, 0))
                .Length.Should()
                .BeLessThan(1e-6, $"the light of {id} is the panel's face toward the cabin");
            (Vector3.Transform(Vector3.UnitZ, light.Offset.Rotation) - new Vector3(-side, 0, 0))
                .Length()
                .Should()
                .BeLessThan(1e-6f, $"the face of {id} shines toward the cabin's middle");
            (light.Width, light.Height)
                .Should()
                .Be((0.16f, 0.8f), $"the light of {id} is as wide and as tall as its face");
            light.SurfaceRadiance.X.Should().BeLessThan(12f, $"{id} stays a calm diffused wall sconce");
        }
    }

    /// <summary>
    /// Five overhead ceiling panel lamps sit inside the fitted cabin ceiling (aft cabin, ramp and cockpit overhead), cast
    /// shadows straight down and stay below 12 W/(m²·sr) face radiance so they illuminate the cabin evenly without glare.
    /// </summary>
    [Fact]
    public void TheCeilingLampsSitInsideTheCabinAndShineStraightDownWithCalmRadiance()
    {
        SceneInstance scene = DemoScenes.All.Single(s => s.Name == "demo-surface").Build(world, RenderResources.None);
        FrameHandle cabin = world.GetOwnedFrame(scene["shuttle"]);

        Shuttle.CeilingLamps.Should().HaveCount(5);
        foreach ((string id, BoundingBox panel, float power) in Shuttle.CeilingLamps)
        {
            Shuttle
                .InsideCabin(panel.Center, margin: 0.01)
                .Should()
                .BeTrue($"{id} sits inside the fitted cabin ceiling");
            Entity lamp = scene[id];
            world.GetFrame(lamp).Should().Be(cabin);
            RectLightData light = world.GetRender(lamp).Light is RectLightData face ? face : default;
            light.Power.Should().Be(power, id);
            light.CastsShadow.Should().BeTrue($"{id} casts shadows");
            (Vector3.Transform(Vector3.UnitZ, light.Offset.Rotation) + Vector3.UnitY)
                .Length()
                .Should()
                .BeLessThan(1e-5f, $"{id} shines straight down into the cabin");
            light.SurfaceRadiance.X.Should().BeLessThan(12f, $"{id} stays a calm diffused panel");
        }
    }

    /// <summary>
    /// Each still camera inside the shuttle in <c>demo-surface</c> lies at least 0.2 m inside the fitted cabin's walls,
    /// floor, ceiling and bulkheads.
    /// </summary>
    [Theory]
    [InlineData("cabin-camera")]
    [InlineData("pen-camera")]
    [InlineData("hand-camera")]
    [InlineData("window-camera")]
    [InlineData("port-window-camera")]
    [InlineData("cockpit-camera")]
    public void EachCameraInTheShuttleLiesInsideTheCabin(string camera)
    {
        SceneInstance scene = DemoScenes.All.Single(s => s.Name == "demo-surface").Build(world, RenderResources.None);
        FrameHandle cabin = world.GetOwnedFrame(scene["shuttle"]);

        world.GetFrame(scene[camera]).Should().Be(cabin);
        Double3 p = world.PoseIn(scene[camera], cabin).Position;
        Shuttle
            .InsideCabin(p, margin: 0.2)
            .Should()
            .BeTrue($"{camera} at {p} lies at least 0.2 m inside the fitted cabin");
    }

    /// <summary>
    /// A person stands at <see cref="Shuttle.SeatStand"/>. The line to its eye from <c>cockpit-outside-camera</c> crosses
    /// both skins inside the real opening of <c>pane-cockpit-starboard-fore</c>.
    /// </summary>
    [Theory]
    [InlineData("cockpit-outside-camera", "pane-cockpit-starboard-fore")]
    public void TheOutsideCamerasSeeTheSeatedPersonThroughTheGlass(string camera, string pane)
    {
        SceneInstance scene = DemoScenes.All.Single(s => s.Name == "demo-surface").Build(world, RenderResources.None);
        FrameHandle cabin = world.GetOwnedFrame(scene["shuttle"]);
        Double3 eye = Shuttle.SeatStand + DemoSurface.Eye;

        Double3 view = world.PoseIn(scene[camera], cabin).Position;

        PaneChecks
            .Through(Shuttle.Glass.Single(p => p.Id == pane), view, eye)
            .Should()
            .BeTrue($"the line from {camera} at {view} to the eye at {eye} passes through {pane}");
    }

    /// <summary>
    /// Spawns the free, dynamic hull at the origin of <paramref name="space"/>, unturned, turning at
    /// <paramref name="angular"/>, with the linear velocity at its origin that keeps the point at
    /// <see cref="HostTesting.ShuttleCenterOfMass"/> still: the turn's velocity at the origin about that point.
    /// </summary>
    private Entity FreeHull(FrameHandle space, Vector3 angular) =>
        world.Spawn(
            new()
            {
                Frame = space,
                Pose = DPose.Identity,
                LinearVelocity = Double3.Cross(angular, -(Double3)HostTesting.ShuttleCenterOfMass),
                AngularVelocity = angular,
                Body = Shuttle.Body(BodyMotion.Dynamic),
                AsFrame = new(new(Shuttle.Bubble)),
            }
        );

    /// <summary>
    /// The engine keeps the center of mass that Jolt computes for the hull's shape, and publishes it in the body facts
    /// (https://github.com/alexispurslane/tertius/wiki/parts, "Settled forks"). The hull's shape is the box round the Lunar Shuttle's model, so the center
    /// of mass is the box's middle, within 1 mm: 0.27 m below the cabin's middle and 0.48 m forward of it, since the
    /// model's wheels reach lower than its roof reaches up, and its nose farther than its tail.
    /// </summary>
    [Fact]
    public void TheShuttlesHullHasItsCenterOfMassInTheMiddleOfTheModelsBox()
    {
        FrameHandle space = world.CreateRootFrame(new(FrameBounds.Sphere(1e4f)));
        Entity hull = FreeHull(space, Vector3.Zero);

        BodyFacts facts = world.Snapshot.BodyOf(hull).Found();

        Vector3
            .Distance(facts.CenterOfMass, Shuttle.Hull.Center)
            .Should()
            .BeLessThan(1e-3f, $"the engine's center of mass {facts.CenterOfMass} is the box's middle");
        facts.CenterOfMass.Y.Should().BeApproximately(-0.27f, 0.01f);
        facts.CenterOfMass.Z.Should().BeApproximately(-0.48f, 0.01f);
    }

    /// <summary>
    /// The free hull spins in a root frame with no gravity, about X at 0.5 rad/s and, in another root frame, about its long
    /// axis at 0.3 rad/s. Physics turns a free body about its center of mass, so after 2 s the point at
    /// <see cref="HostTesting.ShuttleCenterOfMass"/> is where it started, within 1 mm. A center of mass off by d moves that point by
    /// about d in that time, from the turn and from the drift that the spawn velocity gives the true center.
    /// </summary>
    [Fact]
    public void TheCenterOfMassStaysStillWhileTheFreeHullSpins()
    {
        var longAxis = Vector3.Transform(Vector3.UnitZ, Shuttle.Inertia.Axes);
        (FrameHandle Space, Entity Hull, string Spin)[] cases =
        [
            .. new[]
            {
                (Spin: 0.5f * Vector3.UnitX, Name: "about X"),
                (Spin: 0.3f * longAxis, Name: "about the long axis"),
            }.Select(spin =>
            {
                FrameHandle space = world.CreateRootFrame(new(FrameBounds.Sphere(1e4f)));
                return (space, FreeHull(space, spin.Spin), spin.Name);
            }),
        ];

        Tick(world, 120);

        foreach ((FrameHandle space, Entity hull, string spin) in cases)
        {
            DPose pose = world.PoseIn(hull, space);
            Double3 center = pose.Position + pose.Rotation.Rotate((Double3)HostTesting.ShuttleCenterOfMass);
            (center - HostTesting.ShuttleCenterOfMass)
                .Length.Should()
                .BeLessThan(1e-3, $"the center of mass stays still while the hull spins {spin}");
            pose.Rotation.AngularVelocityTo(DQuaternion.Identity, 1)
                .Length.Should()
                .BeGreaterThan(0.5, $"the hull has turned {spin}");
        }
    }

    /// <summary>
    /// A torque of 10,000 N·m along each principal axis of <see cref="Shuttle.Inertia"/> acts on the hull at rest for 30
    /// ticks, in a root frame with no gravity and no damping. Its angular velocity along that axis is then the torque times
    /// the time over the moment, within 0.1 %. Across the axis it is less than 0.1 % of that, so the axis is principal.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ATorqueAlongEachPrincipalAxisTurnsTheHullAboutThatAxisAtItsMoment(int principal)
    {
        const float torque = 10_000;
        const int ticks = 30;
        var axis = Vector3.Transform(
            principal switch
            {
                0 => Vector3.UnitX,
                1 => Vector3.UnitY,
                _ => Vector3.UnitZ,
            },
            Shuttle.Inertia.Axes
        );
        float moment = principal switch
        {
            0 => Shuttle.Inertia.Moments.X,
            1 => Shuttle.Inertia.Moments.Y,
            _ => Shuttle.Inertia.Moments.Z,
        };
        FrameHandle space = world.CreateRootFrame(new(FrameBounds.Sphere(1e4f)));
        Entity hull = world.Spawn(
            new()
            {
                Frame = space,
                Pose = DPose.Identity,
                Body = Shuttle.Body(BodyMotion.Dynamic),
                AsFrame = new(new(Shuttle.Bubble)),
                Components = [new TorqueFor(ticks, torque * axis)],
            }
        );

        Tick(world, ticks + 5);

        Vector3 turning = world.AngularVelocityIn(hull, space);
        float expected = torque * ticks * (float)world.DeltaTime / moment;
        float along = Vector3.Dot(turning, axis);
        along
            .Should()
            .BeApproximately(
                expected,
                expected * 1e-3f,
                $"the moment about principal axis {principal} is {moment} kg·m²"
            );
        (turning - along * axis)
            .Length()
            .Should()
            .BeLessThan(expected * 1e-3f, $"the hull turns about principal axis {principal} alone");
    }

    /// <summary>
    /// The live world lands the shuttle on its tail (https://github.com/alexispurslane/tertius/wiki/live-world, part 3). A dynamic hull stands nose up, its
    /// roof toward +Z, 1 cm above a static pad, in a root frame with 1 g. It settles on its tail face and stays upright,
    /// its nose within 1 degree of straight up, in every tick for 60 s.
    /// </summary>
    [Fact]
    public void TheHullStandsOnItsTailOnAFlatPad()
    {
        FrameHandle ground = world.CreateRootFrame(
            new(FrameBounds.Sphere(1e4f), GravityField.Uniform(new(0, -9.81f, 0)))
        );
        world.Spawn(
            new()
            {
                Frame = ground,
                Pose = At(0, 0.6),
                Body = new(Shape: new BoxShapeDesc(new(8, 0.6f, 8)), Motion: BodyMotion.Static),
            }
        );
        Entity hull = world.Spawn(
            new()
            {
                Frame = ground,
                Pose = new(
                    new(0, 1.2 + Shuttle.Hull.Max.Z + 0.01, 0),
                    DQuaternion.FromAxisAngle(Double3.UnitX, Math.PI / 2)
                ),
                Body = Shuttle.Body(BodyMotion.Dynamic),
                AsFrame = new(new(Shuttle.Bubble)),
            }
        );

        double worst = 0;
        for (int tick = 0; tick < 3600; tick++)
        {
            world.Tick();
            Double3 nose = world.PoseIn(hull, ground).Rotation.Rotate(-Double3.UnitZ);
            worst = Math.Max(worst, Math.Acos(Math.Clamp(nose.Y, -1, 1)) * 180 / Math.PI);
        }

        worst.Should().BeLessThan(1, "the hull stands on its tail");
        world
            .PoseIn(hull, ground)
            .Position.Y.Should()
            .BeApproximately(1.2 + Shuttle.Hull.Max.Z, 0.01, "it rests on its tail face");
    }

    /// <summary>
    /// The tram's tail face is flat across the whole cross-section: the triangles of the drawn hull at its aft end lie at
    /// z = 8 and face aft, their area is the full cross-section's less the pocket's mouth, 1.4 m square, and their outline
    /// holds every corner of the full cross-section. The loft's convex shape's points at z = 8 are its eight true corners.
    /// </summary>
    [Fact]
    public void TheTailFaceIsFlatAcrossTheCrossSection()
    {
        Vector2[] full =
        [
            new(-2.8f, -2),
            new(2.8f, -2),
            new(3, -1.8f),
            new(3, -1.2f),
            new(3, 1.2f),
            new(2.2f, 2),
            new(-2.2f, 2),
            new(-3, 1.2f),
            new(-3, -1.2f),
            new(-3, -1.8f),
        ];
        double fullArea = 0;
        for (int i = 0; i < full.Length; i++)
            fullArea += (full[i].X * full[(i + 1) % full.Length].Y - full[(i + 1) % full.Length].X * full[i].Y) / 2.0;
        MeshData mesh = Shuttle.Loft.Mesh();

        double area = 0;
        var outline = new HashSet<Vector2>();
        for (int i = 0; i < mesh.Indices.Length; i += 3)
        {
            Vector3 a = mesh.Vertices[mesh.Indices[i]].Position,
                b = mesh.Vertices[mesh.Indices[i + 1]].Position,
                c = mesh.Vertices[mesh.Indices[i + 2]].Position;
            if ((a.Z + b.Z + c.Z) / 3 < 7.99f)
                continue;
            foreach (Vector3 corner in new[] { a, b, c })
            {
                corner.Z.Should().Be(8, "the tail face is flat");
                outline.Add(new(corner.X, corner.Y));
            }

            var wound = Vector3.Cross(b - a, c - a);
            Vector3.Normalize(wound).Z.Should().BeApproximately(1, 1e-6f, "the tail face faces aft");
            area += wound.Length() / 2;
        }

        area.Should()
            .BeApproximately(fullArea - 1.4 * 1.4, 1e-4, "the face spans the full cross-section round the pocket");
        outline.Should().Contain(full);
        Shuttle
            .Loft.Shape()
            .Should()
            .BeOfType<ConvexHullShapeDesc>()
            .Which.Points.Where(p => p.Z == 8)
            .Select(p => new Vector2(p.X, p.Y))
            .Should()
            .BeEquivalentTo(new[] { 0, 1, 2, 4, 5, 6, 7, 9 }.Select(c => full[c]));
    }

    /// <summary>
    /// In the scene <c>demo-shuttle</c>, each shuttle carries the main engine's nozzle in its frame: its axis lies along Z
    /// through the x and y of the center of mass, where the engine pushes. Its aft rim lies 5 cm inside the hull's tail
    /// face, and its front 0.5 m ahead of that.
    /// </summary>
    [Fact]
    public void TheNozzleIsRecessedOnTheLineOfThrust()
    {
        SceneInstance scene = DemoScenes.All.Single(s => s.Name == "demo-shuttle").Build(world, RenderResources.None);
        MeshData mesh = Shuttle.Nozzle.Mesh();
        foreach (string shuttle in new[] { "standing", "lying" })
        {
            FrameHandle cabin = world.GetOwnedFrame(scene[shuttle]);
            Entity nozzle = scene[$"{shuttle}-nozzle"];
            world.GetFrame(nozzle).Should().Be(cabin, $"the nozzle of {shuttle} lies in its frame");
            DPose pose = world.PoseIn(nozzle, cabin);
            Double3 axis = pose.Rotation.Rotate(Double3.UnitY);
            Math.Abs(axis.Z).Should().BeApproximately(1, 1e-9, "the nozzle's axis lies along Z");
            pose.Position.X.Should()
                .BeApproximately(HostTesting.ShuttleCenterOfMass.X, 1e-6, "the axis passes through the center of mass");
            pose.Position.Y.Should()
                .BeApproximately(HostTesting.ShuttleCenterOfMass.Y, 1e-6, "the axis passes through the center of mass");

            Double3[] points =
            [
                .. mesh.Vertices.Select(vertex => pose.Position + pose.Rotation.Rotate((Double3)vertex.Position)),
            ];
            points
                .Max(p => p.Z)
                .Should()
                .BeApproximately(Shuttle.Hull.Max.Z - 0.05, 1e-5, "the aft rim lies 5 cm inside the tail face");
            points.Min(p => p.Z).Should().BeApproximately(Shuttle.Hull.Max.Z - 0.55, 1e-5);
        }
    }

    /// <summary>A test component that adds <paramref name="torque"/>, in the axes of its entity's frame, on each of its first
    /// <paramref name="ticks"/> ticks.</summary>
    private sealed class TorqueFor(int ticks, Vector3 torque) : IComponent
    {
        private int handled;

        public int Priority => 0;

        public EventMask Wants => EventMask.Of<Tick>();

        public void Handle(Self self, scoped ref EventList events, scoped ref Outbox outbox)
        {
            if (handled++ < ticks)
                self.Body.AddTorque(torque);
        }
    }
}
