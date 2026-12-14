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
/// only the static vertices. The meshes' places and the growths stand once a submission carries them
/// (<see cref="Submitted"/>), and a recording that throws drops them (<see cref="Threw"/>), so that its retry places its
/// meshes again (ARCHITECTURE.md, "A frame that throws").
/// </remarks>
internal sealed unsafe partial class GeometryStore : IDisposable
{
    private const ulong InitialVertices = 64 * 1024;
    private const ulong InitialIndices = 256 * 1024;

    /// <summary>
    /// The region's base and capacity are multiples of this many vertices: 3,072 bytes of 48-byte vertices, a multiple of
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
    private readonly GrowingBuffer vertexBuffer;
    private readonly GrowingBuffer indexBuffer;
    private ulong vertexCapacity;
    private ulong indexCapacity;
    private int regionCapacity;

    /// <summary>What the last submission left: the store's places, counts and capacities.</summary>
    private Places submitted;

    public GeometryStore(VulkanDevice device, DeviceAllocator allocator)
    {
        this.device = device;
        this.allocator = allocator;
        vertexCapacity = InitialVertices;
        indexCapacity = InitialIndices;
        maxStorageBufferRange = device.Properties.Limits.MaxStorageBufferRange;
        maxRegion = MaxRegion(maxStorageBufferRange);
        vertexBuffer = new(device, CreateVertexBuffer(vertexCapacity));
        indexBuffer = new(device, CreateIndexBuffer(indexCapacity));
        submitted = PlacesNow;
    }

    public GpuBuffer VertexBuffer => vertexBuffer.Current;
    public GpuBuffer IndexBuffer => indexBuffer.Current;

    /// <summary>Meshes on the GPU, indexed by <see cref="MeshId.Value"/>. <see cref="MeshId.None"/> has no entry.</summary>
    public ReadOnlySpan<MeshInfo> Meshes => CollectionsMarshal.AsSpan(meshes);

    public ulong VertexCount { get; private set; }

    public ulong IndexCount { get; private set; }

