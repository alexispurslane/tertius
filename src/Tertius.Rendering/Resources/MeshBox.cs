using System.Numerics;

namespace Tertius.Rendering;

/// <summary>The box of a mesh's triangles, in the mesh's own space.</summary>
internal readonly record struct MeshBox(Vector3 Min, Vector3 Max)
{
    /// <summary>
    /// The box of the corners of the whole triangles that <paramref name="indices"/> name in <paramref name="vertices"/>,
    /// or null for a mesh without a triangle.
    /// </summary>
    public static MeshBox? Of(ReadOnlySpan<GpuVertex> vertices, ReadOnlySpan<uint> indices)
    {
        int corners = indices.Length / 3 * 3;
        if (corners == 0)
            return null;
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        foreach (uint index in indices[..corners])
        {
            Vector3 corner = vertices[(int)index].Position;
            min = Vector3.Min(min, corner);
            max = Vector3.Max(max, corner);
        }

        return new(min, max);
    }
}
