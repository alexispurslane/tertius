namespace Tertius.Rendering.Tests;

/// <summary>
/// THE EASE OF A REDRAWN FACE (face_ease.glsl), the rule that the map's irradiance and the light volume's far lobes share.
/// The shaders count the draws in a uint, which wraps after 2^32 draws. A probe runs the rule on the GPU
/// (face_ease_probe.comp).
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class FaceEaseTests
{
    [Fact]
    public void AMoveTakesEqualStepsToItsTargetAlsoAcrossTheWrapOfTheDrawCounter()
    {
        using var bench = new CalibrationBench(validation: true);
        CalibrationProbe probe = bench.FaceEase([0, 1000, int.MaxValue - 2, uint.MaxValue - 2, uint.MaxValue]);

        bench.Run(probe);

        probe.Check().Should().BeNull();
        string.Join("\n", bench.Device.Log.Snapshot()).Should().BeEmpty();
    }
}
