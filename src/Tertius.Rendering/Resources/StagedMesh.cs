using System.Numerics;

namespace Tertius.Rendering;

/// <summary>
/// A mesh with its vertices as the global vertex buffer holds them: each vertex <see cref="GeometryStore.Staged"/>.
/// <see cref="Of"/> builds them from the mesh, so every vertex of the mesh has its GPU vertex.
/// </summary>
internal sealed class StagedMesh
{
    private StagedMesh(MeshData data, GpuVertex[] vertices, bool closed)
    {
        (Data, Vertices, Closed) = (data, vertices, closed);
        Box = MeshBox.Of(vertices, data.Indices);
    }

    /// <summary>The mesh as the caller gave it: its indices, its rigging and its vertices before staging.</summary>
    public MeshData Data { get; }

    /// <summary>The GPU vertex of each vertex of <see cref="Data"/>, in the same order.</summary>
    public GpuVertex[] Vertices { get; }

    /// <summary>Whether the mesh bounds a volume (<see cref="MeshClosure.IsClosed"/>).</summary>
    public bool Closed { get; }

    /// <summary>The box of the mesh's triangles in its own space, or null for a mesh without a triangle.</summary>
    public MeshBox? Box { get; }

    /// <summary>
    /// <paramref name="mesh"/>, staged. It walks the mesh's triangles, so the upload queue calls
    /// it on the caller's thread and the render thread never does.
    /// </summary>
    public static StagedMesh Of(MeshData mesh)
    {
        var vertices = new GpuVertex[mesh.Vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
            vertices[i] = GpuVertex.Of(GeometryStore.Staged(mesh.Vertices[i]));
        var positions = new Vector3[mesh.Vertices.Length];
        for (int i = 0; i < positions.Length; i++)
            positions[i] = mesh.Vertices[i].Position;
        return new(data: mesh, vertices: vertices, closed: MeshClosure.IsClosed(mesh.Indices, positions));
    }
}
