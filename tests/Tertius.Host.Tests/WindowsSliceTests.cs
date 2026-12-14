using Tertius.Host.Scripting;

namespace Tertius.Host.Tests;

/// <summary>
/// The ship's windows in the vertical slice (ticket ter-ka2o): one headless run of the checked-in script
/// scripts/windows.json, at the orbit scene's start. The person walks 2 m aft and then to starboard, into the window 12 m
/// aft of the ship's center, where the glass stops it. It turns to the window, looks 25 degrees down, and sees Earth
/// through the pane, 0.55 m from its eye. The script destroys that pane and captures the same view through the bare hole,
/// so that the test can tell what the pane adds. Then the person walks into the airlock's chamber, cycles the airlock,
/// walks out through the hatch and drifts away from the hull. It turns round toward the port window 4 m forward of the
/// hatch and sees the cabin through its pane. A pane a few meters from the eye with Earth behind it crosses every depth
/// range of the renderer. Every test of the class reads that one run. The scene is in SI units: the cabin's lamps send
/// less than a thousandth of the light that sunlit Earth sends, so wherever Earth is in view or lights the hull, the lamp
/// light falls below the exposure that Earth sets.
/// </summary>
public sealed class WindowsRun() : CheckedInRun("windows");

public sealed class WindowsSliceTests(WindowsRun run) : IClassFixture<WindowsRun>
{
    private StateDump Dump(string name) => run.Result.Dump(name);

    [Fact]
    public void ThePersonWalksToAStarboardWindowAndStandsAgainstTheWallBelowIt()
    {
        FramePose atWindow = Dump("at-window").Entity("person").Pose;

        // 200 ticks at 3 m/s would take the person 10 m, past the starboard wall's inner face at x = 9.5 m. The capsule's
        // radius is 0.3 m. The window 12 m aft spans z from 11 m to 13 m, around the person, and starts 1.05 m above the
        // floor, so the wall below it stops the person. ShipWindowTests checks that the glass stops what fits through.
        atWindow.Frame.Should().Be("ship");
        atWindow.Position.X.Should().BeInRange(9.15, 9.2);
        atWindow.Position.Y.Should().BeApproximately(-2.6, 0.005);
        atWindow.Position.Z.Should().BeApproximately(12, 0.01);
    }

    [Fact]
    public void FromInsideThePersonSeesEarthThroughThePaneTintedByIt()
    {
        // The person looks out along the ship's +X and 25 degrees down from 0.3 m inside the wall, so the window fills the
        // top of the image and Earth its middle: its horizon is 19.8 degrees below level. The pane lets most of Earth's
        // light through. The cabin light that it reflects and scatters, lamp light and Earth's light that the cabin
        // sends back, is far dimmer than Earth, so it adds little, and the pane mostly filters: through it Earth is darker than through the bare hole, at the same pixel,
        // 3 ticks later, and the blue tint keeps the most of Earth's blue. Both captures settle at about the same
        // exposure, which Earth sets.
        Dump("pane-gone")
            .Entities.Should()
            .NotContain(
                entity => entity.Id == "pane-starboard-7",
                "the script destroyed the pane before the second capture"
            );
        (int r, int g, int b) earth = run.Capture("earth-through-pane").Average(640, 400);
        (int r, int g, int b) bare = run.Capture("earth-through-hole").Average(640, 400);

        (bare.b > bare.r + 60).Should().BeTrue($"Earth's blue shows through the bare hole, not {bare}");
        (earth.b > earth.r + 60).Should().BeTrue($"Earth's blue shows through the pane, not {earth}");
        (earth.r < bare.r && earth.g < bare.g && earth.b < bare.b)
            .Should()
            .BeTrue($"the pane darkens Earth from {bare} to {earth}");
        ((float)earth.b / bare.b)
            .Should()
            .BeGreaterThan(
                (float)earth.r / bare.r,
                $"the pane's blue tint keeps Earth's blue best, from {bare} to {earth}"
            );
    }

