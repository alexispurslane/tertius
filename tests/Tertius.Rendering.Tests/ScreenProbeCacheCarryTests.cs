using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The carry of the probes' cache across a change of coordinates (issue #237): the fixed point that names the cache's
/// cells keeps its place in the world while the eye moves, so the cells keep their names.
/// </summary>
public sealed class ScreenProbeCacheCarryTests
{
    /// <summary>
    /// The old home places the world 1,000 m lower than the new home does, as a hand-off from the surface into a frame
    /// whose origin lies 1,000 m above the surface's would. The eye walks 0.3 m along x and 0.1 m along z in the draw of
    /// the change, and the fixed point stands 0.4 m from the last eye.
    /// </summary>
    [Fact]
    public void TheCarriedFixedPointNamesTheSamePlaceInTheWorldWhileTheEyeMoves()
    {
        Double3 oldFromWorld = new(0, 1000, 0);
        Double3 newFromWorld = new(5, -2, 7);
        Double3 lastEyeInWorld = new(10, 3, -4);
        Double3 eyeInWorld = lastEyeInWorld + new Double3(0.3, 0, 0.1);
        Double3 pointInWorld = lastEyeInWorld + new Double3(-0.4, 0.2, 0.1);

        Double3 carried = ScreenProbePass.CarriedCacheOrigin(
            origin: pointInWorld + oldFromWorld,
            lastEye: lastEyeInWorld + oldFromWorld,
            eye: eyeInWorld + newFromWorld,
            lastEyeFromEye: (lastEyeInWorld - eyeInWorld).ToVector3(),
            turn: Quaternion.Identity
        );

        Double3 expected = pointInWorld + newFromWorld;
        Math.Abs(carried.X - expected.X).Should().BeLessThan(1e-6);
        Math.Abs(carried.Y - expected.Y).Should().BeLessThan(1e-6);
        Math.Abs(carried.Z - expected.Z).Should().BeLessThan(1e-6);
    }

    /// <summary>
    /// The hand-off of <see cref="TheCarriedFixedPointNamesTheSamePlaceInTheWorldWhileTheEyeMoves"/> into a frame whose
    /// axes are turned a quarter about y and then 30° about x in the old frame's (#241). The fixed point names the same
    /// place in the world, and the cache's axes the same directions: a direction in the world has the same coordinates in
    /// the cache's axes before and after the carry.
    /// </summary>
    [Fact]
    public void TheCarriedFixedPointAndAxesNameTheSamePlaceAndDirectionsInTheWorldAcrossATurnOfTheAxes()
    {
        Quaternion turn =
            Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 6)
            * Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);
        var exact = DQuaternion.FromQuaternion(turn);
        Double3 newFromWorld = new(5, -2, 7);
        Double3 lastEyeInWorld = new(10, 3, -4);
        Double3 eyeInWorld = lastEyeInWorld + new Double3(0.3, 0, 0.1);
        Double3 pointInWorld = lastEyeInWorld + new Double3(-0.4, 0.2, 0.1);
        // The old coordinates are the world's; the new ones turn them and then move their origin.
        Double3 InNew(Double3 world) => exact.Rotate(world) + newFromWorld;

        Double3 carried = ScreenProbePass.CarriedCacheOrigin(
            origin: pointInWorld,
            lastEye: lastEyeInWorld,
            eye: InNew(eyeInWorld),
            lastEyeFromEye: exact.Rotate(lastEyeInWorld - eyeInWorld).ToVector3(),
            turn: turn
        );
        var axes = DQuaternion.FromAxisAngle(new Double3(0, 0, 1), 0.3);
        DQuaternion carriedAxes = ScreenProbePass.CarriedCacheAxes(axes: axes, turn: turn);

        (carried - InNew(pointInWorld)).Length.Should().BeLessThan(1e-5, $"the fixed point is {carried}");
        Double3 direction = new Double3(0.2, -0.5, 0.8).Normalized();
        (carriedAxes.Rotate(exact.Rotate(direction)) - axes.Rotate(direction))
            .Length.Should()
            .BeLessThan(1e-6, "a direction in the world keeps its coordinates in the cache's axes");
    }
}
