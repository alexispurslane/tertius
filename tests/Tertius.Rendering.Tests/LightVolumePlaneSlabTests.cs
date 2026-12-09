using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE SLAB (#177, #179, volume.glsl): a fitted plane stands off its surfaces by its fit error, so the per-pixel read
/// gives it a slab behind it. A line that starts in the slab blocks there by the part of the slab between its start and
/// the slab's far side, and the start of a place's lines crosses the slab of a plane that faces it by degrees. So the
/// part of a level's corner weight that the read sees changes smoothly as a place moves, also where a line's start
/// passes through a plane. A probe (volume_line_shares_probe.comp) reads that part at 200 places 4 mm apart on a floor.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumePlaneSlabTests
{
    // The floor's top face (m), as the probe reads it.
    private const float Floor = -0.935f;

    // A step between neighbor places larger than this is a hard edge: the place on one side reads a different set of
    // corners than the place on the other side.
    private const float HardStep = 0.25f;

    // A step between neighbor places, 4 mm apart, larger than this is steeper than a penumbra: a whole corner's change
    // spreads over less than 4 cm.
    private const float PenumbraStep = 0.1f;

    // The most that a level's seen part may fall over the last 3 cm before the foot of a leaning block: the block hides a
    // little more of the corners as the place nears it.
    private const float NearFootFall = 0.15f;

    /// <summary>The part of a level's front weight that its own lines and its handed-down lines see at one place.</summary>
    private readonly record struct Seen(float X, int Level, float Own, float Handed);

    private static Seen[] Read(
        Action<VulkanRenderer, RenderSnapshot> addScene,
        string probeName = "volume_line_shares_probe.comp"
    )
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer(screenTrace: true);
        try
        {
            var probe = ScreenTraceProbe.On(renderer, probeName);
            RenderSnapshot scene = Gpu.DarkSnapshot();
            addScene(renderer, scene);
            renderer.Render(scene, 1f);
            renderer
                .ReadVolumeGrids()[0]
                .Should()
                .Be(new Vector4(x: -2, y: -2, z: -2, w: 0.25f), "the scene is given on this grid");
            float[] image = probe.Read();
            var seen = new List<Seen>();
            for (int place = 0; place < 200; place++)
            for (int level = 0; level < 3; level++)
            {
                int at = 4 * (4 * place + 1 + level);
                seen.Add(new(X: image[4 * 4 * place], Level: level, Own: image[at], Handed: image[at + 1]));
            }
            return [.. seen];
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>A box of the white matte material between the corners <paramref name="a"/> and <paramref name="b"/>.</summary>
    private static void AddBox(
        VulkanRenderer renderer,
        RenderSnapshot scene,
        Vector3 a,
        Vector3 b,
        Quaternion? rotation = null
    )
    {
        MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
        scene.Instances.Add(
            Gpu.Instance(
                mesh: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                material: white,
                position: (a + b) / 2,
                scale: Vector3.Abs(b - a),
                chainDepth: TestChains.CamerasFrame,
                rotation: rotation,
                entity: (uint)scene.Instances.Count + 1
            )
        );
    }

    /// <summary>The largest step of each level's seen part between neighbor places, own lines and handed-down lines.</summary>
    private static (float Own, float Handed, float OwnAt)[] LargestSteps(Seen[] seen) =>
        [
            .. Enumerable
                .Range(0, 3)
                .Select(level =>
                {
                    Seen[] line = [.. seen.Where(s => s.Level == level)];
                    (float Own, float Handed, float X)[] steps =
                    [
                        .. line.Zip(
                            line.Skip(1),
                            (a, b) => (Own: MathF.Abs(b.Own - a.Own), Handed: MathF.Abs(b.Handed - a.Handed), a.X)
                        ),
                    ];
                    (float Own, float Handed, float X) own = steps.MaxBy(s => s.Own);
                    return (own.Own, steps.Max(s => s.Handed), own.X);
                }),
        ];

    private static string Describe((float Own, float Handed, float OwnAt)[] steps) =>
        string.Join(
            "; ",
            steps.Select((s, level) => $"level {level}: own {s.Own:G3} at x = {s.OwnAt:G3} m, handed {s.Handed:G3}")
        );

    [Fact]
    public void AFloorUnderATiltedPlateReadsItsCornersSmoothlyWhereTheGapUnderThePlateGrowsPastOneSlab()
    {
        // A plate 1 cm thick, tilted by 0.05 along x, so its underside stands 0.2 cm above the floor at x = -0.3 m and
        // 4.2 cm at x = 0.5 m. The gap passes through one and two slabs of the 0.25 m grid, 1.6 and 3.1 cm, where the
        // gap search starts to find the plate and the start crosses the plate's slab.
        float angle = MathF.Atan(0.05f);
        Seen[] seen = Read(
            (renderer, scene) =>
            {
                AddBox(renderer: renderer, scene: scene, a: new(-1, -0.75f, Floor - 0.04f), b: new(1, 0.75f, Floor));
                Vector3 middle = new(0.1f, 0.125f, Floor + 0.027f);
                AddBox(
                    renderer: renderer,
                    scene: scene,
                    a: middle - new Vector3(0.6f, 0.45f, 0.005f),
                    b: middle + new Vector3(0.6f, 0.45f, 0.005f),
                    rotation: Quaternion.CreateFromAxisAngle(-Vector3.UnitY, angle)
                );
            }
        );
        (float Own, float Handed, float OwnAt)[] steps = LargestSteps(seen);

        VolumeTestReport.Write($"Plane slab, a floor under a tilted plate, largest steps: {Describe(steps)}");
        steps
            .Should()
            .OnlyContain(s => s.Own < HardStep && s.Handed < HardStep, "the start crosses the plate's slab by degrees");
    }

    [Fact]
    public void AFloorUnderAHangingPlateReadsItsCornersSmoothlyWhereItsLinesStartInThePlatesPlane()
    {
        // A plate 1 cm thick across x at x = 0.07 m, hanging from 3 cm to 60 cm above the floor: the starts of all three
        // levels' lines, a quarter cell above the floor, pass through its planes as the place moves along x.
        Seen[] seen = Read(
            (renderer, scene) =>
            {
                AddBox(renderer: renderer, scene: scene, a: new(-1, -0.75f, Floor - 0.04f), b: new(1, 0.75f, Floor));
                AddBox(
                    renderer: renderer,
                    scene: scene,
                    a: new(0.065f, -0.3f, Floor + 0.03f),
                    b: new(0.075f, 0.55f, Floor + 0.6f)
                );
            }
        );
        (float Own, float Handed, float OwnAt)[] steps = LargestSteps(seen);

        VolumeTestReport.Write($"Plane slab, a floor under a hanging plate, largest steps: {Describe(steps)}");
        steps
            .Should()
            .OnlyContain(
                s => s.Own < HardStep && s.Handed < HardStep,
                "each start crosses the plate's slabs by degrees"
            );
    }

    [Fact(
        Skip = "Issue #183: the search takes a face that leans over the place by more than 19° for the place's own sheet and starts the lines inside the solid behind it; neither a test of the plane's bend nor of a twin plane kept the cabin's roof at main's hard edges."
    )]
    public void AFloorUnderAPlateTiltedByFiftyDegreesReadsItsCornersSmoothlyUpToThePlatesFoot()
    {
        // A plate 1 cm thick whose lower edge stands 2 mm above the floor 2 mm past the probe's first place, x = 0.442 m,
        // and which rises over the places at 50°: its underside leans over each place's stand-off by 40°, well past the
        // 19° past which the search takes it for the place's own sheet (#183). The probe
        // (volume_line_shares_near_probe.comp) walks the 3 cm from the edge, under the plate.
        float angle = 50 * MathF.PI / 180;
        Vector3 edge = new(0.442f, 0.125f, Floor + 0.002f);
        Vector3 half = new(0.3f, 0.45f, 0.005f);
        Vector3 along = new(MathF.Cos(angle), 0, MathF.Sin(angle));
        Vector3 up = new(-MathF.Sin(angle), 0, MathF.Cos(angle));
        Vector3 center = edge + half.X * along + half.Z * up;
        Seen[] seen = Read(
            (renderer, scene) =>
            {
                AddBox(renderer: renderer, scene: scene, a: new(-1, -0.75f, Floor - 0.04f), b: new(1, 0.75f, Floor));
                AddBox(
                    renderer: renderer,
                    scene: scene,
                    a: center - half,
                    b: center + half,
                    rotation: Quaternion.CreateFromAxisAngle(-Vector3.UnitY, angle)
                );
            },
            "volume_line_shares_near_probe.comp"
        );
        (float Own, float Handed, float OwnAt)[] steps = LargestSteps(seen);

        VolumeTestReport.Write($"Plane slab, a floor under a plate tilted by 50°, largest steps: {Describe(steps)}");
        steps
            .Should()
            .OnlyContain(
                s => s.Own < HardStep && s.Handed < HardStep,
                "each start stays in front of the plate's underside"
            );
    }

    /// <summary>
    /// A block 20 cm thick whose face stands on the floor 1 mm past the last place, x = 0.471 m, and leans over the places
    /// by the angle whose sine is <paramref name="sine"/>, as a roof beam's side stands on the cabin's roof panel (#181):
    /// the face's normal points back at the places and <paramref name="sine"/> down. At a sine of 0.12, a lean of 7°,
    /// the face lies 8 times farther along the floor's normal than across to it. At 0.29, a lean of 17°, the search's
    /// test of a coarse level's stand-off left the face out as the place's own sheet. At 0.5 and 0.77, leans of 30° and
    /// 50°, the face leans over the place by more than 19°, the lean past which the search takes it for the place's own
    /// sheet (#183). The probe
    /// (volume_line_shares_near_probe.comp) walks the last 3 cm before the foot, where the search finds the face within
    /// its reach of 12.7 cm, the face comes within one slab along the floor's normal, 1.6 cm, and the face leans over the
    /// place's stand-off of 6.4 cm.
    /// </summary>
    private static Seen[] ReadFootOfLeaningBlock(float sine)
    {
        float cosine = MathF.Sqrt(1 - sine * sine);
        Vector3 foot = new(0.471f, 0.125f, Floor - 0.002f);
        Vector3 half = new(0.1f, 0.325f, 0.2f);
        Vector3 center = foot + new Vector3(half.X * cosine - half.Z * sine, 0, half.X * sine + half.Z * cosine);
        return Read(
            (renderer, scene) =>
            {
                AddBox(renderer: renderer, scene: scene, a: new(-1, -0.75f, Floor - 0.04f), b: new(1, 0.75f, Floor));
                AddBox(
                    renderer: renderer,
                    scene: scene,
                    a: center - half,
                    b: center + half,
                    rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitY, -MathF.Asin(sine))
                );
            },
            "volume_line_shares_near_probe.comp"
        );
    }

    [Theory]
    [InlineData(0.12f)]
    [InlineData(0.29f)]
    [InlineData(0.5f)]
    [InlineData(
        0.77f,
        Skip = "Issue #183: the search takes a face that leans over the place by more than 19° for the place's own sheet and starts the lines inside the solid behind it; neither a test of the plane's bend nor of a twin plane kept the cabin's roof at main's hard edges."
    )]
    public void AFloorAtTheFootOfALeaningBlockReadsItsCornersSmoothlyWhereTheGapSearchFindsAndLosesTheBlocksFace(
        float sine
    )
    {
        (float Own, float Handed, float OwnAt)[] steps = LargestSteps(ReadFootOfLeaningBlock(sine));

        VolumeTestReport.Write(
            $"Plane slab, a floor at the foot of a block leaning by {sine}, largest steps: {Describe(steps)}"
        );
        steps
            .Should()
            .OnlyContain(
                s => s.Own < HardStep && s.Handed < HardStep,
                "the start of a place's lines moves smoothly as the search finds and loses the block's face"
            );
    }

    [Theory]
    [InlineData(0.12f)]
    [InlineData(0.29f)]
    [InlineData(
        0.5f,
        Skip = "Issue #183: the search takes a face that leans over the place by more than 19° for the place's own sheet and starts the lines inside the solid behind it; neither a test of the plane's bend nor of a twin plane kept the cabin's roof at main's hard edges."
    )]
    [InlineData(
        0.77f,
        Skip = "Issue #183: the search takes a face that leans over the place by more than 19° for the place's own sheet and starts the lines inside the solid behind it; neither a test of the plane's bend nor of a twin plane kept the cabin's roof at main's hard edges."
    )]
    public void AFloorAtTheFootOfALeaningBlockSeesTheCornersInFrontOfTheBlockUpToTheFoot(float sine)
    {
        // Where the face leans over a place's stand-off, the start lies behind the face. The start then moves out in
        // front of the face, so a place 2 mm from the foot sees nearly the corners that a place 3 cm out sees, and the
        // corner between the floor and the face does not read as a dark band.
        Seen[] seen = ReadFootOfLeaningBlock(sine);
        (float Own, float Handed)[] falls =
        [
            .. Enumerable
                .Range(0, 3)
                .Select(level =>
                {
                    Seen[] line = [.. seen.Where(s => s.Level == level)];
                    return (line[0].Own - line.Min(s => s.Own), line[0].Handed - line.Min(s => s.Handed));
                }),
        ];

        VolumeTestReport.Write(
            $"Plane slab, a floor at the foot of a block leaning by {sine}, falls of the seen part over the last 3 cm: "
                + string.Join("; ", falls.Select((f, level) => $"level {level}: own {f.Own:G3}, handed {f.Handed:G3}"))
        );
        falls
            .Should()
            .OnlyContain(f => f.Own < NearFootFall && f.Handed < NearFootFall, "each start stays in front of the face");
    }

    [Theory]
    [InlineData(30f)]
    [InlineData(50f)]
    public void AFloorUnderAThinSheetThatLeansOverItSeesNoCoarseCornerThroughTheSheet(float tilt)
    {
        // A sheet 2 mm thick whose lower edge stands 2 mm above the floor at x = -0.33 m and which rises over the places by
        // `tilt` degrees. The 0.5 m and 1 m cells drop so thin a sheet, so a level's own line meets the 0.25 m grid's
        // planes through the gap that the search found in front of the place (THE START), as the handed-down line meets
        // them all along. A level's own line then sees at most a tenth more of its corners than its handed-down line does:
        // 0.066 where the sheet lies at the edge of the 0.5 m level's reach, two stand-offs above the place, past which the
        // search finds no gap. A first attempt at #183 that kept the start in front of a leaning sheet without counting
        // the sheet as a gap let the 0.5 m level see 0.999 more than its handed-down line under a sheet tilted by 30°.
        float angle = tilt * MathF.PI / 180;
        Vector3 edge = new(-0.33f, 0.125f, Floor + 0.002f);
        Vector3 half = new(0.6f, 0.45f, 0.001f);
        Vector3 along = new(MathF.Cos(angle), 0, MathF.Sin(angle));
        Vector3 up = new(-MathF.Sin(angle), 0, MathF.Cos(angle));
        Vector3 center = edge + half.X * along + half.Z * up;
        Seen[] seen = Read(
            (renderer, scene) =>
            {
                AddBox(renderer: renderer, scene: scene, a: new(-1, -0.75f, Floor - 0.04f), b: new(1, 0.75f, Floor));
                AddBox(
                    renderer: renderer,
                    scene: scene,
                    a: center - half,
                    b: center + half,
                    rotation: Quaternion.CreateFromAxisAngle(-Vector3.UnitY, angle)
                );
            }
        );
        Seen most = seen.MaxBy(s => s.Own - s.Handed);

        VolumeTestReport.Write(
            $"Plane slab, a floor under a thin sheet tilted by {tilt}°: own line sees at most {most.Own - most.Handed:G3} "
                + $"more than the handed-down line, level {most.Level} at x = {most.X:G3} m"
        );
        seen.Should()
            .OnlyContain(
                s => s.Own - s.Handed < 0.1f,
                "the 0.25 m grid's planes hold the sheet that the coarse cells drop"
            );
    }

    [Fact]
    public void AFloorUnderAThinSheetSeesNoCornerAboveIt()
    {
        // A sheet 1 mm thick whose underside lies 1.7 slabs of the 0.25 m grid above the floor, 2.7 cm: the start crosses
        // the slab of the sheet's underside by degrees (startCap), and here it lies in front of the underside, so no
        // line passes the sheet. A start that stayed at the slab's far side, 2 slabs up, would lie past the sheet.
        Seen[] seen = Read(
            (renderer, scene) =>
            {
                AddBox(renderer: renderer, scene: scene, a: new(-1, -0.75f, Floor - 0.04f), b: new(1, 0.75f, Floor));
                AddBox(
                    renderer: renderer,
                    scene: scene,
                    a: new(-0.6f, -0.4f, Floor + 0.0266f),
                    b: new(0.8f, 0.65f, Floor + 0.0276f)
                );
            }
        );
        float largest = seen.Max(s => MathF.Max(s.Own, s.Handed));

        VolumeTestReport.Write($"Plane slab, a floor under a thin sheet, largest seen part: {largest:G3}");
        largest.Should().BeLessThan(0.1f, "every corner in front of the floor lies above the sheet");
    }

    [Fact]
    public void AFloorAFewSpansFromALegReadsTheEdgeOfTheLegsShadowAsAPenumbra()
    {
        // A leg 12 cm deep and 22 cm wide stands on the floor 22.5 cm beside the places' line, as a walking person's leg
        // stands beside the floor behind the foot (#181). A corner of a level stands for the light of a cell around it,
        // so the edge of the leg's shadow on the corner's line fades over the part of that cell that the leg's edge
        // hides as the place moves: a 1 m corner's penumbra is wider at the leg than the leg's columns.
        Seen[] seen = Read(
            (renderer, scene) =>
            {
                AddBox(renderer: renderer, scene: scene, a: new(-1, -0.75f, Floor - 0.04f), b: new(1, 0.75f, Floor));
                AddBox(
                    renderer: renderer,
                    scene: scene,
                    a: new(0.08f, 0.35f, Floor),
                    b: new(0.3f, 0.47f, Floor + 0.85f)
                );
            }
        );
        (float Own, float Handed, float OwnAt)[] steps = LargestSteps(seen);

        VolumeTestReport.Write($"Plane slab, a floor a few spans from a leg, largest steps: {Describe(steps)}");
        steps
            .Should()
            .OnlyContain(
                s => s.Own < PenumbraStep && s.Handed < PenumbraStep,
                "the leg's edge hides a corner's cell by degrees as the place moves"
            );
    }

    /// <summary>
    /// Only the line's start takes the slab: a piece of a line that starts further on, at a grid's box, meets each plane
    /// alone. Such a piece's start does not move through a plane as the place moves, and a slab there would let a line
    /// that leaves a closed surface just past a grid's box through by the part of the slab behind its piece's start. A
    /// probe (volume_piece_probe.comp) walks 2,048 pieces out of a sphere 1.2 m across, each from 0.04 cell (1 cm)
    /// inside its surface, which lies in the slab of most of the sphere's planes.
    /// </summary>
    [Fact]
    public void APieceOfALineThatStartsAtAGridsBoxJustInsideASurfaceIsBlockedWhereItLeavesTheSurface()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer(screenTrace: true);
        try
        {
            var probe = ScreenTraceProbe.On(renderer, "volume_piece_probe.comp");
            MaterialId matte = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: renderer.CreateMesh(Primitives.Sphere(0.6f, segments: 96, rings: 48)),
                    material: matte,
                    position: new(0.07f, -0.11f, -1.3f),
                    scale: Vector3.One,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 1
                )
            );
            renderer.Render(scene, 1f);
            renderer
                .ReadVolumeGrids()[0]
                .Should()
                .Be(new Vector4(x: -2, y: -2, z: -2, w: 0.25f), "the probe takes this grid as given");
            float[] image = probe.Read();

            int pieces = image.Length / 8;
            int laterLeaks = Enumerable.Range(0, pieces).Count(i => image[8 * i + 3] > 0.5f);
            int firstLeaks = Enumerable.Range(0, pieces).Count(i => image[8 * i + 7] > 0.5f);

            VolumeTestReport.Write(
                $"Plane slab, pieces out of a sphere from 0.04 cell inside: pieces={pieces}, leaks of later pieces={laterLeaks}, "
                    + $"leaks of the same pieces as a line's start={firstLeaks}"
            );
            pieces.Should().Be(2048);
            // Today 38 later pieces pass by more than half, at the sphere's folds (as in the sphere walk of
            // LightVolumePlanesTests) and probably where a plane's fit lies more than 1 cm inside the surface, so that the
            // piece starts in front of it. With the slab, a later piece passes as a line's start does: 600 of them.
            laterLeaks.Should().BeLessThanOrEqualTo(60, "a piece that starts further on meets each plane alone");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
