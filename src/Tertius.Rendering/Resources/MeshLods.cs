using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Tertius.Rendering;

/// <summary>
/// The LOD chain of a mesh created without one, which meshoptimizer builds by the settings of
/// https://github.com/alexispurslane/tertius/wiki/asset-pipeline, decision 15 and "LODs". Level k aims at
/// <see cref="Ratio"/>^k of the full mesh's triangles within an error of <see cref="MaxError"/> of the mesh's size, and
/// each level is simplified from the full mesh. The chain ends after <see cref="Count"/> levels, or before the first
/// level that removes less than <see cref="MinReduction"/> of the triangles of the level before it or that has no
/// triangle left.
/// </summary>
internal static unsafe class MeshLods
{
    /// <summary>The most levels after the full mesh (<c>lods.count</c>).</summary>
    public const int Count = 3;

    /// <summary>The share of the triangles of the level before that a level aims to keep (<c>lods.ratio</c>).</summary>
    public const float Ratio = 0.5f;

    /// <summary>
    /// The largest error of a level, as a share of the longest side of the mesh's bounding box (<c>lods.maxError</c>).
    /// </summary>
    public const float MaxError = 0.02f;

    /// <summary>The least share of the triangles of the level before that a level must remove (<c>lods.minReduction</c>).</summary>
    public const float MinReduction = 0.25f;

    /// <summary>The weight of each component of the normal and of the texture coordinates in a level's error.</summary>
    private const float AttributeWeight = 0.5f;

    /// <summary>The attributes of a vertex that the error weighs: the normal's three components and the two of the UV.</summary>
    private const int Attributes = 5;

    /// <summary>meshopt_SimplifyLockBorder: the border vertices stay, so that the parts of one piece stay closed where they meet.</summary>
    private const uint LockBorder = 1;

    /// <summary>
    /// The chain of <paramref name="mesh"/>: its levels, coarsest last, each with its error in meters of mesh space. The
    /// caller has checked that every index names a vertex of the mesh.
    /// </summary>
    public static ImmutableArray<MeshLod> Build(MeshData mesh)
    {
        Vertex[] vertices = mesh.Vertices;
        uint[] full = mesh.Indices;
        float[] attributes = AttributesOf(vertices);
        Span<float> weights = stackalloc float[Attributes];
        weights.Fill(AttributeWeight);
        ImmutableArray<MeshLod>.Builder levels = ImmutableArray.CreateBuilder<MeshLod>(Count);
        uint[] simplified = new uint[full.Length];
        fixed (Vertex* first = vertices)
        fixed (uint* indices = full)
        fixed (uint* destination = simplified)
        fixed (float* attribute = attributes)
        fixed (float* weight = weights)
        {
            float* positions = &first->Position.X;
            nuint stride = (nuint)Unsafe.SizeOf<Vertex>();
            float meters = Native.SimplifyScale(
                vertexPositions: positions,
                vertexCount: (nuint)vertices.Length,
                vertexPositionsStride: stride
            );
            int before = full.Length;
            float errorBefore = 0;
            for (int level = 1; level <= Count; level++)
            {
                float error;
                int count = (int)
                    Native.SimplifyWithAttributes(
                        destination: destination,
                        indices: indices,
                        indexCount: (nuint)full.Length,
                        vertexPositions: positions,
                        vertexCount: (nuint)vertices.Length,
                        vertexPositionsStride: stride,
                        vertexAttributes: attribute,
                        vertexAttributesStride: Attributes * sizeof(float),
                        attributeWeights: weight,
                        attributeCount: Attributes,
                        vertexLock: null,
                        targetIndexCount: (nuint)(full.Length / 3 * MathF.Pow(Ratio, level)) * 3,
                        targetError: MaxError,
                        options: LockBorder,
                        resultError: &error
                    );
                // A closed mesh of no thickness can collapse at no error until nothing is left. A level with no triangle
                // would hide the mesh from every pass that reads it, so the chain ends before it.
                if (count == 0 || count > before * (1 - MinReduction))
                    break;
                uint[] lod = simplified[..count];
                fixed (uint* kept = lod)
                    Native.OptimizeVertexCache(
                        destination: kept,
                        indices: kept,
                        indexCount: (nuint)count,
                        vertexCount: (nuint)vertices.Length
                    );
                // Each level is simplified from the full mesh on its own, so meshoptimizer does not promise that its
                // error grows with the level. The maximum keeps the chain's errors in order, as a given chain must be.
                // No test reaches it: in 316 seeded spheres, cylinders and bumpy grids, no error fell (#130).
                errorBefore = MathF.Max(errorBefore, error * meters);
                levels.Add(new(lod, errorBefore));
                before = count;
            }
        }

        return levels.ToImmutable();
    }

    /// <summary>The weighed attributes of each vertex: its normal at unit length, or zero, and its texture coordinates.</summary>
    private static float[] AttributesOf(Vertex[] vertices)
    {
        float[] attributes = new float[vertices.Length * Attributes];
        for (int i = 0; i < vertices.Length; i++)
        {
            Vertex staged = GeometryStore.Staged(vertices[i]);
            Span<float> row = attributes.AsSpan(i * Attributes, Attributes);
            (row[0], row[1], row[2]) = (staged.Normal.X, staged.Normal.Y, staged.Normal.Z);
            (row[3], row[4]) = (staged.TexCoord.X, staged.TexCoord.Y);
        }

        return attributes;
    }

    /// <summary>
    /// The calls into meshoptimizer's shared library, which the dev shell provides (flake.nix). They use DllImport, as
    /// Jolt's calls do (Tertius.Physics/Internal/JoltNative.cs), because LibraryImport's source generator does not load
    /// in Stryker.NET's compiler.
    /// </summary>
    private static class Native
    {
        private const string Library = "meshoptimizer";

        [DllImport(Library, EntryPoint = "meshopt_simplifyWithAttributes", CallingConvention = CallingConvention.Cdecl)]
        public static extern nuint SimplifyWithAttributes(
            uint* destination,
            uint* indices,
            nuint indexCount,
            float* vertexPositions,
            nuint vertexCount,
            nuint vertexPositionsStride,
            float* vertexAttributes,
            nuint vertexAttributesStride,
            float* attributeWeights,
            nuint attributeCount,
            byte* vertexLock,
            nuint targetIndexCount,
            float targetError,
            uint options,
            float* resultError
        );

        [DllImport(Library, EntryPoint = "meshopt_simplifyScale", CallingConvention = CallingConvention.Cdecl)]
        public static extern float SimplifyScale(
            float* vertexPositions,
            nuint vertexCount,
            nuint vertexPositionsStride
        );

        [DllImport(Library, EntryPoint = "meshopt_optimizeVertexCache", CallingConvention = CallingConvention.Cdecl)]
        public static extern void OptimizeVertexCache(
            uint* destination,
            uint* indices,
            nuint indexCount,
            nuint vertexCount
        );
    }
}
