namespace Tertius.Rendering.Tests;

/// <summary>
/// The reflection rays' blue-noise mask as native/stbn.c writes it: each cell fills the unit square evenly over a
/// period, each frame is blue over space, and nearby frames of a cell spread apart. Each of the two bytes alone is
/// uniform over [0, 1) and blue, because each user reads one byte on its own: the angle byte turns the reflection
/// draw and contact occlusion's slices, and the radial byte sets the draw's radius, the dither and the short-history
/// fix's turn (issue #311).
/// </summary>
public sealed class BlueNoiseMaskTests
{
    /// <summary>One of the two bytes of a texel.</summary>
    public enum MaskByte
    {
        Radial,
        Angle,
    }

    /// <summary>The radial number and the angle of a cell in a frame, each a byte.</summary>
    private static (int Radial, int Angle) ValueAt(int x, int y, int frame)
    {
        int column = frame % BlueNoiseMask.TilesAcross * BlueNoiseMask.Side + x;
        int row = frame / BlueNoiseMask.TilesAcross * BlueNoiseMask.Side + y;
        int texel = 2 * (row * BlueNoiseMask.ImageSide + column);
        byte[] texels = BlueNoiseMask.Shared.Texels;
        return (texels[texel], texels[texel + 1]);
    }

    /// <summary>One byte of a cell in a frame, toroidally in x and y.</summary>
    private static int ByteAt(MaskByte which, int x, int y, int frame)
    {
        const int side = BlueNoiseMask.Side;
        (int radial, int angle) = ValueAt((x + side) % side, (y + side) % side, frame);
        return which == MaskByte.Radial ? radial : angle;
    }

    /// <summary>
    /// The correlation of one byte's number u = (byte + 0.5) / 256 with the number one cell to the right (dx 1) or one
    /// frame later (frames 1), toroidally, over every cell of every frame. White noise gives 0, and blue noise less.
    /// </summary>
    private static double Correlation(MaskByte which, int dx, int frames)
    {
        double product = 0,
            square = 0;
        for (int frame = 0; frame < BlueNoiseMask.Frames; frame++)
        for (int y = 0; y < BlueNoiseMask.Side; y++)
        for (int x = 0; x < BlueNoiseMask.Side; x++)
        {
            double here = (ByteAt(which: which, x: x, y: y, frame: frame) + 0.5) / 256 - 0.5;
            int later = (frame + frames) % BlueNoiseMask.Frames;
            double there = (ByteAt(which: which, x: x + dx, y: y, frame: later) + 0.5) / 256 - 0.5;
            product += here * there;
            square += here * here;
        }
        return product / square;
    }

    /// <summary>The variance of the radial bytes of a frame after a toroidal 5 × 5 box blur, as a share of white noise's.</summary>
    private static double BlurredVarianceShare(int frame)
    {
        const int side = BlueNoiseMask.Side;
        double mean = 0,
            variance = 0;
        for (int y = 0; y < side; y++)
        for (int x = 0; x < side; x++)
            mean += ValueAt(x, y, frame).Radial;
        mean /= side * side;
        for (int y = 0; y < side; y++)
        for (int x = 0; x < side; x++)
            variance += Math.Pow(ValueAt(x, y, frame).Radial - mean, 2);
        variance /= side * side;
        double blurred = 0;
        for (int y = 0; y < side; y++)
        for (int x = 0; x < side; x++)
        {
            double sum = 0;
            for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
                sum += ValueAt((x + dx + side) % side, (y + dy + side) % side, frame).Radial;
            blurred += Math.Pow(sum / 25 - mean, 2);
        }
        blurred /= side * side;
        // White noise keeps 1/25 of its variance through a box of 25 cells.
        return blurred / (variance / 25);
    }

    [Fact]
    public void EachCellsValuesOverOnePeriodFillEachOfTheSixtyFourStrataOfTheUnitSquareOnce()
    {
        for (int y = 0; y < BlueNoiseMask.Side; y += 7)
        for (int x = 0; x < BlueNoiseMask.Side; x += 5)
        {
            var strata = new HashSet<int>();
            for (int frame = 0; frame < BlueNoiseMask.Frames; frame++)
            {
                (int radial, int angle) = ValueAt(x, y, frame);
                strata.Add((radial >> 5) * 8 + (angle >> 5));
            }
            strata.Should().HaveCount(BlueNoiseMask.Frames, $"cell ({x}, {y}) is a stratified set of 64 points");
        }
    }

