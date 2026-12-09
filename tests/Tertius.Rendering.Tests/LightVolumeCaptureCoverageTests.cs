using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The coverage of the light volume's look capture. The capture takes a triangle's surface at the centers of the
/// sub-voxel columns along the triangle's axis, 4 × 4 per cell side: each center that the triangle covers adds the paint
/// of one column's area, 256 in the probe's units of 4096 per cell face, to the look of its bin (volume.glsl, THE
/// PLANES' LOOK). Where
/// triangles share an edge or a corner, a center on it must count in exactly one of them. Otherwise the cell holds a
/// seam of the surface twice, or not at all.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeCaptureCoverageTests
{
    private const int Width = 512;
    private const int Height = 168;

    // The finest grid with the camera at the frame's origin: its low corner at -2 m on each axis and cells of 0.25 m, so
    // its sub-voxel columns are 1/16 m wide and their centers lie at -2 m + (i + 1/2) / 16 m.
    private static readonly Vector4 FinestGrid = new(x: -2, y: -2, z: -2, w: 0.25f);
    private const float Column = 0.0625f;

    // The square's middle lies on the center of column 32 on x and z, and its corners lie 24 1/4 columns to each side,
    // between two centers. So each diagonal through the middle runs through 49 centers, and the square covers 49 × 49
    // centers, none of them on its outer edges.
    private const float Middle = -2 + 32.5f * Column;
    private const float HalfSpan = 24.25f * Column;
    private const int CentersAcross = 49;

    // The square lies across y, inside the finest grid and away from its cell borders.
    private const float Height0 = -0.71875f;

    // The +y side of a cell (volume_layout.glsl: +x, -x, +y, -y, +z, -z).
    private const int UpSide = 2;

    /// <summary>
    /// The squares: two triangles that share a diagonal through 49 centers, and four triangles that share a corner on the
    /// center of the middle column and four half diagonals; each plain and mirrored.
    /// </summary>
    public static TheoryData<string, bool> Squares =>
        new()
        {
            { "two triangles", false },
            { "two triangles", true },
            { "four triangles around a middle corner", false },
            { "four triangles around a middle corner", true },
        };

    /// <summary>
    /// A square whose shared edges run through column centers adds the area of each center that it covers once: the
    /// finest grid's +y sides hold 256 for each of its 49 × 49 centers, the centers on the shared edges and the shared
    /// corner included.
    /// </summary>
    [Theory]
    [MemberData(nameof(Squares))]
    public void AColumnCenterOnAnEdgeOrCornerThatTrianglesShareAddsItsAreaOnce(string square, bool mirrored)
    {
        MeshData mesh = square == "two triangles" ? Primitives.Plane(halfSize: 0.5f) : FourTriangles();

        (VolumeFaces faces, Vector4 finest) = Capture(mesh: mesh, mirrored: mirrored);

        finest.Should().Be(FinestGrid, "the square's edges run through the column centers of this grid");
        float total = SideTotal(faces: faces, level: 0, side: UpSide);
        VolumeTestReport.Write($"{square}{(mirrored ? ", mirrored" : "")}: +y area {total}");
        total.Should().Be(256f * CentersAcross * CentersAcross, "each covered column center counts once");
    }

    // The unit square of Primitives.Plane, cut into four triangles that meet at its middle and face +y. The chain that the
    // renderer builds would give the capture the flat square as two triangles without the middle, at no error. So the
    // mesh says that it has no levels, and the capture reads its four triangles on every grid level.
    private static MeshData FourTriangles()
    {
        static Vertex V(float x, float z) =>
            new()
            {
                Position = new(x, 0, z),
                Normal = Vector3.UnitY,
                Tangent = new(x: 1, y: 0, z: 0, w: 1),
                TexCoord = new(x + 0.5f, z + 0.5f),
            };

        uint[] indices = [4, 0, 1, 4, 1, 2, 4, 2, 3, 4, 3, 0];
        return new(
            [V(x: -0.5f, z: 0.5f), V(x: 0.5f, z: 0.5f), V(x: 0.5f, z: -0.5f), V(x: -0.5f, z: -0.5f), V(x: 0, z: 0)],
            indices
        )
        {
            Lods = [],
        };
    }

    // Renders one frame of the mesh scaled to the square and gives the probe's faces and the finest grid.
    private static (VolumeFaces Faces, Vector4 Finest) Capture(MeshData mesh, bool mirrored)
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
            MeshId square = renderer.CreateMesh(mesh);
            MaterialId white = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            float span = 2 * HalfSpan;
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: square,
                    material: white,
                    position: new(Middle, Height0, Middle),
                    scale: new((mirrored ? -1 : 1) * span, 1, span),
                    chainDepth: TestChains.CamerasFrame
                )
            );
            renderer.Render(scene, 1f);
            Vector4[] grids = renderer.ReadVolumeGrids();
            return (new VolumeFaces(probe.Read(), grids, Vector3.Zero), grids[0]);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // The probe's covered area (volume_face_probe.comp) summed over the faces on `side` of every cell of the level's grid.
    private static float SideTotal(VolumeFaces faces, int level, int side)
    {
        int n = VolumeFaces.CellsAcross(level);
        var half = new Vector3(faces.WidthOf(level) / 2);
        float total = 0;
        for (int z = 0; z < n; z++)
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
            total += faces.At(level, faces.LowCornerOf(level, (x, y, z)) + half, side).Y;
        return total;
    }
}
