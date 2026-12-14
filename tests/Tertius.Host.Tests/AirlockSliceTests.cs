using System.Numerics;
using Tertius.Host.Scripting;

namespace Tertius.Host.Tests;

/// <summary>
/// The third step of the vertical slice, "the person goes through an airlock to the outside": one headless run of the
/// checked-in script scripts/airlock.json, at the orbit scene's start. The person turns toward the airlock, walks into its
/// chamber, presses E, and walks out through the hatch when it opens. Outside, where it is weightless, it drifts away
/// from the hull, turns round, and thrusts back toward the ship until it drifts in through the hatch and lands in the
/// chamber. It presses E again and walks back into the cabin. Every test of the class reads that one run.
/// </summary>
public sealed class AirlockRun() : CheckedInRun("airlock");

public sealed class AirlockSliceTests(AirlockRun run) : IClassFixture<AirlockRun>
{
    // In the ship's axes, a person's center stands 2.6 m below the ship's center on the cabin floor, and 2.4 m below it on
    // a sill. The chamber spans x from -9.5 m to -6.5 m, and the hull's outer face is at x = -10 m. Each door's center is
    // 2.25 m below the ship's center when it is shut, and 2.2 m higher when it is open.
    private const double Standing = -2.6,
        OnTheSill = -2.4,
        DoorShut = -2.25,
        DoorRise = 2.2;

    private StateDump Dump(string name) => run.Result.Dump(name);

    private Double3 PersonAt(string dump) => Dump(dump).Entity("person").Pose.Position;

    private Vector3 VelocityAt(string dump) => Dump(dump).Entity("person").Velocity.ToVector3();

    /// <summary>How far <paramref name="door"/> is open in <paramref name="dump"/>, from 0 (shut) to 1 (open).</summary>
    private double Open(string dump, string door) => (Dump(dump).Entity(door).Pose.Position.Y - DoorShut) / DoorRise;

    private static void ExpectInTheChamber(Double3 person)
    {
        // The capsule's radius is 0.3 m.
        person.X.Should().BeInRange(-9.2, -6.8);
        person.Y.Should().BeApproximately(Standing, 0.005);
        person.Z.Should().BeApproximately(10, 0.01);
    }

    [Fact]
    public void TheAirlockStartsWithItsInnerDoorOpenAndItsHatchShut()
    {
        Open("facing-airlock", "airlock-inner").Should().BeApproximately(1, 1e-4);
        Open("facing-airlock", "airlock-outer").Should().BeApproximately(0, 1e-4);
    }

    [Fact]
    public void ThePersonWalksThroughTheInnerDoorIntoTheChamber() => ExpectInTheChamber(PersonAt("in-chamber"));

    [Fact]
    public void PressingEInTheChamberShutsTheInnerDoorAndOpensTheHatch()
    {
        Open("cycled", "airlock-inner").Should().BeApproximately(0, 1e-4);
        Open("cycled", "airlock-outer").Should().BeApproximately(1, 1e-4);
    }

    [Fact]
    public void OutsideTheHullThePersonIsWeightlessAndDriftsAwayFromTheShip()
    {
        Double3 outside = PersonAt("outside");
        Vector3 drift = VelocityAt("outside");

        outside.X.Should().BeLessThan(-10.3, "the whole capsule is past the hull's outer face");
        // The person stood on the hatch's sill when it became weightless, and nothing pulls it down out there. The gravity
        // ends at the sill's inner edge, where the person is still 2.4 mm above the sill after its step up. So its rigid form
        // (ticket ter-1w06) slides 3 mm over the sill's rounded inner edge at 3 m/s in its first step, and Jolt's contact
        // there pushes it up by 34 mm/s. The person's back jet pushes one tick after the person's own tick, so the person
        // reaches the edge one tick of thrust slower than a person that pushes its own body, and the edge pushes it up
        // harder. One tick of C, eight ticks after W's release, takes 25 mm/s off that, and it keeps the rest, 9 mm/s.
        outside.Y.Should().BeApproximately(OnTheSill, 0.02);
        outside.Z.Should().BeApproximately(10, 0.01);
        drift.X.Should().BeLessThan(-2.9f, "it walked out at 3 m/s and thrust on for a moment");
        drift
            .Y.Should()
            .BeInRange(
                0,
                0.01f,
                "a standing person has no velocity into the floor, and the sill's edge pushed it up a little"
            );
        drift.Z.Should().BeApproximately(0, 1e-4f);
    }

