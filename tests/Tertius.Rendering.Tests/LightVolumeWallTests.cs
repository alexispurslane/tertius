using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// A wall that spans its cells in the directional light volume (issues #47 and #68). Each scene is given in cells of
/// width c, and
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
    // camera at z = 4.9 c, about three cells along z for each cell along x from the receiver. The emitter starts at
    // x = 1.1 c, outside the wall's cell layer. Most of the light that reaches the receiver travels in the directions
    // (−1, ±1, −3): tilted toward the wall's plane, and crossing it. The emitter lies where the grid's share is 1 (#75):
    // at z = 6 c, where it lay before, the share is 0, and the coarser grid gives its light, in whose cells the emitter
    // lies inside the wall's layer and leaks along it (#68). The emitter reaches 8 c up and down: each cell casts one ray
    // per direction (THE TRACE, volume_trace.glsl), and the rays (1, ±1, 3) from the receiver's cells climb or fall about
    // 3 c on their way to it. An emitter 2 c tall lay between them, and the open light was 1.3e-5 of what it is now.
    private static readonly Layout Along = new(
        ReceiverMin: new(-2.4f, -1, -4.48f),
        ReceiverMax: new(-1.2f, 1, -4.32f),
        EmitterCenter: new(2.05f, 0, 4.9f),
        EmitterTurn: Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2),
        EmitterSize: new(1.9f, 16)
    );

    // Inside the wall's layer: the receiver of Along, and a narrow emitter that faces −z from behind the camera, as in
    // Along, but on the wall's far side inside the wall's own layer of cells, 0.30 c < x < c. The rays (1, ±1, 3) from the
    // receiver's cells meet the emitter's plane at about x = 0.63 c and 1.3 c, so an emitter from 0.55 c to 0.85 c meets
    // them, and one from 0.65 c to 0.95 c met none. A line from it to the
    // receiver crosses the wall, so the right value is 0. The layer rule passes the light along the layer (#68).
    private static Layout InsideTheLayer(float place) =>
        new(
            ReceiverMin: Along.ReceiverMin,
            ReceiverMax: Along.ReceiverMax,
            EmitterCenter: new(place, 0, Along.EmitterCenter.Z),
            EmitterTurn: Along.EmitterTurn,
            EmitterSize: new(0.3f, 16)
        );

    /// <summary>The wall between the emitter and the receiver.</summary>
    private enum WallKind
    {
        /// <summary>No wall: the open light.</summary>
        None,

        /// <summary>The slab of 0.16 c, whole.</summary>
        Solid,

        /// <summary>
        /// The slab with a hole of 0.25 c × 0.25 c at the low corner of each cell for 16 cells in y and 18 in z around the
        /// light's path, and whole beyond. The raster samples a cell face at 4 × 4 points, so each hole takes one sample:
        /// the wall covers 15/16 of each cell's cross-section.
        /// </summary>
        Grille,

        /// <summary>
        /// A one-sided black card of 1.2 c × 1.2 c at x = 0.5 c, its front toward the emitter (+x). It lies across four
        /// cells and covers 0.36 of the cross-section of each, under WallAcross, so its cells are no wall cells.
        /// </summary>
        CardFacingTheEmitter,

        /// <summary>The card of <see cref="CardFacingTheEmitter"/>, its front toward the receiver (−x).</summary>
        CardFacingTheReceiver,
    }

    /// <summary>
    /// The red light that the left half of the view shows, summed over its pixels, with the wall <paramref name="wall"/>.
    /// Only the receiver lies there.
    /// </summary>
    private static double ReceiverLight(Layout layout, float cell, WallKind wall)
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
            if (wall == WallKind.Solid)
                scene.Instances.Add(
                    Slab(material: black, min: new(0.14f, -40, -40), max: new(0.30f, 40, 40), entity: 3)
                );
            if (wall is WallKind.CardFacingTheEmitter or WallKind.CardFacingTheReceiver)
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: plane,
                        material: black,
                        position: new Vector3(0.5f, 0, -4) * cell,
                        scale: new Vector3(1.2f, 1, 1.2f) * cell,
                        chainDepth: TestChains.CamerasFrame,
                        rotation: Quaternion.CreateFromAxisAngle(
                            Vector3.UnitZ,
                            wall == WallKind.CardFacingTheEmitter ? -MathF.PI / 2 : MathF.PI / 2
                        ),
                        entity: 3
                    )
                );
            if (wall == WallKind.Grille)
            {
                // The holed part spans y from −8 to 8 cells and z from −8 to 10; four whole slabs close the rest.
                const float x0 = 0.14f,
                    x1 = 0.30f;
                scene.Instances.Add(Slab(material: black, min: new(x0, -40, -40), max: new(x1, -8, 40), entity: 3));
                scene.Instances.Add(Slab(material: black, min: new(x0, 8, -40), max: new(x1, 40, 40), entity: 3));
                scene.Instances.Add(Slab(material: black, min: new(x0, -8, -40), max: new(x1, 8, -8), entity: 3));
                scene.Instances.Add(Slab(material: black, min: new(x0, -8, 10), max: new(x1, 8, 40), entity: 3));
                for (int y = -8; y < 8; y++)
                {
                    scene.Instances.Add(
                        Slab(material: black, min: new(x0, y + 0.25f, -8), max: new(x1, y + 1, 10), entity: 3)
                    );
                    for (int z = -8; z < 10; z++)
                        scene.Instances.Add(
                            Slab(material: black, min: new(x0, y, z + 0.25f), max: new(x1, y + 0.25f, z + 1), entity: 3)
                        );
                }
            }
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

    // Main at 4163e5a3b let light through a wall across its cells along the tilted directions: a cell with a wall across
    // it passed 2/3 of the light along (1, 3, 1) through an x wall. Measured there: 0.433 of the open light along the
    // wall at both cell sizes, and 1.03e-3 across it at 0.25 m. The layer rule (#47) dropped the taps that cross a wall's
    // layer. Each ray of the trace (#169) stops at the wall's plane, so no line through the wall carries light: measured
    // 1.3e-5 of the open light along the wall and 2.0e-5 across it, at both cell sizes.
    [Theory]
    [InlineData("across", 0.25f)]
    [InlineData("across", 0.5f)]
    [InlineData("along", 0.25f)]
    [InlineData("along", 0.5f)]
    public void LightDoesNotTravelThroughAWallThatSpansItsCells(string direction, float cell)
    {
        Layout layout = direction == "across" ? Across : Along;
        double open = ReceiverLight(layout: layout, cell: cell, wall: WallKind.None);
        double walled = ReceiverLight(layout: layout, cell: cell, wall: WallKind.Solid);

        VolumeTestReport.Write(
            $"{direction} the wall, cell {cell}: receiver's light without the wall {open:G4}, with it {walled:G4}"
        );
        open.Should().BeGreaterThan(0.5, "without the wall the emitter lights the receiver");
        (walled / open).Should().BeLessThan(1e-3, "every line from the emitter to the receiver crosses the wall");
    }

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    public void AWallThatCoversFifteenSixteenthsOfEachCellStillStopsTheLightAlongIt(float cell)
    {
        // The layer rule takes a cell as a wall cell when a face covers WallAcross, 0.9, of its cross-section, so that a
        // wall that misses a raster sample in each cell, as a grille does, still drops the taps across its layer. The
        // capture samples each cell face at 4 × 4 points and the holes take one of them, so the volume sees no hole:
        // measured 2.9e-4 of the open light at both cell sizes, the solid wall's share. Main before the rule
        // (4163e5a3b) passed 0.458 at 0.25 m and 0.370 at 0.5 m. Right: the holes' own share, about 1/16 of the light
        // that meets the grille, which the capture cannot see.
        double open = ReceiverLight(layout: Along, cell: cell, wall: WallKind.None);
        double walled = ReceiverLight(layout: Along, cell: cell, wall: WallKind.Grille);

        VolumeTestReport.Write(
            $"along a grille that covers 15/16 of each cell, cell {cell}: receiver's light without it {open:G4}, with it {walled:G4}, share {walled / open:G4}"
        );
        (walled / open).Should().BeLessThan(1e-3, "a wall that covers 15/16 of each cell is a wall cell");
    }

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    public void AOneSidedCardStopsTheSameLightWhicheverWayItFaces(float cell)
    {
        // A plane blocks from both sides (volume.glsl, THE PLANES), so a one-sided surface stops light from behind as
        // from the front. The card is 1.2 c wide, so it crosses the lines through the cell centers along which the
        // trace's rays run.
        double open = ReceiverLight(layout: Across, cell: cell, wall: WallKind.None);
        double front = ReceiverLight(layout: Across, cell: cell, wall: WallKind.CardFacingTheEmitter);
        double back = ReceiverLight(layout: Across, cell: cell, wall: WallKind.CardFacingTheReceiver);

        VolumeTestReport.Write(
            $"a one-sided card across the light, cell {cell}: open {open:G4}, front to the emitter {front:G4}, back to it {back:G4}"
        );
        (open - front).Should().BeGreaterThan(0.05 * open, "the card stops a part of the light");
        ((open - back) / (open - front))
            .Should()
            .BeInRange(0.8, 1.25, "the card stops about the same light from either side");
    }

    [Theory]
    [InlineData(0.25f, 0.5f)]
    [InlineData(0.25f, 0.7f)]
    [InlineData(0.5f, 0.5f)]
    [InlineData(0.5f, 0.7f)]
    [InlineData(1.0f, 0.5f)]
    [InlineData(1.0f, 0.7f)]
    public void ASourceInsideAWallsLayerOnItsFarSideSendsNoLightAcrossTheWall(float cell, float place)
    {
        Layout layout = InsideTheLayer(place);
        double open = ReceiverLight(layout: layout, cell: cell, wall: WallKind.None);
        double walled = ReceiverLight(layout: layout, cell: cell, wall: WallKind.Solid);

        VolumeTestReport.Write(
            $"source inside the wall's layer at x {place} c, cell {cell}: receiver's light without the wall {open:G4}, with it {walled:G4}, share {walled / open:G4}"
        );
        open.Should().BeGreaterThan(0.1, "without the wall the emitter lights the receiver");
        (walled / open).Should().BeLessThan(1e-3, "every line from the emitter to the receiver crosses the wall (#68)");
    }
}
