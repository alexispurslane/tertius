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
        IReadOnlyList<(int Seed, int Value)> readings = NoisePhases.Read(measure: seed => seed, setting: "211");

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

    // Main reads 1 to 5 over the five seeds: worst 5, best 1, population standard deviation √2.
    private static readonly float[] MainOneToFive = [1, 2, 3, 4, 5];

    [Fact]
    public void ABoundFromMainKeepsTheLockedValueWhereMainsWorstPlusOneDeviationLiesUnderIt()
    {
        float bound = NoisePhases.BoundFromMain(locked: 7, mainAtSeeds: MainOneToFive);

        bound.Should().Be(7, "main's worst plus one deviation, 6.41, passes the locked 7");
    }

    [Fact]
    public void ABoundFromMainMovesToMainsWorstPlusOneDeviationWhereThatPassesTheLockedValue()
    {
        float bound = NoisePhases.BoundFromMain(locked: 6, mainAtSeeds: MainOneToFive);

        bound
            .Should()
            .BeApproximately(5 + MathF.Sqrt(2), 1e-5f, "main's worst seed reads 5, one deviation further 6.41");
    }

    [Fact]
    public void ALowerBoundFromMainKeepsTheLockedValueWhereMainsBestLessOneDeviationLiesOverIt()
    {
        float bound = NoisePhases.LowerBoundFromMain(locked: -1, mainAtSeeds: MainOneToFive);

        bound.Should().Be(-1, "main's best less one deviation, −0.41, lies over the locked −1");
    }

    [Fact]
    public void ALowerBoundFromMainMovesToMainsBestLessOneDeviationWhereThatLiesUnderTheLockedValue()
    {
        float bound = NoisePhases.LowerBoundFromMain(locked: 0, mainAtSeeds: MainOneToFive);

        bound.Should().BeApproximately(1 - MathF.Sqrt(2), 1e-5f, "main's best seed reads 1, one deviation lower −0.41");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(6)]
    public void ABoundFromMainNeedsMainsValueAtEachOfTheFiveSeeds(int count)
    {
        float[] main = [.. Enumerable.Repeat(0.02f, count)];

        Action upper = () => NoisePhases.BoundFromMain(locked: 0.03f, mainAtSeeds: main);
        Action lower = () => NoisePhases.LowerBoundFromMain(locked: 0.01f, mainAtSeeds: main);

        Action mean = () => NoisePhases.MeanBoundFromMain(mainAtSeeds: main);

        upper.Should().Throw<ArgumentException>("a bound from fewer seeds reads fewer windows of draws");
        lower.Should().Throw<ArgumentException>("a bound from fewer seeds reads fewer windows of draws");
        mean.Should().Throw<ArgumentException>("a bound from fewer seeds reads fewer windows of draws");
    }

    [Fact]
    public void AMeanBoundFromMainLiesOneStandardErrorAboveMainsMean()
    {
        float bound = NoisePhases.MeanBoundFromMain(mainAtSeeds: MainOneToFive);

        bound
            .Should()
            .BeApproximately(
                3 + MathF.Sqrt(2) / MathF.Sqrt(5),
                1e-5f,
                "main's mean reads 3, and the scatter of a mean of five seeds is one deviation over √5"
            );
    }

    [Fact]
    public void AMeanGateMeasuresAllFiveSeedsInOrderAndGivesTheirMean()
    {
        List<int> ran = [];

        (IReadOnlyList<(int Seed, float Value)> Readings, float Mean) gate = NoisePhases.ReadMean(seed =>
        {
            ran.Add(seed);
            return seed;
        });

        ran.Should().Equal([0, 37, 101, 211, 503], "a mean over the five seeds needs every one in each run");
        gate.Readings.Should()
            .Equal([
                (Seed: 0, Value: 0f),
                (Seed: 37, Value: 37f),
                (Seed: 101, Value: 101f),
                (Seed: 211, Value: 211f),
                (Seed: 503, Value: 503f),
            ]);
        gate.Mean.Should().BeApproximately(170.4f, 1e-4f);
    }
}
