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
    private const float MaxSpatialP99OverNocutSpread = 2.0f;
    private const float MaxSpatialP99FloorLevels = 7.0f;
    private const float MaxBoilRatioToNocut = 1.75f;
    private const float MaxFrame0SignedBiasLevels = 6.5f;

    private readonly record struct Region(int Left, int Right, int Top, int Bottom);

    private readonly record struct CutMetrics(
        float SpreadMean,
        float SpreadP99,
        float CutMean,
        float CutP99,
        float CutSpatialP99,
        float CutBoil,
        float NocutBoil,
        float Frame0Signed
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
        scene.Instances.Add(
            Block(box: box, material: wall, center: new(2.6f, 1.5f, -2f), size: new(0.2f, 3.2f, 8.4f))
        );
        scene.Instances.Add(
            Block(box: box, material: wall, center: new(0f, 1.5f, 2.1f), size: new(5.4f, 3.2f, 0.2f))
        );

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
        (
            new(0.4f, 2.0f, 1.2f),
            Quaternion.CreateFromYawPitchRoll(yaw: 0.22f, pitch: -0.32f, roll: 0f)
        );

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

    private static CutMetrics MeasureRegion(float[][][] cutBySeed, float[][][] nocutBySeed, Region region)
    {
        int seeds = cutBySeed.Length;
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

        double cutMean = 0,
            cutP99 = 0,
            cutSpatialP99 = 0,
            cutBoil = 0,
            ncBoil = 0,
            f0Signed = 0;
        for (int i = 0; i < seeds; i++)
        {
            for (int f = 0; f < MeasureFrames; f++)
            {
                (float m, float p, float s, float sp) = RegionDiff(cutBySeed[i][f], nocutBySeed[i][f], region);
                cutMean += m;
                cutP99 += p;
                cutSpatialP99 += sp;
                if (f == 0)
                    f0Signed += s;
            }
            cutBoil += RegionBoil(cutBySeed[i], region);
            ncBoil += RegionBoil(nocutBySeed[i], region);
        }

        int totalFrames = seeds * MeasureFrames;
        return new(
            SpreadMean: (float)(spreadMean / pairFrames),
            SpreadP99: (float)(spreadP99 / pairFrames),
            CutMean: (float)(cutMean / totalFrames),
            CutP99: (float)(cutP99 / totalFrames),
            CutSpatialP99: (float)(cutSpatialP99 / totalFrames),
            CutBoil: (float)(cutBoil / seeds),
            NocutBoil: (float)(ncBoil / seeds),
            Frame0Signed: (float)(f0Signed / seeds)
        );
    }

    private static void AssertRegionQuiet(string label, CutMetrics m)
    {
        m.CutMean.Should()
            .BeLessThanOrEqualTo(
                MaxCutMeanLevels,
                $"cut frames 0..14 on the cabin {label} must stay close to the settled no-cut control"
            );
        m.CutP99.Should()
            .BeLessThanOrEqualTo(
                MaxCutP99Levels,
                $"cut frames 0..14 on the cabin {label} must show no bright spatial probe blotches"
            );
        m.CutSpatialP99.Should()
            .BeLessThanOrEqualTo(
                MathF.Max(m.SpreadP99 * MaxSpatialP99OverNocutSpread, MaxSpatialP99FloorLevels),
                $"mean-subtracted spatial variation on the cabin {label} must stay within the settled no-cut spread"
            );
        m.CutBoil.Should()
            .BeLessThanOrEqualTo(
                MathF.Max(m.NocutBoil * MaxBoilRatioToNocut, 1.0f),
                $"cabin {label} 0..14 temporal boil after a cut must match the quiet no-cut control"
            );
        MathF.Abs(m.Frame0Signed)
            .Should()
            .BeLessThanOrEqualTo(
                MaxFrame0SignedBiasLevels,
                $"frame 0 {label} bounce radiance must match settled cabin light"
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
        var cutBySeed = new float[seeds.Count][][];
        var nocutBySeed = new float[seeds.Count][][];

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
        $"{label,-5} spread mean/p99={m.SpreadMean:F2}/{m.SpreadP99:F2} | cut-vs-nocut={m.CutMean:F2}/{m.CutP99:F2} spatialP99={m.CutSpatialP99:F2} | boil cut={m.CutBoil:F2} nc={m.NocutBoil:F2} | f0 signed={m.Frame0Signed:+0.00;-0.00}";

    /// <summary>
    /// Verifies that camera-cut probe warm-up stays bit-deterministic across repeated runs with the same noise seed.
    /// </summary>
    [Fact]
    public void ACameraCutFromABrightExteriorIsDeterministicAcrossRuns()
    {
        Vector3 exteriorGlow = new(x: 240f, y: 240f, z: 240f);
        float[][] runA = FilmFrames(seed: 0, cut: true, exposure: AutoExposure.Default, exteriorGlow: exteriorGlow);
        float[][] runB = FilmFrames(seed: 0, cut: true, exposure: AutoExposure.Default, exteriorGlow: exteriorGlow);

        runA[0]
            .Should()
            .Equal(runB[0], "camera-cut probe warm-up must produce bit-identical frame 0 on repeated runs");
        runA[MeasureFrames - 1]
            .Should()
            .Equal(runB[MeasureFrames - 1], "post-cut frames must stay bit-identical across runs");
    }

    /// <summary>
    /// Cutting from a rotated exterior pose without zeroing previous camera transforms must ignore pre-cut camera turn
    /// and eye offset across all cut warm-up sub-frames, matching a reset-previous cut bit-for-bit and opening frame 0
    /// with a warmed multi-frame pixel temporal history.
    /// </summary>
    [Fact]
    public void ACameraCutIgnoresPreCutTurnAndEyeOffsetAndWarmsFrameZeroPixelHistory()
    {
        Vector3 exteriorGlow = new(x: 240f, y: 240f, z: 240f);
        (float[] resetLuma, float resetMeanFrames) = CaptureCutFrameZero(
            resetPrevious: true,
            exteriorGlow: exteriorGlow
        );
        (float[] rawCutLuma, float rawCutMeanFrames) = CaptureCutFrameZero(
            resetPrevious: false,
            exteriorGlow: exteriorGlow
        );

        rawCutLuma
            .Should()
            .Equal(
                resetLuma,
                "cut warm-up sub-frames must ignore pre-cut previousTurn and previousEye on a camera cut"
            );
        resetMeanFrames
            .Should()
            .BeGreaterThanOrEqualTo(10f, "cut warm-up must accumulate multi-frame pixel temporal history before frame 0");
        rawCutMeanFrames
            .Should()
            .BeGreaterThanOrEqualTo(10f, "pixel history warm-up must hold when previous camera pose is not cleared");
    }

    /// <summary>
    /// A brand-new renderer with zero previous viewport must still reproject same-frame warm-up sub-frames on frame 0
    /// to match a cut frame with a populated previous viewport, while raw-ray mode (<c>ScreenProbeFilterPasses == 0</c>)
    /// keeps a single post-cache probe frame.
    /// </summary>
    [Fact]
    public void FreshFrameZeroWarmsWithZeroPreviousViewportAndRawModeRunsOnePostCacheProbeFrame()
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

            float[] freshLuma = DisplayLumaOf(sink.Image!);
            (float wallMean, float wallP99, _, _) = RegionDiff(freshLuma, nocut[0], WallRegion);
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

        VulkanRenderer raw = Demo(seed: 0, exposure: cabinExposure);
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

    private static (float[] Frame0Luma, float MeanDiffuseFrames) CaptureCutFrameZero(
        bool resetPrevious,
        Vector3 exteriorGlow,
        ExposureSetting? exposure = null
    )
    {
        VulkanRenderer renderer = Demo(seed: 0, exposure: exposure ?? AutoExposure.Default);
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
            PlaceCamera(scene: scene, position: insidePos, rotation: insideRot, resetPrevious: resetPrevious);
            scene.CameraCuts++;
            scene.Time += FrameHistoryTesting.FilmStep;
            var sink = new MemorySink();
            renderer.CaptureNextFrame(sink);
            renderer.Render(scene, 1f);

            float[] frames = renderer.ReadScreenProbeDiffuseFrames();
            double sum = 0;
            for (int i = 0; i < frames.Length; i++)
                sum += frames[i];
            return (DisplayLumaOf(sink.Image!), (float)(sum / frames.Length));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
