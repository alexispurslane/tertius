using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE PLANES' LOOK (#170, step 1 of the one plane model #168; volume.glsl): each bin of a light volume cell sums the
/// look of its surfaces beside their shape, per group (the surfaces at rest and the movers): the paint, as the faces sum
/// it, and the glow. The restriction carries a child bin's look to the parent bin that takes its shape, at the capture's
/// hand-over weight, and each plane that the reduce pass keeps names its bin, so it carries that bin's look. The faces
/// still give all the light, so these tests read the volume's words, not its picture.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumePlaneLookTests
{
    private const int CellCount = 14024;
    private const int HeightBins = VolumePlanes.HeightBins;

    // The pixels of one face in volume_face_look_probe.comp: two for each of its two groups' paint and two for its glow.
    private const int ProbePixelsPerFace = 6;

    /// <summary>
    /// A face's paint and glow, as every later pass of the light volume reads them (groupPaint and faceGlow in
    /// volume.glsl), are the sums of the looks of its facing's three bins: each group's paint the sum of that group's
    /// paint, and the glow the sum of both groups' glow. This holds on every level after the restriction too, so the
    /// faces need no paint or glow sums of their own.
    /// </summary>
    [Fact]
    public void AFacesPaintAndGlowAreTheSumsOfItsFacingsThreeBinsPerGroup()
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: 800,
            height: 640,
            screenTrace: ScreenTrace.Default,
            warmUpFrames: 0,
            lightVolume: true
        );
        try
        {
            var probe = ScreenTraceProbe.On(renderer, "volume_face_look_probe.comp");
            RenderSnapshot scene = Gpu.DarkSnapshot();
            AddMixedScene(renderer, scene);
            renderer.Render(scene, 1f);
            float[] read = probe.Read();
            uint[] looks = renderer.ReadVolumeLooks();

            read.Length.Should().BeGreaterThanOrEqualTo(CellCount * 6 * ProbePixelsPerFace * 4, "every face has its pixels");
            var mismatches = new List<string>();
            ulong[] glowTotals = new ulong[2];
            for (int cell = 0; cell < CellCount; cell++)
            for (int facing = 0; facing < 6; facing++)
            {
                int face = cell * 6 + facing;
                uint[] expected = new uint[3 * 4];
                for (int third = 0; third < HeightBins; third++)
                for (int group = 0; group < 2; group++)
                {
                    int at = VolumePlanes.LookAt(group, cell, facing * HeightBins + third);
                    for (int w = 0; w < 4; w++)
                        expected[group * 4 + w] += looks[at + w];
                    for (int w = 0; w < 3; w++)
                        expected[8 + w] += looks[at + 4 + w];
                    glowTotals[group] += looks[at + 4];
                }
                uint[] actual = new uint[3 * 4];
                for (int part = 0; part < 3; part++)
                for (int w = 0; w < 4; w++)
                {
                    int low = ((face * ProbePixelsPerFace) + (2 * part)) * 4 + w;
                    actual[part * 4 + w] = (uint)read[low] | ((uint)read[low + 4] << 16);
                }
                if (!actual.SequenceEqual(expected) && mismatches.Count < 8)
                    mismatches.Add($"cell {cell} facing {facing}: [{string.Join(", ", actual)}] against [{string.Join(", ", expected)}]");
            }

            mismatches.Should().BeEmpty("a face's look is its facing's three bins' looks");
            glowTotals[0].Should().BeGreaterThan(0, "a glowing sphere at rest adds glow to the group at rest");
            glowTotals[1].Should().BeGreaterThan(0, "a glowing mover adds glow to the movers' group");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A white floor at rest and a glowing red mover lie side by side in one third of one cell of the finest grid, both
    /// facing up. The cell keeps one plane that faces up, and its bin's look holds the floor's paint in the group at rest
    /// and the mover's paint and glow in the movers' group, each the quad's area times its paint and glow.
    /// </summary>
    [Fact]
    public void APlaneCarriesTheLookOfAMoverAndOfAWallAtRestInItsBinEachInItsOwnGroup()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            RenderSnapshot scene = Gpu.DarkSnapshot();
            AddFloorAndMover(renderer, scene);
            int cell = VolumePlanes.CellOf(0, (10, 6, 4));

            renderer.KeepVolumeBins = true;
            renderer.Render(scene, 1f);
            uint[] looks = renderer.ReadVolumeLooks();
            VolumePlanes.Plane[] up =
            [
                .. VolumePlanes.PlanesOf(renderer.ReadVolumePlanes(), cell).Where(p => p.Facing == 2),
            ];

            renderer
                .ReadVolumeGrids()[0]
                .Should()
                .Be(new Vector4(x: -2, y: -2, z: -2, w: 0.25f), "the cell's index assumes this grid");
            up.Should().ContainSingle("the floor and the mover share one bin");
            // Each quad covers the centers of 2 × 4 columns of 1/16 m, each column 256 area units.
            const uint columns = 8;
            const uint area = columns * 256;
            // capturedPaint at 64 steps per unit: white is all gray, and the red mover's colored part is 0.7 of red over
            // a gray of 0.1. EmissionScale is 4, so an emission of 3 adds 3/4 of the area.
            uint[] floorPaint = [0, 0, 0, 64 * area];
            uint[] moverPaint = [columns * 11469, 0, 0, columns * 1638];
            int restAt = VolumePlanes.LookAt(0, cell, up[0].Bin);
            int moversAt = VolumePlanes.LookAt(1, cell, up[0].Bin);
            looks.AsSpan(restAt, 4).ToArray().Should().Equal(floorPaint, "the group at rest holds the floor's paint");
            looks
                .AsSpan(moversAt, 4)
                .ToArray()
                .Should()
                .Equal(moverPaint, "the movers' group holds the mover's paint");
            looks.AsSpan(restAt + 4, 3).ToArray().Should().Equal([0u, 0u, 0u], "the floor does not glow");
            looks
                .AsSpan(moversAt + 4, 3)
                .ToArray()
                .Should()
                .Equal([area * 3 / 4, 0u, 0u], "the mover glows red");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// On the two coarser levels, each bin's look after the restriction is its captured look plus the look of every child
    /// bin whose shape the restriction adds to it, at a quarter of the child cell's share, the weight at which the faces'
    /// paint restricts: within one step of each word's rounding.
    /// </summary>
    [Fact]
    public void ARestrictedBinTakesTheLookOfTheChildBinsWhoseShapeItTakesAtTheirHandOverWeight()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            RenderSnapshot scene = Gpu.DarkSnapshot();
            AddMixedScene(renderer, scene);
            renderer.KeepVolumeCapture = true;
            renderer.Render(scene, 1f);
            uint[] captured = renderer.ReadVolumeLooks();
            renderer.KeepVolumeCapture = false;
            renderer.KeepVolumeBins = true;
            renderer.Render(scene, 1f);
            uint[] bins = renderer.ReadVolumeBins();
            uint[] looks = renderer.ReadVolumeLooks();

            uint[] expected = VolumePlanes.RestrictedLooks(
                bins: bins,
                captured: captured,
                restricted: looks,
                grids: renderer.ReadVolumeGrids()
            );

            int restricted = 0;
            var mismatches = new List<string>();
            for (int word = 0; word < looks.Length; word++)
            {
                if (expected[word] != captured[word])
                    restricted++;
                if (Math.Abs((long)looks[word] - expected[word]) > 1 && mismatches.Count < 8)
                    mismatches.Add($"word {word}: {looks[word]} against {expected[word]}");
            }

            restricted.Should().BeGreaterThan(100, "the finer grids' looks reach many coarser bins");
            mismatches.Should().BeEmpty();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A cell of the finest grid holds a box at rest, whose six sides fill six bins, and a smaller floor tile under one
    /// corner, which fills a seventh. The reduce pass keeps the six sides' bins and drops the tile's, as it drops the
    /// tile's shape: no plane names the tile's bin, so no plane carries the tile's look, and the cell flags that it
    /// dropped a bin.
    /// </summary>
    [Fact]
    public void TheLookOfABinThatTheReduceDropsGoesWithItsShapeAndNoPlaneCarriesIt()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            RenderSnapshot scene = Gpu.DarkSnapshot();
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId quad = renderer.CreateMesh(Primitives.Plane(0.5f));
            MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
            // The cell from (0.5, -0.5, -1) to (0.75, -0.25, -0.75) m: the box fills its middle half on every axis, and
            // the tile one column at its low corner, a tenth of a cell above its floor.
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: new(0.625f, -0.375f, -0.875f),
                    scale: new(0.125f),
                    chainDepth: TestChains.CamerasFrame,
                    entity: 1
                )
            );
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: quad,
                    material: white,
                    position: new(0.53125f, -0.475f, -0.96875f),
                    scale: new(0.0625f, 1, 0.0625f),
                    chainDepth: TestChains.CamerasFrame,
                    entity: 2
                )
            );
            int cell = VolumePlanes.CellOf(0, (10, 6, 4));
            renderer.KeepVolumeBins = true;
            renderer.Render(scene, 1f);
            uint[] planes = renderer.ReadVolumePlanes();
            uint[] looks = renderer.ReadVolumeLooks();
            VolumePlanes.Plane[] kept = VolumePlanes.PlanesOf(planes, cell);
            int tileBin = 2 * HeightBins;

            VolumePlanes.DroppedBins(planes, cell).Should().BeTrue("the cell holds seven bins with area");
            kept.Select(p => p.Bin)
                .Should()
                .BeEquivalentTo([2, 3, 8, 9, 14, 15], "the box's six sides keep their bins");
            looks[VolumePlanes.LookAt(0, cell, tileBin) + 3].Should().BeGreaterThan(0, "the tile has paint in its bin");
            kept.Should().NotContain(p => p.Bin == tileBin, "no plane carries the dropped bin's look");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Adds a white floor tile at rest and a red tile that glows with an emission of 3 and moves, side by side in the
    /// cell from (0.5, -0.5, -1) to (0.75, -0.25, -0.75) m of the finest grid, both facing up: the floor fills the cell's
    /// low half along x at 0.2 of its height, the mover its high half at 0.24.
    /// </summary>
    private static void AddFloorAndMover(VulkanRenderer renderer, RenderSnapshot scene)
    {
        MeshId quad = renderer.CreateMesh(Primitives.Plane(0.5f));
        MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
        MaterialId red = renderer.CreateMaterial(
            new(BaseColor: new(x: 0.8f, y: 0.1f, z: 0.1f, w: 1), Roughness: 1, Reflectance: 0, Emissive: new(3, 0, 0))
        );
        scene.Instances.Add(Quad(quad: quad, material: white, place: new(0.5625f, -0.45f, -0.875f), entity: 1));
        RenderInstance mover = Quad(quad: quad, material: red, place: new(0.6875f, -0.44f, -0.875f), entity: 2);
        mover.PreviousPosition -= new Vector3(0.01f, 0, 0);
        scene.Instances.Add(mover);
    }

    // A floor tile, a quad of a quarter of a cell by a cell facing up, at rest at `place`.
    private static RenderInstance Quad(MeshId quad, MaterialId material, Vector3 place, uint entity) =>
        Gpu.Instance(
            mesh: quad,
            material: material,
            position: place,
            scale: new(0.125f, 1, 0.25f),
            chainDepth: TestChains.CamerasFrame,
            entity: entity
        );

    /// <summary>
    /// Adds a scene whose surfaces reach every level: a large tilted white slab and a white sphere at rest, a glowing red
    /// sphere at rest further out, a glowing red box that moves near the camera and a white box that moves far out.
    /// </summary>
    private static void AddMixedScene(VulkanRenderer renderer, RenderSnapshot scene)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MeshId sphere = renderer.CreateMesh(Primitives.Sphere(0.5f, segments: 48, rings: 24));
        MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
        MaterialId red = renderer.CreateMaterial(
            new(
                BaseColor: new(x: 0.9f, y: 0.2f, z: 0.1f, w: 1),
                Roughness: 1,
                Reflectance: 0,
                Emissive: new(2, 0.5f, 0)
            )
        );
        void Add(MeshId mesh, MaterialId material, Vector3 place, Vector3 scale, Quaternion turn, Vector3 step)
        {
            RenderInstance instance = Gpu.Instance(
                mesh: mesh,
                material: material,
                position: place,
                scale: scale,
                chainDepth: TestChains.CamerasFrame,
                rotation: turn,
                entity: (uint)scene.Instances.Count + 1
            );
            instance.PreviousPosition -= step;
            scene.Instances.Add(instance);
        }
        Add(
            mesh: box,
            material: white,
            place: new(0.41f, -1.33f, -2.07f),
            scale: new(15, 0.12f, 13),
            turn: Quaternion.CreateFromYawPitchRoll(0.4f, 0.3f, 0.11f),
            step: default
        );
        Add(
            mesh: sphere,
            material: white,
            place: new(0.31f, -0.17f, -1.43f),
            scale: new(1.1f, 0.9f, 1),
            turn: Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.37f),
            step: default
        );
        Add(
            mesh: sphere,
            material: red,
            place: new(4.5f, 0.5f, -5),
            scale: new(2),
            turn: Quaternion.Identity,
            step: default
        );
        Add(
            mesh: box,
            material: red,
            place: new(-2.2f, 0.4f, -0.6f),
            scale: new(0.7f),
            turn: Quaternion.Identity,
            step: new(0.02f, 0, 0)
        );
        Add(
            mesh: box,
            material: white,
            place: new(-5, -0.5f, 4),
            scale: new(1.5f),
            turn: Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.6f),
            step: new(0, 0.03f, 0)
        );
    }
}
