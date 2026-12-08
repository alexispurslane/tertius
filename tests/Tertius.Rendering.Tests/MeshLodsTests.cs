using System.Collections.Immutable;
using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The LOD chain that the renderer builds for a mesh created without one, with meshoptimizer, by the settings of
/// https://github.com/alexispurslane/tertius/wiki/asset-pipeline, decision 15 and "LODs". No GPU needed.
/// </summary>
public sealed class MeshLodsTests
{
    // 96 segments and 48 rings: 9,024 triangles, smaller than any column of the capture on a unit sphere.
    private static readonly MeshData DenseSphere = Primitives.Sphere(1f, segments: 96, rings: 48);

    [Fact]
    public void EachLevelIndexesOnlyTheMeshsOwnVerticesInWholeTriangles()
    {
        ImmutableArray<MeshLod> lods = SphereChain();
        foreach (MeshLod lod in lods)
        {
            (lod.Indices.Length % 3).Should().Be(0);
            lod.Indices.Should().OnlyContain(index => index < DenseSphere.Vertices.Length);
        }
    }

    [Fact]
    public void EachLevelHasAtMostThreeQuartersOfTheTrianglesOfTheLevelBefore()
    {
        ImmutableArray<MeshLod> lods = SphereChain();

        int before = DenseSphere.Indices.Length;
        foreach (MeshLod lod in lods)
        {
            lod.Indices.Length.Should().BeLessThanOrEqualTo(before * 3 / 4, "a level removes at least a quarter");
            before = lod.Indices.Length;
        }
    }

    [Fact]
    public void EachLevelKeepsAboutHalfTheTrianglesOfTheLevelBefore()
    {
        ImmutableArray<MeshLod> lods = SphereChain();

        lods.Should().HaveCount(3, "a dense sphere reaches the chain's three levels within the error");
        int full = DenseSphere.Indices.Length / 3;
        for (int level = 0; level < lods.Length; level++)
            (lods[level].Indices.Length / 3)
                .Should()
                .BeInRange((int)(full * 0.4f * MathF.Pow(0.5f, level)), (int)(full * MathF.Pow(0.5f, level + 1)));
    }

    [Fact]
    public void EachLevelsErrorIsAtLeastTheErrorOfTheLevelBeforeAndWithinTheLimit()
    {
        ImmutableArray<MeshLod> lods = SphereChain();

        float before = 0;
        foreach (MeshLod lod in lods)
        {
            lod.Error.Should().BeGreaterThanOrEqualTo(before);
            // The sphere's bounding box is 2 m on its longest side, and the limit is 2% of it.
            lod.Error.Should().BeLessThanOrEqualTo(0.02f * 2f * 1.0001f);
            before = lod.Error;
        }
    }

    [Fact]
    public void ALevelsErrorIsInMetersOfMeshSpace()
    {
        ImmutableArray<MeshLod> unit = SphereChain();
        ImmutableArray<MeshLod> large = MeshLods.Build(Primitives.Sphere(10f, segments: 96, rings: 48));

        large.Select(lod => lod.Indices.Length).Should().Equal(unit.Select(lod => lod.Indices.Length));
        // The normals and UVs, which do not grow with the mesh, keep a small share of the error.
        for (int level = 0; level < unit.Length; level++)
            large[level].Error.Should().BeApproximately(unit[level].Error * 10f, unit[level].Error * 10f * 0.05f);
    }

    [Fact]
    public void ALevelsErrorBoundsHowFarItsSurfaceLiesFromTheFullMesh()
    {
        ImmutableArray<MeshLod> lods = SphereChain();

        Vector3[] positions = [.. DenseSphere.Vertices.Select(vertex => vertex.Position)];
        foreach (MeshLod lod in lods)
        {
            lod.Error.Should().BeGreaterThan(0);
            Deviation(full: DenseSphere.Indices, level: lod.Indices, positions: positions)
                .Should()
                .BeLessThanOrEqualTo(ErrorFactor * lod.Error + Tolerance, "the error measures the level's distance");
        }
    }

