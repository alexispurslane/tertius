using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The light volume's light on a floor whose top face lies on the plane of the 1 m grid's cell centers (#196). A probe
/// (volume_round_floor_probe.comp) reads the volume's light on a white floor, as the per-pixel read does
/// (applyLightVolume), at places 1.7 mm apart along four lines 1.7 m long beside a leg and a small lamp. The camera
/// stands at the origin, where the 0.25 m grid's low corner lies at −2 m on each axis, so only the 1 m grid reads the
/// floor, and the 1 m grid's cell centers lie at half meters.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeRoundFloorTests
{
    // The round height (m): the plane of the 1 m grid's cell centers, as volume_round_floor_probe.comp reads it.
    private const float RoundFloor = -1.5f;

    // How far (m) a place's two neighbors lie on each side of it in the test of a dark crease.
    private const float CreaseReach = 0.08f;

    // The share of the darker of the two neighbors' light below which a place reads as a dark crease.
    private const float CreaseDepth = 0.5f;

    // The light below which a crease does not count: this share of the scene's brightest place.
    private const float FaintLight = 0.05f;

    private const int Lines = 4;
    private const int Places = 1024;

    // The lamp's emitted radiance, red.
    private const float Radiance = 8;

    /// <summary>One place of the probe in m, and the volume's light on a white surface there.</summary>
    private readonly record struct Place(Vector3 Position, float Light);

    /// <summary>
    /// A floor whose top face lies on the plane of the 1 m grid's cell centers, with a small lamp and a leg on it. The
    /// floor's light has no dark crease: no place's light is below <see cref="CreaseDepth"/> of the darker of its two
    /// neighbors <see cref="CreaseReach"/> to each side. At fd5e8dc11 the planes moved the field point of the cell that
    /// holds the lamp 0.16 m under the floor, out of the floor's sight, and the floor's light fell to 0.0002 at
    /// x = 4.5 m between 0.0077 and 0.0049.
    /// </summary>
    [Fact]
    [Trait("Issue", "196")]
    public void AFloorOnTheCellCentersPlaneGetsTheLightOfTheCellThatHoldsALamp()
    {
        Place[][] lines = Probe(kit =>
        {
            kit.White(new(-1.5f, -2.5f, RoundFloor - 0.04f), new(7f, 2.5f, RoundFloor));
            kit.White(new(4.2f, 0.35f, RoundFloor), new(4.42f, 0.47f, RoundFloor + 0.85f));
            kit.Glow(new(4.3f, 0.6f, RoundFloor), new(4.5f, 0.8f, RoundFloor + 0.4f));
        });

        float faint = FaintLight * lines.Max(line => line.Max(p => p.Light));
        int reach = (int)MathF.Round(CreaseReach / (1.7f / (Places - 1)));
        (Vector3 At, float Light, float Sides)[] creases =
        [
            .. lines
                .SelectMany(line =>
                    Enumerable
                        .Range(reach, Places - 2 * reach)
                        .Select(i =>
                            (
                                At: line[i].Position,
                                line[i].Light,
                                Sides: MathF.Min(line[i - reach].Light, line[i + reach].Light)
                            )
                        )
                )
                .Where(p => p.Sides > faint && p.Light < CreaseDepth * p.Sides),
        ];
        VolumeTestReport.Write(
            $"Round floor: {creases.Length} crease places"
                + string.Concat(creases.Take(4).Select(c => $"; {c.Light:G3} at {c.At} between {c.Sides:G3}"))
        );
        lines.Max(line => line.Max(p => p.Light)).Should().BeGreaterThan(0, "the lamp lights the floor");
        creases.Should().BeEmpty("the floor sees the light of the cell that holds the lamp");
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

    private static Place[][] Probe(Action<Kit> build)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer(screenTrace: true);
        try
        {
            var probe = ScreenTraceProbe.On(renderer, "volume_round_floor_probe.comp");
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
                            .Select(i => new Place(
                                new(image[4 * i], image[4 * i + 1], image[4 * i + 2]),
                                image[4 * i + 3]
                            ))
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
