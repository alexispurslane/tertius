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
internal sealed unsafe class GeometryStore : IDisposable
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
    /// Why a shader cannot read <paramref name="mesh"/> through the geometry buffers' addresses, or null when it can. The
    /// light volume's capture reads each drawn mesh's triangles and corners through them (volume_surface.vert), and a
    /// read through an address has no bounds check: a wrong range reads other memory, and no validation message names
    /// it. A mesh is readable when its index count is a multiple of 3, its indices lie inside the first
    /// <paramref name="indexBytes"/> bytes of the index buffer, and <paramref name="vertexCount"/> vertices from its
    /// vertex offset lie inside the first <paramref name="vertexBytes"/> bytes of the vertex buffer.
    /// </summary>
    /// <param name="vertexCount">
    /// The vertices that a reader may read from the mesh's vertex offset: the mesh's own count at its upload, where every
    /// index is below it, and 1 at a draw, which knows only the offset that it hands the GPU.
    /// </param>
    internal static string? AddressProblem(in MeshInfo mesh, ulong vertexCount, ulong indexBytes, ulong vertexBytes)
    {
        if (mesh.IndexCount % 3 != 0)
            return $"its {mesh.IndexCount} indices are not whole triangles";
        ulong lastIndex = (ulong)mesh.FirstIndex + mesh.IndexCount;
        if (lastIndex * sizeof(uint) > indexBytes)
            return $"its indices end at {lastIndex}, past the {indexBytes / sizeof(uint)} of the index buffer";
        ulong vertexSize = (ulong)Unsafe.SizeOf<GpuVertex>();
        if (mesh.VertexOffset < 0 || ((ulong)mesh.VertexOffset + vertexCount) * vertexSize > vertexBytes)
            return $"its {vertexCount} vertices from {mesh.VertexOffset} pass the {vertexBytes / vertexSize} of the vertex buffer";
        return null;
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
        foreach ((_, StagedMesh mesh) in pending)
        {
            newVertices += (ulong)mesh.Vertices.Length;
            newIndices += (ulong)mesh.Data.Indices.Length;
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
            staged
                .Vertices.AsSpan()
                .CopyTo(new Span<GpuVertex>((GpuVertex*)vertexStage.Pointer + vertexCursor, staged.Vertices.Length));
            MemoryMarshal
                .AsBytes(data.Indices.AsSpan())
                .CopyTo(new(indexStage.Pointer + indexCursor * sizeof(uint), data.Indices.Length * sizeof(uint)));
            var info = new MeshInfo(
                FirstIndex: (uint)(IndexCount + indexCursor),
                IndexCount: (uint)data.Indices.Length,
                VertexOffset: checked((int)(VertexCount + vertexCursor)),
                Radius: Radius(data.Vertices),
                Deform: deforms[mesh] is { } packed ? deformStore.Add(packed) : null,
                Closed: staged.Closed
            );
            // Upload grew both buffers for every pending mesh, and the upload queue let in only whole triangles whose
            // indices name the mesh's own vertices, so a problem here is a fault of the store. The guard runs in every
            // build, because the light volume's capture reads the mesh through the buffers' addresses, unchecked.
            if (
                AddressProblem(
                    mesh: info,
                    vertexCount: (ulong)data.Vertices.Length,
                    indexBytes: indexCapacity * sizeof(uint),
                    vertexBytes: vertexCapacity * (ulong)Unsafe.SizeOf<GpuVertex>()
                ) is
                { } problem
            )
                throw new InvalidOperationException($"Mesh {id.Value} lies outside the geometry buffers: {problem}.");
            meshes.Add(info);
            vertexCursor += (ulong)data.Vertices.Length;
            indexCursor += (ulong)data.Indices.Length;
        }
    }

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

    private GpuBuffer CreateVertexBuffer(ulong vertices) =>
        GpuBuffer.Create(
            device: device,
            allocator: allocator,
            size: vertices * (ulong)Unsafe.SizeOf<GpuVertex>(),
            // Storage: the deform pass writes the region through a window of the buffer. The address: the light volume's
            // capture reads each drawn mesh's corners through it (volume_surface.vert).
            usage: BufferUsageFlags.VertexBufferBit
                | BufferUsageFlags.StorageBufferBit
                | BufferUsageFlags.ShaderDeviceAddressBit
                | BufferUsageFlags.TransferDstBit
                | BufferUsageFlags.TransferSrcBit,
            memoryUsage: MemoryUsage.GpuOnly,
            name: "global vertices"
        );

    private GpuBuffer CreateIndexBuffer(ulong indices) =>
        GpuBuffer.Create(
            device: device,
            allocator: allocator,
            size: indices * sizeof(uint),
            // The address: the light volume's capture reads each drawn mesh's triangles through it (volume_surface.vert).
            usage: BufferUsageFlags.IndexBufferBit
                | BufferUsageFlags.ShaderDeviceAddressBit
                | BufferUsageFlags.TransferDstBit
                | BufferUsageFlags.TransferSrcBit,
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
