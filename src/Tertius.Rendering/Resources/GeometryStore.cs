using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// One global vertex buffer and one global index buffer. Each mesh is a range of both; indirect commands address
/// it with firstIndex and vertexOffset, so all meshes draw from the same bound buffers. Both buffers grow by
/// doubling: the old contents are copied on the GPU and the old buffer is retired until frames using it finish.
/// </summary>
/// <remarks>
/// The vertex buffer holds the static capacity, then the deform region, which the deform pass writes in every frame
/// (https://github.com/alexispurslane/tertius/wiki/skinning-and-morphs, "Buffers and the region"). A growth of either part makes a new buffer and copies
/// only the static vertices.
/// </remarks>
internal sealed unsafe partial class GeometryStore : IDisposable
{
    private const ulong InitialVertices = 64 * 1024;
    private const ulong InitialIndices = 256 * 1024;

    /// <summary>
    /// The region's base and capacity are multiples of this many vertices: 3,328 bytes of 52-byte vertices, a multiple of
    /// the 256 bytes of the spec's largest minStorageBufferOffsetAlignment.
    /// </summary>
    private const int RegionAlignment = 64;

    private readonly VulkanDevice device;
    private readonly DeviceAllocator allocator;
    private readonly List<MeshInfo> meshes = [];

    /// <summary>The most vertices of the region: its window, a storage buffer range, stays within maxStorageBufferRange.</summary>
    private readonly int maxRegion;

    /// <summary>The device's maxStorageBufferRange, in bytes, within which the region keeps the deform pass's buffers.</summary>
    private readonly uint maxStorageBufferRange;
    private ulong vertexCapacity;
    private ulong indexCapacity;
    private int regionCapacity;

    public GeometryStore(VulkanDevice device, DeviceAllocator allocator)
    {
        this.device = device;
        this.allocator = allocator;
        vertexCapacity = InitialVertices;
        indexCapacity = InitialIndices;
        maxStorageBufferRange = device.Properties.Limits.MaxStorageBufferRange;
        maxRegion = MaxRegion(maxStorageBufferRange);
        VertexBuffer = CreateVertexBuffer(vertexCapacity);
        IndexBuffer = CreateIndexBuffer(indexCapacity);
    }

    public GpuBuffer VertexBuffer { get; private set; }
    public GpuBuffer IndexBuffer { get; private set; }

    /// <summary>Meshes on the GPU, indexed by <see cref="MeshId.Value"/>. <see cref="MeshId.None"/> has no entry.</summary>
    public ReadOnlySpan<MeshInfo> Meshes => CollectionsMarshal.AsSpan(meshes);

    public ulong VertexCount { get; private set; }

    public ulong IndexCount { get; private set; }

    /// <summary>The deform region: right after the static capacity, empty until <see cref="ReserveDeformed"/> grows it.</summary>
    public DeformRegion Region =>
        DeformRegion.Within(
            vertexBase: checked((int)vertexCapacity),
            capacity: regionCapacity,
            maxStorageBufferRange: maxStorageBufferRange
        );

    /// <summary>
    /// The most vertices of a region within <paramref name="maxStorageBufferRange"/> bytes, a multiple of
    /// <see cref="RegionAlignment"/>.
    /// </summary>
    internal static int MaxRegion(uint maxStorageBufferRange) =>
        (int)(maxStorageBufferRange / (uint)Unsafe.SizeOf<GpuVertex>() / RegionAlignment * RegionAlignment);

