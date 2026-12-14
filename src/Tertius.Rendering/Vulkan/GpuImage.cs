using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// A 2D image, a 2D array image or a cube array image, with one view over all its mip levels and layers (a 2D array view
/// when it has more than one layer, a cube array view for a cube array). Swapchain images are wrapped without owning
/// memory.
/// </summary>
internal sealed unsafe class GpuImage : IDisposable
{
    private readonly VulkanDevice device;

    // The allocator of the image's memory, or null for an image that the GpuImage does not own, such as a swapchain image.
    private readonly DeviceAllocator? allocator;
    private readonly MemoryAllocation memory;
    private bool disposed;

    private ResourceState state;

    /// <summary>
    /// The layout and last synchronized use of every mip level and layer. See <see cref="BarrierBatch"/>. A frame's
    /// change waits for its submission in the device's <see cref="ResourceStateJournal"/>.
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

    private GpuImage(
        VulkanDevice device,
        DeviceAllocator? allocator,
        MemoryAllocation memory,
        Image image,
        ImageView view,
        Format format,
        Extent2D extent,
        uint mipLevels,
        uint arrayLayers,
        ImageAspectFlags aspect,
        string name
    )
    {
        this.device = device;
        this.allocator = allocator;
        this.memory = memory;
        Handle = image;
        View = view;
        Format = format;
        Extent = extent;
        MipLevels = mipLevels;
        ArrayLayers = arrayLayers;
        Aspect = aspect;
        Name = name;
        state = ResourceState.Undefined;
    }

    /// <summary>Puts back the state of the last submitted frame, for <see cref="ResourceStateJournal.Rollback"/>.</summary>
    internal void Restore(ResourceState before) => state = before;

    public Image Handle { get; }
    public ImageView View { get; }
    public Format Format { get; }
    public Extent2D Extent { get; }
    public uint MipLevels { get; }
    public uint ArrayLayers { get; }
    public ImageAspectFlags Aspect { get; }
    public string Name { get; }

    /// <summary>
    /// Creates an image with its own memory. Its view is a 2D array view when it has more than one layer or when
    /// <paramref name="arrayView"/> is set, so shaders that declare an array can read a single-layer image too. With
    /// <paramref name="cubeArray"/>, the image is cube-compatible with square layers, six for each cube, and its view is a
    /// cube array, which needs the device feature imageCubeArray. With
    /// <paramref name="mutableFormat"/>, <see cref="CreateFormatView"/> can view it in another format of its class.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="cubeArray"/> is set for an image whose layers are not square or not a multiple of six.
    /// </exception>
    public static GpuImage Create(
        VulkanDevice device,
        DeviceAllocator allocator,
        Extent2D extent,
        Format format,
        ImageUsageFlags usage,
        uint mipLevels,
        string name,
        uint arrayLayers = 1,
        bool arrayView = false,
        bool cubeArray = false,
        bool mutableFormat = false
    )
    {
        CheckShape(extent: extent, arrayLayers: arrayLayers, cubeArray: cubeArray);
        ImageAspectFlags aspect = IsDepth(format) ? ImageAspectFlags.DepthBit : ImageAspectFlags.ColorBit;
        ImageCreateFlags flags =
            (cubeArray ? ImageCreateFlags.CreateCubeCompatibleBit : 0)
            | (mutableFormat ? ImageCreateFlags.CreateMutableFormatBit : 0);
        Image image = CreateHandle(
            device: device,
            extent: extent,
            format: format,
            usage: usage,
            mipLevels: mipLevels,
            arrayLayers: arrayLayers,
            flags: flags
        );
        MemoryAllocation memory = default;
        bool allocated = false;
        try
        {
            memory = BindMemory(device: device, allocator: allocator, image: image, name: name);
            allocated = true;
            ImageViewType viewType = ViewTypeOf(cubeArray: cubeArray, arrayed: arrayLayers > 1 || arrayView);
            ImageView view = CreateView(
                device: device,
                image: image,
                format: format,
                aspect: aspect,
                type: viewType,
                baseMip: 0,
                mipLevels: mipLevels,
                baseLayer: 0,
                layers: arrayLayers
            );
            device.SetName(ObjectType.Image, image.Handle, name);
            device.SetName(ObjectType.ImageView, view.Handle, name);
            return new(
                device: device,
                allocator: allocator,
                memory: memory,
                image: image,
                view: view,
                format: format,
                extent: extent,
                mipLevels: mipLevels,
                arrayLayers: arrayLayers,
                aspect: aspect,
                name: name
            );
        }
        catch
        {
            if (allocated)
                allocator.Free(memory);
            device.Vk.DestroyImage(device.Device, image, null);
            throw;
        }
    }

