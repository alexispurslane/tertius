namespace Tertius.Rendering.Tests;

/// <summary>
/// The push constants of an accumulation (<see cref="AccumulatePushConstants"/>): the draw's noise index
/// (<see cref="FrameHistory.PendingFrame.NoiseIndex"/>) reaches the shaders as it is, the blue-noise frame of the fix's
/// stencils (t1-3er4).
/// </summary>
public sealed class AccumulatePushConstantsTests
{
    [Theory]
    [InlineData(0u)]
    [InlineData(37u)]
    [InlineData(int.MaxValue + 5u)]
    [InlineData(uint.MaxValue)]
    public void ThePushConstantsCarryTheNoiseIndex(uint noiseIndex)
    {
        var push = AccumulatePushConstants.Of(
            parameters: SignalParameters.Specular(0.4f),
            reset: noiseIndex == 0,
            noiseIndex: noiseIndex
        );

        push.NoiseIndex.Should().Be(noiseIndex);
    }
}
