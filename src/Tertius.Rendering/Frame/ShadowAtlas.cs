using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// The local shadow atlas: one 2D array depth image of <see cref="Tiles"/> layers of <see cref="TileSize"/>² texels, one
/// tile per layer, in the cascades' format, with reversed depth cleared to 0, and its <see cref="Bounds"/>, derived from
/// each tile when <see cref="LocalShadowPass"/> draws it, and its <see cref="StaticImage"/>, the static depth of each tile
/// (#254). The frames in flight share all three, as they share the cascades. Its bindings and views: ARCHITECTURE.md,
/// "Local shadows".
/// </summary>
internal sealed unsafe class ShadowAtlas : IDisposable
{
    /// <summary>The binding of the atlas in the G-buffer set, partially bound: empty with <see cref="NoLocalShadows"/>.</summary>
    public const uint AtlasBinding = 8;

    /// <summary>The binding of <see cref="Bounds"/> in the G-buffer set, partially bound: empty with <see cref="NoLocalShadows"/>.</summary>
    public const uint BoundsBinding = 11;

    /// <summary>
    /// The format of <see cref="Bounds"/>: R the least reversed depth of a window, the farthest from the light, and G its
    /// greatest, the nearest.
    /// </summary>
    public const Format BoundsFormat = Format.R32G32Sfloat;

    /// <summary>The binding of the frame's tile views (<see cref="GpuShadowTile"/>) in the frame set, partially bound.</summary>
    public const uint TileViewsBinding = 15;

    private readonly VulkanDevice device;
    private readonly ImageView[] layerViews;
    private readonly ImageView[] staticLayerViews;

    /// <exception cref="ArgumentOutOfRangeException">Tiles is above the device's maxImageArrayLayers.</exception>
    public ShadowAtlas(
        VulkanDevice device,
        DeviceAllocator allocator,
        DescriptorLayouts layouts,
        LocalShadowAtlas setting
    )
    {
        this.device = device;
        uint maxLayers = device.Properties.Limits.MaxImageArrayLayers;
        if ((uint)setting.Tiles > maxLayers)
            throw new ArgumentOutOfRangeException(
                nameof(setting),
                $"LocalShadowAtlas.Tiles must be at most the device's maxImageArrayLayers, {maxLayers}, not {setting.Tiles}."
            );
        Tiles = setting.Tiles;
        TileSize = setting.TileSize;
        Format = ShadowMap.ChooseFormat(device);
        layerViews = new ImageView[Tiles];
        staticLayerViews = new ImageView[Tiles];
        Image = GpuImage.Create(
            device: device,
            allocator: allocator,
            extent: new((uint)TileSize, (uint)TileSize),
            format: Format,
            usage: ImageUsageFlags.DepthStencilAttachmentBit
                | ImageUsageFlags.SampledBit
                | ImageUsageFlags.TransferSrcBit
                | ImageUsageFlags.TransferDstBit,
            mipLevels: 1,
            name: "local shadow atlas",
            arrayLayers: (uint)Tiles,
            // The shaders declare an array, also for an atlas of one tile.
            arrayView: true
        );
        try
        {
            Bounds = GpuImage.Create(
                device: device,
                allocator: allocator,
                extent: new((uint)BoundsSize, (uint)BoundsSize),
                format: BoundsFormat,
                usage: ImageUsageFlags.StorageBit | ImageUsageFlags.SampledBit | ImageUsageFlags.TransferSrcBit,
                mipLevels: 1,
                name: "local shadow bounds",
                arrayLayers: (uint)Tiles,
                arrayView: true
            );
            StaticImage = GpuImage.Create(
                device: device,
                allocator: allocator,
                extent: new((uint)TileSize, (uint)TileSize),
                format: Format,
                usage: ImageUsageFlags.DepthStencilAttachmentBit | ImageUsageFlags.TransferSrcBit,
                mipLevels: 1,
                name: "local shadow static depths",
                arrayLayers: (uint)Tiles
            );
            for (int i = 0; i < layerViews.Length; i++)
            {
                layerViews[i] = Image.CreateLayerView((uint)i);
                staticLayerViews[i] = StaticImage.CreateLayerView((uint)i);
            }
            BoundsSet = layouts.AllocateShadowBoundsSet();
            layouts.WriteImage(set: BoundsSet, binding: 0, arrayElement: 0, image: Image);
            layouts.WriteStorageImage(set: BoundsSet, binding: 1, image: Bounds);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>The layers of the atlas: the budget of tiles.</summary>
    public int Tiles { get; }

    /// <summary>The side of every tile in texels.</summary>
    public int TileSize { get; }

    /// <summary>The side of every layer of <see cref="Bounds"/> in texels: one texel per two of the tile's.</summary>
    public int BoundsSize => TileSize / 2;

    public Format Format { get; }

    /// <summary>The array image. Its default view spans every tile.</summary>
    public GpuImage Image { get; }

    /// <summary>
    /// The bounds of every tile, <see cref="BoundsSize"/>² texels, one layer per tile: texel k holds the least (R) and the
    /// greatest (G) reversed depth, the farthest from the light and the nearest, of the tile's texels 2k to 2k + 5 along
    /// each axis, clamped to the tile (Shaders/shadow_bounds.comp).
    /// A layer's bounds are those of the tile that the layer held when <see cref="LocalShadowPass"/> last drew it.
    /// </summary>
    public GpuImage Bounds { get; }

    /// <summary>
    /// The static depth of every tile, one layer per tile, in the atlas's format: the depth of only the casters that were
    /// still when <see cref="LocalShadowPass"/> last drew it (<see cref="ShadowTiles"/>). A drawn tile starts as a copy of
    /// its static depth. Nothing samples it.
    /// </summary>
    public GpuImage StaticImage { get; }

    /// <summary>The set of <see cref="DescriptorLayouts.ShadowBoundsLayout"/>: the atlas and <see cref="Bounds"/>.</summary>
    public DescriptorSet BoundsSet { get; }

    /// <summary>
    /// Declares that the next pass samples the tiles in <paramref name="use"/>: the atlas and its bounds, which every tile
    /// lookup reads first (tileLitFraction in Shaders/shadows.glsl).
    /// </summary>
    public void DeclareSampled(BarrierBatch barriers, ImageUse use)
    {
        barriers.Image(Image, use);
        barriers.Image(Bounds, use);
    }

    /// <summary>The view of one tile's layer, for rendering into it.</summary>
    public ImageView LayerView(int layer) => layerViews[layer];

    /// <summary>The view of one tile's layer of <see cref="StaticImage"/>, for rendering into it.</summary>
    public ImageView StaticLayerView(int layer) => staticLayerViews[layer];

    public void Dispose()
    {
        foreach (ImageView view in layerViews.Concat(staticLayerViews))
            if (view.Handle != 0)
                device.Vk.DestroyImageView(device.Device, view, null);
        Array.Clear(layerViews);
        Array.Clear(staticLayerViews);
        // A constructor that failed disposes before it created the bounds or the static depths.
        StaticImage?.Dispose();
        Bounds?.Dispose();
        Image.Dispose();
    }
}