    // The error limit is 2% of the mesh's size. A sphere of 8 segments and 4 rings is so coarse that losing a quarter of
    // its triangles moves its surface farther than that, so its chain ends before the first level.
    [Fact]
    public void AMeshThatCannotLoseAQuarterOfItsTrianglesWithinTheErrorLimitGetsNoLevels() =>
        MeshLods.Build(Primitives.Sphere(1f, segments: 8, rings: 4)).Should().BeEmpty();

    // Decision 15 weighs the normal in a level's error, so a flat grid whose normals bend like a dome's keeps more of its
    // triangles than the same grid with flat normals, which loses its inner vertices at no error.
    [Fact]
    public void TheNormalsWeighInALevelsErrorSoAFlatMeshKeepsItsShading()
    {
        MeshData flat = Grid(16);
        MeshData domed = flat with
        {
            Vertices =
            [
                .. flat.Vertices.Select(v => v with { Normal = Vector3.Normalize(new(v.Position.X, 1, v.Position.Z)) }),
            ],
        };

        ImmutableArray<MeshLod> flatLods = MeshLods.Build(flat);
        ImmutableArray<MeshLod> domedLods = MeshLods.Build(domed);

        flatLods.Should().NotBeEmpty();
        (domedLods.IsEmpty ? flat.Indices.Length : domedLods[^1].Indices.Length)
            .Should()
            .BeGreaterThan(flatLods[^1].Indices.Length);
        domedLods.Should().OnlyContain(lod => lod.Error > 0, "a collapse that bends the shading has an error");
    }

    // Decision 15 keeps a level that removes at least a quarter of the triangles of the level before. A grid of 2 by 2
    // squares has one inner vertex, and removing it removes exactly 2 of the 8 triangles. Every other vertex is on the
    // locked border, so no level can remove more.
    [Fact]
    public void ALevelThatRemovesExactlyAQuarterOfTheTrianglesIsKept() =>
        MeshLods.Build(Grid(2)).Select(lod => lod.Indices.Length / 3).Should().Equal(6);

    // A card whose back triangles reuse the front's four vertices is closed, so no vertex is on a border, and each collapse
    // costs no error. meshoptimizer can then collapse the whole card, but a level with no triangle would hide the mesh from
    // every pass that reads it, and UploadQueue refuses such a level in a given chain.
    [Fact]
    public void EveryLevelHasATriangleEvenWhenTheSimplifierCanRemoveThemAll()
    {
        static Vertex Corner(float x, float z) =>
            new()
            {
                Position = new(x, 0, z),
                Normal = Vector3.UnitY,
                Tangent = new(x: 1, y: 0, z: 0, w: 1),
                TexCoord = new(x + 0.5f, z + 0.5f),
            };
        MeshData card = new(
            [Corner(-0.5f, -0.5f), Corner(0.5f, -0.5f), Corner(0.5f, 0.5f), Corner(-0.5f, 0.5f)],
            [0, 2, 1, 0, 3, 2, 0, 1, 2, 0, 2, 3]
        );

        MeshLods.Build(card).Should().OnlyContain(lod => lod.Indices.Length >= 3);
    }

    // Each level goes through meshopt_optimizeVertexCache (asset-pipeline, "LODs"), so the GPU's vertex cache serves a
    // level well even when the full mesh's triangles come in a random order.
    [Fact]
    public void EachLevelOrdersItsTrianglesForTheVertexCacheEvenWhenTheFullMeshDoesNot()
    {
        MeshData shuffled = DenseSphere with { Indices = ShuffledTriangles(DenseSphere.Indices, seed: 130) };
        ImmutableArray<MeshLod> lods = MeshLods.Build(shuffled);

        lods.Should().NotBeEmpty("a dense sphere loses many triangles at a small error");
        CacheMissesPerTriangle(shuffled.Indices).Should().BeGreaterThan(2f, "the shuffle leaves no order to reuse");
        foreach (MeshLod lod in lods)
            CacheMissesPerTriangle(lod.Indices).Should().BeLessThan(1f, "the level's triangles share vertices in turn");
    }

