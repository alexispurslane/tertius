using System.Collections.Immutable;
using System.Numerics;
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
/// A rigged mesh keeps its error in every pose: the chain moves only vertices that one joint carries rigidly
/// (<see cref="LocksOf"/>).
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

    /// <summary>meshopt_SimplifyVertex_Lock: no collapse moves the vertex.</summary>
    private const byte Locked = 1;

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
        byte[]? locks = LocksOf(mesh);
        fixed (Vertex* first = vertices)
        fixed (uint* indices = full)
        fixed (uint* destination = simplified)
        fixed (float* attribute = attributes)
        fixed (float* weight = weights)
        fixed (byte* locked = locks)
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
                        vertexLock: locked,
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
    /// The vertices that no collapse may move, one byte each, or null for a mesh without rigging. A pose turns and moves
    /// a joint but never scales it (<see cref="Pose"/>), so a patch that one joint alone carries, and that no morph moves,
    /// keeps its shape in every pose. A collapse whose vertex and neighbors all lie in one such patch then keeps the
    /// level's rest-pose error in every pose. So the lock holds each vertex that a morph moves or that two or more joints
    /// share, and each corner of a triangle whose corners do not all follow one joint alone.
    /// </summary>
    private static byte[]? LocksOf(MeshData mesh)
    {
        if (mesh.Rigging is not { } rigging)
            return null;
        // The joint that alone carries each vertex, 0 for a mesh without a skin, or -1 for a vertex moved otherwise.
        int[] carriers = new int[mesh.Vertices.Length];
        if (rigging.Skin is { } skin)
            for (int v = 0; v < carriers.Length; v++)
                carriers[v] = SoleJointOf(skin.Vertices[v]);
        foreach (MorphTarget target in rigging.Morphs)
            for (int v = 0; v < target.Positions.Length; v++)
                if (target.Positions[v] != Vector3.Zero)
                    carriers[v] = -1;
        byte[] locks = new byte[carriers.Length];
        uint[] indices = mesh.Indices;
        for (int t = 0; t < indices.Length; t += 3)
        {
            int carrier = carriers[indices[t]];
            if (carrier < 0 || carriers[indices[t + 1]] != carrier || carriers[indices[t + 2]] != carrier)
                locks[indices[t]] = locks[indices[t + 1]] = locks[indices[t + 2]] = Locked;
        }

        return locks;
    }

    /// <summary>The joint that alone moves the vertex of <paramref name="skin"/>, or -1 when two or more joints share it.</summary>
    private static int SoleJointOf(VertexSkin skin) =>
        (skin.Weights.X > 0, skin.Weights.Y > 0, skin.Weights.Z > 0, skin.Weights.W > 0) switch
        {
            (true, false, false, false) => skin.Joint0,
            (false, true, false, false) => skin.Joint1,
            (false, false, true, false) => skin.Joint2,
            (false, false, false, true) => skin.Joint3,
            _ => -1,
        };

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