    [Fact]
    public void WithNoKeyHeldThePersonDriftsOnAtTheSameVelocity()
    {
        Vector3 drift = VelocityAt("outside");

        // The two dumps are 60 ticks, one second, apart.
        Vector3.Distance(VelocityAt("drifting"), drift).Should().BeLessThan(1e-4f);
        Double3.Distance(PersonAt("drifting"), PersonAt("outside") + drift).Should().BeLessThan(0.01);
    }

    [Fact]
    public void ThrustTowardTheShipTurnsTheDriftAroundAndBringsThePersonBackOntoTheChamberFloor()
    {
        // A key acts from the fourth tick after its post: the post joins the routing at the end of the next tick, the person
        // handles it in the tick after that and sends its force to its back jet, the jet handles the force in the third
        // tick, and physics moves the person in the step of the fourth tick. W is held for 240 ticks, as before the back jet,
        // and the script runs one more tick before the dump. So 238 of the 241 ticks between W's down post and the dump
        // thrust at 1.5 m/s², and they take 238 · 1.5 m/s² / 60 = 5.95 m/s off the drift away from the ship. One tick of
        // thrust adds 0.025 m/s, so the margin counts the ticks exactly.
        (VelocityAt("turned-back").X - VelocityAt("drifting").X)
            .Should()
            .BeApproximately(238 * 1.5f / 60, 1e-3f);
        ExpectInTheChamber(PersonAt("returned"));
        new Vector2(VelocityAt("returned").X, VelocityAt("returned").Z)
            .Length()
            .Should()
            .BeLessThan(1e-3f, "the person landed and stands still");
    }

    /// <summary>
    /// The person's thrust lasts exactly as long as W is held: the press and the release each act from the fourth tick
    /// after their posts, so the 240 ticks of W's hold give 240 ticks of thrust, 6 m/s at 1.5 m/s². The dump
    /// <c>thrust-over</c> comes after the release has acted, and before the person reaches the ship.
    /// </summary>
    [Fact]
    public void TheThrustTowardTheShipLastsAsLongAsWIsHeld() =>
        (VelocityAt("thrust-over").X - VelocityAt("drifting").X).Should().BeApproximately(240 * 1.5f / 60, 1e-3f);

    [Fact]
    public void PressingEAgainShutsTheHatchAndOpensTheInnerDoorAndThePersonWalksBackIntoTheCabin()
    {
        Open("recycled", "airlock-inner").Should().BeApproximately(1, 1e-4);
        Open("recycled", "airlock-outer").Should().BeApproximately(0, 1e-4);
        Double3 home = PersonAt("home");
        home.X.Should().BeGreaterThan(-6, "the person is out of the chamber, in the cabin");
        home.Y.Should().BeApproximately(Standing, 0.005);
    }

    [Fact]
    public void ThePersonStaysInTheShipsFrameAndTheRunReportsNoError()
    {
        foreach (
            string name in new[] { "standing", "in-chamber", "outside", "drifting", "turned-back", "returned", "home" }
        )
            Dump(name)
                .Entity("person")
                .Pose.Frame.Should()
                .Be(
                    "ship",
                    $"the person has not left the ship's frame in {name}, so its center is less than 2 m outside the ship's bubble, an ellipsoid with radii of about 20.8, 10.4 and 55.4 m"
                );
        Dump("home").Errors.Should().BeEmpty();
        Dump("home").Camera.Should().Be("person");
        run.ValidationMessages.Should().BeEmpty();
    }

    // The hatch's door is a warm paint. Earth's blue light, which floods the cabin, comes through the open inner door
    // and is most of the light on the door: the path trace of #208 gives it E/π = (0.040, 0.067, 0.19), against 0.0009
    // from the chamber's dim ceiling lamp. Under blue light only a warm paint shows more red and green than blue. The
    // floor of 3 levels of red is the path trace's red in the dimmest view, the hatch through the inner doorway, and it
    // tells the door from black space.
    //
    // Changed on purpose by the cut's warm-up and the still rule of the probes (issue #234): the stills now capture the
    // settled bounce light, where they captured the first mottled frame of a cold cache. At the settled exposures the
    // trace shows the shut hatch (52, 47, 32) and the hatch through the inner doorway (3, 3, 1), not the bright orange
    // that the old bound of red over 32 and 1.25 times green wanted. The probes show (20, 15, 7) and (6, 5, 2): they
    // carry less of the light through the doorway onto the shut hatch than the trace does.
    private static void ExpectOrange((int R, int G, int B) color, string what) =>
        (color.R >= 3 && color.R > color.B && color.G > color.B)
            .Should()
            .BeTrue($"{what} is the warm paint of a door in Earth's blue light, not {color}");

