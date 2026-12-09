using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The light volume's light on an open floor (#185). A corner's line in the read stands for the bundle of lines from the
/// line's start to the corner's cell (THE BUNDLE in volume.glsl), so a plane hides a corner's cell from a place by
/// degrees as the place moves. A probe (volume_open_floor_probe.comp) reads the volume's light on a white floor, as the
/// per-pixel read does (applyLightVolume), at places 1.7 mm apart along four lines 1.7 m long that cross the borders of
/// the 1 m grid's cells beside a leg, near a lit panel. The camera stands at the origin, where the 0.25 m grid's low
/// corner lies at −2 m on each axis, so only the 1 m grid reads the floor.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeOpenFloorTests
{
    // The floor's top face (m), as volume_open_floor_probe.comp reads it: 0.17 cell or more from the planes of the
    // cells' centers and 0.33 cell or more from their borders, on every grid.
    private const float Floor = -1.33f;

    // The round height (m): the plane of the 1 m grid's cell centers, as volume_round_floor_probe.comp reads it.
    private const float RoundFloor = -1.5f;

    // How far (m) a place's two neighbors lie on each side of it in the test of a dark crease.
    private const float CreaseReach = 0.08f;

    // The share of the darker of the two neighbors' light below which a place reads as a dark crease.
    private const float CreaseDepth = 0.5f;

    private const int Lines = 4;
    private const int Places = 1024;

    // The panel's emitted radiance, red.
    private const float Radiance = 8;

    // The largest step that the floor's light may take: a change between two neighbor places that is larger than the
    // changes on both sides of it by this share of the larger light of the two places. The trilinear weights keep a kink
    // where a place crosses the plane of the corners' field points: the light's slope changes there, 40 times beside the
    // leg, and a change across the kink measures up to 0.064 at 1 cm. On main at fd5e8dc11 the largest step measured
    // 0.019 with the floor at −1.33 m, and 0.095 to 0.145 at the round height, where the steps are the edges of the
    // crease of AFloorOnTheCellCentersPlaneGetsTheLightOfTheCellThatHoldsALamp.
    private const float LargestStep = 0.075f;

    // The light below which a step does not count: this share of the scene's brightest place, where the panel's light
    // on the floor is too faint to show a step.
    private const float FaintLight = 0.05f;

    /// <summary>One place of the probe in m, and the volume's light on a white surface there.</summary>
    private readonly record struct Place(Vector3 Position, float Light);

    /// <summary>
    /// A leg 22 cm wide and 12 cm deep, 85 cm tall, stands on the floor as a walking person's leg stands beside the
    /// open floor of the walk (#185). A panel glows near it: beside the leg (<paramref name="panel"/> "beside"), a small
    /// lamp next to it ("lamp"), a tall panel behind it ("behind"), or a ceiling panel 1.4 m up whose edge lies on a
    /// border of the 1 m grid's cells ("ceiling"). Along each of the probe's lines, the volume's light has no step: no
    /// change between neighbor places 1.7 mm or 1 cm apart is larger than the changes on both sides of it by more than
    /// <see cref="LargestStep"/> of the larger light. Before the bundle, a corner's share switched within a millimeter
    /// where its line crossed the edge of a plane's mask or left the plane's cell, and the floor's light drew straight
    /// borders at the cells' scale.
    /// </summary>
    [Theory]
    [Trait("Issue", "185")]
    [InlineData("beside")]
    [InlineData("lamp")]
    [InlineData("behind")]
    [InlineData("ceiling")]
    public void AnOpenFloorsLightHasNoStepAsAPlaceMovesAcrossTheCellsBorders(string panel)
    {
        Place[][] lines = Probe(
            "volume_open_floor_probe.comp",
            kit =>
        {
            kit.White(new(-1.5f, -2.5f, Floor - 0.04f), new(7f, 2.5f, Floor));
            kit.White(new(4.2f, 0.35f, Floor), new(4.42f, 0.47f, Floor + 0.85f));
            switch (panel)
            {
                case "beside":
                    kit.Glow(new(3.8f, 0.9f, Floor), new(4.8f, 1.0f, Floor + 0.6f));
                    break;
                case "lamp":
                    kit.Glow(new(4.3f, 0.6f, Floor), new(4.5f, 0.8f, Floor + 0.4f));
                    break;
                case "behind":
                    kit.Glow(new(3.6f, 1.2f, Floor + 0.2f), new(5.0f, 1.25f, Floor + 1.2f));
                    break;
                default:
                    kit.Glow(new(3.5f, -0.5f, Floor + 1.4f), new(5.5f, 1.5f, Floor + 1.45f));
                    break;
            }
        }
        );

        float faint = FaintLight * lines.Max(line => line.Max(p => p.Light));
        var steps = Enumerable
            .Range(0, Lines)
            .SelectMany(line => new[] { 1, 6 }.Select(stride => LargestStepOf(line: lines[line], stride: stride, faint: faint, index: line)))
            .ToArray();
        VolumeTestReport.Write(
            $"Open floor, panel {panel}: "
                + string.Join(
                    "; ",
                    steps.Select(s => $"line {s.Line} at {s.Stride * 1.66f:F1} mm: step {s.Step:G3} at {s.At}")
                )
        );
        lines.Max(line => line.Max(p => p.Light)).Should().BeGreaterThan(0, "the panel lights the open floor");
        steps
            .Should()
            .OnlyContain(s => s.Step <= LargestStep, "a plane hides a corner's cell by degrees as the place moves");
    }

    /// <summary>
    /// A floor whose top face lies on the plane of the 1 m grid's cell centers, with a small lamp and a leg on it, as in
    /// the "lamp" case of <see cref="AnOpenFloorsLightHasNoStepAsAPlaceMovesAcrossTheCellsBorders"/>. The floor's
    /// light has no dark crease: no place's light is below <see cref="CreaseDepth"/> of the darker of its two neighbors
    /// <see cref="CreaseReach"/> to each side. At fd5e8dc11 the planes moved the field point of the cell that holds the
    /// lamp 0.16 m under the floor, out of the floor's sight, and the floor's light fell to 0.0002 at x = 4.5 m between
    /// 0.0077 and 0.0049.
    /// </summary>
    [Fact]
    public void AFloorOnTheCellCentersPlaneGetsTheLightOfTheCellThatHoldsALamp()
    {
        Place[][] lines = Probe(
            "volume_round_floor_probe.comp",
            kit =>
            {
                kit.White(new(-1.5f, -2.5f, RoundFloor - 0.04f), new(7f, 2.5f, RoundFloor));
                kit.White(new(4.2f, 0.35f, RoundFloor), new(4.42f, 0.47f, RoundFloor + 0.85f));
                kit.Glow(new(4.3f, 0.6f, RoundFloor), new(4.5f, 0.8f, RoundFloor + 0.4f));
            }
        );

        float faint = FaintLight * lines.Max(line => line.Max(p => p.Light));
        int reach = (int)MathF.Round(CreaseReach / (1.7f / (Places - 1)));
        var creases = lines
            .SelectMany(line =>
                Enumerable
                    .Range(reach, Places - 2 * reach)
                    .Select(i =>
                        (
                            At: line[i].Position,
                            Light: line[i].Light,
                            Sides: MathF.Min(line[i - reach].Light, line[i + reach].Light)
                        )
                    )
            )
            .Where(p => p.Sides > faint && p.Light < CreaseDepth * p.Sides)
            .ToArray();
        VolumeTestReport.Write(
            $"Round floor: {creases.Length} crease places"
                + string.Concat(creases.Take(4).Select(c => $"; {c.Light:G3} at {c.At} between {c.Sides:G3}"))
        );
        lines.Max(line => line.Max(p => p.Light)).Should().BeGreaterThan(0, "the lamp lights the floor");
        creases.Should().BeEmpty("the floor sees the light of the cell that holds the lamp");
    }

    // The largest step along `line` between places `stride` apart: the change between two neighbor places less the
    // larger change on either side of it, over the larger light of the two places or `faint`, whichever is larger.
    private static (int Line, int Stride, float Step, Vector3 At) LargestStepOf(
        Place[] line,
        int stride,
        float faint,
        int index
    )
    {
        Place[] places = [.. line.Where((_, i) => i % stride == 0)];
        float[] changes = [.. places.Zip(places.Skip(1), (a, b) => MathF.Abs(b.Light - a.Light))];
        return Enumerable
            .Range(1, changes.Length - 2)
            .Select(i =>
                (
                    Line: index,
                    Stride: stride,
                    Step: (changes[i] - MathF.Max(changes[i - 1], changes[i + 1]))
                        / MathF.Max(faint, MathF.Max(places[i].Light, places[i + 1].Light)),
                    At: places[i + 1].Position
                )
            )
            .MaxBy(s => s.Step);
    }

    /// <summary>The scene of one test: white boxes and a glowing box.</summary>
    private sealed class Kit(RenderSnapshot scene, MeshId box, MaterialId white, MaterialId glow)
    {
        /// <summary>Adds a white box from <paramref name="min"/> to <paramref name="max"/> (m).</summary>
        public void White(Vector3 min, Vector3 max) => Add(material: white, min: min, max: max);

        /// <summary>Adds a box from <paramref name="min"/> to <paramref name="max"/> (m) that glows red at <see cref="Radiance"/>.</summary>
        public void Glow(Vector3 min, Vector3 max) => Add(material: glow, min: min, max: max);

        private void Add(MaterialId material, Vector3 min, Vector3 max) =>
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: material,
                    position: (min + max) / 2,
                    scale: max - min,
                    chainDepth: TestChains.CamerasFrame,
                    entity: (uint)scene.Instances.Count + 1
                )
            );
    }

    private static Place[][] Probe(string shader, Action<Kit> build)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer(screenTrace: true);
        try
        {
            var probe = ScreenTraceProbe.On(renderer, shader);
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(Radiance, 0, 0))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            build(new Kit(scene: scene, box: box, white: white, glow: glow));
            renderer.Render(scene, 1f);
            renderer
                .ReadVolumeGrids()[0]
                .Should()
                .Be(new Vector4(x: -2, y: -2, z: -2, w: 0.25f), "the probe's places are given for this grid");
            float[] image = probe.Read();
            return
            [
                .. Enumerable
                    .Range(0, Lines)
                    .Select(line =>
                        Enumerable
                            .Range(line * Places, Places)
                            .Select(i => new Place(new(image[4 * i], image[4 * i + 1], image[4 * i + 2]), image[4 * i + 3]))
                            .ToArray()
                    ),
            ];
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