    /// <summary>The deform region: right after the static capacity, empty until <see cref="ReserveDeformed"/> or a growth in <see cref="Upload"/> grows it.</summary>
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
    /// mesh is readable when its index count is a multiple of 3, those indices lie
    /// inside <paramref name="indexBytes"/>, and its vertices lie inside <paramref name="vertexBytes"/>.
    /// </summary>
    internal static string? AddressProblem(in MeshInfo mesh, ulong indexBytes, ulong vertexBytes)
    {
        ulong indexLimit = indexBytes / sizeof(uint);
        if (IndexProblem(first: mesh.FirstIndex, count: mesh.IndexCount, indexLimit: indexLimit) is { } problem)
            return $"its {problem}";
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
    /// The device addresses of the first index of <paramref name="mesh"/> in <see cref="IndexBuffer"/> and of its first
    /// vertex in <see cref="VertexBuffer"/>, after verifying in every build that the mesh lies inside both buffers.
    /// </summary>
    public (ulong Indices, ulong Vertices) AddressesOf(in MeshInfo mesh)
    {
        if (AddressProblem(mesh: mesh, indexBytes: IndexBuffer.Size, vertexBytes: VertexBuffer.Size) is { } problem)
            throw new InvalidOperationException($"Mesh lies outside the geometry buffers: {problem}.");
        return (
            Indices: IndexBuffer.Address + mesh.FirstIndex * (ulong)sizeof(uint),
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
    /// Records the upload of queued meshes for the draws recorded after this call, and places each deforming mesh of
    /// <paramref name="deforms"/> in <paramref name="deformStore"/>. A growth also makes room for <paramref name="waiting"/>
    /// and, with <paramref name="reserveDeformCopies"/>, for one deformed copy of each deforming mesh (ARCHITECTURE.md,
    /// "GPU memory" and "Skinning and morph targets").
    /// </summary>
    public void Upload(
        CommandBuffer commandBuffer,
        List<(MeshId Id, StagedMesh Mesh)> pending,
        List<PackedDeform?> deforms,
        DeformStore deformStore,
        StagingArena staging,
        BarrierBatch barriers,
        DeferredReleases releases,
        long frame,
        QueuedGeometry waiting = default,
        bool reserveDeformCopies = false
    )
    {
        if (pending.Count == 0)
            return;
        ulong newVertices = 0,
            newIndices = 0;
        long newDeformVertices = 0;
        for (int i = 0; i < pending.Count; i++)
        {
            StagedMesh mesh = pending[i].Mesh;
            newVertices += (ulong)mesh.Vertices.Length * (ulong)RangesOf(mesh, deforms[i]);
            newIndices += (ulong)mesh.Data.Indices.Length;
            newDeformVertices += deforms[i]?.Deform.VertexCount ?? 0;
        }

        Grow(
            commandBuffer: commandBuffer,
            vertices: VertexCount + newVertices + (ulong)waiting.VertexSlots,
            indices: IndexCount + newIndices + (ulong)waiting.Indices,
            regionVertices: reserveDeformCopies
                ? UploadedDeformVertices() + newDeformVertices + waiting.DeformVertices
                : 0,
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

    /// <summary>The vertices of one deformed copy of each uploaded deforming mesh.</summary>
    private long UploadedDeformVertices()
    {
        long vertices = 0;
        foreach (MeshInfo mesh in meshes)
            vertices += mesh.Deform?.VertexCount ?? 0;
        return vertices;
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
            // The upload queue hands out dense ids under one lock and hands them over in order, so each id names the next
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
            MemoryMarshal
                .AsBytes(data.Indices.AsSpan())
                .CopyTo(new(indexStage.Pointer + indexCursor * sizeof(uint), data.Indices.Length * sizeof(uint)));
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
            indexCursor += (ulong)data.Indices.Length;
        }
    }

    /// <summary>
    /// Grows the static vertices to <paramref name="vertices"/> and the indices to <paramref name="indices"/>. A new vertex
    /// buffer also makes its deform region hold <paramref name="regionVertices"/>, so that a load replaces the vertex
    /// buffer once, and not again for the region in its first drawn frame (issue #388).
    /// </summary>
    private void Grow(
        CommandBuffer commandBuffer,
        ulong vertices,
        ulong indices,
        long regionVertices,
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
            int region =
                regionVertices > regionCapacity
                    ? RegionCapacityFor((int)Math.Min(regionVertices, maxRegion), maxRegion)
                    : regionCapacity;
            vertexBuffer.Grow(
                replacement: CreateVertexBuffer(capacity + (ulong)region),
                usedBytes: VertexCount * (ulong)Unsafe.SizeOf<GpuVertex>(),
                commandBuffer: commandBuffer,
                barriers: barriers,
                releases: releases,
                frame: frame
            );
            vertexCapacity = capacity;
            regionCapacity = region;
        }

        if (indices > indexCapacity)
        {
            ulong capacity = indexCapacity;
            while (capacity < indices)
                capacity *= 2;
            indexBuffer.Grow(
                replacement: CreateIndexBuffer(capacity),
                usedBytes: IndexCount * sizeof(uint),
                commandBuffer: commandBuffer,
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
            vertexBuffer.Grow(
                replacement: CreateVertexBuffer(vertexCapacity + (ulong)capacity),
                usedBytes: VertexCount * (ulong)Unsafe.SizeOf<GpuVertex>(),
                commandBuffer: commandBuffer,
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

    /// <summary>The store's places, counts and capacities as they are now.</summary>
    private Places PlacesNow =>
        new(
            Meshes: meshes.Count,
            Vertices: VertexCount,
            Indices: IndexCount,
            VertexCapacity: vertexCapacity,
            IndexCapacity: indexCapacity,
            RegionCapacity: regionCapacity
        );

    /// <summary>
    /// Commits the meshes' places and the growths that the submission of <paramref name="frame"/> carried. The rebases wait
    /// for <see cref="Drew"/>, because only a drawn frame records them.
    /// </summary>
    public void Submitted(DeferredReleases releases, long frame)
    {
        submitted = PlacesNow;
        vertexBuffer.Submitted(releases, frame);
        indexBuffer.Submitted(releases, frame);
    }

    /// <summary>
    /// Drops the meshes' places and the growths of a recording that threw before its submission, so the store holds what
    /// the last submission left. Replacement buffers retire after <paramref name="frame"/>. The rebases of the meshes that
    /// stay wait for the retry.
    /// </summary>
    public void Threw(DeferredReleases releases, long frame)
    {
        int kept = submitted.Meshes;
        meshes.RemoveRange(kept, meshes.Count - kept);
        DropAnchorsFrom(kept);
        VertexCount = submitted.Vertices;
        IndexCount = submitted.Indices;
        vertexCapacity = submitted.VertexCapacity;
        indexCapacity = submitted.IndexCapacity;
        regionCapacity = submitted.RegionCapacity;
        vertexBuffer.Threw(releases, frame);
        indexBuffer.Threw(releases, frame);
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

    /// <summary>Checks the invariants of its buffers (<see cref="GrowingBuffer.AssertInvariants"/>).</summary>
    public void AssertInvariants()
    {
        vertexBuffer.AssertInvariants();
        indexBuffer.AssertInvariants();
    }

    public void Dispose()
    {
        vertexBuffer.Dispose();
        indexBuffer.Dispose();
    }

    /// <summary>What a submission left: the meshes, the vertices and the indices placed, and the buffers' capacities.</summary>
    private readonly record struct Places(
        int Meshes,
        ulong Vertices,
        ulong Indices,
        ulong VertexCapacity,
        ulong IndexCapacity,
        int RegionCapacity
    );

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
