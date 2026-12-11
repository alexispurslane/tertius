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
            lastEyeFromEye: (lastEyeInWorld - eyeInWorld).ToVector3()
        );

        Double3 expected = pointInWorld + newFromWorld;
        Math.Abs(carried.X - expected.X).Should().BeLessThan(1e-6);
        Math.Abs(carried.Y - expected.Y).Should().BeLessThan(1e-6);
        Math.Abs(carried.Z - expected.Z).Should().BeLessThan(1e-6);
    }
}
