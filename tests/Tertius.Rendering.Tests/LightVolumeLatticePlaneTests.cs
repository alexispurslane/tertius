using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// A surface that lies exactly on a plane of the light volume's lattice (#93). Content is authored on round coordinates,
/// and every grid's lattice passes through the origin of the camera's frame, so a floor at y = -1 m lies on a cell border
/// of every grid. The capture gives each fragment to one cell, and that choice must not depend on where the camera stands:
/// camera-relative coordinates round differently at each camera place, and a fragment exactly on a border would go to
/// the cell above or below by that rounding, its whole area with it.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeLatticePlaneTests
{
    private const int Width = 512;
    private const int Height = 168;

    // The floor: a slab 1/16 m thick whose top face lies at y = -1 m, both exact in binary, wide enough to cover the
    // finest grid's cells under the camera at every place of the walk.
    private static readonly Vector3 FloorCenter = new(0, -1.03125f, -0.5f);
    private static readonly Vector3 FloorSize = new(6, 0.0625f, 6);

    /// <summary>
    /// The camera walks 16 steps of 4.92 cm toward -z, as in the demo's corridor walk, with a bob of up to 1 cm in y: it
    /// crosses the 0.25 m grid's snaps at z -0.125, -0.375 and -0.625 m. In every build, the floor's upward area in the
    /// finest grid lies in one row of cells, and the same row in every build.
    /// </summary>
    [Fact]
    public void AFloorOnALatticePlaneKeepsItsCellsAsTheCameraWalksAndTheGridSnaps()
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
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: FloorCenter,
                    scale: FloorSize,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 1
                )
            );
            var rows = new List<(float Below, float Above)>();
            for (int step = 0; step < 16; step++)
            {
                Vector3 camera = new(0.003f * step, 0.01f * MathF.Sin(0.7f * step), -0.0492f * step);
                scene.Camera.PreviousPosition = scene.Camera.Position;
                scene.Camera.Position = camera;
                scene.Time += 1.0 / 60;
                renderer.Render(scene, 1f);
                var faces = new VolumeFaces(probe.Read(), renderer.ReadVolumeGrids(), camera);
                rows.Add(
                    (Below: faces.UpwardArea(level: 0, y: -1.125f), Above: faces.UpwardArea(level: 0, y: -0.875f))
                );
            }

            rows.Should()
                .AllSatisfy(row => (row.Below + row.Above).Should().BeGreaterThan(0, "the floor lies in the grid"));
            rows.Select(row => row.Above == 0)
                .Distinct()
                .Should()
                .ContainSingle(
                    "the floor's area goes to the same row of cells in every build: {0}",
                    string.Join(", ", rows)
                );
            rows.Should()
                .AllSatisfy(row => MathF.Min(row.Below, row.Above).Should().Be(0, "the whole floor goes to one row"));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
