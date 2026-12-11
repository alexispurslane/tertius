using Tertius.Host.Scripting;

namespace Tertius.Host.Tests;

/// <summary>
/// The second step of the vertical slice, "a person walks inside the ship while it orbits": one headless run of the
/// checked-in script scripts/walk.json, at the orbit scene's start. The script holds W for 2 s, turns the view a quarter
/// turn left with the mouse, holds W for 2 s again, jumps, and holds W for 2 s more, into the port wall. Every test of the
/// class reads that one run.
/// </summary>
public sealed class WalkRun() : CheckedInRun("walk");

public sealed class WalkSliceTests(WalkRun run) : IClassFixture<WalkRun>
{
    // The cabin floor is at y = -3.5 m in the ship's axes, and the person's capsule center rests 0.9 m above it. The
    // person starts 5 cm higher.
    private const double Standing = -2.6;

    private Double3 PersonAt(string dump) => run.Result.Dump(dump).Entity("person").Pose.Position;

    private static void ExpectNear(Double3 actual, Double3 expected, double tolerance) =>
        Double3.Distance(actual, expected).Should().BeLessThan(tolerance, $"{actual} is not {expected}");

    [Fact]
    public void ThePersonStandsOnTheCabinFloorInTheShipsFrame()
    {
        FramePose standing = run.Result.Dump("standing").Entity("person").Pose;

        standing.Frame.Should().Be("ship");
        standing.Position.Y.Should().BeApproximately(Standing, 0.005);
        ExpectNear(standing.Position with { Y = 0 }, new(0, 0, 10), 1e-3);
    }

    [Fact]
    public void HoldingWWalksThePersonTowardTheShipsNoseAtWalkingSpeed() =>
        // 120 ticks are 2 s, at 3 m/s. The key's release reaches the person as late after its press as the press came after
        // the post.
        ExpectNear(PersonAt("walked") - PersonAt("standing"), new(0, 0, -6), 0.01);

    [Fact]
    public void AfterTheMouseTurnsTheViewAQuarterTurnLeftWWalksTowardTheShipsLeftSide() =>
        ExpectNear(PersonAt("turned") - PersonAt("walked"), new(-6, 0, 0), 0.01);

    [Fact]
    public void AJumpInTheOrbitingShipRisesStraightOffTheDeckAndLandsWhereItLeft()
    {
        Double3 start = PersonAt("turned"),
            top = PersonAt("jumping");

        // A jump at 4 m/s in 9.81 m/s² peaks 0.41 s later, 0.82 m up. The jump acts in the third tick after its post, so the
        // dump comes after 25 moves. The jump speed is an instant velocity and physics moves the person by the chord of
        // each step, so the person is 4 m/s · t - 9.81 m/s² · t² / 2 = 0.815 m up, t = 25/60 s.
        (top.Y - start.Y)
            .Should()
            .BeApproximately(0.815, 0.005);
        ExpectNear(top with { Y = 0 }, start with { Y = 0 }, 0.01);
        ExpectNear(PersonAt("landed"), start, 0.02);
    }

    [Fact]
    public void ThePortWallStopsThePerson()
    {
        Double3 wall = PersonAt("at-wall");

        // 2 s at 3 m/s would take the person 6 m, from x = -6 m to -12 m. The wall's inner face is at x = -9.5 m, and the
        // capsule's radius is 0.3 m.
        wall.X.Should().BeInRange(-9.2, -9.15);
        ExpectNear(wall with { X = 0 }, PersonAt("landed") with { X = 0 }, 0.01);
    }

    [Fact]
    public void TheShipCarriesThePersonTensOfKilometersRoundEarthWhileItWalksAFewMetersInside()
    {
        static Double3 InEarth(StateDump dump)
        {
            FramePose ship = dump.Entity("ship").Pose,
                person = dump.Entity("person").Pose;
            return ship.Position + ship.Rotation.Rotate(person.Position);
        }

        StateDump first = run.Result.Dump("standing"),
            last = run.Result.Dump("landed");

        // 387 ticks, 6.45 s, at 7.67 km/s.
        Double3.Distance(InEarth(last), InEarth(first)).Should().BeInRange(49e3, 50e3);
        Double3.Distance(PersonAt("landed"), PersonAt("standing")).Should().BeLessThan(9);
        last.Entity("person").Pose.Frame.Should().Be("ship");
    }

    [Fact]
    public void TheRunReportsNoErrorAndShowsThePersonsView()
    {
        StateDump last = run.Result.Dump("at-wall");

        last.Errors.Should().BeEmpty();
        last.Camera.Should().Be("person");
        run.ValidationMessages.Should().BeEmpty();
    }

