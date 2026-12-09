using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE PLANES' LOOK (#170, step 1 of the one plane model #168; volume.glsl): each bin of a light volume cell sums the
/// look of its surfaces beside their shape, per group (the surfaces at rest and the movers): the paint and the glow, and
/// the movers' shape. The capture adds a look only with its area, the restriction carries a child bin's look with its
/// shape, and the reduce pass copies each kept plane's bin's look into the planes' looks and zeroes the bins' looks.
/// These tests read the volume's words, not its picture.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumePlaneLookTests
{
    private const int HeightBins = VolumePlanes.HeightBins;

    /// <summary>
    /// The movers' shape of a bin (volume.glsl, THE PLANES' LOOK) sums the area, normal and place words of the movers'
    /// samples in the bin, as the bin sums those of all its samples. A white mover of 2 m by 2 m alone, captured with one
    /// workgroup per cluster, crosses 64 cells of the finest grid, more bins than the workgroup's 32 slots hold, so its
    /// samples reach the bins both through the workgroup's slots and at once. Every bin's movers' shape is then the bin's
    /// own shape, word for word.
    /// </summary>
    [Fact]
    public void ABinOfAMoverAloneHoldsItsWholeShapeInItsMoversShape()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            RenderSnapshot scene = Gpu.DarkSnapshot();
            AddLargeMover(renderer, scene);
            renderer.SpreadCaptureColumns = false;
            renderer.KeepVolumeCapture = true;
            renderer.Render(scene, 1f);
            uint[] bins = renderer.ReadVolumeBins();
            uint[] looks = renderer.ReadVolumeLooks();

            int withArea = 0;
            var mismatches = new List<string>();
            for (int cell = 0; cell < VolumePlanes.CellOf(1, (0, 0, 0)); cell++)
            for (int bin = 0; bin < VolumePlanes.BinsPerCell; bin++)
            {
                int at = (cell * VolumePlanes.BinsPerCell + bin) * VolumePlanes.BinWords;
                uint[] shape = bins.AsSpan(at, 7).ToArray();
                uint[] movers = looks
                    .AsSpan(VolumePlanes.LookAt(VolumePlanes.MoversShapeBlock, cell, bin), 7)
                    .ToArray();
                withArea += shape[0] != 0 ? 1 : 0;
                if (!movers.SequenceEqual(shape) && mismatches.Count < 8)
                    mismatches.Add(
                        $"cell {cell} bin {bin}: [{string.Join(", ", movers)}] against [{string.Join(", ", shape)}]"
                    );
            }

            withArea.Should().BeGreaterThan(64, "the mover crosses 64 cells of the finest grid");
            mismatches.Should().BeEmpty("the mover's every sample adds to its bin's movers' shape");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The surfaces at rest of the mixed scene add their shape to the bins and nothing to the movers' shapes, and the red
    /// mover adds to both: the movers' shapes hold some area, less than the bins'.
    /// </summary>
    [Fact]
    public void TheMoversShapesHoldTheMoversAreaAndNotTheAreaAtRest()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            RenderSnapshot scene = Gpu.DarkSnapshot();
            AddMixedScene(renderer, scene);
            renderer.KeepVolumeCapture = true;
            renderer.Render(scene, 1f);
            uint[] bins = renderer.ReadVolumeBins();
            uint[] looks = renderer.ReadVolumeLooks();
            long binArea = 0,
                moversArea = 0;
            int larger = 0;
            for (int cell = 0; cell < 14024; cell++)
            for (int bin = 0; bin < VolumePlanes.BinsPerCell; bin++)
            {
                uint area = bins[(cell * VolumePlanes.BinsPerCell + bin) * VolumePlanes.BinWords];
                uint movers = looks[VolumePlanes.LookAt(VolumePlanes.MoversShapeBlock, cell, bin)];
                binArea += area;
                moversArea += movers;
                larger += movers > area ? 1 : 0;
            }

            moversArea.Should().BeGreaterThan(0, "the red mover adds its area to its bins' movers' shapes");
            moversArea.Should().BeLessThan(binArea / 2, "the slab and the sphere at rest add none");
            larger.Should().Be(0, "a bin's movers' shape is a part of its shape");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A white mover of 2 m by 2 m, captured with one workgroup per cluster, crosses 64 cells of the finest grid, more bins
    /// than the workgroup's 32 slots hold, so many of its samples add to the volume at once. Its whole look lies in the
    /// movers' group all the same.
    /// </summary>
    [Fact]
    public void AMoverThatOverflowsTheWorkgroupsSlotsKeepsItsWholeLookInTheMoversGroup()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            RenderSnapshot scene = Gpu.DarkSnapshot();
            AddLargeMover(renderer, scene);
            renderer.SpreadCaptureColumns = false;
            renderer.KeepVolumeCapture = true;
            renderer.Render(scene, 1f);
            uint[] looks = renderer.ReadVolumeLooks();
            long[] gray = new long[2];
            for (int group = 0; group < 2; group++)
            for (int cell = 0; cell < VolumePlanes.CellOf(1, (0, 0, 0)); cell++)
            for (int bin = 0; bin < VolumePlanes.BinsPerCell; bin++)
                gray[group] += looks[VolumePlanes.LookAt(group, cell, bin) + 3];

            // 32 × 32 columns of 1/16 m, each 256 area units of gray paint 64.
            gray[1].Should().Be(32L * 32 * 256 * 64, "the mover's whole look lies in the movers' group");
            gray[0].Should().Be(0, "nothing at rest lies in the finest grid");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// After the capture, a bin without area holds no look, and many bins hold one. After the reduce pass, every bin's
    /// look is zero, in a frame that stops after the reduce pass and in a whole frame, so the next frame's capture starts
    /// from zero looks.
    /// </summary>
    [Fact]
    public void TheCaptureAddsALookOnlyWithAreaAndTheReduceLeavesEveryBinsLookZero()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            RenderSnapshot scene = Gpu.DarkSnapshot();
            AddMixedScene(renderer, scene);
            renderer.KeepVolumeCapture = true;
            renderer.Render(scene, 1f);
            renderer.AssertVolumeLookInvariant();
            int captured = renderer.ReadVolumeLooks().Count(w => w != 0);
            renderer.KeepVolumeCapture = false;
            renderer.KeepVolumeBins = true;
            renderer.Render(scene, 1f);
            int afterReduce = renderer.ReadVolumeLooks().Count(w => w != 0);
            renderer.KeepVolumeBins = false;
            renderer.Render(scene, 1f);
            int afterFrame = renderer.ReadVolumeLooks().Count(w => w != 0);

            captured.Should().BeGreaterThan(1000, "the capture adds the scene's looks to its bins");
            afterReduce.Should().Be(0, "the reduce pass zeroes every look that a bin with area holds");
            afterFrame.Should().Be(0, "a whole frame runs the reduce pass too");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A frame that stops after the capture leaves the bins' looks for the next frame, so that frame starts from a clear
    /// of the looks: its planes and planes' looks equal those of a fresh renderer's first frame.
    /// </summary>
    [Fact]
    public void AFrameAfterOneThatStopsAtTheCaptureHasTheLooksOfAFreshRenderer()
    {
        VulkanRenderer stopped = Gpu.VolumeRenderer();
        VulkanRenderer fresh = Gpu.VolumeRenderer();
        try
        {
            RenderSnapshot scene = Gpu.DarkSnapshot();
            AddMixedScene(stopped, scene);
            RenderSnapshot same = Gpu.DarkSnapshot();
            AddMixedScene(fresh, same);
            stopped.KeepVolumeCapture = true;
            stopped.Render(scene, 1f);
            stopped.KeepVolumeCapture = false;
            stopped.KeepVolumeBins = true;
            stopped.Render(scene, 1f);
            fresh.KeepVolumeBins = true;
            fresh.Render(same, 1f);

            uint[] planes = fresh.ReadVolumePlanes();
            stopped.ReadVolumePlanes().Should().Equal(planes, "both frames capture the same scene");
            uint[] looks = KeptPlaneLooks(planes, fresh.ReadVolumePlaneLooks());
            looks.Count(w => w != 0).Should().BeGreaterThan(1000, "the planes carry the scene's looks");
            KeptPlaneLooks(planes, stopped.ReadVolumePlaneLooks())
                .Should()
                .Equal(looks, "the frame after the stop starts from zero looks");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(stopped);
            Gpu.DisposeAndAssertClean(fresh);
        }
    }

    /// <summary>
    /// A white floor at rest and a glowing red mover lie side by side in one third of one cell of the finest grid, both
    /// facing up. The cell keeps one plane that faces up, and its look holds the floor's paint in the group at rest and
    /// the mover's paint and glow in the movers' group, each the quad's area times its paint and glow.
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
            uint[] looks = renderer.ReadVolumePlaneLooks();
            (int Slot, VolumePlanes.Plane Plane)[] up =
            [
                .. VolumePlanes.SlotsOf(renderer.ReadVolumePlanes(), cell).Where(s => s.Plane.Facing == 2),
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
            int restAt = VolumePlanes.PlaneLookAt(0, cell, up[0].Slot);
            int moversAt = VolumePlanes.PlaneLookAt(1, cell, up[0].Slot);
            looks.AsSpan(restAt, 4).ToArray().Should().Equal(floorPaint, "the group at rest holds the floor's paint");
            looks.AsSpan(moversAt, 4).ToArray().Should().Equal(moverPaint, "the movers' group holds the mover's paint");
            looks.AsSpan(restAt + 4, 3).ToArray().Should().Equal([0u, 0u, 0u], "the floor does not glow");
            looks.AsSpan(moversAt + 4, 3).ToArray().Should().Equal([area * 3 / 4, 0u, 0u], "the mover glows red");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Each kept plane's look is its bin's look after the restriction: on the finest level the captured look, and on the
    /// two coarser levels the captured look plus a quarter of the look of every child bin whose shape the restriction
    /// adds to it, within one step of each word's rounding.
    /// </summary>
    [Fact]
    public void APlaneCarriesItsBinsLookWithTheLooksOfTheChildBinsWhoseShapeItTakes()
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
            uint[] expected = VolumePlanes.RestrictedLooks(
                bins: bins,
                captured: captured,
                grids: renderer.ReadVolumeGrids()
            );
            uint[] looks = renderer.ReadVolumePlaneLooks();

            int[] restricted = new int[3];
            var mismatches = new List<string>();
            for (int cell = 0; cell < 14024; cell++)
            {
                int[] kept = VolumePlanes.KeptBins(bins, cell);
                for (int slot = 0; slot < kept.Length; slot++)
                for (int g = 0; g < VolumePlanes.LookGroups; g++)
                for (int w = 0; w < VolumePlanes.LookWords; w++)
                {
                    uint want = expected[VolumePlanes.LookAt(g, cell, kept[slot]) + w];
                    uint got = looks[VolumePlanes.PlaneLookAt(g, cell, slot) + w];
                    if (want != captured[VolumePlanes.LookAt(g, cell, kept[slot]) + w])
                        restricted[VolumePlanes.LevelOfCell(cell)]++;
                    if (Math.Abs((long)got - want) > 1 && mismatches.Count < 8)
                        mismatches.Add($"cell {cell} slot {slot} group {g} word {w}: {got} against {want}");
                }
            }

            restricted[1].Should().BeGreaterThan(100, "the finest grid's looks reach many planes of the middle grid");
            restricted[2].Should().BeGreaterThan(100, "the middle grid's looks reach many planes of the outer grid");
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
    /// tile's shape: no plane slot takes the tile's bin, and the planes' looks together hold the six sides' paint and not the
    /// tile's.
    /// </summary>
    [Fact]
    public void TheLookOfABinThatTheReduceDropsGoesWithItsShapeAndNoPlaneCarriesIt()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            RenderSnapshot scene = Gpu.DarkSnapshot();
            AddBoxAndTile(renderer, scene);
            int cell = VolumePlanes.CellOf(0, (10, 6, 4));
            int tileBin = 2 * HeightBins;
            renderer.KeepVolumeCapture = true;
            renderer.Render(scene, 1f);
            uint[] captured = renderer.ReadVolumeLooks();
            renderer.KeepVolumeCapture = false;
            renderer.KeepVolumeBins = true;
            renderer.Render(scene, 1f);
            uint[] planes = renderer.ReadVolumePlanes();
            uint[] looks = renderer.ReadVolumePlaneLooks();
            int[] kept = VolumePlanes.KeptBins(renderer.ReadVolumeBins(), cell);
            long planesPaint = Enumerable
                .Range(0, kept.Length)
                .Sum(s => (long)looks[VolumePlanes.PlaneLookAt(0, cell, s) + 3]);
            long sidesPaint = kept.Sum(bin => (long)captured[VolumePlanes.LookAt(0, cell, bin) + 3]);

            VolumePlanes.DroppedBins(planes, cell).Should().BeTrue("the cell holds seven bins with area");
            VolumePlanes.PlanesOf(planes, cell).Should().HaveCount(kept.Length, "each kept bin has a plane slot");
            kept.Should().BeEquivalentTo([2, 3, 8, 9, 14, 15], "the box's six sides keep their bins");
            captured[VolumePlanes.LookAt(0, cell, tileBin) + 3]
                .Should()
                .BeGreaterThan(0, "the tile has paint in its bin");
            planesPaint.Should().Be(sidesPaint, "the planes carry the six sides' paint and not the tile's");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Adds a white quad of 2 m by 2 m that moves, facing up across the finest grid at a height of -0.45 m.
    /// </summary>
    private static void AddLargeMover(VulkanRenderer renderer, RenderSnapshot scene)
    {
        MeshId quad = renderer.CreateMesh(Primitives.Plane(0.5f));
        MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
        RenderInstance mover = Gpu.Instance(
            mesh: quad,
            material: white,
            position: new(0.03f, -0.45f, -0.93f),
            scale: new(2, 1, 2),
            chainDepth: TestChains.CamerasFrame,
            entity: 1
        );
        mover.PreviousPosition -= new Vector3(0.01f, 0, 0);
        scene.Instances.Add(mover);
    }

    // The planes' looks of the kept slots of every cell, in slot order, without the stale looks of the empty slots.
    private static uint[] KeptPlaneLooks(uint[] planes, uint[] looks)
    {
        var kept = new List<uint>();
        for (int cell = 0; cell < 14024; cell++)
            foreach ((int slot, _) in VolumePlanes.SlotsOf(planes, cell))
                kept.AddRange(
                    looks.AsSpan(VolumePlanes.PlaneLookAt(0, cell, slot), 2 * VolumePlanes.LookWords).ToArray()
                );
        return [.. kept];
    }

    /// <summary>
    /// Adds a white box at rest that fills the middle half of the cell from (0.5, -0.5, -1) to (0.75, -0.25, -0.75) m of
    /// the finest grid on every axis, and a white tile one column wide at the cell's low corner, a tenth of a cell above
    /// its floor.
    /// </summary>
    private static void AddBoxAndTile(VulkanRenderer renderer, RenderSnapshot scene)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MeshId quad = renderer.CreateMesh(Primitives.Plane(0.5f));
        MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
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
