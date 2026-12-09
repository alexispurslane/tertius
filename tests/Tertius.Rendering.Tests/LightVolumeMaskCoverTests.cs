namespace Tertius.Rendering.Tests;

/// <summary>
/// The cover of a plane's mask (volume.glsl, THE MASK'S COVER): the 4 × 4 bits are samples at the column centers, and the
/// bilinear field between them, clamped at the outermost centers, says where the plane is. A set bit means that the
/// surface covers the column's center, and the plane blocks the reader's line where the field is at least 15/32, a
/// thirty-second of a column outside the contour of 1/2. A row of set columns so blocks its squares and that
/// thirty-second, a set column alone blocks to about the middle of each edge and cuts its corners, two columns that touch
/// at a corner meet there, and a concave corner fills with a curve, so the edge of a plane's shadow is a smooth curve and
/// not the columns' stairs. No GPU needed. Places are in cells, on the mask's two axes.
/// </summary>
public sealed class LightVolumeMaskCoverTests
{
    private const float Column = 0.25f;

    private static uint Bit(int u, int v) => 1u << (u + 4 * v);

    private static float Center(int column) => (column + 0.5f) * Column;

    [Fact]
    public void ARowOfSetColumnsBlocksExactlyItsSquares()
    {
        uint mask = Bit(0, 1) | Bit(1, 1) | Bit(2, 1) | Bit(3, 1);
        for (int i = 0; i <= 20; i++)
        {
            float u = i / 20f;
            VolumePlanes
                .Covers(mask, u, Center(1) + 0.45f * Column)
                .Should()
                .BeTrue($"({u}) lies in the row's squares");
            VolumePlanes
                .Covers(mask, u, Center(1) - 0.45f * Column)
                .Should()
                .BeTrue($"({u}) lies in the row's squares");
            VolumePlanes
                .Covers(mask, u, Center(1) + 0.55f * Column)
                .Should()
                .BeFalse($"({u}) lies past the row's edge, where the surface ends");
            VolumePlanes
                .Covers(mask, u, Center(1) - 0.55f * Column)
                .Should()
                .BeFalse($"({u}) lies past the row's edge, where the surface ends");
        }
    }

    [Fact]
    public void ASetColumnAloneBlocksToTheMiddleOfEachEdgeAndNoFurther()
    {
        uint mask = Bit(1, 2);
        float u = Center(1);
        float v = Center(2);
        foreach ((float du, float dv) in new[] { (1f, 0f), (-1f, 0f), (0f, 1f), (0f, -1f) })
        {
            VolumePlanes
                .Covers(mask, u + du * 0.45f * Column, v + dv * 0.45f * Column)
                .Should()
                .BeTrue("0.05 column inside the edge's middle lies inside the field's contour");
            VolumePlanes
                .Covers(mask, u + du * 0.55f * Column, v + dv * 0.55f * Column)
                .Should()
                .BeFalse("0.05 column past the edge's middle lies outside the contour");
        }
    }

    [Fact]
    public void ASetColumnAloneCutsItsCorners()
    {
        uint mask = Bit(1, 2);
        VolumePlanes.Covers(mask, Center(1), Center(2)).Should().BeTrue("the column's center is covered");
        VolumePlanes
            .Covers(mask, Center(1) + 0.45f * Column, Center(2) + 0.45f * Column)
            .Should()
            .BeFalse("near a corner of the square the field is about 0.3");
    }

    [Fact]
    public void TwoColumnsThatTouchOnlyAtACornerMeetThere()
    {
        uint mask = Bit(1, 1) | Bit(2, 2);
        float corner = 2 * Column;
        VolumePlanes.Cover(mask, corner, corner).Should().BeApproximately(0.5f, 1e-6f, "the contour passes the corner");
        VolumePlanes.Covers(mask, corner, corner).Should().BeTrue();
    }

    [Fact]
    public void AConcaveCornerFillsNearTheCornerButNotTheMissingColumnsMiddle()
    {
        uint mask = Bit(1, 1) | Bit(2, 1) | Bit(1, 2);
        float corner = 2 * Column;
        VolumePlanes
            .Covers(mask, corner + 0.15f * Column, corner + 0.15f * Column)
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
        float contour = 1 - VolumePlanes.CoverEdge;
        At(contour - 0.06f).Should().Be(0, "inside the contour's band the plane blocks fully");
        At(contour).Should().BeApproximately(0.5f, 0.01f, "the contour lies in the middle of the band");
        At(contour + 0.06f).Should().Be(1, "outside the band the plane lets the line through");
        At(contour - 0.03f).Should().BeLessThan(At(contour + 0.03f), "the transmission rises across the band");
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