    /// <summary>
    /// Why a shader cannot read <paramref name="mesh"/> through the geometry buffers' addresses, or null when it can. A
    /// mesh is readable when the index count of the mesh and of each of its LODs is a multiple of 3, those indices lie
    /// inside <paramref name="indexBytes"/>, and its vertices lie inside <paramref name="vertexBytes"/>.
    /// </summary>
    internal static string? AddressProblem(in MeshInfo mesh, ulong indexBytes, ulong vertexBytes)
    {
        ulong indexLimit = indexBytes / sizeof(uint);
        if (IndexProblem(first: mesh.FirstIndex, count: mesh.IndexCount, indexLimit: indexLimit) is { } problem)
            return $"its {problem}";
        ReadOnlySpan<LodRange> lods = mesh.Lods.Span;
        for (int level = 0; level < lods.Length; level++)
            if (
                IndexProblem(first: lods[level].FirstIndex, count: lods[level].IndexCount, indexLimit: indexLimit) is
                { } lodProblem
            )
                return $"its level {level + 1}'s {lodProblem}";
        if (mesh.IndexCount > 0 && mesh.VertexCount == 0)
            return "it has indices without vertices";
        ulong vertexLimit = vertexBytes / (ulong)Unsafe.SizeOf<GpuVertex>();
        if (
            mesh.VertexOffset < 0
            || mesh.VertexCount > vertexLimit
            || (ulong)mesh.VertexOffset > vertexLimit - mesh.VertexCount
        )
            return $"its {mesh.VertexCount} vertices from {mesh.VertexOffset} pass the {vertexLimit} of the vertex buffer";
        return null;
    }

    /// <summary>
    /// Why <paramref name="count"/> indices from <paramref name="first"/> are no whole triangles inside an index buffer of
    /// <paramref name="indexLimit"/> indices, or null when they are.
    /// </summary>
    private static string? IndexProblem(uint first, uint count, ulong indexLimit)
    {
        if (count % 3 != 0)
            return $"{count} indices are not whole triangles";
        if (count > indexLimit || first > indexLimit - count)
            return $"indices end at {(ulong)first + count}, past the {indexLimit} of the index buffer";
        return null;
    }

    /// <summary>
    /// The device addresses of the first index of level <paramref name="level"/> of <paramref name="mesh"/> in
    /// <see cref="IndexBuffer"/> (<see cref="MeshInfo.RangeOf"/>, 0 for the mesh itself) and of the mesh's first vertex in
    /// <see cref="VertexBuffer"/>, after verifying in every build that the mesh and each of its levels lie inside both
    /// buffers.
    /// </summary>
    public (ulong Indices, ulong Vertices) AddressesOf(in MeshInfo mesh, int level)
    {
        if (AddressProblem(mesh: mesh, indexBytes: IndexBuffer.Size, vertexBytes: VertexBuffer.Size) is { } problem)
            throw new InvalidOperationException($"Mesh lies outside the geometry buffers: {problem}.");
        return (
            Indices: IndexBuffer.Address + mesh.RangeOf(level).FirstIndex * (ulong)sizeof(uint),
            Vertices: VertexBuffer.Address + (ulong)mesh.VertexOffset * (ulong)Unsafe.SizeOf<GpuVertex>()
        );
    }

    /// <summary>
    /// The region's capacity for a need of <paramref name="vertices"/>: the next power of two, at least
    /// <see cref="RegionAlignment"/>, at most <paramref name="maxRegion"/>.
    /// </summary>
    internal static int RegionCapacityFor(int vertices, int maxRegion) =>
        (int)Math.Min(BitOperations.RoundUpToPowerOf2((uint)Math.Max(vertices, RegionAlignment)), (uint)maxRegion);