    [Fact]
    public void AgainstBlackSpaceThePaneShowsNoMoreLightThanTheEarthLitWallBelowIt()
    {
        // Above Earth's horizon, the bare hole shows black space. The pane there shows only the light of its own place,
        // which it reflects and scatters at its low opacity: the cabin's light, mostly Earth's light that the cabin sends
        // back (#261). The wall below the window faces the cabin as the pane does, and takes the same light, so the pane
        // shows no more than the wall. Both are far darker than Earth. (Before #261 the pane reflected the environment map
        // at the eye, which held no light of Earth's in the cabin, so the pane showed black.)
        (int r, int g, int b) glass = run.Capture("earth-through-pane").Average(640, 200);
        (int r, int g, int b) space = run.Capture("earth-through-hole").Average(640, 200);
        (int r, int g, int b) wall = run.Capture("earth-through-pane").Average(640, 600);
        (int r, int g, int b) earth = run.Capture("earth-through-pane").Average(640, 400);

        (space.r + space.g + space.b).Should().BeLessThan(10, $"black space shows through the bare hole, not {space}");
        (glass.r + glass.g + glass.b)
            .Should()
            .BeLessThanOrEqualTo(
                wall.r + wall.g + wall.b,
                $"the pane takes the light of its own place, as the wall {wall} below it does, not {glass}"
            );
        glass.b.Should().BeLessThan(earth.b / 2, $"the pane {glass} is far darker than Earth {earth} through it");
    }

    [Fact]
    public void FromOutsideTheEarthLitPortFaceOutshinesTheCabinFloorThatShowsThroughAPortPaneInEarthsBlue()
    {
        // The person drifts 5.4 m outside the port wall, a little above the hatch, and looks back at the window 4 m forward
        // of the hatch, 33 degrees to the left of the hatch and 5 degrees down. The sun stands straight above the ship, so
        // it does not light the port face, but Earth below does, in its blue. Through the pane the person sees across the
        // cabin. The window spans rows 296 to 410 and columns 537 to 686. The starboard wall shows above row 352, and the
        // floor below row 355.
        //
        // Changed on purpose by the move to SI units (https://github.com/alexispurslane/tertius/wiki/local-light-shadows, Part 5): the lamps send less than a
        // thousandth of the light of sunlit Earth, so at the exposure that the Earth-lit hull sets the cabin floor through the
        // pane shows far darker than the port face, as a window does by day. Before, the lamps sent 10 times the sunlight
        // and the cabin showed brighter than the dark port face. What shows of the floor is the environment map's light,
        // Earth's blue seen from the camera, far more than the lamps' light there. So a floor in that blue, not
        // black, shows that the pane lets the cabin through.
        //
        // Changed on purpose by ter-1b21 (the user's fork F6, 2026-10-20): a standing person walks in the plane of every
        // walkable face that Jolt reports, the faces of moving bodies included. While the inner door opens, the person
        // walks along its rounded lower edge, a face 49.2 degrees from up. So the person stops 0.29 m short in the
        // chamber, leaves the hatch at 2.97 m/s instead of 3.09 m/s, and drifts 0.55 m nearer the hull. From there the
        // window shows 25 to 30 columns further left and a little larger, and the probe of the wall moved from column 692,
        // now the dark hull beside the window, to column 676.
        //
        // Changed on purpose by ter-diu0: the person's thrust is a back jet, a part that pushes one tick after the
        // person's tick. The person leaves the ground for a moment on the opening door's edge, and that hop now loses one
        // tick of thrust, so the person stops in the chamber 12 mm further from the hatch. Its step up onto the sill then lifts it at
        // 2.3 m/s, its head scrapes the hatch's top, and it drifts out at 1.38 m/s, 0.19 m higher than before. The script
        // lets it drift 255 ticks instead of 120, to the same distance from the hull. From 0.19 m higher, the cabin shows
        // about 15 rows lower, so the probe of the floor moved from row 360, now at the edge of the floor, to row 368.
        Dump("outside")
            .Entity("person")
            .Pose.Position.X.Should()
            .BeLessThan(-15, "the person is outside the hull, 5.4 m from its port face");
        Png image = run.Capture("cabin-through-pane");
        (int r, int g, int b) hull = image.Average(640, 200),
            floor = image.Average(650, 368);

        (hull.b > hull.r + 60)
            .Should()
            .BeTrue($"Earth's blue light shows on the port face above the window, not {hull}");
        (floor.b > 40 && floor.b > floor.r + 30)
            .Should()
            .BeTrue($"the cabin floor shows through the pane in Earth's blue, not {floor}");
        (floor.r + floor.g + floor.b)
            .Should()
            .BeLessThan(
                (hull.r + hull.g + hull.b) / 2,
                $"the cabin floor {floor} shows darker through the pane than the Earth-lit port face {hull}"
            );
    }

    [Fact]
    public void TheRunReportsNoError()
    {
        Dump("outside").Errors.Should().BeEmpty();
        Dump("outside").Camera.Should().Be("person");
        run.ValidationMessages.Should().BeEmpty();
    }
}
