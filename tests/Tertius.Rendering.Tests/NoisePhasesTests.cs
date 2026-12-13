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

        IReadOnlyList<PhaseReading<int>> readings = NoisePhases.Read(
            measure: preroll =>
            {
                ran.Add(preroll);
                return preroll * 2;
            },
            setting: null
        );

        ran.Should().Equal([0], "the suite's default phase renders no preroll");
        readings.Should().Equal([new PhaseReading<int>(Preroll: 0, Value: 0)]);
    }

    [Fact]
    public void ARunOfAllPhasesMeasuresTheFiveFarApartPrerollsInOrder()
    {
        List<int> ran = [];

        IReadOnlyList<PhaseReading<int>> readings = NoisePhases.Read(
            measure: preroll =>
            {
                ran.Add(preroll);
                return preroll + 1;
            },
            setting: "all"
        );

        ran.Should().Equal([0, 37, 101, 211, 503], "far-apart prerolls read independent windows of draws");
        readings
            .Should()
            .Equal(
                [
                    new PhaseReading<int>(Preroll: 0, Value: 1),
                    new PhaseReading<int>(Preroll: 37, Value: 38),
                    new PhaseReading<int>(Preroll: 101, Value: 102),
                    new PhaseReading<int>(Preroll: 211, Value: 212),
                    new PhaseReading<int>(Preroll: 503, Value: 504),
                ]
            );
    }

    [Fact]
    public void ARunOfOnePhaseMeasuresThatPrerollAlone()
    {
        IReadOnlyList<PhaseReading<int>> readings = NoisePhases.Read(measure: preroll => preroll, setting: "211");

        readings.Should().Equal([new PhaseReading<int>(Preroll: 211, Value: 211)]);
    }

    [Theory]
    [InlineData("4")]
    [InlineData("phase 2")]
    public void ARunOfAPhaseOutsideTheGatesFiveIsRefused(string setting)
    {
        Action read = () => NoisePhases.Read(measure: preroll => preroll, setting: setting);

        read.Should()
            .Throw<ArgumentException>("a phase outside the five would measure a window that main's values do not hold")
            .WithMessage("*0, 37, 101, 211, 503*");
    }

    [Fact]
    public void ABoundFromMainIsMainsWorstPhasePlusItsMargin()
    {
        float bound = NoisePhases.BoundFromMain(mainAtPrerolls: [0.0200f, 0.0211f, 0.0213f, 0.0190f, 0.0205f], margin: 0.0005f);

        bound.Should().BeApproximately(0.0218f, 1e-7f, "main's worst phase reads 0.0213");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(6)]
    public void ABoundFromMainNeedsMainsValueAtEachOfTheFivePhases(int count)
    {
        float[] main = [.. Enumerable.Repeat(0.02f, count)];

        Action bound = () => NoisePhases.BoundFromMain(mainAtPrerolls: main, margin: 0);

        bound.Should().Throw<ArgumentException>("a bound from fewer phases reads one window of draws");
    }
}
