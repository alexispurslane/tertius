using System.Numerics;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// Linear allocator over host-visible buffers for the uploads of one frame slot. It is reset only after the slot's
/// submission has signaled its fence, so the copies that read it are done: a drawn frame, or a submission of uploads
/// alone before one (issue #359). A submission that needs more space adds a buffer. The reset sizes the room for the next
/// submission (ARCHITECTURE.md, "GPU memory").
/// </summary>
internal sealed unsafe class StagingArena(VulkanDevice device, DeviceAllocator allocator, string name) : IDisposable
{
    private const ulong MinimumSize = 4ul << 20;

    /// <summary>The alignment of a slice unless its caller asks for another. Every upload of the renderer takes it.</summary>
    internal const ulong SliceAlignment = 16;

    /// <summary>The most room that a reset keeps: the largest buffer that shares a block of the allocator.</summary>
    private const ulong LargestKept = DeviceAllocator.BlockSize / 2;

    private readonly VulkanDevice device = device;
    private readonly DeviceAllocator allocator = allocator;
    private readonly string name = name;
    private readonly List<GpuBuffer> buffers = [];
    private ulong offset;
    private long lastReset = long.MinValue;

    /// <summary>The bytes of staging memory that the arena holds, in all of its buffers.</summary>
    public ulong Capacity
    {
        get
        {
            ulong total = 0;
            foreach (GpuBuffer buffer in buffers)
                total += buffer.Size;
            return total;
        }
    }

    /// <summary>
    /// The bytes that one buffer needs to hold every slice handed out since the last reset: each slice's size and the
    /// most padding that its alignment can put before it.
    /// </summary>
    public ulong Needed { get; private set; }

    /// <summary>Reserves <paramref name="size"/> bytes. Write them through <see cref="StagingSlice.Pointer"/> before submitting.</summary>
    public StagingSlice Allocate(ulong size, ulong alignment = SliceAlignment)
    {
        ArgumentOutOfRangeException.ThrowIfZero(size);
        GpuBuffer? current = buffers.Count > 0 ? buffers[^1] : null;
        ulong aligned = (offset + alignment - 1) & ~(alignment - 1);
        if (current != null && aligned + size > current.Size && Needed == 0)
        {
            // Nothing staged since the reset, so no recorded copy reads the buffer, and the slot's fence has signaled. A
            // first slice larger than the kept buffer replaces it, and the two never stand side by side (issue #359).
            foreach (GpuBuffer buffer in buffers)
                buffer.Dispose();
            buffers.Clear();
            current = null;
        }

        if (current == null || aligned + size > current.Size)
        {
            ulong capacity = Math.Max(MinimumSize, Math.Max(size, current == null ? 0 : current.Size * 2));
            current = GpuBuffer.Create(
                device: device,
                allocator: allocator,
                size: capacity,
                usage: BufferUsageFlags.TransferSrcBit,
                memoryUsage: MemoryUsage.Upload,
                name: $"{name} staging {buffers.Count}"
            );
            buffers.Add(current);
            aligned = 0;
        }

        offset = aligned + size;
        Needed += size + alignment - 1;
        return new(buffer: current, offset: aligned, pointer: current.Mapped + aligned, size: size);
    }

    /// <summary>
    /// Stages <paramref name="texels"/> and records their copy into level 0 and layer 0 of <paramref name="image"/>, which
    /// must be in the transfer destination layout. The texels are in memory order, top row first.
    /// </summary>
    public void CopyToImage(CommandBuffer commandBuffer, GpuImage image, ReadOnlySpan<byte> texels)
    {
        StagingSlice stage = Allocate((ulong)texels.Length);
        texels.CopyTo(stage.Bytes);
        var region = new BufferImageCopy
        {
            BufferOffset = stage.Offset,
            ImageSubresource = new(
                aspectMask: ImageAspectFlags.ColorBit,
                mipLevel: 0,
                baseArrayLayer: 0,
                layerCount: 1
            ),
            ImageExtent = new(image.Extent.Width, image.Extent.Height, 1),
        };
        device.Vk.CmdCopyBufferToImage(
            commandBuffer: commandBuffer,
            srcBuffer: stage.Buffer.Handle,
            dstImage: image.Handle,
            dstImageLayout: ImageLayout.TransferDstOptimal,
            regionCount: 1,
            pRegions: &region
        );
    }

    /// <summary>
    /// Starts over after the slot's submission number <paramref name="submission"/>, which must be complete, and keeps one
    /// buffer of the room that the submission needed, from 4 to 32 MiB (ARCHITECTURE.md, "GPU memory"). A second reset
    /// after the same submission changes nothing.
    /// </summary>
    public void Reset(long submission)
    {
        // The renderer collects a slot again after a capture or a skipped frame. The arena then already holds the room
        // for the next submission, and a second reset would size it for a submission that staged nothing.
        if (submission == lastReset)
            return;
        lastReset = submission;
        ulong room = Math.Clamp(BitOperations.RoundUpToPowerOf2(Needed), MinimumSize, LargestKept);
        bool holdsRoom = buffers is [{ Size: var size }] && size >= room;
        bool atMostFourRooms = buffers is [{ Size: var only }] && only / 4 <= room;
        // A single buffer larger than the kept room comes from one slice larger than it, such as a large texture of a
        // staged load (issue #359). It goes, as the buffers of a load of many slices do.
        bool sharesABlock = buffers is [{ Size: <= LargestKept }];
        bool keep = buffers is [] || (holdsRoom && atMostFourRooms && sharesABlock);
        if (!keep)
        {
            foreach (GpuBuffer buffer in buffers)
                buffer.Dispose();
            buffers.Clear();
            buffers.Add(
                GpuBuffer.Create(
                    device: device,
                    allocator: allocator,
                    size: room,
                    usage: BufferUsageFlags.TransferSrcBit,
                    memoryUsage: MemoryUsage.Upload,
                    name: $"{name} staging"
                )
            );
        }

        offset = 0;
        Needed = 0;
    }

    public void Dispose()
    {
        foreach (GpuBuffer buffer in buffers)
            buffer.Dispose();
        buffers.Clear();
    }
}

/// <summary>A reserved range of a staging buffer.</summary>
internal readonly unsafe struct StagingSlice(GpuBuffer buffer, ulong offset, byte* pointer, ulong size)
{
    public GpuBuffer Buffer { get; } = buffer;
    public ulong Offset { get; } = offset;
    public byte* Pointer { get; } = pointer;
    public ulong Size { get; } = size;

    public Span<byte> Bytes => new(Pointer, checked((int)Size));
}
