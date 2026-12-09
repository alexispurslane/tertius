using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE START (#155, volume.glsl): the read's line from a place starts in the free space on the place's side of every
/// surface that faces it. A closed box 0.52 m wide stands 5 cm off a face, a floor under it or a ceiling over it, with a
/// red lamp inside. The box's near wall is 2 cm thick, so its inner face lies 7 cm off the face: under a quarter cell of the
/// 0.5 m and 1 m grids, whose own lines started a quarter cell off the face, inside the box. A probe
/// (volume_corner_probe.comp and volume_corner_probe_ceiling.comp) reads the corners that the read takes at places of the
/// face under or over the box.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeClosedBoxTests
{
    // The box, given by heights above the face along the face's normal (m): its near wall's two faces, its far wall's two
    // faces and the lamp's ends. On the floor, the near wall's middle lies on a cell center of the 0.25 m grid.
    private const float NearOut = 0.05f,
        NearIn = 0.07f,
        FarIn = 0.55f,
        FarOut = 0.57f,
        LampLow = 0.235f,
        LampHigh = 0.385f;

    // The box's walls across x and y: 2 cm thick, their middles at -0.125 and 0.375 m (m).
    private const float Low = -0.125f,
        High = 0.375f,
        HalfWall = 0.01f;

    /// <summary>
    /// A face of the scene and the probe that reads it: its height (m) and its normal's sign along z. The floor faces +z,
    /// and the box's near wall lies in its 0.25 m cell. The ceiling faces -z, and a border of the 0.25 m grid at
    /// z = 0 lies between it and the box's near wall, so the search for the gap crosses a cell downward.
    /// </summary>
    public sealed record Face(string Name, float Z, float Sign, string Probe)
    {
        public float At(float height) => Z + Sign * height;

        public override string ToString() => Name;
    }

    public static TheoryData<Face> Faces =>
        [
            new Face(Name: "floor", Z: -0.935f, Sign: 1, Probe: "volume_corner_probe.comp"),
            new Face(Name: "ceiling", Z: 0.035f, Sign: -1, Probe: "volume_corner_probe_ceiling.comp"),
        ];

    /// <summary>A corner that the read takes at a place: its field point (m), whether it lies in front, and its shares.</summary>
    private readonly record struct Corner(
        Vector3 Place,
        int Level,
        Vector3 Point,
        bool InFront,
        float Own,
        float Handed,
        float Weight
    );

    private static Corner[] Read(Face face)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer(screenTrace: true);
        try
        {
            var probe = ScreenTraceProbe.On(renderer, face.Probe);
            renderer.Render(Scene(renderer, face), 1f);
            renderer
                .ReadVolumeGrids()[0]
                .Should()
                .Be(new Vector4(x: -2, y: -2, z: -2, w: 0.25f), "the box's walls are given on this grid");
            return Corners(probe.Read());
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>The face as a slab 4 cm thick, the box's six walls and the red lamp inside the box.</summary>
    private static RenderSnapshot Scene(VulkanRenderer renderer, Face face)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
        MaterialId glow = renderer.CreateMaterial(
            new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(8, 0, 0))
        );
        RenderSnapshot scene = Gpu.DarkSnapshot();
        void Add(MaterialId material, Vector3 a, Vector3 b)
        {
            Vector3 min = Vector3.Min(a, b),
                max = Vector3.Max(a, b);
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
        Add(white, new(-1, -0.75f, face.At(-0.04f)), new(1, 0.75f, face.Z));
        Vector3 outer0 = new(Low - HalfWall, Low - HalfWall, face.At(NearOut)),
            outer1 = new(High + HalfWall, High + HalfWall, face.At(FarOut)),
            inner0 = new(Low + HalfWall, Low + HalfWall, face.At(NearIn)),
            inner1 = new(High - HalfWall, High - HalfWall, face.At(FarIn));
        Add(white, outer0, outer1 with { X = inner0.X });
        Add(white, outer0 with { X = inner1.X }, outer1);
        Add(white, outer0, outer1 with { Y = inner0.Y });
        Add(white, outer0 with { Y = inner1.Y }, outer1);
        Add(white, outer0, outer1 with { Z = inner0.Z });
        Add(white, outer0 with { Z = inner1.Z }, outer1);
        Add(glow, new(0.05f, 0.05f, face.At(LampLow)), new(0.2f, 0.2f, face.At(LampHigh)));
        return scene;
    }

    /// <summary>
    /// The corners in the probe's image: 49 pixels per place, the place in the first, then two pixels per corner of each
    /// level (volume_corner_probe.comp).
    /// </summary>
    private static Corner[] Corners(float[] image)
    {
        var corners = new List<Corner>();
        for (int place = 0; place < 80; place++)
        {
            int at = 4 * 49 * place;
            Vector3 position = new(image[at], image[at + 1], image[at + 2]);
            for (int k = 0; k < 24; k++)
            {
                int a = at + 4 + 8 * k;
                corners.Add(
                    new(
                        Place: position,
                        Level: k / 8,
                        Point: new(image[a], image[a + 1], image[a + 2]),
                        InFront: image[a + 3] > 0.5f,
                        Own: image[a + 4],
                        Handed: image[a + 5],
                        Weight: image[a + 6]
                    )
                );
            }
        }
        return [.. corners];
    }

    private static bool InsideTheBox(Face face, Vector3 point) =>
        point.X > Low + HalfWall
        && point.X < High - HalfWall
        && point.Y > Low + HalfWall
        && point.Y < High - HalfWall
        && face.Sign * (point.Z - face.Z) > NearIn
        && face.Sign * (point.Z - face.Z) < FarIn;

    [Theory]
    [MemberData(nameof(Faces))]
    public void AFaceUnderOrOverAClosedBoxTakesNoShareFromTheFieldPointsInsideIt(Face face)
    {
        Corner[] inside = [.. Read(face).Where(c => c.InFront && c.Weight > 0 && InsideTheBox(face, c.Point))];
        Corner[] passed = [.. inside.Where(c => c.Own > 0 || c.Handed > 0)];

        VolumeTestReport.Write(
            $"Closed box 5 cm off a {face}: {inside.Length} corners inside the box, by level "
                + string.Join(" ", Enumerable.Range(0, 3).Select(l => inside.Count(c => c.Level == l)))
                + $"; {passed.Length} pass, by level "
                + string.Join(" ", Enumerable.Range(0, 3).Select(l => passed.Count(c => c.Level == l)))
                + (
                    passed.Length == 0
                        ? ""
                        : $"; first at x = {passed[0].Place.X:G4} m, level {passed[0].Level}, own {passed[0].Own:G3}, "
                            + $"handed {passed[0].Handed:G3}"
                )
        );
        inside.Should().Contain(c => c.Level > 0, "the coarser levels' corners reach into the box");
        passed.Should().BeEmpty("the box's near wall stands between the face and every field point inside it");
    }
}
