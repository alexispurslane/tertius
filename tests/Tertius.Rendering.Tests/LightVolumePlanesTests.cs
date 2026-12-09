using System.Collections.Immutable;
using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The light volume's planes (issue #146; volume.glsl, THE BINS and THE PLANES). The capture sums each cell's surface
/// samples into 18 fixed bins, six signed facings times three height thirds, and the reduce pass keeps the six largest
/// bins of each cell as planes with a 4 × 4 mask of where their surface exists. A plane has no thickness, so a segment is
/// blocked only where it crosses a plane inside its cell, grown by 1/8 cell (the seam margin), at a column of its mask.
/// These tests pin the bins and the planes against the C# copy (<see cref="VolumePlanes"/>) and the blocking of segments
/// that the tap check, the plane visibility and the reader take through them.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumePlanesTests
{
    private static readonly Quaternion FacingPlusZ = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2);

    // A dense sphere, whose triangles are smaller than a fine column, crosses from the fine grid into the middle grid,
    // and a large slab crosses all three grids. Both share one frame, so the capture holds many triangles of both sizes,
    // several meshes, and every level with the finer grid's region left to the restriction.
    private static VolumePlanes.Placed[] SphereAndSlab(bool mirrored) =>
        [
            new(
                Mesh: Primitives.Sphere(1f, segments: 192, rings: 96),
                Position: new(0.31f, -0.17f, -1.43f),
                Rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.37f),
                Scale: new(1.1f, mirrored ? -0.9f : 0.9f, 1.0f)
            ),
            new(
                Mesh: Primitives.Box(new(0.5f)),
                Position: new(0.41f, -1.33f, -2.07f),
                Rotation: Quaternion.CreateFromYawPitchRoll(0.4f, 0.3f, 0.11f),
                Scale: new(15f, 0.12f, 13f)
            ),
        ];

    /// <summary>
    /// Renders one frame of <paramref name="placed"/> in white, and gives the planes, the grids and, when
    /// <paramref name="keepBins"/> is set, the bins (the volume then stops after its reduce pass). The camera stands at
    /// <paramref name="camera"/> in the camera's home, and each mesh at its place from the camera.
    /// </summary>
    internal static (uint[] Planes, uint[] Bins, Vector4[] Grids) Capture(
        IReadOnlyList<VolumePlanes.Placed> placed,
        bool keepBins = false,
        Vector3 camera = default
    )
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MaterialId matte = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Camera.Position = camera;
            scene.Camera.PreviousPosition = camera;
            uint entity = 1;
            foreach (VolumePlanes.Placed p in placed)
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: renderer.CreateMesh(p.Mesh),
                        material: matte,
                        position: p.Position + camera,
                        scale: p.Scale,
                        chainDepth: TestChains.CamerasFrame,
                        rotation: p.Rotation,
                        entity: entity++
                    )
                );
            renderer.KeepVolumeBins = keepBins;
            renderer.Render(scene, 1f);
            return (renderer.ReadVolumePlanes(), keepBins ? renderer.ReadVolumeBins() : [], renderer.ReadVolumeGrids());
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheCaptureAndTheRestrictionWriteEveryBinsSumsAndMaskAsTheReferenceOnEveryLevel(bool mirrored)
    {
        VolumePlanes.Placed[] placed = SphereAndSlab(mirrored);
        (_, uint[] gpu, Vector4[] grids) = Capture(placed, keepBins: true);

        BinsMatchTheReference(
                gpu: gpu,
                grids: grids,
                placed: placed,
                label: $"small and large triangles, mirrored={mirrored}"
            )
            .Should()
            .OnlyContain(n => n > 200, "both meshes reach every level");
        TrianglesRead(placed[0], grids)[1..]
            .Should()
            .OnlyContain(n => n < placed[0].Mesh.Indices.Length / 3, "each coarser grid level reads a coarser level");
    }

    // A dense sphere 16 m across, turned and stretched, passes 0.2 m from the camera and reaches past every grid. The
    // capture leaves out the clusters of its triangles that miss a level's grid (LightVolumePass.NextReachingRun), and
    // every level still holds the bins of the whole mesh.
    [Fact]
    public void ALargeMeshThatReachesPastTheGridsWritesTheReferencesBinsOnEveryLevel()
    {
        VolumePlanes.Placed[] placed =
        [
            new(
                Mesh: Primitives.Sphere(8f, segments: 256, rings: 128),
                Position: new(5.3f, -1.1f, -6.2f),
                Rotation: Quaternion.CreateFromYawPitchRoll(0.5f, 0.2f, 0.1f),
                Scale: new(1f, 0.97f, 1.02f)
            ),
        ];
        (_, uint[] gpu, Vector4[] grids) = Capture(placed, keepBins: true);

        BinsMatchTheReference(gpu: gpu, grids: grids, placed: placed, label: "a large sphere past the grids")
            .Should()
            .OnlyContain(n => n > 200, "the sphere's surface crosses every grid");
        TrianglesRead(placed[0], grids)[1..]
            .Should()
            .OnlyContain(n => n < placed[0].Mesh.Indices.Length / 3, "each coarser grid level reads a coarser level");
    }

    // The capture splits a level into jobs at its clusters of 64 triangles (MeshClusters.Triangles). A sphere of 39,600
    // triangles has levels whose last cluster is partial. A job that ran past such a level's last triangle would also capture
    // the first triangles of the next level and add their area to the bins. The sphere's chain names every level but the
    // first too coarse for the grids, so the coarser grids read level 1, which level 2 follows. After the chain's last level
    // would come the next mesh's indices, and those name the sphere's pole, whose triangles have no area. The sphere is 6 m
    // across, so the coarser grids capture most of it themselves: in the finer grid's cells, they take its bins instead.
    [Fact]
    public void ALevelWhoseTrianglesEndInsideAClusterWritesOnlyItsOwnTrianglesBins()
    {
        MeshData built = Primitives.Sphere(1f, segments: 200, rings: 99);
        ImmutableArray<MeshLod> lods = StagedMesh.Of(built).Lods;
        MeshData sphere = built with { Lods = [lods[0], .. lods[1..].Select(lod => lod with { Error = 100f })] };
        VolumePlanes.Placed[] placed = SphereAndSlab(mirrored: false);
        placed[0] = placed[0] with { Mesh = sphere, Position = new(0.31f, -0.17f, -4.2f), Scale = new(3.1f, 2.9f, 3f) };
        (_, uint[] gpu, Vector4[] grids) = Capture(placed, keepBins: true);

        BinsMatchTheReference(
                gpu: gpu,
                grids: grids,
                placed: placed,
                label: "a sphere whose levels end inside a cluster"
            )
            .Should()
            .OnlyContain(n => n > 200, "both meshes reach every level");
        lods.Should().HaveCountGreaterThan(1, "level 2 follows level 1 in the index buffer");
        TrianglesRead(placed[0], grids)[1..]
            .Should()
            .OnlyContain(n => n == lods[0].Indices.Length / 3, "the coarser grids read level 1");
        (lods[0].Indices.Length / 3 % MeshClusters.Triangles).Should().NotBe(0, "level 1 ends inside a cluster");
    }

    // Captures `placed` with the camera at `camera` and asserts that every bin holds the reference's mask and, up to
    // rounding, its sums, on every level. Gives the bins of each level that the reference fills.
    private static int[] BinsMatchTheReference(VolumePlanes.Placed[] placed, string label, Vector3 camera = default)
    {
        (_, uint[] gpu, Vector4[] grids) = Capture(placed, keepBins: true, camera: camera);
        return BinsMatchTheReference(gpu: gpu, grids: grids, placed: placed, label: label, camera: camera);
    }

    // The triangles of `placed`'s mesh that the capture and the reference read on each grid level of `grids`: a coarser
    // level of detail on the coarser grids when the mesh has one that fits (VolumePlanes.CapturedIndices).
    private static int[] TrianglesRead(VolumePlanes.Placed placed, Vector4[] grids) =>
        [
            .. grids.Select(
                (g, level) =>
                    VolumePlanes
                        .CapturedIndices(
                            mesh: placed.Mesh,
                            lods: StagedMesh.Of(placed.Mesh).Lods,
                            scale: placed.Scale,
                            gridLevel: level,
                            cellWidth: g.W
                        )
                        .Length / 3
            ),
        ];

    // Asserts that every bin of `gpu` holds the reference's mask and, up to rounding, its sums, on every level, for `placed`
    // and `grids` from the camera at `camera` in the camera's home. Gives the bins of each level that the reference fills.
    private static int[] BinsMatchTheReference(
        uint[] gpu,
        Vector4[] grids,
        VolumePlanes.Placed[] placed,
        string label,
        Vector3 camera = default
    )
    {
        uint[] reference = VolumePlanes.Bins(
            VolumePlanes.FromAnchor(placed, camera),
            VolumePlanes.GridsFromAnchor(grids, camera)
        );

        int[] usedBins = new int[3];
        int[] maskMismatches = new int[3];
        int[] sumMismatches = new int[3];
        string first = "";
        for (int bin = 0; bin < 14024 * VolumePlanes.BinsPerCell; bin++)
        {
            int at = bin * VolumePlanes.BinWords;
            int level = VolumePlanes.LevelOfCell(bin / VolumePlanes.BinsPerCell);
            float area = reference[at];
            if (area > 0)
                usedBins[level]++;
            bool sumsDiffer =
                MathF.Abs((float)gpu[at] - area) > 1 + 1e-3f * area
                || Enumerable
                    .Range(1, 3)
                    .Any(k => MathF.Abs((int)gpu[at + k] - (int)reference[at + k]) > 8 + 0.52f * area)
                || Enumerable
                    .Range(4, 3)
                    .Any(k => MathF.Abs((int)gpu[at + k] - (int)reference[at + k]) > 2 + 0.5f * area);
            if (sumsDiffer)
                sumMismatches[level]++;
            if (gpu[at + 7] != reference[at + 7])
                maskMismatches[level]++;
            if ((sumsDiffer || gpu[at + 7] != reference[at + 7]) && first.Length == 0)
                first =
                    $"bin {bin % VolumePlanes.BinsPerCell} of cell {bin / VolumePlanes.BinsPerCell}: gpu "
                    + string.Join(' ', gpu[at..(at + 8)].Select(w => (int)w))
                    + ", reference "
                    + string.Join(' ', reference[at..(at + 8)].Select(w => (int)w));
        }

        VolumeTestReport.Write(
            $"Planes, bins of {label}: used={string.Join('/', usedBins)}, "
                + $"mask mismatches={string.Join('/', maskMismatches)}, sum mismatches={string.Join('/', sumMismatches)}, "
                + $"first mesh's triangles read={string.Join('/', TrianglesRead(placed[0], grids))} of {placed[0].Mesh.Indices.Length / 3} {first}"
        );
        maskMismatches
            .Should()
            .OnlyContain(n => n == 0, $"the capture sets exactly the reference's mask bits ({first})");
        sumMismatches
            .Should()
            .OnlyContain(n => n == 0, $"the capture adds the reference's sums up to rounding ({first})");
        return usedBins;
    }

    [Fact]
    public void EachCellKeepsItsSixLargestBinsAsPlanesThroughTheirMeanPlaceWithTheirBend()
    {
        (uint[] gpu, uint[] bins, _) = Capture(SphereAndSlab(mirrored: false), keepBins: true);
        uint[] reference = VolumePlanes.Reduce(bins);

        int planes = 0;
        int mismatches = 0;
        string first = "";
        for (int cell = 0; cell < 14024; cell++)
        {
            VolumePlanes.Plane[] mine = VolumePlanes.PlanesOf(gpu, cell);
            VolumePlanes.Plane[] theirs = VolumePlanes.PlanesOf(reference, cell);
            planes += theirs.Length;
            bool same =
                mine.Length == theirs.Length
                && mine.Zip(theirs)
                    .All(pair =>
                        pair.First.Facing == pair.Second.Facing
                        && pair.First.Mask == pair.Second.Mask
                        && Vector3.Dot(pair.First.Normal, pair.Second.Normal) > 0.99999f
                        && MathF.Abs(pair.First.Offset - pair.Second.Offset) < 2e-4f
                        && MathF.Abs(pair.First.Flatness - pair.Second.Flatness) <= 1.01f / VolumePlanes.BendSteps
                    );
            if (!same && mismatches++ == 0)
                first = $"cell {cell}: gpu {string.Join("; ", mine)} reference {string.Join("; ", theirs)}";
        }

        VolumeTestReport.Write($"Planes, reduce: planes={planes}, mismatching cells={mismatches} {first}");
        planes.Should().BeGreaterThan(2000, "the sphere and the slab give many cells planes");
        mismatches
            .Should()
            .Be(0, $"each cell keeps the reference's planes and bends in the reference's order ({first})");
    }

    // The closed box of LightVolumeDroppedPlanesTests at cells of 0.5 m: walls 0.08 m thick and a floor 0.25 m under it.
    // A corner cell on the floor holds both faces of three walls and of the floor, 8 bins.
    private static VolumePlanes.Placed[] ThinWalledBoxOnAFloor()
    {
        const float cell = 0.5f;
        Vector3 lo = new Vector3(-1.3f, -1.3f, -6.4f) * cell,
            hi = new Vector3(1.86f, 1.86f, -4.14f) * cell,
            inner = new(0.16f * cell);
        static VolumePlanes.Placed Slab(Vector3 min, Vector3 max) =>
            new(
                Mesh: Primitives.Box(new(0.5f)),
                Position: (min + max) / 2,
                Rotation: Quaternion.Identity,
                Scale: max - min
            );
        return
        [
            Slab(lo, hi with { X = lo.X + inner.X }),
            Slab(lo with { X = hi.X - inner.X }, hi),
            Slab(lo, hi with { Y = lo.Y + inner.Y }),
            Slab(lo with { Y = hi.Y - inner.Y }, hi),
            Slab(lo, hi with { Z = lo.Z + inner.Z }),
            Slab(lo with { Z = hi.Z - inner.Z }, hi),
            Slab(new(-40 * cell, lo.Y - 0.6f * cell, -40 * cell), new(40 * cell, lo.Y - 0.5f * cell, 40 * cell)),
        ];
    }

    // A coarse line meets a finer grid's planes only in the cells that dropped bins (#158, THE LINES' OCCLUDERS), so the
    // reduce pass must flag exactly those cells: a cell that it misses keeps a wall's leak open.
    [Fact]
    public void ACellFlagsThatItDroppedBinsExactlyWhenItHasMoreBinsWithAreaThanItKeepsPlanes()
    {
        (uint[] gpu, uint[] bins, _) = Capture(ThinWalledBoxOnAFloor(), keepBins: true);

        int overfull = 0;
        int mismatches = 0;
        string first = "";
        for (int cell = 0; cell < 14024; cell++)
        {
            int withArea = Enumerable
                .Range(0, VolumePlanes.BinsPerCell)
                .Count(b => bins[(cell * VolumePlanes.BinsPerCell + b) * VolumePlanes.BinWords] != 0);
            bool dropped = withArea > VolumePlanes.PlanesPerCell;
            overfull += dropped ? 1 : 0;
            if (VolumePlanes.DroppedBins(gpu, cell) != dropped && mismatches++ == 0)
                first = $"cell {cell}: {withArea} bins with area, flag {VolumePlanes.DroppedBins(gpu, cell)}";
        }

        VolumeTestReport.Write(
            $"Planes, dropped bins: overfull cells={overfull}, mismatching cells={mismatches} {first}"
        );
        overfull.Should().BeGreaterThan(0, "the sphere gives some cells more bins than planes");
        mismatches.Should().Be(0, $"a cell flags dropped bins exactly when it had more bins than planes ({first})");
    }

    // A dense sphere 5 m wide crosses all three grids, and the capture reads a coarser level of it on the coarser grids
    // (LightVolumePass.CapturedLevelOf). So their planes differ from the planes of its full detail. A plane blocks a segment
    // only where it crosses a column of its mask inside its cell grown by the seam margin: its blocking points. Even the
    // full detail's planes have blocking points off the sphere, because a flat plane is fitted to a curved patch. The
    // level's surface lies within MeshLodsTests.ErrorFactor times the level's error of the full surface, since meshoptimizer
    // estimates the error, and the capture keeps that error within LodErrorShare of a column. Every sample of the level so
    // lies within ErrorFactor × LodErrorShare columns of the full surface, and so does a plane through their mean place. The
    // bound on each grid level is the full detail's farthest blocking point plus ErrorFactor × LodErrorShare columns, 1.25
    // columns. The bound follows the capture's limit, not the error of the level that it read, which can lie far below it.
    [Fact]
    public void ADenseMeshsPlanesFromItsLevelsStayWithinTheCapturesErrorLimitOfItsFullDetailsPlanes()
    {
        const float radius = 2.5f;
        var sphere = new VolumePlanes.Placed(
            Mesh: Primitives.Sphere(1f, segments: 192, rings: 96),
            Position: new(0.31f, -0.17f, -2.43f),
            Rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.37f),
            Scale: new(radius)
        );
        // A second mesh follows the sphere's levels in the index buffer, far outside the grids. It has as many vertices as
        // the sphere, and its triangles name vertices 97 apart, which on the sphere lie on opposite sides of a ring. So a
        // capture that read past a level would cut chords through the sphere's axis, far from its surface.
        var follower = new VolumePlanes.Placed(
            Mesh: Primitives.Sphere(1f, segments: 96, rings: 192),
            Position: new(1000, 0, 0),
            Rotation: Quaternion.Identity,
            Scale: Vector3.One
        );
        (uint[] planes, _, Vector4[] grids) = Capture([sphere, follower]);
        uint[] fullPlanes = VolumePlanes.Reduce(
            VolumePlanes.Bins([sphere], VolumePlanes.GridsFromAnchor(grids, default), fullDetail: true)
        );

        int[] differing = new int[3];
        float[] farthest = new float[3];
        float[] fullFarthest = new float[3];
        for (int cell = 0; cell < 14024; cell++)
        {
            int level = VolumePlanes.LevelOfCell(cell);
            VolumePlanes.Plane[] fromLevels = VolumePlanes.PlanesOf(planes, cell);
            VolumePlanes.Plane[] fromFull = VolumePlanes.PlanesOf(fullPlanes, cell);
            if (!fromLevels.SequenceEqual(fromFull))
                differing[level]++;
            farthest[level] = MathF.Max(
                farthest[level],
                FarthestBlockingPoint(
                    planes: fromLevels,
                    cell: cell,
                    grid: grids[level],
                    center: sphere.Position,
                    radius: radius
                )
            );
            fullFarthest[level] = MathF.Max(
                fullFarthest[level],
                FarthestBlockingPoint(
                    planes: fromFull,
                    cell: cell,
                    grid: grids[level],
                    center: sphere.Position,
                    radius: radius
                )
            );
        }

        VolumeTestReport.Write(
            "Planes of a dense sphere from its levels against full detail: differing cells="
                + $"{string.Join('/', differing)}, farthest blocking point from the surface in columns, from the levels="
                + $"{string.Join('/', farthest.Select(f => f.ToString("F3")))}, from full detail="
                + string.Join('/', fullFarthest.Select(f => f.ToString("F3")))
        );
        differing[1..]
            .Should()
            .OnlyContain(n => n > 0, "the capture reads a coarser level of the sphere on each coarser grid level");
        for (int level = 0; level < 3; level++)
            farthest[level]
                .Should()
                .BeLessThanOrEqualTo(
                    fullFarthest[level] + MeshLodsTests.ErrorFactor * LightVolumePass.LodErrorShare + 0.01f,
                    $"a plane of grid level {level} lies within the capture's error limit of the full detail's planes"
                );
    }

    // The finest grid reads the full mesh (LightVolumePass.CapturedLevelOf). The bins depend on the triangulation, not only
    // on the surface: a triangle's normal picks its facing bin, and its plane picks its height third. So a level within
    // its error can still change which 6 bins a cell keeps, and the reader then opens or closes whole corners. Near the
    // camera that showed as hard dark patches that moved on the cabin's seated person. So a mesh with levels gives the
    // finest grid the same planes, word for word, as the same mesh without levels, and only the coarser grids' planes
    // change.
    [Fact]
    public void TheFinestGridKeepsTheFullMeshsPlanesAndOnlyTheCoarserGridsReadItsLevels()
    {
        var sphere = new VolumePlanes.Placed(
            Mesh: Primitives.Sphere(1f, segments: 192, rings: 96),
            Position: new(0.31f, -0.17f, -2.43f),
            Rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.37f),
            Scale: new(2.5f)
        );
        (uint[] withLevels, _, _) = Capture([sphere]);
        (uint[] withoutLevels, _, _) = Capture([sphere with { Mesh = sphere.Mesh with { Lods = [] } }]);

        int[] differing = new int[3];
        const int planeWords = 2 * VolumePlanes.PlanesPerCell;
        for (int cell = 0; cell < 14024; cell++)
            if (
                !withLevels
                    .AsSpan(cell * planeWords, planeWords)
                    .SequenceEqual(withoutLevels.AsSpan(cell * planeWords, planeWords))
            )
                differing[VolumePlanes.LevelOfCell(cell)]++;

        VolumeTestReport.Write(
            $"Planes of a sphere with and without levels: differing cells={string.Join('/', differing)}"
        );
        differing[0].Should().Be(0, "the finest grid reads the full mesh");
        differing[1..].Should().OnlyContain(n => n > 0, "the coarser grids read the sphere's levels");
    }

    // Acceptance criterion 3 of #130, with the planes in place of the occupancy marks: a dense mesh's light volume with
    // levels differs from its full-detail one only near the full mesh's surface. The finest grid reads the full mesh, so
    // only the coarser grids can differ. A level's surface lies within MeshLodsTests.ErrorFactor times its error of the
    // full mesh's, both ways, and a sample lies 1 mm in front of its surface. So a cell whose planes differ lies within
    // ErrorFactor times the error of the level that its grid reads, plus 1 cm, of the sphere. A second mesh follows the
    // sphere's levels in the index buffer, far outside the grids. Each of its triangles names three vertices of one ring of
    // the sphere near its equator, a quarter and a half turn apart, so a capture that read past a level, or another mesh's indices with the
    // sphere's corners, would cut chords through the sphere, far from its surface.
    [Fact]
    public void ADenseMeshsLightVolumeWithLevelsDiffersFromItsFullDetailOnlyInCellsNearItsSurface()
    {
        const float radius = 2.5f;
        var sphere = new VolumePlanes.Placed(
            Mesh: Primitives.Sphere(1f, segments: 192, rings: 96),
            Position: new(0.31f, -0.17f, -2.43f),
            Rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.37f),
            Scale: new(radius)
        );
        const int ringVertices = 193;
        var follower = new VolumePlanes.Placed(
            Mesh: sphere.Mesh with
            {
                Indices =
                [
                    .. Enumerable
                        .Range(40, 17)
                        .SelectMany(ring =>
                            new[] { ring * ringVertices, ring * ringVertices + 96, ring * ringVertices + 48 }
                        )
                        .Select(index => (uint)index),
                ],
                Lods = [],
            },
            Position: new(1000, 0, 0),
            Rotation: Quaternion.Identity,
            Scale: Vector3.One
        );
        (uint[] withLevels, _, Vector4[] grids) = Capture([sphere, follower]);
        (uint[] withoutLevels, _, _) = Capture([sphere with { Mesh = sphere.Mesh with { Lods = [] } }, follower]);
        ImmutableArray<MeshLod> lods = StagedMesh.Of(sphere.Mesh).Lods;
        int[] read = TrianglesRead(sphere, grids);
        float[] allowed =
        [
            .. read.Select(triangles =>
                MeshLodsTests.ErrorFactor
                    * (lods.FirstOrDefault(lod => lod.Indices.Length / 3 == triangles)?.Error ?? 0)
                    * radius
                + 0.01f
            ),
        ];

        int[] differing = new int[3];
        float[] farthest = new float[3];
        const int planeWords = 2 * VolumePlanes.PlanesPerCell;
        for (int cell = 0; cell < 14024; cell++)
        {
            if (
                withLevels
                    .AsSpan(cell * planeWords, planeWords)
                    .SequenceEqual(withoutLevels.AsSpan(cell * planeWords, planeWords))
            )
                continue;
            int level = VolumePlanes.LevelOfCell(cell);
            int side = VolumePlanes.SideOf(level);
            int local = cell - VolumePlanes.FirstCellOf(level);
            Vector4 grid = grids[level];
            Vector3 center =
                new Vector3(grid.X, grid.Y, grid.Z)
                + (new Vector3(local % side, local / side % side, local / (side * side)) + new Vector3(0.5f)) * grid.W;
            // How far the cell's box can lie from the sphere's surface, at most: its center's distance less half its diagonal.
            float apart = MathF.Abs(Vector3.Distance(center, sphere.Position) - radius) - grid.W * MathF.Sqrt(3) / 2;
            differing[level]++;
            farthest[level] = MathF.Max(farthest[level], apart);
        }

        VolumeTestReport.Write(
            $"Planes of a dense sphere with and without levels: differing cells={string.Join('/', differing)}, "
                + $"farthest differing cell from the surface={string.Join('/', farthest.Select(f => f.ToString("F4")))} m, "
                + $"allowed={string.Join('/', allowed.Select(a => a.ToString("F4")))} m, triangles read={string.Join('/', read)}"
        );
        differing[1..].Should().OnlyContain(n => n > 0, "the coarser grids read the sphere's levels");
        for (int level = 0; level < 3; level++)
            farthest[level]
                .Should()
                .BeLessThanOrEqualTo(
                    allowed[level],
                    $"a cell of grid level {level} whose planes differ lies within its level's error of the surface"
                );
    }

    // How far the farthest blocking point of planes lies from the surface of a sphere, in columns of the grid level: a
    // blocking point is where a plane crosses the center line of one of its mask's columns, inside its cell grown by the
    // seam margin.
    private static float FarthestBlockingPoint(
        VolumePlanes.Plane[] planes,
        int cell,
        Vector4 grid,
        Vector3 center,
        float radius
    )
    {
        int level = VolumePlanes.LevelOfCell(cell);
        int side = VolumePlanes.SideOf(level);
        int local = cell - VolumePlanes.FirstCellOf(level);
        var cellCorner = new Vector3(local % side, local / side % side, local / (side * side));
        float column = grid.W / 4;
        float farthest = 0;
        foreach (VolumePlanes.Plane p in planes)
        {
            int axis = p.Facing / 2;
            int u = (axis + 1) % 3;
            int v = (axis + 2) % 3;
            float na = p.Normal[axis];
            for (int bit = 0; bit < 16; bit++)
            {
                if ((p.Mask >> bit & 1) == 0)
                    continue;
                // The plane is n · (x − 0.5) = offset in the cell's own coordinates.
                float cu = ((bit & 3) + 0.5f) / 4;
                float cv = ((bit >> 2) + 0.5f) / 4;
                float ca = 0.5f + (p.Offset - p.Normal[u] * (cu - 0.5f) - p.Normal[v] * (cv - 0.5f)) / na;
                if (ca is < -VolumePlanes.SeamMargin or > (1 + VolumePlanes.SeamMargin))
                    continue;
                Vector3 inCell = default;
                inCell[axis] = ca;
                inCell[u] = cu;
                inCell[v] = cv;
                Vector3 point = new Vector3(grid.X, grid.Y, grid.Z) + (cellCorner + inCell) * grid.W;
                farthest = MathF.Max(farthest, MathF.Abs(Vector3.Distance(point, center) - radius) / column);
            }
        }
        return farthest;
    }

    /// <summary>
    /// Every plane of a slab that crosses all three grids lies on one of the slab's two faces, in the cells that the
    /// capture fills and in the cells that the restriction fills from a finer grid. A cell that a face only grazes holds a
    /// few samples of weight 1, and a parent that takes a quarter of such a bin must keep its mean place on the face.
    /// </summary>
    [Theory]
    [InlineData(45f, 35.26f)]
    [InlineData(30f, 25f)]
    public void EveryPlaneOfAFlatSlabLiesOnOneOfItsFacesOnEveryLevel(float yawDegrees, float pitchDegrees)
    {
        const float Thickness = 0.1f;
        var center = new Vector3(0.1f, -0.2f, -2.3f);
        Quaternion turn =
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, yawDegrees * MathF.PI / 180)
            * Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitchDegrees * MathF.PI / 180);
        var wallNormal = Vector3.Transform(Vector3.UnitZ, turn);
        (uint[] planes, _, Vector4[] grids) = Capture([
            new(Mesh: Primitives.Box(new(0.5f)), Position: center, Rotation: turn, Scale: new(60, 60, Thickness)),
        ]);

        int[] counted = new int[3];
        float[] worst = new float[3];
        for (int cell = 0; cell < 14024; cell++)
        {
            int level = VolumePlanes.LevelOfCell(cell);
            Vector4 grid = grids[level];
            int side = VolumePlanes.SideOf(level);
            int local = cell - VolumePlanes.FirstCellOf(level);
            Vector3 cellCenter =
                new Vector3(grid.X, grid.Y, grid.Z)
                + (new Vector3(local % side, local / side % side, local / (side * side)) + new Vector3(0.5f)) * grid.W;
            foreach (VolumePlanes.Plane p in VolumePlanes.PlanesOf(planes, cell))
            {
                // The plane's point nearest the cell's center, in meters, and its distance from the nearer face.
                Vector3 onPlane = cellCenter + p.Offset * grid.W * p.Normal;
                float fromMiddle = MathF.Abs(Vector3.Dot(onPlane - center, wallNormal));
                float off = MathF.Abs(fromMiddle - Thickness / 2) / grid.W;
                counted[level]++;
                worst[level] = MathF.Max(worst[level], off);
            }
        }

        VolumeTestReport.Write(
            $"Planes of a flat slab, yaw={yawDegrees:F0} pitch={pitchDegrees:G4}: planes={string.Join('/', counted)}, "
                + $"farthest off a face={string.Join('/', worst.Select(w => w.ToString("G3")))} cells"
        );
        counted.Should().OnlyContain(n => n > 50, "the slab crosses every level");
        worst.Should().OnlyContain(w => w < 0.01f, "each plane is fitted to samples on a face, 1 mm in front of it");
    }

    /// <summary>
    /// A white box on <paramref name="level"/>: its middle, its size, its turn. The level's planes come back with the
    /// grid's corner and cell width.
    /// </summary>
    private static (uint[] Planes, Vector4 Grid) PlanesOfBoxes(
        int level,
        params (Vector3 Center, Vector3 Size, Quaternion Turn)[] boxes
    )
    {
        MeshData box = Primitives.Box(new(0.5f));
        (uint[] planes, _, Vector4[] grids) = Capture([
            .. boxes.Select(b => new VolumePlanes.Placed(
                Mesh: box,
                Position: b.Center,
                Rotation: b.Turn,
                Scale: b.Size
            )),
        ]);
        return (planes, grids[level]);
    }

    private static Vector3 ToCells(Vector3 world, Vector4 grid) =>
        (world - new Vector3(grid.X, grid.Y, grid.Z)) / grid.W;

    [Theory]
    [InlineData(0, 11)]
    [InlineData(0, 12)]
    [InlineData(0, 13)]
    [InlineData(1, 21)]
    [InlineData(1, 22)]
    [InlineData(2, 31)]
    [InlineData(2, 32)]
    public void AWallThinnerThanAColumnBlocksEveryStraightSegmentThroughIt(int level, int seed)
    {
        var random = new Random(seed);
        var turn = Quaternion.CreateFromYawPitchRoll(
            yaw: random.NextSingle() * MathF.Tau,
            pitch: random.NextSingle() * MathF.Tau,
            roll: random.NextSingle() * MathF.Tau
        );
        float scale = 1 << level;
        float halfSpan = 0.5f * scale;
        Vector3 center =
            new Vector3(
                0.6f * random.NextSingle() - 0.3f,
                0.6f * random.NextSingle() - 0.3f,
                -0.9f - 0.1f * random.NextSingle()
            ) * scale;
        float thickness = 0.3f * 0.0625f * scale;
        (uint[] planes, Vector4 grid) = PlanesOfBoxes(
            level,
            (center, new(2 * halfSpan, thickness, 2 * halfSpan), turn)
        );
        var normal = Vector3.Transform(Vector3.UnitY, turn);
        var u = Vector3.Transform(Vector3.UnitX, turn);
        var v = Vector3.Transform(Vector3.UnitZ, turn);

        int leaks = 0;
        string firstLeak = "";
        const int Segments = 4000;
        for (int i = 0; i < Segments; i++)
        {
            // A point on the wall at least 0.2 cells inside its edges, and a segment through it from 0.3 cells in front
            // to 0.3 cells behind, tilted up to 60 degrees from the normal: the length of the reader's and the taps'
            // segments.
            float reach = halfSpan - 0.2f * grid.W;
            Vector3 through =
                center + (2 * random.NextSingle() - 1) * reach * u + (2 * random.NextSingle() - 1) * reach * v;
            Vector3 tilt = (2 * random.NextSingle() - 1) * u + (2 * random.NextSingle() - 1) * v;
            var direction = Vector3.Normalize(normal + 1.7f * tilt * MathF.Min(1, 1 / tilt.Length()));
            float along = 0.3f * grid.W / MathF.Abs(Vector3.Dot(direction, normal));
            Vector3 a = ToCells(through - along * direction, grid);
            Vector3 b = ToCells(through + along * direction, grid);
            if (!VolumePlanes.Blocked(planes: planes, level: level, a: a, b: b) && leaks++ == 0)
                firstLeak = $"{a} to {b}";
        }

        VolumeTestReport.Write($"Planes, thin wall L{level} seed {seed}: leaks={leaks} of {Segments} {firstLeak}");
        leaks
            .Should()
            .Be(0, $"no straight segment crosses a thin wall's planes (level {level}, first leak {firstLeak})");
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    [InlineData(2, 3)]
    public void ASegmentInFrontOfAFloorPassesItsPlanesAndASegmentThroughItIsBlocked(int level, int seed)
    {
        var random = new Random(seed);
        var turn = Quaternion.CreateFromYawPitchRoll(
            yaw: random.NextSingle() * MathF.Tau,
            pitch: (random.NextSingle() - 0.5f) * 0.8f,
            roll: (random.NextSingle() - 0.5f) * 0.8f
        );
        float scale = 1 << level;
        const float HalfThickness = 0.15f;
        Vector3 center = new Vector3(random.NextSingle() * 0.2f - 0.1f, -0.6f, -0.3f) * scale;
        (uint[] planes, Vector4 grid) = PlanesOfBoxes(
            level,
            (center, new(2.4f * scale, 2 * HalfThickness * scale, 2.4f * scale), turn)
        );
        var normal = Vector3.Transform(Vector3.UnitY, turn);
        var u = Vector3.Transform(Vector3.UnitX, turn);
        var v = Vector3.Transform(Vector3.UnitZ, turn);
        Vector3 top = center + HalfThickness * scale * normal;

        int blockedInFront = 0;
        int openThrough = 0;
        const int Segments = 2000;
        for (int i = 0; i < Segments; i++)
        {
            float reach = 0.8f * scale;
            Vector3 on = top + (2 * random.NextSingle() - 1) * reach * u + (2 * random.NextSingle() - 1) * reach * v;
            Vector3 lateral = (2 * random.NextSingle() - 1) * u + (2 * random.NextSingle() - 1) * v;
            // In front: from 0.02 to 0.5 cells above the surface to a point a cell away along the surface and up to a
            // cell above it.
            Vector3 from = on + (0.02f + 0.48f * random.NextSingle()) * grid.W * normal;
            Vector3 to = on + grid.W * (lateral + (0.02f + random.NextSingle()) * normal);
            if (VolumePlanes.Blocked(planes: planes, level: level, a: ToCells(from, grid), b: ToCells(to, grid)))
                blockedInFront++;
            Vector3 down = on - (0.3f + 0.5f * random.NextSingle()) * grid.W * normal + 0.3f * grid.W * lateral;
            if (!VolumePlanes.Blocked(planes: planes, level: level, a: ToCells(from, grid), b: ToCells(down, grid)))
                openThrough++;
        }

        VolumeTestReport.Write(
            $"Planes, floor L{level} seed {seed}: blocked in front={blockedInFront}, open through={openThrough} of {Segments}"
        );
        blockedInFront.Should().Be(0, "a plane has no thickness, so the floor blocks nothing in front of its surface");
        openThrough.Should().Be(0, "every segment from in front of the floor to behind its top crosses its plane");
    }

    /// <summary>
    /// A panel folded 16° along a line on a cell face: each cell fits its piece alone, so the two pieces' planes do not
    /// meet at the shared face. The seam margin lets each piece block 1/8 cell past its cell's faces.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void AFoldedPanelAcrossACellFaceBlocksEverySegmentThroughItsFold(int level)
    {
        float scale = 1 << level;
        float cell = 0.25f * scale;
        // The fold runs along z at x 0, a lattice plane of every level, at the height y0 in the middle of a cell.
        float y0 = -2.5f * cell;
        const float Fold = 16 * MathF.PI / 180;
        float halfWidth = 4 * cell;
        float thickness = 0.02f * scale;
        float run = halfWidth / 2;
        (Vector3 Center, Vector3 Size, Quaternion Turn) Half(float sign) =>
            (
                new(sign * run * MathF.Cos(Fold), y0 + run * MathF.Sin(Fold), -4 * cell),
                new(halfWidth, thickness, 6 * cell),
                Quaternion.CreateFromAxisAngle(Vector3.UnitZ, sign * Fold)
            );
        (uint[] planes, Vector4 grid) = PlanesOfBoxes(level, Half(1), Half(-1));

        var random = new Random(146 + level);
        int leaks = 0;
        string firstLeak = "";
        const int Segments = 3000;
        for (int i = 0; i < Segments; i++)
        {
            // A point on the fold's crest within 0.15 cells of the fold line, and a segment through it from 0.3 cells
            // below to 0.3 cells above, tilted up to 45 degrees.
            float x = (2 * random.NextSingle() - 1) * 0.15f * cell;
            float z = -4 * cell + (2 * random.NextSingle() - 1) * 2 * cell;
            Vector3 through = new(x, y0 + MathF.Abs(x) * MathF.Tan(Fold), z);
            var direction = Vector3.Normalize(
                new Vector3(2 * random.NextSingle() - 1, 1.4f, 2 * random.NextSingle() - 1)
            );
            float along = 0.3f * cell / direction.Y;
            Vector3 a = ToCells(through - along * direction, grid);
            Vector3 b = ToCells(through + along * direction, grid);
            if (!VolumePlanes.Blocked(planes: planes, level: level, a: a, b: b) && leaks++ == 0)
                firstLeak = $"{a} to {b}";
        }

        VolumeTestReport.Write($"Planes, folded panel L{level}: leaks={leaks} of {Segments} {firstLeak}");
        leaks.Should().Be(0, $"the fold's pieces block across the cell face between them (first leak {firstLeak})");
    }

    /// <summary>
    /// A wall and a one-sided panel 36 cm in front of it, both facing +z, in one 1 m cell: one bin per facing would
    /// average them into a plane between them, which a segment from between them to beyond the panel does not cross.
    /// The three height bins keep a plane for each.
    /// </summary>
    [Fact]
    public void AWallAndAParallelPanelInOneMetreCellEachKeepTheirOwnPlane()
    {
        // The cell spans z -6 to -5 m: the wall's front lies at z -5.85 m and the panel at -5.49 m.
        VolumePlanes.Placed[] placed =
        [
            new(
                Mesh: Primitives.Box(new(0.5f)),
                Position: new(0.1f, 0.2f, -5.9f),
                Rotation: Quaternion.Identity,
                Scale: new(4, 4, 0.1f)
            ),
            new(
                Mesh: Primitives.Plane(0.5f),
                Position: new(0.1f, 0.2f, -5.49f),
                Rotation: FacingPlusZ,
                Scale: new(4, 1, 4)
            ),
        ];
        (uint[] planes, _, Vector4[] grids) = Capture(placed);
        Vector4 grid = grids[2];

        var random = new Random(36);
        int leaks = 0;
        const int Segments = 2000;
        for (int i = 0; i < Segments; i++)
        {
            // From a reader's start a quarter cell in front of the wall to a point 0.2 to 0.6 m beyond the panel.
            Vector3 from = new(random.NextSingle() - 0.4f, random.NextSingle() - 0.3f, -5.85f + 0.25f);
            Vector3 to =
                from
                + new Vector3(
                    random.NextSingle() - 0.5f,
                    random.NextSingle() - 0.5f,
                    0.56f + 0.4f * random.NextSingle()
                );
            if (!VolumePlanes.Blocked(planes: planes, level: 2, a: ToCells(from, grid), b: ToCells(to, grid)))
                leaks++;
        }

        VolumeTestReport.Write($"Planes, wall and parallel panel: leaks={leaks} of {Segments}");
        leaks.Should().Be(0, "the panel keeps its own plane between the wall's reader starts and the light beyond it");
    }

    // The light of the thin-panel scene: the star stands low on the -x side and a little behind the receiver, so its
    // light grazes past the receiver's face toward the camera and falls on one face of the turned panel only.
    private static readonly Vector3 TowardTheLowStar = Vector3.Normalize(new(-1, 0, -0.1f));

    /// <summary>
    /// The red minus the green at the middle of a white receiver 3 m ahead, with a red panel 2 mm thick between the
    /// camera and the receiver, turned <paramref name="turn"/> radians about y from facing the camera. The star
    /// (TowardTheLowStar) lights only the panel's face that the turn puts on the -x side, and no direct light falls on the
    /// receiver's face. The receiver is white and nothing else is red, so the red minus the green is the panel's wash.
    /// The panel and the receiver lie in the 0.5 m grid. The panel is 0.3 m wide, so that turned 45° it still covers
    /// a column center of the paint capture along z (0.42 of a cell against the columns' 0.25). At 0.15 m it fell
    /// between two centers, took no paint and sent no light.
    /// </summary>
    private static float ReceiverRedWash(float turn)
    {
        VulkanRenderer renderer = Gpu.CreateHeadless(
            new RendererOptions
            {
                Width = 64,
                Height = 64,
                WarmUpFrames = 0,
                Validation = true,
                Upscaling = new NoUpscaling(),
                Exposure = new FixedExposure(0),
                EnvironmentMap = new NoEnvironmentMap(),
                ScreenTrace = new NoScreenTrace(),
                LightVolume = true,
                Impostors = false,
            }
        );
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            RenderSnapshot scene = Gpu.Snapshot(TowardTheLowStar);
            scene.Ambient = default;
            scene.Lights.Clear();
            scene.Lights.Add(
                Gpu.StarLight(
                    direction: TowardTheLowStar,
                    irradiance: 20,
                    angularRadius: Gpu.StarAngularRadius,
                    color: Vector3.One,
                    chainDepth: TestChains.Root
                )
            );
            (Vector3 Center, Vector3 Size, Quaternion Turn, Vector4 Color)[] boxes =
            [
                (new(0, 0, -3), new(3, 3, 0.08f), Quaternion.Identity, Vector4.One),
                (
                    new(0.125f, -0.75f, -2.35f),
                    new(0.3f, 0.4f, 0.002f),
                    Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn),
                    new(x: 1, y: 0, z: 0, w: 1)
                ),
            ];
            uint entity = 1;
            foreach ((Vector3 center, Vector3 size, Quaternion boxTurn, Vector4 color) in boxes)
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: renderer.CreateMaterial(new(BaseColor: color, Roughness: 1)),
                        position: center,
                        scale: size,
                        chainDepth: TestChains.CamerasFrame,
                        rotation: boxTurn,
                        flags: RenderFlags.CastsShadow,
                        radius: 0.5f * size.Length(),
                        entity: entity++
                    )
                );
            scene.Time += 1.0 / 60;
            renderer.Render(scene, 1f);
            float[] hdr = renderer.ReadHdr();
            Vector2 pixel = Gpu.Project(point: new(0, 0, -2.96f), width: 64, height: 64);
            int i = 4 * ((int)pixel.Y * 64 + (int)pixel.X);
            return hdr[i] - hdr[i + 1];
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A panel thinner than a column keeps its bounce light on its lit side and passes none to its dark side. Turned so
    /// that its lit face looks toward the receiver, it washes the receiver red. Turned the other way, its lit face looks
    /// toward the camera and its dark face toward the receiver, and the receiver gets almost no red: only the panel's lit
    /// edge, 2 mm wide, still faces it (#144).
    /// </summary>
    [Fact]
    public void AThinPanelLitFromEitherSideWashesTheReceiverOnlyFromItsLitSide()
    {
        float litTowardTheReceiver = ReceiverRedWash(turn: MathF.PI / 4);
        float litTowardTheCamera = ReceiverRedWash(turn: -MathF.PI / 4);

        VolumeTestReport.Write(
            $"Planes, thin panel: lit toward the receiver={litTowardTheReceiver:G4}, toward the camera={litTowardTheCamera:G4}"
        );
        litTowardTheReceiver.Should().BeGreaterThan(1e-3f, "the panel's lit face toward the receiver washes it red");
        (litTowardTheCamera / litTowardTheReceiver)
            .Should()
            .BeLessThan(0.05f, "the light of the panel's face toward the camera does not pass through the panel");
    }

    /// <summary>
    /// The tap check takes the line between the two cell centers: a panel whose edge lies just beyond the line closes the
    /// tap, and a panel whose edge stops a column short of it leaves the tap open.
    /// </summary>
    [Theory]
    [InlineData(-0.0125f, 0.0)]
    [InlineData(0.07f, 1.0)]
    public void ATapIsClosedExactlyWhenTheLineBetweenItsCellCentersCrossesAPanel(float edgeAboveTheLine, double pass)
    {
        // In the 0.25 m grid: the tap from the cell at x 0 to 0.25 m to the cell at x -0.25 to 0 m, both at y -0.5 to
        // -0.25 m and z -1 to -0.75 m, so the line between their centers runs along x at y -0.375 m. A one-sided panel
        // at x 0.05 m faces -x and reaches up from its lower edge.
        const float LineY = -0.375f;
        float edge = LineY + edgeAboveTheLine;
        VolumePlanes.Placed[] placed =
        [
            new(
                Mesh: Primitives.Plane(0.5f),
                Position: new(0.05f, (edge + 1) / 2, -0.875f),
                Rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2),
                Scale: new(1 - edge, 1, 1.25f)
            ),
        ];
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MaterialId matte = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: renderer.CreateMesh(placed[0].Mesh),
                    material: matte,
                    position: placed[0].Position,
                    scale: placed[0].Scale,
                    chainDepth: TestChains.CamerasFrame,
                    rotation: placed[0].Rotation,
                    entity: 1
                )
            );
            renderer.Render(scene, 1f);
            Vector4 grid = renderer.ReadVolumeGrids()[0];
            uint[] taps = renderer.ReadVolumeTaps();
            Vector3 to = ToCells(new(-0.125f, LineY, -0.875f), grid);
            (int X, int Y, int Z) c = ((int)MathF.Floor(to.X), (int)MathF.Floor(to.Y), (int)MathF.Floor(to.Z));
            int cell = VolumePlanes.CellOf(0, c);
            // The tap from the cell at +x: the source cell is c - v, so v is (-1, 0, 0).
            int slot = VolumeSweepLayout.TapSlot((-1, 0, 0));
            double share = (taps[2 * (slot * 14024 + cell)] & 0xffff) / 65535.0;

            VolumeTestReport.Write(
                $"Planes, tap past a panel's edge {edgeAboveTheLine:F4} m above the line: pass={share:G4}"
            );
            share.Should().Be(pass, "the tap passes exactly when the line between the centers misses the panel");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The sliver rule (volume_capture.comp, SliverShare): a triangle whose width is under 1/10,000 of its longest edge
    /// adds nothing to the bins. Its normal is mostly the rounding of its corners, which differs from one machine to the
    /// next.
    /// </summary>
    [Fact]
    public void ASliverAddsNothingToTheBins()
    {
        (_, uint[] bins, _) = Capture([ThinTriangles(widthShare: 1e-5f)], keepBins: true);

        int words = bins.Count(w => w != 0);
        VolumeTestReport.Write($"Planes, bins of 48 slivers 1/100,000 as wide as long: words not 0={words}");
        words.Should().Be(0, "a triangle under 1/10,000 as wide as it is long adds no sample and no mask bit");
    }

    /// <summary>
    /// A triangle 1/2,000 as wide as its longest edge is thin, but it is no sliver (SliverShare): its samples reach the
    /// bins on every level, as the reference has them.
    /// </summary>
    [Fact]
    public void ATriangleOneTwoThousandthAsWideAsItIsLongReachesTheBins() =>
        BinsMatchTheReference([ThinTriangles(widthShare: 5e-4f)], "48 triangles 1/2,000 as wide as long")
            .Should()
            .OnlyContain(n => n > 50, "the thin triangles cross many cells of every level");

    // 48 triangles 1.5 m long in the 0.25 m grid, each with its longest edge along its own direction and its third
    // corner widthShare of that edge's length to one side of the edge's middle, from a fixed seed.
    private static VolumePlanes.Placed ThinTriangles(float widthShare)
    {
        const float Length = 1.5f;
        var random = new Random(146);
        var vertices = new List<Vertex>();
        var indices = new List<uint>();
        Vector3 Unit() =>
            Vector3.Normalize(
                new(random.NextSingle() * 2 - 1, random.NextSingle() * 2 - 1, random.NextSingle() * 2 - 1)
            );
        for (int i = 0; i < 48; i++)
        {
            Vector3 middle = new(
                random.NextSingle() * 2.4f - 1.2f,
                random.NextSingle() * 2.4f - 1.2f,
                random.NextSingle() * 2.4f - 1.2f
            );
            Vector3 along = Unit();
            var aside = Vector3.Normalize(Vector3.Cross(along, Unit()));
            foreach (
                Vector3 corner in new[]
                {
                    middle - along * Length / 2,
                    middle + along * Length / 2,
                    middle + aside * widthShare * Length,
                }
            )
            {
                indices.Add((uint)vertices.Count);
                vertices.Add(
                    new()
                    {
                        Position = corner,
                        Normal = aside,
                        Tangent = new(along, 1),
                    }
                );
            }
        }
        return new(
            Mesh: new([.. vertices], [.. indices]),
            Position: Vector3.Zero,
            Rotation: Quaternion.Identity,
            Scale: Vector3.One
        );
    }

    /// <summary>
    /// Ties go to the lower bin (volume_planes.comp). A cube half a cell wide in the middle of one cell of the 0.25 m grid
    /// has its faces on the lines between the columns. The faces whose two triangles split them alike give their bins the
    /// same area, and the cell keeps the planes of such bins in the order of the bins, on every machine.
    /// </summary>
    [Fact]
    public void BinsOfEqualAreaBecomePlanesInTheOrderOfTheBins()
    {
        // The cell from (0.25, 0.25, -0.5) m to (0.5, 0.5, -0.25) m.
        var middle = new Vector3(0.375f, 0.375f, -0.375f);
        (uint[] planes, uint[] bins, Vector4[] grids) = Capture(
            [
                new(
                    Mesh: Primitives.Box(new(0.0625f)),
                    Position: middle,
                    Rotation: Quaternion.Identity,
                    Scale: Vector3.One
                ),
            ],
            keepBins: true
        );
        int cell = CellAt(level: 0, middle, grids[0]);
        uint[] areas = AreasOf(bins, cell);
        int[] filled = [.. Enumerable.Range(0, VolumePlanes.BinsPerCell).Where(b => areas[b] > 0)];
        int[] facings = [.. VolumePlanes.PlanesOf(planes, cell).Select(p => p.Facing)];

        VolumeTestReport.Write(
            $"Planes, a cube in one cell: bins {string.Join(' ', filled.Select(b => $"{b}:{areas[b]}"))}, "
                + $"plane facings {string.Join(' ', facings)}"
        );
        filled.Should().HaveCount(6, "each face of the cube fills one bin of its facing");
        filled
            .GroupBy(b => areas[b])
            .Should()
            .Contain(tie => tie.Count() > 1, "faces that lie alike on the columns fill bins of the same area");
        facings
            .Should()
            .Equal(
                filled.OrderByDescending(b => areas[b]).ThenBy(b => b).Select(b => b / VolumePlanes.HeightBins),
                "of bins of equal area, the lower bin comes first"
            );
    }

    /// <summary>
    /// A cell keeps the planes of its six bins of largest area, the largest first (volume_planes.comp). Two boxes in one
    /// cell of the 1 m grid, outside the finer grids, fill twelve bins: the larger box's six faces in the low third of
    /// each facing, and the smaller box's in the high third. Each plane passes through the mean place of the bin of its
    /// rank, so the cell keeps the larger box's faces alone.
    /// </summary>
    [Fact]
    public void ACellWithMoreThanSixBinsKeepsThePlanesOfItsSixLargestLargestFirst()
    {
        // The cell from (0, 0, -7) m to (1, 1, -6) m: a box 0.24 m wide near its low corner and a box 0.2 m wide near
        // its high corner.
        MeshData box = Primitives.Box(new(0.5f));
        (uint[] planes, uint[] bins, Vector4[] grids) = Capture(
            [
                new(Mesh: box, Position: new(0.2f, 0.2f, -6.8f), Rotation: Quaternion.Identity, Scale: new(0.24f)),
                new(Mesh: box, Position: new(0.85f, 0.82f, -6.15f), Rotation: Quaternion.Identity, Scale: new(0.2f)),
            ],
            keepBins: true
        );
        int cell = CellAt(level: 2, new(0.5f, 0.5f, -6.5f), grids[2]);
        uint[] areas = AreasOf(bins, cell);
        int[] ranked =
        [
            .. Enumerable.Range(0, VolumePlanes.BinsPerCell).Where(b => areas[b] > 0).OrderByDescending(b => areas[b]),
        ];
        VolumePlanes.Plane[] kept = VolumePlanes.PlanesOf(planes, cell);

        VolumeTestReport.Write(
            $"Planes, a sphere in one cell: bins by area {string.Join(' ', ranked.Select(b => $"{b}:{areas[b]}"))}, "
                + $"plane facings {string.Join(' ', kept.Select(p => p.Facing))}"
        );
        ranked.Should().HaveCount(12, "each box fills one bin of each facing");
        areas[ranked[5]].Should().BeGreaterThan(areas[ranked[6]], "the test needs no tie at the sixth place");
        kept.Should().HaveCount(6);
        for (int rank = 0; rank < 6; rank++)
        {
            int at = (cell * VolumePlanes.BinsPerCell + ranked[rank]) * VolumePlanes.BinWords;
            var normal = Vector3.Normalize(new((int)bins[at + 1], (int)bins[at + 2], (int)bins[at + 3]));
            Vector3 place = new Vector3((int)bins[at + 4], (int)bins[at + 5], (int)bins[at + 6]) / (bins[at] * 256f);
            kept[rank]
                .Facing.Should()
                .Be(ranked[rank] / VolumePlanes.HeightBins, $"plane {rank} is bin {ranked[rank]}");
            kept[rank]
                .Offset.Should()
                .BeApproximately(
                    Vector3.Dot(normal, place - new Vector3(0.5f)),
                    2e-4f,
                    $"plane {rank} is bin {ranked[rank]}"
                );
        }
    }

    /// <summary>
    /// FineGuard (volume_capture.comp): a coarser grid leaves a triangle's bins to the restriction only when the triangle
    /// lies inside the finer grid by more than its samples' 1 mm in front of it. A wall 0.5 mm inside each x face of the
    /// 0.25 m grid, facing out of that grid, has its samples outside it, so the 0.5 m grid takes them itself.
    /// </summary>
    [Fact]
    public void AWallHalfAMillimetreInsideTheFineGridThatFacesOutKeepsItsBinsInTheCoarserGrid()
    {
        // The 0.25 m grid reaches from -2 m to 2 m on each axis. Each slab is 0.1 m thick, and its outer face lies
        // 0.5 mm inside the grid.
        MeshData box = Primitives.Box(new(0.5f));
        VolumePlanes.Placed[] placed =
        [
            new(Mesh: box, Position: new(1.9495f, -0.4f, -0.6f), Rotation: Quaternion.Identity, Scale: new(0.1f, 2, 2)),
            new(
                Mesh: box,
                Position: new(-1.9495f, -0.4f, -0.6f),
                Rotation: Quaternion.Identity,
                Scale: new(0.1f, 2, 2)
            ),
        ];
        (_, uint[] bins, Vector4[] grids) = Capture(placed, keepBins: true);
        grids[0]
            .Should()
            .Be(new Vector4(x: -2, y: -2, z: -2, w: 0.25f), "the walls lie 0.5 mm inside this grid's x faces");

        BinsMatchTheReference(
            gpu: bins,
            grids: grids,
            placed: placed,
            label: "two walls 0.5 mm inside the 0.25 m grid, facing out"
        );
        // The outer faces' samples, 1 mm in front of them, in the 0.5 m grid's cells just outside the 0.25 m grid.
        uint plusX = AreasOf(bins, CellAt(level: 1, new(2.0005f, -0.4f, -0.6f), grids[1]))
            .Take(3)
            .Aggregate((a, b) => a + b);
        uint minusX = AreasOf(bins, CellAt(level: 1, new(-2.0005f, -0.4f, -0.6f), grids[1]))
            .Skip(3)
            .Take(3)
            .Aggregate((a, b) => a + b);
        plusX.Should().BeGreaterThan(0, "the 0.5 m grid takes the +x face that the 0.25 m grid cannot hold");
        minusX.Should().BeGreaterThan(0, "the 0.5 m grid takes the -x face that the 0.25 m grid cannot hold");
    }

    /// <summary>
    /// A surface belongs to the cell that holds its samples, 1 mm in front of it (CaptureInset). A wall 0.5 mm outside
    /// each x face of the 0.25 m grid, facing into that grid, has its samples inside the grid, so the grid's border cells
    /// hold its bins, and the coarser grids take them by the restriction.
    /// </summary>
    [Fact]
    public void AWallHalfAMillimetreOutsideTheFineGridThatFacesIntoItKeepsItsBins()
    {
        // Each slab is 0.1 m thick, and its inner face lies 0.5 mm outside the 0.25 m grid, which reaches from -2 m to
        // 2 m on each axis.
        MeshData box = Primitives.Box(new(0.5f));
        VolumePlanes.Placed[] placed =
        [
            new(Mesh: box, Position: new(2.0505f, -0.4f, -0.6f), Rotation: Quaternion.Identity, Scale: new(0.1f, 2, 2)),
            new(
                Mesh: box,
                Position: new(-2.0505f, -0.4f, -0.6f),
                Rotation: Quaternion.Identity,
                Scale: new(0.1f, 2, 2)
            ),
        ];
        (_, uint[] bins, Vector4[] grids) = Capture(placed, keepBins: true);
        grids[0]
            .Should()
            .Be(new Vector4(x: -2, y: -2, z: -2, w: 0.25f), "the walls lie 0.5 mm outside this grid's x faces");

        uint minusX = AreasOf(bins, CellAt(level: 0, new(1.9995f, -0.4f, -0.6f), grids[0]))
            .Skip(3)
            .Take(3)
            .Aggregate((a, b) => a + b);
        uint plusX = AreasOf(bins, CellAt(level: 0, new(-1.9995f, -0.4f, -0.6f), grids[0]))
            .Take(3)
            .Aggregate((a, b) => a + b);
        VolumeTestReport.Write($"Planes, walls 0.5 mm outside the 0.25 m grid: border bins -x={minusX} +x={plusX}");
        BinsMatchTheReference(
            gpu: bins,
            grids: grids,
            placed: placed,
            label: "two walls 0.5 mm outside the 0.25 m grid, facing in"
        );
        minusX.Should().BeGreaterThan(0, "the -x face's samples lie in the grid's last cell along x");
        plusX.Should().BeGreaterThan(0, "the +x face's samples lie in the grid's first cell along x");
    }

    /// <summary>
    /// THE WORKGROUP'S BINS (volume_capture.comp): a workgroup sums its samples in 32 slots of shared memory, and a sample
    /// whose probes find every slot held by other bins adds to the volume at once. One cluster of 64 triangles, each in
    /// its own cell of the 0.25 m grid, fills more bins than the slots, and every bin still holds the reference's words.
    /// The first triangle lies in the grid's first cell, whose first bin starts at word 0 of the bins.
    /// </summary>
    [Fact]
    public void ACaptureWorkgroupWithMoreBinsThanSharedSlotsWritesTheReferencesBins()
    {
        // Triangle i faces +x in the low third of the cell (3 (i mod 4), 3 (i / 4 mod 4), 3 (i / 16)) of the grid, whose
        // low corner lies at -2 m on each axis.
        var vertices = new List<Vertex>();
        var indices = new List<uint>();
        for (int i = 0; i < MeshClusters.Triangles; i++)
        {
            Vector3 low = new Vector3(-2) + 0.25f * 3 * new Vector3(i % 4, i / 4 % 4, i / 16);
            foreach (
                Vector3 corner in new[]
                {
                    low + new Vector3(0.03f, 0.04f, 0.04f),
                    low + new Vector3(0.03f, 0.19f, 0.04f),
                    low + new Vector3(0.03f, 0.04f, 0.19f),
                }
            )
            {
                indices.Add((uint)vertices.Count);
                vertices.Add(
                    new()
                    {
                        Position = corner,
                        Normal = Vector3.UnitX,
                        Tangent = new(Vector3.UnitY, 1),
                    }
                );
            }
        }
        VolumePlanes.Placed[] placed =
        [
            new(
                Mesh: new([.. vertices], [.. indices]),
                Position: Vector3.Zero,
                Rotation: Quaternion.Identity,
                Scale: Vector3.One
            ),
        ];
        (_, uint[] bins, Vector4[] grids) = Capture(placed, keepBins: true);
        grids[0].Should().Be(new Vector4(x: -2, y: -2, z: -2, w: 0.25f), "the triangles lie in the cells of this grid");

        BinsMatchTheReference(
            gpu: bins,
            grids: grids,
            placed: placed,
            label: "64 triangles in 64 cells of one workgroup"
        )[0]
            .Should()
            .Be(64, "each triangle fills one bin of its own cell");
        bins[0].Should().BeGreaterThan(0, "the first cell's first bin holds the first triangle");
    }

    /// <summary>
    /// The bins are integer sums and masks, which do not depend on the order of the adds. So two runs of one frame write
    /// the same words, also where the workgroups sum in shared memory first and fall back to the volume (determinism on
    /// one machine).
    /// </summary>
    [Fact]
    public void TwoRunsOfOneFrameWriteTheSameBinsAndPlanes()
    {
        (uint[] planes, uint[] bins, _) = Capture(SphereAndSlab(mirrored: false), keepBins: true);
        (uint[] planesAgain, uint[] binsAgain, _) = Capture(SphereAndSlab(mirrored: false), keepBins: true);

        int binWords = Enumerable.Range(0, bins.Length).Count(i => bins[i] != binsAgain[i]);
        int planeWords = Enumerable.Range(0, planes.Length).Count(i => planes[i] != planesAgain[i]);
        VolumeTestReport.Write(
            $"Planes, two runs: bin words that differ={binWords}, plane words that differ={planeWords}"
        );
        bins.Count(w => w != 0).Should().BeGreaterThan(10_000, "the sphere and the slab fill many bins");
        binWords.Should().Be(0, "integer sums do not depend on the order of the adds");
        planeWords.Should().Be(0, "the same bins give the same planes");
    }

    /// <summary>
    /// The paint's edge rule (volume_capture.comp, insideEdge) decides the bins' main samples too (coversCenter). Two
    /// triangles of a floor share an edge along the columns through four column centers, and each center counts in one
    /// of the two triangles alone, as the reference has it.
    /// </summary>
    [Fact]
    public void AColumnCenterOnAnEdgeAlongTheColumnsThatTwoTrianglesShareCountsInOneOfThem()
    {
        // A floor facing +y at y -0.49 m, in the 0.25 m grid, whose columns along y are 1/16 m wide and start at -2 m.
        // In the columns' units, from (x, z) = (-1, -1) m: the triangles share the edge from (2.5, 0) to (2.5, 4), along
        // z, the first axis of the columns across y, which runs through the centers of four columns.
        const float Column = 0.0625f;
        static Vector3 At(float x, float z) => new(-1 + x * Column, -0.49f, -1 + z * Column);
        Vector3[] corners = [At(2.5f, 0), At(0, 2), At(2.5f, 4), At(2.5f, 0), At(2.5f, 4), At(5, 2)];
        uint[] indices = [0, 1, 2, 3, 4, 5];
        VolumePlanes.Placed[] placed =
        [
            new(
                Mesh: new(
                    [
                        .. corners.Select(c => new Vertex
                        {
                            Position = c,
                            Normal = Vector3.UnitY,
                            Tangent = new(Vector3.UnitX, 1),
                        }),
                    ],
                    indices
                ),
                Position: Vector3.Zero,
                Rotation: Quaternion.Identity,
                Scale: Vector3.One
            ),
        ];
        (_, uint[] bins, Vector4[] grids) = Capture(placed, keepBins: true);
        grids[0]
            .Should()
            .Be(new Vector4(x: -2, y: -2, z: -2, w: 0.25f), "the shared edge runs through column centers of this grid");

        BinsMatchTheReference(
            gpu: bins,
            grids: grids,
            placed: placed,
            label: "two triangles that share an edge through column centers"
        )[0]
            .Should()
            .BeGreaterThan(0);
    }

    /// <summary>
    /// The capture and the restriction write the reference's bins also where the finer grid lies half a cell of the
    /// coarser grid off the coarser grid's cells. The camera at 5/16 m on each axis puts the 0.25 m grid's corner 14
    /// columns of the 0.5 m grid in from that grid's corner, so a cell of the 0.5 m grid straddles the finer grid's face.
    /// </summary>
    [Fact]
    public void TheBinsMatchTheReferenceWhereACoarseCellStraddlesTheFinerGridsFace() =>
        BinsMatchTheReference(
                SphereAndSlab(mirrored: false),
                "small and large triangles, camera at 5/16 m",
                new(0.3125f)
            )
            .Should()
            .OnlyContain(n => n > 200, "both meshes reach every level");

    // The cell of `level` that holds the camera-relative place `at`.
    private static int CellAt(int level, Vector3 at, Vector4 grid)
    {
        Vector3 c = ToCells(at, grid);
        return VolumePlanes.CellOf(level, ((int)MathF.Floor(c.X), (int)MathF.Floor(c.Y), (int)MathF.Floor(c.Z)));
    }

    // The area words of the cell's bins.
    private static uint[] AreasOf(uint[] bins, int cell) =>
        [
            .. Enumerable
                .Range(0, VolumePlanes.BinsPerCell)
                .Select(b => bins[(cell * VolumePlanes.BinsPerCell + b) * VolumePlanes.BinWords]),
        ];

    /// <summary>
    /// A capture job ends at its mesh's last triangle, also inside the mesh's last cluster. The slab's box has 12
    /// triangles, so its one cluster has 52 places past its end, and the sphere's indices follow it in the index buffer.
    /// The bins hold the slab's triangles and the sphere's, and no triangle made of the sphere's indices on the slab's
    /// vertices.
    /// </summary>
    [Fact]
    public void AMeshThatEndsInsideItsLastClusterAddsNoTrianglePastItsEnd() =>
        BinsMatchTheReference([.. SphereAndSlab(mirrored: false).Reverse()], "the slab before the sphere")
            .Should()
            .OnlyContain(n => n > 200, "both meshes reach every level");

    /// <summary>
    /// The shader's walk (volume.glsl, planeSegmentBlocked) closes the seams between the planes of a curved surface. Each
    /// cell of the 0.25 m grid fits its own plane to its piece of a sphere 1.2 m across, so the planes of two neighbor
    /// cells do not meet at the face between them, and the seam margin lets each plane block 1/8 cell past its cell. A
    /// probe (volume_segment_probe.comp) walks 2,048 segments through the sphere's surface, each within about 27° of the
    /// surface's normal, and each is blocked, as the C# copy has it. Without the margin, the C# copy passed 268 of 20,000
    /// such segments.
    /// </summary>
    [Fact]
    public void TheShadersWalkBlocksEverySegmentThroughASphereAlsoAtTheSeamsBetweenItsCells()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer(screenTrace: true);
        try
        {
            var probe = ScreenTraceProbe.On(renderer, "volume_segment_probe.comp");
            MaterialId matte = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: renderer.CreateMesh(Primitives.Sphere(0.6f, segments: 96, rings: 48)),
                    material: matte,
                    position: new(0.07f, -0.11f, -1.3f),
                    scale: Vector3.One,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 1
                )
            );
            renderer.Render(scene, 1f);
            renderer
                .ReadVolumeGrids()[0]
                .Should()
                .Be(new Vector4(x: -2, y: -2, z: -2, w: 0.25f), "the probe takes this grid as given");
            float[] image = probe.Read();
            uint[] planes = renderer.ReadVolumePlanes();

            int segments = image.Length / 8;
            int leaks = 0;
            int disagreements = 0;
            float largestSoftGap = 0;
            float softLight = 0;
            int softLeaks = 0;
            string firstLeak = "";
            for (int i = 0; i < segments; i++)
            {
                var a = new Vector3(image[8 * i], image[8 * i + 1], image[8 * i + 2]);
                var b = new Vector3(image[8 * i + 4], image[8 * i + 5], image[8 * i + 6]);
                bool blocked = image[8 * i + 3] > 0.5f;
                if (!blocked && leaks++ == 0)
                    firstLeak = $"{a} to {b}";
                if (blocked != VolumePlanes.Blocked(planes: planes, level: 0, a: a, b: b))
                    disagreements++;
                float softGap = MathF.Abs(
                    image[8 * i + 7] - VolumePlanes.SegmentTransmission(planes: planes, level: 0, a: a, b: b)
                );
                largestSoftGap = MathF.Max(largestSoftGap, softGap);
                softLight = MathF.Max(softLight, image[8 * i + 7]);
                if (image[8 * i + 7] > 0.5f)
                    softLeaks++;
            }

            VolumeTestReport.Write(
                $"Planes, the shader's walk through a sphere: segments={segments}, leaks={leaks}, "
                    + $"disagreements with the C# copy={disagreements}, soft light={softLight}, soft leaks={softLeaks}, soft gap={largestSoftGap} {firstLeak}"
            );
            segments.Should().Be(2048);
            leaks
                .Should()
                .Be(0, $"the planes of neighbor cells block across the seam between them (first leak {firstLeak})");
            disagreements.Should().Be(0, "the shader's walk and the C# copy's agree");
            // A known limit of the read (volume.glsl, THE TWO MASKS): its walk takes the read mask, the center bits and the
            // touch bits away from them, and where the sphere's surface folds between two bins inside a cell, neither bin
            // covers the column centers along the fold. At every read cover edge from 1/4 to 1/2 the read lets some of the
            // 2,048 segments through, 26 at 15/32 (#156). Right: 0.
            softLeaks
                .Should()
                .BeLessThanOrEqualTo(30, "the read lets light through the folds of the closed sphere");
            largestSoftGap.Should().BeLessThan(1e-3f, "the shader's antialiased walk and the C# copy's agree");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The shader reads a plane's mask as the C# copy does (volume.glsl, THE MASK'S COVER): a probe
    /// (volume_cover_probe.comp) evaluates planeMaskCover, planeCoverPass and planeMaskHolds at random masks and places,
    /// from the seam margin on one side of the cell to the seam margin on the other, and each value matches
    /// <see cref="VolumePlanes.Cover"/>, <see cref="VolumePlanes.Transmission"/> and <see cref="VolumePlanes.Holds"/>.
    /// </summary>
    [Fact]
    public void TheShaderReadsAPlanesMaskAsTheCSharpCopyDoes()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer(screenTrace: true);
        try
        {
            var probe = ScreenTraceProbe.On(renderer, "volume_cover_probe.comp");
            renderer.Render(Gpu.DarkSnapshot(), 1f);
            float[] image = probe.Read();

            int samples = image.Length / 8;
            float largestCoverGap = 0;
            float largestPassGap = 0;
            int holdsDisagreements = 0;
            int partial = 0;
            for (int i = 0; i < samples; i++)
            {
                float u = image[8 * i];
                float v = image[8 * i + 1];
                uint mask = (uint)image[8 * i + 2];
                float cover = VolumePlanes.Cover(mask, u, v);
                float pass = VolumePlanes.Transmission(mask, u, v);
                largestCoverGap = MathF.Max(largestCoverGap, MathF.Abs(image[8 * i + 4] - cover));
                largestPassGap = MathF.Max(largestPassGap, MathF.Abs(image[8 * i + 5] - pass));
                if ((image[8 * i + 6] > 0.5f) != VolumePlanes.Holds(mask, u, v))
                    holdsDisagreements++;
                if (pass is > 0 and < 1)
                    partial++;
            }

            VolumeTestReport.Write(
                $"Planes, the shader's mask cover: samples={samples}, partial={partial}, cover gap={largestCoverGap}, "
                    + $"pass gap={largestPassGap}, bit disagreements={holdsDisagreements}"
            );
            samples.Should().Be(2048);
            partial.Should().BeGreaterThan(50, "the samples reach the band where a plane's edge is antialiased");
            largestCoverGap.Should().BeLessThan(1e-5f, "the shader's cover and the C# copy's agree");
            largestPassGap.Should().BeLessThan(1e-4f, "the shader's antialiased pass and the C# copy's agree");
            holdsDisagreements.Should().Be(0, "the binary walks' bit of the column agrees");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The shader's antialiased walk (volume.glsl, planeSegmentTransmission) gives a segment that crosses a plane's edge
    /// the same share as the C# copy. The segment probe (volume_segment_probe.comp) walks its 2,048 segments around a box
    /// 0.85 m wide in place of the sphere: the segments lie 0.6 m from its center, as far as the middles of its edges, so
    /// many cross the edges, where the masks are partly set and the share lies between 0 and 1.
    /// </summary>
    [Fact]
    public void TheShadersAntialiasedWalkGivesASegmentAcrossABoxsEdgeTheCSharpCopysShare()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer(screenTrace: true);
        try
        {
            var probe = ScreenTraceProbe.On(renderer, "volume_segment_probe.comp");
            MaterialId matte = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                    material: matte,
                    position: new(0.07f, -0.11f, -1.3f),
                    scale: new(0.85f),
                    chainDepth: TestChains.CamerasFrame,
                    entity: 1
                )
            );
            renderer.Render(scene, 1f);
            renderer.ReadVolumeGrids()[0].Should().Be(new Vector4(x: -2, y: -2, z: -2, w: 0.25f));
            float[] image = probe.Read();
            uint[] planes = renderer.ReadVolumePlanes();

            int segments = image.Length / 8;
            int partial = 0;
            float largestGap = 0;
            for (int i = 0; i < segments; i++)
            {
                var a = new Vector3(image[8 * i], image[8 * i + 1], image[8 * i + 2]);
                var b = new Vector3(image[8 * i + 4], image[8 * i + 5], image[8 * i + 6]);
                float share = VolumePlanes.SegmentTransmission(planes: planes, level: 0, a: a, b: b);
                if (share is > 0 and < 1)
                    partial++;
                largestGap = MathF.Max(largestGap, MathF.Abs(image[8 * i + 7] - share));
            }

            VolumeTestReport.Write(
                $"Planes, the shader's antialiased walk across a box's edges: segments={segments}, partial={partial}, "
                    + $"largest gap={largestGap}"
            );
            // A segment ends with a share between 0 and 1 where it crosses a plane's penumbra or starts in its slab: 189
            // of the 2,048 on aleph's RX 9060 XT.
            partial
                .Should()
                .BeGreaterThan(0, "the segments cross the box's edges, where a share lies between 0 and 1");
            largestGap.Should().BeLessThan(1e-3f, "the shader's antialiased walk and the C# copy's agree");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The shader's walk of a reader's line as a corner's bundle (volume.glsl, linePiecePass, THE BUNDLE) gives the line,
    /// and a piece of it that starts further on, the same share as the C# copy. The bundle probe
    /// (volume_bundle_probe.comp) walks 2,048 lines from 0.3 cells inside the box of
    /// <see cref="TheShadersAntialiasedWalkGivesASegmentAcrossABoxsEdgeTheCSharpCopysShare"/> to 2.3 cells outside it, as
    /// lines to the field point of a 1 m corner, 4 cells of the 0.25 m grid wide.
    /// </summary>
    [Fact]
    public void TheShadersWalkOfACornersBundleGivesALineAcrossABoxsEdgeTheCSharpCopysShare()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer(screenTrace: true);
        try
        {
            var probe = ScreenTraceProbe.On(renderer, "volume_bundle_probe.comp");
            MaterialId matte = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                    material: matte,
                    position: new(0.07f, -0.11f, -1.3f),
                    scale: new(0.85f),
                    chainDepth: TestChains.CamerasFrame,
                    entity: 1
                )
            );
            renderer.Render(scene, 1f);
            renderer.ReadVolumeGrids()[0].Should().Be(new Vector4(x: -2, y: -2, z: -2, w: 0.25f));
            float[] image = probe.Read();
            uint[] planes = renderer.ReadVolumePlanes();

            int lines = image.Length / 8;
            int partial = 0;
            float largestGap = 0;
            for (int i = 0; i < lines; i++)
            {
                var a = new Vector3(image[8 * i], image[8 * i + 1], image[8 * i + 2]);
                var b = new Vector3(image[8 * i + 4], image[8 * i + 5], image[8 * i + 6]);
                float line = VolumePlanes.BundleTransmission(
                    planes: planes,
                    level: 0,
                    a: a,
                    b: b,
                    bundle: new(Corner: 4, From: 0, Span: 1),
                    slab: VolumePlanes.Slab
                );
                float piece = VolumePlanes.BundleTransmission(
                    planes: planes,
                    level: 0,
                    a: Vector3.Lerp(a, b, 0.25f),
                    b: b,
                    bundle: new(Corner: 4, From: 0.25f, Span: 0.75f),
                    slab: 0
                );
                if (line is > 0 and < 1)
                    partial++;
                largestGap = MathF.Max(
                    largestGap,
                    MathF.Max(MathF.Abs(image[8 * i + 3] - line), MathF.Abs(image[8 * i + 7] - piece))
                );
            }

            VolumeTestReport.Write(
                $"Planes, the shader's walk of a corner's bundle across a box's edges: lines={lines}, partial={partial}, "
                    + $"largest gap={largestGap}"
            );
            partial
                .Should()
                .BeGreaterThan(0, "the lines cross the box's edges, where a share lies between 0 and 1");
            largestGap.Should().BeLessThan(1e-3f, "the shader's walk of a bundle and the C# copy's agree");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// THE TAPS (volume_source.comp) take the walk of the line between the two cells' centers, which also tests the cells
    /// beside an edge or a corner that the line crosses. A diagonal tap's line crosses such an edge or corner at its
    /// middle, where a plane of a cell beside it can block it within the seam margin. On the 0.25 m grid around a sphere
    /// 1.2 m across, each tap whose source cell lies in the grid passes whole exactly when the C# copy's walk of its line
    /// meets no plane, and else passes nothing.
    /// </summary>
    [Fact]
    public void EachTapInsideTheFineGridPassesExactlyWhenItsLineMeetsNoPlane()
    {
        (uint[] planes, uint[] taps, Vector3[] fieldPoints) = TapsAroundASphere();

        int closed = 0;
        int disagreements = 0;
        string first = "";
        foreach ((int cell, int slot, Vector3 from, Vector3 to) in TapsInsideTheFineGrid(fieldPoints))
        {
            bool blocked = VolumePlanes.Blocked(planes: planes, level: 0, a: from, b: to);
            uint pass = taps[2 * (slot * 14024 + cell)] & 0xffff;
            if (blocked)
                closed++;
            if (pass != (blocked ? 0u : 0xffffu) && disagreements++ == 0)
                first = $"cell {cell} slot {slot}: pass {pass}, the C# walk {(blocked ? "blocked" : "open")}";
        }

        VolumeTestReport.Write(
            $"Planes, the taps around a sphere: closed by the C# walk={closed}, disagreements={disagreements} {first}"
        );
        closed.Should().BeGreaterThan(1000, "the sphere crosses many taps' lines");
        disagreements.Should().Be(0, $"the tap passes exactly when its line meets no plane ({first})");
    }

    /// <summary>
    /// A tap takes a cover only from a plane in a cell beside its line's two ends (volume_source.comp): a plane in its own
    /// cell or in its source cell closes it without a cover. The line of a tap along an axis touches only those two cells,
    /// so on the 0.25 m grid around a sphere 1.2 m across, each such tap that a plane closes has no cover.
    /// </summary>
    [Fact]
    public void ATapAlongAnAxisThatAPlaneClosesTakesNoCover()
    {
        (_, uint[] taps, Vector3[] fieldPoints) = TapsAroundASphere();

        int closed = 0;
        int covered = 0;
        foreach ((int cell, int slot, _, _) in TapsInsideTheFineGrid(fieldPoints))
        {
            int steps = Math.Abs(slot % 3 - 1) + Math.Abs(slot / 3 % 3 - 1) + Math.Abs(slot / 9 - 1);
            int at = 2 * (slot * 14024 + cell);
            if (steps != 1 || (taps[at] & 0xffff) != 0)
                continue;
            closed++;
            if ((taps[at + 1] & 0xff) != 0xff || taps[at] >> 24 != 0)
                covered++;
        }

        VolumeTestReport.Write(
            $"Planes, the taps along an axis around a sphere: closed={closed}, with a cover={covered}"
        );
        closed.Should().BeGreaterThan(100, "the sphere crosses many taps' lines along the axes");
        covered.Should().Be(0, "a plane in the tap's own two cells gives no cover");
    }

    // Renders a sphere 1.2 m across in the 0.25 m grid, whose low corner lies at -2 m on each axis, and gives the planes,
    // the taps and the cells' field points.
    private static (uint[] Planes, uint[] Taps, Vector3[] FieldPoints) TapsAroundASphere()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MaterialId matte = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: renderer.CreateMesh(Primitives.Sphere(0.6f, segments: 96, rings: 48)),
                    material: matte,
                    position: new(0.07f, -0.11f, -1.3f),
                    scale: Vector3.One,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 1
                )
            );
            renderer.Render(scene, 1f);
            return (renderer.ReadVolumePlanes(), renderer.ReadVolumeTaps(), renderer.ReadVolumeFieldPoints());
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // Each tap of the 0.25 m grid but slot 13 whose source cell lies in the grid: the cell, the slot, and the line from
    // the cell's field point to the source cell's (volume.glsl, THE FIELD POINT), in the grid's cells.
    private static IEnumerable<(int Cell, int Slot, Vector3 From, Vector3 To)> TapsInsideTheFineGrid(
        Vector3[] fieldPoints
    )
    {
        const int Side = 16;
        for (int cell = 0; cell < Side * Side * Side; cell++)
        {
            var c = new Vector3(cell % Side, cell / Side % Side, cell / (Side * Side));
            for (int slot = 0; slot < 27; slot++)
            {
                Vector3 source = c - new Vector3(slot % 3 - 1, slot / 3 % 3 - 1, slot / 9 - 1);
                if (
                    slot != 13
                    && Vector3.Min(source, Vector3.Zero) == Vector3.Zero
                    && Vector3.Max(source, new(Side - 1)) == new Vector3(Side - 1)
                )
                {
                    int sourceCell = (int)source.X + Side * ((int)source.Y + Side * (int)source.Z);
                    yield return (
                        cell,
                        slot,
                        c + new Vector3(0.5f) + fieldPoints[cell],
                        source + new Vector3(0.5f) + fieldPoints[sourceCell]
                    );
                }
            }
        }
    }

    /// <summary>
    /// THE FACES' VISIBILITY (volume_vis.comp): the line from a face to a cell near it leaves out the planes of the face's
    /// own cell with the face's facing, which stand for the face's own surface. A one-sided floor tile in one cell of the
    /// 0.25 m grid, 0.52 of the cell up, sees the centers of the four cells beside it, which lie just below its plane.
    /// </summary>
    [Fact]
    public void AFloorTileSeesTheCentersOfTheCellsBesideItJustBelowItsOwnPlane()
    {
        // The cell from (0, -0.5, -1) m to (0.25, -0.25, -0.75) m, and a tile 0.24 m wide in its middle, facing +y.
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MaterialId matte = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: renderer.CreateMesh(Primitives.Plane(0.5f)),
                    material: matte,
                    position: new(0.125f, -0.5f + 0.52f * 0.25f, -0.875f),
                    scale: new(0.24f, 1, 0.24f),
                    chainDepth: TestChains.CamerasFrame,
                    entity: 1
                )
            );
            renderer.Render(scene, 1f);
            int cell = CellAt(level: 0, new(0.125f, -0.37f, -0.875f), renderer.ReadVolumeGrids()[0]);
            (Vector4[] areaNormals, _, int[] facings, uint[] visMasks) = renderer.ReadVolumePlaneVisibility();
            const int Up = 2;
            int slot = Enumerable.Range(0, 6).FirstOrDefault(s => facings[6 * cell + s] == Up);
            uint mask = visMasks[slot * 14024 + cell];
            (int X, int Y, int Z)[] beside = [(1, 0, 0), (-1, 0, 0), (0, 0, 1), (0, 0, -1)];
            int[] seen = [.. beside.Select(v => (int)(mask >> VolumeSweepLayout.TapSlot(v)) & 1)];

            VolumeTestReport.Write(
                $"Planes, a floor tile's sight of the cells beside it: area={areaNormals[6 * cell + slot].W}, "
                    + $"mask={mask:x7}, +x -x +z -z={string.Join(' ', seen)}"
            );
            facings[6 * cell + slot].Should().Be(Up, "the tile gives its cell a plane that faces +y");
            areaNormals[6 * cell + slot].W.Should().BeGreaterThan(0, "the tile's plane holds its area");
            seen.Should().OnlyContain(s => s == 1, "the tile's own plane does not hide the cells beside it");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