    /// <summary>
    /// Records the upload of queued meshes. They are usable by draws recorded after this call. Each deforming mesh of
    /// <paramref name="deforms"/>, at its mesh's index, is placed in <paramref name="deformStore"/>.
    /// </summary>
    public void Upload(
        CommandBuffer commandBuffer,
        List<(MeshId Id, StagedMesh Mesh)> pending,
        List<PackedDeform?> deforms,
        DeformStore deformStore,
        StagingArena staging,
        BarrierBatch barriers,
        DeferredReleases releases,
        long frame
    )
    {
        if (pending.Count == 0)
            return;
        ulong newVertices = 0,
            newIndices = 0;
        for (int i = 0; i < pending.Count; i++)
        {
            StagedMesh mesh = pending[i].Mesh;
            newVertices += (ulong)mesh.Vertices.Length * (ulong)RangesOf(mesh, deforms[i]);
            newIndices += IndicesOf(mesh);
        }

        Grow(
            commandBuffer: commandBuffer,
            vertices: VertexCount + newVertices,
            indices: IndexCount + newIndices,
            barriers: barriers,
            releases: releases,
            frame: frame
        );

        int vertexSize = Unsafe.SizeOf<GpuVertex>();
        StagingSlice vertexStage = staging.Allocate(newVertices * (ulong)vertexSize);
        StagingSlice indexStage = staging.Allocate(newIndices * sizeof(uint));
        Stage(
            pending: pending,
            deforms: deforms,
            deformStore: deformStore,
            vertexStage: vertexStage,
            indexStage: indexStage
        );

        barriers.Buffer(VertexBuffer, BufferUse.TransferDestination);
        barriers.Buffer(IndexBuffer, BufferUse.TransferDestination);
        barriers.Flush(device.Vk, commandBuffer);
        var vertexCopy = new BufferCopy(vertexStage.Offset, VertexCount * (ulong)vertexSize, vertexStage.Size);
        var indexCopy = new BufferCopy(indexStage.Offset, IndexCount * sizeof(uint), indexStage.Size);
        device.Vk.CmdCopyBuffer(
            commandBuffer: commandBuffer,
            srcBuffer: vertexStage.Buffer.Handle,
            dstBuffer: VertexBuffer.Handle,
            regionCount: 1,
            pRegions: &vertexCopy
        );
        device.Vk.CmdCopyBuffer(
            commandBuffer: commandBuffer,
            srcBuffer: indexStage.Buffer.Handle,
            dstBuffer: IndexBuffer.Handle,
            regionCount: 1,
            pRegions: &indexCopy
        );
        VertexCount += newVertices;
        IndexCount += newIndices;
    }

    /// <summary>
    /// Writes the vertices and indices of <paramref name="pending"/> into the staging slices, one mesh after another, and
    /// adds each mesh's range in the buffers and its deformation to the mesh table.
    /// </summary>
    private void Stage(
        List<(MeshId Id, StagedMesh Mesh)> pending,
        List<PackedDeform?> deforms,
        DeformStore deformStore,
        StagingSlice vertexStage,
        StagingSlice indexStage
    )
    {
        Contract.Requires(deforms.Count == pending.Count);
        ulong vertexCursor = 0,
            indexCursor = 0;
        for (int mesh = 0; mesh < pending.Count; mesh++)
        {
            (MeshId id, StagedMesh staged) = pending[mesh];
            MeshData data = staged.Data;
            // The upload queue hands out dense ids under one lock and drains them in order, so each id names the next
            // slot. If that broke, an instance would draw another mesh.
            Contract.Assert(id.Value == meshes.Count);
            int ranges = RangesOf(staged, deforms[mesh]);
            // An anchored mesh's second range holds the same vertices until its first rebase writes it.
            for (int range = 0; range < ranges; range++)
                staged
                    .Vertices.AsSpan()
                    .CopyTo(
                        new Span<GpuVertex>(
                            (GpuVertex*)vertexStage.Pointer + vertexCursor + (ulong)(range * staged.Vertices.Length),
                            staged.Vertices.Length
                        )
                    );
            // The full mesh's indices, then each level's, coarsest last.
            Copy(indices: data.Indices, indexStage: indexStage, at: indexCursor);
            ulong lodCursor = indexCursor + (ulong)data.Indices.Length;
            var lods = new LodRange[staged.Lods.Length];
            for (int level = 0; level < lods.Length; level++)
            {
                MeshLod lod = staged.Lods[level];
                lods[level] = new(
                    FirstIndex: (uint)(IndexCount + lodCursor),
                    IndexCount: (uint)lod.Indices.Length,
                    Error: lod.Error
                );
                Copy(indices: lod.Indices, indexStage: indexStage, at: lodCursor);
                lodCursor += (ulong)lod.Indices.Length;
            }

            var info = new MeshInfo(
                FirstIndex: (uint)(IndexCount + indexCursor),
                IndexCount: (uint)data.Indices.Length,
                VertexOffset: checked((int)(VertexCount + vertexCursor)),
                VertexCount: (uint)data.Vertices.Length,
                Radius: Radius(data.Vertices),
                Deform: deforms[mesh] is { } packed ? deformStore.Add(packed) : null,
                Closed: staged.Closed
            )
            {
                Lods = lods,
                Box = staged.Box,
                Anchor = ranges > 1 ? default(Double3) : null,
            };
            // Upload grew both buffers for every pending mesh, and the upload queue let in only whole triangles whose
            // indices name the mesh's own vertices, so a problem here is a fault of the store. The guard runs in every
            // build, because the screen probes' ray scene reads the mesh through the buffers' addresses, unchecked.
            if (
                AddressProblem(
                    mesh: info,
                    indexBytes: indexCapacity * sizeof(uint),
                    vertexBytes: vertexCapacity * (ulong)Unsafe.SizeOf<GpuVertex>()
                ) is
                { } problem
            )
                throw new InvalidOperationException($"Mesh {id.Value} lies outside the geometry buffers: {problem}.");
            meshes.Add(info);
            if (ranges > 1)
                Anchor(mesh: id.Value, staged: staged, firstRange: info.VertexOffset);
            vertexCursor += (ulong)data.Vertices.Length * (ulong)ranges;
            indexCursor = lodCursor;
        }
    }

