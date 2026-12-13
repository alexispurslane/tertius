using System.Numerics;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// Linear allocator over host-visible buffers for one frame in flight's uploads. It is reset only after that frame's
/// fence has signaled, so the copies that read it are done. When a frame needs more space, another buffer is added.
/// The reset leaves one buffer whose size follows what the finished frame staged (<see cref="Reset"/>), so the arena
/// keeps no room of a load after the frames that stage little (#8).
/// </summary>
internal sealed unsafe class StagingArena(VulkanDevice device, DeviceAllocator allocator, string name) : IDisposable
{
    private const ulong MinimumSize = 4ul << 20;

    private readonly VulkanDevice device = device;
    private readonly DeviceAllocator allocator = allocator;
    private readonly string name = name;
    private readonly List<GpuBuffer> buffers = [];
    private ulong offset;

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
    public StagingSlice Allocate(ulong size, ulong alignment = 16)
    {
        ArgumentOutOfRangeException.ThrowIfZero(size);
        GpuBuffer? current = buffers.Count > 0 ? buffers[^1] : null;
        ulong aligned = (offset + alignment - 1) & ~(alignment - 1);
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
    /// Starts over. The frame that used this arena must be complete. The arena then holds one buffer of the room that the
    /// finished frame needed (<see cref="Needed"/>), rounded up to a power of two and at least <see cref="MinimumSize"/>.
    /// It keeps the buffer that it holds when that is its only buffer and has at least that room and at most four times
    /// it, so frames that stage a little more or less make no new buffer. A frame that overflowed its buffer leaves one
    /// buffer that holds it again, and a load's buffer goes back after the first frame that stages less than a quarter of
    /// it. An arena without a buffer stays without one until a frame stages.
    /// </summary>
    public void Reset()
    {
        ulong room = Math.Max(MinimumSize, BitOperations.RoundUpToPowerOf2(Needed));
        bool keep = buffers is [] || (buffers is [{ Size: var size }] && size >= room && size / 4 <= room);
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
