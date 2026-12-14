using System.Numerics;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The screen probes' history per pixel (screen_probe_temporal.comp, #258): it holds the probes' light long where that
/// light holds, so a still view does not boil, and follows a change of the light within a few frames. A still eye looks
/// at a floor that a glowing doorway and two small lamps light through the probes alone, as the orbit cabin's ceiling
/// takes the Earth's light through its windows (#219). A matte floor shows the probes' diffuse light, and a metal floor of
/// roughness 0.6 shows their reflection.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ProbeHistoryRenderTests
{
    /// <summary>The doorway's foot, on the floor 8 m ahead of the eye.</summary>
    private static readonly Vector3 DoorFoot = new(0, FloorHeight, -8);

    /// <summary>The eye pitched 15° down, toward the floor ahead.</summary>
    private static readonly Quaternion Look = Gpu.PitchDown(15 * MathF.PI / 180);

    /// <summary>The frames before any measure: the probes' cache and every history settle.</summary>
    private const int SettlingFrames = 120;

    /// <summary>The still frames whose light the boil reads.</summary>
    private const int BoilFrames = 60;

    /// <summary>The frames after the doorway goes dark that the response reads, and those after them that give the dark level.</summary>
    private const int ResponseFrames = 90,
        DarkSettlingFrames = 120;

    /// <summary>The share of the fall that the light may still hold above the dark level, as #243's airlock take reads it.</summary>
    private const float FallShare = 0.02f;

    private static VulkanRenderer Demo(int seed = 0) =>
        Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: true,
            noiseSeed: (uint)seed
        );

    private static MaterialDesc FloorMaterial(bool metal, float roughness) =>
        metal ? Mirror(roughness) : MaterialDesc.Color(Vector4.One, roughness: 1);

    /// <summary>The metal floor's roughness, whose reflection also reads the probes' harmonics around the mirror direction.</summary>
    private const float MetalRoughness = 0.6f;

    /// <summary>
    /// A glossy metal floor's roughness, #257's boarding floor's: its reflection reads only the probes' cells around the
    /// mirror direction (CellLobeAlpha in screen_probe_integrate.comp).
    /// </summary>
    private const float GlossyRoughness = 97 / 255f;

    /// <summary>
    /// A dark scene: the floor, a doorway 2.4 m wide and 2.5 m tall that glows on it 8 m ahead, and with
    /// <paramref name="lamps"/> two lamps of 15 cm beside it, whose few rays give the probes sparkles. The doorway is the
    /// scene's second instance. With <paramref name="swing"/>, a block of 1 m stands around its middle as the scene's last
    /// instance. Each instance has an entity of its own, so the frame history follows its motion.
    /// </summary>
    private static RenderSnapshot DoorwayOverAFloor(
        VulkanRenderer renderer,
        MaterialDesc floor,
        bool lamps,
        SwingingBlock? swing = null
    )
    {
        RenderSnapshot scene = Dark();
        scene.Instances.Add(Floor(renderer, floor));
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        scene.Instances.Add(
            Block(
                box: box,
                material: Glow(renderer, new(3, 2.8f, 2.4f)),
                center: DoorFoot + new Vector3(0, 1.25f, -0.1f),
                size: new(2.4f, 2.5f, 0.2f)
            )
        );
        MaterialId lamp = Glow(renderer, new(40, 40, 40));
        foreach (float x in lamps ? new[] { -2.5f, 2.2f } : [])
            scene.Instances.Add(
                Block(box: box, material: lamp, center: DoorFoot + new Vector3(x, 0.075f, 0), size: new(0.15f))
            );
        if (swing is SwingingBlock s)
            scene.Instances.Add(
                Block(
                    box: box,
                    material: s.Glow == Vector3.Zero
                        ? renderer.CreateMaterial(MaterialDesc.Color(Vector4.UnitW, roughness: 1))
                        : Glow(renderer, s.Glow),
                    center: s.Middle,
                    size: new(1)
                )
            );
        for (int i = 0; i < scene.Instances.Count; i++)
        {
            RenderInstance instance = scene.Instances[i];
            instance.EntityIndex = (uint)(2 + i);
            instance.EntityGeneration = 1;
            scene.Instances[i] = instance;
        }
        scene.Camera.Rotation = Look;
        scene.Camera.PreviousRotation = Look;
        return scene;
    }

    /// <summary>
    /// Turns the whole of <paramref name="scene"/>, its instances as <paramref name="start"/> placed them and the eye, by
    /// <paramref name="angle"/> rad about the vertical through the eye, from <paramref name="angle"/> − <paramref name="step"/>
    /// in the last frame: a ship that turns with its cabin's eye, as the orbit's ship turns along its orbit.
    /// </summary>
    private static void Turn(RenderSnapshot scene, IReadOnlyList<RenderInstance> start, float angle, float step)
    {
        var now = Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle);
        var last = Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle - step);
        for (int i = 0; i < start.Count; i++)
        {
            RenderInstance instance = start[i];
            instance.Position = Vector3.Transform(start[i].Position, now);
            instance.PositionInHome = instance.Position;
            instance.Rotation = now * start[i].Rotation;
            instance.PreviousPosition = Vector3.Transform(start[i].Position, last);
            instance.PreviousRotation = last * start[i].Rotation;
            scene.Instances[i] = instance;
        }
        scene.Camera.Rotation = now * Look;
        scene.Camera.PreviousRotation = last * Look;
    }

    /// <summary>The floor's rows nearer than the doorway's foot.</summary>
    private static (int Top, int Bottom) FloorRows()
    {
        Vector2 foot = Gpu.Project(point: DoorFoot, cameraRotation: Look, width: Width, height: Height);
        return ((int)MathF.Ceiling(foot.Y) + 3, Height - 1);
    }

    private static float[,] LuminanceOf(float[] rgba)
    {
        float[,] luminance = new float[Height, Width];
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
        {
            int at = 4 * (y * Width + x);
            luminance[y, x] = 0.2126f * rgba[at] + 0.7152f * rgba[at + 1] + 0.0722f * rgba[at + 2];
        }
        return luminance;
    }

    /// <summary>The mean of the floor's rows of <paramref name="luminance"/> over the blocks of 16 × 16 pixels that they hold whole, block by block.</summary>
    private static float[] BlockMeans(float[,] luminance)
    {
        const int side = 16;
        (int top, int bottom) = FloorRows();
        int rows = (bottom - top + 1) / side;
        int columns = Width / side;
        float[] means = new float[rows * columns];
        for (int by = 0; by < rows; by++)
        for (int bx = 0; bx < columns; bx++)
        {
            float sum = 0;
            for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
                sum += luminance[top + by * side + y, bx * side + x];
            means[by * columns + bx] = sum / (side * side);
        }
        return means;
    }

    private static void Step(VulkanRenderer renderer, RenderSnapshot scene)
    {
        scene.Time += FrameHistoryTesting.FilmStep;
        renderer.Render(scene, 1f);
    }

    /// <summary>
    /// The boil of the floor under a still eye: the spread over <see cref="BoilFrames"/> frames of each block's mean light,
    /// averaged over the blocks, as a share of the floor's mean light. #243's 7-window measure reads the same spread of
    /// blocks over time on the orbit ceiling. The arguments are those of <see cref="StillFrames"/>.
    /// </summary>
    private static float StillBoil(
        bool metal,
        float turn = 0,
        bool stillDoorway = false,
        float roughness = MetalRoughness,
        SwingingBlock? swing = null,
        int seed = 0
    )
    {
        List<float[]> frames =
        [
            .. StillFrames(
                    metal: metal,
                    turn: turn,
                    stillDoorway: stillDoorway,
                    roughness: roughness,
                    swing: swing,
                    seed: seed
                )
                .Select(BlockMeans),
        ];
        int blocks = frames[0].Length;
        float spread = 0,
            light = 0;
        for (int b = 0; b < blocks; b++)
        {
            float mean = frames.Average(f => f[b]);
            spread += MathF.Sqrt(frames.Average(f => (f[b] - mean) * (f[b] - mean)));
            light += mean;
        }
        return spread / light;
    }

    /// <summary>
    /// The luminance of <see cref="BoilFrames"/> frames of the floor under a still eye, after <see cref="SettlingFrames"/>.
    /// With <paramref name="turn"/>, the whole scene turns with the eye by that many rad per frame (<see cref="Turn"/>), so
    /// the eye sees the same view. With <paramref name="stillDoorway"/>, the doorway stands still in the world while the
    /// rest turns. A metal floor has <paramref name="roughness"/>. With <paramref name="swing"/>, a block swings
    /// (<see cref="Swing"/>). The renderer draws at noise seed <paramref name="seed"/> (<see cref="NoisePhases"/>).
    /// </summary>
    private static List<float[,]> StillFrames(
        bool metal,
        float turn = 0,
        bool stillDoorway = false,
        float roughness = MetalRoughness,
        SwingingBlock? swing = null,
        int seed = 0
    )
    {
        VulkanRenderer renderer = Demo(seed);
        try
        {
            RenderSnapshot scene = DoorwayOverAFloor(
                renderer: renderer,
                floor: FloorMaterial(metal, roughness),
                lamps: true,
                swing: swing
            );
            RenderInstance[] start = [.. scene.Instances];
            int drawn = 0;
            void Next()
            {
                if (turn != 0)
                    Turn(scene: scene, start: start, angle: turn * drawn, step: drawn == 0 ? 0 : turn);
                if (stillDoorway)
                    scene.Instances[1] = start[1];
                if (swing is SwingingBlock s)
                    Swing(scene: scene, middle: s.Middle, drawn: drawn);
                drawn++;
                Step(renderer, scene);
            }
            for (int frame = 0; frame < SettlingFrames; frame++)
                Next();
            var frames = new List<float[,]>();
            for (int frame = 0; frame < BoilFrames; frame++)
            {
                Next();
                frames.Add(LuminanceOf(renderer.ReadHdr()));
            }
            return frames;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The frames after the doorway goes dark until the floor's mean light stays within <see cref="FallShare"/> of the
    /// fall above its dark level. The doorway is the scene's only light, as the airlock's chamber has only the light
    /// through its door in #243's take, and it goes dark by its material alone: no instance moves. The renderer draws at
    /// noise seed <paramref name="seed"/> (<see cref="NoisePhases"/>).
    /// </summary>
    private static int FramesToFollowTheDark(bool metal, int seed)
    {
        VulkanRenderer renderer = Demo(seed);
        try
        {
            RenderSnapshot scene = DoorwayOverAFloor(
                renderer: renderer,
                floor: FloorMaterial(metal, MetalRoughness),
                lamps: false
            );
            for (int frame = 0; frame < SettlingFrames; frame++)
                Step(renderer, scene);
            float lit = BlockMeans(LuminanceOf(renderer.ReadHdr())).Average();
            RenderInstance doorway = scene.Instances[1];
            doorway.Material = Glow(renderer, Vector3.Zero);
            scene.Instances[1] = doorway;
            var levels = new List<float>();
            for (int frame = 0; frame < ResponseFrames; frame++)
            {
                Step(renderer, scene);
                levels.Add(BlockMeans(LuminanceOf(renderer.ReadHdr())).Average());
            }
            for (int frame = 0; frame < DarkSettlingFrames; frame++)
                Step(renderer, scene);
            float dark = BlockMeans(LuminanceOf(renderer.ReadHdr())).Average();
            float allowed = FallShare * (lit - dark);
            int last = levels.FindLastIndex(level => MathF.Abs(level - dark) > allowed);
            return last + 1;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Under a still eye, the floor that the probes light boils at most <see cref="StillBoilBound"/> of its mean light:
    /// the history holds about 48 frames where the light holds (#258, criterion 4).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStillFloorThatTheProbesLightBoilsLittle(bool metal)
    {
        IReadOnlyList<(int Seed, float Value)> boils = NoisePhases.Read(seed => StillBoil(metal: metal, seed: seed));
        foreach ((int seed, float boil) in boils)
            TestReport.Write($"boil {boil:F4} of the mean light, {(metal ? "metal 0.6" : "matte")} floor, seed {seed}");
        foreach ((int seed, float boil) in boils)
            boil.Should()
                .BeLessThanOrEqualTo(StillBoilBound, $"the history runs long where the light holds (seed {seed})");
    }

    /// <summary>
    /// The whole scene turns with the eye by <see cref="ShipTurn"/> per frame, as the orbit's ship turns with its cabin, and
    /// the floor that the probes light boils at most <see cref="StillBoilBound"/>, as under a still eye: the parts of one
    /// ship move together, so their light is no news to each other's probes (#258, MOVED CELLS in screen_probe.glsl).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFloorThatTurnsWithTheEyeAndItsLightsBoilsLittle(bool metal)
    {
        IReadOnlyList<(int Seed, float Value)> boils = NoisePhases.Read(seed =>
            StillBoil(metal: metal, turn: ShipTurn, seed: seed)
        );
        foreach ((int seed, float boil) in boils)
            TestReport.Write(
                $"boil {boil:F4} of the mean light, {(metal ? "metal 0.6" : "matte")} floor turning with the eye, seed {seed}"
            );
        foreach ((int seed, float boil) in boils)
            boil.Should()
                .BeLessThanOrEqualTo(StillBoilBound, $"the turning scene shows the eye a still view (seed {seed})");
    }

    /// <summary>The turn of the ship per frame, in rad: 0.06 rad/s, far faster than an orbit's turn and far above the rounding of a step.</summary>
    private const float ShipTurn = 0.001f;

    /// <summary>
    /// The floor, its lamps and the eye turn by <see cref="SlowTurn"/> per frame past the glowing doorway, which stands still
    /// in the world, as the orbit's ship turns past the Earth, and the floor boils at most <see cref="StillBoilBound"/>, as
    /// under a still eye: the doorway's light moves far less than a probe cell over the long history, so the box follows it
    /// (#258, THE MOVED HITS in screen_probe_trace.comp). The doorway moves at most 0.4 mm per frame apart from the floor,
    /// which the eye, 7 m and more away, sees as at most about 6 · 10⁻⁵ rad per frame.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFloorThatTurnsSlowlyPastAStillDoorwayBoilsLittle(bool metal)
    {
        IReadOnlyList<(int Seed, float Value)> boils = NoisePhases.Read(seed =>
            StillBoil(metal: metal, turn: SlowTurn, stillDoorway: true, seed: seed)
        );
        foreach ((int seed, float boil) in boils)
            TestReport.Write(
                $"boil {boil:F4} of the mean light, {(metal ? "metal 0.6" : "matte")} floor turning past the doorway, seed {seed}"
            );
        foreach ((int seed, float boil) in boils)
            boil.Should().BeLessThanOrEqualTo(StillBoilBound, $"the doorway's light changes slowly (seed {seed})");
    }

    /// <summary>
    /// The slow turn per frame, in rad: 2.5 times the orbit's ship's turn against the Earth, 1.9 · 10⁻⁵. Where any motion
    /// apart marked the light as new, this turn boiled the matte floor at 0.23 and the metal one at 0.31.
    /// </summary>
    private const float SlowTurn = 5e-5f;

    /// <summary>
    /// A glossy metal floor of roughness 0.38, the deck's, its lamps and the eye turn past a distant glowing doorway at
    /// twice the rate at which the station's deck sees the Earth turn (#277). The doorway's light moves on the floor
    /// slowly against the long history, so the history carries it: the floor flickers at most
    /// <see cref="LampFlickerBound"/>, and with the doorway alone, its light lags the doorway's by at most
    /// <see cref="TwiceTheDecksTurnLagBound"/> rad. Where every hit that moved faster than 10⁻³ rad per frame
    /// marked its light as new, the floor flickered as the deck's floor mottled where the Earth's light marked its
    /// probes.
    /// </summary>
    [Fact]
    public void AGlossyFloorUnderADistantLightThatTurnsAtTwiceTheDecksRateStaysCalmAndFollows()
    {
        IReadOnlyList<(int Seed, (float Flicker, float Lag) Value)> readings = NoisePhases.Read(seed =>
            (
                UnderATurningDistantLight(turn: 2 * DeckTurn, lamps: true, seed: seed).Flicker,
                UnderATurningDistantLight(turn: 2 * DeckTurn, lamps: false, seed: seed).Lag
            )
        );
        foreach ((int seed, (float flicker, float lag)) in readings)
            TestReport.Write(
                $"flicker {flicker:F4}, lag {lag:F4} rad, the light turning at 2 times the deck's rate, seed {seed}"
            );
        foreach ((int seed, (float flicker, float lag)) in readings)
        {
            flicker
                .Should()
                .BeLessThanOrEqualTo(
                    LampFlickerBound,
                    $"the long history carries a slow change of the light (seed {seed})"
                );
            lag.Should()
                .BeLessThanOrEqualTo(
                    TwiceTheDecksTurnLagBound,
                    $"the box follows what the long history misses (seed {seed})"
                );
        }
    }

    /// <summary>
    /// The glossy floor and the eye turn past the distant doorway at 10 times the deck's rate, and the floor's light lags
    /// the doorway's by at most <see cref="TurnLagBound"/> rad: the doorway's light moves on the floor faster than the
    /// long history can carry, so the history follows it within a few frames (#277). With no motion-apart marks, it lagged
    /// by 0.128 rad.
    /// </summary>
    [Fact]
    public void AGlossyFloorUnderADistantLightThatTurnsAtTenTimesTheDecksRateFollows()
    {
        IReadOnlyList<(int Seed, float Value)> lags = NoisePhases.Read(seed =>
            UnderATurningDistantLight(turn: 10 * DeckTurn, lamps: false, seed: seed).Lag
        );
        foreach ((int seed, float lag) in lags)
            TestReport.Write($"lag {lag:F4} rad, the light turning at 10 times the deck's rate, seed {seed}");
        foreach ((int seed, float lag) in lags)
            lag.Should()
                .BeLessThanOrEqualTo(TurnLagBound, $"the history follows a fast change of the light (seed {seed})");
    }

    /// <summary>
    /// The glossy floor, its lamps and the eye turn past the distant doorway at 2.5 times the deck's rate, where the
    /// doorway's light changes by about 0.32 over the long history, just past where the history starts to follow it,
    /// and the floor flickers at most <see cref="LampFlickerBound"/> (#277). The history's weight rises smoothly with
    /// the change, so a light near that edge follows a little. Where any change
    /// past the edge followed in full, the probes' marks came and went from frame to frame, and the floor flickered.
    /// </summary>
    [Fact]
    public void AGlossyFloorUnderADistantLightThatTurnsWhereItsHistoryStartsToFollowStaysCalm()
    {
        IReadOnlyList<(int Seed, float Value)> flickers = NoisePhases.Read(seed =>
            UnderATurningDistantLight(turn: 2.5f * DeckTurn, lamps: true, seed: seed).Flicker
        );
        foreach ((int seed, float flicker) in flickers)
            TestReport.Write($"flicker {flicker:F4}, the light turning at 2.5 times the deck's rate, seed {seed}");
        foreach ((int seed, float flicker) in flickers)
            flicker
                .Should()
                .BeLessThanOrEqualTo(
                    LampFlickerBound,
                    $"the history's weight rises smoothly with the change (seed {seed})"
                );
    }

    /// <summary>
    /// The light turns at 2.5 times the deck's rate, as above, while the black block swings behind the eye, where the
    /// floor's probes see it move fast but no floor pixel's mirror direction meets it, and the floor flickers at most
    /// <see cref="LampFlickerBound"/> (#277). The block's fast change marks other cells of the same probes than the
    /// doorway's slow one, and the reflection follows by the change of the cells that it reads.
    /// </summary>
    [Fact]
    public void AGlossyFloorUnderADistantLightThatTurnsWhereItsHistoryStartsToFollowStaysCalmWhileABlockSwingsBehindTheEye()
    {
        IReadOnlyList<(int Seed, float Value)> flickers = NoisePhases.Read(seed =>
            UnderATurningDistantLight(turn: 2.5f * DeckTurn, lamps: true, swing: true, seed: seed).Flicker
        );
        foreach ((int seed, float flicker) in flickers)
            TestReport.Write(
                $"flicker {flicker:F4}, the light turning at 2.5 times the deck's rate, the block swinging, seed {seed}"
            );
        foreach ((int seed, float flicker) in flickers)
            flicker
                .Should()
                .BeLessThanOrEqualTo(
                    LampFlickerBound,
                    $"the reflection reads the change of its own cells (seed {seed})"
                );
    }

    /// <summary>
    /// The glossy floor and the eye turn at half the deck's rate past the distant doorway alone, with no lamps, and the
    /// floor flickers at most <see cref="CalmShare"/> times as much as when nothing turns (#279). Without the lamps'
    /// sparkles, whose noise widens each pixel's box and raises the still view's flicker, the doorway's slowly moving
    /// edge leaves the box. Where the long history then moved to the box's edge and held ShortCap frames, its light
    /// followed in steps, and the floor flickered 2.2 times as much as the still view, and 3.3 times at the deck's rate.
    /// With the history cut in the share by which it left the box, 1.25 times, and 1.6 times at the deck's rate. So this
    /// test does not cover the deck's own rate at this scene's contrast. The doorway's edge against the black changes the
    /// light faster than any shape on the deck's floor, whose flicker under the spin is 1.12 times the spin-stopped view's
    /// with the cut. No measure ties half the rate to the deck. It is a rate at which main fails the bound and the cut
    /// passes it.
    /// </summary>
    [Fact]
    public void AGlossyFloorUnderADistantLightWithoutSparklesThatTurnsAtHalfTheDecksRateStaysCalm()
    {
        IReadOnlyList<(int Seed, (float Still, float Turning) Value)> readings = NoisePhases.Read(seed =>
            (
                UnderATurningDistantLight(turn: 0, lamps: false, seed: seed).Flicker,
                UnderATurningDistantLight(turn: DeckTurn / 2, lamps: false, seed: seed).Flicker
            )
        );
        foreach ((int seed, (float still, float flicker)) in readings)
            TestReport.Write(
                $"flicker {flicker:F4} against {still:F4} still, the light without lamps turning at half the deck's rate, seed {seed}"
            );
        foreach ((int seed, (float still, float flicker)) in readings)
            flicker
                .Should()
                .BeLessThanOrEqualTo(
                    CalmShare * still,
                    $"the long history carries the slow edge of the light (seed {seed})"
                );
    }

    /// <summary>
    /// The rate, in rad per frame, at which the station's deck sees the Earth turn: the station's spin (#270). The deck's
    /// probes see the Earth's light move by this angle per frame.
    /// </summary>
    private const float DeckTurn = 1.19e-3f;

    /// <summary>
    /// The most flicker of the floor without lamps under the turning light, as a share of its flicker when nothing
    /// turns. The fault that this bound catches flickered at 2.2 times the still view (#279's main).
    /// </summary>
    private const float CalmShare = 1.5f;

    /// <summary>
    /// The most flicker of the floor with its lamps under the turning light (<see cref="UnderATurningDistantLight"/>).
    /// Main e0cf1a686 flickers at most at 0.0236, at 2.5 times the deck's rate with the block swinging, and the bound
    /// is that plus the run-to-run spread, which is 0: two runs of each tree give the same flicker. #277's fault, the
    /// follow ramp to 0.4, put back on #286's head, flickered at 0.0741 at 2.5 times the deck's rate. A bound as a
    /// share of the still view's flicker failed #298's fix: its sparkle room kept more of the lamps' light whole and
    /// halved the still view's flicker, from 0.0141 to 0.0071, while the turning views fell from 0.0213 and 0.0236 to
    /// 0.0124 and 0.0137.
    /// </summary>
    private const float LampFlickerBound = 0.0236f;

    /// <summary>
    /// The most angle, in rad, by which the turning floor's light may lag the doorway's: about a tenth of the reflection's
    /// lobe at roughness 0.38, and 3 frames at 10 times the deck's rate.
    /// </summary>
    private const float TurnLagBound = 0.04f;

    /// <summary>
    /// The most lag, in rad, of the light turning at twice the deck's rate (#314, <see cref="NoisePhases.BoundFromMain"/>):
    /// main c62b19407 reads 0.0359, 0.0394, 0.0370, 0.0424 and 0.0389 rad at seeds 0, 37, 101, 211 and 503, and its
    /// worst plus one deviation (0.0022 rad) gives 0.0446 rad. The old bound was <see cref="TurnLagBound"/>, 0.04 rad, a
    /// tenth of the lobe, a feature target that main misses at seed 211 and that seed 0 met by its luck. The turn at 10
    /// times the deck's rate keeps <see cref="TurnLagBound"/> at every seed. The orchestrator of #314 approved this move on 2026-12-13.
    /// </summary>
    private static readonly float TwiceTheDecksTurnLagBound = NoisePhases.BoundFromMain(
        locked: TurnLagBound,
        mainAtSeeds: [0.0359f, 0.0394f, 0.0370f, 0.0424f, 0.0389f]
    );

    /// <summary>
    /// Turns the glossy floor, with <paramref name="lamps"/> its lamps, and the eye by <paramref name="turn"/> rad per
    /// frame for <see cref="SettlingFrames"/> and <see cref="BoilFrames"/> frames past the doorway, which stands still in
    /// the world <see cref="FarDoorway"/> times as far from the eye and as large, so that the eye sees it as before and
    /// every probe sees its light move by the turn, as the deck's probes see the Earth's. The doorway stands straight ahead
    /// in the last frame, and the view then holds still for <see cref="SettlingFrames"/> frames. The flicker is the root
    /// mean square of each block's second difference from frame to frame over the last <see cref="BoilFrames"/> turning
    /// frames, over √6, so that a smooth change of the light drops out and a light that holds gives its spread, summed
    /// over the blocks as a share of the floor's light. The lag is the angle by which the floor's light-weighted middle
    /// column in the last turning frame lies from that of the settled still view: the columns between them over the
    /// columns that the light moved per frame, a line's slope over the last <see cref="LagFitFrames"/> frames, times
    /// <paramref name="turn"/>. With no turn, it is 0. With <paramref name="swing"/>, the black block swings behind the
    /// eye all the while.
    /// The renderer draws at noise seed <paramref name="seed"/> (<see cref="NoisePhases"/>).
    /// </summary>
    private static (float Flicker, float Lag) UnderATurningDistantLight(
        float turn,
        bool lamps,
        bool swing = false,
        int seed = 0
    )
    {
        VulkanRenderer renderer = Demo(seed);
        try
        {
            RenderSnapshot scene = DoorwayOverAFloor(
                renderer: renderer,
                floor: FloorMaterial(metal: true, GlossyRoughness),
                lamps: lamps,
                swing: swing ? BehindTheEye : null
            );
            RenderInstance doorway = scene.Instances[1];
            doorway.Position *= FarDoorway;
            doorway.PositionInHome = doorway.Position;
            doorway.PreviousPosition = doorway.Position;
            doorway.Scale *= FarDoorway;
            doorway.PreviousScale = doorway.Scale;
            doorway.BoundingRadius *= FarDoorway;
            scene.Instances[1] = doorway;
            RenderInstance[] start = [.. scene.Instances];
            const int turning = SettlingFrames + BoilFrames;
            var frames = new List<float[]>();
            var middles = new List<float>();
            for (int drawn = 0; drawn < turning; drawn++)
            {
                Turn(scene: scene, start: start, angle: turn * (drawn - (turning - 1)), step: drawn == 0 ? 0 : turn);
                scene.Instances[1] = start[1];
                if (swing)
                    Swing(scene: scene, middle: BehindTheEye.Middle, drawn: drawn);
                Step(renderer, scene);
                if (drawn < SettlingFrames)
                    continue;
                float[,] luminance = LuminanceOf(renderer.ReadHdr());
                frames.Add(BlockMeans(luminance));
                middles.Add(MiddleColumn(luminance));
            }
            float light = frames.Sum(f => f.Sum()) / frames.Count;
            float flicker = 0;
            for (int b = 0; b < frames[0].Length; b++)
            {
                double squares = 0;
                for (int t = 1; t + 1 < frames.Count; t++)
                    squares += Math.Pow(frames[t + 1][b] - 2 * frames[t][b] + frames[t - 1][b], 2);
                flicker += (float)Math.Sqrt(squares / (frames.Count - 2) / 6);
            }
            if (turn == 0)
                return (flicker / light, 0);
            for (int drawn = 0; drawn < SettlingFrames; drawn++)
            {
                Turn(scene: scene, start: start, angle: 0, step: 0);
                scene.Instances[1] = start[1];
                if (swing)
                    Swing(scene: scene, middle: BehindTheEye.Middle, drawn: turning + drawn);
                Step(renderer, scene);
            }
            float[] fitted = [.. middles.TakeLast(LagFitFrames)];
            double centre = (fitted.Length - 1) / 2.0;
            double motion =
                fitted.Select((m, i) => (i - centre) * m).Sum()
                / fitted.Select((_, i) => (i - centre) * (i - centre)).Sum();
            double columns = middles[^1] - MiddleColumn(LuminanceOf(renderer.ReadHdr()));
            return (flicker / light, (float)Math.Abs(columns / motion * turn));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// How many times as far from the eye and as large as the doorway the turning light stands: 200 m away, where a floor
    /// probe's distance from the eye and from the doorway's points differ by a few hundredths.
    /// </summary>
    private const float FarDoorway = 25;

    /// <summary>The frames whose middle columns give the turning light's motion on the screen.</summary>
    private const int LagFitFrames = 20;

    /// <summary>The light-weighted mean column of the floor's rows of <paramref name="luminance"/>.</summary>
    private static float MiddleColumn(float[,] luminance)
    {
        (int top, int bottom) = FloorRows();
        double weighted = 0,
            sum = 0;
        for (int y = top; y <= bottom; y++)
        for (int x = 0; x < Width; x++)
        {
            weighted += x * (double)luminance[y, x];
            sum += luminance[y, x];
        }
        return (float)(weighted / sum);
    }

    /// <summary>
    /// A black block swings behind the eye, where the floor's probes find it in their hemisphere but no floor pixel's mirror
    /// direction meets it, and the glossy metal floor boils at most <see cref="StillBoilBound"/>, as under a still eye: the
    /// block's moved cells mark the floor's diffuse light, whose hemisphere holds them, and not its reflection, whose lobe
    /// does not (#258, THE MOVED MARK in screen_probe_integrate.comp). The block is black, so its motion changes no light.
    /// </summary>
    [Fact]
    public void AGlossyFloorsReflectionHoldsItsHistoryWhileABlockSwingsBehindTheEye()
    {
        IReadOnlyList<(int Seed, float Value)> boils = NoisePhases.Read(seed =>
            StillBoil(metal: true, roughness: GlossyRoughness, swing: BehindTheEye, seed: seed)
        );
        foreach ((int seed, float boil) in boils)
            TestReport.Write(
                $"boil {boil:F4} of the mean light, metal {GlossyRoughness:F2} floor, a block swinging behind the eye, seed {seed}"
            );
        foreach ((int seed, float boil) in boils)
            boil.Should()
                .BeLessThanOrEqualTo(
                    StillBoilBound,
                    $"the swinging block lies outside the reflection's lobe (seed {seed})"
                );
    }

    /// <summary>
    /// A glowing block swings over the floor, above the eye's view, where the floor's mirror directions near the screen's
    /// bottom meet it, and the floor's light changes no more from one probe tile to the next than from pixel to pixel
    /// inside the tiles (#270). Two parts of the integration drew the tiles' squares (screen_probe_integrate.comp): the
    /// moved mark, which marked every pixel of a tile alike where a probe around it found the block's light new (THE MOVED
    /// MARK), and the probes' tent, which reached probes that the pixel's tiles let go at the tiles' edges. Main gave 3.54
    /// on the matte floor and 4.03 on the metal one, the continuous tent alone 0.97 and 2.38, and both fixes 0.86 and
    /// 0.98. The deck's floor showed the squares where the turning Earth's light through the deck's opening marked its
    /// probes.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMovedLightDrawsNoProbeTilesOnTheFloor(bool metal)
    {
        IReadOnlyList<(int Seed, (float Columns, float Rows) Value)> readings = NoisePhases.Read(seed =>
            TileEdgeRatios(StillFrames(metal: metal, roughness: GlossyRoughness, swing: AboveTheView, seed: seed))
        );
        foreach ((int seed, (float columns, float rows)) in readings)
            TestReport.Write(
                $"change across the tiles' edges {columns:F4} times that around them in columns and {rows:F4} in rows, "
                    + $"{(metal ? "metal 0.38" : "matte")} floor, seed {seed}"
            );
        foreach ((int seed, (float columns, float rows)) in readings)
            Math.Max(columns, rows)
                .Should()
                .BeLessThanOrEqualTo(TileEdgeBound, $"the moved mark follows no tile's edge (seed {seed})");
    }

    /// <summary>A block that glows as bright as the doorway and swings 4.5 m above the floor and 8 m ahead of the eye.</summary>
    private static readonly SwingingBlock AboveTheView = new(new(0, 3, -8), new(3, 3, 3));

    /// <summary>The side of a probe's tile, in pixels: ProbeTile in screen_probe.glsl.</summary>
    private const int ProbeTile = 16;

    /// <summary>
    /// The change of the floor's luminance from a pixel to the next across the probe tiles' edges, over the mean change
    /// of the <see cref="ProbeTile"/> pairs of pixels centered on each edge, summed over the edges of all
    /// <paramref name="frames"/>, in columns and in rows. The mean over a whole tile keeps the floor's smooth change,
    /// such as the fall of a reflection's light from the doorway down the screen, and drops the tiles' own, so a light
    /// that follows no tile gives about 1 on each axis. A ratio over all the pairs inside the tiles counted that smooth
    /// change too: on main e0cf1a686 the rows' fall from the doorway gave 0.82 and the columns 1.14, whose mean hid the
    /// columns' excess (#298). The test bounds the worse axis, since a tile fault can show on one axis alone.
    /// </summary>
    private static (float Columns, float Rows) TileEdgeRatios(IReadOnlyList<float[,]> frames)
    {
        (int top, int bottom) = FloorRows();
        const int half = ProbeTile / 2;
        double columnEdges = 0,
            columnAround = 0,
            rowEdges = 0,
            rowAround = 0;
        foreach (float[,] luminance in frames)
        {
            float Across(int y, int x) => Math.Abs(luminance[y, x + 1] - luminance[y, x]);
            float Down(int y, int x) => Math.Abs(luminance[y + 1, x] - luminance[y, x]);
            for (int y = top; y <= bottom; y++)
            for (int x = half; x + half < Width; x++)
                if ((x + 1) % ProbeTile == 0)
                {
                    columnEdges += Across(y, x);
                    for (int k = x - half; k < x + half; k++)
                        columnAround += Across(y, k) / ProbeTile;
                }
            for (int y = top + half; y + half <= bottom; y++)
                if ((y + 1) % ProbeTile == 0)
                    for (int x = 0; x < Width; x++)
                    {
                        rowEdges += Down(y, x);
                        for (int k = y - half; k < y + half; k++)
                            rowAround += Down(k, x) / ProbeTile;
                    }
        }
        return ((float)(columnEdges / columnAround), (float)(rowEdges / rowAround));
    }

    /// <summary>
    /// The most change across the tiles' edges, as a share of that around them, on either axis
    /// (<see cref="TileEdgeRatios"/>). Main e0cf1a686 reads 1.107 in columns and 1.043 in rows on the metal floor, and
    /// #298's fix 1.115 and 1.047. The excess of about 8% comes from the probes' tent (screen_probe_integrate.comp):
    /// each tile holds one probe at a jittered pixel, so the middles between neighbor probes gather at the tiles'
    /// edges, and the tent's blend changes fastest at those middles. The bound is main's worse axis plus 0.03, the
    /// larger of that and the run-to-run spread, which is 0. The fault that this test catches, #270's tiles before its
    /// fix (4b9ef6718), reads 3.56 on the matte floor's worse axis and 4.01 on the metal one's, and read 3.54 and 4.03
    /// by the earlier measure. #292's fix reads 1.147 on the metal floor, against main 58eee5bde's 1.115: a probe off
    /// the pixel's plane no longer dilutes the light with the directions that it does not know (THE KNOWN SHARE in
    /// screen_probe.glsl). A video of the measured frames, main beside the fix at game speed and one exposure, shows no
    /// squares on either, so the bound is 1.16, still far below the fault's 3.56 and 4.01. A bound of 1.15 passed by
    /// 0.003, which the next small change would break.
    ///
    /// Since #314 the bound is 1.16 or main c62b19407's worst over the five seeds plus one deviation, where that lies
    /// higher (<see cref="NoisePhases.BoundFromMain"/>). The metal floor's columns read 1.1437, 1.0911, 1.1034, 1.1244 and
    /// 1.1494 at seeds 0, 37, 101, 211 and 503, the worst axis of the two floors, and their worst plus one deviation
    /// (0.0225) gives 1.172. The other three axes stay under 1.16 by that rule. 1.16 came from a video judgment, a
    /// target that main sits on: its worst, 1.1494 at seed 503, lies within one deviation of it. The orchestrator of #314 approved this move on 2026-12-13.
    /// </summary>
    private static readonly float TileEdgeBound = NoisePhases.BoundFromMain(
        locked: 1.16f,
        mainAtSeeds: [1.1437f, 1.0911f, 1.1034f, 1.1244f, 1.1494f]
    );

    /// <summary>A block of 1 m that swings around <paramref name="Middle"/> and glows with <paramref name="Glow"/>, or is black where that is 0.</summary>
    private readonly record struct SwingingBlock(Vector3 Middle, Vector3 Glow);

    /// <summary>A black block that swings 2.5 m behind the eye and 1 m above it.</summary>
    private static readonly SwingingBlock BehindTheEye = new(new(0, 1, 2.5f), Vector3.Zero);

    /// <summary>
    /// Places the swinging block, the scene's last instance, for frame <paramref name="drawn"/>: up to 1 m to either side
    /// of <paramref name="middle"/> in a swing of 60 frames, so it moves up to 0.1 m per frame. At the distances of a
    /// few m of the tests' blocks, its light changes far past FollowFull over the long history (THE MOVED HITS in
    /// screen_probe_trace.comp).
    /// </summary>
    private static void Swing(RenderSnapshot scene, Vector3 middle, int drawn)
    {
        Vector3 At(int frame) => middle + new Vector3(MathF.Sin(frame * MathF.Tau / 60), 0, 0);
        int last = scene.Instances.Count - 1;
        RenderInstance block = scene.Instances[last];
        block.Position = At(drawn);
        block.PositionInHome = block.Position;
        block.PreviousPosition = At(drawn - 1);
        scene.Instances[last] = block;
    }

    /// <summary>
    /// When the doorway goes dark, the floor that the probes light falls to within 2% of its dark level in at most
    /// <see cref="FollowBound"/> frames: the history leaves its long run where the new light leaves its box (#258).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenTheDoorwayGoesDarkTheFloorThatTheProbesLightFollowsWithinAFewFrames(bool metal)
    {
        IReadOnlyList<(int Seed, int Value)> follows = NoisePhases.Read(seed => FramesToFollowTheDark(metal, seed));
        foreach ((int seed, int frames) in follows)
            TestReport.Write($"follows in {frames} frames, {(metal ? "metal 0.6" : "matte")} floor, seed {seed}");
        foreach ((int seed, int frames) in follows)
            frames
                .Should()
                .BeLessThanOrEqualTo(FollowBound, $"the history follows a change of the light (seed {seed})");
    }

    /// <summary>
    /// A uniform blue sky over a settled metal floor dims by <see cref="DimShare"/>, and after
    /// <see cref="DimSettlingFrames"/> frames the reflection's long history over the floor holds the probes' fresh
    /// reflection within <see cref="DimmedHistoryBound"/> on average over <see cref="DimMeasuredFrames"/> frames (#378).
    /// The long history blends 1/48 of each frame into a shared-exponent word. Blue sets the word's exponent, so green,
    /// which gives most of the luminance, steps by about 1 % to 2 % of its own light. A store that rounds to the nearest
    /// word keeps the history where the blend moves it by less than half a step, and the fresh light's frame noise of
    /// about 8 % did not shake it loose: on main, this floor's history held 3.5 % to 3.7 % above its light at the five
    /// seeds, and with random rounding within 0.1 %. The orbit cabin, which the Earth's blue light fills, held its
    /// reflection's long history 1.0 % to 2.6 % above its light at the five seeds on main, and 0.0 % to 1.6 % with random
    /// rounding.
    /// </summary>
    [Fact]
    public void TheReflectionsLongHistoryFollowsABlueSkyThatDimsALittle()
    {
        IReadOnlyList<(int Seed, float Value)> errors = NoisePhases.Read(HistoryErrorAfterADim);
        foreach ((int seed, float error) in errors)
            TestReport.Write(
                $"long reflection history off the fresh light by {error:P2} after a dim of {DimShare:P0}, seed {seed}"
            );
        foreach ((int seed, float error) in errors)
            MathF
                .Abs(error)
                .Should()
                .BeLessThanOrEqualTo(
                    DimmedHistoryBound,
                    $"the long history follows a small change of the light (seed {seed})"
                );
    }

    /// <summary>
    /// The reflection's long history over the probes' fresh reflection, less 1, as luminance summed over the floor's
    /// pixels below <see cref="DimFirstRow"/> and over <see cref="DimMeasuredFrames"/> frames, after the blue sky over the
    /// metal floor dims by <see cref="DimShare"/> (<see cref="TheReflectionsLongHistoryFollowsABlueSkyThatDimsALittle"/>).
    /// The renderer draws at noise seed <paramref name="seed"/>.
    /// </summary>
    private static float HistoryErrorAfterADim(int seed)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            upscaling: new NoUpscaling(),
            screenTrace: ScreenTrace.Default,
            screenProbes: true,
            noiseSeed: (uint)seed
        );
        try
        {
            RenderSnapshot scene = Gray(1);
            scene.Ambient.SkyColor = BlueSky;
            scene.Ambient.GroundColor = BlueSky;
            scene.Instances.Add(Floor(renderer, Mirror(MetalRoughness)));
            scene.Camera.Rotation = Look;
            scene.Camera.PreviousRotation = Look;
            for (int frame = 0; frame < SettlingFrames; frame++)
                Step(renderer, scene);
            scene.Ambient.Intensity = 1 - DimShare;
            for (int frame = 0; frame < DimSettlingFrames; frame++)
                Step(renderer, scene);
            double fresh = 0,
                history = 0;
            for (int frame = 0; frame < DimMeasuredFrames; frame++)
            {
                Step(renderer, scene);
                (uint[] freshWords, uint[] longWords) = renderer.ReadScreenProbeReflectionWords();
                for (int i = DimFirstRow * Width; i < freshWords.Length; i++)
                {
                    fresh += LuminanceOfWord(freshWords[i]);
                    history += LuminanceOfWord(longWords[i]);
                }
            }
            return (float)(history / fresh - 1);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The luminance of a light in the shared-exponent layout of VK_FORMAT_E5B9G9R9_UFLOAT_PACK32: three 9-bit mantissas,
    /// red in the lowest bits, and a 5-bit exponent with a bias of 15 in the top bits.
    /// </summary>
    private static double LuminanceOfWord(uint word)
    {
        double scale = Math.Pow(2, (int)(word >> 27) - 15 - 9);
        return scale * (0.2126 * (word & 0x1FF) + 0.7152 * ((word >> 9) & 0x1FF) + 0.0722 * ((word >> 18) & 0x1FF));
    }

    /// <summary>The floor's first row below the horizon of the eye pitched 15° down, with a margin.</summary>
    private const int DimFirstRow = 120;

    /// <summary>The share by which the sky dims.</summary>
    private const float DimShare = 0.06f;

    /// <summary>
    /// The blue sky's color: blue sets the exponent of the reflection's shared-exponent word, as the Earth's light does in
    /// the orbit cabin, and green, at a fifth of blue, gives most of the luminance.
    /// </summary>
    private static readonly Vector3 BlueSky = new(0.05f, 0.2f, 1);

    /// <summary>The frames after the dim before the measure: five long histories, after which a blend without rounding is 0.04 % off.</summary>
    private const int DimSettlingFrames = 240;

    /// <summary>The frames of the measure.</summary>
    private const int DimMeasuredFrames = 200;

    /// <summary>
    /// The most that the long history may be off the fresh light, on average over the floor and the frames: the 0.3 % of
    /// #378's acceptance.
    /// </summary>
    private const float DimmedHistoryBound = 0.003f;

    /// <summary>
    /// The most boil of a still view, as a share of the mean light. A history of 12 frames, main's before #258, boiled at
    /// 0.071 on the matte floor and 0.092 on the metal one, and a short history without its limit of rise boiled at 0.078
    /// on the metal one: the lamps' sparkles cut the long history. #258's histories boil at 0.036 and 0.033.
    /// </summary>
    private const float StillBoilBound = 0.05f;

    /// <summary>
    /// The most frames to follow the dark. A history of 12 frames took 45, and #258's histories take 16 to 17, which
    /// the short history of ShortCap frames and the hash grid cache's own history give.
    /// </summary>
    private const int FollowBound = 24;
}
