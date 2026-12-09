using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE START (#155, volume.glsl): the read's line from a place starts in the free space on the place's side of every
/// surface that faces it. A closed box 0.52 m wide stands 6 cm above a floor, with a red lamp inside. The middles of its
/// 2 cm walls lie on the 0.25 m grid's cell centers, so its bottom wall's lower face lies 5 cm above the floor: under a
/// quarter cell of the 0.5 m and 1 m grids, whose own lines started a quarter cell off the floor, inside the box. A probe
/// (volume_corner_probe.comp) reads the corners that the read takes at places of the floor under and beside the box.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeClosedBoxTests
{
    // The floor's face, which faces +z (m).
    private const float Floor = -0.935f;

    // The box's walls: 2 cm thick, their middles on the 0.25 m grid's cell centers at -0.125 and 0.375 m across x and y,
    // and at -0.875 and -0.375 m along z, 6 cm above the floor (m).
    private const float Low = -0.125f,
        High = 0.375f,
        Bottom = -0.875f,
        Top = -0.375f,
        HalfWall = 0.01f;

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

    private static Corner[] Read()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer(screenTrace: true);
        try
        {
            var probe = ScreenTraceProbe.On(renderer, "volume_corner_probe.comp");
            renderer.Render(Scene(renderer), 1f);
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

    /// <summary>The floor, the box's six walls and the red lamp inside the box.</summary>
    private static RenderSnapshot Scene(VulkanRenderer renderer)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
        MaterialId glow = renderer.CreateMaterial(
            new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(8, 0, 0))
        );
        RenderSnapshot scene = Gpu.DarkSnapshot();
        void Add(MaterialId material, Vector3 min, Vector3 max) =>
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
        Add(white, new(-1, -0.75f, Floor - 0.04f), new(1, 0.75f, Floor));
        Vector3 outer0 = new(Low - HalfWall, Low - HalfWall, Bottom - HalfWall),
            outer1 = new(High + HalfWall, High + HalfWall, Top + HalfWall),
            inner0 = new(Low + HalfWall, Low + HalfWall, Bottom + HalfWall),
            inner1 = new(High - HalfWall, High - HalfWall, Top - HalfWall);
        Add(white, outer0, outer1 with { X = inner0.X });
        Add(white, outer0 with { X = inner1.X }, outer1);
        Add(white, outer0, outer1 with { Y = inner0.Y });
        Add(white, outer0 with { Y = inner1.Y }, outer1);
        Add(white, outer0, outer1 with { Z = inner0.Z });
        Add(white, outer0 with { Z = inner1.Z }, outer1);
        Add(glow, new(0.05f, 0.05f, -0.7f), new(0.2f, 0.2f, -0.55f));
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

    private static bool InsideTheBox(Vector3 point) =>
        point.X > Low + HalfWall
        && point.X < High - HalfWall
        && point.Y > Low + HalfWall
        && point.Y < High - HalfWall
        && point.Z > Bottom + HalfWall
        && point.Z < Top - HalfWall;

    [Fact]
    public void TheFloorUnderAClosedBoxTakesNoShareFromTheFieldPointsInsideIt()
    {
        Corner[] inside = [.. Read().Where(c => c.InFront && c.Weight > 0 && InsideTheBox(c.Point))];
        Corner[] passed = [.. inside.Where(c => c.Own > 0 || c.Handed > 0)];

        VolumeTestReport.Write(
            $"Closed box over a floor: {inside.Length} corners inside the box, by level "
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
        passed.Should().BeEmpty("the box's bottom wall stands between the floor and every field point inside it");
    }
}
