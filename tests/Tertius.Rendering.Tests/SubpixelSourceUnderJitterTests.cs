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
    /// Why the rows under FSR are skipped: they measure issue #6, whose fix turns them green. Bloom reads one jittered
    /// draw and keeps no history, so the halo carries each draw's share of the source.
    /// </summary>
    private const string PulseUnderJitter =
        "Issue #6: the halo of a still source smaller than a render pixel follows FSR's jitter cycle. The fix that "
        + "integrates bloom's source over the cycle turns these rows green.";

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
    }

    [Theory]
    [InlineData(Shape.CagedBulb, false)]
    [InlineData(Shape.CagedBulb, true, Skip = PulseUnderJitter)]
    [InlineData(Shape.TinyEmitter, false)]
    [InlineData(Shape.TinyEmitter, true, Skip = PulseUnderJitter)]
    [InlineData(Shape.ThinStrip, false)]
    [InlineData(Shape.ThinStrip, true, Skip = PulseUnderJitter)]
    public void ASmallSourceFarBrighterThanWhiteKeepsItsHaloEnergyAtRestUnderJitter(Shape shape, bool temporal)
    {
        VulkanRenderer renderer = Headless(temporal);
        try
        {
            var stage = new Stage(renderer);
            var energies = new List<double>();
            for (int draw = 0; draw < WarmUpDraws + MeasuredDraws; draw++)
            {
                Gpu.RenderAndCapture(renderer: renderer, snapshot: stage.Scene(shape, draw), name: "subpixel-halo");
                if (draw >= WarmUpDraws)
                    energies.Add(HaloEnergy(renderer.ReadGlowLevel(0)));
            }

            double mean = energies.Average();
            double range = (energies.Max() - energies.Min()) / mean;
            output.WriteLine(
                $"{shape}, temporal {temporal}: halo energy {mean:G4}, range {range:P2} of the mean, by draw "
                    + string.Join(" ", energies.Select(energy => (energy / mean).ToString("F2")))
            );
            mean.Should().BePositive("the source glows");
            // The native control measured no change at all (2026-12-13). The issue's bar is 1 % of the mean.
            range
                .Should()
                .BeLessThan(
                    0.01,
                    "the source and the eye are at rest, so the light that the halo spreads does not change"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [InlineData(Shape.CagedBulb, false)]
    [InlineData(Shape.CagedBulb, true, Skip = PulseUnderJitter)]
    [InlineData(Shape.TinyEmitter, false)]
    [InlineData(Shape.TinyEmitter, true, Skip = PulseUnderJitter)]
    [InlineData(Shape.ThinStrip, false)]
    [InlineData(Shape.ThinStrip, true, Skip = PulseUnderJitter)]
    public void ASmallSourceFarBrighterThanWhiteDoesNotFlickerOnScreenAtRestUnderJitter(Shape shape, bool temporal)
    {
        VulkanRenderer renderer = Headless(temporal);
        try
        {
            var stage = new Stage(renderer);
            var frames = new List<Capture>();
            for (int draw = 0; draw < WarmUpDraws + MeasuredDraws; draw++)
            {
                Capture image = Gpu.RenderAndCapture(
                    renderer: renderer,
                    snapshot: stage.Scene(shape, draw),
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
                $"{shape}, temporal {temporal}: pixel flicker {flicker:F2} levels, largest {flickers.Max():F2}"
            );
            // Measured on 2026-12-13: the native control flickers by 0.5 levels, the output's dither. Under FSR the
            // same shapes just under white flicker by 0.7 to 1.4 levels, with single pixels up to 12 levels: FSR's own
            // response to detail under a render pixel. A plain wall of the rim terminal's take flickers by 1.1 levels.
            flicker
                .Should()
                .BeLessThan(2, "the source and the eye are at rest, so the picture around the source does not pulse");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void ABrightSourceThatMovesUnderJitterLeavesNoHaloWhereItWas()
    {
        VulkanRenderer renderer = Headless(temporal: true);
        try
        {
            var stage = new Stage(renderer);
            // Six output pixels a draw to the right: the source reaches the center in the last draw, and the halo is
            // measured as far behind it as ahead of it.
            const int step = 6,
                draws = 16,
                distance = 48;
            for (int draw = 0; draw < draws; draw++)
                Gpu.RenderAndCapture(
                    renderer: renderer,
                    snapshot: stage.Scene(shape: Shape.OpenLamp, draw: draw, offsetPixels: (draw - (draws - 1)) * step),
                    name: "moving-subpixel-source"
                );
            float[] glow = renderer.ReadGlowLevel(0);
            double behind = BoxEnergy(level0: glow, centerX: Width / 2 - distance, centerY: Height / 2, side: 24);
            double ahead = BoxEnergy(level0: glow, centerX: Width / 2 + distance, centerY: Height / 2, side: 24);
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
                    snapshot: stage.Scene(Shape.OpenLamp, draw),
                    name: "before-cut"
                );
            double before = HaloEnergy(renderer.ReadGlowLevel(0));

            RenderSnapshot cut = stage.Scene(Shape.OpenLamp, WarmUpDraws, offsetPixels: Width);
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

    /// <summary>
    /// A renderer under a fixed exposure of 0 stops with the default bloom, under FSR at 2/3 or native.
    /// </summary>
    private static VulkanRenderer Headless(bool temporal) =>
        Gpu.CreateHeadless(
            new()
            {
                Validation = true,
                Width = Width,
                Height = Height,
                Impostors = false,
                Bloom = new Bloom(Threshold: 1, Knee: 0.5f, Strength: 0.25f, Levels: 6),
                Exposure = new FixedExposure(0),
                Upscaling = temporal ? new Fsr3Upscaling(new FixedRenderScale(2 / 3f), 0) : new NoUpscaling(),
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
        private readonly MeshId plane = renderer.CreateMesh(Primitives.Plane(0.5f));
        private readonly MaterialId backdrop = Glow(renderer, new Vector3(0.05f));
        private readonly MaterialId bulb = Glow(renderer, new Vector3(BulbRadiance));
        private readonly MaterialId bar = Glow(renderer, Vector3.Zero);

        /// <summary>
        /// The scene of <paramref name="shape"/> for draw <paramref name="draw"/>, at 60 draws a second: a dark
        /// backdrop and the source a little off the image's center, moved right by <paramref name="offsetPixels"/>
        /// output pixels.
        /// </summary>
        public RenderSnapshot Scene(Shape shape, int draw, float offsetPixels = 0)
        {
            float tanY = MathF.Tan(Gpu.Fov / 2);
            float outputPixel = 2 * tanY * Width / Height * Depth / Width;
            float renderPixel = 1.5f * outputPixel;
            RenderSnapshot snapshot = Gpu.Snapshot(Vector3.UnitZ, starIrradiance: 0);
            snapshot.Ambient.Intensity = 0;
            snapshot.Time = draw / 60d;
            Add(snapshot: snapshot, material: backdrop, place: new(0, 0, -2 * Depth), size: new(40), entity: 1);
            // Off the render pixels' corners, so that no draw's samples fall on the source's edges.
            var center = new Vector3(0.3f * renderPixel + offsetPixels * outputPixel, 0.2f * renderPixel, -Depth);
            switch (shape)
            {
                case Shape.CagedBulb:
                    Add(snapshot: snapshot, material: bulb, place: center, size: new(1.5f * renderPixel), entity: 2);
                    Vector3 cage = center + new Vector3(0, 0, 0.05f);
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
                    Add(snapshot: snapshot, material: bulb, place: center, size: new(0.5f * renderPixel), entity: 2);
                    break;
                case Shape.ThinStrip:
                    Add(
                        snapshot: snapshot,
                        material: bulb,
                        place: center,
                        size: new(0.3f * renderPixel, 6 * renderPixel),
                        entity: 2
                    );
                    break;
                case Shape.OpenLamp:
                    Add(snapshot: snapshot, material: bulb, place: center, size: new(3 * renderPixel), entity: 2);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(shape));
            }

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
