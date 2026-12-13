using System.Numerics;

namespace Tertius.Rendering.Tests;

public sealed partial class AccumulatorRenderTests
{
    /// <summary>
    /// The reflections' spread box (ARCHITECTURE.md, "The reflections' spread box"): the slow history blends the filtered
    /// sample, and the clamp holds it within a few standard deviations of that sample, which the spread of the sample's
    /// rays gives. The sample pass gives every sample the spread <see cref="SamplePass.Spread"/>.
    /// </summary>
    // It clears TERTIUS_SPECULAR_HISTORY, which the tests beside it set.
    [Collection(ProcessEnvironmentCollection.Name)]
    public sealed class SpreadBoxHistory
    {
        /// <summary>A glossy receiver, below the trace's top roughness: its rays' samples take the spread box.</summary>
        private const float Glossy = 0.2f;

        [Fact]
        public void AStepThatTheRaysSpreadExplainsKeepsTheReflectionsLength() =>
            WithSpreadBox(
                (renderer, sample, scene) =>
                {
                    sample.Spread = 1;
                    sample.Value = Vector4.One;
                    renderer.Render(scene, 1);
                    Continue(renderer, scene, frames: 19);
                    sample.Value = new(new Vector3(1.2f), 1);

                    Continue(renderer, scene, frames: 1);

                    (Vector3 light, float length) = CenterOf(renderer, sample, part: 0);
                    length.Should().Be(21, "the step lies inside the box that the rays' spread gives");
                    light.X.Should().BeApproximately(1 + 0.2f / 21, 1e-5f);
                }
            );

        [Fact]
        public void AStepPastTheRaysSpreadCutsTheReflectionsLengthToTheFastCap() =>
            WithSpreadBox(
                (renderer, sample, scene) =>
                {
                    sample.Spread = 0.01f;
                    sample.Value = Vector4.One;
                    renderer.Render(scene, 1);
                    Continue(renderer, scene, frames: 19);
                    sample.Value = new(new Vector3(2), 1);

                    Continue(renderer, scene, frames: 1);

                    (Vector3 light, float length) = CenterOf(renderer, sample, part: 0);
                    length
                        .Should()
                        .Be(SignalParameters.Specular(0).FastCap + 1, "the cut keeps the fast cap, then blends");
                    // The filter's 9 taps count as one independent sample, so the box reaches 1.5 spreads of the samples,
                    // and the clamp moves the history half of the way to its edge. The blend then steps toward the sample.
                    float Blended(float history) => history + (2 - history) / length;
                    light
                        .X.Should()
                        .BeInRange(
                            Blended(1 + 0.5f * (1 - 1.5f * 0.01f)),
                            Blended(1.5f),
                            "the clamp moved the history half of the way to the step's edge of the box"
                        );
                }
            );

        [Fact]
        public void ANewHistoryTakesTheHalfPullInItsFirstFrames() =>
            WithSpreadBox(
                (renderer, sample, scene) =>
                {
                    // A new history holds no light from before its first frame, so a full pull would only move its few
                    // samples onto the box's noisy centre (#300).
                    sample.Spread = 0.01f;
                    sample.Value = Vector4.One;
                    renderer.Render(scene, 1);
                    sample.Value = new(new Vector3(2), 1);

                    Continue(renderer, scene, frames: 1);

                    (Vector3 light, float length) = CenterOf(renderer, sample, part: 0);
                    length.Should().Be(2, "this is the second frame of a new history");
                    (float least, float most) = StepAfterAHalfPull(length);
                    light.X.Should().BeInRange(least, most, "the clamp moved the history half of the way into the box");
                }
            );