    [Fact]
    public void ABoxGetsNoLevelsBecauseEachFaceIsTwoTrianglesOfItsOwn() =>
        MeshLods.Build(Primitives.Box(Vector3.One)).Should().BeEmpty("each face of a box is two triangles of its own");

    [Fact]
    public void EveryLevelKeepsEachBorderVertexOfAnOpenMesh()
    {
        MeshData grid = Grid(16);
        ImmutableArray<MeshLod> lods = MeshLods.Build(grid);

        lods.Should().NotBeEmpty("a flat grid loses its inner vertices at no error");
        HashSet<uint> border = [.. Enumerable.Range(0, 17 * 17).Where(i => OnBorder(i, 17)).Select(i => (uint)i)];
        foreach (MeshLod lod in lods)
            lod.Indices.Should().Contain(border, "the chain locks the border, so pieces stay closed where they meet");
    }

    // A pose turns and moves each joint but never scales it (Pose), so a patch of the mesh that one joint alone carries
    // keeps its shape in every pose. The chain simplifies only such patches, so a level of a bent cylinder lies as near the
    // bent full mesh as its rest-pose error says. ALevelsErrorBoundsHowFarItsSurfaceLiesFromTheFullMesh sets
    // ErrorFactor.
    [Fact]
    public void ALevelOfASkinnedMeshKeepsItsErrorWhenTheMeshBends()
    {
        MeshData cylinder = Primitives.BendingCylinder(radius: 0.15f, length: 2, segments: 24, rings: 48);
        ImmutableArray<MeshLod> lods = MeshLods.Build(cylinder);
        Vector3[] bent = Bent(cylinder: cylinder, length: 2, angle: 0.6f);

        lods.Should().NotBeEmpty("the straight ends lose rings at no error");
        foreach (MeshLod lod in lods)
            Deviation(full: cylinder.Indices, level: lod.Indices, positions: bent)
                .Should()
                .BeLessThanOrEqualTo(
                    ErrorFactor * lod.Error + Tolerance,
                    "the level simplifies only what one joint carries"
                );
    }

    // A morph moves its vertices by deltas that no joint carries, so the chain keeps them and their neighbors, and a level
    // of a grid lies as near the grid with its bump at full weight as its error says.
    [Fact]
    public void ALevelOfAMorphedMeshKeepsItsErrorUnderTheMorph()
    {
        (MeshData grid, Vector3[] bump) = BumpedGrid();
        ImmutableArray<MeshLod> lods = MeshLods.Build(grid);
        Vector3[] raised = [.. grid.Vertices.Select((vertex, i) => vertex.Position + bump[i])];

        lods.Should().NotBeEmpty("the flat grid away from the bump loses its inner vertices at no error");
        foreach (MeshLod lod in lods)
            Deviation(full: grid.Indices, level: lod.Indices, positions: raised)
                .Should()
                .BeLessThanOrEqualTo(
                    ErrorFactor * lod.Error + Tolerance,
                    "the level keeps every vertex that the morph moves"
                );
    }

