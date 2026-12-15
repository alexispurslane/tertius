using System.Numerics;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Pins variance-gated probe-space SH smoothing (#412): when THE BOX cuts diffuse history on a settled-age matte floor
/// (age at LongCap, diffuse frames cut), spatial blotch and temporal churn drop without adding lag or blurring creases,
/// while calm settled floors, close-lamp pools, and low-roughness mirrors stay untouched and deterministic.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ProbeVarianceGatedShRenderTests(ITestOutputHelper output)
{
    private const int SceneWidth = 960;
    private const int SceneHeight = 540;
    private const int SettlingFrames = 60;
    private const int RampFrames = 36;
    private const int MeasureStart = 10;
    private const int RunningMeanRadius = 2;
    private const float RampPerFrame = -0.07f;
    private const int FloorTop = SceneHeight * 2 / 3;
    private const int FloorBottom = SceneHeight - 16;
    private const int FloorLeft = 120;
    private const int FloorRight = SceneWidth - 120;

    /// <summary>
    /// Upper bounds on spatial blotch (antisymmetric 8 x 8 block spread over floor mean) and temporal churn (5-frame
    /// centered relative deviation) during a box-cut diffuse dimming ramp on a settled-age matte floor. On main
    /// a8311f426 across the five seeds, mean blotch is 0.0178 and mean churn is 0.0033.
    /// </summary>
    private const float MaxCutHistoryBlotch = 0.0170f;
    private const float MaxCutHistoryChurn = 0.00315f;
    private const float MaxSettledChurn = 0.0020f;
    private const float MaxCutHistoryFrames = 16f;

    private static VulkanRenderer Demo(int seed) =>
        Gpu.Headless(
            width: SceneWidth,
            height: SceneHeight,
            exposure: new FixedExposure(0),
            upscaling: new NoUpscaling(),
            screenTrace: ScreenTrace.Default,
            screenProbes: true,
            noiseSeed: (uint)seed
        );

    private static RenderSnapshot MatteFloorUnderOpening(VulkanRenderer renderer, Vector3 glow)
    {
        RenderSnapshot scene = Dark();
        scene.Instances.Add(Floor(renderer, MaterialDesc.Color(Vector4.One, roughness: 1)));
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        scene.Instances.Add(
            Block(
                box: box,
                material: Glow(renderer, glow),
                center: new(0, FloorHeight + 2.0f, -8),
                size: new(3.2f, 2.0f, 0.2f)
            )
        );
        AssignEntityIds(scene);
        return scene;
    }

    private static RenderSnapshot MatteFloorWithCloseLamp(VulkanRenderer renderer, Vector3 windowGlow)
    {
        RenderSnapshot scene = MatteFloorUnderOpening(renderer, windowGlow);
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        scene.Instances.Add(
            Block(
                box: box,
                material: Glow(renderer, new(20, 20, 20)),
                center: new(0, FloorHeight + 0.85f, -3.2f),
                size: new(0.45f, 0.1f, 0.45f)
            )
        );
        AssignEntityIds(scene);
        return scene;
    }

    private static RenderSnapshot MatteWallAndDarkFloorCorner(VulkanRenderer renderer, Vector3 glow)
    {
        RenderSnapshot scene = Dark();
        scene.Instances.Add(Floor(renderer, MaterialDesc.Color(new(new Vector3(0.05f), 1f), roughness: 1)));
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        scene.Instances.Add(
            Block(
                box: box,
                material: renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, roughness: 1)),
                center: new(0, FloorHeight + 2.5f, -6.5f),
                size: new(16f, 5f, 0.2f)
            )
        );
        scene.Instances.Add(
            Block(
                box: box,
                material: Glow(renderer, glow),
                center: new(0, FloorHeight + 3.0f, 1.5f),
                size: new(3.2f, 2.0f, 0.2f)
            )
        );
        AssignEntityIds(scene);
        return scene;
    }

    private static RenderSnapshot MirrorFloorBeforeBlock(VulkanRenderer renderer)
    {
        RenderSnapshot scene = Dark();
        scene.Instances.Add(Floor(renderer, Mirror(roughness: 0.1f)));
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        scene.Instances.Add(
            Block(
                box: box,
                material: Glow(renderer, new(8, 8, 8)),
                center: new(0, FloorHeight + 1.0f, -5.0f),
                size: new(1.2f, 1.6f, 0.3f)
            )
        );
        AssignEntityIds(scene);
        return scene;
    }

    private static void AssignEntityIds(RenderSnapshot scene)
    {
        for (int i = 0; i < scene.Instances.Count; i++)
        {
            RenderInstance instance = scene.Instances[i];
            instance.EntityIndex = (uint)(2 + i);
            instance.EntityGeneration = 1;
            scene.Instances[i] = instance;
        }
    }

    private static float[] LuminanceCrop(float[] rgba, int left, int right, int top, int bottom)
    {
        int w = right - left;
        int h = bottom - top;
        float[] luma = new float[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int at = 4 * ((top + y) * SceneWidth + left + x);
            luma[y * w + x] = 0.2126f * rgba[at] + 0.7152f * rgba[at + 1] + 0.0722f * rgba[at + 2];
        }
        return luma;
    }

    private static float MeanCropFrames(float[] frames, int left, int right, int top, int bottom)
    {
        double sum = 0;
        int count = 0;
        for (int y = top; y < bottom; y++)
        for (int x = left; x < right; x++)
        {
            sum += frames[y * SceneWidth + x];
            count++;
        }
        return (float)(sum / Math.Max(count, 1));
    }

    private static (List<float[]> Crops, float MeanDiffuseFrames) FilmRamp(
        int seed,
        Func<VulkanRenderer, Vector3, RenderSnapshot> buildScene,
        int emitterIndex,
        float rampPerFrame,
        int left,
        int right,
        int top,
        int bottom
    )
    {
        VulkanRenderer renderer = Demo(seed);
        try
        {
            Vector3 baseGlow = new(10.0f, 9.5f, 8.5f);
            RenderSnapshot scene = buildScene(renderer, baseGlow);
            List<float[]> crops = [];
            double framesSum = 0;
            int framesCount = 0;
            for (int frame = 0; frame < SettlingFrames + RampFrames; frame++)
            {
                int rampStep = Math.Max(frame - SettlingFrames, 0);
                float scale = rampPerFrame == 0f ? 1f : MathF.Pow(1f + rampPerFrame, rampStep);
                RenderInstance emitter = scene.Instances[emitterIndex];
                emitter.Material = Glow(renderer, baseGlow * scale);
                scene.Instances[emitterIndex] = emitter;
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                if (frame >= SettlingFrames)
                {
                    crops.Add(
                        LuminanceCrop(rgba: renderer.ReadHdr(), left: left, right: right, top: top, bottom: bottom)
                    );
                    if (rampStep >= MeasureStart)
                    {
                        framesSum += MeanCropFrames(
                            frames: renderer.ReadScreenProbeDiffuseFrames(),
                            left: left,
                            right: right,
                            top: top,
                            bottom: bottom
                        );
                        framesCount++;
                    }
                }
            }
            return (crops, (float)(framesSum / Math.Max(framesCount, 1)));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Measures multi-tile spatial blotch across 8 x 8 pixel blocks using left-right antisymmetry on the centered
    /// symmetric opening, normalized by each frame's mean luminance, so true perspective gradients cancel exactly.
    /// </summary>
    private static float MeasureRowDetrendedBlotch(List<float[]> frames, int width, int height)
    {
        int bxCount = width / 8;
        int byCount = height / 8;
        int halfX = bxCount / 2;
        double blotchSum = 0;
        int count = 0;
        for (int f = MeasureStart; f < frames.Count; f++)
        {
            float[] img = frames[f];
            double mean = img.Average();
            if (mean <= 1e-6)
                continue;
            double varSum = 0;
            int blocks = 0;
            for (int by = 0; by < byCount; by++)
            {
                float[] rowBlocks = new float[bxCount];
                for (int bx = 0; bx < bxCount; bx++)
                {
                    double bSum = 0;
                    for (int dy = 0; dy < 8; dy++)
                    for (int dx = 0; dx < 8; dx++)
                        bSum += img[(by * 8 + dy) * width + bx * 8 + dx];
                    rowBlocks[bx] = (float)(bSum / 64.0);
                }
                for (int bx = 0; bx < halfX; bx++)
                {
                    // On a centered symmetric scene, left minus right cancels the smooth shading gradient exactly.
                    double d = (rowBlocks[bx] - rowBlocks[bxCount - 1 - bx]) / Math.Sqrt(2.0);
                    varSum += d * d;
                    blocks++;
                }
            }
            blotchSum += Math.Sqrt(varSum / Math.Max(blocks, 1)) / mean;
            count++;
        }
        return (float)(blotchSum / Math.Max(count, 1));
    }

    private static float MeasureTemporalChurn(List<float[]> frames)
    {
        int pixels = frames[0].Length;
        float[] frameMeans = [.. frames.Select(frame => MathF.Max(frame.Average(), 1e-6f))];
        int start = MeasureStart + RunningMeanRadius;
        int end = frames.Count - RunningMeanRadius;
        int count = end - start;
        double rmsSum = 0;
        for (int p = 0; p < pixels; p++)
        {
            double sq = 0;
            for (int f = start; f < end; f++)
            {
                double mean = 0;
                for (int k = -RunningMeanRadius; k <= RunningMeanRadius; k++)
                    mean += frames[f + k][p] / frameMeans[f + k];
                mean /= 2 * RunningMeanRadius + 1;
                double d = frames[f][p] / frameMeans[f] - mean;
                sq += d * d;
            }
            rmsSum += Math.Sqrt(sq / count);
        }
        return (float)(rmsSum / pixels);
    }

    /// <summary>
    /// On a settled-age matte floor (camera stationary for 60 frames, age at LongCap) whose diffuse history is cut by
    /// THE BOX during a steady brightness ramp, variance-gated SH smoothing must reduce multi-tile spatial blotch and
    /// temporal churn across all five noise seeds without letting the floor lag behind the ramp (#412).
    /// </summary>
    [Fact]
    public void ABoxCutSettledAgeMatteFloorReducesSpatialBlotchAndTemporalChurnAcrossSeeds()
    {
        int w = FloorRight - FloorLeft;
        int h = FloorBottom - FloorTop;
        IReadOnlyList<(int Seed, (float Blotch, float Churn, float Frames, float EndMean) Value)> readings =
            NoisePhases.Read(
                measure: seed =>
                {
                    (List<float[]> crops, float diffuseFrames) = FilmRamp(
                        seed: seed,
                        buildScene: MatteFloorUnderOpening,
                        emitterIndex: 1,
                        rampPerFrame: RampPerFrame,
                        left: FloorLeft,
                        right: FloorRight,
                        top: FloorTop,
                        bottom: FloorBottom
                    );
                    float blotch = MeasureRowDetrendedBlotch(frames: crops, width: w, height: h);
                    float churn = MeasureTemporalChurn(crops);
                    float endMean = crops[^1].Average();
                    output.WriteLine(
                        $"box-cut floor: blotch={blotch:0.0000}, churn={churn:0.0000}, frames={diffuseFrames:F1}, endMean={endMean:0.0000}, seed={seed}"
                    );
                    return (blotch, churn, diffuseFrames, endMean);
                },
                setting: "all"
            );
        foreach ((int seed, (float Blotch, float Churn, float Frames, float EndMean) r) in readings)
        {
            r.Frames.Should()
                .BeLessThanOrEqualTo(
                    MaxCutHistoryFrames,
                    $"the brightness ramp must make THE BOX cut diffuse history well below LongCap (seed {seed})"
                );
            r.EndMean.Should()
                .BeInRange(0.056f, 0.068f, $"the dimming opening must track down without temporal lag (seed {seed})");
        }
        float meanBlotch = readings.Average(entry => entry.Value.Blotch);
        float meanChurn = readings.Average(entry => entry.Value.Churn);
        output.WriteLine($"box-cut floor five-seed mean: blotch={meanBlotch:0.0000}, churn={meanChurn:0.0000}");
        meanBlotch
            .Should()
            .BeLessThanOrEqualTo(
                MaxCutHistoryBlotch,
                "variance-gated SH smoothing must damp multi-tile blotches on box-cut settled-age diffuse surfaces"
            );
        meanChurn
            .Should()
            .BeLessThanOrEqualTo(
                MaxCutHistoryChurn,
                "variance-gated SH smoothing must damp temporal churn on box-cut settled-age diffuse surfaces"
            );
    }

    /// <summary>
    /// On a calm settled matte floor (stationary camera, steady opening), diffuse history stays near LongCap and
    /// temporal churn remains quiet without extra smoothing (#412).
    /// </summary>
    [Fact]
    public void ACalmSettledMatteFloorKeepsFullHistoryAndStaysQuiet()
    {
        (List<float[]> crops, float diffuseFrames) = FilmRamp(
            seed: 0,
            buildScene: MatteFloorUnderOpening,
            emitterIndex: 1,
            rampPerFrame: 0f,
            left: FloorLeft,
            right: FloorRight,
            top: FloorTop,
            bottom: FloorBottom
        );
        float churn = MeasureTemporalChurn(crops);
        output.WriteLine($"calm settled floor: frames={diffuseFrames:F1}, churn={churn:0.0000}");
        diffuseFrames.Should().BeGreaterThanOrEqualTo(47f, "a calm settled floor keeps full LongCap diffuse history");
        churn.Should().BeLessThanOrEqualTo(MaxSettledChurn, "a calm settled floor must not add temporal boil");
    }

    /// <summary>
    /// Under a close bright lamp on a calm settled floor and during a box-cut ramp, luminance edge-stopping and the
    /// calm early-out keep the bright pool crisp above the surrounding floor (#412).
    /// </summary>
    [Fact]
    public void ACloseLampPoolKeepsItsSharpContrastWhenCalmAndDuringAHistoryCut()
    {
        (List<float[]> calm, float calmFrames) = FilmRamp(
            seed: 0,
            buildScene: MatteFloorWithCloseLamp,
            emitterIndex: 1,
            rampPerFrame: 0f,
            left: FloorLeft,
            right: FloorRight,
            top: FloorTop,
            bottom: FloorBottom
        );
        (List<float[]> cut, float cutFrames) = FilmRamp(
            seed: 0,
            buildScene: MatteFloorWithCloseLamp,
            emitterIndex: 1,
            rampPerFrame: RampPerFrame,
            left: FloorLeft,
            right: FloorRight,
            top: FloorTop,
            bottom: FloorBottom
        );
        float calmPeak = TopDecileMean(calm[^1]);
        float calmOuter = BottomHalfMean(calm[^1]);
        float cutPeak = TopDecileMean(cut[^1]);
        float cutOuter = BottomHalfMean(cut[^1]);
        output.WriteLine(
            $"close lamp: calmFrames={calmFrames:F1}, cutFrames={cutFrames:F1}, calmPeak={calmPeak:0.0000}, calmOuter={calmOuter:0.0000}, cutPeak={cutPeak:0.0000}, cutOuter={cutOuter:0.0000}"
        );
        calmFrames.Should().BeGreaterThanOrEqualTo(47f, "the calm close-lamp floor keeps full LongCap history");
        cutFrames
            .Should()
            .BeLessThan(
                36f,
                "the dimming surrounding window must cut diffuse history below LongCap so variance-gated smoothing engages around the close lamp"
            );
        calmPeak
            .Should()
            .BeGreaterThan(2.5f * calmOuter, "the close lamp forms a sharp bright pool over the outer floor");
        cutPeak
            .Should()
            .BeGreaterThan(
                2.5f * cutOuter,
                "luminance edge-stopping must keep the close-lamp pool crisp above the dimmed outer floor during a history cut"
            );
        (cutPeak - cutOuter)
            .Should()
            .BeGreaterThanOrEqualTo(
                0.90f * (calmPeak - calmOuter),
                "variance-gated smoothing must not collapse the close-lamp pool contrast above the surrounding floor"
            );
    }

    /// <summary>
    /// On a settled low-roughness metallic mirror, high relative diffuse noise on a dark diffuse albedo must keep full
    /// diffuse history untouched and leave the sharp specular reflection crisp (#412).
    /// </summary>
    [Fact]
    public void ACalmLowRoughnessMirrorKeepsSharpReflectionAndFullHistory()
    {
        VulkanRenderer renderer = Demo(seed: 0);
        try
        {
            RenderSnapshot scene = MirrorFloorBeforeBlock(renderer);
            for (int frame = 0; frame < SettlingFrames + 12; frame++)
            {
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
            }
            float[] luma = LuminanceCrop(
                rgba: renderer.ReadHdr(),
                left: FloorLeft,
                right: FloorRight,
                top: FloorTop,
                bottom: FloorBottom
            );
            float frames = MeanCropFrames(
                frames: renderer.ReadScreenProbeDiffuseFrames(),
                left: FloorLeft,
                right: FloorRight,
                top: FloorTop,
                bottom: FloorBottom
            );
            float peak = TopDecileMean(luma);
            output.WriteLine($"calm mirror: frames={frames:F1}, peak={peak:0.0000}");
            frames.Should().BeGreaterThanOrEqualTo(46f, "a calm mirror keeps full diffuse history");
            peak.Should().BeGreaterThan(3.0f, "low-roughness mirror reflection stays sharp and bright");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A bright matte wall meeting a dark matte floor at a 90-degree corner under a box-cut brightness ramp keeps a
    /// sharp luminance contrast across the crease because tangent-plane weights stop smoothing across normals (#412).
    /// </summary>
    [Fact]
    public void ABoxCutMatteCornerDoesNotBleedLightAcrossTheCrease()
    {
        (List<float[]> crops, float diffuseFrames) = FilmRamp(
            seed: 0,
            buildScene: MatteWallAndDarkFloorCorner,
            emitterIndex: 2,
            rampPerFrame: RampPerFrame,
            left: FloorLeft,
            right: FloorRight,
            top: 180,
            bottom: SceneHeight - 16
        );
        int w = FloorRight - FloorLeft;
        int h = SceneHeight - 16 - 180;
        float[] last = crops[^1];
        float wallMean = BandMean(crop: last, width: w, y0: 0, y1: h / 3);
        float floorMean = BandMean(crop: last, width: w, y0: h * 2 / 3, y1: h);
        output.WriteLine(
            $"box-cut corner: frames={diffuseFrames:F1}, wallMean={wallMean:0.0000}, floorMean={floorMean:0.0000}"
        );
        diffuseFrames
            .Should()
            .BeLessThanOrEqualTo(
                MaxCutHistoryFrames,
                "the dimming ramp must cut diffuse history so variance-gated smoothing exercises the 90-degree crease"
            );
        wallMean.Should().BeGreaterThan(0.05f, "the white wall receives ramped indirect light");
        (wallMean / MathF.Max(floorMean, 1e-6f))
            .Should()
            .BeGreaterThan(8.0f, "plane edge-stopping must keep the dark floor from brightening across the crease");
    }

    /// <summary>
    /// Repeating a box-cut diffuse ramp with the same noise seed produces bit-identical HDR frames (#412).
    /// </summary>
    [Fact]
    public void VarianceGatedSmoothingIsDeterministicAcrossRepeatedRuns()
    {
        (List<float[]> first, _) = FilmRamp(
            seed: 37,
            buildScene: MatteFloorUnderOpening,
            emitterIndex: 1,
            rampPerFrame: RampPerFrame,
            left: FloorLeft,
            right: FloorRight,
            top: FloorTop,
            bottom: FloorBottom
        );
        (List<float[]> second, _) = FilmRamp(
            seed: 37,
            buildScene: MatteFloorUnderOpening,
            emitterIndex: 1,
            rampPerFrame: RampPerFrame,
            left: FloorLeft,
            right: FloorRight,
            top: FloorTop,
            bottom: FloorBottom
        );
        second[^1]
            .Should()
            .Equal(first[^1], "variance-gated SH smoothing must produce bit-identical results for the same seed");
    }

    private static float TopDecileMean(float[] luma)
    {
        float[] sorted = [.. luma.OrderByDescending(v => v)];
        int count = Math.Max(sorted.Length / 10, 1);
        return sorted.Take(count).Average();
    }

    private static float BottomHalfMean(float[] luma)
    {
        float[] sorted = [.. luma.OrderBy(v => v)];
        return sorted.Take(Math.Max(sorted.Length / 2, 1)).Average();
    }

    private static float BandMean(float[] crop, int width, int y0, int y1)
    {
        double sum = 0;
        int count = 0;
        for (int y = y0; y < y1; y++)
        for (int x = 0; x < width; x++)
        {
            sum += crop[y * width + x];
            count++;
        }
        return (float)(sum / Math.Max(count, 1));
    }
}
