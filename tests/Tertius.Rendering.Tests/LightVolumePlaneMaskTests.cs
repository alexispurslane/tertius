namespace Tertius.Rendering.Tests;

/// <summary>
/// The mask of a plane from its bin's two masks (volume_planes.comp, THE PLANE'S MASK): the columns whose centers the
/// surface covers, and the columns that a part too thin to cover any center crosses. A touched column beside a covered
/// one is where the surface ends inside that column, so it does not block. No GPU needed. A bin's mask word holds the
/// touch mask in bits 0 to 15 and the center mask in bits 16 to 31, one bit per column u + 4 v.
/// </summary>
public sealed class LightVolumePlaneMaskTests
{
    private static uint Bit(int u, int v) => 1u << (u + 4 * v);

    private static uint Word(uint touch, uint center) => touch | center << 16;

    [Fact]
    public void ThePlaneKeepsEveryColumnWhoseCenterTheSurfaceCovers()
    {
        uint center = Bit(1, 1) | Bit(2, 1) | Bit(1, 2) | Bit(2, 2);
        VolumePlanes.PlaneMask(Word(touch: center, center: center)).Should().Be(center);
    }

    [Fact]
    public void ATouchedColumnBesideACoveredColumnDoesNotBlock()
    {
        uint center = Bit(1, 1) | Bit(2, 1) | Bit(1, 2) | Bit(2, 2);
        uint ring = 0xffffu & ~center;
        VolumePlanes
            .PlaneMask(Word(touch: center | ring, center: center))
            .Should()
            .Be(center, "the surface ends inside the ring of columns around its covered centers");
    }

    [Fact]
    public void ATouchedColumnThatOnlyADiagonalNeighborCoversDoesNotBlock()
    {
        uint center = Bit(1, 1);
        VolumePlanes.PlaneMask(Word(touch: center | Bit(2, 2), center: center)).Should().Be(center);
    }

    [Fact]
    public void APartTooThinToCoverACenterKeepsItsTouchedColumns()
    {
        uint rail = Bit(0, 2) | Bit(1, 2) | Bit(2, 2) | Bit(3, 2);
        VolumePlanes
            .PlaneMask(Word(touch: rail, center: 0))
            .Should()
            .Be(rail, "a beam narrower than a column covers no center, and its line of columns must stay closed");
    }

    [Fact]
    public void AThinPartTwoColumnsAwayFromACoveredColumnKeepsItsColumns()
    {
        uint center = Bit(0, 0);
        uint rail = Bit(0, 3) | Bit(1, 3) | Bit(2, 3) | Bit(3, 3);
        VolumePlanes.PlaneMask(Word(touch: center | rail, center: center)).Should().Be(center | rail);
    }

    [Fact]
    public void ACoveredColumnOnOneEdgeDoesNotDropATouchedColumnOnTheOppositeEdge()
    {
        uint center = Bit(0, 1);
        uint far = Bit(3, 1);
        VolumePlanes
            .PlaneMask(Word(touch: center | far, center: center))
            .Should()
            .Be(center | far, "the dilation of a column does not wrap around the row");
    }

    [Fact]
    public void ACoveredColumnInTheTopRowDoesNotDropATouchedColumnInTheBottomRow()
    {
        uint center = Bit(1, 3);
        uint far = Bit(1, 0);
        VolumePlanes.PlaneMask(Word(touch: center | far, center: center)).Should().Be(center | far);
    }
}