        [Fact]
        public void AHoldThatAMovedHitStartedTakesTheFullPullAfterTheHit() =>
            WithSpreadBox(
                (renderer, sample, scene) =>
                {
                    // The history held a moved surface's light before the hit, and reprojection can bring that light back
                    // in the frames after it. So the full pull lasts for the whole hold (#300).
                    sample.Spread = 0.01f;
                    sample.Value = Vector4.One;
                    renderer.Render(scene, 1);
                    Continue(renderer, scene, frames: 19);
                    sample.HitMoved = true;
                    Continue(renderer, scene, frames: 1);
                    sample.HitMoved = false;
                    sample.Value = new(new Vector3(2), 1);

                    Continue(renderer, scene, frames: 1);

                    (Vector3 light, float length) = CenterOf(renderer, sample, part: 0);
                    length.Should().Be(2, "the hold keeps the frames since the hit");
                    light
                        .X.Should()
                        .BeGreaterThan(
                            StepAfterAHalfPull(length).Most,
                            "the clamp moved the history all the way to the step's edge of the box"
                        );
                }
            );

        /// <summary>
        /// The range of the slow history after a step from 1 to 2 past a box of 1.5 spreads of 0.01, when the clamp moves
        /// the history half of the way into the box and the blend at <paramref name="length"/> then steps toward the sample.
        /// </summary>
        private static (float Least, float Most) StepAfterAHalfPull(float length)
        {
            float Blended(float history) => history + (2 - history) / length;
            return (Blended(1 + 0.5f * (1 - 1.5f * 0.01f)), Blended(1.5f));
        }

        [Fact]
        public void TheSpreadBoxRunsNoShortHistoryFix() =>
            WithSpreadBox(
                (renderer, sample, scene) =>
                {
                    // Under the narrow box, the fix of a first frame spreads a bright sample over its 3 × 3 neighbors.
                    // The spread box's filter weighs only samples near the centre's light where the rays have no spread,
                    // so a lone bright sample stays in its pixel.
                    sample.Samples = (column, row) =>
                        new Vector4(new Vector3(column == Width / 2 && row == Height / 2 ? 81 : 0), 1);

                    renderer.Render(scene, 1);

                    float[] history = HistoryOf(renderer, sample, part: 0);
                    history[4 * (Height / 2 * Width + Width / 2)].Should().Be(81);
                    history[4 * (Height / 2 * Width + Width / 2 + 1)].Should().Be(0);
                }
            );

        [Fact]
        public void ARecentLightCodeCutsToFullRateFramesAHistoryThatTheClampKeeps() =>
            WithSpreadBox(
                (renderer, sample, scene) =>
                {
                    // The light doubles inside the box that the rays' spread gives, so the clamp keeps every history. The
                    // top left pixel of each block brings the light code 3, and the block's light evidence then cuts every
                    // history of the block to FullRateFrames in the spatial dispatch.
                    sample.Spread = 4;
                    sample.Value = Vector4.One;
                    renderer.Render(scene, 1);
                    Continue(renderer, scene, frames: 30);
                    static bool Witness(int pixel) => pixel % Width % 8 == 0 && pixel / Width % 8 == 0;
                    sample.Value = new(new Vector3(2), 1);
                    sample.AgeCodes = (column, row) => (ushort)(Witness(row * Width + column) ? 3 : 0);

                    Continue(renderer, scene, frames: 1);

                    float[] lengths = LengthsOf(renderer, sample);
                    Enumerable
                        .Range(0, lengths.Length)
                        .Where(pixel => !Witness(pixel))
                        .Select(pixel => lengths[pixel])
                        .Should()
                        .OnlyContain(
                            length => length == FullRateFrames,
                            "light evidence cuts every reflection of its block"
                        );
                }
            );

        [Theory]
        [InlineData(true, 1.2f, 2)]
        [InlineData(false, 1, 1)]
        public void OnlyAPixelThatTracesRaysFiltersItsSample(bool traced, float least, float most) =>
            WithSpreadBox(
                (renderer, sample, scene) =>
                {
                    // The samples alternate between 1 and 2 by column, and the center pixel's is 1. The filter mixes in
                    // its neighbors' 2. A pixel too rough for the trace has no rays, and keeps its own sample.
                    sample.Spread = 1;
                    sample.Traced = traced;
                    sample.Samples = (column, _) => new(new Vector3(1 + column % 2), 1);

                    renderer.Render(scene, 1);

                    CenterOf(renderer, sample, part: 0).Light.X.Should().BeInRange(least, most);
                }
            );

