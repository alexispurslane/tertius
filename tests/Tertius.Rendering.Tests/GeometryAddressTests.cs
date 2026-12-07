namespace Tertius.Rendering.Tests;

/// <summary>
/// The guard of the reads through the geometry buffers' addresses (GeometryStore.AddressProblem, #122). The light
/// volume's capture reads each drawn mesh's triangles and corners through those addresses with no bounds check, so the
/// store checks each mesh's full index and vertex span at upload and draw. A vertex is 52 bytes and an index 4. No GPU
/// needed.
/// </summary>
public sealed class GeometryAddressTests
{
    // Room for 100 indices and 50 vertices.
    private const ulong IndexBytes = 100 * 4;
    private const ulong VertexBytes = 50 * 52;

    // 12 whole triangles from index 60 to 96, and 24 vertices from vertex 20 to 44: inside both buffers.
    private static readonly MeshInfo Inside = new(
        FirstIndex: 60,
        IndexCount: 36,
        VertexOffset: 20,
        VertexCount: 24,
        Radius: 1,
        Deform: null,
        Closed: true
    );

    [Fact]
    public void AMeshInsideBothBuffersCanBeReadThroughTheirAddresses() =>
        GeometryStore.AddressProblem(mesh: Inside, indexBytes: IndexBytes, vertexBytes: VertexBytes).Should().BeNull();

    [Fact]
    public void AMeshWhoseLevelsLieInsideTheIndexBufferCanBeRead() =>
        GeometryStore
            .AddressProblem(
                mesh: Inside with
                {
                    Lods = new LodRange[] { new(FirstIndex: 96, IndexCount: 3, Error: 0.1f) },
                },
                indexBytes: IndexBytes,
                vertexBytes: VertexBytes
            )
            .Should()
            .BeNull("the level's indices 96 to 98 lie inside the buffer");

    [Fact]
    public void AMeshWhoseLevelPassesTheIndexBufferCannotBeRead() =>
        GeometryStore
            .AddressProblem(
                mesh: Inside with
                {
                    Lods = new LodRange[] { new(FirstIndex: 96, IndexCount: 6, Error: 0.1f) },
                },
                indexBytes: IndexBytes,
                vertexBytes: VertexBytes
            )
            .Should()
            .Contain("level 1", "the level's indices end at 102, past the 100 of the buffer");

    [Fact]
    public void AMeshWhoseLevelSpanExceeds32BitRangeCannotWrapPastTheCheck() =>
        GeometryStore
            .AddressProblem(
                mesh: Inside with
                {
                    Lods = new LodRange[] { new(FirstIndex: uint.MaxValue - 2, IndexCount: 9, Error: 0.1f) },
                },
                indexBytes: IndexBytes,
                vertexBytes: VertexBytes
            )
            .Should()
            .Contain("level 1");

    [Fact]
    public void AMeshWhoseLevelIsNotWholeTrianglesCannotBeRead() =>
        GeometryStore
            .AddressProblem(
                mesh: Inside with
                {
                    Lods = new LodRange[]
                    {
                        new(FirstIndex: 96, IndexCount: 3, Error: 0.1f),
                        new(FirstIndex: 99, IndexCount: 1, Error: 0.2f),
                    },
                },
                indexBytes: IndexBytes,
                vertexBytes: VertexBytes
            )
            .Should()
            .Contain("level 2");

    [Fact]
    public void AMeshThatEndsExactlyAtTheEndOfBothBuffersCanBeRead() =>
        GeometryStore
            .AddressProblem(
                mesh: Inside with
                {
                    FirstIndex = 64,
                    VertexCount = 30,
                },
                indexBytes: IndexBytes,
                vertexBytes: VertexBytes
            )
            .Should()
            .BeNull("indices 64 to 99 and vertices 20 to 49 are the last of the buffers");

