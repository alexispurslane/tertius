using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The outer grid's edge (volume.glsl, THE BORDER): every cell of the outer grid holds its whole light (cellShare), and
/// the light that enters the grid's box from outside travels through the grid's planes (THE PLANES) like any other
/// light. So a cell under a roof gets no light from above through the roof, wherever the camera stands against the
/// lattice, and a cell at an open face keeps the light from beyond it. The tests read the transmission, the share of a
/// direction's light that comes from beyond the box.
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
    /// A roof in the outer grid's last layer: the bell's roof lies 8.2 m above the origin, in the outer grid's top layer,
    /// as the deck's roof lies over the cabin. The camera stands from 0.4 m below to 0.4 m above the origin, so the roof
    /// takes every place in its layer that a walk gives it. Until #191 the top layer faded toward the sky, and below a
    /// share of 1/2 (the eyes below the origin) 0.24 to 0.92 of the sky ran down through the roof into every layer under
    /// it (#189). Beside the bell, the same layers take the full light from above.
    /// </summary>
    [Theory]
    [InlineData(-0.4f)]
    [InlineData(-0.25f)]
    [InlineData(-0.1f)]
    [InlineData(0.1f)]
    [InlineData(0.25f)]
    [InlineData(0.4f)]
    public void TheCellsUnderARoofInTheOuterGridsLastLayerGetNoSkyThroughTheRoof(float eye)
    {
        (Vector4[] field, Vector4 grid) = FieldUnderABell(roof: 8.2f, eye: eye);
        int side = VolumeSweepLayout.SideOf(Outer);
        (8.2f - eye)
            .Should()
            .BeInRange(
                grid.Y + (side - 1) * grid.W,
                grid.Y + side * grid.W,
                "the roof lies in the outer grid's top layer"
            );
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
