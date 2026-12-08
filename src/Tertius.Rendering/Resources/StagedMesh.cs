using System.Collections.Immutable;
using System.Numerics;

namespace Tertius.Rendering;

/// <summary>
/// A mesh with its vertices as the global vertex buffer holds them: each vertex <see cref="GeometryStore.Staged"/>, with
/// the number of its card (<see cref="MeshCards.Number"/>). <see cref="Of"/> builds both from the mesh, so every vertex
/// of the mesh has its GPU vertex and no caller pairs a card with a vertex by hand.
/// </summary>
internal sealed class StagedMesh
{
    private StagedMesh(MeshData data, ImmutableArray<MeshLod> lods, GpuVertex[] vertices, bool closed)
    {
        (Data, Lods, Vertices, Closed) = (data, lods, vertices, closed);
        Clusters = MeshClusters.Of(vertices, data.Indices);
        LodClusters = [.. lods.Select(lod => MeshClusters.Of(vertices, lod.Indices))];
    }

    /// <summary>The mesh as the caller gave it: its indices, its rigging and its vertices before staging.</summary>
    public MeshData Data { get; }

    /// <summary>
    /// The mesh's LOD chain, coarsest last: the one the caller gave, or for a mesh given without one, the one that
    /// <see cref="MeshLods.Build"/> makes.
    /// </summary>
    public ImmutableArray<MeshLod> Lods { get; }

    /// <summary>The GPU vertex of each vertex of <see cref="Data"/>, in the same order.</summary>
    public GpuVertex[] Vertices { get; }

    /// <summary>Whether the mesh bounds a volume (<see cref="MeshClosure.IsClosed"/>).</summary>
    public bool Closed { get; }

    /// <summary>The boxes of the mesh's clusters of triangles (<see cref="MeshClusters"/>), in its own space.</summary>
    public ClusterBox[] Clusters { get; }

    /// <summary>The boxes of the clusters of each level of <see cref="Lods"/>, in the same order.</summary>
    public ImmutableArray<ClusterBox[]> LodClusters { get; }

    /// <summary>
    /// <paramref name="mesh"/>, staged. It walks the mesh's triangles and builds its LOD chain, so the upload queue calls
    /// it on the caller's thread and the render thread never does.
    /// </summary>
    public static StagedMesh Of(MeshData mesh)
    {
        ImmutableArray<MeshLod> lods = mesh.Lods ?? MeshLods.Build(mesh);
        uint[] cards = MeshCards.Number(mesh.Vertices, mesh.Indices);
        var vertices = new GpuVertex[mesh.Vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
            vertices[i] = GpuVertex.Of(GeometryStore.Staged(mesh.Vertices[i]), cards[i]);
        var positions = new Vector3[mesh.Vertices.Length];
        for (int i = 0; i < positions.Length; i++)
            positions[i] = mesh.Vertices[i].Position;
        return new(
            data: mesh,
            lods: lods,
            vertices: vertices,
            closed: MeshClosure.IsClosed(mesh.Indices, positions)
        );
    }
}
