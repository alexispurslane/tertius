using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE CAPTURE'S COVERAGE (#104). The light volume's capture rasterizes each surface at 4 × 4 pixels per cell face, so a
/// pixel is a quarter of a cell: 6.25 cm, 12.5 cm and 25 cm in the 0.25 m, 0.5 m and 1 m grids. With one sample per
/// pixel, a fragment added its surface's area under its pixel, and a pixel whose center the surface missed added
/// nothing. A part thinner than a pixel so caught whole rows of pixels or none, and its captured area jumped as it moved.
/// The capture takes four samples per pixel and shades each covered sample on its own, which adds a quarter of the area,
/// so a surface gains or loses a quarter of a pixel at a time: one sample row, 1/16 of a cell. The bars are the project's decision on #104: at every place a surface's
/// captured area differs from its true area by at most one sample row per edge; a rod that moves 1 cm changes its
/// captured area by at most one sample row along its length; a sliver triangle's summed area lies within one sample row
/// along its perimeter. Each bar also allows the area words' rounding, half a word per fragment.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeCaptureCoverageTests
{
    private const int Width = 512;
    private const int Height = 168;

    // The capture's pixels per cell face along an axis, and the samples per pixel along an axis (Vulkan's standard
    // positions of four samples lie at four different offsets on each axis).
    private const int PixelsPerCell = 4;
    private const int SampleRowsPerPixel = 4;

    // The rod: 1 m long along x and 4 cm square across, its top face (+y) at y = -0.6 m. Its ends lie off every grid's
    // lattice.
    private const float RodLength = 1;
    private const float RodThickness = 0.04f;
    private const float RodLeft = -0.47f;
    private const float RodTop = -0.6f;
    private const int PlusY = 2;

    // The sliver's places across one pixel.
    private const int SliverSteps = 100;

    /// <summary>The three grids (0.25 m, 0.5 m and 1 m cells).</summary>
    public static TheoryData<int> Grids => [0, 1, 2];

    /// <summary>
    /// Bar 1 of #104: the rod's top face moves along z in steps of 1 cm through one cell of the grid, in the part of the
    /// grid that no finer grid holds. At every place its captured area differs from its true area by at most one sample
    /// row per edge of the face. Main captured either no row of pixels or a whole one: -100% to +56% of the true area in
    /// the 0.25 m grid, up to +212% in the 0.5 m grid and +525% in the 1 m grid.
    /// </summary>
    [Theory]
    [MemberData(nameof(Grids))]
    public void ARodsCapturedAreaDiffersFromItsTrueAreaByAtMostOneSampleRowPerEdgeAtEveryPlace(int level)
    {
        var walk = RodWalk(level);
        float row = SampleRow(walk.Width);
        float bound = row * 2 * (RodLength + RodThickness) + Rounding(walk.Width, RodLength, RodThickness);
        float truth = RodLength * RodThickness;

        string all = string.Join(", ", walk.Areas.Select(area => $"{area / truth - 1:+0.00;-0.00}"));
        walk.Areas.Should()
            .AllSatisfy(area =>
                area.Should().BeApproximately(truth, bound, "the error as a share of the true area: {0}", all)
            );
    }

    /// <summary>
    /// Bar 2 of #104: on the same walk, a step of 1 cm changes the rod's captured area by at most one sample row along its
    /// length, a quarter of main's jump of a whole pixel row. A sample row is at least 1.56 cm wide, so a 1 cm step moves
    /// each long edge of the face across at most one row.
    /// </summary>
    [Theory]
    [MemberData(nameof(Grids))]
    public void ARodThatMovesOneCentimeterChangesItsCapturedAreaByAtMostOneSampleRow(int level)
    {
        var walk = RodWalk(level);
        float bound = SampleRow(walk.Width) * RodLength + Rounding(walk.Width, RodLength, RodThickness);
        float[] changes = [.. walk.Areas.Skip(1).Zip(walk.Areas, (after, before) => after - before)];

        string all = string.Join(", ", changes.Select(change => change.ToString("+0.0000;-0.0000")));
        changes.Should()
            .AllSatisfy(change => MathF.Abs(change).Should().BeLessThanOrEqualTo(bound, "the changes, m²: {0}", all));
    }

    /// <summary>
    /// Bar 3 of #104: one triangle 1 m long, 0 cm wide at one end and 1 cm at the other, lies flat (facing +y) in the
    /// part of the grid that no finer grid holds. It sweeps across one pixel along z in 100 steps, so its long edge passes
    /// within 1/100 of a pixel of a row of pixel centers. At every place its summed captured area lies within one sample
    /// row along its perimeter of its true area. Main gave the triangle the whole area of every pixel whose center it
    /// covered, so a sliver along a row of centers caught most of a row.
    /// </summary>
    [Theory]
    [MemberData(nameof(Grids))]
    public void ASliverTrianglesSummedAreaLiesWithinOneSampleRowAlongItsPerimeter(int level)
    {
        const float length = 1,
            wide = 0.01f;
        float perimeter = length + wide + MathF.Sqrt(length * length + wide * wide);
        float truth = length * wide / 2;
        var sweep = Sweep(
            level: level,
            mesh: renderer =>
                renderer.CreateMesh(
                    new MeshData(
                        [
                            Flat(new(0, 0, 0)),
                            Flat(new(length, 0, 0)),
                            Flat(new(length, 0, -wide)),
                        ],
                        [0, 1, 2]
                    )
                ),
            places: width =>
                Enumerable
                    .Range(0, SliverSteps)
                    .Select(i =>
                        new Vector3(RodLeft, RodTop, Ahead(level) - i * width / PixelsPerCell / SliverSteps)
                    ),
            scale: Vector3.One
        );
        float bound = SampleRow(sweep.Width) * perimeter + Rounding(sweep.Width, length, wide);

        string all = string.Join(", ", sweep.Areas.Select(area => area.ToString("0.00000")));
        sweep.Areas.Should()
            .AllSatisfy(area =>
                area.Should().BeApproximately(truth, bound, "the captured areas, m² (true {0}): {1}", truth, all)
            );
    }

    // A sample row's width in m: a quarter of a pixel, which is a quarter of a cell.
    private static float SampleRow(float cell) => cell / PixelsPerCell / SampleRowsPerPixel;

    // The area words' rounding, in m²: half a word (a word is 1/4096 of a cell face) for each fragment of a surface of
    // `length` by `across` m, which touches at most (length / pixel + 2) by (across / pixel + 2) pixels.
    private static float Rounding(float cell, float length, float across)
    {
        float pixel = cell / PixelsPerCell;
        float fragments = (MathF.Ceiling(length / pixel) + 2) * (MathF.Ceiling(across / pixel) + 2);
        return fragments * 0.5f * cell * cell / 4096;
    }

    // How far ahead of the camera (along -z) the test's surfaces stand in each grid: inside the grid, and outside every
    // finer grid's cube and hand-over band (the 0.25 m grid's ends 2 m from the camera, the 0.5 m grid's 4 m).
    private static float Ahead(int level) =>
        level switch
        {
            0 => -1.0f,
            1 => -3.0f,
            _ => -6.0f,
        };

    // The rod's walk: its top face's captured area in m² at each of the places 1 cm apart through one cell of the grid.
    private static (float Width, float[] Areas) RodWalk(int level) =>
        Sweep(
            level: level,
            mesh: renderer => renderer.CreateMesh(Primitives.Box(new(0.5f))),
            places: width =>
                Enumerable
                    .Range(0, (int)MathF.Round(width / 0.01f))
                    .Select(i =>
                        new Vector3(RodLeft + RodLength / 2, RodTop - RodThickness / 2, Ahead(level) - 0.01f * i)
                    ),
            scale: new(RodLength, RodThickness, RodThickness)
        );

    // Renders the camera at the origin with one instance of the mesh at each place in turn, and gives the grid's cell
    // width and the summed captured area of its +y faces at each place, in m².
    private static (float Width, float[] Areas) Sweep(
        int level,
        Func<VulkanRenderer, MeshId> mesh,
        Func<float, IEnumerable<Vector3>> places,
        Vector3 scale
    )
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            screenTrace: ScreenTrace.Default,
            warmUpFrames: 0,
            lightVolume: true
        );
        try
        {
            var probe = ScreenTraceProbe.On(renderer, "volume_face_probe.comp");
            MeshId shape = mesh(renderer);
            MaterialId white = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            renderer.Render(scene, 1f);
            float width = new VolumeFaces(probe.Read(), renderer.ReadVolumeGrids(), Vector3.Zero).WidthOf(level);
            var areas = new List<float>();
            foreach (Vector3 place in places(width))
            {
                scene.Instances.Clear();
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: shape,
                        material: white,
                        position: place,
                        scale: scale,
                        chainDepth: TestChains.CamerasFrame,
                        radius: 0.6f,
                        entity: 1
                    )
                );
                scene.Time += 1.0 / 60;
                renderer.Render(scene, 1f);
                var faces = new VolumeFaces(probe.Read(), renderer.ReadVolumeGrids(), Vector3.Zero);
                areas.Add(faces.SideArea(level, PlusY) * width * width / 4096);
            }
            return (width, [.. areas]);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // A vertex of a flat surface that faces +y.
    private static Vertex Flat(Vector3 position) =>
        new()
        {
            Position = position,
            Normal = Vector3.UnitY,
            Tangent = new(x: 1, y: 0, z: 0, w: 1),
            TexCoord = new(position.X, position.Z),
        };
}