    /// <summary>How many indices <paramref name="mesh"/> takes in the index buffer: its own and those of each LOD.</summary>
    private static ulong IndicesOf(StagedMesh mesh)
    {
        ulong indices = (ulong)mesh.Data.Indices.Length;
        foreach (MeshLod lod in mesh.Lods)
            indices += (ulong)lod.Indices.Length;
        return indices;
    }

    /// <summary>Writes <paramref name="indices"/> into <paramref name="indexStage"/> from its index <paramref name="at"/>.</summary>
    private static void Copy(uint[] indices, StagingSlice indexStage, ulong at) =>
        MemoryMarshal
            .AsBytes(indices.AsSpan())
            .CopyTo(new(indexStage.Pointer + at * sizeof(uint), indices.Length * sizeof(uint)));

    private void Grow(
        CommandBuffer commandBuffer,
        ulong vertices,
        ulong indices,
        BarrierBatch barriers,
        DeferredReleases releases,
        long frame
    )
    {
        if (vertices > vertexCapacity)
        {
            ulong capacity = vertexCapacity;
            while (capacity < vertices)
                capacity *= 2;
            VertexBuffer = Replace(
                commandBuffer: commandBuffer,
                old: VertexBuffer,
                replacement: CreateVertexBuffer(capacity + (ulong)regionCapacity),
                usedBytes: VertexCount * (ulong)Unsafe.SizeOf<GpuVertex>(),
                barriers: barriers,
                releases: releases,
                frame: frame
            );
            vertexCapacity = capacity;
        }

        if (indices > indexCapacity)
        {
            ulong capacity = indexCapacity;
            while (capacity < indices)
                capacity *= 2;
            IndexBuffer = Replace(
                commandBuffer: commandBuffer,
                old: IndexBuffer,
                replacement: CreateIndexBuffer(capacity),
                usedBytes: IndexCount * sizeof(uint),
                barriers: barriers,
                releases: releases,
                frame: frame
            );
            indexCapacity = capacity;
        }
    }

    /// <summary>
    /// Grows the deform region to hold <paramref name="vertices"/>, up to the most that its window allows, with a new
    /// vertex buffer that keeps the static vertices. The region needs no copy: every frame writes it anew. Grows
    /// <paramref name="kept"/>, the kept positions of the deformation, to the region's capacity in the same step, because
    /// the deform pass writes a kept position for every vertex of the region.
    /// </summary>
    public void ReserveDeformed(
        int vertices,
        KeptPositions? kept,
        CommandBuffer commandBuffer,
        BarrierBatch barriers,
        DeferredReleases releases,
        long frame
    )
    {
        int capacity = vertices > regionCapacity ? RegionCapacityFor(vertices, maxRegion) : regionCapacity;
        if (capacity > regionCapacity)
        {
            VertexBuffer = Replace(
                commandBuffer: commandBuffer,
                old: VertexBuffer,
                replacement: CreateVertexBuffer(vertexCapacity + (ulong)capacity),
                usedBytes: VertexCount * (ulong)Unsafe.SizeOf<GpuVertex>(),
                barriers: barriers,
                releases: releases,
                frame: frame
            );
            regionCapacity = capacity;
        }

        // In every frame, also one that keeps the region: a growth of the kept positions that no drawn frame copied yet
        // records its copy again.
        kept?.Reserve(
            vertices: regionCapacity,
            commandBuffer: commandBuffer,
            barriers: barriers,
            releases: releases,
            frame: frame
        );
    }

