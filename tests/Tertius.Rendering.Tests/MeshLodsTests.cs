using System.Collections.Immutable;
using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The LOD chain that the renderer builds for a mesh created without one, with meshoptimizer, by the settings of
/// https://github.com/alexispurslane/tertius/wiki/asset-pipeline, decision 15 and "LODs". No GPU needed.
/// </summary>
public sealed class MeshLodsTests
{
    // 96 segments and 48 rings: 9,024 triangles, smaller than any sub-voxel of a unit sphere.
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

        foreach (MeshLod lod in lods)
        {
            // Every vertex lies on the unit sphere, so a triangle's center lies deepest inside it.
            float deepest = 0;
            for (int i = 0; i < lod.Indices.Length; i += 3)
            {
                Vector3 center =
                    (
                        DenseSphere.Vertices[lod.Indices[i]].Position
                        + DenseSphere.Vertices[lod.Indices[i + 1]].Position
                        + DenseSphere.Vertices[lod.Indices[i + 2]].Position
                    ) / 3f;
                deepest = MathF.Max(deepest, 1f - center.Length());
            }

            lod.Error.Should().BeGreaterThan(0);
            deepest.Should().BeLessThanOrEqualTo(lod.Error * 2f, "the error measures the level's distance");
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