        [Fact]
        public void TheNoiseHistoryFallsWithinAFewFramesWhenTheRaysSpreadFallsUnderAMovingEye() =>
            WithSpreadBox(
                (renderer, sample, scene) =>
                {
                    // A lamp's reflection slides past the pixel as the eye turns: the rays' spread was wide for 40
                    // frames, then falls. A history that fell over NoiseFrames frames still held 0.88 of the wide spread
                    // 8 frames later, and the box kept the lamp's light in a streak behind it.
                    sample.Spread = 1;
                    sample.Value = Vector4.One;
                    renderer.Render(scene, 1);
                    Continue(renderer, scene, frames: 39);
                    sample.Spread = 0.01f;

                    Turn(renderer, scene, frames: 8);

                    NoiseAtCenter(renderer, sample)
                        .Should()
                        .BeLessThan(0.5f, "the noise history falls within a few frames");
                }
            );

        [Fact]
        public void InAStillViewTheNoiseHistoryFallsMoreSlowlyThanUnderAMovingEye() =>
            WithSpreadBox(
                (renderer, sample, scene) =>
                {
                    // A still view's noise is stationary: a lamp's glossy tail holds sparse sparkles that a 3 x 3
                    // filter misses for a few frames, and a history that fell as fast as under a moving eye let the
                    // box clamp the tail's light dark in shards (#284, still frames at roughness 0.2: 37 shard
                    // pixels, against 11 at half the fall).
                    sample.Spread = 1;
                    sample.Value = Vector4.One;
                    renderer.Render(scene, 1);
                    Continue(renderer, scene, frames: 39);
                    sample.Spread = 0.01f;

                    Continue(renderer, scene, frames: 8);

                    NoiseAtCenter(renderer, sample)
                        .Should()
                        .BeGreaterThan(0.5f, "a still view keeps more of its noise history than a moving one");
                }
            );

        /// <summary>
        /// Draws <paramref name="frames"/> frames of <paramref name="scene"/>, each one tick after the last, while the eye
        /// turns to its left by 1.5 render pixels per frame, so that every pixel's history place moves by more than a pixel.
        /// </summary>
        private static void Turn(VulkanRenderer renderer, RenderSnapshot scene, int frames)
        {
            var step = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1.5f * Gpu.Fov / Height);
            for (int frame = 0; frame < frames; frame++)
            {
                scene.Camera.PreviousRotation = scene.Camera.Rotation;
                scene.Camera.Rotation = Quaternion.Normalize(step * scene.Camera.Rotation);
                scene.Time += Tick;
                renderer.Render(scene, 1f);
            }
        }

        [Fact]
        public void TheFilteredLightOfALoneBrightRayFadesWithDistanceFromIt() =>
            WithSpreadBox(
                (renderer, sample, scene) =>
                {
                    // A sparkle: one pixel's ray hit a lamp, so its rays' spread is wide, and the edge stop passes it in
                    // every tap of the square. Under equal weights the filter copied it at the same strength to every
                    // pixel whose taps reach it, and made a square with hard edges.
                    sample.Spread = 100;
                    sample.Samples = (column, row) =>
                        new Vector4(new Vector3(column == Width / 2 && row == Height / 2 ? 81 : 0), 1);

                    renderer.Render(scene, 1);

                    float[] history = HistoryOf(renderer, sample, part: 0);
                    float LightAt(int x, int y) => history[4 * ((Height / 2 + y) * Width + Width / 2 + x)];
                    LightAt(1, 0)
                        .Should()
                        .BeGreaterThan(1.5f * LightAt(1, 1), "the sparkle's light fades with distance");
                    LightAt(1, 1).Should().BeGreaterThan(0, "the filter reaches the diagonal neighbor");
                    LightAt(2, 0).Should().Be(0, "the filter reaches 1 pixel at every roughness");
                }
            );