    [Fact]
    public void EachFrameKeepsUnderAThirdOfWhiteNoisesVarianceThroughAFiveByFiveBlur()
    {
        for (int frame = 0; frame < BlueNoiseMask.Frames; frame += 9)
            BlurredVarianceShare(frame)
                .Should()
                .BeLessThan(1 / 3.0, "a blue-noise frame has little power at low frequencies, and white noise keeps 1");
    }

    [Fact]
    public void ACellsMeanOverEightNeighboringFramesVariesUnderHalfAsMuchAsWhiteNoisesMean()
    {
        const int side = BlueNoiseMask.Side;
        double sumOfSquares = 0;
        int windows = 0;
        for (int y = 0; y < side; y += 3)
        for (int x = 0; x < side; x += 3)
        for (int start = 0; start < BlueNoiseMask.Frames; start += 8)
        {
            double mean = 0;
            for (int frame = start; frame < start + 8; frame++)
                mean += (ValueAt(x, y, frame).Radial + 0.5) / 256;
            sumOfSquares += Math.Pow(mean / 8 - 0.5, 2);
            windows++;
        }
        // A uniform number's variance is 1/12, and a mean of 8 white ones has 1/96.
        (sumOfSquares / windows)
            .Should()
            .BeLessThan(0.5 / 96, "nearby frames of a cell spread over the square");
    }

    [Theory]
    [InlineData(MaskByte.Radial)]
    [InlineData(MaskByte.Angle)]
    public void EachBytesValuesAtACellOverOnePeriodFillEachOfTheSixtyFourEqualBinsOfTheUnitIntervalOnce(MaskByte which)
    {
        for (int y = 0; y < BlueNoiseMask.Side; y++)
        for (int x = 0; x < BlueNoiseMask.Side; x++)
        {
            var bins = new HashSet<int>();
            for (int frame = 0; frame < BlueNoiseMask.Frames; frame++)
                bins.Add(ByteAt(which: which, x: x, y: y, frame: frame) >> 2);
            bins.Should().HaveCount(BlueNoiseMask.Frames, $"the {which} byte of cell ({x}, {y}) is uniform over a period");
        }
    }

    [Theory]
    [InlineData(MaskByte.Radial)]
    [InlineData(MaskByte.Angle)]
    public void EachByteIsNegativelyCorrelatedWithTheCellToItsRight(MaskByte which)
    {
        // Over a million pairs, white noise's correlation spreads by about 0.001, so -0.01 is ten of its spreads below 0.
        Correlation(which, dx: 1, frames: 0)
            .Should()
            .BeLessThan(-0.01, "a blue-noise frame puts unlike numbers side by side");
    }

    [Theory]
    [InlineData(MaskByte.Radial)]
    [InlineData(MaskByte.Angle)]
    public void EachByteIsNegativelyCorrelatedWithTheSameCellInTheNextFrame(MaskByte which)
    {
        // Over a million pairs, white noise's correlation spreads by about 0.001, so -0.01 is ten of its spreads below 0.
        Correlation(which, dx: 0, frames: 1)
            .Should()
            .BeLessThan(-0.01, "a cell's next frame takes a number unlike its last");
    }

    [Theory]
    [InlineData(MaskByte.Radial)]
    [InlineData(MaskByte.Angle)]
    public void EachBytesThreeByThreeBlocksHitMoreQuarterBinsThanWhiteNoisesDo(MaskByte which)
    {
        const int side = BlueNoiseMask.Side;
        long hits = 0;
        for (int frame = 0; frame < BlueNoiseMask.Frames; frame++)
        for (int y = 0; y < side; y++)
        for (int x = 0; x < side; x++)
        {
            int bins = 0;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                bins |= 1 << (ByteAt(which: which, x: x + dx, y: y + dy, frame: frame) >> 6);
            hits += int.PopCount(bins);
        }
        double mean = (double)hits / (BlueNoiseMask.Frames * side * side);
        // Nine white numbers miss a given quarter with chance (3/4)^9, so they hit 4 (1 - (3/4)^9) = 3.70 of the four.
        mean.Should()
            .BeGreaterThan(4 * (1 - Math.Pow(0.75, 9)), "a blue-noise block spreads its numbers over [0, 1)");
    }
}
