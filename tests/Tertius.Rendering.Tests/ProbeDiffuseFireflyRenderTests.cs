using System.Numerics;
using Tertius.Testing;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Diffuse screen probes must stay calm under high-contrast sunlit patches during forward camera motion and on
/// isolated thin geometry under bright overhead lamps, while preserving diffuse energy under uniform skies and small
/// bright openings (issue #417).
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ProbeDiffuseFireflyRenderTests(ITestOutputHelper output)
{
    private const int TestWidth = 640;
    private const int TestHeight = 360;

    /// <summary>
    /// Moving across a dim matte cabin floor revealing fresh floor history under small ~500x sunlit wall patches must
    /// not flash large multi-tile firefly spots across freshly revealed floor rows, with or without steering and
    /// guiding (#417).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWalkOverADimInteriorFloorUnderASmallSunlitPatchShowsNoGiantFireflySpots(bool steeringAndGuiding)
    {
        (float maxD2Ratio, float p95D2Ratio, float floorMean) = MeasureSunlitFloorWalk(steeringAndGuiding);
        output.WriteLine(
            $"sunlit floor walk (steer+guide={steeringAndGuiding}): floorMean={floorMean:F4}, maxD2/mean={maxD2Ratio:F3}, p95D2/mean={p95D2Ratio:F3}"
        );
        floorMean.Should().BeGreaterThan(0.005f, "the dim cabin floor receives indirect light");
        maxD2Ratio
            .Should()
            .BeLessThanOrEqualTo(
                0.50f,
                "beside-room sparkle weighting in harmonics must stop lone sunlit ray hits from flashing giant spots on the floor"
            );
        p95D2Ratio
            .Should()
            .BeLessThanOrEqualTo(
                0.20f,
                "freshly revealed lower-floor patches must remain temporally calm during motion"
            );
    }

    /// <summary>
    /// A thin horizontal bar standing isolated in depth from background walls under bright overhead lamps must not
    /// flash bright white spikes from merged 2 x 2 block or low-PDF guided rays (#417).
    /// </summary>
    [Fact]
    public void AnIsolatedThinHorizontalBarUnderBrightOverheadLampsShowsNoWhiteFlashSpikes()
    {
        (float maxSpikeRatio, float maxJumpRatio, float medianLuma) = MeasureIsolatedThinBar();
        output.WriteLine(
            $"isolated thin bar: median={medianLuma:F4}, maxVal/median={maxSpikeRatio:F3}, maxD1/median={maxJumpRatio:F3}"
        );
        medianLuma.Should().BeGreaterThan(0.01f, "the isolated yellow bar receives indirect cabin light");
        maxSpikeRatio
            .Should()
            .BeLessThanOrEqualTo(
                1.60f,
                "bounding merged-block and low-PDF spikes must prevent isolated thin surfaces from flashing white"
            );
        maxJumpRatio
            .Should()
            .BeLessThanOrEqualTo(
                0.60f,
                "consecutive frames on the isolated thin bar must stay free of large flash jumps"
            );
    }

    /// <summary>
    /// Under sparkle weighting and spike bounding, a matte diffuse floor under a uniform sky keeps full diffuse energy
    /// within 3% (#417).
    /// </summary>
    [Fact]
    public void AUniformSkyKeepsFullDiffuseEnergyUnderSparkleWeighting()
    {
        const float uniformSky = 1.0f;
        float skyLevel = MeasureUniformSkyFloor(uniformSky);
        output.WriteLine($"uniform sky diffuse level: {skyLevel:F4} (expected {uniformSky:F4})");
        skyLevel
            .Should()
            .BeApproximately(uniformSky, 0.03f * uniformSky, "a uniform sky must keep full diffuse energy");
    }

    /// <summary>
    /// Under sparkle weighting and spike bounding, a matte floor lit by a small bright opening scales linearly with the
    /// opening's radiance within 3% (#417).
    /// </summary>
    [Fact]
    public void ASmallBrightOpeningScalesLinearlyInDiffuseLightUnderSparkleWeighting()
    {
        const float dimPanel = 0.4f;
        const float brightPanel = 40.0f;
        float dimLevel = MeasureOpeningFloor(dimPanel);
        float brightLevel = MeasureOpeningFloor(brightPanel);
        float linearity = brightLevel / brightPanel / MathF.Max(dimLevel / dimPanel, 1e-6f);
        output.WriteLine(
            $"opening linearity: dim={dimLevel / dimPanel:F4}/unit, bright={brightLevel / brightPanel:F4}/unit, ratio={linearity:F4}"
        );
        linearity
            .Should()
            .BeInRange(0.97f, 1.03f, "a genuine small bright opening must scale linearly with its radiance");
    }

    private static VulkanRenderer CreateRenderer(float exposureStops) =>
        Gpu.Headless(
            width: TestWidth,
            height: TestHeight,
            exposure: new FixedExposure(exposureStops),
            upscaling: new NoUpscaling(),
            environmentMap: new NoEnvironmentMap(),
            screenTrace: new NoScreenTrace(),
            screenProbes: true
        );

    private static (float MaxD2Ratio, float P95D2Ratio, float FloorMean) MeasureSunlitFloorWalk(bool steeringAndGuiding)
    {
        VulkanRenderer renderer = CreateRenderer(exposureStops: 3.0f);
        try
        {
            renderer.ScreenProbeCacheBounces = false;
            renderer.ScreenProbeSteering = steeringAndGuiding;
            renderer.ScreenProbeGuiding = steeringAndGuiding;
            RenderSnapshot scene = BuildSunlitCabinScene(renderer);
            Quaternion look = Gpu.PitchDown(25 * MathF.PI / 180);
            scene.Camera.Rotation = look;
            scene.Camera.PreviousRotation = look;

            const int settle = 16;
            const int frames = 44;
            // Moving backward along +z continually reveals fresh floor rows at the bottom edge of the viewport
            // (age = 1..4 frames), directly exposing single-frame diffuse probe harmonics.
            const float step = 0.10f;
            float[][] patchMeans = new float[frames][];

            for (int f = 0; f < settle + frames; f++)
            {
                float z = -8.0f + step * f;
                float prevZ = f == 0 ? z : -8.0f + step * (f - 1);
                scene.Camera.Position = new(0, 0, z);
                scene.Camera.PreviousPosition = new(0, 0, prevZ);
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                if (f >= settle)
                    patchMeans[f - settle] = LowerFloorMacroblockMeans(renderer.ReadHdr());
            }

            return SecondDifferenceStats(patchMeans);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static RenderSnapshot BuildSunlitCabinScene(VulkanRenderer renderer)
    {
        RenderSnapshot scene = Dark();
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId matteWall = renderer.CreateMaterial(
            MaterialDesc.Color(new(x: 0.6f, y: 0.6f, z: 0.6f, w: 1), roughness: 1)
        );
        MaterialId matteFloor = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, roughness: 1));
        MaterialId dimCeiling = Glow(renderer, new(0.05f, 0.05f, 0.05f));
        MaterialId sunlitPatch = Glow(renderer, new(400f, 280f, 150f));

        uint entity = 1;
        void Add(MaterialId mat, Vector3 center, Vector3 size) =>
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: mat,
                    position: center,
                    scale: size,
                    chainDepth: TestChains.CamerasFrame,
                    flags: RenderFlags.CastsShadow,
                    entity: entity++
                )
            );

        // Long dim cabin corridor: matte floor, side walls, back/front walls, dim overhead ceiling fill.
        Add(matteFloor, new(0, FloorHeight - 0.1f, -10), new(6, 0.2f, 36));
        Add(matteWall, new(-3, FloorHeight + 1.5f, -10), new(0.2f, 3.2f, 36));
        Add(matteWall, new(3, FloorHeight + 1.5f, -10), new(0.2f, 3.2f, 36));
        Add(dimCeiling, new(0, FloorHeight + 3.0f, -10), new(6, 0.2f, 36));
        Add(matteWall, new(0, FloorHeight + 1.5f, -28), new(6, 3.2f, 0.2f));
        Add(matteWall, new(0, FloorHeight + 1.5f, 8), new(6, 3.2f, 0.2f));

        // Small high-contrast sunlit wall trims along the aisle (~500x cabin ceiling), each subtending a narrow slit
        // (~0.0005 sr) from the freshly revealed lower floor so lone probe rays hit them intermittently.
        for (int i = 0; i < 6; i++)
        {
            float z = -12.0f + 2.5f * i;
            float side = (i & 1) == 0 ? 2.85f : -2.85f;
            Add(sunlitPatch, new(side, FloorHeight + 1.7f, z), new(0.08f, 0.075f, 0.075f));
        }
        return scene;
    }

    private static float[] LowerFloorMacroblockMeans(float[] rgba)
    {
        const int cols = 8;
        const int rows = 2;
        const int top = TestHeight - 36;
        const int bottom = TestHeight - 4;
        const int left = TestWidth / 6;
        const int right = TestWidth * 5 / 6;
        int cellW = (right - left) / cols;
        int cellH = (bottom - top) / rows;
        float[] means = new float[cols * rows];
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            double sum = 0;
            int count = 0;
            int y0 = top + r * cellH;
            int x0 = left + c * cellW;
            for (int y = y0; y < y0 + cellH; y++)
            for (int x = x0; x < x0 + cellW; x++)
            {
                int at = 4 * (y * TestWidth + x);
                sum += 0.2126 * rgba[at] + 0.7152 * rgba[at + 1] + 0.0722 * rgba[at + 2];
                count++;
            }
            means[r * cols + c] = (float)(sum / count);
        }
        return means;
    }

    private static (float MaxD2Ratio, float P95D2Ratio, float FloorMean) SecondDifferenceStats(float[][] frames)
    {
        int patches = frames[0].Length;
        List<float> d2Values = [with((frames.Length - 2) * patches)];
        double totalSum = 0;
        for (int f = 0; f < frames.Length; f++)
        for (int p = 0; p < patches; p++)
            totalSum += frames[f][p];
        float mean = (float)(totalSum / (frames.Length * patches));

        for (int f = 1; f < frames.Length - 1; f++)
        for (int p = 0; p < patches; p++)
            d2Values.Add(MathF.Abs(frames[f + 1][p] - 2f * frames[f][p] + frames[f - 1][p]));
        d2Values.Sort();
        float maxD2 = d2Values[^1];
        float p95D2 = d2Values[(int)(0.95f * (d2Values.Count - 1))];
        float denom = MathF.Max(mean, 1e-6f);
        return (MaxD2Ratio: maxD2 / denom, P95D2Ratio: p95D2 / denom, FloorMean: mean);
    }

    private static (float MaxSpikeRatio, float MaxJumpRatio, float MedianLuma) MeasureIsolatedThinBar()
    {
        VulkanRenderer renderer = CreateRenderer(exposureStops: 1.0f);
        try
        {
            renderer.ScreenProbeCacheBounces = false;
            renderer.ScreenProbeSteering = true;
            renderer.ScreenProbeGuiding = true;
            RenderSnapshot scene = BuildIsolatedThinBarScene(renderer);

            const int settle = 36;
            const int frames = 60;
            // Bar sits centered vertically at y = 0, z = -1.5 m -> image center row TestHeight / 2.
            const int barX0 = TestWidth / 4;
            const int barX1 = TestWidth * 3 / 4;
            const int barY = TestHeight / 2;
            int barLen = barX1 - barX0;
            float[][] rows = new float[frames][];

            for (int f = 0; f < settle + frames; f++)
            {
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                if (f >= settle)
                {
                    float[] rgba = renderer.ReadHdr();
                    float[] row = new float[barLen];
                    for (int x = 0; x < barLen; x++)
                    {
                        int at = 4 * (barY * TestWidth + barX0 + x);
                        row[x] = 0.2126f * rgba[at] + 0.7152f * rgba[at + 1] + 0.0722f * rgba[at + 2];
                    }
                    rows[f - settle] = row;
                }
            }

            return TemporalSpikeStats(rows);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static (float MaxSpikeRatio, float MaxJumpRatio, float MedianLuma) TemporalSpikeStats(float[][] rows)
    {
        // Measure temporal spike and jump ratios per pixel along the bar so smooth spatial shading under the three
        // lamps is separated from single-frame white flash spikes.
        int frames = rows.Length;
        int barLen = rows[0].Length;
        float[] column = new float[frames];
        float maxSpikeRatio = 0;
        float maxJumpRatio = 0;
        List<float> medians = [with(barLen)];
        for (int x = 0; x < barLen; x++)
        {
            float pixelMax = 0;
            float pixelMaxD1 = 0;
            for (int f = 0; f < frames; f++)
            {
                float v = rows[f][x];
                column[f] = v;
                pixelMax = MathF.Max(pixelMax, v);
                if (f > 0)
                    pixelMaxD1 = MathF.Max(pixelMaxD1, MathF.Abs(v - rows[f - 1][x]));
            }
            Array.Sort(column);
            float pixelMedian = column[frames / 2];
            medians.Add(pixelMedian);
            float denom = MathF.Max(pixelMedian, 1e-6f);
            maxSpikeRatio = MathF.Max(maxSpikeRatio, pixelMax / denom);
            maxJumpRatio = MathF.Max(maxJumpRatio, pixelMaxD1 / denom);
        }
        medians.Sort();
        return (MaxSpikeRatio: maxSpikeRatio, MaxJumpRatio: maxJumpRatio, MedianLuma: medians[medians.Count / 2]);
    }

    private static RenderSnapshot BuildIsolatedThinBarScene(VulkanRenderer renderer)
    {
        RenderSnapshot scene = Gray(0.10f);
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId yellowRail = renderer.CreateMaterial(
            MaterialDesc.Color(new(x: 0.85f, y: 0.68f, z: 0.12f, w: 1), roughness: 0.75f)
        );
        MaterialId darkWall = renderer.CreateMaterial(
            MaterialDesc.Color(new(x: 0.15f, y: 0.15f, z: 0.15f, w: 1), roughness: 1)
        );
        MaterialId overheadLamp = Glow(renderer, new(80f, 80f, 80f));

        uint entity = 1;
        void Add(MaterialId mat, Vector3 center, Vector3 size) =>
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: mat,
                    position: center,
                    scale: size,
                    chainDepth: TestChains.CamerasFrame,
                    flags: RenderFlags.CastsShadow,
                    entity: entity++
                )
            );

        // Far background wall & floor (> 5 m behind the bar so PlaneWidth = 0.02 rejects every background neighbor).
        Add(darkWall, new(0, 0, -7.0f), new(12, 8, 0.2f));
        Add(darkWall, new(0, -3.0f, -3.5f), new(12, 0.2f, 10));
        Add(darkWall, new(0, 3.0f, -3.5f), new(12, 0.2f, 10));

        // Thin horizontal yellow handrail: 2.2 cm tall at z = -1.5 m (~3 render pixels tall), completely isolated in depth.
        Add(yellowRail, new(0, 0, -1.5f), new(2.4f, 0.022f, 0.03f));

        // Bright overhead lamps placed off-axis above the bar so steering and guiding periodically mispredict their cells.
        Add(overheadLamp, new(-1.2f, 2.2f, -1.2f), new(0.28f, 0.08f, 0.28f));
        Add(overheadLamp, new(1.1f, 2.1f, -0.8f), new(0.28f, 0.08f, 0.28f));
        Add(overheadLamp, new(0.1f, 1.8f, 0.6f), new(0.24f, 0.08f, 0.24f));
        return scene;
    }

    private static float MeasureUniformSkyFloor(float sky)
    {
        VulkanRenderer renderer = CreateRenderer(exposureStops: 0.0f);
        try
        {
            renderer.ScreenProbeCacheBounces = false;
            RenderSnapshot scene = Gray(sky);
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, roughness: 1));
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: new(0, -1.05f, 0),
                    scale: new(80, 0.1f, 80),
                    chainDepth: TestChains.CamerasFrame,
                    flags: RenderFlags.CastsShadow,
                    entity: 1
                )
            );
            Quaternion down = Gpu.PitchDown(MathF.PI / 2);
            scene.Camera.Position = new(0, 0.5f, 0);
            scene.Camera.PreviousPosition = scene.Camera.Position;
            scene.Camera.Rotation = down;
            scene.Camera.PreviousRotation = down;

            return MeanCenterLuminance(renderer: renderer, scene: scene, settle: 20, frames: 40);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static float MeasureOpeningFloor(float panelRadiance)
    {
        VulkanRenderer renderer = CreateRenderer(exposureStops: 0.0f);
        try
        {
            renderer.ScreenProbeCacheBounces = false;
            RenderSnapshot scene = Dark();
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, roughness: 1));
            MaterialId panel = Glow(renderer, new(panelRadiance));
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: new(0, -1.05f, -4),
                    scale: new(40, 0.1f, 40),
                    chainDepth: TestChains.CamerasFrame,
                    flags: RenderFlags.CastsShadow,
                    entity: 1
                )
            );
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: panel,
                    position: new(0, 1.5f, -5),
                    scale: new(1.6f, 1.0f, 0.1f),
                    chainDepth: TestChains.CamerasFrame,
                    flags: RenderFlags.CastsShadow,
                    entity: 2
                )
            );
            Quaternion look = Gpu.PitchDown(35 * MathF.PI / 180);
            scene.Camera.Position = new(0, 0.4f, 0);
            scene.Camera.PreviousPosition = scene.Camera.Position;
            scene.Camera.Rotation = look;
            scene.Camera.PreviousRotation = look;

            return MeanCenterLuminance(renderer: renderer, scene: scene, settle: 32, frames: 64);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static float MeanCenterLuminance(VulkanRenderer renderer, RenderSnapshot scene, int settle, int frames)
    {
        for (int f = 0; f < settle; f++)
        {
            scene.Time += FrameHistoryTesting.FilmStep;
            renderer.Render(scene, 1f);
        }
        double sum = 0;
        int samples = 0;
        for (int f = 0; f < frames; f++)
        {
            scene.Time += FrameHistoryTesting.FilmStep;
            renderer.Render(scene, 1f);
            float[] rgba = renderer.ReadHdr();
            for (int y = TestHeight / 2 - 8; y < TestHeight / 2 + 8; y++)
            for (int x = TestWidth / 2 - 8; x < TestWidth / 2 + 8; x++)
            {
                int at = 4 * (y * TestWidth + x);
                sum += 0.2126 * rgba[at] + 0.7152 * rgba[at + 1] + 0.0722 * rgba[at + 2];
                samples++;
            }
        }
        return (float)(sum / samples);
    }
}
