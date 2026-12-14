using System.Numerics;
using Tertius.Testing;
using static Tertius.Rendering.Tests.BrdfTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// A small source far brighter than white, at rest under FSR's jitter (issue #6, the rim terminal's caged post lamp).
/// The jitter moves each draw's samples over its render pixels, so a source smaller than a render pixel, or a bulb seen
/// between cage bars thinner than one, shows a different share of its light in each draw. The source and the eye do not
/// move, so the picture must not change: neither the halo's energy nor any pixel may follow the jitter cycle. Each test
/// draws two jitter cycles after a warm-up of two. <see cref="NoUpscaling"/>, which draws every frame from the same
/// samples, is the control: its halo and its pixels do not change at all.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class SubpixelSourceUnderJitterTests(ITestOutputHelper output)
{
    /// <summary>
    /// The output size. At the render scale of 2/3 the render size is 640 × 360, and FSR's cycle has 18 phases.
    /// </summary>
    private const int Width = 960,
        Height = 540;

    /// <summary>The distance of the source from the eye, in m. The dark backdrop stands twice as far.</summary>
    private const float Depth = 3;

    /// <summary>The bulb's radiance, 1,000 times the bloom's threshold under the fixed exposure of 0 stops.</summary>
    private const float BulbRadiance = 1000;

    /// <summary>The draws before the measured ones, two jitter cycles, in which FSR's history settles.</summary>
    private const int WarmUpDraws = 36;

    /// <summary>The measured draws: two whole jitter cycles of 18 phases.</summary>
    private const int MeasuredDraws = 36;

    /// <summary>The side of the square of output pixels around the source whose flicker counts.</summary>
    private const int FlickerBox = 15;

    /// <summary>
    /// The largest step of a smooth region between frames that nobody sees, in levels of 255: the root-mean-square
    /// change of a 5 × 5 box's mean from one frame to the next. The calibration is #125's settled reflector film
    /// (2026-12-01): the user did not see floor steps of 1.4 to 1.8 levels that came back every 3 frames, so the
    /// smaller of the two is the bound. A step on screen is the unit that the tests measure, so no conversion from
    /// linear light enters the bound: the capture is the tone-mapped, display-encoded 8-bit picture that the user sees.
    /// </summary>
    private const double VisibleStep = 1.4;

    /// <summary>
    /// The ring of output pixels whose steps count as the halo's: from 5 to 30 px from the source's center. Inside 5 px
    /// lies the source's own image, which FSR draws (the flicker test covers it); beyond 30 px the halo is too faint to
    /// step by a level.
    /// </summary>
    private const int RingInner = 5,
        RingOuter = 30;

    /// <summary>
    /// The most draws after a lamp switches off in place until its halo on screen is within <see cref="VisibleStep"/>
    /// of the dark scene's, at render scale 2/3. No sample sees a lamp that is off, so each draw after the switch is a
    /// dark draw. It mixes no light into the history at weight 1/18, so the history keeps 17/18 of its light a draw. On
    /// screen, after the tone curve, the halo goes from 96 levels over the dark scene in the first draw to 70 in the
    /// eighth. The draw whose dark count passes the dark limit, 9, half the 18 phases, drops the history, and the halo
    /// goes in that draw. The count goes on from the draws before the switch that missed the bulb, so the drop comes 1
    /// to 10 draws after the switch: at most 0.17 s at 60 Hz. In this take the draw before the switch missed the bulb,
    /// and the halo is gone from the ninth draw on (2026-12-14).
    /// </summary>
    private const int SwitchOffDraws = 10;

    /// <summary>
    /// The draws after an open lamp switches on in place until its halo on screen is within <see cref="VisibleStep"/>
    /// of the settled lamp's, and the least share of the settled halo energy that its first lit draw shows. Measured
    /// 2026-12-14: 34 draws and 102 %. The history starts afresh at the switch, so its first draw is that draw's light,
    /// and one jitter cycle later it holds the cycle's exact mean. The settled lamp's history weighs its recent phases
    /// more, and the two differ on screen by 1.3 to 2.2 levels until the start's weight fades. The history before the
    /// age weight (round 3) took 37 draws and showed 45 % of the halo energy in the first draw.
    /// </summary>
    private const int SwitchOnDraws = 34;

    private const double SwitchOnFirstShare = 0.8;

    /// <summary>
    /// How far the halo energy one jitter cycle after a cut may lie from the settled mean, as a share of that mean.
    /// </summary>
    private const double CutMeanShare = 0.01;

    /// <summary>
    /// Issue #6's bound on the halo's energy at rest: no draw departs from the mean over two jitter cycles by more than
    /// this share of it. Only the native control meets it (departures of 0.0 %); the history's rows lock their measured
    /// departure instead (<see cref="CagedBulbResidualEnergy"/>).
    /// </summary>
    private const double HaloEnergyShare = 0.01;

    /// <summary>
    /// The largest pixel flicker around a source that nobody sees, in levels of 255: the native control flickers by 0.5
    /// levels (the output's dither), and the same shapes just under white flicker under FSR by 0.7 to 1.4 levels.
    /// </summary>
    private const double VisibleFlicker = 2;

    /// <summary>
    /// Regression bounds on what bloom's source history leaves of the worst cases under FSR (issue #6): sources of
    /// radiance 1,000 that no sample sees in most of the 18 phases. The steps and the flicker are in levels of 255, the
    /// energy is the largest departure of the halo's energy from its mean over two cycles, as a share of that mean
    /// (<see cref="HaloEnergyShare"/>). A history of weight 1/18 holds a mean of the phases, but each draw still moves
    /// that mean by 1/18 of the difference between its own light and the mean, and for these sources that difference is
    /// many times the mean. Without the history, main's halo steps by 105 levels for the caged bulb, 62 for the tiny
    /// emitter and 153 for the thin strip, and the tiny emitter and the thin strip flicker by 31 and 78 levels. Each
    /// bound is the history's worst reading over the seeds 0, 37, 101, 211 and 503 of <see cref="NoisePhases"/>, which
    /// move the jitter's phases, plus one population standard deviation of the five, rounded up to 0.01 levels or
    /// 0.01 % (2026-12-14):
    /// <list type="bullet">
    /// <item>Caged bulb, step: 2.92, 2.92, 2.90, 2.92 and 2.86; deviation 0.02.</item>
    /// <item>Tiny emitter, step: 3.02, 3.04, 2.80, 3.05 and 2.93; deviation 0.09.</item>
    /// <item>Thin strip, step: 4.98, 4.95, 4.97, 4.86 and 4.89; deviation 0.05.</item>
    /// <item>Tiny emitter, flicker: 2.04, 2.05, 2.05, 2.04 and 2.05; deviation 0.01.</item>
    /// <item>Thin strip, flicker: 3.51, 3.51, 3.53, 3.52 and 3.51; deviation 0.01.</item>
    /// <item>Caged bulb, energy: 7.68, 7.69, 7.63, 7.68 and 7.65 %; deviation 0.02 %.</item>
    /// <item>Tiny emitter, energy: 16.96, 17.17, 16.92, 16.95 and 16.96 %; deviation 0.09 %.</item>
    /// <item>Thin strip, energy: 12.40, 12.48, 12.39, 12.48 and 12.41 %; deviation 0.04 %.</item>
    /// </list>
    /// A weight of 1/72 would bring the steps under <see cref="VisibleStep"/>, but a settled history would then follow
    /// a change of its light, as a change of exposure, four times as slowly: 64 % in 1.2 s.
    /// </summary>
    private const double CagedBulbResidualStep = 2.95,
        TinyEmitterResidualStep = 3.15,
        ThinStripResidualStep = 5.03,
        TinyEmitterResidualFlicker = 2.06,
        ThinStripResidualFlicker = 3.54,
        CagedBulbResidualEnergy = 0.0772,
        TinyEmitterResidualEnergy = 0.1727,
        ThinStripResidualEnergy = 0.1252;

    /// <summary>
    /// Regression bounds, in levels of 255, on the halo's step between frames of the same sources as they move right
    /// over a still backdrop at 2 (slow) and 4 (fast) output pixels a draw, on a ring that moves with them, by the rule
    /// of the bounds at rest (2026-12-14):
    /// <list type="bullet">
    /// <item>Caged bulb, slow: 3.21, 3.02, 3.52, 2.99 and 3.55; deviation 0.24.</item>
    /// <item>Caged bulb, fast: 3.32, 3.20, 2.99, 3.07 and 2.99; deviation 0.13.</item>
    /// <item>Tiny emitter, slow: 27.54, 3.42, 3.17, 3.46 and 3.14; deviation 9.70.</item>
    /// <item>Tiny emitter, fast: 3.45, 24.08, 3.40, 23.83 and 3.48; deviation 10.05.</item>
    /// </list>
    /// No sample sees the tiny emitter, half a render pixel square, in 13 draws in a row at some phases of its path,
    /// more than the dark limit of 9 draws, so its halo goes out and comes back in one step of 24 to 28 levels. The
    /// history before it kept a moving source's light (round 3) stepped by 48, 70, 66 and 56 levels at seed 0.
    /// </summary>
    private const double CagedBulbSlowResidualStep = 3.79,
        CagedBulbFastResidualStep = 3.45,
        TinyEmitterSlowResidualStep = 37.24,
        TinyEmitterFastResidualStep = 34.13;

    /// <summary>
    /// How far the light of the halo below a source near the top edge may lie from that of the same source at the
    /// image's center, as a share of the latter, and how much more its mean step between draws may be, as a share of
    /// its light.
    /// </summary>
    private const double EdgeEnergyShare = 0.05,
        EdgePulseSlack = 0.01;

    /// <summary>The kinds of small bright source.</summary>
    public enum Shape
    {
        /// <summary>
        /// A bulb 1.5 render pixels square behind a cage of three dark bars, each 0.3 render pixels wide.
        /// </summary>
        CagedBulb,

        /// <summary>An open emitter half a render pixel square.</summary>
        TinyEmitter,

        /// <summary>An open strip 0.3 render pixels wide and 6 tall, as a filament seen from afar.</summary>
        ThinStrip,

        /// <summary>An open lamp 3 render pixels square, which every draw samples.</summary>
        OpenLamp,

        /// <summary>
        /// The rim terminal's sconce as its take draws it at render scale 2/3 (scene dump of frame 100, 2026-12-14):
        /// a lamp face 4 render pixels wide and 6 tall, whose middle 2 by 4 holds 2/3 of the rim's radiance, in front of
        /// a housing 8 by 10 that glows at <see cref="HousingRadiance"/>.
        /// </summary>
        HousedLamp,
    }

    /// <summary>
    /// The radiance of the housing of <see cref="Shape.HousedLamp"/>, against the lamp face's <see cref="BulbRadiance"/>.
    /// The take's sconce has a face of 33 to 50 and a housing of 0.1 to 0.5 in the HDR image, at +4.61 stops: 1,215
    /// and up to 12 after exposure, so the housing passes the bloom's threshold of 1 but holds about 1/150 of the face.
    /// </summary>
    private const float HousingRadiance = 8;

    [Theory]
    [InlineData(Shape.CagedBulb)]
    [InlineData(Shape.TinyEmitter)]
    [InlineData(Shape.ThinStrip)]
    public void ASmallSourceFarBrighterThanWhiteKeepsItsHaloStillOnScreenAtRestWithoutJitter(Shape shape) =>
        NoisePhases.Read(seed =>
            HaloAtRest(shape: shape, temporal: false, step: VisibleStep, energy: HaloEnergyShare, seed: seed)
        );

    [Theory]
    [InlineData(Shape.CagedBulb, CagedBulbResidualStep, CagedBulbResidualEnergy)]
    [InlineData(Shape.TinyEmitter, TinyEmitterResidualStep, TinyEmitterResidualEnergy)]
    [InlineData(Shape.ThinStrip, ThinStripResidualStep, ThinStripResidualEnergy)]
    public void TheSourceHistoryHoldsTheHaloOfASourceThatNoSampleSeesInMostPhasesAtItsMeasuredResidual(
        Shape shape,
        double step,
        double energy
    ) => NoisePhases.Read(seed => HaloAtRest(shape: shape, temporal: true, step: step, energy: energy, seed: seed));

    /// <summary>
    /// The halo of <paramref name="shape"/> at rest over two jitter cycles after two: the largest step of a box on its
    /// ring between frames must stay under <paramref name="step"/> levels of 255, and the largest departure of the
    /// halo's energy from its mean over the two cycles under the share <paramref name="energy"/> of that mean. Returns
    /// the step.
    /// </summary>
    private double HaloAtRest(Shape shape, bool temporal, double step, double energy, int seed)
    {
        VulkanRenderer renderer = Headless(temporal, seed);
        try
        {
            var stage = new Stage(renderer);
            var frames = new List<Capture>();
            var energies = new List<double>();
            for (int draw = 0; draw < WarmUpDraws + MeasuredDraws; draw++)
            {
                Capture image = Gpu.RenderAndCapture(
                    renderer: renderer,
                    snapshot: stage.Scene(shape: shape, draw: draw),
                    name: "subpixel-halo"
                );
                if (draw < WarmUpDraws)
                    continue;
                frames.Add(image);
                energies.Add(HaloEnergy(renderer.ReadGlowLevel(0)));
            }

            double largest = LargestHaloStep(frames);
            double mean = energies.Average();
            double departure = energies.Max(e => Math.Abs(e / mean - 1));
            output.WriteLine(
                $"{shape}, temporal {temporal}, seed {seed}: largest halo step {largest:F2} levels; "
                    + $"halo energy {mean:G4}, largest departure from its mean {departure:P2}, by draw "
                    + string.Join(" ", energies.Select(e => (e / mean).ToString("F2")))
            );
            mean.Should().BePositive("the source glows");
            largest
                .Should()
                .BeLessThan(step, "the source and the eye are at rest, so the halo on screen does not step");
            departure
                .Should()
                .BeLessThan(energy, "the source and the eye are at rest, so the halo's energy stays still");
            return largest;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void ASmallLampInALitHousingKeepsItsHaloAsStillAsABareCagedBulb() =>
        NoisePhases.Read(seed =>
        {
            HaloAtRest(
                shape: Shape.HousedLamp,
                temporal: true,
                step: CagedBulbResidualStep,
                energy: CagedBulbResidualEnergy,
                seed: seed
            );
            return PixelFlickerAtRest(shape: Shape.HousedLamp, temporal: true, bound: VisibleFlicker, seed: seed);
        });

    [Theory]
    [InlineData(Shape.CagedBulb, false)]
    [InlineData(Shape.CagedBulb, true)]
    [InlineData(Shape.TinyEmitter, false)]
    [InlineData(Shape.ThinStrip, false)]
    public void ASmallSourceFarBrighterThanWhiteDoesNotFlickerOnScreenAtRest(Shape shape, bool temporal) =>
        NoisePhases.Read(seed =>
            PixelFlickerAtRest(shape: shape, temporal: temporal, bound: VisibleFlicker, seed: seed)
        );

    [Theory]
    [InlineData(Shape.TinyEmitter, TinyEmitterResidualFlicker)]
    [InlineData(Shape.ThinStrip, ThinStripResidualFlicker)]
    public void TheSourceHistoryHoldsThePixelFlickerAroundASourceThatNoSampleSeesInMostPhasesAtItsMeasuredResidual(
        Shape shape,
        double bound
    ) => NoisePhases.Read(seed => PixelFlickerAtRest(shape: shape, temporal: true, bound: bound, seed: seed));

    private double PixelFlickerAtRest(Shape shape, bool temporal, double bound, int seed)
    {
        VulkanRenderer renderer = Headless(temporal, seed);
        try
        {
            var stage = new Stage(renderer);
            var frames = new List<Capture>();
            for (int draw = 0; draw < WarmUpDraws + MeasuredDraws; draw++)
            {
                Capture image = Gpu.RenderAndCapture(
                    renderer: renderer,
                    snapshot: stage.Scene(shape: shape, draw: draw),
                    name: "subpixel-flicker"
                );
                if (draw >= WarmUpDraws)
                    frames.Add(image);
            }

            // Each pixel's root-mean-square deviation from its own mean over the frames, in 8-bit levels, averaged
            // over the box.
            var flickers = new List<double>();
            for (int y = Height / 2 - FlickerBox / 2; y <= Height / 2 + FlickerBox / 2; y++)
            for (int x = Width / 2 - FlickerBox / 2; x <= Width / 2 + FlickerBox / 2; x++)
            {
                double[] levels = [.. frames.Select(frame => 255.0 * frame.Luma(x, y))];
                double mean = levels.Average();
                flickers.Add(Math.Sqrt(levels.Average(level => (level - mean) * (level - mean))));
            }

            double flicker = flickers.Average();
            output.WriteLine(
                $"{shape}, temporal {temporal}, seed {seed}: pixel flicker {flicker:F2} levels, "
                    + $"largest {flickers.Max():F2}"
            );
            // Measured on 2026-12-13: single pixels of the shapes just under white flicker under FSR by up to 12
            // levels, FSR's own response to detail under a render pixel. A plain wall of the rim terminal's take
            // flickers by 1.1 levels.
            flicker
                .Should()
                .BeLessThan(
                    bound,
                    "the source and the eye are at rest, so the picture around the source does not pulse"
                );
            return flicker;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [InlineData(6, 16, 48, 24)]
    [InlineData(1, 36, 10, 8)]
    public void ABrightSourceThatMovesUnderJitterLeavesNoHaloWhereItWas(int step, int draws, int distance, int side)
    {
        VulkanRenderer renderer = Headless(temporal: true);
        try
        {
            var stage = new Stage(renderer);
            // The lamp moves step output pixels a draw to the right and reaches the center in the last draw. The halo
            // is measured in squares of side px, distance px behind it and as far ahead of it. At 1 px a draw the lamp
            // moves slower than the 1.25 px by which round 3's speed test let a still surface's draw keep its light.
            for (int draw = 0; draw < draws; draw++)
                Gpu.RenderAndCapture(
                    renderer: renderer,
                    snapshot: stage.Scene(shape: Shape.OpenLamp, draw: draw, offsetPixels: (draw - (draws - 1)) * step),
                    name: "moving-subpixel-source"
                );
            float[] glow = renderer.ReadGlowLevel(0);
            double behind = BoxEnergy(level0: glow, centerX: Width / 2 - distance, centerY: Height / 2, side: side);
            double ahead = BoxEnergy(level0: glow, centerX: Width / 2 + distance, centerY: Height / 2, side: side);
            output.WriteLine($"Halo {distance} px behind the source {behind:G4}, ahead of it {ahead:G4}");
            behind
                .Should()
                .BeLessThan(1.1 * ahead, "the halo of a moving source is the halo of where it is, with no trail");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [InlineData(Shape.TinyEmitter, 2, TinyEmitterSlowResidualStep)]
    [InlineData(Shape.TinyEmitter, 4, TinyEmitterFastResidualStep)]
    [InlineData(Shape.CagedBulb, 2, CagedBulbSlowResidualStep)]
    [InlineData(Shape.CagedBulb, 4, CagedBulbFastResidualStep)]
    public void ASmallSourceThatMovesUnderAStillCameraStepsNoMoreThanTheHistorysMeasuredResidual(
        Shape shape,
        int step,
        double bound
    ) => NoisePhases.Read(seed => HaloStepMoving(shape: shape, step: step, bound: bound, seed: seed));

    private double HaloStepMoving(Shape shape, int step, double bound, int seed)
    {
        // The source moves step output pixels a draw to the right over a still backdrop, so a draw that misses it
        // finds the backdrop's motion under it. The halo's step between frames is measured on a ring that moves with
        // the source.
        VulkanRenderer renderer = Headless(temporal: true, seed: seed);
        try
        {
            var stage = new Stage(renderer);
            var frames = new List<Capture>();
            var centers = new List<int>();
            const int draws = WarmUpDraws + MeasuredDraws;
            for (int draw = 0; draw < draws; draw++)
            {
                int offset = step * (draw - draws / 2);
                Capture image = Gpu.RenderAndCapture(
                    renderer: renderer,
                    snapshot: stage.Scene(shape: shape, draw: draw, offsetPixels: offset),
                    name: "moving-small-source"
                );
                if (draw < WarmUpDraws)
                    continue;
                frames.Add(image);
                centers.Add(Width / 2 + offset);
            }

            double largest = LargestStepAround(frames, centers);
            output.WriteLine($"{shape} at {step} px a draw, seed {seed}: largest halo step {largest:F2} levels");
            largest
                .Should()
                .BeLessThan(bound, "the history keeps the halo of a small source that moves with that source");
            return largest;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void ALampsGlintThatSlidesOverAStillGlossyPlaneLeavesNoHaloWhereItWas()
    {
        // A lamp moves right between the eye and a glossy plane, and its glint on the plane moves 4 px a draw and
        // reaches the center in the last draw. The motion target holds the plane's motion, zero, not the glint's. The
        // halo is measured as the moving lamp's in ABrightSourceThatMovesUnderJitterLeavesNoHaloWhereItWas.
        const int step = 4,
            draws = 24,
            distance = 48,
            side = 24;
        VulkanRenderer renderer = Headless(temporal: true);
        try
        {
            var stage = new Stage(renderer);
            for (int draw = 0; draw < draws; draw++)
                Gpu.RenderAndCapture(
                    renderer: renderer,
                    snapshot: stage.Glint(draw: draw, glintPixels: (draw - (draws - 1)) * step),
                    name: "sliding-glint"
                );
            float[] glow = renderer.ReadGlowLevel(0);
            double behind = BoxEnergy(level0: glow, centerX: Width / 2 - distance, centerY: Height / 2, side: side);
            double ahead = BoxEnergy(level0: glow, centerX: Width / 2 + distance, centerY: Height / 2, side: side);
            double middle = BoxEnergy(level0: glow, centerX: Width / 2, centerY: Height / 2, side: side);
            output.WriteLine(
                $"Glint halo {distance} px behind it {behind:G4}, ahead of it {ahead:G4}, at its center {middle:G4}"
            );
            middle.Should().BePositive("the glint glows");
            behind
                .Should()
                .BeLessThan(1.1 * ahead, "the halo of a sliding glint is the halo of where it is, with no trail");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [InlineData(6f, 90f, 31, 2 / 3f)]
    [InlineData(1f, 240f, 33, 2 / 3f)]
    [InlineData(1f, 240f, 33, 0.5f)]
    public void ALampThatLeavesTheScreenUnderAMovingCameraLeavesNoGlowAlongTheEdge(
        float step,
        float start,
        int gone,
        float renderScale
    )
    {
        // The scene rises step output pixels a draw, as under a camera that tilts down, and the lamp starts start px
        // above the image's center. Draw gone is the first that holds none of the lamp: 6 px a draw from 90 px gives
        // draw 31, and 1 px a draw from 240 px gives draw 33 (main shows the lamp's last row in draw 32, 45 levels
        // over the dark take, and 0.1 levels in draw 33). The same take with the lamp dark gives the edge as it is
        // without the lamp. Before the bloom history dropped dark light near the edge at once, the slow row kept a
        // glow of 185 levels that took 10 draws to fall under the bound (issue #6). At render scale 0.5 the jitter
        // cycle has 32 phases, and a rule tuned to 2/3 would not hold there.
        const int draws = 48,
            band = 16;
        List<Capture> lit = Rising(lit: true),
            dark = Rising(lit: false);

        double[] differences =
        [
            .. Enumerable.Range(0, draws).Select(draw => LargestBandDifference(lit[draw], dark[draw], band: band)),
        ];
        output.WriteLine(
            $"Largest difference along the top edge by draw from draw {gone - 8} on; "
                + $"the lamp is gone from draw {gone}: "
                + string.Join(" ", differences.Skip(gone - 8).Select(d => d.ToString("F1")))
        );
        differences = differences[gone..];
        differences
            .Max()
            .Should()
            .BeLessThan(VisibleStep, "a lamp that has left the screen leaves no glow along the edge that it crossed");

        List<Capture> Rising(bool lit)
        {
            VulkanRenderer renderer = Headless(temporal: true, renderScale: renderScale);
            try
            {
                var stage = new Stage(renderer);
                return
                [
                    .. Enumerable
                        .Range(0, draws)
                        .Select(draw =>
                            Gpu.RenderAndCapture(
                                renderer: renderer,
                                snapshot: stage.Scene(
                                    shape: Shape.OpenLamp,
                                    draw: draw,
                                    lit: lit,
                                    risePixels: start + step * draw
                                ),
                                name: "rising-lamp"
                            )
                        ),
                ];
            }
            finally
            {
                Gpu.DisposeAndAssertClean(renderer);
            }
        }
    }

    [Theory]
    [InlineData(Shape.CagedBulb, 4)]
    [InlineData(Shape.CagedBulb, 7)]
    [InlineData(Shape.CagedBulb, 10)]
    [InlineData(Shape.TinyEmitter, 4)]
    [InlineData(Shape.TinyEmitter, 7)]
    [InlineData(Shape.TinyEmitter, 10)]
    public void ASmallSourceNearTheTopEdgeGlowsAndStaysAsStillAsAtTheCenter(Shape shape, int rowFromTop)
    {
        // The same source at rest near the image's center and rowFromTop px below the top edge, under FSR at 2/3.
        // The two rows differ by a whole number of 6 output pixels, 4 render pixels and 3 texels of level 0, so the
        // jitter's samples and the level's texels fall on both sources alike. The measure is the bloom's source
        // history, level 0 before the up chain, around the source. The up chain's levels clamp at the edge, which adds
        // light near it whatever the history holds.
        int centerRow = rowFromTop + 6 * ((Height / 2 - rowFromTop) / 6);
        (double centerEnergy, double centerPulse) = HistoryAtRest(shape: shape, rowFromTop: centerRow);
        (double edgeEnergy, double edgePulse) = HistoryAtRest(shape: shape, rowFromTop: rowFromTop);
        output.WriteLine(
            $"{shape} {rowFromTop} px from the top edge: history energy {edgeEnergy:G4} against "
                + $"{centerEnergy:G4} at the center ({edgeEnergy / centerEnergy:P1}); mean step between draws "
                + $"{edgePulse:P2} against {centerPulse:P2}"
        );
        (edgeEnergy / centerEnergy)
            .Should()
            .BeInRange(1 - EdgeEnergyShare, 1 + EdgeEnergyShare, "a source near the edge glows as one at the center");
        edgePulse
            .Should()
            .BeLessThan(centerPulse + EdgePulseSlack, "a source near the edge pulses no more than one at the center");
    }

    /// <summary>
    /// The light of the source history around a source at rest <paramref name="rowFromTop"/> px below the top edge
    /// (<see cref="EnergyAround"/>): its mean over two jitter cycles after two, and the mean step between draws as a
    /// share of that mean.
    /// </summary>
    private static (double Energy, double Pulse) HistoryAtRest(Shape shape, int rowFromTop)
    {
        VulkanRenderer renderer = Headless(temporal: true);
        try
        {
            var stage = new Stage(renderer);
            var energies = new List<double>();
            for (int draw = 0; draw < WarmUpDraws + MeasuredDraws; draw++)
            {
                Gpu.RenderAndCapture(
                    renderer: renderer,
                    snapshot: stage.Scene(shape: shape, draw: draw, risePixels: Height / 2 - rowFromTop),
                    name: "subpixel-near-edge"
                );
                if (draw >= WarmUpDraws)
                    energies.Add(EnergyAround(renderer.ReadGlowHistory(), centerX: Width / 2, centerY: rowFromTop));
            }

            double mean = energies.Average();
            return (mean, energies.Zip(energies.Skip(1), (a, b) => Math.Abs(b - a)).Average() / mean);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void ALampThatANearerPillarHidesAsTheCameraMovesLeavesNoHaloOverThePillar()
    {
        // The camera moves left, so the scene moves right by its parallax: the caged bulb, 3 m away, 2 px a draw, the
        // backdrop twice as far 1 px, and a dark pillar 80 px wide and half as far 4 px. The pillar's right edge
        // reaches the bulb's place in draw hidden and moves over it by 2 px a draw, so from the next draw on it covers
        // the whole bulb, which ends 1.6 px right of that place. In that draw FSR's own history still shows the bulb
        // over the pillar's edge, 18 levels over the dark take on main too, so the halo counts from draw hidden + 2.
        // The same take with the bulb dark gives the scene without its light.
        const int draws = 56,
            hidden = 40,
            measured = 12,
            speed = 2;
        List<Capture> lit = Passing(lit: true),
            dark = Passing(lit: false);
        double[] differences =
        [
            .. Enumerable
                .Range(hidden - 4, measured + 6)
                .Select(draw =>
                    LargestRingDifference(
                        frame: lit[draw],
                        reference: dark[draw],
                        centerX: Width / 2 + (int)Bulb(draw),
                        centerY: Height / 2
                    )
                ),
        ];
        output.WriteLine(
            $"Largest difference around the bulb by draw from draw {hidden - 4} on; the pillar covers it from draw "
                + $"{hidden + 1}: "
                + string.Join(" ", differences.Select(d => d.ToString("F1")))
        );
        differences
            .Skip(6)
            .Max()
            .Should()
            .BeLessThan(VisibleStep, "a lamp that a pillar hides leaves no halo over the pillar");

        float Bulb(int draw) => speed * (draw - 48);

        List<Capture> Passing(bool lit)
        {
            VulkanRenderer renderer = Headless(temporal: true);
            try
            {
                var stage = new Stage(renderer);
                return
                [
                    .. Enumerable
                        .Range(0, draws)
                        .Select(draw =>
                            Gpu.RenderAndCapture(
                                renderer: renderer,
                                snapshot: stage.Scene(
                                    shape: Shape.CagedBulb,
                                    draw: draw,
                                    offsetPixels: Bulb(draw),
                                    lit: lit,
                                    backdropPixels: Bulb(draw) / 2,
                                    pillarEdgePixels: Bulb(draw) + speed * (draw - hidden)
                                ),
                                name: "hidden-bulb"
                            )
                        ),
                ];
            }
            finally
            {
                Gpu.DisposeAndAssertClean(renderer);
            }
        }
    }

    [Fact]
    public void ALampThatSwitchesOnInPlaceShowsItsHaloInItsFirstDraw()
    {
        // The open lamp is dark for two jitter cycles and lit from then on. A second take has it lit from the start:
        // each draw is compared with the draw of the same number there, which has the same jitter phase.
        const int draws = WarmUpDraws + MeasuredDraws;
        List<(Capture Image, double Energy)> switched = Take(switchOn: WarmUpDraws),
            settled = Take(switchOn: 0);
        double[] differences =
        [
            .. Enumerable
                .Range(WarmUpDraws, MeasuredDraws)
                .Select(draw => LargestRingDifference(switched[draw].Image, settled[draw].Image)),
        ];
        int within = differences.Length - differences.Reverse().TakeWhile(d => d < VisibleStep).Count() + 1;
        double first = switched[WarmUpDraws].Energy / settled.Skip(WarmUpDraws).Average(draw => draw.Energy);
        output.WriteLine(
            "Largest difference from the settled lamp by draw after the switch: "
                + string.Join(" ", differences.Select(d => d.ToString("F1")))
                + $"; within {VisibleStep} levels from draw {within} on; the first draw's halo energy is "
                + $"{first:P0} of the settled mean"
        );
        first.Should().BeGreaterThan(SwitchOnFirstShare, "a lamp that switches on shows its whole halo at once");
        within
            .Should()
            .BeLessThanOrEqualTo(SwitchOnDraws, "the history of a lamp that switches on holds no light from before");

        List<(Capture Image, double Energy)> Take(int switchOn)
        {
            VulkanRenderer renderer = Headless(temporal: true);
            try
            {
                var stage = new Stage(renderer);
                return
                [
                    .. Enumerable
                        .Range(0, draws)
                        .Select(draw =>
                            (
                                Gpu.RenderAndCapture(
                                    renderer: renderer,
                                    snapshot: stage.Scene(shape: Shape.OpenLamp, draw: draw, lit: draw >= switchOn),
                                    name: "switched-on"
                                ),
                                HaloEnergy(renderer.ReadGlowLevel(0))
                            )
                        ),
                ];
            }
            finally
            {
                Gpu.DisposeAndAssertClean(renderer);
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(37)]
    [InlineData(101)]
    [InlineData(211)]
    [InlineData(503)]
    public void ACutBeforeACagedBulbGivesTheSettledHaloWithinOneJitterCycle(int seed)
    {
        // The caged bulb at rest for four jitter cycles, then a camera cut to the same view and two more cycles. The
        // halo's energy one cycle after the cut is compared with its mean over the last two cycles before it. The seeds
        // are those of NoisePhases, so the cut falls in five different phases.
        const int settle = WarmUpDraws + MeasuredDraws;
        VulkanRenderer renderer = Headless(temporal: true, seed: seed);
        try
        {
            var stage = new Stage(renderer);
            var before = new List<double>();
            var after = new List<double>();
            for (int draw = 0; draw < settle + MeasuredDraws; draw++)
            {
                RenderSnapshot snapshot = stage.Scene(shape: Shape.CagedBulb, draw: draw);
                snapshot.CameraCuts = draw >= settle ? 1 : 0;
                Gpu.RenderAndCapture(renderer: renderer, snapshot: snapshot, name: "cut-caged-bulb");
                (draw < settle ? before : after).Add(HaloEnergy(renderer.ReadGlowLevel(0)));
            }

            // The first draw after the cut that sees the bulb starts the history. The draw a whole cycle of 18 phases
            // later holds each of them with the weight 1/18.
            double mean = before.Skip(WarmUpDraws).Average();
            int first = after.FindIndex(energy => energy > 0);
            double cycle = after[first + MeasuredDraws / 2 - 1] / mean;
            output.WriteLine(
                $"Seed {seed}: halo energy by draw after the cut, as shares of the settled mean {mean:G4}: "
                    + string.Join(" ", after.Select(energy => (energy / mean).ToString("F2")))
                    + $"; one cycle after the first draw that sees the bulb {cycle:F3}"
            );
            Math.Abs(cycle - 1)
                .Should()
                .BeLessThan(
                    CutMeanShare,
                    "one jitter cycle after a cut the history holds the mean of the cycle's phases"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void ACameraCutShowsNoHaloOfTheLastView()
    {
        VulkanRenderer renderer = Headless(temporal: true);
        try
        {
            var stage = new Stage(renderer);
            for (int draw = 0; draw < WarmUpDraws; draw++)
                Gpu.RenderAndCapture(
                    renderer: renderer,
                    snapshot: stage.Scene(shape: Shape.OpenLamp, draw: draw),
                    name: "before-cut"
                );
            double before = HaloEnergy(renderer.ReadGlowLevel(0));

            RenderSnapshot cut = stage.Scene(shape: Shape.OpenLamp, draw: WarmUpDraws, offsetPixels: Width);
            cut.CameraCuts++;
            Gpu.RenderAndCapture(renderer: renderer, snapshot: cut, name: "after-cut");
            double after = HaloEnergy(renderer.ReadGlowLevel(0));

            output.WriteLine($"Halo energy before the cut {before:G4}, after it {after:G4}");
            after.Should().BeLessThan(1e-3 * before, "the new view holds no source where the last view's stood");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void ALampSwitchedOffInPlaceLosesItsHaloWithinAFewDraws()
    {
        VulkanRenderer renderer = Headless(temporal: true);
        try
        {
            var stage = new Stage(renderer);
            for (int draw = 0; draw < WarmUpDraws; draw++)
                Gpu.RenderAndCapture(
                    renderer: renderer,
                    snapshot: stage.Scene(shape: Shape.CagedBulb, draw: draw),
                    name: "lit"
                );
            var dark = new List<Capture>();
            for (int draw = WarmUpDraws; draw < WarmUpDraws + 2 * MeasuredDraws; draw++)
                dark.Add(
                    Gpu.RenderAndCapture(
                        renderer: renderer,
                        snapshot: stage.Scene(shape: Shape.CagedBulb, draw: draw, lit: false),
                        name: "switched-off"
                    )
                );

            // Each draw is compared with the draw of the same jitter phase two whole cycles later, which stands for the
            // dark scene: FSR draws the dark cage a little differently in each phase.
            double[] differences =
            [
                .. Enumerable
                    .Range(0, MeasuredDraws)
                    .Select(draw => LargestRingDifference(dark[draw], dark[draw + MeasuredDraws])),
            ];
            int within = differences.Length - differences.Reverse().TakeWhile(d => d < VisibleStep).Count() + 1;
            output.WriteLine(
                "Largest difference from the dark scene by draw after the switch: "
                    + string.Join(" ", differences.Select(d => d.ToString("F1")))
                    + $"; within {VisibleStep} levels from draw {within} on"
            );
            within
                .Should()
                .BeLessThanOrEqualTo(
                    SwitchOffDraws,
                    "the halo of a lamp that goes out fades by 1/18 a draw and goes when its dark count passes 9"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The largest root-mean-square step between consecutive <paramref name="frames"/> of the mean of a 5 × 5 box
    /// around a pixel of the halo's ring (<see cref="BoxLuma"/>), in levels of 255.
    /// </summary>
    private static double LargestHaloStep(List<Capture> frames) =>
        LargestStepAround(frames, [.. frames.Select(_ => Width / 2)]);

    /// <summary>
    /// The largest root-mean-square step between consecutive <paramref name="frames"/> of the mean of a 5 × 5 box
    /// (<see cref="BoxLuma"/>) at a pixel from <see cref="RingInner"/> to <see cref="RingOuter"/> px from the source,
    /// in levels of 255. In frame i the source's center is at column <paramref name="centersX"/>[i] of the middle row,
    /// so the ring moves with it.
    /// </summary>
    private static double LargestStepAround(List<Capture> frames, List<int> centersX)
    {
        double largest = 0;
        for (int dy = -RingOuter; dy <= RingOuter; dy++)
        for (int dx = -RingOuter; dx <= RingOuter; dx++)
        {
            if (dx * dx + dy * dy is < RingInner * RingInner or > RingOuter * RingOuter)
                continue;
            double sum = 0;
            for (int i = 1; i < frames.Count; i++)
            {
                double step =
                    255.0
                    * (
                        BoxLuma(frames[i], centersX[i] + dx, Height / 2 + dy)
                        - BoxLuma(frames[i - 1], centersX[i - 1] + dx, Height / 2 + dy)
                    );
                sum += step * step;
            }

            largest = Math.Max(largest, Math.Sqrt(sum / (frames.Count - 1)));
        }

        return largest;
    }

    /// <summary>
    /// The largest difference between two pictures of the mean of a 5 × 5 box around a pixel of the halo's ring
    /// (<see cref="BoxLuma"/>), in levels of 255.
    /// </summary>
    private static double LargestRingDifference(Capture frame, Capture reference) =>
        LargestRingDifference(frame: frame, reference: reference, centerX: Width / 2, centerY: Height / 2);

    /// <summary>
    /// <see cref="LargestRingDifference(Capture, Capture)"/> around (<paramref name="centerX"/>,
    /// <paramref name="centerY"/>).
    /// </summary>
    private static double LargestRingDifference(Capture frame, Capture reference, int centerX, int centerY) =>
        Ring(centerX, centerY)
            .Max(pixel => 255.0 * Math.Abs(BoxLuma(frame, pixel.X, pixel.Y) - BoxLuma(reference, pixel.X, pixel.Y)));

    /// <summary>
    /// The largest difference between two pictures of the mean of a 5 × 5 box (<see cref="BoxLuma"/>) around a pixel
    /// of the top <paramref name="band"/> rows within 60 px of the image's center column, in levels of 255.
    /// </summary>
    private static double LargestBandDifference(Capture frame, Capture reference, int band)
    {
        double largest = 0;
        for (int y = 2; y < band; y++)
        for (int x = Width / 2 - 60; x <= Width / 2 + 60; x++)
            largest = Math.Max(largest, 255.0 * Math.Abs(BoxLuma(frame, x, y) - BoxLuma(reference, x, y)));
        return largest;
    }

    /// <summary>
    /// The mean luma of the 5 × 5 box around a pixel. The halo is smooth over the box, and the box averages out the
    /// output's dither, which moves each pixel by up to one level up or down in each draw.
    /// </summary>
    private static double BoxLuma(Capture frame, int x, int y)
    {
        double sum = 0;
        for (int dy = -2; dy <= 2; dy++)
        for (int dx = -2; dx <= 2; dx++)
            sum += frame.Luma(x + dx, y + dy);
        return sum / 25;
    }

    /// <summary>
    /// The output pixels from <see cref="RingInner"/> to <see cref="RingOuter"/> px from (<paramref name="centerX"/>,
    /// <paramref name="centerY"/>) whose 5 × 5 box lies on screen.
    /// </summary>
    private static IEnumerable<(int X, int Y)> Ring(int centerX, int centerY)
    {
        for (int y = Math.Max(2, centerY - RingOuter); y <= Math.Min(Height - 3, centerY + RingOuter); y++)
        for (int x = Math.Max(2, centerX - RingOuter); x <= Math.Min(Width - 3, centerX + RingOuter); x++)
        {
            int dx = x - centerX,
                dy = y - centerY;
            if (dx * dx + dy * dy is >= RingInner * RingInner and <= RingOuter * RingOuter)
                yield return (x, y);
        }
    }

    /// <summary>
    /// The light of the texels of level 0 within <see cref="RingOuter"/> output pixels of (<paramref name="centerX"/>,
    /// <paramref name="centerY"/>) on screen: the summed Rec. 709 luminance, times the 4 output pixels of each texel.
    /// </summary>
    private static double EnergyAround(float[] level0, int centerX, int centerY)
    {
        int width = (Width + 1) / 2;
        double sum = 0;
        for (int y = Math.Max(0, (centerY - RingOuter) / 2); y <= (centerY + RingOuter) / 2; y++)
        for (int x = (centerX - RingOuter) / 2; x <= (centerX + RingOuter) / 2; x++)
        {
            int i = 4 * (y * width + x);
            sum += 4 * (0.2126 * level0[i] + 0.7152 * level0[i + 1] + 0.0722 * level0[i + 2]);
        }

        return sum;
    }

    /// <summary>
    /// A renderer under a fixed exposure of 0 stops with the default bloom, under FSR at <paramref name="renderScale"/>
    /// or native, at the noise seed <paramref name="seed"/> (<see cref="NoisePhases"/>).
    /// </summary>
    private static VulkanRenderer Headless(bool temporal, int seed = 0, float renderScale = 2 / 3f) =>
        Gpu.CreateHeadless(
            new()
            {
                NoiseSeed = (uint)seed,
                Validation = true,
                Width = Width,
                Height = Height,
                Impostors = false,
                Bloom = new Bloom(Threshold: 1, Knee: 0.5f, Strength: 0.25f, Levels: 6),
                Exposure = new FixedExposure(0),
                Upscaling = temporal ? new Fsr3Upscaling(new FixedRenderScale(renderScale), 0) : new NoUpscaling(),
            }
        );

    /// <summary>
    /// The halo's light around the center, before the strength, outside the source's 6 output pixels.
    /// </summary>
    private static double HaloEnergy(float[] level0) =>
        BloomHalo.OutsideEnergy(
            level0: level0,
            outputWidth: Width,
            outputHeight: Height,
            centerX: Width / 2,
            centerY: Height / 2,
            side: 6,
            margin: 2
        );

    /// <summary>
    /// The sum of the Rec. 709 luminance of the texels of level 0 inside a square of <paramref name="side"/> output
    /// pixels around (<paramref name="centerX"/>, <paramref name="centerY"/>), times the 4 output pixels of each texel.
    /// </summary>
    private static double BoxEnergy(float[] level0, int centerX, int centerY, int side)
    {
        int width = (Width + 1) / 2;
        double sum = 0;
        for (int y = (centerY - side / 2) / 2; y < (centerY + side / 2) / 2; y++)
        for (int x = (centerX - side / 2) / 2; x < (centerX + side / 2) / 2; x++)
        {
            int i = 4 * (y * width + x);
            sum += 4 * (0.2126 * level0[i] + 0.7152 * level0[i + 1] + 0.0722 * level0[i + 2]);
        }

        return sum;
    }

    /// <summary>The meshes and materials of the scenes, made once for a renderer.</summary>
    private sealed class Stage(VulkanRenderer renderer)
    {
        /// <summary>
        /// The radiant intensity of the glint's lamp, in W/sr: its glint on the plane passes the bloom's threshold.
        /// </summary>
        private const float GlintIntensity = 100;

        private readonly MeshId plane = renderer.CreateMesh(Primitives.Plane(0.5f));
        private readonly MaterialId glossy = renderer.CreateMaterial(
            new(BaseColor: new(x: 0.02f, y: 0.02f, z: 0.02f, w: 1), Roughness: 0.3f, Reflectance: 0.5f)
        );
        private readonly MaterialId backdrop = Glow(renderer, new Vector3(0.05f));
        private readonly MaterialId bulb = Glow(renderer, new Vector3(BulbRadiance));
        private readonly MaterialId bar = Glow(renderer, Vector3.Zero);
        private readonly MaterialId faceMiddle = Glow(renderer, new Vector3(BulbRadiance * 2 / 3));
        private readonly MaterialId housing = Glow(renderer, new Vector3(HousingRadiance));

        /// <summary>
        /// The scene of <paramref name="shape"/> for draw <paramref name="draw"/>, at 60 draws a second: a dark
        /// backdrop and the source a little off the image's center, moved right by <paramref name="offsetPixels"/>
        /// output pixels. <paramref name="risePixels"/> moves the backdrop and the source up by as many output pixels,
        /// as a camera that tilts down would. <paramref name="backdropPixels"/> moves the backdrop right by as many
        /// output pixels. With <paramref name="pillarEdgePixels"/>, a dark pillar 80 output pixels wide stands at half
        /// the source's distance, with its right edge that many output pixels right of the image's center. An unlit
        /// source is as black as the cage.
        /// </summary>
        public RenderSnapshot Scene(
            Shape shape,
            int draw,
            float offsetPixels = 0,
            bool lit = true,
            float risePixels = 0,
            float backdropPixels = 0,
            float? pillarEdgePixels = null
        )
        {
            MaterialId source = lit ? bulb : bar;
            float tanY = MathF.Tan(Gpu.Fov / 2);
            float outputPixel = 2 * tanY * Width / Height * Depth / Width;
            float renderPixel = 1.5f * outputPixel;
            RenderSnapshot snapshot = Gpu.Snapshot(Vector3.UnitZ, starIrradiance: 0);
            snapshot.Ambient.Intensity = 0;
            snapshot.Time = draw / 60d;
            // The backdrop rises at its own depth by the angle by which the source rises at its depth.
            Add(
                snapshot: snapshot,
                material: backdrop,
                place: new(2 * backdropPixels * outputPixel, 2 * risePixels * outputPixel, -2 * Depth),
                size: new(40),
                entity: 1
            );
            // Off the render pixels' corners, so that no draw's samples fall on the source's edges.
            var center = new Vector3(
                0.3f * renderPixel + offsetPixels * outputPixel,
                0.2f * renderPixel + risePixels * outputPixel,
                -Depth
            );
            switch (shape)
            {
                case Shape.CagedBulb:
                    Add(snapshot: snapshot, material: source, place: center, size: new(1.5f * renderPixel), entity: 2);
                    // The cage stands 5 cm nearer on the line from the eye through the bulb, so that it covers the bulb
                    // alike wherever the bulb stands in the image.
                    Vector3 cage = new(
                        center.X * (Depth - 0.05f) / Depth,
                        center.Y * (Depth - 0.05f) / Depth,
                        center.Z + 0.05f
                    );
                    Vector2 upright = new(0.3f * renderPixel, 4 * renderPixel);
                    Add(
                        snapshot: snapshot,
                        material: bar,
                        place: cage - new Vector3(0.4f * renderPixel, 0, 0),
                        size: upright,
                        entity: 3
                    );
                    Add(
                        snapshot: snapshot,
                        material: bar,
                        place: cage + new Vector3(0.4f * renderPixel, 0, 0),
                        size: upright,
                        entity: 4
                    );
                    Add(
                        snapshot: snapshot,
                        material: bar,
                        place: cage,
                        size: new(4 * renderPixel, 0.3f * renderPixel),
                        entity: 5
                    );
                    break;
                case Shape.TinyEmitter:
                    Add(snapshot: snapshot, material: source, place: center, size: new(0.5f * renderPixel), entity: 2);
                    break;
                case Shape.ThinStrip:
                    Add(
                        snapshot: snapshot,
                        material: source,
                        place: center,
                        size: new(0.3f * renderPixel, 6 * renderPixel),
                        entity: 2
                    );
                    break;
                case Shape.OpenLamp:
                    Add(snapshot: snapshot, material: source, place: center, size: new(3 * renderPixel), entity: 2);
                    break;
                case Shape.HousedLamp:
                    // Each part stands 1 cm nearer than the one behind it, on the line from the eye through the face.
                    Add(
                        snapshot: snapshot,
                        material: housing,
                        place: center * (Depth + 0.02f) / Depth,
                        size: new(8 * renderPixel, 10 * renderPixel),
                        entity: 3
                    );
                    Add(
                        snapshot: snapshot,
                        material: source,
                        place: center * (Depth + 0.01f) / Depth,
                        size: new(4 * renderPixel, 6 * renderPixel),
                        entity: 2
                    );
                    Add(
                        snapshot: snapshot,
                        material: lit ? faceMiddle : bar,
                        place: center,
                        size: new(2 * renderPixel, 4 * renderPixel),
                        entity: 4
                    );
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(shape));
            }

            if (pillarEdgePixels is float edge)
                Add(
                    snapshot: snapshot,
                    material: bar,
                    place: new((edge - 40) * outputPixel / 2, 0, -Depth / 2),
                    size: new(80 * outputPixel / 2, Height * outputPixel),
                    entity: 6
                );

            return snapshot;
        }

        /// <summary>
        /// The glint scene for draw <paramref name="draw"/>: a dark glossy plane at the source's distance, facing the
        /// eye, and a point lamp 1 m ahead of the eye whose glint on the plane stands <paramref name="glintPixels"/>
        /// output pixels right of the image's center. The glint lies where the line from the eye to the lamp's mirror
        /// image, 5 m away, meets the plane, at 3/5 of the lamp's offset.
        /// </summary>
        public RenderSnapshot Glint(int draw, float glintPixels)
        {
            float tanY = MathF.Tan(Gpu.Fov / 2);
            float outputPixel = 2 * tanY * Width / Height * Depth / Width;
            RenderSnapshot snapshot = Gpu.Snapshot(Vector3.UnitZ, starIrradiance: 0);
            snapshot.Ambient.Intensity = 0;
            snapshot.Time = draw / 60d;
            Add(snapshot: snapshot, material: glossy, place: new(0, 0, -Depth), size: new(40), entity: 1);
            snapshot.Lights.Add(
                Gpu.Lamp(
                    position: new(glintPixels * outputPixel * 5 / 3, 0, -1),
                    color: Vector3.One,
                    intensity: GlintIntensity,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            return snapshot;
        }

        /// <summary>
        /// A rectangle of <paramref name="size"/> m facing the eye, as entity <paramref name="entity"/>.
        /// </summary>
        private void Add(RenderSnapshot snapshot, MaterialId material, Vector3 place, Vector2 size, uint entity) =>
            snapshot.Instances.Add(
                Gpu.Instance(
                    mesh: plane,
                    material: material,
                    position: place,
                    scale: new(size.X, 1, size.Y),
                    chainDepth: TestChains.CamerasFrame,
                    rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2),
                    radius: MathF.Max(size.X, size.Y),
                    entity: entity
                )
            );
    }
}
