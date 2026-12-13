namespace Tertius.Rendering.Tests;

/// <summary>
/// The blue-noise mask as native/stbn.c writes it: each cell fills the unit square evenly over a period, and each of
/// the texel's two bytes alone is uniform over [0, 1) and blue over space and over time. Each user of the mask reads
/// one byte on its own, as a turn or as a number, so a byte that is blue only together with the other clumps that
/// user's draws (#311).
/// </summary>
public sealed class BlueNoiseMaskTests
{
    /// <summary>One of the two bytes of a texel, by the shaders' name of its channel in <c>blueNoiseBytesOf</c>.</summary>
    public enum MaskByte
    {
        X,
        Y,
    }

    /// <summary>The two bytes of a cell in a frame.</summary>
    private static (int X, int Y) BytesAt(int x, int y, int frame)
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
        (int first, int second) = BytesAt((x + side) % side, (y + side) % side, frame);
        return which == MaskByte.X ? first : second;
    }

    /// <summary>A byte's number u = (byte + 0.5) / 256 less 1/2, its mean over a period.</summary>
    private static double CenteredNumberAt(MaskByte which, int x, int y, int frame) =>
        (ByteAt(which: which, x: x, y: y, frame: frame) + 0.5) / 256 - 0.5;

    /// <summary>The variance of a number that is uniform over the 256 steps of a byte: (256² − 1) / (12 · 256²).</summary>
    private const double ByteVariance = (256.0 * 256.0 - 1) / (12 * 256.0 * 256.0);

    /// <summary>
    /// The frequencies below which a spectrum test reads a byte's power: under 1/8 cycle per cell in space, a wave of more
    /// than 8 cells, and under 1/8 cycle per frame in time, a wave of more than 8 frames.
    /// </summary>
    private const int SpaceBand = BlueNoiseMask.Side / 8,
        TimeBand = BlueNoiseMask.Frames / 8;

    /// <summary>
    /// The mean power of one byte's centred numbers over the nonzero spatial frequencies k = (kx, ky) of a frame with
    /// |k| under <see cref="SpaceBand"/> cycles per frame side, over all frames, each power |Σ u e^(−2πi k·p / side)|²
    /// over side² · <see cref="ByteVariance"/>. White noise's power is 1 at every frequency, so the result is a share of
    /// white noise's.
    /// </summary>
    private static double SpatialLowPower(MaskByte which)
    {
        const int side = BlueNoiseMask.Side;
        const int width = 2 * SpaceBand - 1;
        (double[] cos, double[] sin) = TurnsOf(side);
        double power = 0;
        long count = 0;
        var rowRe = new double[side, width];
        var rowIm = new double[side, width];
        for (int frame = 0; frame < BlueNoiseMask.Frames; frame++)
        {
            for (int y = 0; y < side; y++)
            for (int k = 0; k < width; k++)
            {
                int kx = k - (SpaceBand - 1);
                double re = 0,
                    im = 0;
                for (int x = 0; x < side; x++)
                {
                    double u = CenteredNumberAt(which: which, x: x, y: y, frame: frame);
                    int turn = ((kx * x) % side + side) % side;
                    re += u * cos[turn];
                    im -= u * sin[turn];
                }
                rowRe[y, k] = re;
                rowIm[y, k] = im;
            }
            for (int kxIndex = 0; kxIndex < width; kxIndex++)
            for (int ky = -(SpaceBand - 1); ky < SpaceBand; ky++)
            {
                int kx = kxIndex - (SpaceBand - 1);
                if (kx == 0 && ky == 0 || kx * kx + ky * ky >= SpaceBand * SpaceBand)
                    continue;
                double re = 0,
                    im = 0;
                for (int y = 0; y < side; y++)
                {
                    int turn = ((ky * y) % side + side) % side;
                    re += rowRe[y, kxIndex] * cos[turn] + rowIm[y, kxIndex] * sin[turn];
                    im += rowIm[y, kxIndex] * cos[turn] - rowRe[y, kxIndex] * sin[turn];
                }
                power += (re * re + im * im) / (side * side * ByteVariance);
                count++;
            }
        }
        return power / count;
    }

    /// <summary>
    /// The mean power of one byte's centred numbers at each cell over the frequencies 1 to <see cref="TimeBand"/> − 1
    /// cycles per period, each |Σ u e^(−2πi kt t / frames)|² over frames · <see cref="ByteVariance"/>: a share of white
    /// noise's.
    /// </summary>
    private static double TemporalLowPower(MaskByte which)
    {
        const int frames = BlueNoiseMask.Frames;
        (double[] cos, double[] sin) = TurnsOf(frames);
        double power = 0;
        long count = 0;
        for (int y = 0; y < BlueNoiseMask.Side; y++)
        for (int x = 0; x < BlueNoiseMask.Side; x++)
        for (int kt = 1; kt < TimeBand; kt++)
        {
            double re = 0,
                im = 0;
            for (int t = 0; t < frames; t++)
            {
                double u = CenteredNumberAt(which: which, x: x, y: y, frame: t);
                re += u * cos[kt * t % frames];
                im -= u * sin[kt * t % frames];
            }
            power += (re * re + im * im) / (frames * ByteVariance);
            count++;
        }
        return power / count;
    }

    /// <summary>The cosines and sines of the <paramref name="steps"/> equal turns of the circle.</summary>
    private static (double[] Cos, double[] Sin) TurnsOf(int steps)
    {
        double[] cos = new double[steps],
            sin = new double[steps];
        for (int i = 0; i < steps; i++)
        {
            cos[i] = Math.Cos(2 * Math.PI * i / steps);
            sin[i] = Math.Sin(2 * Math.PI * i / steps);
        }
        return (cos, sin);
    }

    /// <summary>
    /// The correlation of one byte's centred number with the number one cell to the right (dx 1) or one frame later
    /// (frames 1), toroidally, over every cell of every frame. White noise gives 0, and blue noise less.
    /// </summary>
    private static double Correlation(MaskByte which, int dx, int frames)
    {
        double product = 0,
            square = 0;
        for (int frame = 0; frame < BlueNoiseMask.Frames; frame++)
        for (int y = 0; y < BlueNoiseMask.Side; y++)
        for (int x = 0; x < BlueNoiseMask.Side; x++)
        {
            double here = CenteredNumberAt(which: which, x: x, y: y, frame: frame);
            int later = (frame + frames) % BlueNoiseMask.Frames;
            double there = CenteredNumberAt(which: which, x: x + dx, y: y, frame: later);
            product += here * there;
            square += here * here;
        }
        return product / square;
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
                (int first, int second) = BytesAt(x, y, frame);
                strata.Add((first >> 5) * 8 + (second >> 5));
            }
            strata.Should().HaveCount(BlueNoiseMask.Frames, $"cell ({x}, {y}) is a stratified set of 64 points");
        }
    }

    [Theory]
    [InlineData(MaskByte.X)]
    [InlineData(MaskByte.Y)]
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
    [InlineData(MaskByte.X)]
    [InlineData(MaskByte.Y)]
    public void EachBytesFramesHoldUnderATenthOfWhiteNoisesPowerAtWavesLongerThanEightCells(MaskByte which)
    {
        // Main's x byte holds 0.032 and its y byte 1.2 before #311; the y byte then varied over large patches.
        SpatialLowPower(which)
            .Should()
            .BeLessThan(0.1, "a blue-noise frame has little power at low frequencies, and white noise has 1");
    }

    [Theory]
    [InlineData(MaskByte.X)]
    [InlineData(MaskByte.Y)]
    public void EachBytesCellsHoldUnderAThirdOfWhiteNoisesPowerAtWavesLongerThanEightFrames(MaskByte which)
    {
        // Main's x byte holds 0.16 and its y byte 0.70 before #311.
        TemporalLowPower(which)
            .Should()
            .BeLessThan(1 / 3.0, "a cell's numbers over nearby frames spread over [0, 1), and white noise has 1");
    }

    [Theory]
    [InlineData(MaskByte.X)]
    [InlineData(MaskByte.Y)]
    public void EachByteIsNegativelyCorrelatedWithTheCellToItsRight(MaskByte which)
    {
        // Over a million pairs, white noise's correlation spreads by about 0.001, so -0.01 is ten of its spreads below 0.
        Correlation(which, dx: 1, frames: 0)
            .Should()
            .BeLessThan(-0.01, "a blue-noise frame puts unlike numbers side by side");
    }

    [Theory]
    [InlineData(MaskByte.X)]
    [InlineData(MaskByte.Y)]
    public void EachByteIsNegativelyCorrelatedWithTheSameCellInTheNextFrame(MaskByte which)
    {
        // Over a million pairs, white noise's correlation spreads by about 0.001, so -0.01 is ten of its spreads below 0.
        Correlation(which, dx: 0, frames: 1)
            .Should()
            .BeLessThan(-0.01, "a cell's next frame takes a number unlike its last");
    }

    [Theory]
    [InlineData(MaskByte.X)]
    [InlineData(MaskByte.Y)]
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
