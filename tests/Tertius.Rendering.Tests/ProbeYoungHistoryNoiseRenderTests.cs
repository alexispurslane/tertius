using System.Numerics;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Pins the behavior of young screen probe histories after a camera turn (#377): spatial blotch and post-turn boil on
/// a revealed matte floor stay small across the five noise seeds, settled views stay quiet, steep light pools keep
/// their peaks, and low-roughness mirror reflections stay sharp.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ProbeYoungHistoryNoiseRenderTests
{
    private const int SceneWidth = 960;
    private const int SceneHeight = 540;
    private const int SettlingFrames = 60;
    private const int FilmFrames = 26;
    private const int FirstFrame = 5;
    private const int BlotchEndFrame = 15;
    private const int RunningMeanRadius = 2;
    private const float TurnAngle = -20 * MathF.PI / 180;
    private const int BandTop = SceneHeight * 2 / 3;
    private const int BandBottom = SceneHeight - 16;
    private const int RevealGap = 16;
    private const int RightMargin = 16;

    /// <summary>
    /// Upper bounds on the revealed matte floor's young-history spatial blotch and temporal churn, as a share of the
    /// settled control's mean luminance across the revealed strip. On main 9b45aa0b3 across the five seeds, the mean
    /// blotch is 0.0225 and the mean churn is 0.00334 (per-seed churn 0.0029 to 0.0036).
    /// </summary>
    private const float MaxMeanRevealedBlotch = 0.0210f;
    private const float MaxMeanRevealedChurn = 0.0029f;
    private const float MaxSeedRevealedChurn = 0.0032f;
    private const float MaxSettledChurn = 0.0020f;

    private static VulkanRenderer Demo(int seed) =>
        Gpu.Headless(
            width: SceneWidth,
            height: SceneHeight,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: true,
            noiseSeed: (uint)seed
        );

    private static int RevealedLeft()
    {
        float tanX = MathF.Tan(Gpu.Fov / 2) * SceneWidth / SceneHeight;
        int line = (int)(SceneWidth / 2 * (1 + MathF.Tan(MathF.Atan(tanX) + TurnAngle) / tanX));
        return line + RevealGap;
    }

    private static RenderSnapshot MatteFloorUnderWindow(VulkanRenderer renderer)
    {
        RenderSnapshot scene = Dark();
        scene.Instances.Add(Floor(renderer, MaterialDesc.Color(Vector4.One, roughness: 1)));
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        scene.Instances.Add(
            Block(
                box: box,
                material: Glow(renderer, new(6, 5.6f, 4.8f)),
                center: new(-1.0f, FloorHeight + 2.0f, -8),
                size: new(4.0f, 2.5f, 0.2f)
            )
        );
        AssignEntityIds(scene);
        return scene;
    }

    private static RenderSnapshot MatteFloorUnderCloseLamp(VulkanRenderer renderer)
    {
        RenderSnapshot scene = MatteFloorUnderWindow(renderer);
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        scene.Instances.Add(
            Block(
                box: box,
                material: Glow(renderer, new(20, 20, 20)),
                center: new(4.3f, FloorHeight + 0.85f, -2.8f),
                size: new(0.45f, 0.1f, 0.45f)
            )
        );
        AssignEntityIds(scene);
        return scene;
    }

    private static RenderSnapshot MirrorFloorBeforeGlowingBlock(VulkanRenderer renderer)
    {
        RenderSnapshot scene = Dark();
        scene.Instances.Add(Floor(renderer, Mirror(roughness: 0.1f)));
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        scene.Instances.Add(
            Block(
                box: box,
                material: Glow(renderer, new(8, 8, 8)),
                center: new(7.2f, FloorHeight + 1.0f, -4.6f),
                size: new(0.8f, 1.6f, 0.3f)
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

    private static void Aim(RenderSnapshot scene, float angle, float last)
    {
        scene.Camera.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle);
        scene.Camera.PreviousRotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, last);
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

    private static List<float[]> FilmCrop(
        int seed,
        bool turn,
        Func<VulkanRenderer, RenderSnapshot> buildScene,
        int left,
        int right,
        int top,
        int bottom
    )
    {
        VulkanRenderer renderer = Demo(seed);
        try
        {
            RenderSnapshot scene = buildScene(renderer);
            float settled = turn ? 0 : TurnAngle;
            List<float[]> frames = [];
            for (int frame = 0; frame < SettlingFrames + FilmFrames; frame++)
            {
                Aim(
                    scene: scene,
                    angle: frame < SettlingFrames ? settled : TurnAngle,
                    last: frame <= SettlingFrames ? settled : TurnAngle
                );
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                if (frame >= SettlingFrames)
                    frames.Add(
                        LuminanceCrop(rgba: renderer.ReadHdr(), left: left, right: right, top: top, bottom: bottom)
                    );
            }
            return frames;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static (float Blotch, float Churn, float ControlMean) MeasureRevealedNoise(
        List<float[]> turned,
        List<float[]> control
    )
    {
        int pixels = turned[0].Length;
        double controlSum = 0;
        for (int f = FirstFrame; f < BlotchEndFrame; f++)
        for (int p = 0; p < pixels; p++)
            controlSum += control[f][p];
        float controlMean = (float)(controlSum / ((BlotchEndFrame - FirstFrame) * pixels));

        double blotchSum = 0;
        for (int f = FirstFrame; f < BlotchEndFrame; f++)
        {
            double diffMean = 0;
            for (int p = 0; p < pixels; p++)
                diffMean += turned[f][p] - control[f][p];
            diffMean /= pixels;
            double varSum = 0;
            for (int p = 0; p < pixels; p++)
            {
                double d = turned[f][p] - control[f][p] - diffMean;
                varSum += d * d;
            }
            blotchSum += Math.Sqrt(varSum / pixels) / controlMean;
        }
        float blotch = (float)(blotchSum / (BlotchEndFrame - FirstFrame));
        float churn = MeasureTemporalChurn(frames: turned, scale: controlMean);
        return (blotch, churn, controlMean);
    }

    private static float MeasureTemporalChurn(List<float[]> frames, float scale)
    {
        int pixels = frames[0].Length;
        int start = FirstFrame + RunningMeanRadius;
        int end = FilmFrames - RunningMeanRadius;
        int count = end - start;
        double rmsSum = 0;
        for (int p = 0; p < pixels; p++)
        {
            double sq = 0;
            for (int f = start; f < end; f++)
            {
                double mean = 0;
                for (int k = -RunningMeanRadius; k <= RunningMeanRadius; k++)
                    mean += frames[f + k][p];
                mean /= 2 * RunningMeanRadius + 1;
                double d = frames[f][p] - mean;
                sq += d * d;
            }
            rmsSum += Math.Sqrt(sq / count);
        }
        return (float)(rmsSum / pixels / scale);
    }

    /// <summary>
    /// A turn reveals a flat matte floor lit by a small distant opening. The revealed strip's spatial blotch and
    /// temporal churn over frames 5 to 23 stay below the unfiltered young-history level at every noise seed (#377).
    /// </summary>
    [Fact]
    public void ATurnRevealingAMatteFloorKeepsYoungHistoryBlotchAndChurnSmall()
    {
        int left = RevealedLeft();
        int right = SceneWidth - RightMargin;
        IReadOnlyList<(int Seed, (float Blotch, float Churn, float ControlMean) Value)> readings = NoisePhases.Read(
            measure: seed =>
            {
                List<float[]> turned = FilmCrop(
                    seed: seed,
                    turn: true,
                    buildScene: MatteFloorUnderWindow,
                    left: left,
                    right: right,
                    top: BandTop,
                    bottom: BandBottom
                );
                List<float[]> control = FilmCrop(
                    seed: seed,
                    turn: false,
                    buildScene: MatteFloorUnderWindow,
                    left: left,
                    right: right,
                    top: BandTop,
                    bottom: BandBottom
                );
                (float Blotch, float Churn, float ControlMean) result = MeasureRevealedNoise(
                    turned: turned,
                    control: control
                );
                TestReport.Write(
                    $"revealed matte floor noise: blotch {result.Blotch:0.0000}, churn {result.Churn:0.0000}, control {result.ControlMean:0.0000}, seed {seed}"
                );
                return result;
            },
            setting: "all"
        );
        foreach ((int seed, (float Blotch, float Churn, float ControlMean) result) in readings)
        {
            result.ControlMean.Should().BeGreaterThan(0.02f, $"the opening lights the revealed floor (seed {seed})");
            result
                .Churn.Should()
                .BeLessThanOrEqualTo(
                    MaxSeedRevealedChurn,
                    $"young histories on a flat revealed floor must not boil frame to frame (seed {seed})"
                );
        }
        float meanBlotch = readings.Average(entry => entry.Value.Blotch);
        float meanChurn = readings.Average(entry => entry.Value.Churn);
        TestReport.Write($"revealed matte floor five-seed mean: blotch {meanBlotch:0.0000}, churn {meanChurn:0.0000}");
        meanBlotch
            .Should()
            .BeLessThanOrEqualTo(
                MaxMeanRevealedBlotch,
                "young-probe SH smoothing must cut spatial blotch on a flat revealed floor below main's five-seed mean"
            );
        meanChurn
            .Should()
            .BeLessThanOrEqualTo(
                MaxMeanRevealedChurn,
                "young-probe SH smoothing must cut temporal churn on a flat revealed floor below main's five-seed mean"
            );
    }

    /// <summary>
    /// Without a turn, every probe holds an old history and the settled matte floor stays quiet across noise seeds.
    /// </summary>
    [Fact]
    public void ASettledMatteFloorStaysQuietWithNoTurn()
    {
        int left = RevealedLeft();
        int right = SceneWidth - RightMargin;
        IReadOnlyList<(int Seed, float Value)> readings = NoisePhases.Read(seed =>
        {
            List<float[]> settled = FilmCrop(
                seed: seed,
                turn: false,
                buildScene: MatteFloorUnderWindow,
                left: left,
                right: right,
                top: BandTop,
                bottom: BandBottom
            );
            float mean = settled[FirstFrame].Average();
            float churn = MeasureTemporalChurn(frames: settled, scale: mean);
            TestReport.Write($"settled matte floor churn: {churn:0.0000}, mean {mean:0.0000}, seed {seed}");
            return churn;
        });
        foreach ((int seed, float churn) in readings)
            churn
                .Should()
                .BeLessThanOrEqualTo(MaxSettledChurn, $"a settled view must not add temporal boil (seed {seed})");
    }

    /// <summary>
    /// A close lamp lights a bright pool on the revealed floor. Young-history smoothing keeps the pool's peak luminance
    /// near the settled control without smearing it down.
    /// </summary>
    [Fact]
    public void ARevealedFloorUnderACloseLampKeepsItsBrightPool()
    {
        int left = RevealedLeft();
        int right = SceneWidth - RightMargin;
        IReadOnlyList<(int Seed, (float Ratio, float ControlTopMean) Value)> readings = NoisePhases.Read(seed =>
        {
            List<float[]> turned = FilmCrop(
                seed: seed,
                turn: true,
                buildScene: MatteFloorUnderCloseLamp,
                left: left,
                right: right,
                top: BandTop,
                bottom: BandBottom
            );
            List<float[]> control = FilmCrop(
                seed: seed,
                turn: false,
                buildScene: MatteFloorUnderCloseLamp,
                left: left,
                right: right,
                top: BandTop,
                bottom: BandBottom
            );
            (float Ratio, float ControlTopMean) peak = TopDecileMeanRatio(turned: turned, control: control);
            TestReport.Write(
                $"revealed close lamp peak ratio: {peak.Ratio:0.0000}, control top decile {peak.ControlTopMean:0.0000}, seed {seed}"
            );
            return peak;
        });
        foreach ((int seed, (float Ratio, float ControlTopMean) peak) in readings)
        {
            peak.ControlTopMean.Should()
                .BeGreaterThan(
                    0.80f,
                    $"the close lamp must form a bright pool inside the revealed floor strip (seed {seed})"
                );
            peak.Ratio.Should()
                .BeInRange(
                    0.84f,
                    1.08f,
                    $"luminance edge-stopping keeps a narrow close-lamp peak from collapsing under young-probe smoothing (seed {seed})"
                );
        }
    }

    /// <summary>
    /// A low-roughness metal floor reveals a bright block after a turn. Its sharp reflection stays near the settled
    /// control because young-probe SH smoothing does not blur low-roughness specular.
    /// </summary>
    [Fact]
    public void ARevealedLowRoughnessMirrorKeepsItsSharpReflection()
    {
        int left = RevealedLeft();
        int right = SceneWidth - RightMargin;
        IReadOnlyList<(int Seed, (float Ratio, float ControlTopMean) Value)> readings = NoisePhases.Read(seed =>
        {
            List<float[]> turned = FilmCrop(
                seed: seed,
                turn: true,
                buildScene: MirrorFloorBeforeGlowingBlock,
                left: left,
                right: right,
                top: BandTop,
                bottom: BandBottom
            );
            List<float[]> control = FilmCrop(
                seed: seed,
                turn: false,
                buildScene: MirrorFloorBeforeGlowingBlock,
                left: left,
                right: right,
                top: BandTop,
                bottom: BandBottom
            );
            (float Ratio, float ControlTopMean) reflection = TopDecileMeanRatio(turned: turned, control: control);
            TestReport.Write(
                $"revealed low-roughness mirror reflection ratio: {reflection.Ratio:0.0000}, control top decile {reflection.ControlTopMean:0.0000}, seed {seed}"
            );
            return reflection;
        });
        foreach ((int seed, (float Ratio, float ControlTopMean) reflection) in readings)
        {
            reflection
                .ControlTopMean.Should()
                .BeGreaterThan(
                    4.0f,
                    $"the glowing block's reflection must land inside the revealed floor strip (seed {seed})"
                );
            reflection
                .Ratio.Should()
                .BeInRange(
                    0.98f,
                    1.02f,
                    $"low-roughness specular reflections stay untouched after a turn (seed {seed})"
                );
        }
    }

    private static (float Ratio, float ControlTopMean) TopDecileMeanRatio(List<float[]> turned, List<float[]> control)
    {
        int pixels = control[0].Length;
        float[] controlMean = new float[pixels];
        float[] turnedMean = new float[pixels];
        int frames = BlotchEndFrame - FirstFrame;
        for (int f = FirstFrame; f < BlotchEndFrame; f++)
        for (int p = 0; p < pixels; p++)
        {
            controlMean[p] += control[f][p];
            turnedMean[p] += turned[f][p];
        }
        int[] order = [.. Enumerable.Range(0, pixels).OrderByDescending(p => controlMean[p])];
        int topCount = Math.Max(pixels / 10, 1);
        double cSum = 0;
        double tSum = 0;
        for (int i = 0; i < topCount; i++)
        {
            cSum += controlMean[order[i]];
            tSum += turnedMean[order[i]];
        }
        float controlTopMean = (float)(cSum / (topCount * frames));
        return ((float)(tSum / Math.Max(cSum, 1e-6)), controlTopMean);
    }
}
