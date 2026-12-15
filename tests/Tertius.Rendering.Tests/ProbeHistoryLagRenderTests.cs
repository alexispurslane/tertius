using System.Numerics;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Films a turn of the eye that reveals a strip of floor, under a doorway whose glow lights the floor (#327). Each film
/// has a control: the same frames with the eye in the turned view from the start, so every history of the control is
/// old. The measure is the step at the reveal line: the revealed floor's level beside the line as a share of the
/// control's, less the kept floor's level beside the line as a share of the control's. A film gives two steps, the mean
/// over the frames in which the revealed floor's histories are young (<see cref="FirstFrame"/> to
/// <see cref="LateFrame"/> after the turn), and the mean over the frames in which they reach the old histories' length
/// (<see cref="LateFrame"/> to <see cref="FilmFrames"/>). A step of 0 says that the new histories of the revealed floor
/// show the level that the old histories beside them show.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ProbeHistoryLagRenderTests
{
    /// <summary>What lights the floor of a film, and the floor's finish.</summary>
    public enum Stage
    {
        /// <summary>A white matte floor before the glowing doorway.</summary>
        Glow,

        /// <summary>The same with two small bright lamps on the floor: few of a probe's rays meet one, and each that does brings a sparkle.</summary>
        GlowAndSparkles,

        /// <summary>The two small lamps before a dark doorway, so sparkles bring all of the floor's light.</summary>
        LampsAlone,

        /// <summary>A metal floor before the glowing doorway, so the floor shows the probes' reflection.</summary>
        MetalFloor,

        /// <summary>The matte floor with a steady glowing panel at the right, which lights the floor that the turn reveals.</summary>
        GlowAndSteadyPanel,

        /// <summary>
        /// The metal floor before the glowing doorway, with a glowing wall far beyond the reveal line and a glowing
        /// ceiling above and behind the eye. The floor beside the reveal line mirrors the far wall, whose glow changes as
        /// the doorway's does. The ceiling lights that floor from above, and its glow changes the other way. Its light
        /// on that floor changes by more than the far wall's light on it does. So under a rising glow the reflection of
        /// the floor beside the line rises while its diffuse light falls, and the two lights trail to opposite sides.
        /// </summary>
        MetalFloorFarWallAndCeiling,

        /// <summary>
        /// The same on a white floor of the metal floor's roughness that is no metal, so the floor shows mostly its
        /// diffuse light.
        /// </summary>
        GlossFloorFarWallAndCeiling,
    }

    private static readonly Vector3 DoorFoot = new(0, FloorHeight, -8);

    /// <summary>The frames before the turn, in which the histories grow old and the changing glow builds their lag.</summary>
    private const int SettlingFrames = 120;

    /// <summary>
    /// The frames of a film after the turn, the first of them that a step reads, and the first of the late step. A long
    /// history holds 48 frames, so the late step covers the frames in which a new history stops trailing the old ones.
    /// </summary>
    private const int FilmFrames = 60;
    private const int FirstFrame = 5;
    private const int LateFrame = 30;

    /// <summary>The share of its first radiance by which the changing glow grows or falls each frame: 19 % over a long history's 48 frames.</summary>
    private const float GlowRise = 0.004f;

    /// <summary>The metal floor's roughness, as <see cref="ProbeHistoryRenderTests"/>'s.</summary>
    private const float MetalRoughness = 0.6f;

    /// <summary>The turn of the eye about the up axis, in rad: 20° to the right, which reveals the right quarter of the picture.</summary>
    private const float TurnAngle = -20 * MathF.PI / 180;

    /// <summary>The first row of the floor's band that the step reads: the lowest third of the picture.</summary>
    private const int BandTop = Height * 2 / 3;

    /// <summary>The columns between the reveal line and each band, and the columns of a band.</summary>
    private const int BandGap = 4;
    private const int BandWidth = 40;

    /// <summary>
    /// The most by which the size of a step under the changing glow may exceed the size of the same step under the
    /// steady glow, as a share of the level. A steady glow draws a step too, of 0.01 to 0.04 on main c4a9c32fd, from the
    /// noise of the new histories' few frames. The sizes compare, not the signed steps: that noise's step moves with the
    /// light's level and with the old histories' length, and the glow's change moves both. Under the rising glow main's
    /// young step is larger than under the steady one by 0.017 to 0.054 at the five seeds, and under the falling glow by
    /// 0.029 to 0.055.
    /// </summary>
    private const float ChangeStepBound = 0.02f;

    /// <summary>
    /// The size of a step under a steady light that counts as no seam, as a share of the level: the locked part of
    /// the two bounds from main (<see cref="NoisePhases.BoundFromMain"/>,
    /// <see cref="NoisePhases.LowerBoundFromMain"/>).
    /// </summary>
    private const float SteadyStepBound = 0.01f;

    private static readonly Dictionary<(int Seed, Stage Stage, float Rise), (float Young, float Late)> Steps = [];

    private static VulkanRenderer Demo(int seed) =>
        Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: true,
            noiseSeed: (uint)seed
        );

    private static Vector3 DoorwayGlow(Stage stage, int frame, float rise) =>
        stage == Stage.LampsAlone ? Vector3.Zero : new Vector3(3, 2.8f, 2.4f) * (1 + rise * frame);

    /// <summary>
    /// The far wall: a block of 60 m by 60 m and 80 m high on the floor, 45° to the right of the first view, with its
    /// near corner 35 m from the eye. The reveal line lies in that direction. A floor of <see cref="MetalRoughness"/>
    /// beside the line reads its reflection 29° to 44° above the horizon, and the block fills those directions and the
    /// directions around them. A block of 6 m by 6 m and 10 m high, 10 m from the eye, did not: its edges cut through
    /// them, and under steady glows of 2 and 12 the metal floor's step reached 0.039, against 0.017 with this block.
    /// </summary>
    private static readonly Vector3 FarWallCenter = new(55, FloorHeight + 40, -55);
    private static readonly Vector3 FarWallSize = new(60, 80, 60);

    /// <summary>
    /// The ceiling: a slab of 14 m by 12 m, 4.9 m above the floor, above and behind the eye. It lies outside the
    /// picture and behind the floor that the picture shows, so that floor's reflection reads directions away from it.
    /// </summary>
    private static readonly Vector3 CeilingCenter = new(-1, FloorHeight + 5, 5);
    private static readonly Vector3 CeilingSize = new(14, 0.2f, 12);

    /// <summary>The places of the doorway, the far wall and the ceiling in the scene's instances.</summary>
    private const int DoorwayAt = 1;
    private const int FarWallAt = 2;
    private const int CeilingAt = 3;

    private static bool HasFarWallAndCeiling(Stage stage) =>
        stage is Stage.MetalFloorFarWallAndCeiling or Stage.GlossFloorFarWallAndCeiling;

    /// <summary>
    /// The far wall's radiance, which changes as the doorway's does. With a far wall of a twelfth of the ceiling's
    /// radiance, the metal floor's step under steady glows reached 0.043 at the five seeds, against 0.007 without the
    /// ceiling. With these radiances it stays under 0.006 at four seeds and reaches 0.022 at one.
    /// </summary>
    private static Vector3 FarWallGlow(int frame, float rise) => new Vector3(8, 8, 8) * (1 + rise * frame);

    /// <summary>The ceiling's radiance, which changes the other way by the same share of its first radiance each frame.</summary>
    private static Vector3 CeilingGlow(int frame, float rise) => new Vector3(12, 12, 12) * (1 - rise * frame);

    private static MaterialDesc FloorFinish(Stage stage) =>
        stage switch
        {
            Stage.MetalFloor or Stage.MetalFloorFarWallAndCeiling => Mirror(MetalRoughness),
            Stage.GlossFloorFarWallAndCeiling => MaterialDesc.Color(Vector4.One, roughness: MetalRoughness),
            Stage.Glow or Stage.GlowAndSparkles or Stage.LampsAlone or Stage.GlowAndSteadyPanel => MaterialDesc.Color(
                Vector4.One,
                roughness: 1
            ),
        };

    /// <summary>
    /// The floor before the doorway 8 m ahead, with the lamps, the panel, the far wall and the ceiling of
    /// <paramref name="stage"/>.
    /// </summary>
    private static RenderSnapshot DoorwayOverAFloor(VulkanRenderer renderer, Stage stage)
    {
        RenderSnapshot scene = Dark();
        scene.Instances.Add(Floor(renderer, FloorFinish(stage)));
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        scene.Instances.Add(
            Block(
                box: box,
                material: Glow(renderer, DoorwayGlow(stage: stage, frame: 0, rise: 0)),
                center: DoorFoot + new Vector3(0, 1.25f, -0.1f),
                size: new(2.4f, 2.5f, 0.2f)
            )
        );
        if (HasFarWallAndCeiling(stage))
        {
            scene.Instances.Add(
                Block(
                    box: box,
                    material: Glow(renderer, FarWallGlow(frame: 0, rise: 0)),
                    center: FarWallCenter,
                    size: FarWallSize
                )
            );
            scene.Instances.Add(
                Block(
                    box: box,
                    material: Glow(renderer, CeilingGlow(frame: 0, rise: 0)),
                    center: CeilingCenter,
                    size: CeilingSize
                )
            );
        }
        if (stage is Stage.GlowAndSparkles or Stage.LampsAlone)
            foreach (float x in new[] { -2.5f, 2.2f })
                scene.Instances.Add(
                    Block(
                        box: box,
                        material: Glow(renderer, new(40, 40, 40)),
                        center: DoorFoot + new Vector3(x, 0.075f, 0),
                        size: new(0.15f)
                    )
                );
        if (stage == Stage.GlowAndSteadyPanel)
            scene.Instances.Add(
                Block(
                    box: box,
                    material: Glow(renderer, new(6, 6, 6)),
                    center: new Vector3(9, FloorHeight + 1.25f, -6),
                    size: new(0.2f, 2.5f, 2.4f)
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

    private static void Glowing(VulkanRenderer renderer, RenderSnapshot scene, int at, Vector3 glow)
    {
        RenderInstance emitter = scene.Instances[at];
        emitter.Material = Glow(renderer, glow);
        scene.Instances[at] = emitter;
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
    /// the film's first frame. Without it, the eye looks along the turned view from the start. The doorway's glow
    /// changes by <paramref name="rise"/> of its first radiance each frame, the far wall's glow with it, and the
    /// ceiling's glow the other way.
    /// </summary>
    private static List<float[]> Film(int seed, bool turn, Stage stage, float rise)
    {
        VulkanRenderer renderer = Demo(seed);
        try
        {
            RenderSnapshot scene = DoorwayOverAFloor(renderer, stage);
            float settled = turn ? 0 : TurnAngle;
            List<float[]> film = [];
            for (int frame = 0; frame < SettlingFrames + FilmFrames; frame++)
            {
                Glowing(
                    renderer: renderer,
                    scene: scene,
                    at: DoorwayAt,
                    glow: DoorwayGlow(stage: stage, frame: frame, rise: rise)
                );
                if (HasFarWallAndCeiling(stage))
                {
                    Glowing(
                        renderer: renderer,
                        scene: scene,
                        at: FarWallAt,
                        glow: FarWallGlow(frame: frame, rise: rise)
                    );
                    Glowing(
                        renderer: renderer,
                        scene: scene,
                        at: CeilingAt,
                        glow: CeilingGlow(frame: frame, rise: rise)
                    );
                }
                Aim(
                    scene: scene,
                    angle: frame < SettlingFrames ? settled : TurnAngle,
                    last: frame <= SettlingFrames ? settled : TurnAngle
                );
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                if (frame >= SettlingFrames)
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
    /// The young step and the late step at the reveal line (the class summary) of the turn at <paramref name="seed"/> on
    /// <paramref name="stage"/>, under a glow that changes by <paramref name="rise"/> each frame. The renderer draws the
    /// same frames twice on one machine, so each film runs once.
    /// </summary>
    private static (float Young, float Late) StepsAtTheRevealLine(int seed, Stage stage, float rise)
    {
        if (Steps.TryGetValue((seed, stage, rise), out (float Young, float Late) known))
            return known;
        List<float[]> turned = Film(seed: seed, turn: true, stage: stage, rise: rise);
        List<float[]> control = Film(seed: seed, turn: false, stage: stage, rise: rise);
        // The column where the first view's right edge lies after the turn: the reveal line.
        float tanX = MathF.Tan(Gpu.Fov / 2) * Width / Height;
        int line = (int)(Width / 2 * (1 + MathF.Tan(MathF.Atan(tanX) + TurnAngle) / tanX));
        int kept = line - BandGap - BandWidth;
        int revealed = line + BandGap;
        float Step(int from, int to)
        {
            float step = 0;
            for (int frame = from; frame < to; frame++)
                step +=
                    Band(turned[frame], revealed) / Band(control[frame], revealed)
                    - Band(turned[frame], kept) / Band(control[frame], kept);
            return step / (to - from);
        }
        (float Young, float Late) steps = (Step(FirstFrame, LateFrame), Step(LateFrame, FilmFrames));
        Steps[(seed, stage, rise)] = steps;
        TestReport.Write(
            $"steps at the reveal line {steps.Young:+0.0000;-0.0000} young and {steps.Late:+0.0000;-0.0000} late, {stage}, rise {rise:+0.000;-0.000;0}, seed {seed}"
        );
        return steps;
    }

    /// <summary>
    /// The doorway's glow rises or falls steadily, so each old history trails the light by the frames that it holds, and
    /// the eye turns. The revealed floor then shows no larger step beside the kept floor than under a steady glow: the
    /// glow's change draws no seam along the reveal line (#327). Before the fix a new history showed the light of its
    /// own few frames, which the old histories beside it had not reached yet, and the revealed floor stood brighter
    /// under a rising glow, and darker under a falling one, along a hard line. The metal floor shows the same of the
    /// probes' reflection.
    /// <para>
    /// Under the far wall and the ceiling the floor's reflection rises while its diffuse light falls, so each light's
    /// new histories must take their own light's lag. The metal floor shows the reflection, and the gloss floor mostly
    /// the diffuse light. With each light's own lag the steps on both floors stay within 0.014 at the five seeds. A
    /// filter that gave the reflection the diffuse light's lag drew a young step of +0.053 to +0.064 on the metal
    /// floor. One that gave the diffuse light the reflection's lag drew -0.043 to -0.048 on the gloss floor.
    /// </para>
    /// </summary>
    [Theory]
    [InlineData(Stage.Glow, true)]
    [InlineData(Stage.Glow, false)]
    [InlineData(Stage.GlowAndSparkles, true)]
    [InlineData(Stage.MetalFloor, true)]
    [InlineData(Stage.MetalFloorFarWallAndCeiling, true)]
    [InlineData(Stage.GlossFloorFarWallAndCeiling, true)]
    public void ATurnUnderAChangingGlowDrawsNoLargerStepAtTheRevealLineThanUnderASteadyGlow(Stage stage, bool rising)
    {
        float rise = rising ? GlowRise : -GlowRise;
        IReadOnlyList<(
            int Seed,
            ((float Young, float Late) Changing, (float Young, float Late) Steady) Value
        )> readings = NoisePhases.Read(seed =>
            (
                StepsAtTheRevealLine(seed: seed, stage: stage, rise: rise),
                StepsAtTheRevealLine(seed: seed, stage: stage, rise: 0)
            )
        );
        foreach ((int seed, ((float Young, float Late) changing, (float Young, float Late) steady)) in readings)
        {
            MathF
                .Abs(changing.Young)
                .Should()
                .BeLessThanOrEqualTo(
                    MathF.Abs(steady.Young) + ChangeStepBound,
                    $"a new history trails the changing light as the old histories beside it do (seed {seed})"
                );
            MathF
                .Abs(changing.Late)
                .Should()
                .BeLessThanOrEqualTo(
                    MathF.Abs(steady.Late) + ChangeStepBound,
                    $"a new history that grows as long as the old ones still shows their level (seed {seed})"
                );
        }
    }

    /// <summary>
    /// Main c4a9c32fd's steps under a steady light at the five seeds of <see cref="NoisePhases.Seeds"/>, young and
    /// late, each with its sign.
    /// </summary>
    private static readonly Dictionary<Stage, (float[] Young, float[] Late)> MainSteadySteps = new()
    {
        [Stage.Glow] = (
            [-0.0189f, -0.0177f, -0.0112f, -0.0260f, -0.0104f],
            [-0.0088f, -0.0037f, -0.0020f, -0.0155f, -0.0059f]
        ),
        [Stage.GlowAndSparkles] = (
            [-0.0118f, 0.0179f, -0.0092f, -0.0387f, 0.0312f],
            [-0.0087f, 0.0232f, 0.0040f, -0.0218f, 0.0193f]
        ),
        [Stage.LampsAlone] = (
            [0.2246f, 0.4114f, -0.7058f, -0.1068f, 0.6029f],
            [0.1840f, 0.0812f, -0.4917f, -0.1295f, 0.3554f]
        ),
        [Stage.MetalFloor] = (
            [-0.0106f, -0.0090f, 0.0079f, -0.0032f, 0.0111f],
            [-0.0088f, -0.0047f, 0.0020f, -0.0002f, -0.0003f]
        ),
    };

    /// <summary>
    /// The light is steady, so no history trails it, and the eye turns. The revealed floor then stands beside the kept
    /// floor as it does on main, to either side: a new history takes a steady light as it comes, whether a broad glow
    /// brings it or sparkles do, on a matte floor and on a metal one. The two bounds keep the step's sign. Under the
    /// steady glow main's step is negative at every seed, so a gain that lifts every new history by 2 % of its light
    /// fails there. Under the lamps alone main's step is -0.71 to +0.60, because a few sparkles bring all of the
    /// floor's light.
    /// </summary>
    [Theory]
    [InlineData(Stage.Glow)]
    [InlineData(Stage.GlowAndSparkles)]
    [InlineData(Stage.LampsAlone)]
    [InlineData(Stage.MetalFloor)]
    public void ATurnUnderASteadyLightDrawsAStepAtTheRevealLineWithinMainsRange(Stage stage)
    {
        IReadOnlyList<(int Seed, (float Young, float Late) Value)> readings = NoisePhases.Read(seed =>
            StepsAtTheRevealLine(seed: seed, stage: stage, rise: 0)
        );
        (float[] young, float[] late) = MainSteadySteps[stage];
        foreach ((int seed, (float Young, float Late) steps) in readings)
        {
            ShouldLieInMainsRange(step: steps.Young, main: young, seed: seed);
            ShouldLieInMainsRange(step: steps.Late, main: late, seed: seed);
        }
    }

    private static void ShouldLieInMainsRange(float step, float[] main, int seed) =>
        step.Should()
            .BeInRange(
                NoisePhases.LowerBoundFromMain(locked: -SteadyStepBound, mainAtSeeds: main),
                NoisePhases.BoundFromMain(locked: SteadyStepBound, mainAtSeeds: main),
                $"a steady light gives a new history no lag to match (seed {seed})"
            );

    /// <summary>
    /// The locked lower floor of the step bound where a steady panel lights the revealed floor and the rising glow
    /// lights the kept floor, paired with <see cref="NoisePhases.BoundFromMain"/> against main 71641f997's five-seed
    /// readings (after #410/#411/#412/#417, main itself reaches 0.0236 young and 0.0246 late across seeds 37 and 211).
    /// </summary>
    private const float PanelStepBound = 0.015f;

    private static readonly float PanelYoungBound = NoisePhases.BoundFromMain(
        locked: PanelStepBound,
        mainAtSeeds: [0.0091f, 0.0230f, 0.0073f, 0.0236f, 0.0012f]
    );

    private static readonly float PanelLateBound = NoisePhases.BoundFromMain(
        locked: PanelStepBound,
        mainAtSeeds: [0.0057f, 0.0098f, 0.0093f, 0.0246f, 0.0037f]
    );

    /// <summary>
    /// A steady panel lights the floor that the turn reveals, and the doorway's rising glow lights the floor that the
    /// view kept. The revealed floor's light has no lag of its own, but its new histories take the lag of the old
    /// histories beside them, which the glow lights. The step at the line stays small.
    /// </summary>
    [Fact]
    public void ATurnThatRevealsAFloorUnderASteadyPanelBesideARisingGlowDrawsASmallStepAtTheRevealLine()
    {
        IReadOnlyList<(int Seed, (float Young, float Late) Value)> readings = NoisePhases.Read(seed =>
            StepsAtTheRevealLine(seed: seed, stage: Stage.GlowAndSteadyPanel, rise: GlowRise)
        );
        foreach ((int seed, (float Young, float Late) steps) in readings)
        {
            MathF
                .Abs(steps.Young)
                .Should()
                .BeLessThanOrEqualTo(
                    PanelYoungBound,
                    $"the new histories stand at the old histories' level (seed {seed})"
                );
            MathF
                .Abs(steps.Late)
                .Should()
                .BeLessThanOrEqualTo(
                    PanelLateBound,
                    $"the new histories stand at the old histories' level (seed {seed})"
                );
        }
    }
}
