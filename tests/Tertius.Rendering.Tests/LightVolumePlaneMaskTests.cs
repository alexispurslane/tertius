namespace Tertius.Rendering.Tests;

/// <summary>
/// The read mask of a plane from its touch mask and its center mask (volume.glsl, THE TWO MASKS): the columns whose
/// centers the surface covers, and the columns that a part too thin to cover any center crosses. A touched column beside a covered
/// one is where the surface ends inside that column, so it does not block the read. No GPU needed. A mask has one bit
/// per column u + 4 v.
/// </summary>
public sealed class LightVolumePlaneMaskTests
{
    private static uint Bit(int u, int v) => 1u << (u + 4 * v);

    [Fact]
    public void ThePlaneKeepsEveryColumnWhoseCenterTheSurfaceCovers()
    {
        uint center = Bit(1, 1) | Bit(2, 1) | Bit(1, 2) | Bit(2, 2);
        VolumePlanes.ReadMask(touch: center, centers: center).Should().Be(center);
    }

    [Fact]
    public void ATouchedColumnBesideACoveredColumnDoesNotBlock()
    {
        uint center = Bit(1, 1) | Bit(2, 1) | Bit(1, 2) | Bit(2, 2);
        uint ring = 0xffffu & ~center;
        VolumePlanes
            .ReadMask(touch: center | ring, centers: center)
            .Should()
            .Be(center, "the surface ends inside the ring of columns around its covered centers");
    }

    [Fact]
    public void ATouchedColumnThatOnlyADiagonalNeighborCoversDoesNotBlock()
    {
        uint center = Bit(1, 1);
        VolumePlanes.ReadMask(touch: center | Bit(2, 2), centers: center).Should().Be(center);
    }

    [Fact]
    public void APartTooThinToCoverACenterKeepsItsTouchedColumns()
    {
        uint rail = Bit(0, 2) | Bit(1, 2) | Bit(2, 2) | Bit(3, 2);
        VolumePlanes
            .ReadMask(touch: rail, centers: 0)
            .Should()
            .Be(rail, "a beam narrower than a column covers no center, and its line of columns must stay closed");
    }

    [Fact]
    public void AThinPartTwoColumnsAwayFromACoveredColumnKeepsItsColumns()
    {
        uint center = Bit(0, 0);
        uint rail = Bit(0, 3) | Bit(1, 3) | Bit(2, 3) | Bit(3, 3);
        VolumePlanes.ReadMask(touch: center | rail, centers: center).Should().Be(center | rail);
    }

    [Fact]
    public void ACoveredColumnOnOneEdgeDoesNotDropATouchedColumnOnTheOppositeEdge()
    {
        uint center = Bit(0, 1);
        uint far = Bit(3, 1);
        VolumePlanes
            .ReadMask(touch: center | far, centers: center)
            .Should()
            .Be(center | far, "the dilation of a column does not wrap around the row");
    }

    [Fact]
    public void ACoveredColumnInTheTopRowDoesNotDropATouchedColumnInTheBottomRow()
    {
        uint center = Bit(1, 3);
        uint far = Bit(1, 0);
        VolumePlanes.ReadMask(touch: center | far, centers: center).Should().Be(center | far);
    }
}