        [Theory]
        [InlineData(null, 0.25f)]
        [InlineData("original", 0.15f)]
        public void OnlyTheSpreadBoxTriesTheReflectedPlaceUpToTheTracesTopRoughness(string? mode, float below)
        {
            // The spread box blends the reflected place over the whole ray band, with a share that falls to 0 at 0.3.
            // The narrow box of the original control chooses one place per pixel, and it keeps main's band below the
            // probes' hand-over.
            string? previous = Environment.GetEnvironmentVariable("TERTIUS_SPECULAR_HISTORY");
            VulkanRenderer? renderer = null;
            try
            {
                Environment.SetEnvironmentVariable("TERTIUS_SPECULAR_HISTORY", mode);
                renderer = Gpu.Headless(width: Width, height: Height, screenTrace: ScreenTrace.Default);

                renderer
                    .ScreenTraceImages.Specular.Parameters.ReflectedPlaceBelow.Should()
                    .BeApproximately(below, 1e-6f);
            }
            finally
            {
                Environment.SetEnvironmentVariable("TERTIUS_SPECULAR_HISTORY", previous);
                if (renderer is not null)
                    Gpu.DisposeAndAssertClean(renderer);
            }
        }

        /// <summary>The noise history of the center pixel after the last draw.</summary>
        private static float NoiseAtCenter(VulkanRenderer renderer, SamplePass sample)
        {
            int parity = (int)((renderer.DrawnFrames - 1) & 1);
            float[] noise = renderer.ReadImage(
                sample.Signal.NoiseHistory(part: 0, parity: parity)
                    ?? throw new InvalidOperationException("The reflections keep the spread box.")
            );
            return noise[2 * (Height / 2 * Width + Width / 2)];
        }

        [Theory]
        [InlineData(1e-30f)]
        [InlineData(1e30f)]
        public void TheSpreadBoxKeepsThePhysicalSpreadOfVerySmallAndLargeSamples(float radiance) =>
            WithSpreadBox(
                (renderer, sample, scene) =>
                {
                    // The square of 1e30 overflows a float, and the square of 1e-30 is below its least normal value. The
                    // noise history holds the samples' spread, smoothed over time, which is the radiance here.
                    sample.Spread = radiance;
                    sample.Samples = (column, row) => new(new Vector3(radiance * (1 + (column + row) % 2)), 1);
                    renderer.Render(scene, 1);
                    Continue(renderer, scene, frames: 8);

                    float[] slow = HistoryOf(renderer, sample, part: 0);
                    slow.Should().OnlyContain(value => float.IsFinite(value));
                    CenterOf(renderer, sample, 0).Light.X.Should().BeInRange(radiance * 0.99f, radiance * 2.01f);
                    NoiseAtCenter(renderer, sample).Should().BeApproximately(radiance, radiance * 1e-4f);
                }
            );

        /// <summary>Runs <paramref name="action"/> on a glossy receiver's reflections under the default history.</summary>
        private static void WithSpreadBox(Action<VulkanRenderer, SamplePass, RenderSnapshot> action)
        {
            string? previous = Environment.GetEnvironmentVariable("TERTIUS_SPECULAR_HISTORY");
            VulkanRenderer? renderer = null;
            try
            {
                Environment.SetEnvironmentVariable("TERTIUS_SPECULAR_HISTORY", null);
                (VulkanRenderer created, SamplePass sample, RenderSnapshot scene) = Accumulating(
                    parameters: SignalParameters.Specular(0),
                    roughness: Glossy
                );
                renderer = created;
                action(renderer, sample, scene);
            }
            finally
            {
                Environment.SetEnvironmentVariable("TERTIUS_SPECULAR_HISTORY", previous);
                if (renderer is not null)
                    Gpu.DisposeAndAssertClean(renderer);
            }
        }
    }
}