    [Fact]
    public void AMeshWhoseIndicesAreNotWholeTrianglesCannotBeRead() =>
        GeometryStore
            .AddressProblem(mesh: Inside with { IndexCount = 35 }, indexBytes: IndexBytes, vertexBytes: VertexBytes)
            .Should()
            .Contain("whole triangles", "the vertex stage reads three corners from each triangle's first index");

    [Fact]
    public void AMeshWhoseIndicesPassTheIndexBufferCannotBeRead() =>
        GeometryStore
            .AddressProblem(mesh: Inside with { FirstIndex = 66 }, indexBytes: IndexBytes, vertexBytes: VertexBytes)
            .Should()
            .Contain("index buffer", "indices 66 to 101 pass the buffer's 100");

    [Fact]
    public void AMeshWhoseIndexSpanExceeds32BitRangeCannotWrapPastTheCheck() =>
        GeometryStore
            .AddressProblem(
                mesh: Inside with
                {
                    FirstIndex = uint.MaxValue,
                    IndexCount = 3,
                },
                indexBytes: IndexBytes,
                vertexBytes: VertexBytes
            )
            .Should()
            .Contain("index buffer", "FirstIndex + IndexCount must not wrap past the index buffer check");

    [Fact]
    public void AMeshWhoseFullVertexSpanPassesTheVertexBufferCannotBeRead() =>
        GeometryStore
            .AddressProblem(
                mesh: Inside with
                {
                    VertexOffset = 30,
                    VertexCount = 21,
                },
                indexBytes: IndexBytes,
                vertexBytes: VertexBytes
            )
            .Should()
            .Contain(
                "vertex buffer",
                "even when vertex 0 at offset 30 lies inside the buffer, vertices 30 to 50 pass the buffer's 50"
            );

    [Fact]
    public void AMeshWithIndicesAndZeroVerticesCannotBeRead() =>
        GeometryStore
            .AddressProblem(mesh: Inside with { VertexCount = 0 }, indexBytes: IndexBytes, vertexBytes: VertexBytes)
            .Should()
            .Contain("without vertices", "triangles cannot read corners from a zero-vertex span");

    [Fact]
    public void ADrawWhoseVertexOffsetLiesPastTheVertexBufferCannotBeRead() =>
        GeometryStore
            .AddressProblem(
                mesh: Inside with
                {
                    VertexOffset = 50,
                    VertexCount = 1,
                },
                indexBytes: IndexBytes,
                vertexBytes: VertexBytes
            )
            .Should()
            .Contain("vertex buffer", "a draw's vertex address must lie inside the buffer whose address it pushes");

    [Fact]
    public void AMeshWithANegativeVertexOffsetCannotBeRead() =>
        GeometryStore
            .AddressProblem(
                mesh: Inside with
                {
                    VertexOffset = -1,
                    VertexCount = 1,
                },
                indexBytes: IndexBytes,
                vertexBytes: VertexBytes
            )
            .Should()
            .Contain("vertex buffer", "an address before the buffer's first byte is outside it");

    [Fact]
    public void AMeshWhoseVertexSpanOverflows32BitRangeCannotWrapPastTheCheck() =>
        GeometryStore
            .AddressProblem(
                mesh: Inside with
                {
                    VertexOffset = int.MaxValue,
                    VertexCount = uint.MaxValue,
                },
                indexBytes: IndexBytes,
                vertexBytes: VertexBytes
            )
            .Should()
            .Contain("vertex buffer", "comparing in vertex counts prevents overflow from bypassing the guard");

    [Fact]
    public void TrailingPartialVertexBytesDoNotCountAsAFullVertex() =>
        GeometryStore
            .AddressProblem(
                mesh: Inside with
                {
                    VertexOffset = 20,
                    VertexCount = 31,
                },
                indexBytes: IndexBytes,
                vertexBytes: VertexBytes + 51
            )
            .Should()
            .Contain("vertex buffer", "51 trailing bytes cannot hold a 52-byte GpuVertex");
}
