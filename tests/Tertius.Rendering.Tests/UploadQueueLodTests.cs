using System.Collections.Immutable;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The LOD chain of a mesh in the upload queue: a mesh created without one gets the chain that <see cref="MeshLods"/>
/// builds, on the caller's thread, and a mesh created with one keeps it after its checks. No GPU needed.
/// </summary>
public sealed class UploadQueueLodTests
{
    private static readonly MeshData Sphere = Primitives.Sphere(1f, segments: 48, rings: 24);

    /// <summary>A square of 4 vertices and 2 triangles.</summary>
    private static readonly MeshData Square = Primitives.Plane(1);

    [Fact]
    public void AMeshCreatedWithoutLevelsIsStagedWithItsBuiltChain()
    {
        ImmutableArray<MeshLod> built = MeshLods.Build(Sphere);

        ImmutableArray<MeshLod> staged = Staged(Sphere).Lods;

        built.Should().NotBeEmpty("the sphere is dense enough for a chain");
        staged.Select(lod => lod.Error).Should().Equal(built.Select(lod => lod.Error));
        staged
            .Select(lod => lod.Indices)
            .Should()
            .BeEquivalentTo(built.Select(lod => lod.Indices), o => o.WithStrictOrdering());
    }

    [Fact]
    public void AMeshCreatedWithLevelsKeepsThem()
    {
        ImmutableArray<MeshLod> given = [new([0, 1, 2], 0.01f), new([0, 2, 3], 0.01f)];

        Staged(Square with { Lods = given }).Lods.Should().Equal(given);
    }

    // An empty chain is an answer, not a request: a cooked mesh whose build found no level must not pay for the build
    // again at each load, and a test can stage a mesh with no levels.
    [Fact]
    public void AMeshCreatedWithNoLevelsIsStagedWithNone() => Staged(Sphere with { Lods = [] }).Lods.Should().BeEmpty();

    [Fact]
    public void AMeshCreatedWithItsLevelsLeftAtDefaultGetsItsBuiltChain() =>
        Staged(Sphere with { Lods = default }).Lods.Should().HaveCount(MeshLods.Build(Sphere).Length);

    public static TheoryData<string, MeshLod[]> RefusedLevels =>
        new()
        {
            { "an index past the vertices", [new([0, 1, 4], 0)] },
            { "part of a triangle", [new([0, 1], 0)] },
            { "no triangle", [new([], 0)] },
            { "an error that is not a number", [new([0, 1, 2], float.NaN)] },
            { "an error that is infinite", [new([0, 1, 2], float.PositiveInfinity)] },
            { "a negative error", [new([0, 1, 2], -0.01f)] },
            { "an error below the level before", [new([0, 1, 2], 0.02f), new([0, 1, 2], 0.01f)] },
            { "no level", [null!] },
            { "no index list", [new(null!, 0)] },
        };

    [Theory]
    [MemberData(nameof(RefusedLevels))]
    public void AMeshWithALevelThatCannotDrawIsRefused(string reason, MeshLod[] levels)
    {
        var queue = new UploadQueue(maxTextureSize: 64, deformBytesLimit: 1L << 27);

        Action add = () => queue.AddMesh(Square with { Lods = [.. levels] });

        add.Should().Throw<ArgumentException>(reason);
        queue.Drain().Meshes.Should().BeEmpty("a refused mesh gets no id");
    }

    // A default ImmutableArray inside the nullable is neither a chain nor the null that asks for one, so the queue refuses it
    // as it refuses unset morph targets.
    [Fact]
    public void AMeshWhoseLevelsAreADefaultArrayIsRefused()
    {
        var queue = new UploadQueue(maxTextureSize: 64, deformBytesLimit: 1L << 27);

        Action add = () => queue.AddMesh(Square with { Lods = default(ImmutableArray<MeshLod>) });

        add.Should().Throw<ArgumentException>().WithMessage("*not set*");
        queue.Drain().Meshes.Should().BeEmpty("a refused mesh gets no id");
    }

    private static StagedMesh Staged(MeshData mesh)
    {
        var queue = new UploadQueue(maxTextureSize: 64, deformBytesLimit: 1L << 27);
        queue.AddMesh(mesh);
        return queue.Drain().Meshes.Single().Mesh;
    }
}
