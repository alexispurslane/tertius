using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// A wall that spans its cells in the directional light volume (issue #47). Each scene is given in cells of width c, and
/// the camera is at the origin, so every grid's cell borders lie at whole multiples of c. A scene has no lamp, no ambient
/// light and no environment, and its only light is a red emitter. A black wall slab of 0.16 c lies inside the cell layer
/// 0 ≤ x ≤ c and reaches 40 c along y and z both ways, past the outer grid. The emitter lies at x ≥ 1.1 c, outside the
/// wall's cells, and a white receiver at x ≤ −1.2 c. Every line from the emitter to the receiver crosses the wall, so the
/// receiver gets no light. Each face of the receiver reads cells 0.45 cell along its normal, by trilinear weights, so no
/// face reads the wall's cell: the test sees only light that travels through the wall, not a read of the wall's cell.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeWallTests
{
    private const float Radiance = 8;
    private const int Size = 64;

    /// <summary>The receiver, the emitter and the turn of the emitter's front (+y of the unit plane), in cells.</summary>
    private readonly record struct Layout(
        Vector3 ReceiverMin,
        Vector3 ReceiverMax,
        Vector3 EmitterCenter,
        Quaternion EmitterTurn,
        Vector2 EmitterSize
    );

    // Across the wall: the receiver's face at x = −1.5 c faces +x, and the emitter at x = 1.5 c faces −x, across from it.
    // Most of the emitter's light travels in the directions whose largest component is x.
    private static readonly Layout Across = new(
        ReceiverMin: new(-1.66f, -1, -5),
        ReceiverMax: new(-1.5f, 1, -3),
        EmitterCenter: new(1.5f, 0, -4),
        EmitterTurn: Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2),
        EmitterSize: new(2, 2)
    );

    // Along the wall: the receiver's face at z = −4.32 c faces +z (the camera), and the emitter faces −z from behind the
    // camera, about three cells along z for each cell along x from the receiver. The emitter starts at x = 1.1 c, outside
    // the wall's cell layer. Most of the light that reaches the receiver travels in the directions (−1, ±1, −3): tilted
    // toward the wall's plane, and crossing it.
    private static readonly Layout Along = new(
        ReceiverMin: new(-2.4f, -1, -4.48f),
        ReceiverMax: new(-1.2f, 1, -4.32f),
        EmitterCenter: new(2.05f, 0, 6),
        EmitterTurn: Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2),
        EmitterSize: new(1.9f, 2)
    );

    /// <summary>The red light that the left half of the view shows, summed over its pixels. Only the receiver lies there.</summary>
    private static double ReceiverLight(Layout layout, float cell, bool wall)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId plane = renderer.CreateMesh(Primitives.Plane(0.5f));
            MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
            MaterialId black = renderer.CreateMaterial(new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(Radiance, 0, 0))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            RenderInstance Slab(MaterialId material, Vector3 min, Vector3 max, uint entity) =>
                Gpu.Instance(
                    mesh: box,
                    material: material,
                    position: (min + max) / 2 * cell,
                    scale: (max - min) * cell,
                    chainDepth: TestChains.CamerasFrame,
                    entity: entity
                );
            scene.Instances.Add(Slab(material: white, min: layout.ReceiverMin, max: layout.ReceiverMax, entity: 1));
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: plane,
                    material: glow,
                    position: layout.EmitterCenter * cell,
                    scale: new Vector3(layout.EmitterSize.X, 1, layout.EmitterSize.Y) * cell,
                    chainDepth: TestChains.CamerasFrame,
                    rotation: layout.EmitterTurn,
                    entity: 2
                )
            );
            if (wall)
                scene.Instances.Add(
                    Slab(material: black, min: new(0.14f, -40, -40), max: new(0.30f, 40, 40), entity: 3)
                );
            renderer.Render(scene, 1f);
            float[] hdr = renderer.ReadHdr();
            double sum = 0;
            for (int py = 0; py < Size; py++)
            for (int px = 0; px < Size / 2; px++)
                sum += hdr[4 * (py * Size + px)];
            return sum;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // Main lets light through a wall that spans its cells along the tilted directions: a cell with a wall across it
    // passes 2/3 of the light along (1, 3, 1) through an x wall. The cases that fail on main are skipped until #47.
    private const string ThroughTheWall =
        "#47: main lets light through a wall across its cells along the tilted directions. A repair must bring the "
        + "share of the open light that passes the wall under 1e-3. Measured on main at 4163e5a3b: ";

    [Theory]
    [InlineData("across", 0.25f, Skip = ThroughTheWall + "1.03e-3 across the wall at 0.25 m.")]
    [InlineData("across", 0.5f)]
    [InlineData("along", 0.25f, Skip = ThroughTheWall + "0.433 along the wall at 0.25 m.")]
    [InlineData("along", 0.5f, Skip = ThroughTheWall + "0.433 along the wall at 0.5 m.")]
    public void LightDoesNotTravelThroughAWallThatSpansItsCells(string direction, float cell)
    {
        Layout layout = direction == "across" ? Across : Along;
        double open = ReceiverLight(layout: layout, cell: cell, wall: false);
        double walled = ReceiverLight(layout: layout, cell: cell, wall: true);

        VolumeTestReport.Write(
            $"{direction} the wall, cell {cell}: receiver's light without the wall {open:G4}, with it {walled:G4}"
        );
        open.Should().BeGreaterThan(0.5, "without the wall the emitter lights the receiver");
        (walled / open).Should().BeLessThan(1e-3, "every line from the emitter to the receiver crosses the wall");
    }
}
