using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The outer grid's edge (volume_prep.comp, THE EDGE BY RAYS): beyond the outermost grid nothing is known, so a cell
/// whose share falls below 1 hands the rest of its light to the open sky. It hands it over only along a direction whose
/// straight ray from the cell's field point (THE FIELD POINT) leaves the grid's box without crossing a plane (THE
/// PLANES), both in volume.glsl. So a cell under a roof gets no sky through the roof, and a cell at an open face keeps
/// its sky.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeOuterEdgeTests
{
    private const int Outer = VolumeSweepLayout.Levels - 1;

    /// <summary>
    /// The outer grid's field and corner in a frame with a bell: a roof 3 m above the camera and four walls from it down
    /// past the outer grid's bottom face, 6 m from the camera, all inside the outer grid (which reaches 9 m).
    /// </summary>
    private static (Vector4[] Field, Vector4 Grid) FieldUnderABell()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId matte = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            (Vector3 Position, Vector3 Scale)[] slabs =
            [
                (new(0, 3, 0), new(12.4f, 0.3f, 12.4f)),
                (new(6, -4.5f, 0), new(0.3f, 15, 12.4f)),
                (new(-6, -4.5f, 0), new(0.3f, 15, 12.4f)),
                (new(0, -4.5f, 6), new(12.4f, 15, 0.3f)),
                (new(0, -4.5f, -6), new(12.4f, 15, 0.3f)),
            ];
            uint entity = 1;
            foreach ((Vector3 position, Vector3 scale) in slabs)
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: matte,
                        position: position,
                        scale: scale,
                        chainDepth: TestChains.CamerasFrame,
                        rotation: Quaternion.Identity,
                        entity: entity++
                    )
                );
            renderer.Render(scene, 1f);
            return (renderer.ReadVolumeField(), renderer.ReadVolumeGrids()[Outer]);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The transmission of the outer grid's bottom layer of cells inside the bell (more than 2 m from its walls, so that a straight ray down leaves the box before it meets a wall), in
    /// the directions whose light travels down (<paramref name="down"/>) or up.
    /// </summary>
    private static List<float> BottomLayerTransmission(Vector4[] field, Vector4 grid, bool down)
    {
        var found = new List<float>();
        int side = VolumeSweepLayout.SideOf(Outer);
        for (int d = 0; d < VolumeSweepLayout.Directions; d++)
        {
            if (VolumeSweepLayout.DirectionStep(d).Y < 0 != down)
                continue;
            for (int z = 0; z < side; z++)
            for (int x = 0; x < side; x++)
            {
                float centerX = grid.X + (x + 0.5f) * grid.W;
                float centerZ = grid.Z + (z + 0.5f) * grid.W;
                if (MathF.Abs(centerX) > 4 || MathF.Abs(centerZ) > 4)
                    continue;
                VolumeSweepLayout
                    .CellShare(Outer, grid, (x, 0, z))
                    .Should()
                    .BeLessThan(1, "the bottom layer fades out");
                int local = VolumeSweepLayout.CellIndex(Outer, (x, 0, z));
                found.Add(field[VolumeSweepLayout.FieldIndex(Outer, d, local)].W);
            }
        }
        return found;
    }

    [Fact]
    public void TheOuterGridsBottomLayerUnderARoofGetsNoSkyThroughTheRoof()
    {
        (Vector4[] field, Vector4 grid) = FieldUnderABell();
        List<float> fromAbove = BottomLayerTransmission(field, grid, down: true);

        VolumeTestReport.Write($"Outer edge under a bell, light from above: largest transmission {fromAbove.Max():G4}");
        fromAbove.Should().HaveCountGreaterThan(100);
        fromAbove
            .Should()
            .OnlyContain(w => w < 0.02f, "every straight ray up from inside the bell meets the roof or a wall");
    }

    [Fact]
    public void TheOuterGridsBottomLayerKeepsTheSkyBelowItsOpenFace()
    {
        (Vector4[] field, Vector4 grid) = FieldUnderABell();
        List<float> fromBelow = BottomLayerTransmission(field, grid, down: false);

        VolumeTestReport.Write($"Outer edge under a bell, light from below: least transmission {fromBelow.Min():G4}");
        fromBelow.Should().HaveCountGreaterThan(100);
        fromBelow
            .Should()
            .OnlyContain(w => w > 0.45f, "a straight ray down leaves the grid's box through its open bottom face");
    }
}
