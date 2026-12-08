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
/// that the tap check, the face visibility and the reader take through them.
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
    /// <paramref name="keepBins"/> is set, the bins (the volume then stops after its reduce pass).
    /// </summary>
    private static (uint[] Planes, uint[] Bins, Vector4[] Grids) Capture(
        IReadOnlyList<VolumePlanes.Placed> placed,
        bool keepBins = false
    )
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MaterialId matte = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            uint entity = 1;
            foreach (VolumePlanes.Placed p in placed)
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: renderer.CreateMesh(p.Mesh),
                        material: matte,
                        position: p.Position,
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
    public void TheCaptureAndTheRestrictionWriteEveryBinsSumsAndMaskAsTheReferenceOnEveryLevel(bool mirrored) =>
        _ = BinsMatchTheReference(
            SphereAndSlab(mirrored),
            $"small and large triangles, mirrored={mirrored}",
            "both meshes reach every level"
        );

    // A dense sphere 16 m across, turned and stretched, passes 0.2 m from the camera and reaches past every grid. The
    // capture leaves out the clusters of its triangles that miss a level's grid (LightVolumePass.NextReachingRun), and
    // every level still holds the bins of the whole mesh.
    [Fact]
    public void ALargeMeshThatReachesPastTheGridsWritesTheReferencesBinsOnEveryLevel() =>
        _ = BinsMatchTheReference(
            [
                new(
                    Mesh: Primitives.Sphere(8f, segments: 256, rings: 128),
                    Position: new(5.3f, -1.1f, -6.2f),
                    Rotation: Quaternion.CreateFromYawPitchRoll(0.5f, 0.2f, 0.1f),
                    Scale: new(1f, 0.97f, 1.02f)
                ),
            ],
            "a large sphere past the grids",
            "the sphere's surface crosses every grid"
        );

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

        int[] triangles = BinsMatchTheReference(
            placed,
            "a sphere whose levels end inside a cluster",
            "both meshes reach every level"
        );

        lods.Should().HaveCountGreaterThan(1, "level 2 follows level 1 in the index buffer");
        triangles[1..].Should().OnlyContain(n => n == lods[0].Indices.Length / 3, "the coarser grids read level 1");
        (lods[0].Indices.Length / 3 % MeshClusters.Triangles).Should().NotBe(0, "level 1 ends inside a cluster");
    }

    // Captures `placed` and asserts that every bin holds the reference's mask and, up to rounding, its sums, on every level.
    // Gives the triangles of the first mesh that the capture reads on each grid level.
    private static int[] BinsMatchTheReference(VolumePlanes.Placed[] placed, string label, string everyLevel)
    {
        (_, uint[] gpu, Vector4[] grids) = Capture(placed, keepBins: true);
        uint[] reference = VolumePlanes.Bins(placed, grids);
        // The capture and the reference read the same level of the first mesh, a dense sphere, on each grid level: a
        // coarser one on the coarser grids.
        MeshData firstMesh = placed[0].Mesh;
        int[] firstMeshTriangles =
        [
            .. grids.Select(
                (g, level) =>
                    VolumePlanes
                        .CapturedIndices(
                            mesh: firstMesh,
                            lods: StagedMesh.Of(firstMesh).Lods,
                            scale: placed[0].Scale,
                            gridLevel: level,
                            cellWidth: g.W
                        )
                        .Length / 3
            ),
        ];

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
                + $"first mesh's triangles read={string.Join('/', firstMeshTriangles)} of {firstMesh.Indices.Length / 3} {first}"
        );
        firstMeshTriangles[1..]
            .Should()
            .OnlyContain(n => n < firstMesh.Indices.Length / 3, "each coarser grid level reads a coarser level");
        usedBins.Should().OnlyContain(n => n > 200, everyLevel);
        maskMismatches
            .Should()
            .OnlyContain(n => n == 0, $"the capture sets exactly the reference's mask bits ({first})");
        sumMismatches
            .Should()
            .OnlyContain(n => n == 0, $"the capture adds the reference's sums up to rounding ({first})");
        return firstMeshTriangles;
    }

    [Fact]
    public void EachCellKeepsItsSixLargestBinsAsPlanesThroughTheirMeanPlace()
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
                    );
            if (!same && mismatches++ == 0)
                first = $"cell {cell}: gpu {string.Join("; ", mine)} reference {string.Join("; ", theirs)}";
        }

        VolumeTestReport.Write($"Planes, reduce: planes={planes}, mismatching cells={mismatches} {first}");
        planes.Should().BeGreaterThan(2000, "the sphere and the slab give many cells planes");
        mismatches.Should().Be(0, $"each cell keeps the reference's planes in the reference's order ({first})");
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
        uint[] fullPlanes = VolumePlanes.Reduce(VolumePlanes.Bins([sphere], grids, fullDetail: true));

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
}
