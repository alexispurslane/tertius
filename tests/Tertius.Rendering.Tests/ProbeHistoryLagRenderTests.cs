using System.Numerics;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Films a turn of the eye that reveals a strip of floor, under a doorway whose glow lights the floor (#327). Each film
/// has a control: the same frames with the eye in the turned view from the start, so every history of the control is
/// old. The measure is the step at the reveal line: the revealed floor's level beside the line as a share of the
/// control's, less the kept floor's level beside the line as a share of the control's, as a mean over
/// <see cref="FirstFrame"/> to <see cref="FilmFrames"/> frames after the turn. A step of 0 says that the new histories
/// of the revealed floor show the level that the old histories beside them show.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ProbeHistoryLagRenderTests
{
    private static readonly Vector3 DoorFoot = new(0, FloorHeight, -8);

    /// <summary>The frames before the turn, in which the histories grow old and the rising glow builds their lag.</summary>
    private const int SettlingFrames = 120;

    /// <summary>The frames of a film after the turn, and the first of them that the step reads.</summary>
    private const int FilmFrames = 30;
    private const int FirstFrame = 5;

    /// <summary>The share of its first radiance by which the rising glow grows each frame: 19 % over a long history's 48 frames.</summary>
    private const float GlowRise = 0.004f;

    /// <summary>The turn of the eye about the up axis, in rad: 20° to the right, which reveals the right quarter of the picture.</summary>
    private const float TurnAngle = -20 * MathF.PI / 180;

    /// <summary>The first row of the floor's band that the step reads: the lowest third of the picture.</summary>
    private const int BandTop = Height * 2 / 3;

    /// <summary>The columns between the reveal line and each band, and the columns of a band.</summary>
    private const int BandGap = 4;
    private const int BandWidth = 40;

    /// <summary>
    /// The most that the step under the rising glow may differ from the step under the steady glow, as a share of the
    /// level. The two films of a seed draw the same noise, so their difference is the glow's rise alone. Main c4a9c32fd
    /// differs by 0.065 to 0.076 at the five seeds without sparkles, and by 0.060 to 0.076 with them.
    /// </summary>
    private const float RiseStepBound = 0.02f;

    /// <summary>
    /// The most size of the step under the steady glow, as a share of the level, where main's own steps do not lie
    /// higher (<see cref="NoisePhases.BoundFromMain"/>).
    /// </summary>
    private const float SteadyStepBound = 0.03f;

    /// <summary>The sizes of main c4a9c32fd's steps under the steady glow at the five seeds, without sparkles and with them.</summary>
    private static readonly float[] MainSteadySteps = [0.0189f, 0.0177f, 0.0112f, 0.0260f, 0.0104f];
    private static readonly float[] MainSteadySparkleSteps = [0.0118f, 0.0179f, 0.0092f, 0.0387f, 0.0312f];

    private static readonly Dictionary<(int Seed, bool Rising, bool Sparkles), float> Steps = [];

    private static VulkanRenderer Demo(int seed) =>
        Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: true,
            noiseSeed: (uint)seed
        );

    private static Vector3 DoorwayGlow(int frame, float rise) => new Vector3(3, 2.8f, 2.4f) * (1 + rise * frame);

    /// <summary>
    /// A white matte floor before a glowing doorway 8 m ahead. With <paramref name="sparkles"/>, two small bright lamps
    /// stand on the floor beside the doorway: few of a probe's rays meet one, and each that does brings a sparkle.
    /// </summary>
    private static RenderSnapshot DoorwayOverAFloor(VulkanRenderer renderer, bool sparkles)
    {
        RenderSnapshot scene = Dark();
        scene.Instances.Add(Floor(renderer, MaterialDesc.Color(Vector4.One, roughness: 1)));
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        scene.Instances.Add(
            Block(
                box: box,
                material: Glow(renderer, DoorwayGlow(frame: 0, rise: 0)),
                center: DoorFoot + new Vector3(0, 1.25f, -0.1f),
                size: new(2.4f, 2.5f, 0.2f)
            )
        );
        if (sparkles)
            foreach (float x in new[] { -2.5f, 2.2f })
                scene.Instances.Add(
                    Block(
                        box: box,
                        material: Glow(renderer, new(40, 40, 40)),
                        center: DoorFoot + new Vector3(x, 0.075f, 0),
                        size: new(0.15f)
                    )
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

    private static void Glowing(VulkanRenderer renderer, RenderSnapshot scene, int frame, float rise)
    {
        RenderInstance doorway = scene.Instances[1];
        doorway.Material = Glow(renderer, DoorwayGlow(frame, rise));
        scene.Instances[1] = doorway;
    }

    private static void Aim(RenderSnapshot scene, float angle, float last)
    {
        scene.Camera.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle);
        scene.Camera.PreviousRotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, last);
    }

    /// <summary>The mean luminance of each column of the floor's band.</summary>
    private static float[] ColumnProfile(float[] rgba)
    {
        float[] profile = new float[Width];
        for (int x = 0; x < Width; x++)
        {
            float sum = 0;
            for (int y = BandTop; y < Height; y++)
            {
                int at = 4 * (y * Width + x);
                sum += 0.2126f * rgba[at] + 0.7152f * rgba[at + 1] + 0.0722f * rgba[at + 2];
            }
            profile[x] = sum / (Height - BandTop);
        }
        return profile;
    }

    /// <summary>
    /// The column profiles of the <see cref="FilmFrames"/> frames after <see cref="SettlingFrames"/> frames. With
    /// <paramref name="turn"/>, the eye looks ahead while the histories settle and turns by <see cref="TurnAngle"/> in
    /// the film's first frame. Without it, the eye looks along the turned view from the start. The doorway's glow grows
    /// by <paramref name="rise"/> of its first radiance each frame.
    /// </summary>
    private static List<float[]> Film(int seed, bool turn, float rise, bool sparkles)
    {
        VulkanRenderer renderer = Demo(seed);
        try
        {
            RenderSnapshot scene = DoorwayOverAFloor(renderer, sparkles);
            float settled = turn ? 0 : TurnAngle;
            int frame = 0;
            for (; frame < SettlingFrames; frame++)
            {
                Glowing(renderer: renderer, scene: scene, frame: frame, rise: rise);
                Aim(scene, settled, settled);
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
            }
            List<float[]> film = [];
            for (int after = 0; after < FilmFrames; after++, frame++)
            {
                Glowing(renderer: renderer, scene: scene, frame: frame, rise: rise);
                Aim(scene, TurnAngle, after == 0 ? settled : TurnAngle);
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                film.Add(ColumnProfile(renderer.ReadHdr()));
            }
            return film;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static float Band(float[] profile, int left)
    {
        float sum = 0;
        for (int x = left; x < left + BandWidth; x++)
            sum += profile[x];
        return sum / BandWidth;
    }

    /// <summary>
    /// The step at the reveal line (the class summary) of the turn at <paramref name="seed"/>, under the rising glow or
    /// the steady one. The renderer draws the same frames twice on one machine, so each film runs once.
    /// </summary>
    private static float StepAtTheRevealLine(int seed, bool rising, bool sparkles)
    {
        if (Steps.TryGetValue((seed, rising, sparkles), out float known))
            return known;
        float rise = rising ? GlowRise : 0;
        List<float[]> turned = Film(seed: seed, turn: true, rise: rise, sparkles: sparkles);
        List<float[]> control = Film(seed: seed, turn: false, rise: rise, sparkles: sparkles);
        // The column where the first view's right edge lies after the turn: the reveal line.
        float tanX = MathF.Tan(Gpu.Fov / 2) * Width / Height;
        int line = (int)(Width / 2 * (1 + MathF.Tan(MathF.Atan(tanX) + TurnAngle) / tanX));
        int kept = line - BandGap - BandWidth;
        int revealed = line + BandGap;
        float step = 0;
        for (int frame = FirstFrame; frame < FilmFrames; frame++)
            step +=
                Band(turned[frame], revealed) / Band(control[frame], revealed)
                - Band(turned[frame], kept) / Band(control[frame], kept);
        step /= FilmFrames - FirstFrame;
        Steps[(seed, rising, sparkles)] = step;
        return step;
    }

    /// <summary>
    /// The doorway's glow rises steadily, so each old history trails the light by the frames that it holds, and the eye
    /// turns. The revealed floor then shows the same level beside the kept floor as under a steady glow: the turn draws
    /// no seam along the reveal line (#327). Before the fix a new history showed the light of its own few frames, which
    /// the old histories beside it had not reached yet, and the revealed floor stood brighter along a hard line.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATurnUnderARisingGlowDrawsNoMoreStepAtTheRevealLineThanUnderASteadyGlow(bool sparkles)
    {
        IReadOnlyList<(int Seed, (float Rising, float Steady) Value)> readings = NoisePhases.Read(seed =>
            (
                StepAtTheRevealLine(seed: seed, rising: true, sparkles: sparkles),
                StepAtTheRevealLine(seed: seed, rising: false, sparkles: sparkles)
            )
        );
        foreach ((int seed, (float rising, float steady)) in readings)
            TestReport.Write(
                $"step at the reveal line {rising:+0.0000;-0.0000} under the rising glow against {steady:+0.0000;-0.0000} under the steady one, sparkles {sparkles}, seed {seed}"
            );
        foreach ((int seed, (float rising, float steady)) in readings)
            MathF
                .Abs(rising - steady)
                .Should()
                .BeLessThanOrEqualTo(
                    RiseStepBound,
                    $"a new history trails the rising light as the old histories beside it do (seed {seed})"
                );
    }

    /// <summary>
    /// The doorway's glow is steady, so no history trails the light, and the eye turns. The revealed floor keeps its
    /// level beside the kept floor: a new history takes a steady light as it comes, with sparkles or without. The step
    /// that remains is the noise of the new histories' few frames, so its bound comes from main's steps.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATurnUnderASteadyGlowKeepsTheRevealedFloorAtTheKeptFloorsLevel(bool sparkles)
    {
        IReadOnlyList<(int Seed, float Value)> readings = NoisePhases.Read(seed =>
            StepAtTheRevealLine(seed: seed, rising: false, sparkles: sparkles)
        );
        foreach ((int seed, float step) in readings)
            TestReport.Write(
                $"step at the reveal line {step:+0.0000;-0.0000} under the steady glow, sparkles {sparkles}, seed {seed}"
            );
        float bound = NoisePhases.BoundFromMain(
            locked: SteadyStepBound,
            mainAtSeeds: sparkles ? MainSteadySparkleSteps : MainSteadySteps
        );
        foreach ((int seed, float step) in readings)
            MathF
                .Abs(step)
                .Should()
                .BeLessThanOrEqualTo(bound, $"a steady light gives a new history no lag to match (seed {seed})");
    }
}
