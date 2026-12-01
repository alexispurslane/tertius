using AwesomeAssertions;

namespace Tertius.Simulation.Tests;

/// <summary>
/// The rule by which every memory of the render snapshot builder shifts (#107). A generation counts the ticks that had a
/// build. An item holds its value at the two latest generations that wrote it. A write at the generation of the latest
/// value is another build of the same tick, so nothing shifts. The older value is the previous value only when it is the
/// value of the generation before.
/// </summary>
public sealed class TickStampsTests
{
    [Fact]
    public void AnItemThatNoBuildWroteHasNoPreviousValue()
    {
        TickStamps stamps = default;

        stamps.HasPrevious(1).Should().BeFalse();
        stamps.Holds(0).Should().BeTrue("all zeros is a valid empty memory");
    }

    [Fact]
    public void TheFirstWriteShiftsAnEmptyMemoryAndGivesNoPreviousValue()
    {
        TickStamps stamps = default;

        bool shifted = stamps.Write(1);

        shifted.Should().BeTrue();
        stamps.HasPrevious(1).Should().BeFalse("the generation before the first is none");
        stamps.Should().Be(new TickStamps { Latest = 1, Older = 0 });
    }

    [Fact]
    public void AWriteAtTheNextGenerationShiftsAndTheOlderValueIsThePrevious()
    {
        var stamps = new TickStamps { Latest = 4, Older = 2 };

        bool shifted = stamps.Write(5);

        shifted.Should().BeTrue();
        stamps.Should().Be(new TickStamps { Latest = 5, Older = 4 });
        stamps.HasPrevious(5).Should().BeTrue();
    }

    [Fact]
    public void ASecondWriteAtTheSameGenerationShiftsNothingAndKeepsThePrevious()
    {
        var stamps = new TickStamps { Latest = 5, Older = 4 };

        bool shifted = stamps.Write(5);

        shifted.Should().BeFalse("a second build of a tick keeps the value of the tick before");
        stamps.Should().Be(new TickStamps { Latest = 5, Older = 4 });
        stamps.HasPrevious(5).Should().BeTrue();
    }

    [Fact]
    public void AWriteAfterAGenerationThatDidNotWriteTheItemHasNoPreviousValue()
    {
        var stamps = new TickStamps { Latest = 3, Older = 2 };

        bool shifted = stamps.Write(5);

        shifted.Should().BeTrue();
        stamps.Should().Be(new TickStamps { Latest = 5, Older = 3 });
        stamps.HasPrevious(5).Should().BeFalse("generation 4 did not write the item");
    }

    [Fact]
    public void ASecondWriteAtTheSameGenerationAfterAGapStillHasNoPreviousValue()
    {
        var stamps = new TickStamps { Latest = 5, Older = 3 };

        stamps.Write(5);

        stamps.HasPrevious(5).Should().BeFalse();
    }

    [Theory]
    [InlineData(5, 4, 5, true)]
    [InlineData(5, 0, 5, true)]
    [InlineData(5, 4, 4, false)]
    [InlineData(5, 5, 5, false)]
    [InlineData(4, 5, 5, false)]
    [InlineData(0, 2, 5, false)]
    [InlineData(5, -1, 5, false)]
    public void TheInvariantsHoldOnlyForAnOlderStampBelowTheLatestAndNoStampAboveTheGeneration(
        long latest,
        long older,
        long generation,
        bool holds
    )
    {
        var stamps = new TickStamps { Latest = latest, Older = older };

        stamps.Holds(generation).Should().Be(holds);
    }

#if TERTIUS_CONTRACTS
    [Theory]
    [InlineData(5, 4, 4)]
    [InlineData(0, 0, 0)]
    public void AWriteAtAnEarlierGenerationThanTheLatestOrBeforeTheFirstIsABug(long latest, long older, long generation)
    {
        var stamps = new TickStamps { Latest = latest, Older = older };

        Action write = () => stamps.Write(generation);

        write.Should().Throw<ContractException>();
    }
#endif
}