    /// <exception cref="ArgumentException">
    /// <paramref name="cubeArray"/> is set for an image whose layers are not square or not a multiple of six.
    /// </exception>
    private static void CheckShape(Extent2D extent, uint arrayLayers, bool cubeArray)
    {
        if (extent.Width == 0 || extent.Height == 0)
            throw new ArgumentOutOfRangeException(nameof(extent), "Images must be at least 1x1.");
        ArgumentOutOfRangeException.ThrowIfZero(arrayLayers);
        bool cubesShaped = arrayLayers % 6 == 0 && extent.Width == extent.Height;
        if (cubeArray && !cubesShaped)
            throw new ArgumentException(
                $"A cube array has square layers, six per cube, not {arrayLayers} of {extent.Width}×{extent.Height}."
            );
    }

    /// <summary>Allocates the GPU memory of <paramref name="image"/> and binds it. Frees the memory if the bind fails.</summary>
    private static MemoryAllocation BindMemory(VulkanDevice device, DeviceAllocator allocator, Image image, string name)
    {
        device.Vk.GetImageMemoryRequirements(device.Device, image, out MemoryRequirements requirements);
        MemoryAllocation memory = allocator.Allocate(
            requirements: requirements,
            usage: MemoryUsage.GpuOnly,
            linear: false,
            name: name
        );
        try
        {
            device
                .Vk.BindImageMemory(
                    device: device.Device,
                    image: image,
                    memory: memory.Memory,
                    memoryOffset: memory.Offset
                )
                .Check("vkBindImageMemory");
            return memory;
        }
        catch
        {
            allocator.Free(memory);
            throw;
        }
    }

    /// <summary>A 2D image with optimal tiling and no memory yet.</summary>
    private static Image CreateHandle(
        VulkanDevice device,
        Extent2D extent,
        Format format,
        ImageUsageFlags usage,
        uint mipLevels,
        uint arrayLayers,
        ImageCreateFlags flags
    )
    {
        var info = new ImageCreateInfo
        {
            SType = StructureType.ImageCreateInfo,
            Flags = flags,
            ImageType = ImageType.Type2D,
            Format = format,
            Extent = new(extent.Width, extent.Height, 1),
            MipLevels = mipLevels,
            ArrayLayers = arrayLayers,
            Samples = SampleCountFlags.Count1Bit,
            Tiling = ImageTiling.Optimal,
            Usage = usage,
            SharingMode = SharingMode.Exclusive,
            InitialLayout = ImageLayout.Undefined,
        };
        device
            .Vk.CreateImage(device: device.Device, pCreateInfo: &info, pAllocator: null, pImage: out Image image)
            .Check("vkCreateImage");
        return image;
    }

    /// <summary>Wraps an image owned by someone else, such as a swapchain image. Only the view is destroyed on dispose.</summary>
    public static GpuImage Wrap(VulkanDevice device, Image image, Format format, Extent2D extent, string name)
    {
        ImageView view = CreateView(
            device: device,
            image: image,
            format: format,
            aspect: ImageAspectFlags.ColorBit,
            type: ImageViewType.Type2D,
            baseMip: 0,
            mipLevels: 1,
            baseLayer: 0,
            layers: 1
        );
        device.SetName(ObjectType.ImageView, view.Handle, name);
        return new(
            device: device,
            allocator: null,
            memory: default,
            image: image,
            view: view,
            format: format,
            extent: extent,
            mipLevels: 1,
            arrayLayers: 1,
            aspect: ImageAspectFlags.ColorBit,
            name: name
        );
    }

