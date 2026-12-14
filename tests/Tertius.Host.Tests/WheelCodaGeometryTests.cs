using Tertius.Demo;
using DemoStation = Tertius.Demo.DemoScenes.DemoStation;
using StationExit = Tertius.Demo.DemoScenes.StationExit;
using WheelCoda = Tertius.Demo.DemoScenes.WheelCoda;

namespace Tertius.Host.Tests;

/// <summary>
/// The places of the coda on the wheel's floor (https://github.com/alexispurslane/tertius/wiki/blue-danube-demo, "The coda"), from the scene's constants,
/// with no World: the stack, the stand, the lane of the throws, the marks and the cameras.
/// </summary>
public sealed class WheelCodaGeometryTests
{
    private const double VerticalFov = Math.PI / 3;
    private static WheelFloor Floor => DemoStation.Layout.WheelFloor;

    /// <summary>The predicted landing of throw <paramref name="index"/> of the design: where the straight line of its release lands it.</summary>
    private static ThrowLanding Landing(int index) =>
        WheelCoda.DesignRelease(index, WheelCoda.PersonBody).Landing(DemoStation.Layout.Rate, Floor, WheelCoda.BoxHalf);

    [Fact]
    public void TheStackStandsOnTheFloorWithItsMiddleInThePersonsWayAndItsSidesClearOfIt()
    {
        (string Id, DPose Pose)[] stack = [.. WheelCoda.Stack()];
        stack.Should().HaveCount(6);
        stack
            .Take(3)
            .Should()
            .OnlyContain(
                box => Math.Abs(Floor.Height(box.Pose.Position) - WheelCoda.BoxHalf) < 1e-9,
                "the lowest row rests on the floor"
            );
        Waypoint[] shove = WheelCoda.Shove(default);
        double Across(Double3 place) => Floor.Spinward(shove[^1].Position, place);
        Math.Abs(Across(stack[1].Pose.Position)).Should().BeLessThan(1e-9, "the person walks into the middle box");
        foreach (int side in new[] { 0, 2 })
            Math.Abs(Across(stack[side].Pose.Position))
                .Should()
                .BeGreaterThan(
                    WheelCoda.BoxHalf + StationExit.PersonRadius,
                    "the side boxes stand clear of the person's way"
                );
        shove[^1]
            .Position.Y.Should()
            .BeGreaterThan(WheelCoda.StackY + WheelCoda.BoxHalf, "the walk goes through the stack");
    }

    /// <summary>
    /// The coda lies spinward of the lift's foot, clear of it: every box and both throws' lane lie more than 7 m spinward of
    /// the lift's floor. Each throw starts and lands inside the lit stretch of the floor round the wheel's lamps at z = 9
    /// and 21 m, z from 3 to 27 m, and passes below the ceiling, 20 m above the floor.
    /// </summary>
    [Fact]
    public void TheDesignsThrowsRunInTheLaneSpinwardOfTheLiftUnderTheCeilingInTheLight()
    {
        float liftEdge = DemoStation.Layout.LiftFootprint.Max.Z;
        IEnumerable<Double3> boxes = WheelCoda
            .Stack()
            .Select(box => box.Pose.Position)
            .Concat(Enumerable.Range(0, BoxPlayState.Throws).Select(i => WheelCoda.ThrowBoxPose(i).Position));
        boxes.Should().OnlyContain(box => box.Z - WheelCoda.BoxHalf * Math.Sqrt(2) > liftEdge + 7);
        (WheelCoda.Stand.Z - liftEdge).Should().BeGreaterThan(7, "the stand lies spinward of the lift");
        for (int i = 0; i < BoxPlayState.Throws; i++)
        {
            ThrowRelease release = WheelCoda.DesignRelease(i, WheelCoda.PersonBody);
            ThrowLanding landing = Landing(i);
            double apex = Enumerable
                .Range(0, (int)(landing.Time * 1000))
                .Max(ms => Floor.Height(release.PlaceAt(ms / 1000.0, DemoStation.Layout.Rate)));
            apex.Should()
                .BeLessThan(
                    DemoStation.Layout.CeilingHeight - 0.5 - WheelCoda.BoxHalf * Math.Sqrt(3),
                    $"throw {i} passes below the ceiling"
                );
            landing.Place.Z.Should().BeInRange(3, 27);
            release.Place.Z.Should().BeInRange(3, 27);
        }
    }

    /// <summary>The boxes to throw rest in front of the stand, clear of the person's capsule and within its reach, and clear of the lane.</summary>
    [Fact]
    public void TheBoxesToThrowRestInFrontOfTheStandWithinReach()
    {
        for (int i = 0; i < BoxPlayState.Throws; i++)
        {
            Double3 box = WheelCoda.ThrowBoxPose(i).Position;
            double apart = Math.Sqrt(
                Math.Pow(Floor.Spinward(WheelCoda.Stand, box), 2) + Math.Pow(box.Y - WheelCoda.Stand.Y, 2)
            );
            apart.Should().BeInRange(StationExit.PersonRadius + WheelCoda.BoxHalf * Math.Sqrt(2) + 0.1, 1.2);
            Floor.Height(box).Should().BeApproximately(WheelCoda.BoxHalf, 1e-9);
        }
    }

