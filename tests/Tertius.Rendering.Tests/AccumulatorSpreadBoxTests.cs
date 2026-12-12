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
        /// <summary>A glossy receiver: the spread box's filter reaches 5 pixels at this roughness.</summary>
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
                    light.X.Should().BeInRange(1.99f, 2, "the clamp moved the history to the step's edge of the box");
                }
            );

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
                    int parity = (int)((renderer.DrawnFrames - 1) & 1);
                    float[] noise = renderer.ReadImage(
                        sample.Signal.NoiseHistory(part: 0, parity: parity)
                            ?? throw new InvalidOperationException("The reflections keep the spread box.")
                    );
                    noise[2 * (Height / 2 * Width + Width / 2)].Should().BeApproximately(radiance, radiance * 1e-4f);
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