    /// <summary>
    /// A 2D view of one layer and mip level, for example to render into one layer of an array. The caller destroys it
    /// before the image.
    /// </summary>
    public ImageView CreateLayerView(uint layer, uint mipLevel = 0)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(layer, ArrayLayers);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(mipLevel, MipLevels);
        ImageView view = CreateView(
            device: device,
            image: Handle,
            format: Format,
            aspect: Aspect,
            type: ImageViewType.Type2D,
            baseMip: mipLevel,
            mipLevels: 1,
            baseLayer: layer,
            layers: 1
        );
        device.SetName(ObjectType.ImageView, view.Handle, $"{Name} layer {layer}");
        return view;
    }

    /// <summary>
    /// A 2D array view of every layer at one mip level, for example to write one level of a cube as a storage image. The
    /// caller destroys it before the image.
    /// </summary>
    public ImageView CreateLevelView(uint mipLevel)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(mipLevel, MipLevels);
        ImageView view = CreateView(
            device: device,
            image: Handle,
            format: Format,
            aspect: Aspect,
            type: ImageViewType.Type2DArray,
            baseMip: mipLevel,
            mipLevels: 1,
            baseLayer: 0,
            layers: ArrayLayers
        );
        device.SetName(ObjectType.ImageView, view.Handle, $"{Name} level {mipLevel}");
        return view;
    }

    /// <summary>The type of an image's own view: a cube array, a 2D array, or a plain 2D view.</summary>
    private static ImageViewType ViewTypeOf(bool cubeArray, bool arrayed)
    {
        if (cubeArray)
            return ImageViewType.TypeCubeArray;
        return arrayed ? ImageViewType.Type2DArray : ImageViewType.Type2D;
    }

    /// <summary>
    /// A 2D view of level 0 and layer 0 in another format of the same class, such as the UNORM twin of an sRGB image.
    /// The image must have been created with a mutable format. The caller destroys the view before the image.
    /// </summary>
    public ImageView CreateFormatView(Format format)
    {
        ImageView view = CreateView(
            device: device,
            image: Handle,
            format: format,
            aspect: Aspect,
            type: ImageViewType.Type2D,
            baseMip: 0,
            mipLevels: 1,
            baseLayer: 0,
            layers: 1
        );
        device.SetName(ObjectType.ImageView, view.Handle, $"{Name} as {format}");
        return view;
    }

    public static bool IsDepth(Format format) =>
        format
            is Format.D32Sfloat
                or Format.D16Unorm
                or Format.D24UnormS8Uint
                or Format.D32SfloatS8Uint
                or Format.X8D24UnormPack32;

    private static ImageView CreateView(
        VulkanDevice device,
        Image image,
        Format format,
        ImageAspectFlags aspect,
        ImageViewType type,
        uint baseMip,
        uint mipLevels,
        uint baseLayer,
        uint layers
    )
    {
        var info = new ImageViewCreateInfo
        {
            SType = StructureType.ImageViewCreateInfo,
            Image = image,
            ViewType = type,
            Format = format,
            SubresourceRange = new(
                aspectMask: aspect,
                baseMipLevel: baseMip,
                levelCount: mipLevels,
                baseArrayLayer: baseLayer,
                layerCount: layers
            ),
        };
        device
            .Vk.CreateImageView(device: device.Device, pCreateInfo: &info, pAllocator: null, pView: out ImageView view)
            .Check("vkCreateImageView");
        return view;
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        device.Vk.DestroyImageView(device.Device, View, null);
        if (allocator is not null)
        {
            device.Vk.DestroyImage(device.Device, Handle, null);
            allocator.Free(memory);
        }
    }
}
