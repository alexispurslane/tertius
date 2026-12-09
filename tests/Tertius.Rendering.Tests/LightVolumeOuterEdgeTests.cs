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
    /// The outer grid's field and corner in a frame with a bell: a roof 0.3 m thick whose middle lies
    /// <paramref name="roof"/> m above the frame's origin, and four walls from the roof's middle down to 12 m below the
    /// origin, past the outer grid's bottom face, 6 m from the vertical through the origin, all inside the outer grid
    /// (which reaches 9 m). The camera stands <paramref name="eye"/> m above the origin.
    /// </summary>
    private static (Vector4[] Field, Vector4 Grid) FieldUnderABell(float roof = 3, float eye = 0)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId matte = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Camera.Position = new(0, eye, 0);
            scene.Camera.PreviousPosition = scene.Camera.Position;
            float wallMiddle = (roof - 12) / 2,
                wallHeight = roof + 12;
            (Vector3 Position, Vector3 Scale)[] slabs =
            [
                (new(0, roof, 0), new(12.4f, 0.3f, 12.4f)),
                (new(6, wallMiddle, 0), new(0.3f, wallHeight, 12.4f)),
                (new(-6, wallMiddle, 0), new(0.3f, wallHeight, 12.4f)),
                (new(0, wallMiddle, 6), new(12.4f, wallHeight, 0.3f)),
                (new(0, wallMiddle, -6), new(12.4f, wallHeight, 0.3f)),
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

    /// <summary>
    /// A roof in the outer grid's last layer (volume_prep.comp, THE ROUNDED TAP): the bell's roof lies 8.2 m above the
    /// origin, in the outer grid's top layer, as the deck's roof lies over the cabin. The camera stands 0.1 to 0.4 m
    /// above the origin, so the top layer's share lies between 0.6 and 0.9. A tap closed by the roof passes one less the
    /// roof cell's share, and without the rounding that part of the top layer's sky ran down through the roof into
    /// every layer below: 0.18 of the sky at a share of 0.6, 0.11 at 0.75 and 0.04 at 0.9, on 2026-12-09. The test holds
    /// for shares of 1/2 and above only. Below 1/2 the rounded pass is 1, the top layer hands its roof over to the open
    /// sky, and up to 0.24 (share 0.49) to 0.92 (share 0.05) of the sky reaches the cells under the roof. Issue #189
    /// records those values for the closed-room leak. Beside the bell, the same layers take the full sky from above.
    /// </summary>
    [Theory]
    [InlineData(0.1f)]
    [InlineData(0.25f)]
    [InlineData(0.4f)]
    public void TheCellsUnderARoofInTheOuterGridsLastLayerGetNoSkyThroughTheRoof(float eye)
    {
        (Vector4[] field, Vector4 grid) = FieldUnderABell(roof: 8.2f, eye: eye);
        int side = VolumeSweepLayout.SideOf(Outer);
        VolumeSweepLayout
            .CellShare(Outer, grid, (side / 2, side - 1, side / 2))
            .Should()
            .BeInRange(0.55f, 0.95f, "the test holds where the roof's layer keeps at least half of its cells' light");
        var fromAbove = new List<float>();
        var besideTheBell = new List<float>();
        for (int d = 0; d < VolumeSweepLayout.Directions; d++)
        {
            (int X, int Y, int Z) step = VolumeSweepLayout.DirectionStep(d);
            if (step.Y >= 0)
                continue;
            for (int y = 1; y < side - 1; y++)
            for (int z = 0; z < side; z++)
            for (int x = 0; x < side; x++)
            {
                float centerX = grid.X + (x + 0.5f) * grid.W;
                float centerZ = grid.Z + (z + 0.5f) * grid.W;
                int local = VolumeSweepLayout.CellIndex(Outer, (x, y, z));
                if (MathF.Abs(centerX) <= 4.5f && MathF.Abs(centerZ) <= 4.5f)
                    fromAbove.Add(field[VolumeSweepLayout.FieldIndex(Outer, d, local)].W);
                // The control: outside the bell's +x wall, a ray up and away from the bell meets nothing.
                else if (centerX > 6.5f && MathF.Abs(centerZ) <= 4.5f && step.X <= 0)
                    besideTheBell.Add(field[VolumeSweepLayout.FieldIndex(Outer, d, local)].W);
            }
        }

        VolumeTestReport.Write(
            $"Roof in the outer grid's last layer, eye {eye} m: largest transmission from above {fromAbove.Max():G4}, "
                + $"least beside the bell {besideTheBell.Min():G4}"
        );
        besideTheBell.Should().HaveCountGreaterThan(100);
        besideTheBell
            .Should()
            .OnlyContain(w => w > 0.9f, "the same layers take the sky from above where no roof covers them");
        fromAbove.Should().HaveCountGreaterThan(1000);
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
