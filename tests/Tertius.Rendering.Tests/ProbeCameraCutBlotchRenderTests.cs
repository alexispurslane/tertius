using System.Numerics;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Pins screen-probe stability after a camera cut from a bright exterior view into an indirectly lit cabin (#402):
/// across all five noise seeds, frames 0 to 14 after the cut match the no-cut control in both mean bounce radiance and
/// spatial and temporal quietness without flashing probe blotches, and stay bit-deterministic with zero exterior leak.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ProbeCameraCutBlotchRenderTests(ITestOutputHelper output)
{
    private const int SceneWidth = 960;
    private const int SceneHeight = 540;
    private const int PrerollFrames = 60;
    private const int MeasureFrames = 15;

    // Cabin wall and floor regions in the 960 x 540 interior view, excluding the bright front window opening at top center.
    private static readonly Region WallRegion = new(Left: 24, Right: 240, Top: 160, Bottom: SceneHeight - 24);
    private static readonly Region FloorRegion = new(Left: 260, Right: 720, Top: 300, Bottom: SceneHeight - 24);

    // Upper bounds on the 5-seed cut-vs-nocut mean deviation, p99 blotch, frame-0 mean bias (in 0..255 display levels),
    // mean-subtracted spatial p99 blotch, and 0..14 temporal boil ratio on the indirectly lit cabin left wall and floor.
    private const float MaxCutMeanLevels = 6.0f;
    private const float MaxCutP99Levels = 12.0f;
    private const float MaxSeedCutMeanLevels = 7.5f;
    private const float MaxSeedCutP99Levels = 14.0f;
    private const float MaxSpatialP99OverNocutSpread = 2.0f;
    private const float MaxSpatialP99FloorLevels = 7.0f;
    private const float MaxBoilRatioToNocut = 1.75f;
    private const float MaxFrame0SignedBiasLevels = 6.5f;
    private const float MaxSeedAbsFrame0SignedBiasLevels = 8.0f;

    private readonly record struct Region(int Left, int Right, int Top, int Bottom);

    private readonly record struct CutMetrics(
        float SpreadMean,
        float SpreadP99,
        float CutMean,
        float CutP99,
        float CutSpatialP99,
        float CutBoil,
        float NocutBoil,
        float Frame0Signed,
        float WorstSeedCutMean,
        float WorstSeedCutP99,
        float WorstSeedCutSpatialP99,
        float WorstSeedCutBoil,
        float WorstSeedAbsFrame0Signed
    );

    private static VulkanRenderer Demo(int seed, ExposureSetting exposure) =>
        Gpu.Headless(
            width: SceneWidth,
            height: SceneHeight,
            exposure: exposure,
            upscaling: new Fsr3Upscaling(new FixedRenderScale(2f / 3), 0),
            warmUpFrames: 0,
            screenTrace: ScreenTrace.Default,
            screenProbes: true,
            noiseSeed: (uint)seed
        );

    private static RenderSnapshot CabinAndBrightExterior(VulkanRenderer renderer, Vector3 exteriorGlow)
    {
        RenderSnapshot scene = Dark();
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId wall = renderer.CreateMaterial(
            MaterialDesc.Color(new(x: 0.65f, y: 0.63f, z: 0.60f, w: 1f), roughness: 0.92f)
        );
        MaterialId floor = renderer.CreateMaterial(
            MaterialDesc.Color(new(x: 0.45f, y: 0.46f, z: 0.48f, w: 1f), roughness: 0.85f)
        );
        MaterialId exterior = Glow(renderer, exteriorGlow);

        // Cabin interior: x in [-2.5, 2.5], y in [0, 3.0], z in [-6.0, 2.0].
        scene.Instances.Add(Block(box: box, material: floor, center: new(0f, -0.1f, -2f), size: new(5.4f, 0.2f, 8.4f)));
        scene.Instances.Add(Block(box: box, material: wall, center: new(0f, 3.1f, -2f), size: new(5.4f, 0.2f, 8.4f)));
        scene.Instances.Add(
            Block(box: box, material: wall, center: new(-2.6f, 1.5f, -2f), size: new(0.2f, 3.2f, 8.4f))
        );
        scene.Instances.Add(Block(box: box, material: wall, center: new(2.6f, 1.5f, -2f), size: new(0.2f, 3.2f, 8.4f)));
        scene.Instances.Add(Block(box: box, material: wall, center: new(0f, 1.5f, 2.1f), size: new(5.4f, 3.2f, 0.2f)));

        // Front bulkhead at z = -6.0 leaving a small high cockpit window opening: x in [-0.7, 0.7], y in [1.7, 2.6].
        scene.Instances.Add(
            Block(box: box, material: wall, center: new(0f, 0.85f, -6.1f), size: new(5.4f, 1.7f, 0.2f))
        );
        scene.Instances.Add(
            Block(box: box, material: wall, center: new(0f, 2.85f, -6.1f), size: new(5.4f, 0.5f, 0.2f))
        );
        scene.Instances.Add(
            Block(box: box, material: wall, center: new(-1.65f, 2.15f, -6.1f), size: new(1.9f, 0.9f, 0.2f))
        );
        scene.Instances.Add(
            Block(box: box, material: wall, center: new(1.65f, 2.15f, -6.1f), size: new(1.9f, 0.9f, 0.2f))
        );

        // Bright sunlit exterior wall outside the window (like sunlit Earth filling the windshield).
        scene.Instances.Add(
            Block(box: box, material: exterior, center: new(0f, 2.5f, -18f), size: new(24f, 16f, 0.4f))
        );

        for (int i = 0; i < scene.Instances.Count; i++)
        {
            RenderInstance instance = scene.Instances[i];
            instance.EntityIndex = (uint)(2 + i);
            instance.EntityGeneration = 1;
            scene.Instances[i] = instance;
        }
        return scene;
    }

    private static void PlaceCamera(RenderSnapshot scene, Vector3 position, Quaternion rotation, bool resetPrevious)
    {
        scene.Camera.Position = position;
        scene.Camera.Rotation = rotation;
        if (resetPrevious)
        {
            scene.Camera.PreviousPosition = position;
            scene.Camera.PreviousRotation = rotation;
        }
    }

    private static (Vector3 Position, Quaternion Rotation) OutsidePose() =>
        (new(0f, 2.5f, -12f), Quaternion.CreateFromYawPitchRoll(yaw: 0.35f, pitch: 0.08f, roll: 0f));

    private static (Vector3 Position, Quaternion Rotation) InsideCabinPose() =>
        (new(0.4f, 2.0f, 1.2f), Quaternion.CreateFromYawPitchRoll(yaw: 0.22f, pitch: -0.32f, roll: 0f));

    private static float[] DisplayLumaOf(Capture capture)
    {
        byte[] rgba = capture.Rgba;
        float[] luma = new float[SceneWidth * SceneHeight];
        for (int i = 0; i < luma.Length; i++)
        {
            int at = 4 * i;
            luma[i] = 0.2126f * rgba[at] + 0.7152f * rgba[at + 1] + 0.0722f * rgba[at + 2];
        }
        return luma;
    }

    private static float[][] FilmFrames(int seed, bool cut, ExposureSetting exposure, Vector3 exteriorGlow)
    {
        VulkanRenderer renderer = Demo(seed, exposure);
        try
        {
            RenderSnapshot scene = CabinAndBrightExterior(renderer, exteriorGlow);
            (Vector3 startPos, Quaternion startRot) = cut ? OutsidePose() : InsideCabinPose();
            PlaceCamera(scene: scene, position: startPos, rotation: startRot, resetPrevious: true);

            for (int f = 0; f < PrerollFrames; f++)
            {
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                scene.Camera.PreviousPosition = scene.Camera.Position;
                scene.Camera.PreviousRotation = scene.Camera.Rotation;
            }

            if (cut)
            {
                (Vector3 insidePos, Quaternion insideRot) = InsideCabinPose();
                PlaceCamera(scene: scene, position: insidePos, rotation: insideRot, resetPrevious: true);
                scene.CameraCuts++;
            }

            float[][] frames = new float[MeasureFrames][];
            for (int f = 0; f < MeasureFrames; f++)
            {
                scene.Time += FrameHistoryTesting.FilmStep;
                var sink = new MemorySink();
                renderer.CaptureNextFrame(sink);
                renderer.Render(scene, 1f);
                scene.Camera.PreviousPosition = scene.Camera.Position;
                scene.Camera.PreviousRotation = scene.Camera.Rotation;
                frames[f] = DisplayLumaOf(sink.Image!);
            }
            return frames;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static (float MeanAbs, float P99Abs, float SignedMean, float SpatialP99) RegionDiff(
        float[] a,
        float[] b,
        Region region
    )
    {
        int count = (region.Right - region.Left) * (region.Bottom - region.Top);
        float[] diffs = new float[count];
        float[] absDiffs = new float[count];
        double sumAbs = 0;
        double sumSigned = 0;
        int k = 0;
        for (int y = region.Top; y < region.Bottom; y++)
        for (int x = region.Left; x < region.Right; x++)
        {
            float d = a[y * SceneWidth + x] - b[y * SceneWidth + x];
            float ad = MathF.Abs(d);
            diffs[k] = d;
            absDiffs[k] = ad;
            k++;
            sumAbs += ad;
            sumSigned += d;
        }
        float signedMean = (float)(sumSigned / count);
        for (int i = 0; i < count; i++)
            diffs[i] = MathF.Abs(diffs[i] - signedMean);
        Array.Sort(absDiffs);
        Array.Sort(diffs);
        int p99Idx = Math.Min((int)(0.99f * count), count - 1);
        return ((float)(sumAbs / count), absDiffs[p99Idx], signedMean, diffs[p99Idx]);
    }

    private static float RegionBoil(float[][] frames, Region region)
    {
        int w = region.Right - region.Left;
        int h = region.Bottom - region.Top;
        double total = 0;
        for (int y = region.Top; y < region.Bottom; y++)
        for (int x = region.Left; x < region.Right; x++)
        {
            int idx = y * SceneWidth + x;
            double mean = 0;
            for (int f = 0; f < frames.Length; f++)
                mean += frames[f][idx];
            mean /= frames.Length;
            double dev = 0;
            for (int f = 0; f < frames.Length; f++)
                dev += Math.Abs(frames[f][idx] - mean);
            total += dev / frames.Length;
        }
        return (float)(total / (w * h));
    }

    private static (float Mean, float P99) MeasureNocutSpread(float[][][] nocutBySeed, Region region)
    {
        int seeds = nocutBySeed.Length;
        double spreadMean = 0,
            spreadP99 = 0;
        int pairFrames = 0;
        for (int a = 0; a < seeds; a++)
        for (int b = a + 1; b < seeds; b++)
        for (int f = 0; f < MeasureFrames; f++)
        {
            (float m, float p, _, _) = RegionDiff(nocutBySeed[a][f], nocutBySeed[b][f], region);
            spreadMean += m;
            spreadP99 += p;
            pairFrames++;
        }
        return ((float)(spreadMean / pairFrames), (float)(spreadP99 / pairFrames));
    }

    private static CutMetrics MeasureRegion(float[][][] cutBySeed, float[][][] nocutBySeed, Region region)
    {
        (float spreadMean, float spreadP99) = MeasureNocutSpread(nocutBySeed, region);
        int seeds = cutBySeed.Length;
        double cutMean = 0,
            cutP99 = 0,
            cutSpatialP99 = 0,
            cutBoil = 0,
            ncBoil = 0,
            f0Signed = 0;
        float worstMean = 0,
            worstP99 = 0,
            worstSpatialP99 = 0,
            worstBoil = 0,
            worstAbsF0 = 0;
        for (int i = 0; i < seeds; i++)
        {
            double seedMean = 0,
                seedP99 = 0,
                seedSpatialP99 = 0;
            for (int f = 0; f < MeasureFrames; f++)
            {
                (float m, float p, float s, float sp) = RegionDiff(cutBySeed[i][f], nocutBySeed[i][f], region);
                seedMean += m;
                seedP99 += p;
                seedSpatialP99 += sp;
                if (f == 0)
                {
                    f0Signed += s;
                    worstAbsF0 = MathF.Max(worstAbsF0, MathF.Abs(s));
                }
            }
            cutMean += seedMean;
            cutP99 += seedP99;
            cutSpatialP99 += seedSpatialP99;
            worstMean = MathF.Max(worstMean, (float)(seedMean / MeasureFrames));
            worstP99 = MathF.Max(worstP99, (float)(seedP99 / MeasureFrames));
            worstSpatialP99 = MathF.Max(worstSpatialP99, (float)(seedSpatialP99 / MeasureFrames));
            float seedBoil = RegionBoil(cutBySeed[i], region);
            cutBoil += seedBoil;
            worstBoil = MathF.Max(worstBoil, seedBoil);
            ncBoil += RegionBoil(nocutBySeed[i], region);
        }

        int totalFrames = seeds * MeasureFrames;
        return new(
            SpreadMean: spreadMean,
            SpreadP99: spreadP99,
            CutMean: (float)(cutMean / totalFrames),
            CutP99: (float)(cutP99 / totalFrames),
            CutSpatialP99: (float)(cutSpatialP99 / totalFrames),
            CutBoil: (float)(cutBoil / seeds),
            NocutBoil: (float)(ncBoil / seeds),
            Frame0Signed: (float)(f0Signed / seeds),
            WorstSeedCutMean: worstMean,
            WorstSeedCutP99: worstP99,
            WorstSeedCutSpatialP99: worstSpatialP99,
            WorstSeedCutBoil: worstBoil,
            WorstSeedAbsFrame0Signed: worstAbsF0
        );
    }

    private static void AssertRegionQuiet(string label, CutMetrics m)
    {
        AssertRegionDeviation(label, m);
        AssertRegionBoilAndBias(label, m);
    }

    private static void AssertRegionDeviation(string label, CutMetrics m)
    {
        float spatialBound = MathF.Max(m.SpreadP99 * MaxSpatialP99OverNocutSpread, MaxSpatialP99FloorLevels);
        m.CutMean.Should()
            .BeLessThanOrEqualTo(
                MaxCutMeanLevels,
                $"cut frames 0..14 mean on the cabin {label} must stay close to the settled no-cut control"
            );
        m.WorstSeedCutMean.Should()
            .BeLessThanOrEqualTo(
                MaxSeedCutMeanLevels,
                $"every seed's cut frames 0..14 mean on the cabin {label} must stay close to the no-cut control"
            );
        m.CutP99.Should()
            .BeLessThanOrEqualTo(
                MaxCutP99Levels,
                $"cut frames 0..14 p99 on the cabin {label} must show no bright spatial probe blotches"
            );
        m.WorstSeedCutP99.Should()
            .BeLessThanOrEqualTo(
                MaxSeedCutP99Levels,
                $"every seed's cut frames 0..14 p99 on the cabin {label} must show no bright probe blotches"
            );
        m.CutSpatialP99.Should()
            .BeLessThanOrEqualTo(
                spatialBound,
                $"mean-subtracted spatial variation on the cabin {label} must stay within the settled no-cut spread"
            );
        m.WorstSeedCutSpatialP99.Should()
            .BeLessThanOrEqualTo(
                spatialBound * 1.25f,
                $"every seed's mean-subtracted spatial variation on the cabin {label} must show no single-seed blotch"
            );
    }

    private static void AssertRegionBoilAndBias(string label, CutMetrics m)
    {
        float boilBound = MathF.Max(m.NocutBoil * MaxBoilRatioToNocut, 1.0f);
        m.CutBoil.Should()
            .BeLessThanOrEqualTo(
                boilBound,
                $"cabin {label} 0..14 temporal boil after a cut must match the quiet no-cut control"
            );
        m.WorstSeedCutBoil.Should()
            .BeLessThanOrEqualTo(
                boilBound * 1.25f,
                $"every seed's cabin {label} 0..14 temporal boil after a cut must stay quiet"
            );
        MathF
            .Abs(m.Frame0Signed)
            .Should()
            .BeLessThanOrEqualTo(
                MaxFrame0SignedBiasLevels,
                $"frame 0 {label} mean bounce radiance must match settled cabin light"
            );
        m.WorstSeedAbsFrame0Signed.Should()
            .BeLessThanOrEqualTo(
                MaxSeedAbsFrame0SignedBiasLevels,
                $"every seed's frame 0 {label} bounce radiance must match settled cabin light without sign cancellation"
            );
    }

    /// <summary>
    /// Five-seed camera-cut blotch regression (#402): cutting from a bright exterior view into an indirectly lit
    /// cabin under AutoExposure must match the no-cut control over frames 0 to 14 on both the left wall and floor,
    /// keeping cut-vs-nocut mean/p99 deviation, frame-0 mean bounce radiance, and 0..14 temporal boil within the
    /// settled no-cut spread.
    /// </summary>
    [Fact]
    public void CuttingFromABrightExteriorIntoAnIndirectlyLitCabinShowsNoLargeBlotchesAcrossFiveSeeds()
    {
        Vector3 exteriorGlow = new(x: 240f, y: 240f, z: 240f);
        IReadOnlyList<int> seeds = NoisePhases.Seeds;
        float[][][] cutBySeed = new float[seeds.Count][][];
        float[][][] nocutBySeed = new float[seeds.Count][][];

        for (int i = 0; i < seeds.Count; i++)
        {
            cutBySeed[i] = FilmFrames(
                seed: seeds[i],
                cut: true,
                exposure: AutoExposure.Default,
                exteriorGlow: exteriorGlow
            );
            nocutBySeed[i] = FilmFrames(
                seed: seeds[i],
                cut: false,
                exposure: AutoExposure.Default,
                exteriorGlow: exteriorGlow
            );
        }

        CutMetrics wall = MeasureRegion(cutBySeed, nocutBySeed, WallRegion);
        CutMetrics floor = MeasureRegion(cutBySeed, nocutBySeed, FloorRegion);
        output.WriteLine(FormatMetrics("wall", wall));
        output.WriteLine(FormatMetrics("floor", floor));
        AssertRegionQuiet("wall", wall);
        AssertRegionQuiet("floor", floor);
    }

    private static string FormatMetrics(string label, CutMetrics m) =>
        $"{label, -5} spread={m.SpreadMean:F2}/{m.SpreadP99:F2} | cut={m.CutMean:F2}/{m.CutP99:F2} (worst {m.WorstSeedCutMean:F2}/{m.WorstSeedCutP99:F2}) spatialP99={m.CutSpatialP99:F2} (worst {m.WorstSeedCutSpatialP99:F2}) | boil={m.CutBoil:F2} (worst {m.WorstSeedCutBoil:F2}, nc {m.NocutBoil:F2}) | f0={m.Frame0Signed:+0.00;-0.00} (worst |{m.WorstSeedAbsFrame0Signed:F2}|)";

    /// <summary>
    /// Verifies that camera-cut probe warm-up stays bit-deterministic across repeated runs with the same noise seed.
    /// </summary>
    [Fact]
    public void ACameraCutFromABrightExteriorIsDeterministicAcrossRuns()
    {
        Vector3 exteriorGlow = new(x: 240f, y: 240f, z: 240f);
        float[][] runA = FilmFrames(seed: 0, cut: true, exposure: AutoExposure.Default, exteriorGlow: exteriorGlow);
        float[][] runB = FilmFrames(seed: 0, cut: true, exposure: AutoExposure.Default, exteriorGlow: exteriorGlow);

        runA[0].Should().Equal(runB[0], "camera-cut probe warm-up must produce bit-identical frame 0 on repeated runs");
        runA[MeasureFrames - 1]
            .Should()
            .Equal(runB[MeasureFrames - 1], "post-cut frames must stay bit-identical across runs");
    }

    /// <summary>
    /// Cutting from a rotated semantic frame 13 m away (non-identity <c>frame.previousTurn</c> and non-zero
    /// <c>frame.previousEye</c>) must match a cut from the cabin's own frame and pose bit-for-bit on frame 0 when the
    /// cache is off, proving cut warm-up sub-frames never apply pre-cut turn or eye offset.
    /// </summary>
    [Fact]
    public void ACameraCutIgnoresPreCutFrameTurnAndEyeOffset()
    {
        Vector3 exteriorGlow = new(x: 240f, y: 240f, z: 240f);
        float[] stationaryCut = CaptureCrossFrameCutFrameZero(fromRotatedExterior: false, exteriorGlow: exteriorGlow);
        float[] rotatedFarCut = CaptureCrossFrameCutFrameZero(fromRotatedExterior: true, exteriorGlow: exteriorGlow);

        rotatedFarCut
            .Should()
            .Equal(
                stationaryCut,
                "cut warm-up sub-frames must ignore pre-cut frame.previousTurn and frame.previousEye"
            );
    }

    /// <summary>
    /// Frame 0 after a camera cut from a bright exterior must open with a warmed multi-frame pixel temporal history.
    /// </summary>
    [Fact]
    public void ACameraCutWarmsFrameZeroPixelHistory()
    {
        Vector3 exteriorGlow = new(x: 240f, y: 240f, z: 240f);
        float meanFrames = CaptureCutMeanDiffuseFrames(exteriorGlow);

        meanFrames
            .Should()
            .BeGreaterThanOrEqualTo(
                10f,
                "cut warm-up must accumulate multi-frame pixel temporal history before frame 0"
            );
    }

    /// <summary>
    /// A brand-new renderer's first draw must suppress <c>RayMoved</c> collapse during static warm-up sub-frames,
    /// opening frame 0 with warmed multi-frame pixel history, 36 probe frames, and settled cabin wall radiance.
    /// </summary>
    [Fact]
    public void AFreshDrawWarmsFrameZeroPixelHistoryWithoutBlotches()
    {
        Vector3 exteriorGlow = new(x: 240f, y: 240f, z: 240f);
        FixedExposure cabinExposure = new(2f);
        float[][] nocut = FilmFrames(seed: 0, cut: false, exposure: cabinExposure, exteriorGlow: exteriorGlow);

        VulkanRenderer renderer = Demo(seed: 0, exposure: cabinExposure);
        try
        {
            RenderSnapshot scene = CabinAndBrightExterior(renderer, exteriorGlow);
            (Vector3 insidePos, Quaternion insideRot) = InsideCabinPose();
            PlaceCamera(scene: scene, position: insidePos, rotation: insideRot, resetPrevious: true);
            scene.Time += FrameHistoryTesting.FilmStep;
            var sink = new MemorySink();
            renderer.CaptureNextFrame(sink);
            renderer.Render(scene, 1f);

            float meanFrames = MeanDiffuseFramesOf(renderer);
            float[] freshLuma = DisplayLumaOf(sink.Image!);
            (float wallMean, float wallP99, _, _) = RegionDiff(freshLuma, nocut[0], WallRegion);
            meanFrames
                .Should()
                .BeGreaterThanOrEqualTo(
                    10f,
                    "fresh frame 0 must suppress RayMoved collapse and accumulate warm pixel history"
                );
            wallMean.Should().BeLessThanOrEqualTo(MaxCutMeanLevels, "fresh frame 0 wall must warm without blotches");
            wallP99.Should().BeLessThanOrEqualTo(16f, "fresh frame 0 wall must show no unblended blotches");
            renderer
                .LastFrameStats.ScreenProbeFrames.Should()
                .Be(36, "cold filtered frame 0 runs 24 cache warm-up steps plus 12 probe sub-frames");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Raw-ray mode (<c>ScreenProbeFilterPasses == 0</c>) must keep a single post-cache probe frame on a cold draw.
    /// </summary>
    [Fact]
    public void RawProbeModeRunsOnePostCacheProbeFrameOnColdDraw()
    {
        Vector3 exteriorGlow = new(x: 240f, y: 240f, z: 240f);
        VulkanRenderer raw = Demo(seed: 0, exposure: new FixedExposure(2f));
        try
        {
            raw.ScreenProbeFilterPasses = 0;
            RenderSnapshot scene = CabinAndBrightExterior(raw, exteriorGlow);
            (Vector3 insidePos, Quaternion insideRot) = InsideCabinPose();
            PlaceCamera(scene: scene, position: insidePos, rotation: insideRot, resetPrevious: true);
            scene.Time += FrameHistoryTesting.FilmStep;
            raw.Render(scene, 1f);
            raw.LastFrameStats.ScreenProbeFrames.Should()
                .Be(25, "raw-ray mode (FilterPasses == 0) must run 24 cache warm-up steps plus 1 probe frame");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(raw);
        }
    }

    private static float MeanDiffuseFramesOf(VulkanRenderer renderer)
    {
        float[] frames = renderer.ReadScreenProbeDiffuseFrames();
        double sum = 0;
        for (int i = 0; i < frames.Length; i++)
            sum += frames[i];
        return (float)(sum / frames.Length);
    }

    private static void SetChain(RenderSnapshot scene, long ownFrame, long rootFrame, DQuaternion rootAxes)
    {
        scene.Chain.Clear();
        scene.Chain.Add(
            new(FrameId: ownFrame, Rotation: DQuaternion.Identity, PreviousRotation: DQuaternion.Identity)
            {
                Origin = Double3.Zero,
                PreviousOrigin = Double3.Zero,
            }
        );
        scene.Chain.Add(
            new(FrameId: rootFrame, Rotation: rootAxes, PreviousRotation: rootAxes)
            {
                Origin = Double3.Zero,
                PreviousOrigin = Double3.Zero,
            }
        );
    }

    private static float[] CaptureCrossFrameCutFrameZero(bool fromRotatedExterior, Vector3 exteriorGlow)
    {
        const long RootFrame = 1;
        const long ExteriorFrame = 2;
        const long CabinFrame = 3;
        DQuaternion quarterTurn = DQuaternion.FromAxisAngle(new Double3(0, 1, 0), Math.PI / 2);

        VulkanRenderer renderer = Demo(seed: 0, exposure: new FixedExposure(2f));
        try
        {
            renderer.ScreenProbeCacheBounces = false;
            renderer.ScreenProbeGuiding = false;
            RenderSnapshot scene = CabinAndBrightExterior(renderer, exteriorGlow);
            (Vector3 startPos, Quaternion startRot) = fromRotatedExterior ? OutsidePose() : InsideCabinPose();
            PlaceCamera(scene: scene, position: startPos, rotation: startRot, resetPrevious: true);
            SetChain(
                scene: scene,
                ownFrame: fromRotatedExterior ? ExteriorFrame : CabinFrame,
                rootFrame: RootFrame,
                rootAxes: fromRotatedExterior ? quarterTurn : DQuaternion.Identity
            );

            for (int f = 0; f < 4; f++)
            {
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
            }

            (Vector3 insidePos, Quaternion insideRot) = InsideCabinPose();
            PlaceCamera(scene: scene, position: insidePos, rotation: insideRot, resetPrevious: true);
            SetChain(scene: scene, ownFrame: CabinFrame, rootFrame: RootFrame, rootAxes: DQuaternion.Identity);
            scene.CameraCuts++;
            scene.Time += FrameHistoryTesting.FilmStep;
            var sink = new MemorySink();
            renderer.CaptureNextFrame(sink);
            renderer.Render(scene, 1f);
            return DisplayLumaOf(sink.Image!);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static float CaptureCutMeanDiffuseFrames(Vector3 exteriorGlow)
    {
        VulkanRenderer renderer = Demo(seed: 0, exposure: AutoExposure.Default);
        try
        {
            RenderSnapshot scene = CabinAndBrightExterior(renderer, exteriorGlow);
            (Vector3 startPos, Quaternion startRot) = OutsidePose();
            PlaceCamera(scene: scene, position: startPos, rotation: startRot, resetPrevious: true);
            for (int f = 0; f < 10; f++)
            {
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                scene.Camera.PreviousPosition = scene.Camera.Position;
                scene.Camera.PreviousRotation = scene.Camera.Rotation;
            }

            (Vector3 insidePos, Quaternion insideRot) = InsideCabinPose();
            PlaceCamera(scene: scene, position: insidePos, rotation: insideRot, resetPrevious: true);
            scene.CameraCuts++;
            scene.Time += FrameHistoryTesting.FilmStep;
            renderer.Render(scene, 1f);
            return MeanDiffuseFramesOf(renderer);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