    // A vertex that one joint carries alone can hold that joint's weight in any of its four slots. The lock reads the
    // joint, not the slot, so the chain stays the same when each such vertex keeps its weight in the third or the fourth slot.
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void AVertexThatOneJointCarriesAloneIsNotLockedInWhicheverSlotItsWeightIs(int slot)
    {
        MeshData cylinder = Primitives.BendingCylinder(radius: 0.15f, length: 2, segments: 24, rings: 48);
        MeshSkin skin = cylinder.Rigging!.Skin!;
        VertexSkin[] moved = [.. skin.Vertices.Select(vertex => InSlot(vertex, slot))];
        moved.Should().Contain(vertex => vertex.Weights[slot] == 1, "the straight ends follow one joint alone");
        MeshData slotted = cylinder with { Rigging = cylinder.Rigging with { Skin = skin with { Vertices = moved } } };

        MeshLods
            .Build(slotted)
            .Select(lod => lod.Indices)
            .Should()
            .BeEquivalentTo(
                MeshLods.Build(cylinder).Select(lod => lod.Indices),
                options => options.WithStrictOrdering()
            );
    }

    // Moves the joint and weight of a vertex that one joint carries alone into slot `slot`, and leaves a shared vertex as it is.
    private static VertexSkin InSlot(VertexSkin vertex, int slot)
    {
        ushort[] joints = [vertex.Joint0, vertex.Joint1, vertex.Joint2, vertex.Joint3];
        int[] carriers = [.. Enumerable.Range(0, 4).Where(k => vertex.Weights[k] > 0)];
        if (carriers.Length != 1)
            return vertex;
        ushort joint = joints[carriers[0]];
        Vector4 weights = Vector4.Zero;
        weights[slot] = vertex.Weights[carriers[0]];
        return new(
            Joint0: slot == 0 ? joint : (ushort)0,
            Joint1: slot == 1 ? joint : (ushort)0,
            Joint2: slot == 2 ? joint : (ushort)0,
            Joint3: slot == 3 ? joint : (ushort)0,
            Weights: weights
        );
    }

    [Fact]
    public void TheChainOfAMeshIsTheSameEveryTime() =>
        MeshLods
            .Build(DenseSphere)
            .Select(lod => (lod.Error, lod.Indices.Length, Hash: lod.Indices.Aggregate(17L, (h, i) => h * 31 + i)))
            .Should()
            .Equal(
                MeshLods
                    .Build(DenseSphere)
                    .Select(lod =>
                        (lod.Error, lod.Indices.Length, Hash: lod.Indices.Aggregate(17L, (h, i) => h * 31 + i))
                    )
            );

    /// <summary>
    /// How many times its error a level's surface may lie from the full mesh's, in either direction (<see cref="Deviation"/>).
    /// meshoptimizer's error is an estimate, not a bound. The dense sphere's coarsest level lies 2.01 times its error from the
    /// full mesh, the most of any level that these tests build, and the points sampled on each triangle can miss a farther
    /// one. The light volume's bound on its planes uses the same factor (LightVolumePlanesTests).
    /// </summary>
    internal const float ErrorFactor = 2.5f;

    /// <summary>Meters of float rounding that a level's distance from its mesh may add to <see cref="ErrorFactor"/> times its error.</summary>
    private const float Tolerance = 1e-5f;

    /// <summary>
    /// The vertex positions of <paramref name="cylinder"/>, a <see cref="Primitives.BendingCylinder"/> of
    /// <paramref name="length"/> meters, with its joint Tip turned by <paramref name="angle"/> radians about +Z, skinned as
    /// the deform pass skins them: each vertex moves by its weight on Tip of the turn about Tip's joint, halfway up.
    /// </summary>
    private static Vector3[] Bent(MeshData cylinder, float length, float angle)
    {
        VertexSkin[] skin = cylinder.Rigging!.Skin!.Vertices;
        var joint = new Vector3(0, length / 2, 0);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angle);
        var positions = new Vector3[cylinder.Vertices.Length];
        for (int i = 0; i < positions.Length; i++)
        {
            Vector3 rest = cylinder.Vertices[i].Position;
            // BendSkin puts Base in the first slot and Tip in the second.
            positions[i] = Vector3.Lerp(rest, Vector3.Transform(rest - joint, turn) + joint, skin[i].Weights.Y);
        }

