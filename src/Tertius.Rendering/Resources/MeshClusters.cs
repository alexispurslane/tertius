using System.Numerics;

namespace Tertius.Rendering;

/// <summary>The box of the corners of one cluster of a mesh's triangles, in the mesh's own space.</summary>
internal readonly record struct ClusterBox(Vector3 Min, Vector3 Max);

/// <summary>
/// A mesh's triangles in clusters of <see cref="Triangles"/>, in the order of its indices, each with the box of its
/// corners. A cluster is one workgroup of the light volume's capture (volume_capture.comp), so a capture job can leave out
/// the clusters whose boxes miss its level's grid (LightVolumePass.NextReachingRun).
/// </summary>
internal static class MeshClusters
{
    /// <summary>The triangles of a cluster: the capture's workgroup size.</summary>
    public const int Triangles = 64;

    /// <summary>The box of each cluster of the triangles that <paramref name="indices"/> name in <paramref name="vertices"/>.</summary>
    public static ClusterBox[] Of(ReadOnlySpan<GpuVertex> vertices, ReadOnlySpan<uint> indices)
    {
        int triangles = indices.Length / 3;
        var boxes = new ClusterBox[(triangles + Triangles - 1) / Triangles];
        for (int cluster = 0; cluster < boxes.Length; cluster++)
        {
            var min = new Vector3(float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity);
            int end = Math.Min(3 * triangles, 3 * (cluster + 1) * Triangles);
            for (int i = 3 * cluster * Triangles; i < end; i++)
            {
                Vector3 corner = vertices[(int)indices[i]].Position;
                min = Vector3.Min(min, corner);
                max = Vector3.Max(max, corner);
            }

            boxes[cluster] = new(min, max);
        }

        return boxes;
    }

    /// <summary>The box around every cluster box of <paramref name="clusters"/>, or null for a mesh without a triangle.</summary>
    public static ClusterBox? Enclosing(ReadOnlySpan<ClusterBox> clusters)
    {
        if (clusters.IsEmpty)
            return null;
        ClusterBox all = clusters[0];
        foreach (ClusterBox cluster in clusters[1..])
            all = new(Vector3.Min(all.Min, cluster.Min), Vector3.Max(all.Max, cluster.Max));
        return all;
    }
}
