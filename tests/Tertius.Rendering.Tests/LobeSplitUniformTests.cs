using Tertius.Testing;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The check of design B's prototype (#281, lobe_split.glsl): under a uniform sky every direction brings the same light,
/// so the core that the rays carry and the tail that the probes carry must sum to the whole lobe's light: the sky's own
/// light, on a white metal whose compensated albedo is 1. A wrong core share s, a core sampler whose density the tracer or the resolve does
/// not match, or a tail that keeps core samples, each moves the sum off the whole lobe, by a share that changes with the
/// view angle down the floor. The tail reads the sky's light itself here (TERTIUS_LOBE_SPLIT=2): the probes' cells hold a
/// uniform sky only to a few percent, less near the horizon, where a cell holds the floor too, and the check is of the
/// split's arithmetic. The split on the cells is reported beside it.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class LobeSplitUniformTests(ITestOutputHelper output)
{
    /// <summary>The floor's rows, from below the horizon of the eye pitched 15° down to the bottom, in bands of 20.</summary>
    private const int FirstRow = 110,
        BandRows = 20;

    /// <summary>The sky's light, well below the display level of 1 at which the probes' sparkle weight acts.</summary>
    private const float SkyLight = 0.05f;

    private static float[] FloorLight(string kind, float roughness)
    {
        VulkanRenderer renderer = ReflectionEdgeWidthProbes.Renderer(kind, Width, Height);
        try
        {
            RenderSnapshot scene = Gray(SkyLight);
            scene.Camera.Rotation = Gpu.PitchDown(15 * MathF.PI / 180);
            scene.Camera.PreviousRotation = scene.Camera.Rotation;
            scene.Instances.Add(Floor(renderer, Mirror(roughness)));
            for (int still = 0; still < 64; still++)
            {
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
            }
            return renderer.ReadHdr();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static float BandMean(float[] rgba, int top)
    {
        float sum = 0;
        for (int y = top; y < top + BandRows; y++)
        for (int x = 0; x < Width; x++)
            sum += At(rgba, (x, y)).Y;
        return sum / (BandRows * Width);
    }

    [Theory]
    [InlineData(64)]
    [InlineData(97)]
    [InlineData(128)]
    public void UnderAUniformSkyTheSplitsCoreAndTailSumToTheWholeLobesLight(int roughness255)
    {
        float[] rays = FloorLight("rays", roughness255 / 255f);
        float[] split = FloorLight("split-sky", roughness255 / 255f);
        float[] cells = FloorLight("split", roughness255 / 255f);
        float[] current = FloorLight("current", roughness255 / 255f);
        float[] probeRays = FloorLight("probe-rays", roughness255 / 255f);
        float[] probeRayCells = FloorLight("probe-rays-cells", roughness255 / 255f);
        var ratios = new List<float>();
        var probeRayRatios = new List<float>();
        for (int top = FirstRow; top + BandRows <= Height; top += BandRows)
        {
            // Against the whole lobe's rays of the same band: since #284 the band at the horizon reads 1.4 % under the sky for
            // every renderer.
            float ratio = BandMean(split, top) / BandMean(rays, top);
            ratios.Add(ratio);
            float probeRayRatio = BandMean(probeRays, top) / BandMean(rays, top);
            // C's samples near the horizon include cells below the probes' plane, whose rays meet the floor: 1 to 4 % dark
            // in the bands above row 170.
            if (top >= 170)
                probeRayRatios.Add(probeRayRatio);
            string line =
                $"roughness {roughness255 / 255f:F2} rows {top}-{top + BandRows - 1}: split {BandMean(split, top):F4}, rays {BandMean(rays, top):F4}, current {BandMean(current, top):F4}, split on the cells {BandMean(cells, top):F4}, split/rays {ratio:F4}, probe rays (C)/rays {probeRayRatio:F4}, C on the cells' points/rays {BandMean(probeRayCells, top) / BandMean(rays, top):F4}, split/sky {BandMean(split, top) / SkyLight:F4}";
            output.WriteLine(line);
            TestReport.Write(line);
        }
        ratios
            .Should()
            .OnlyContain(r => r >= 0.99f && r <= 1.01f, "the core and the tail together are the whole lobe's light, the rays'");
        probeRayRatios
            .Should()
            .OnlyContain(r => r >= 0.99f && r <= 1.01f, "design C's ratio estimate of the probes' rays gives the sky's light, as the rays do");
    }

    [Theory]
    [InlineData(38)]
    [InlineData(64)]
    [InlineData(97)]
    [InlineData(128)]
    public void UnderAUniformSkyTheCorrectionGivesTheWholeLobesLight(int roughness255)
    {
        float[] rays = FloorLight("rays", roughness255 / 255f);
        float[] correction = FloorLight("correction", roughness255 / 255f);
        float[] current = FloorLight("current", roughness255 / 255f);
        var ratios = new List<float>();
        for (int top = FirstRow; top + BandRows <= Height; top += BandRows)
        {
            float ratio = BandMean(correction, top) / BandMean(rays, top);
            ratios.Add(ratio);
            string line =
                $"roughness {roughness255 / 255f:F2} rows {top}-{top + BandRows - 1}: correction/rays {ratio:F4}, current/rays {BandMean(current, top) / BandMean(rays, top):F4}, correction/sky {BandMean(correction, top) / SkyLight:F4}";
            output.WriteLine(line);
            TestReport.Write(line);
        }
        ratios.Should().OnlyContain(r => r >= 0.99f && r <= 1.01f, "the corrected read gives the whole lobe's light under a uniform sky");
    }
}