    // From the cabin, the hatch's door also reflects the cabin behind the eye. Its gloss (roughness 0.38, F0 0.04) has
    // a lobe about as wide as the inner doorway, so the lobe sees the bright, Earth-lit cabin through it. Since rough
    // reflections take their light from the probes at their own place (#253), that reflection adds (+0.8, +1.5, +5.3)
    // levels at the doorway's middle, in the ratio of Earth's light, and the door shows (7, 7, 8) where it showed about
    // (7, 6, 3). A GGX estimate gives a reflection whose blue exceeds the paint's red there, so the door no longer
    // shows more red than blue. The trace of #208 above gives the diffuse light alone. The paint still shows: red of at
    // least 3 levels tells the door from black space, red of at least half the blue tells it from a pure reflection of
    // Earth's light (red a fifth of blue), and a sum under 60 tells it from sunlit Earth through an open hatch (issue
    // #139).
    [Fact]
    public void FromTheCabinThePersonSeesTheShutHatchThroughTheOpenInnerDoor()
    {
        // The image's center row passes through the inner doorway and ends on the hatch's door.
        (int R, int G, int B) color = run.Capture("inner-door").Average(640, 385);
        (color.R >= 3 && 2 * color.R >= color.B && color.R + color.G + color.B < 60)
            .Should()
            .BeTrue(
                $"the middle of the inner doorway is the dim paint of the hatch's door, not black space or Earth: {color}"
            );
    }

    [Fact]
    public void TheShutHatchIsADoorAndTheOpenHatchShowsSpaceAboveEarth()
    {
        ExpectOrange(run.Capture("hatch-shut").Average(640, 400), "the shut hatch");
        Png open = run.Capture("hatch-open");
        (int r, int g, int b) space = open.Average(640, 300),
            earth = open.Average(640, 680);
        (space.r + space.g + space.b)
            .Should()
            .BeLessThan(60, $"black space with a few stars shows through the hatch, not {space}");
        // The exposure follows the dim chamber, whose shut inner door keeps the bright cabin lamps out, so sunlit Earth
        // shows white, not blue, low in the hatch.
        (earth.r + earth.g + earth.b)
            .Should()
            .BeGreaterThan(700, $"sunlit Earth shows white low in the hatch beside the dim chamber, not {earth}");
    }

    [Fact]
    public void FromOutsideEarthShowsBelowTheHullAndTheOpenHatchShowsTheChamberFloorDarkerThanTheHull()
    {
        // The person looks back at the hull's port face. The sun stands straight above the ship, so it does not light that
        // face, which looks sideways, but Earth below does. Earth fills the bottom of the image, below the hull. Through
        // the open hatch the person sees the chamber's floor. The lamps cast shadows, so the chamber's walls and its shut
        // inner door keep the bright cabin lamps out, and at the exposure that sunlit Earth sets, the dim 1 W chamber lamp
        // is far weaker than the blue environment light on the floor. Each probe sits well inside its region: the hull
        // ends at row 596, above Earth, and the chamber floor spans rows 479 to 512 and columns 584 to 695.
        //
        // Changed on purpose by the move to SI units (https://github.com/alexispurslane/tertius/wiki/local-light-shadows, Part 5): at the exposure that
        // Earth sets the chamber floor shows far darker than the Earth-lit port face. Before, the lamps sent 10 times the
        // sunlight, cast no shadows, lit the floor through the chamber's walls, and the floor showed brighter than the face.
        // The floor is dark but not black, about (1, 2, 5): black space would show there if the hatch showed no floor.
        Png hull = run.Capture("hull");
        (int r, int g, int b) earth = hull.Average(640, 690),
            floor = hull.Average(640, 495),
            side = hull.Average(640, 200);
        (earth.b > earth.r + 60).Should().BeTrue($"Earth's blue shows below the hull, not {earth}");
        (floor.r + floor.g + floor.b)
            .Should()
            .BeLessThan(
                (side.r + side.g + side.b) / 4,
                $"the chamber floor {floor} is darker than the Earth-lit port face {side}"
            );
        (floor.r + floor.g + floor.b >= 6 && floor.b > floor.r)
            .Should()
            .BeTrue(
                $"the chamber floor shows in the faint blue of the environment map's light, not black, not {floor}"
            );
    }
}
