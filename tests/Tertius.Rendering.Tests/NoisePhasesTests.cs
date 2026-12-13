namespace Tertius.Rendering.Tests;

/// <summary>
/// The cross-phase gate's rule (#314): which noise phases a run measures, and how a bound that compares with main comes
/// from main's values at all five phases, never from one.
/// </summary>
public sealed class NoisePhasesTests
{
    [Fact]
    public void ARunWithoutTheVariableMeasuresTheDefaultPhaseAlone()
    {
        List<int> ran = [];

        IReadOnlyList<(int Seed, int Value)> readings = NoisePhases.Read(
            measure: seed =>
            {
                ran.Add(seed);
                return seed * 2;
            },
            setting: null
        );

        ran.Should().Equal([0], "the suite's default phase is seed 0, the renderer's default");
        readings.Should().Equal([(Seed: 0, Value: 0)]);
    }

    [Fact]
    public void ARunOfAllPhasesMeasuresTheFiveFarApartSeedsInOrder()
    {
        List<int> ran = [];

        IReadOnlyList<(int Seed, int Value)> readings = NoisePhases.Read(
            measure: seed =>
            {
                ran.Add(seed);
                return seed + 1;
            },
            setting: "all"
        );

        ran.Should().Equal([0, 37, 101, 211, 503], "far-apart seeds read independent windows of draws");
        readings
            .Should()
            .Equal([
                (Seed: 0, Value: 1),
                (Seed: 37, Value: 38),
                (Seed: 101, Value: 102),
                (Seed: 211, Value: 212),
                (Seed: 503, Value: 504),
            ]);
    }

    [Fact]
    public void ARunOfOnePhaseMeasuresThatSeedAlone()
    {
        IReadOnlyList<(int Seed, int Value)> readings = NoisePhases.Read(
            measure: seed => seed,
            setting: "211"
        );

        readings.Should().Equal([(Seed: 211, Value: 211)]);
    }

    [Theory]
    [InlineData("4")]
    [InlineData("phase 2")]
    public void ARunOfAPhaseOutsideTheGatesFiveIsRefused(string setting)
    {
        Action read = () => NoisePhases.Read(measure: seed => seed, setting: setting);

        read.Should()
            .Throw<ArgumentException>("a phase outside the five would measure a window that main's values do not hold")
            .WithMessage("*0, 37, 101, 211, 503*");
    }

    [Fact]
    public void ABoundFromMainIsMainsWorstPhasePlusItsMargin()
    {
        float bound = NoisePhases.BoundFromMain(
            mainAtSeeds: [0.0200f, 0.0211f, 0.0213f, 0.0190f, 0.0205f],
            margin: 0.0005f
        );

        bound.Should().BeApproximately(0.0218f, 1e-7f, "main's worst phase reads 0.0213");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(6)]
    public void ABoundFromMainNeedsMainsValueAtEachOfTheFivePhases(int count)
    {
        float[] main = [.. Enumerable.Repeat(0.02f, count)];

        Action bound = () => NoisePhases.BoundFromMain(mainAtSeeds: main, margin: 0);

        bound.Should().Throw<ArgumentException>("a bound from fewer phases reads one window of draws");
    }
}
