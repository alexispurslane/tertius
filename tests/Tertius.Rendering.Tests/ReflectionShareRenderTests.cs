using System.Numerics;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The reflection kind's guided share on the GPU (ARCHITECTURE.md, "Guided rays", <see cref="GuidedShares"/>): the share
/// pass against its C# copy, its restart at a camera cut, where it settles, and a glossy floor's reflection of a glowing
/// panel with the guided reflection rays against the lobe alone, through the debug switch TERTIUS_GUIDED_RAYS
/// (<see cref="LightPyramidPass.SwitchedOn"/>). The camera of <see cref="Gpu.Snapshot"/> stands still, and each frame
/// steps one tick.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class ReflectionShareRenderTests
{
    private const string Switch = "TERTIUS_GUIDED_RAYS";

    private const int Width = 160,
        Height = 90;

    /// <summary>The blocks across the render size and down it, and the tiles of the reflection share.</summary>
    private const int BlocksWide = (Width + 1) / 2,
        BlocksHigh = (Height + 1) / 2,
        TilesWide = (BlocksWide + ScreenTraceImages.TileBlocks - 1) / ScreenTraceImages.TileBlocks,
        TilesHigh = (BlocksHigh + ScreenTraceImages.TileBlocks - 1) / ScreenTraceImages.TileBlocks;

    /// <summary>The tiles below the horizon, which lies in the render's middle row: on the sunlit floor they hold only floor.</summary>
    private const int FloorTiles = TilesWide * (TilesHigh - (TilesHigh / 2 + 1));

    /// <summary>The step of each frame after the first: one tick, which continues the last frame.</summary>
    private const double Tick = 1.0 / 60.0;

    /// <summary>The glow of the panel.</summary>
    private const float PanelGlow = 40;

    /// <summary>The roughness of the glossy floor: above the ramp's end, so its tiles' shares act in full.</summary>
    private const float Glossy = 0.4f;

    /// <summary>The center of the glowing panel, 0.6 m over the floor, which stands 1 cm out of the wall.</summary>
    private static readonly Vector3 PanelCenter = new(0.8f, FloorHeight + 0.6f, -6.99f);

    /// <summary>
    /// A glossy floor pixel's specular sample takes the mean of every reflection ray that fits it, not one ray alone (#255).
    /// The floor's lobes below the glowing panel meet the panel with some rays and the dark wall with the others, so one
    /// ray's light jumps between the two from frame to frame. The rays of the pixel's nearest blocks fit it on the flat
    /// floor, so its sample varies at most half as much as the light of its block's ray. A sample of one ray varies about
    /// as much as that ray's light: 0.78 of it before #255.
    /// </summary>
    [Fact]
    public void AGlossyFloorsSampleTakesTheRaysThatFitItAndVariesAtMostHalfAsMuchAsOneRay()
    {
        const int frames = 48,
            skipped = 16;
        bool[] floor = FloorBelowPanel();
        (VulkanRenderer renderer, RenderSnapshot scene) = PanelOverFloor(Glossy);
        try
        {
            var samples = new Moments(floor.Length);
            var rays = new Moments(floor.Length);
            for (int frame = 0; frame < frames; frame++)
            {
                scene.Time += Tick;
                renderer.Render(scene, 1f);
                if (frame < skipped)
                    continue;
                float[] sample = renderer.ReadImage(renderer.ScreenTraceImages.Specular.Sample(0));
                float[] light = renderer.ReadImage(renderer.ScreenTraceImages.BlockLight);
                float[] ray = renderer.ReadImage(renderer.ScreenTraceImages.BlockRay);
                for (int pixel = 0; pixel < floor.Length; pixel++)
                {
                    if (!floor[pixel])
                        continue;
                    samples.Add(pixel, Luminance(new(sample[4 * pixel], sample[4 * pixel + 1], sample[4 * pixel + 2])));
                    int block = pixel / Width / 2 * BlocksWide + pixel % Width / 2;
                    bool traced = ((uint)ray[4 * block + 3] & 1u) != 0;
                    rays.Add(
                        pixel,
                        traced ? Luminance(new(light[4 * block], light[4 * block + 1], light[4 * block + 2])) : 0
                    );
                }
            }
            double sampleSpread = samples.RelativeVariance(floor),
                raySpread = rays.RelativeVariance(floor);
            raySpread.Should().BeGreaterThan(0.1, "one ray meets the panel in some frames and the dark wall in others");
            sampleSpread
                .Should()
                .BeLessThan(
                    0.5 * raySpread,
                    $"each pixel takes the rays of its nearest blocks, which fit it ({raySpread})"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>Each pixel's sums of a value and of its square over the frames.</summary>
    private sealed class Moments(int pixels)
    {
        private readonly double[] sums = new double[pixels];
        private readonly double[] squares = new double[pixels];
        private readonly int[] counts = new int[pixels];

        public void Add(int pixel, double value)
        {
            sums[pixel] += value;
            squares[pixel] += value * value;
            counts[pixel]++;
        }

        /// <summary>
        /// The sum over the pixels of <paramref name="mask"/> of each pixel's variance over the frames, divided by the sum
        /// of the squares of their means: the variance as a share of the light, pooled so that a dark pixel weighs little.
        /// </summary>
        public double RelativeVariance(bool[] mask)
        {
            double variance = 0,
                light = 0;
            for (int pixel = 0; pixel < mask.Length; pixel++)
            {
                if (!mask[pixel])
                    continue;
                double mean = sums[pixel] / counts[pixel];
                variance += squares[pixel] / counts[pixel] - mean * mean;
                light += mean * mean;
            }
            return variance / light;
        }
    }

    /// <summary>
    /// After the first draw each tile's share is one step from the ceiling by its blocks' evidence, and every tile below
    /// the horizon moves. The sunlit floor's guided draws aim at its own plane, so every floor tile's evidence pushes its
    /// share down from the ceiling. In the panel scene, every tile's evidence pushed its share up against the ceiling, and
    /// one tile's sign alone made "moved" pass on main's mask: a blue-noise mask that drew other directions moved none.
    /// That is #314's kind of fragility, a pass that rests on one draw's noise (#311).
    /// </summary>
    [Fact]
    public void AfterTheFirstDrawEachTilesShareIsOneStepFromTheCeilingByItsBlocksEvidence() =>
        WithSwitch(
            null,
            () =>
            {
                (VulkanRenderer renderer, RenderSnapshot scene) = SunlitFloorAlone();
                try
                {
                    scene.Time += Tick;
                    renderer.Render(scene, 1f);

                    (int moved, List<string> mismatched) = CompareShares(renderer, last: null);
                    mismatched.Should().BeEmpty();
                    moved.Should().BeGreaterThanOrEqualTo(FloorTiles, "every floor tile's evidence moves its share down");
                }
                finally
                {
                    Gpu.DisposeAndAssertClean(renderer);
                }
            }
        );

    /// <summary>
    /// Each later draw moves every tile's share one step from its last share, and every tile below the horizon moves
    /// again. The sunlit floor keeps each floor tile's evidence below the ceiling, so the step does not rest on one
    /// tile's sign, as it did in the panel scene (#314's kind of fragility, #311).
    /// </summary>
    [Fact]
    public void EachLaterDrawMovesEveryTilesShareOneStepFromItsLastShare() =>
        WithSwitch(
            null,
            () =>
            {
                (VulkanRenderer renderer, RenderSnapshot scene) = SunlitFloorAlone();
                try
                {
                    scene.Time += Tick;
                    renderer.Render(scene, 1f);
                    float[] last = renderer.ReadImage(renderer.ScreenTraceImages.ReflectionShare);
                    scene.Time += Tick;
                    renderer.Render(scene, 1f);

                    (int moved, List<string> mismatched) = CompareShares(renderer, last);
                    mismatched.Should().BeEmpty();
                    moved.Should().BeGreaterThanOrEqualTo(FloorTiles, "every floor tile's evidence moves its share down again");
                }
                finally
                {
                    Gpu.DisposeAndAssertClean(renderer);
                }
            }
        );

    [Fact]
    public void ACameraCutRestartsEveryTilesShareAtTheCeiling() =>
        WithSwitch(
            null,
            () =>
            {
                (VulkanRenderer renderer, RenderSnapshot scene) = SunlitFloorAlone();
                try
                {
                    for (int frame = 0; frame < 24; frame++)
                    {
                        scene.Time += Tick;
                        renderer.Render(scene, 1f);
                    }
                    float[] before = renderer.ReadImage(renderer.ScreenTraceImages.ReflectionShare);
                    scene.CameraCuts++;
                    scene.Time += Tick;
                    renderer.Render(scene, 1f);

                    before
                        .Should()
                        .Contain(
                            share => share < GuidedShares.ReflectionCeiling / 2,
                            "the floor's shares fell before the cut"
                        );
                    (_, List<string> mismatched) = CompareShares(renderer, last: null);
                    mismatched
                        .Should()
                        .BeEmpty("the draw after the cut starts from the ceiling, not from the shares before it");
                }
                finally
                {
                    Gpu.DisposeAndAssertClean(renderer);
                }
            }
        );

    [Fact]
    public void EachBlockReflectionRayIsDrawnAtTheBilinearShareOfTheTilesAroundItsBlock() =>
        WithSwitch(
            null,
            () =>
            {
                (VulkanRenderer renderer, RenderSnapshot scene) = PanelOverFloor(Glossy);
                try
                {
                    ScreenTraceProbe.On(renderer, "patterned_shares_probe.comp");
                    for (int frame = 0; frame < 2; frame++)
                    {
                        scene.Time += Tick;
                        renderer.Render(scene, 1f);
                    }
                    float[] guide = renderer.ReadImage(renderer.ScreenTraceImages.BlockGuide);
                    float[] last = renderer.ReadImage(renderer.ScreenTraceImages.ReflectionShare);

                    var mismatched = new List<string>();
                    int compared = 0;
                    foreach ((int x, int y) in FloorBlocks())
                    {
                        float drawn = guide[4 * (y * BlocksWide + x) + 3];
                        float expected = GuidedShares.TileShareAt(
                            shares: last,
                            imageWide: TilesWide,
                            tilesWide: TilesWide,
                            tilesHigh: TilesHigh,
                            blockX: x,
                            blockY: y
                        );
                        if (Math.Abs(drawn - expected) > 1e-6f)
                            mismatched.Add($"({x}, {y}): {drawn} against {expected}");
                        compared++;
                    }
                    mismatched
                        .Should()
                        .BeEmpty("the glossy floor's ramp allows the full share, so its tiles' shares rule");
                    last.Distinct()
                        .Should()
                        .HaveCount(7, "the probe gives the tiles seven shares from 0 to 6/7 of the ceiling");
                    compared.Should().BeGreaterThan(500);
                }
                finally
                {
                    Gpu.DisposeAndAssertClean(renderer);
                }
            }
        );

    [Fact]
    public void TheFirstDrawAfterACameraCutDrawsItsReflectionRaysAtTheCeiling() =>
        WithSwitch(
            null,
            () =>
            {
                (VulkanRenderer renderer, RenderSnapshot scene) = SunlitFloorAlone();
                try
                {
                    for (int frame = 0; frame < 24; frame++)
                    {
                        scene.Time += Tick;
                        renderer.Render(scene, 1f);
                    }
                    float[] before = DrawnShares(renderer);
                    scene.CameraCuts++;
                    scene.Time += Tick;
                    renderer.Render(scene, 1f);
                    float[] after = DrawnShares(renderer);

                    before
                        .Count(share => share < GuidedShares.ReflectionCeiling / 2)
                        .Should()
                        .BeGreaterThan(before.Length / 2, "the floor's shares fell before the cut");
                    after
                        .Should()
                        .OnlyContain(
                            share => share == GuidedShares.ReflectionCeiling,
                            "the shares restart before the first trace after the cut, not after it"
                        );
                }
                finally
                {
                    Gpu.DisposeAndAssertClean(renderer);
                }
            }
        );

    [Fact]
    public void TheEvidenceOfAReflectionSampleIsThatOfTheCopyAtEveryShareAndWeight() =>
        WithSwitch(
            null,
            () =>
            {
                (VulkanRenderer renderer, RenderSnapshot scene) = PanelOverFloor(Glossy);
                try
                {
                    ScreenTraceProbe.On(renderer, "share_evidence_probe.comp");
                    scene.Time += Tick;
                    renderer.Render(scene, 1f);
                    float[] guide = renderer.ReadImage(renderer.ScreenTraceImages.BlockGuide);

                    float[] factors = [0, 0.5f, 4],
                        shares = [0, 1f / 32, 0.125f, 0.25f];
                    var mismatched = new List<string>();
                    int compared = 0,
                        capped = 0;
                    foreach ((int x, int y) in FloorBlocks())
                    {
                        int at = 4 * (y * BlocksWide + x);
                        (float weight, float lobe) = (guide[at + 2], guide[at + 3]);
                        if (!(weight > 0))
                            continue;
                        (float slope, float moment) = GuidedShares.EvidenceOf(
                            weight: weight,
                            share: shares[x / 3 % 4],
                            lobeDensity: lobe,
                            guidedDensity: factors[x % 3] * lobe
                        );
                        if (
                            Math.Abs(guide[at] - slope) > 1e-5f * Math.Abs(slope) + 1e-30f
                            || Math.Abs(guide[at + 1] - moment) > 1e-5f * moment
                        )
                            mismatched.Add($"({x}, {y}): ({guide[at]}, {guide[at + 1]}) against ({slope}, {moment})");
                        compared++;
                        if (weight > GuidedShares.MostEvidenceWeight)
                            capped++;
                    }
                    mismatched.Should().BeEmpty();
                    compared.Should().BeGreaterThan(500);
                    capped
                        .Should()
                        .BeGreaterThan(100, "the odd rows' light of 10^14 passes the cap of a sample's weight");
                }
                finally
                {
                    Gpu.DisposeAndAssertClean(renderer);
                }
            }
        );

    [Fact]
    public void ATileAtAShareOfZeroStillFindsTheGuidedDensityThatRaisesItWhereTheGuideFindsTheLight() =>
        WithSwitch(
            null,
            () =>
            {
                (VulkanRenderer renderer, RenderSnapshot scene) = PanelOverFloor(Glossy);
                try
                {
                    ScreenTraceProbe.On(renderer, "zero_shares_probe.comp");
                    for (int frame = 0; frame < 2; frame++)
                    {
                        scene.Time += Tick;
                        renderer.Render(scene, 1f);
                    }
                    float[] guide = renderer.ReadImage(renderer.ScreenTraceImages.BlockGuide);

                    (int mirrorX, int mirrorY) = MirrorPixel(PanelCenter, Width, Height);
                    (int tileX, int tileY) = (mirrorX / 16, mirrorY / 16);
                    float slope = 0;
                    int found = 0;
                    for (int y = 8 * tileY; y < Math.Min(8 * tileY + 8, BlocksHigh); y++)
                    for (int x = 8 * tileX; x < Math.Min(8 * tileX + 8, BlocksWide); x++)
                    {
                        int at = 4 * (y * BlocksWide + x);
                        guide[at + 3].Should().Be(0, "the probe set every share to 0 before this draw");
                        slope += guide[at + 1];
                        if (guide[at] > 0)
                            found++;
                    }
                    found
                        .Should()
                        .BePositive("a lobe ray that hits the panel finds its guided density at a share of 0");
                    slope.Should().BeNegative("the guided draws would find the panel more often than the lobe does");
                }
                finally
                {
                    Gpu.DisposeAndAssertClean(renderer);
                }
            }
        );

    [Fact]
    public void WithoutALitPixelInViewAGlossyFloorsReflectionsAreThoseOfItsLobeAlone()
    {
        float[] guided = WithSwitch(null, () => GrayFloorSpecularSample());
        float[] lobe = WithSwitch("off", () => GrayFloorSpecularSample());

        lobe.Should().Contain(value => value > 0, "the sky lights the floor's reflections");
        guided
            .Should()
            .Equal(
                lobe,
                "the ambient sky sends no direct light, so the guide is empty and no ray takes the guided draw"
            );
    }

    [Fact]
    public void ASunlitFloorsReflectionOfTheSkyKeepsItsMeanAtTheCeilingsShare()
    {
        double guided = WithSwitch(null, () => FloorSpecularMean(frames: 4));
        double lobe = WithSwitch("off", () => FloorSpecularMean(frames: 4));

        guided
            .Should()
            .BeApproximately(
                lobe,
                0.02 * lobe,
                "a miss counts with the mixture density, so its lobe draws carry the light that its guided draws miss"
            );
    }

    [Fact]
    public void OnASunlitFloorWhoseGuideHoldsOnlyItsOwnPlaneTheFloorsSharesFallToZero() =>
        WithSwitch(
            null,
            () =>
            {
                (VulkanRenderer renderer, RenderSnapshot scene) = SunlitFloorAlone();
                try
                {
                    for (int frame = 0; frame < 60; frame++)
                    {
                        scene.Time += Tick;
                        renderer.Render(scene, 1f);
                    }
                    float[] shares = renderer.ReadImage(renderer.ScreenTraceImages.ReflectionShare);

                    // The tiles below the horizon, which lies in the render's middle row, hold only floor.
                    float[] floor = [.. shares.Skip(TilesWide * (TilesHigh / 2 + 1))];
                    floor.Should().NotBeEmpty();
                    floor
                        .Should()
                        .OnlyContain(
                            share => share == 0,
                            "a guided draw at the floor's own plane brings nothing, so a larger share only adds variance"
                        );
                }
                finally
                {
                    Gpu.DisposeAndAssertClean(renderer);
                }
            }
        );

    [Fact]
    public void OnAGlossyFloorBelowAGlowingPanelTheTilesOfThePanelsReflectionKeepTheCeiling() =>
        WithSwitch(
            null,
            () =>
            {
                (VulkanRenderer renderer, RenderSnapshot scene) = PanelOverFloor(Glossy);
                try
                {
                    for (int frame = 0; frame < 60; frame++)
                    {
                        scene.Time += Tick;
                        renderer.Render(scene, 1f);
                    }
                    float[] shares = renderer.ReadImage(renderer.ScreenTraceImages.ReflectionShare);

                    (int x, int y) = MirrorPixel(PanelCenter, Width, Height);
                    float share = shares[y / 16 * TilesWide + x / 16];
                    share
                        .Should()
                        .BeGreaterThan(
                            0.8f * GuidedShares.ReflectionCeiling,
                            "the lobe alone rarely finds the small panel, which the guided draws find"
                        );
                }
                finally
                {
                    Gpu.DisposeAndAssertClean(renderer);
                }
            }
        );

    [Fact]
    public void ASmoothFloorsReflectionsAreThoseOfItsLobeAlone()
    {
        float[] guided = WithSwitch(null, () => FirstSpecularSample(roughness: 0.05f));
        float[] lobe = WithSwitch("off", () => FirstSpecularSample(roughness: 0.05f));

        (_, int wallBottom) = PixelOf(new(PanelCenter.X, FloorHeight, -7), Width, Height);
        int floorStart = 4 * Width * (wallBottom + 2);
        guided[floorStart..]
            .Should()
            .Equal(
                lobe[floorStart..],
                "a roughness below the ramp's start gives a share of 0, and the lobe draws as without guiding"
            );
    }

    [Fact]
    public void TwoRunsOfTheSameDrawsGiveTheSameShares()
    {
        float[] first = WithSwitch(null, () => SharesAfter(frames: 12));
        float[] second = WithSwitch(null, () => SharesAfter(frames: 12));

        first.Should().Equal(second);
    }

    [Theory]
    [InlineData(0, "a share of 1/4 gives each cell exactly one guided draw in each window of 4 draws")]
    [InlineData(1, "a share of 1/8 gives each cell exactly one guided draw in each pair of windows")]
    [InlineData(2, "a share of 1/2 gives each cell exactly two guided draws in each window")]
    public void AReflectionCellTakesTheGuidedDrawOnAnExactCount(int channel, string reason)
    {
        float[] turns = GuidedTurns();

        Enumerable
            .Range(0, Width * Height)
            .Select(pixel => turns[4 * pixel + channel])
            .Should()
            .OnlyContain(v => v == 1, reason);
    }

    [Fact]
    public void InEachDrawExactlyOneCellOfEachGroupOf2x2CellsTakesTheGuidedDrawAtAQuarter()
    {
        float[] turns = GuidedTurns();

        for (int y = 0; y < Height; y += 2)
        for (int x = 0; x < Width; x += 2)
        {
            float guided = 0;
            for (int cell = 0; cell < 4; cell++)
                guided += turns[4 * ((y + (cell >> 1)) * Width + x + (cell & 1)) + 3];
            guided
                .Should()
                .Be(1, "the group at ({0}, {1}) holds one cell of each slot, so the frame has no beat", x, y);
        }
    }

    /// <summary>
    /// The glossy floor's reflection of the glowing panel over many frames, with the guided reflection rays and with the
    /// lobe alone, which runs for seconds (tests/STYLE.md, "Long tests").
    /// </summary>
    [Collection(ProcessEnvironmentCollection.Name)]
    public sealed class PanelsReflectionOverManyFrames
    {
        [Fact]
        public void AGlossyFloorsReflectionOfAGlowingPanelKeepsItsMeanAndLosesNoiseWithTheGuidedReflectionRays()
        {
            const int frames = 96,
                skipped = 16;
            bool[] floor = FloorBelowPanel();
            (double guidedMean, double guidedError, double guidedVariance) = WithSwitch(
                null,
                () => Reflection(floor: floor, frames: frames, skipped: skipped)
            );
            (double lobeMean, double lobeError, double lobeVariance) = WithSwitch(
                "off",
                () => Reflection(floor: floor, frames: frames, skipped: skipped)
            );

            double error = Math.Sqrt(guidedError * guidedError + lobeError * lobeError);
            guidedMean
                .Should()
                .BeApproximately(lobeMean, Math.Max(4 * error, 0.03 * lobeMean), $"the standard error is {error}");
            guidedVariance
                .Should()
                .BeLessThan(
                    0.7 * lobeVariance,
                    $"the guided rays find the panel in most frames ({guidedMean}, {lobeMean})"
                );
        }
    }

    /// <summary>
    /// Compares the reflection share after the last frame with the C# copy of the share pass: each tile one step from
    /// <paramref name="last"/>, or from the ceiling for null, by the sums of its blocks' evidence in the block guide, in
    /// rows from the top. Gives how many tiles moved, and a line for each tile that does not match.
    /// </summary>
    private static (int Moved, List<string> Mismatched) CompareShares(VulkanRenderer renderer, float[]? last)
    {
        float[] guide = renderer.ReadImage(renderer.ScreenTraceImages.BlockGuide);
        float[] shares = renderer.ReadImage(renderer.ScreenTraceImages.ReflectionShare);
        shares.Should().HaveCount(TilesWide * TilesHigh);
        var mismatched = new List<string>();
        int moved = 0;
        for (int tileY = 0; tileY < TilesHigh; tileY++)
        for (int tileX = 0; tileX < TilesWide; tileX++)
        {
            float slope = 0,
                moment = 0;
            for (int y = 8 * tileY; y < Math.Min(8 * tileY + 8, BlocksHigh); y++)
            for (int x = 8 * tileX; x < Math.Min(8 * tileX + 8, BlocksWide); x++)
            {
                slope += guide[4 * (y * BlocksWide + x) + 1];
                moment += guide[4 * (y * BlocksWide + x) + 2];
            }
            int tile = tileY * TilesWide + tileX;
            float before = last?[tile] ?? GuidedShares.ReflectionCeiling;
            float expected = GuidedShares.NextShare(before, slope, moment);
            if (Math.Abs(shares[tile] - expected) > 1e-6f)
                mismatched.Add($"({tileX}, {tileY}): {shares[tile]} against {expected}");
            if (shares[tile] != before)
                moved++;
        }
        return (moved, mismatched);
    }

    /// <summary>The blocks of the floor below the wall, from two rows below the wall's foot.</summary>
    private static IEnumerable<(int X, int Y)> FloorBlocks()
    {
        (_, int wallBottom) = PixelOf(new(PanelCenter.X, FloorHeight, -7), Width, Height);
        for (int y = wallBottom / 2 + 2; y < BlocksHigh; y++)
        for (int x = 0; x < BlocksWide; x++)
            yield return (x, y);
    }

    /// <summary>The share at which each block below the horizon drew its reflection ray in the last frame.</summary>
    private static float[] DrawnShares(VulkanRenderer renderer)
    {
        float[] guide = renderer.ReadImage(renderer.ScreenTraceImages.BlockGuide);
        return
        [
            .. Enumerable
                .Range(BlocksWide * (BlocksHigh / 2 + 2), BlocksWide * (BlocksHigh - BlocksHigh / 2 - 2))
                .Select(block => guide[4 * block + 3]),
        ];
    }

    /// <summary>The mean luminance of the sunlit floor's specular samples over its first <paramref name="frames"/> frames.</summary>
    private static double FloorSpecularMean(int frames)
    {
        (VulkanRenderer renderer, RenderSnapshot scene) = SunlitFloorAlone();
        try
        {
            double sum = 0;
            int count = 0;
            for (int frame = 0; frame < frames; frame++)
            {
                scene.Time += Tick;
                renderer.Render(scene, 1f);
                float[] sample = renderer.ReadImage(renderer.ScreenTraceImages.Specular.Sample(0));
                for (int pixel = Width * (Height / 2 + 4); pixel < Width * Height; pixel++)
                {
                    sum += 0.2126 * sample[4 * pixel] + 0.7152 * sample[4 * pixel + 1] + 0.0722 * sample[4 * pixel + 2];
                    count++;
                }
            }
            return sum / count;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>The specular sample of the first frame of a glossy metal floor under an ambient gray sky alone.</summary>
    private static float[] GrayFloorSpecularSample()
    {
        VulkanRenderer renderer = Gpu.Headless(width: Width, height: Height, screenTrace: RaysToHalf, warmUpFrames: 0);
        try
        {
            RenderSnapshot scene = Gray(0.5f);
            scene.Instances.Add(Floor(renderer, Mirror(Glossy)));
            scene.Time += Tick;
            renderer.Render(scene, 1f);
            return renderer.ReadImage(renderer.ScreenTraceImages.Specular.Sample(0));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>The specular sample of the first frame of the panel over a floor of <paramref name="roughness"/>.</summary>
    private static float[] FirstSpecularSample(float roughness)
    {
        (VulkanRenderer renderer, RenderSnapshot scene) = PanelOverFloor(roughness);
        try
        {
            scene.Time += Tick;
            renderer.Render(scene, 1f);
            return renderer.ReadImage(renderer.ScreenTraceImages.Specular.Sample(0));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>The probe guided_turn_probe.comp at each pixel of a frame of the panel over the glossy floor.</summary>
    private static float[] GuidedTurns()
    {
        (VulkanRenderer renderer, RenderSnapshot scene) = PanelOverFloor(Glossy);
        try
        {
            var probe = ScreenTraceProbe.On(renderer, "guided_turn_probe.comp");
            scene.Time += Tick;
            renderer.Render(scene, 1f);
            return probe.Read();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>The reflection share after <paramref name="frames"/> frames of the panel over the glossy floor.</summary>
    private static float[] SharesAfter(int frames)
    {
        (VulkanRenderer renderer, RenderSnapshot scene) = PanelOverFloor(Glossy);
        try
        {
            for (int frame = 0; frame < frames; frame++)
            {
                scene.Time += Tick;
                renderer.Render(scene, 1f);
            }
            return renderer.ReadImage(renderer.ScreenTraceImages.ReflectionShare);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// No sun and no ambient light, a white wall 7 m ahead with a glowing panel on it, 0.6 m wide and 0.4 m high, and a
    /// white metal floor of <paramref name="roughness"/> 1.5 m below the eye.
    /// </summary>
    private static (VulkanRenderer Renderer, RenderSnapshot Scene) PanelOverFloor(float roughness)
    {
        VulkanRenderer renderer = Gpu.Headless(width: Width, height: Height, screenTrace: RaysToHalf, warmUpFrames: 0);
        RenderSnapshot scene = Dark();
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        scene.Instances.Add(Floor(renderer, Mirror(roughness)));
        scene.Instances.Add(
            Block(
                box: box,
                material: renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, roughness: 1f)),
                center: new(0, 2, -7.5f),
                size: new(30, 7, 1)
            )
        );
        scene.Instances.Add(
            Block(box: box, material: Glow(renderer, new(PanelGlow)), center: PanelCenter, size: new(0.6f, 0.4f, 0.02f))
        );
        return (renderer, scene);
    }

    /// <summary>
    /// A white glossy dielectric floor alone under a high sun and the default sky: the guide holds only the sunlit floor's
    /// diffuse light, so every guided draw from the floor aims at its own plane.
    /// </summary>
    private static (VulkanRenderer Renderer, RenderSnapshot Scene) SunlitFloorAlone()
    {
        VulkanRenderer renderer = Gpu.Headless(width: Width, height: Height, screenTrace: RaysToHalf, warmUpFrames: 0);
        RenderSnapshot scene = Gpu.Snapshot(Vector3.Normalize(new(0.3f, 1, 0.2f)));
        scene.Instances.Add(Floor(renderer, MaterialDesc.Color(Vector4.One, roughness: Glossy)));
        return (renderer, scene);
    }

    /// <summary>The floor pixels within 24 px of the panel's mirror image on the screen, row by row from the top.</summary>
    private static bool[] FloorBelowPanel()
    {
        (int x, int y) = MirrorPixel(PanelCenter, Width, Height);
        bool[] floor = new bool[Width * Height];
        for (int row = Height / 2 + 2; row < Height; row++)
        for (int column = 0; column < Width; column++)
            floor[row * Width + column] = Math.Abs(column - x) < 24 && Math.Abs(row - y) < 24;
        floor.Count(pixel => pixel).Should().BeGreaterThan(500);
        return floor;
    }

    /// <summary>
    /// The glossy floor's specular samples over <paramref name="frames"/> frames from frame <paramref name="skipped"/> on:
    /// the mean luminance, its standard error from the frames' means, and the mean over the pixels of each pixel's
    /// variance.
    /// </summary>
    private static (double Mean, double Error, double Variance) Reflection(bool[] floor, int frames, int skipped)
    {
        (VulkanRenderer renderer, RenderSnapshot scene) = PanelOverFloor(Glossy);
        try
        {
            int pixels = floor.Count(pixel => pixel);
            double[] sums = new double[floor.Length];
            double[] squares = new double[floor.Length];
            var frameMeans = new List<double>();
            for (int frame = 0; frame < frames; frame++)
            {
                scene.Time += Tick;
                renderer.Render(scene, 1f);
                if (frame < skipped)
                    continue;
                float[] sample = renderer.ReadImage(renderer.ScreenTraceImages.Specular.Sample(0));
                double frameSum = 0;
                for (int pixel = 0; pixel < floor.Length; pixel++)
                {
                    if (!floor[pixel])
                        continue;
                    double light = Luminance(new(sample[4 * pixel], sample[4 * pixel + 1], sample[4 * pixel + 2]));
                    sums[pixel] += light;
                    squares[pixel] += light * light;
                    frameSum += light;
                }
                frameMeans.Add(frameSum / pixels);
            }
            int count = frames - skipped;
            double mean = frameMeans.Average();
            double spread = Math.Sqrt(frameMeans.Sum(m => (m - mean) * (m - mean)) / (count - 1));
            double variance = 0;
            for (int pixel = 0; pixel < floor.Length; pixel++)
                if (floor[pixel])
                    variance += squares[pixel] / count - Math.Pow(sums[pixel] / count, 2);
            return (mean, spread / Math.Sqrt(count), variance / pixels);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static float Luminance(Vector3 light) => Vector3.Dot(light, new(0.2126f, 0.7152f, 0.0722f));

    /// <summary>Runs <paramref name="run"/> with the switch at <paramref name="value"/>, and restores it.</summary>
    private static T WithSwitch<T>(string? value, Func<T> run)
    {
        string? previous = Environment.GetEnvironmentVariable(Switch);
        Environment.SetEnvironmentVariable(Switch, value);
        try
        {
            return run();
        }
        finally
        {
            Environment.SetEnvironmentVariable(Switch, previous);
        }
    }

    private static void WithSwitch(string? value, Action run) =>
        WithSwitch(
            value,
            () =>
            {
                run();
                return 0;
            }
        );
}
