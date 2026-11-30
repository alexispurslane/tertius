using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// A surface that lies exactly on a plane of the light volume's lattice (#101). Content is authored on round
/// coordinates, and every grid's lattice passes through the origin of the camera's frame, so a floor at y = -1 m lies on
/// a cell border of every grid. The capture gives each fragment to one cell, and that choice must not depend on where
/// the camera stands: camera-relative coordinates round differently at each camera place, and a fragment exactly on a
/// border would go to the cell above or below by that rounding, its whole area with it. The cell must be the one in
/// front of the surface, which the surface's own receivers read (volume_receive.glsl).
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
    /// crosses the 0.25 m grid's snaps at z -0.125, -0.375 and -0.625 m. In every build and in each grid, the floor's
    /// upward area lies in the row of cells in front of it, above y = -1 m, which the floor's receivers read. The probe
    /// runs after the restriction, so a coarser grid's row also holds the finer grids' area that it takes over.
    /// </summary>
    [Theory]
    [InlineData(0, 0.25f)]
    [InlineData(1, 0.5f)]
    [InlineData(2, 1f)]
    public void AFloorOnALatticePlaneStaysInTheCellsInFrontOfItAsTheCameraWalksAndTheGridsSnap(int level, float cell)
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
                    (Below: faces.UpwardArea(level, y: -1 - cell / 2), Above: faces.UpwardArea(level, y: -1 + cell / 2))
                );
            }

            string all = string.Join(", ", rows);
            rows.Should().AllSatisfy(row => row.Above.Should().BeGreaterThan(0, "the floor lies in front: {0}", all));
            rows.Should().AllSatisfy(row => row.Below.Should().Be(0, "no floor lies behind its surface: {0}", all));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