    private GpuBuffer Replace(
        CommandBuffer commandBuffer,
        GpuBuffer old,
        GpuBuffer replacement,
        ulong usedBytes,
        BarrierBatch barriers,
        DeferredReleases releases,
        long frame
    )
    {
        if (usedBytes > 0)
        {
            barriers.Buffer(old, BufferUse.TransferSource);
            barriers.Buffer(replacement, BufferUse.TransferDestination);
            barriers.Flush(device.Vk, commandBuffer);
            var copy = new BufferCopy(0, 0, usedBytes);
            device.Vk.CmdCopyBuffer(
                commandBuffer: commandBuffer,
                srcBuffer: old.Handle,
                dstBuffer: replacement.Handle,
                regionCount: 1,
                pRegions: &copy
            );
        }

        releases.Retire(old, frame);
        return replacement;
    }

    /// <summary>
    /// The usage by which the acceleration structures of the screen probes (issue #223) build from the buffers, on a device
    /// with ray queries, or none.
    /// </summary>
    private BufferUsageFlags RayInputUsage =>
        device.RayQuery ? BufferUsageFlags.AccelerationStructureBuildInputReadOnlyBitKhr : 0;

    private GpuBuffer CreateVertexBuffer(ulong vertices) =>
        GpuBuffer.Create(
            device: device,
            allocator: allocator,
            size: vertices * (ulong)Unsafe.SizeOf<GpuVertex>(),
            // Storage: the deform pass writes the region through a window of the buffer. The address: the screen probes'
            // ray hits read each mesh's corners through it (RayScenePass).
            usage: BufferUsageFlags.VertexBufferBit
                | BufferUsageFlags.StorageBufferBit
                | BufferUsageFlags.ShaderDeviceAddressBit
                | BufferUsageFlags.TransferDstBit
                | BufferUsageFlags.TransferSrcBit
                | RayInputUsage,
            memoryUsage: MemoryUsage.GpuOnly,
            name: "global vertices"
        );

    private GpuBuffer CreateIndexBuffer(ulong indices) =>
        GpuBuffer.Create(
            device: device,
            allocator: allocator,
            size: indices * sizeof(uint),
            // The address: the screen probes' ray hits read each mesh's triangles through it (RayScenePass).
            usage: BufferUsageFlags.IndexBufferBit
                | BufferUsageFlags.ShaderDeviceAddressBit
                | BufferUsageFlags.TransferDstBit
                | BufferUsageFlags.TransferSrcBit
                | RayInputUsage,
            memoryUsage: MemoryUsage.GpuOnly,
            name: "global indices"
        );

    public void Dispose()
    {
        VertexBuffer.Dispose();
        IndexBuffer.Dispose();
    }

    /// <summary>
    /// <paramref name="vertex"/> as the GPU gets it: its normal and the direction of its tangent at unit length, or zero
    /// when they have no direction. The shaders then never square a long normal past the float range, and give a zero
    /// normal a direction themselves (Shaders/vectors.glsl). The upload queue has refused a vertex with a number that is
    /// not finite.
    /// </summary>
    internal static Vertex Staged(in Vertex vertex)
    {
        Vector3 tangent = UnitOrZero(new(vertex.Tangent.X, vertex.Tangent.Y, vertex.Tangent.Z));
        return vertex with { Normal = UnitOrZero(vertex.Normal), Tangent = new(tangent, vertex.Tangent.W) };
    }

    /// <summary>The direction of <paramref name="v"/>, computed in doubles, so that no square of a part overflows or underflows.</summary>
    private static Vector3 UnitOrZero(Vector3 v)
    {
        double length = Math.Sqrt((double)v.X * v.X + (double)v.Y * v.Y + (double)v.Z * v.Z);
        return length > 0 ? new((float)(v.X / length), (float)(v.Y / length), (float)(v.Z / length)) : Vector3.Zero;
    }

    /// <summary>The bounding radius of a mesh around its origin.</summary>
    public static float Radius(ReadOnlySpan<Vertex> vertices)
    {
        float radiusSquared = 0f;
        foreach (ref readonly Vertex vertex in vertices)
            radiusSquared = MathF.Max(radiusSquared, Vector3.Dot(vertex.Position, vertex.Position));
        return MathF.Sqrt(radiusSquared);
    }
}