        return positions;
    }

    /// <summary>
    /// <see cref="Grid"/> of 16 cells with the morph Bump, which raises the vertices within 0.2 m of the middle into a cone
    /// 0.1 m high, and the morph's deltas.
    /// </summary>
    private static (MeshData Grid, Vector3[] Bump) BumpedGrid()
    {
        MeshData grid = Grid(16);
        Vector3[] bump =
        [
            .. grid.Vertices.Select(vertex => new Vector3(
                0,
                0.1f * MathF.Max(0, 1 - new Vector2(vertex.Position.X, vertex.Position.Z).Length() / 0.2f),
                0
            )),
        ];
        var rig = new Rig([], [new(Name: "Bump", Rest: 0)]);
        var target = new MorphTarget(Morph: 0, Positions: bump, Normals: [], Tangents: []);
        return (grid with { Rigging = new(rig, Skin: null, [target]) }, bump);
    }

    /// <summary>
    /// How far apart the surfaces of <paramref name="level"/> and <paramref name="full"/> lie, in meters, both over
    /// <paramref name="positions"/>: the larger of <see cref="FarthestSample"/> in each direction. A level that moves the
    /// surface shows in the first direction, and a level that drops a part of the surface, such as a fold or a bump, in the
    /// second.
    /// </summary>
    private static float Deviation(uint[] full, uint[] level, Vector3[] positions) =>
        MathF.Max(
            FarthestSample(from: level, to: full, positions: positions),
            FarthestSample(from: full, to: level, positions: positions)
        );

    /// <summary>
    /// The largest distance in meters from points on the triangles of <paramref name="from"/> to the nearest triangle of
    /// <paramref name="to"/>, both over <paramref name="positions"/>. The points of each triangle are its center, the
    /// middles of its edges, and the points halfway from its center to each corner.
    /// </summary>
    private static float FarthestSample(uint[] from, uint[] to, Vector3[] positions)
    {
        // Each triangle of `to` lies inside the sphere about its center through its farthest corner, so a triangle whose
        // sphere lies farther than the nearest point found so far cannot hold a nearer one.
        var bounds = new (Vector3 Center, float Radius)[to.Length / 3];
        for (int f = 0; f < to.Length; f += 3)
        {
            (Vector3 a, Vector3 b, Vector3 c) = (positions[to[f]], positions[to[f + 1]], positions[to[f + 2]]);
            Vector3 center = (a + b + c) / 3;
            bounds[f / 3] = (
                center,
                MathF.Max(
                    Vector3.Distance(center, a),
                    MathF.Max(Vector3.Distance(center, b), Vector3.Distance(center, c))
                )
            );
        }

        Vector3[] weights =
        [
            new(1 / 3f, 1 / 3f, 1 / 3f),
            new(0.5f, 0.5f, 0),
            new(0, 0.5f, 0.5f),
            new(0.5f, 0, 0.5f),
            new(2 / 3f, 1 / 6f, 1 / 6f),
            new(1 / 6f, 2 / 3f, 1 / 6f),
            new(1 / 6f, 1 / 6f, 2 / 3f),
        ];
        float farthest = 0;
        for (int t = 0; t < from.Length; t += 3)
        {
            (Vector3 a, Vector3 b, Vector3 c) = (positions[from[t]], positions[from[t + 1]], positions[from[t + 2]]);
            foreach (Vector3 w in weights)
            {
                Vector3 point = w.X * a + w.Y * b + w.Z * c;
                float nearest = float.MaxValue;
                for (int f = 0; f < to.Length; f += 3)
                    if (Vector3.Distance(point, bounds[f / 3].Center) - bounds[f / 3].Radius < nearest)
                        nearest = MathF.Min(
                            nearest,
                            Vector3.Distance(
                                point,
                                Closest(p: point, a: positions[to[f]], b: positions[to[f + 1]], c: positions[to[f + 2]])
                            )
                        );
                farthest = MathF.Max(farthest, nearest);
            }
        }

        return farthest;
    }

    /// <summary>The point of triangle abc nearest <paramref name="p"/> (Ericson, Real-Time Collision Detection, 5.1.5).</summary>
    private static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 ab = b - a,
            ac = c - a,
            ap = p - a;
        float d1 = Vector3.Dot(ab, ap),
            d2 = Vector3.Dot(ac, ap);
        if (d1 <= 0 && d2 <= 0)
            return a;
        Vector3 bp = p - b;
        float d3 = Vector3.Dot(ab, bp),
            d4 = Vector3.Dot(ac, bp);
        if (d3 >= 0 && d4 <= d3)
            return b;
        float vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0)
            return a + d1 / (d1 - d3) * ab;
        Vector3 cp = p - c;
        float d5 = Vector3.Dot(ab, cp),
            d6 = Vector3.Dot(ac, cp);
        if (d6 >= 0 && d5 <= d6)
            return c;
        float vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0)
            return a + d2 / (d2 - d6) * ac;
        float va = d3 * d6 - d5 * d4;
        if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0)
            return b + (d4 - d3) / (d4 - d3 + (d5 - d6)) * (c - b);
        float scale = 1 / (va + vb + vc);
        return a + ab * (vb * scale) + ac * (vc * scale);
    }

    /// <summary>The chain of <see cref="DenseSphere"/>, which must have levels for a test of them to test anything.</summary>
    private static ImmutableArray<MeshLod> SphereChain()
    {
        ImmutableArray<MeshLod> lods = MeshLods.Build(DenseSphere);
        lods.Should().NotBeEmpty("a dense sphere loses many triangles at a small error");
        return lods;
    }

    /// <summary>The triangles of <paramref name="indices"/> in an order that <paramref name="seed"/> picks at random.</summary>
    private static uint[] ShuffledTriangles(uint[] indices, int seed)
    {
        uint[][] triangles = [.. indices.Chunk(3)];
        new Random(seed).Shuffle(triangles);
        return [.. triangles.SelectMany(triangle => triangle)];
    }

    /// <summary>
    /// The vertices per triangle that a vertex cache of 16 entries, first in and first out, does not hold when
    /// <paramref name="indices"/> draw: at most 3, and below 1 when neighboring triangles come together.
    /// </summary>
    private static float CacheMissesPerTriangle(uint[] indices)
    {
        var cache = new Queue<uint>();
        int misses = 0;
        foreach (uint index in indices)
        {
            if (cache.Contains(index))
                continue;
            misses++;
            cache.Enqueue(index);
            if (cache.Count > 16)
                cache.Dequeue();
        }

        return misses / (indices.Length / 3f);
    }

    private static bool OnBorder(int vertex, int side) =>
        vertex % side == 0 || vertex % side == side - 1 || vertex / side == 0 || vertex / side == side - 1;

    /// <summary>A flat grid of <paramref name="cells"/> by <paramref name="cells"/> squares, 1 m on a side, facing +Y.</summary>
    private static MeshData Grid(int cells)
    {
        int side = cells + 1;
        var vertices = new Vertex[side * side];
        for (int z = 0; z < side; z++)
        for (int x = 0; x < side; x++)
            vertices[z * side + x] = new()
            {
                Position = new((float)x / cells - 0.5f, 0, (float)z / cells - 0.5f),
                Normal = Vector3.UnitY,
                Tangent = new(x: 1, y: 0, z: 0, w: 1),
                TexCoord = new((float)x / cells, (float)z / cells),
            };
        var indices = new List<uint>();
        for (int z = 0; z < cells; z++)
        for (int x = 0; x < cells; x++)
        {
            uint corner = (uint)(z * side + x);
            indices.AddRange([
                corner,
                corner + (uint)side,
                corner + 1,
                corner + 1,
                corner + (uint)side,
                corner + (uint)side + 1,
            ]);
        }

        return new(vertices, [.. indices]);
    }
}