    [Fact]
    public void FromInsideTheCabinThePersonSeesALitFloorAndTheNoseWallAhead()
    {
        // The person looks along the ship's -Z from 1.65 m above the floor, 39.5 m from the nose wall. The nose window
        // fills the middle of the image, rows 344 to 375, so the probe of the nose wall sits above it, where the wall spans
        // rows 276 to 343. The sun stands straight above the ship, so the hull keeps its direct light out, but the Earth
        // below is sunlit, and the side windows let its blue light in (issue #229). The hash grid cache (#227) carries
        // that light on through the cabin's later bounces, so the Earth's blue, not the lamps' warmth, sets the floor's
        // color: (46, 53, 79) here, (31, 28, 25) without the cache. So the test asks only that the floor and the wall
        // show light. An unlit floor shows black.
        Png cabin = run.Capture("cabin");
        (int r, int g, int b) floor = cabin.Average(640, 650);
        (int r, int g, int b) wall = cabin.Average(640, 310);

        (floor.r + floor.g + floor.b).Should().BeGreaterThan(60, $"the floor ahead is lit, not {floor}");
        (wall.r + wall.g + wall.b).Should().BeGreaterThan(150, $"the nose wall ahead is lit, not {wall}");
    }

    [Fact]
    public void TheEnclosedDeckStaysLitAcrossTheLocalLightGrids()
    {
        Png cabin = run.Capture("cabin");
        // The first two probes straddle the far edge of the local lighting on the same floor.
        // The last two lie under the solid roof where sunlight leaked onto the deck.
        // Each point shows light. The hash grid cache (#227) turns the deck's color from the lamps' warmth to the Earth's
        // blue, so the test no longer asks for warmth. The capture draws 2 frames, so the cache has not settled: the
        // two probes at the edge read (53, 68, 112) and (80, 106, 167) here, and match within 2% after 17 frames.
        foreach ((int x, int y) in new[] { (425, 495), (425, 515), (550, 600), (690, 548) })
        {
            (int red, int green, int blue) = cabin.Average(x, y);
            (red + green + blue).Should().BeGreaterThan(45, $"the enclosed deck at ({x}, {y}) is lit");
        }
    }

    [Fact]
    public void ThroughTheNoseWindowAheadThePersonSeesDarkSpace()
    {
        // The nose window is 6 m wide and 2 m tall, centered at eye height, so it is in the middle of the image. The ship's
        // nose points along its motion, level, and Earth's horizon is 19.8 degrees below level, out of the window's view.
        // Space is black, and the pane in the window adds its own lamp-lit color, a dark blue gray. The C# BRDF gives the
        // pane at most 22 % more light here than Blinn-Phong did, mostly because its diffuse part no longer gives up the
        // Fresnel share (https://github.com/alexispurslane/tertius/wiki/pbr-brdf, "Decisions", 13). So the bound of 90 grew by that share, to 110: the tone
        // curve and the sRGB curve grow less than in proportion at these levels. Since the lamps reach as far as their power
        // carries (https://github.com/alexispurslane/tertius/wiki/local-light-shadows, Part 4), not 10 m, they light the pane at full strength, and at the
        // fixed exposure of 0 stops it shows a lighter gray, (82, 84, 85), still a little blue. So the bound grew to 270.
        //
        // Changed on purpose by the still rule of the probes (issue #234): the capture now shows the cabin's settled bounce
        // light, where it showed the first mottled frame of a cold cache. The window lights (#219) bring in the Earth's light too. The brighter cabin lowers the automatic exposure,
        // and the pane shows black, (0, 0, 0), where it showed (3, 3, 4). So the pane may be as blue as red.
        (int r, int g, int b) window = run.Capture("cabin").Average(640, 360);

        (window.r + window.g + window.b < 270 && window.b >= window.r)
            .Should()
            .BeTrue($"dark space shows through the pane, not {window}");
    }

    [Fact]
    public void AfterTheQuarterTurnThePortWallFillsTheView()
    {
        // After the quarter turn, the person faces the port wall from 3.5 m away, and the wall fills the image. In SI units
        // each capture takes the automatic exposure of a scripted run. The hash grid cache (#227) carries the Earth's light
        // from the side windows on through the cabin's later bounces, so the wall shows the Earth's blue: (111, 138, 197)
        // at the top left here, where it showed the lamps' warm gray, (77, 72, 65), without the cache.
        Png turned = run.Capture("turned");
        foreach ((int x, int y) in new[] { (300, 100), (640, 360), (980, 620) })
        {
            (int r, int g, int b) wall = turned.Average(x, y);
            (wall.r + wall.g + wall.b)
                .Should()
                .BeGreaterThan(150, $"the lit port wall shows at ({x}, {y}), not {wall}");
            wall.b.Should().BeGreaterThan(wall.r, $"the port wall at ({x}, {y}) shows the Earth's blue, not {wall}");
        }
    }
}
