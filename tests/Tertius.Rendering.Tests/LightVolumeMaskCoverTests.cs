namespace Tertius.Rendering.Tests;

/// <summary>
/// The cover of a plane's mask (volume.glsl, THE MASK'S COVER): the 4 × 4 bits are samples at the column centers, and the
/// bilinear field between them, clamped at the outermost centers, says where the plane is. The plane blocks the reader's
/// line where the field is at least 1/4. A set column so blocks its whole square and a quarter column past the middle of
/// each edge, two columns that touch at a corner join there, and a concave corner fills with a curve, so the edge of a
/// plane's shadow is a smooth curve and not the columns' stairs. No GPU needed. Places are in cells, on the mask's two axes.
/// </summary>
public sealed class LightVolumeMaskCoverTests
{
    private const float Column = 0.25f;

    private static uint Bit(int u, int v) => 1u << (u + 4 * v);

    private static float Center(int column) => (column + 0.5f) * Column;

    [Fact]
    public void ASetColumnBlocksItsWholeSquare()
    {
        uint mask = Bit(1, 2);
        for (int i = 0; i <= 10; i++)
        for (int j = 0; j <= 10; j++)
        {
            float u = Column * (1 + i / 10f);
            float v = Column * (2 + j / 10f);
            VolumePlanes.Covers(mask, u, v).Should().BeTrue($"({u}, {v}) lies in the set column's square");
        }
    }

    [Fact]
    public void ASetColumnBlocksAQuarterColumnPastTheMiddleOfEachEdgeAndNoFurther()
    {
        uint mask = Bit(1, 2);
        float u = Center(1);
        float v = Center(2);
        foreach ((float du, float dv) in new[] { (1f, 0f), (-1f, 0f), (0f, 1f), (0f, -1f) })
        {
            VolumePlanes
                .Covers(mask, u + du * 0.7f * Column, v + dv * 0.7f * Column)
                .Should()
                .BeTrue("0.2 column past the edge's middle lies inside the field's contour of 1/4");
            VolumePlanes
                .Covers(mask, u + du * 0.8f * Column, v + dv * 0.8f * Column)
                .Should()
                .BeFalse("0.3 column past the edge's middle lies outside the contour");
        }
    }

    [Fact]
    public void TwoColumnsThatTouchOnlyAtACornerJoinThere()
    {
        uint mask = Bit(1, 1) | Bit(2, 2);
        float corner = 2 * Column;
        VolumePlanes
            .Covers(mask, corner + 0.1f * Column, corner - 0.1f * Column)
            .Should()
            .BeTrue(
                "the field is about 1/2 beside the shared corner, so a line there cannot slip between the two columns"
            );
    }

    [Fact]
    public void AConcaveCornerFillsNearTheCornerButNotTheMissingColumnsMiddle()
    {
        uint mask = Bit(1, 1) | Bit(2, 1) | Bit(1, 2);
        float corner = 2 * Column;
        VolumePlanes
            .Covers(mask, corner + 0.2f * Column, corner + 0.2f * Column)
            .Should()
            .BeTrue("the missing column fills with a curve near the corner that the three set columns share");
        VolumePlanes
            .Covers(mask, Center(2), Center(2))
            .Should()
            .BeFalse("the middle of the missing column has a field of 0");
    }

    [Fact]
    public void AColumnOnTheCellsFaceStaysCoveredToTheFaceAndIntoTheSeamMargin()
    {
        uint mask = Bit(3, 1);
        VolumePlanes.Covers(mask, 1f, Center(1)).Should().BeTrue("a surface that goes on into the next cell is there");
        VolumePlanes
            .Covers(mask, 1 + VolumePlanes.SeamMargin, Center(1))
            .Should()
            .BeTrue("the field holds the outermost centers' value past them");
    }

    [Fact]
    public void AFullMaskCoversTheWholeCell()
    {
        for (int i = 0; i <= 12; i++)
        for (int j = 0; j <= 12; j++)
            VolumePlanes.Covers(0xffffu, i / 12f, j / 12f).Should().BeTrue();
    }

    [Fact]
    public void TheTransmissionThroughAPlaneFallsFromOneToZeroWithinATenthOfAColumnAroundTheContour()
    {
        uint mask = Bit(1, 2);
        float v = Center(2);
        float At(float columnsFromCenter) => VolumePlanes.Transmission(mask, Center(1) + columnsFromCenter * Column, v);
        At(0.69f).Should().Be(0, "inside the contour's band the plane blocks fully");
        At(0.75f).Should().BeApproximately(0.5f, 0.01f, "the contour of 1/4 lies in the middle of the band");
        At(0.81f).Should().Be(1, "outside the band the plane lets the line through");
        At(0.72f).Should().BeLessThan(At(0.78f), "the transmission rises across the band");
    }

    [Fact]
    public void ABinaryTestBlocksExactlyWhereTheTransmissionIsBelowOneHalf()
    {
        uint mask = Bit(1, 1) | Bit(2, 2) | Bit(1, 2);
        for (int i = 0; i <= 40; i++)
        for (int j = 0; j <= 40; j++)
        {
            float u = i / 40f;
            float v = j / 40f;
            float transmission = VolumePlanes.Transmission(mask, u, v);
            if (MathF.Abs(transmission - 0.5f) < 1e-3f)
                continue;
            VolumePlanes.Covers(mask, u, v).Should().Be(transmission < 0.5f, $"at ({u}, {v})");
        }
    }
}
