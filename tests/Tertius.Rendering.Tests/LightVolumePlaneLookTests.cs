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

    // The words of a face's record (volume.glsl, SurfaceBucket) and of its place words (SurfacePlaces).
    private const int FaceWords = 12;
    private const int PlaceWords = 24;
    private const int FaceColor = 4;
    private const int FaceSource = 8;
    private const int PlaceMoversPaint = 20;

    /// <summary>
    /// Over the three thirds of each facing of each cell on every level, the captured look sums to its face's sums: the
    /// two groups' paint to the face's paint, the movers' paint to the face's movers' paint, and the two groups' glow to
    /// the face's glow. So the look is the faces' paint and glow, split by bin and group.
    /// </summary>
    [Fact]
    public void TheCapturedLookOfAFacingsThreeBinsSumsToItsFacesPaintMoversPaintAndGlow()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            RenderSnapshot scene = Gpu.DarkSnapshot();
            AddMixedScene(renderer, scene);
            renderer.KeepVolumeCapture = true;
            renderer.Render(scene, 1f);
            (uint[] faces, uint[] places, _) = renderer.ReadVolumeCapture();
            uint[] looks = renderer.ReadVolumeLooks();

            var mismatches = new List<string>();
            ulong[] totals = new ulong[2];
            for (int cell = 0; cell < CellCount; cell++)
            for (int facing = 0; facing < 6; facing++)
            {
                int face = cell * 6 + facing;
                uint[] paint = new uint[4];
                uint[] moversPaint = new uint[4];
                uint[] glow = new uint[3];
                for (int third = 0; third < HeightBins; third++)
                {
                    int bin = facing * HeightBins + third;
                    for (int group = 0; group < 2; group++)
                    {
                        int at = VolumePlanes.LookAt(group, cell, bin);
                        for (int w = 0; w < 4; w++)
                            paint[w] += looks[at + w];
                        for (int w = 0; w < 3; w++)
                            glow[w] += looks[at + 4 + w];
                        totals[group] += looks[at + 4];
                    }
                    for (int w = 0; w < 4; w++)
                        moversPaint[w] += looks[VolumePlanes.LookAt(1, cell, bin) + w];
                }
                bool equal =
                    paint.SequenceEqual(faces.AsSpan(face * FaceWords + FaceColor, 4).ToArray())
                    && moversPaint.SequenceEqual(places.AsSpan(face * PlaceWords + PlaceMoversPaint, 4).ToArray())
                    && glow.SequenceEqual(faces.AsSpan(face * FaceWords + FaceSource, 3).ToArray());
                if (!equal && mismatches.Count < 8)
                    mismatches.Add($"cell {cell} facing {facing}");
            }

            mismatches.Should().BeEmpty("the look and the face add the same words of each sample");
            totals[0].Should().BeGreaterThan(0, "a glowing sphere at rest adds glow to the group at rest");
            totals[1].Should().BeGreaterThan(0, "a glowing mover adds glow to the movers' group");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A white floor at rest and a glowing red mover lie side by side in one third of one cell of the finest grid, both
    /// facing up. The cell keeps one plane that faces up, and its bin's look holds the floor's paint in the group at rest
    /// and the mover's paint and glow in the movers' group, as the cell's upward face sums them.
    /// </summary>
    [Fact]
    public void APlaneCarriesTheLookOfAMoverAndOfAWallAtRestInItsBinEachInItsOwnGroup()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            RenderSnapshot scene = Gpu.DarkSnapshot();
            MeshId quad = renderer.CreateMesh(Primitives.Plane(0.5f));
            MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
            MaterialId red = renderer.CreateMaterial(
                new(
                    BaseColor: new(x: 0.8f, y: 0.1f, z: 0.1f, w: 1),
                    Roughness: 1,
                    Reflectance: 0,
                    Emissive: new(3, 0, 0)
                )
            );
            // The cell from (0.5, -0.5, -1) to (0.75, -0.25, -0.75) m: the floor fills its low half along x at 0.2 of
            // its height, the mover its high half at 0.24.
            scene.Instances.Add(Quad(quad: quad, material: white, place: new(0.5625f, -0.45f, -0.875f), entity: 1));
            RenderInstance mover = Quad(quad: quad, material: red, place: new(0.6875f, -0.44f, -0.875f), entity: 2);
            mover.PreviousPosition -= new Vector3(0.01f, 0, 0);
            scene.Instances.Add(mover);
            int cell = VolumePlanes.CellOf(0, (10, 6, 4));

            renderer.KeepVolumeCapture = true;
            renderer.Render(scene, 1f);
            (uint[] faces, uint[] places, _) = renderer.ReadVolumeCapture();
            renderer.KeepVolumeCapture = false;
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
            int face = cell * 6 + 2;
            uint[] facePaint = faces.AsSpan(face * FaceWords + FaceColor, 4).ToArray();
            uint[] moversPaint = places.AsSpan(face * PlaceWords + PlaceMoversPaint, 4).ToArray();
            uint[] restPaint = [.. facePaint.Zip(moversPaint, (all, moving) => all - moving)];
            int restAt = VolumePlanes.LookAt(0, cell, up[0].Bin);
            int moversAt = VolumePlanes.LookAt(1, cell, up[0].Bin);
            restPaint[3].Should().BeGreaterThan(0, "the floor at rest has paint");
            moversPaint[3].Should().BeGreaterThan(0, "the mover has paint");
            looks.AsSpan(restAt, 4).ToArray().Should().Equal(restPaint, "the group at rest holds the floor's paint");
            looks
                .AsSpan(moversAt, 4)
                .ToArray()
                .Should()
                .Equal(moversPaint, "the movers' group holds the mover's paint");
            looks.AsSpan(restAt + 4, 3).ToArray().Should().Equal([0u, 0u, 0u], "the floor does not glow");
            looks
                .AsSpan(moversAt + 4, 3)
                .ToArray()
                .Should()
                .Equal(faces.AsSpan(face * FaceWords + FaceSource, 3).ToArray(), "the mover's glow is the face's glow");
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
