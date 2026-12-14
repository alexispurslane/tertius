using System.Runtime.CompilerServices;
using Silk.NET.Vulkan;
using Buffer = Silk.NET.Vulkan.Buffer;

namespace Tertius.Rendering;

/// <summary>A buffer and its memory. Host-visible buffers stay mapped.</summary>
internal sealed unsafe class GpuBuffer : IDisposable
{
    private readonly VulkanDevice device;
    private readonly DeviceAllocator allocator;
    private readonly MemoryAllocation memory;
    private bool disposed;

    private ResourceState state = ResourceState.Undefined;

    /// <summary>
    /// The last synchronized GPU use. See <see cref="BarrierBatch"/>. A frame's change waits for its submission in the
    /// device's <see cref="ResourceStateJournal"/>.
    /// </summary>
    public ResourceState State
    {
        get => state;
        set
        {
            device.States.Note(this, state);
            state = value;
        }
    }

    /// <summary>Puts back the state of the last submitted frame, for <see cref="ResourceStateJournal.Rollback"/>.</summary>
    internal void Restore(ResourceState before) => state = before;

    private GpuBuffer(
        VulkanDevice device,
        DeviceAllocator allocator,
        Buffer handle,
        MemoryAllocation memory,
        ulong size,
        string name,
        ulong address
    )
    {
        this.device = device;
        this.allocator = allocator;
        this.memory = memory;
        Handle = handle;
        Size = size;
        Name = name;
        Address = address;
    }

    public Buffer Handle { get; }

    /// <summary>
    /// The device address of the buffer's first byte, which a shader reads through, or 0 for a buffer made without
    /// <see cref="BufferUsageFlags.ShaderDeviceAddressBit"/>.
    /// </summary>
    public ulong Address { get; }
    public ulong Size { get; }
    public string Name { get; }

    /// <summary>The CPU address of the buffer's first byte, or null when it is not host-visible.</summary>
    public byte* Mapped => memory.Mapped;

    public static GpuBuffer Create(
        VulkanDevice device,
        DeviceAllocator allocator,
        ulong size,
        BufferUsageFlags usage,
        MemoryUsage memoryUsage,
        string name
    ) =>
        CreateCore(
            device: device,
            allocator: allocator,
            size: size,
            usage: usage,
            memoryUsage: memoryUsage,
            name: name,
            transient: false
        );

    /// <summary>
    /// Creates a short-lived buffer through <see cref="DeviceAllocator.AllocateTransient"/> so freeing it does not leave a
    /// new permanent block behind.
    /// </summary>
    public static GpuBuffer CreateTransient(
        VulkanDevice device,
        DeviceAllocator allocator,
        ulong size,
        BufferUsageFlags usage,
        MemoryUsage memoryUsage,
        string name
    ) =>
        CreateCore(
            device: device,
            allocator: allocator,
            size: size,
            usage: usage,
            memoryUsage: memoryUsage,
            name: name,
            transient: true
        );

    private static GpuBuffer CreateCore(
        VulkanDevice device,
        DeviceAllocator allocator,
        ulong size,
        BufferUsageFlags usage,
        MemoryUsage memoryUsage,
        string name,
        bool transient
    )
    {
        ArgumentOutOfRangeException.ThrowIfZero(size);
        var info = new BufferCreateInfo
        {
            SType = StructureType.BufferCreateInfo,
            Size = size,
            Usage = usage,
            SharingMode = SharingMode.Exclusive,
        };
        device
            .Vk.CreateBuffer(device: device.Device, pCreateInfo: &info, pAllocator: null, pBuffer: out Buffer buffer)
            .Check("vkCreateBuffer");
        try
        {
            device.Vk.GetBufferMemoryRequirements(device.Device, buffer, out MemoryRequirements requirements);
            MemoryAllocation memory = transient
                ? allocator.AllocateTransient(requirements: requirements, usage: memoryUsage, linear: true, name: name)
                : allocator.Allocate(requirements: requirements, usage: memoryUsage, linear: true, name: name);
            Result bind = device.Vk.BindBufferMemory(
                device: device.Device,
                buffer: buffer,
                memory: memory.Memory,
                memoryOffset: memory.Offset
            );
            if (bind != Result.Success)
            {
                allocator.Free(memory);
                bind.Check("vkBindBufferMemory");
            }

            device.SetName(ObjectType.Buffer, buffer.Handle, name);
            return new(
                device: device,
                allocator: allocator,
                handle: buffer,
                memory: memory,
                size: size,
                name: name,
                address: DeviceAddressOf(device, buffer, usage)
            );
        }
        catch
        {
            device.Vk.DestroyBuffer(device.Device, buffer, null);
            throw;
        }
    }

    private static ulong DeviceAddressOf(VulkanDevice device, Buffer buffer, BufferUsageFlags usage)
    {
        if ((usage & BufferUsageFlags.ShaderDeviceAddressBit) == 0)
            return 0;
        var addressInfo = new BufferDeviceAddressInfo
        {
            SType = StructureType.BufferDeviceAddressInfo,
            Buffer = buffer,
        };
        return device.Vk.GetBufferDeviceAddress(device.Device, &addressInfo);
    }

    /// <summary>The mapped contents as <paramref name="count"/> elements of <typeparamref name="T"/>.</summary>
    public Span<T> AsSpan<T>(int count)
        where T : unmanaged
    {
        if (memory.Mapped == null)
            throw new InvalidOperationException($"{Name} is not host-visible.");
        if ((ulong)count * (ulong)sizeof(T) > Size)
            throw new ArgumentOutOfRangeException(nameof(count));
        return new(memory.Mapped, count);
    }

    /// <summary>Copies <paramref name="data"/> into the mapped buffer at <paramref name="byteOffset"/>.</summary>
    public void Write<T>(ReadOnlySpan<T> data, ulong byteOffset = 0)
        where T : unmanaged
    {
        ulong bytes = (ulong)data.Length * (ulong)sizeof(T);
        if (memory.Mapped == null)
            throw new InvalidOperationException($"{Name} is not host-visible.");
        if (byteOffset + bytes > Size)
            throw new ArgumentOutOfRangeException(nameof(data));
        fixed (T* source = data)
        {
            Unsafe.CopyBlockUnaligned(memory.Mapped + byteOffset, source, (uint)bytes);
        }
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        device.Vk.DestroyBuffer(device.Device, Handle, null);
        allocator.Free(memory);
    }
}