    /// <summary>
    /// The person faces -Y on the floor, as the exit leaves it, so a box at the side of the person's way to the stand does
    /// not lie on that way: the walk to the stand ends at the stand, and both boxes lie beyond it.
    /// </summary>
    [Fact]
    public void TheWalkToTheStandEndsBeforeTheBoxesToThrow()
    {
        Waypoint[] toStand = WheelCoda.ToStand(default);
        toStand[^1].Position.Should().Be(WheelCoda.Stand);
        for (int i = 0; i < BoxPlayState.Throws; i++)
            WheelCoda
                .ThrowBoxPose(i)
                .Position.Y.Should()
                .BeLessThan(WheelCoda.Stand.Y - StationExit.PersonRadius - WheelCoda.BoxHalf);
    }

    /// <summary>
    /// The walk to the stand goes round the stack's floor row, not back through it, so it pushes no fallen box ahead of it
    /// into the lane (issue #139). From the shove's end, wherever the walk passes the row, within the person's radius and
    /// half a box of the row's line, the person's center lies farther along the floor from the row's middle than the side
    /// boxes' outer faces and the person's radius.
    /// </summary>
    [Fact]
    public void TheWalkToTheStandGoesRoundTheStacksFloorRow()
    {
        (string Id, DPose Pose)[] stack = [.. WheelCoda.Stack()];
        Double3 middle = stack[1].Pose.Position;
        double clear = Floor.Spinward(middle, stack[2].Pose.Position) + WheelCoda.BoxHalf + StationExit.PersonRadius;
        Double3[] way =
        [
            WheelCoda.Shove(default)[^1].Position,
            .. WheelCoda.ToStand(default).Select(waypoint => waypoint.Position),
        ];
        for (int leg = 1; leg < way.Length; leg++)
            for (int step = 0; step <= 1000; step++)
            {
                Double3 place = Double3.Lerp(way[leg - 1], way[leg], step / 1000.0);
                if (Math.Abs(place.Y - WheelCoda.StackY) < WheelCoda.BoxHalf + StationExit.PersonRadius)
                    Math.Abs(Floor.Spinward(middle, place))
                        .Should()
                        .BeGreaterThan(clear, $"leg {leg} of the walk to the stand passes beside the stack at {place}");
            }
    }

    /// <summary>Each mark lies on the floor where a flat field of ω² R lands the design's throw.</summary>
    [Fact]
    public void EachMarkLiesOnTheFloorWhereAFlatFieldLandsTheDesignsThrow()
    {
        for (int i = 0; i < BoxPlayState.Throws; i++)
        {
            ThrowRelease release = WheelCoda.DesignRelease(i, WheelCoda.PersonBody);
            Double3 mark = WheelCoda.FlatMark(i, WheelCoda.PersonBody);
            Floor.Height(mark).Should().BeApproximately(0, 1e-9);
            Floor
                .Spinward(release.Place, mark)
                .Should()
                .BeApproximately(
                    release
                        .FlatLanding(
                            DemoStation.Layout.Rate * DemoStation.Layout.Rate * Floor.Radius,
                            Floor,
                            WheelCoda.BoxHalf
                        )
                        .Spinward,
                    1e-9
                );
            mark.Y.Should().Be(WheelCoda.LaneY);
        }
    }

    /// <summary>
    /// The cameras see their places, with a tenth of the half picture to spare: <c>stack-camera</c> the stack and the
    /// person's way into it, and each throw's camera the person at the stand, the throw's release, its predicted landing
    /// and its mark.
    /// </summary>
    [Fact]
    public void TheCamerasSeeTheirPlaces()
    {
        static void Sees(DPose view, Double3 point, string what)
        {
            Double3 at = Picture.Project(view, point, VerticalFov);
            (at.Z > 0.5 && Math.Abs(at.X) <= 0.9 && Math.Abs(at.Y) <= 0.9)
                .Should()
                .BeTrue($"the camera sees {what} at {at}");
        }

        foreach ((string id, DPose pose) in WheelCoda.Stack())
            Sees(WheelCoda.StackCamera, pose.Position, id);
        foreach (Waypoint waypoint in WheelCoda.Shove(default))
            Sees(WheelCoda.StackCamera, waypoint.Position, "the walk into the stack");
        DPose[] throws = [WheelCoda.SpinwardCamera, WheelCoda.AntispinwardCamera];
        for (int i = 0; i < BoxPlayState.Throws; i++)
        {
            Sees(throws[i], WheelCoda.Stand, "the person at the stand");
            Sees(throws[i], WheelCoda.Stand + WheelFloor.UpAt(WheelCoda.Stand) * 0.9, "the person's head at the stand");
            Sees(throws[i], WheelCoda.DesignRelease(i, WheelCoda.PersonBody).Place, $"the release of throw {i}");
            Sees(throws[i], Landing(i).Place, $"the landing of throw {i}");
            Sees(throws[i], WheelCoda.FlatMark(i, WheelCoda.PersonBody), $"the mark of throw {i}");
        }
    }
}
