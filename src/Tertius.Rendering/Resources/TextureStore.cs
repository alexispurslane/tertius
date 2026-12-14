using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// Every material texture, in one bindless array of sampled images (set 1). The first <see cref="BuiltInCount"/>
/// slots hold the defaults that a material's <see cref="TextureId.None"/> base color and metallic-roughness maps
/// resolve to. Texture n from <see cref="VulkanRenderer.CreateTexture"/> lives in slot n + <see cref="BuiltInCount"/>,
/// so no <see cref="TextureId"/> names a built-in. A texture holds the levels of its <see cref="TextureData"/>, in RGBA8,
/// BC7 or BC5 (ARCHITECTURE.md, "Material textures"). An RGBA8 texture of one level gets a full mip chain made with
/// blits when the format allows linear blits. The slots stand once a submission carries their copies
/// (<see cref="Submitted"/>), and a recording that throws drops them (<see cref="Threw"/>). It keeps their images, which
/// its retry fills again, so that no descriptor names a destroyed image (ARCHITECTURE.md, "A frame that throws").
/// </summary>
/// <remarks>
/// Invariants, checked by <see cref="AssertInvariants"/>:
/// <list type="bullet">
/// <item>The slots that the last submission left are at most <see cref="Count"/>.</item>
/// <item><see cref="Count"/> is at most the count of images, and slot n holds image n.</item>
/// </list>
/// </remarks>
internal sealed unsafe class TextureStore : IDisposable
{
    /// <summary>The size of the bindless array. The descriptor binding has a variable count of this many.</summary>
    public const int Capacity = 4096;

    /// <summary>The slot of opaque white in sRGB: the default base color map.</summary>
    public const int White = 0;

    /// <summary>The slot of opaque white in UNORM: the default metallic-roughness map, which leaves both factors as they are.</summary>
    public const int DefaultMetallicRoughness = 1;

    /// <summary>The slots the built-in defaults take, before the first texture that the renderer hands out.</summary>
    public const int BuiltInCount = 2;

    /// <summary>The most textures that <see cref="VulkanRenderer.CreateTexture"/> can create.</summary>
    public const int UserCapacity = Capacity - BuiltInCount;

    private readonly VulkanDevice device;
    private readonly DeviceAllocator allocator;

    // The image of each slot, also of a slot that a thrown recording made and its retry fills again.
    private readonly List<GpuImage> images = [];

    // The slots that the last submission left.
    private int submittedCount;

    public TextureStore(VulkanDevice device, DeviceAllocator allocator)
    {
        this.device = device;
        this.allocator = allocator;
        float anisotropy = MathF.Min(16f, device.Properties.Limits.MaxSamplerAnisotropy);
        var info = new SamplerCreateInfo
        {
            SType = StructureType.SamplerCreateInfo,
            MagFilter = Filter.Linear,
            MinFilter = Filter.Linear,
            MipmapMode = SamplerMipmapMode.Linear,
            AddressModeU = SamplerAddressMode.Repeat,
            AddressModeV = SamplerAddressMode.Repeat,
            AddressModeW = SamplerAddressMode.Repeat,
            AnisotropyEnable = anisotropy > 1f,
            MaxAnisotropy = anisotropy,
            MinLod = 0f,
            MaxLod = Vk.LodClampNone,
        };
        MaterialSampler = device.Objects.Sampler(info, "material sampler");
    }

    /// <summary>Linear filtering, repeat addressing, trilinear mips and up to 16x anisotropy.</summary>
    public Sampler MaterialSampler { get; }

    /// <summary>
    /// Slots on the GPU once the recordings so far are submitted, the built-in defaults included. The bindless array is
    /// valid for slots below this.
    /// </summary>
    public int Count { get; private set; }

    /// <summary>Textures from <see cref="VulkanRenderer.CreateTexture"/> on the GPU.</summary>
    public int UserCount => Math.Max(Count - BuiltInCount, 0);

    public GpuImage this[int slot] => images[slot];

    /// <summary>The bindless slot of a texture that the renderer handed out.</summary>
    public static int Slot(TextureId texture) => texture.Value + BuiltInCount;

    /// <summary>
    /// The bindless slot for a material's texture: <paramref name="fallback"/>, a built-in default, for
    /// <see cref="TextureId.None"/>, and the texture's own slot otherwise. The upload queue has already rejected ids
    /// it did not hand out, and it queues a texture no later than the materials that use it.
    /// </summary>
    public static uint Resolve(TextureId texture, int fallback) =>
        texture.IsNone ? (uint)fallback : (uint)Slot(texture);

    /// <summary>Records the upload of queued textures, creating the built-in defaults on the first call.</summary>
    public void Upload(
        CommandBuffer commandBuffer,
        List<(TextureId Id, TextureData Data)> pending,
        StagingArena staging,
        BarrierBatch barriers
    )
    {
        if (Count == 0)
        {
            // In slot order: White, DefaultMetallicRoughness. A normal map has no default (GpuMaterial.NoMap).
            Add(
                commandBuffer: commandBuffer,
                data: new(Width: 1, Height: 1, Texels: [255, 255, 255, 255], Format: TextureFormat.Rgba8Srgb),
                name: "default white",
                staging: staging,
                barriers: barriers
            );
            Add(
                commandBuffer: commandBuffer,
                data: new(Width: 1, Height: 1, Texels: [255, 255, 255, 255], Format: TextureFormat.Rgba8Unorm),
                name: "default metallic-roughness",
                staging: staging,
                barriers: barriers
            );
        }

        foreach ((TextureId id, TextureData data) in pending)
        {
            // The upload queue hands out dense ids under one lock and hands them over in order, so each id names the next
            // slot. If that broke, a material would sample another texture.
            Contract.Assert(Slot(id) == Count);
            Add(
                commandBuffer: commandBuffer,
                data: data,
                name: $"texture {id.Value}",
                staging: staging,
                barriers: barriers
            );
        }
    }

    /// <summary>
    /// Records the copy of <paramref name="data"/> into the next slot. The slot's image is the one that a thrown recording
    /// made for the same texture, or a new one.
    /// </summary>
    private void Add(
        CommandBuffer commandBuffer,
        TextureData data,
        string name,
        StagingArena staging,
        BarrierBatch barriers
    )
    {
        Format format = FormatOf(data);
        // An RGBA8 texture of one level gets the rest of its chain by blits, where its format allows linear blits. A
        // block format cannot be a blit's destination, so its texture brings every level that it has.
        FormatFeatureFlags features = device.FormatProperties(format).OptimalTilingFeatures;
        const FormatFeatureFlags blitFeatures =
            FormatFeatureFlags.BlitSrcBit
            | FormatFeatureFlags.BlitDstBit
            | FormatFeatureFlags.SampledImageFilterLinearBit;
        bool blits =
            !TextureData.IsBlockCompressed(data.Format)
            && data.Levels == 1
            && (features & blitFeatures) == blitFeatures;
        uint levels = blits ? (uint)TextureData.FullChain(data.Width, data.Height) : (uint)data.Levels;
        GpuImage image = ImageOfNextSlot(data: data, format: format, levels: levels, name: name);
        Count++;

        StagingSlice stage = staging.Allocate((ulong)data.Texels.Length);
        data.Texels.CopyTo(stage.Bytes);
        CopyLevels(
            commandBuffer: commandBuffer,
            image: image,
            data: data,
            levels: levels,
            stage: stage,
            barriers: barriers
        );
        if (blits)
            BlitMipChain(commandBuffer: commandBuffer, image: image, levels: levels, barriers: barriers);
        ReturnToShaders(commandBuffer: commandBuffer, image: image, levels: levels, blitted: blits, barriers: barriers);
    }

    /// <summary>
    /// The image of slot <see cref="Count"/>: the one that a thrown recording made, whose retry places the same texture
    /// there, or a new one.
    /// </summary>
    private GpuImage ImageOfNextSlot(TextureData data, Format format, uint levels, string name)
    {
        if (Count < images.Count)
        {
            GpuImage made = images[Count];
            Contract.Assert(made.Format == format && made.MipLevels == levels);
            Contract.Assert(made.Extent.Width == (uint)data.Width && made.Extent.Height == (uint)data.Height);
            return made;
        }

        var image = GpuImage.Create(
            device: device,
            allocator: allocator,
            extent: new((uint)data.Width, (uint)data.Height),
            format: format,
            usage: ImageUsageFlags.SampledBit | ImageUsageFlags.TransferDstBit | ImageUsageFlags.TransferSrcBit,
            mipLevels: levels,
            name: name
        );
        images.Add(image);
        return image;
    }

    /// <summary>Commits the slots whose copies the submission just carried.</summary>
    public void Submitted() => submittedCount = Count;

    /// <summary>Drops the slots of a recording that threw before its submission, and keeps their images for its retry.</summary>
    public void Threw() => Count = submittedCount;

    /// <summary>Checks the invariants of the class remarks. A failure is a bug of the store.</summary>
    public void AssertInvariants() => Contract.Invariant(submittedCount <= Count && Count <= images.Count);

    /// <summary>The Vulkan format of <paramref name="data"/>'s format and color space.</summary>
    internal static Format FormatOf(TextureData data) =>
        data.Format switch
        {
            TextureFormat.Rgba8Srgb => Format.R8G8B8A8Srgb,
            TextureFormat.Rgba8Unorm => Format.R8G8B8A8Unorm,
            TextureFormat.Bc7Srgb => Format.BC7SrgbBlock,
            TextureFormat.Bc7Unorm => Format.BC7UnormBlock,
            TextureFormat.Bc5Unorm => Format.BC5UnormBlock,
        };

    /// <summary>
    /// Copies the levels that <paramref name="data"/> holds from <paramref name="stage"/> into <paramref name="image"/>,
    /// after a barrier that makes all its <paramref name="levels"/> transfer destinations.
    /// </summary>
    private void CopyLevels(
        CommandBuffer commandBuffer,
        GpuImage image,
        TextureData data,
        uint levels,
        StagingSlice stage,
        BarrierBatch barriers
    )
    {
        Vk vk = device.Vk;
        barriers.ImageLevels(
            image: image,
            baseMip: 0,
            mipCount: levels,
            oldLayout: ImageLayout.Undefined,
            newLayout: ImageLayout.TransferDstOptimal,
            srcStages: PipelineStageFlags2.None,
            srcAccess: AccessFlags2.None,
            dstStages: PipelineStageFlags2.AllTransferBit,
            dstAccess: AccessFlags2.TransferWriteBit
        );
        barriers.Flush(vk, commandBuffer);
        // The levels lie one after another. A block level's extent is its own size in texels, which the last blocks of
        // a row or a column reach past, as Vulkan allows at the edge of a level.
        Span<BufferImageCopy> regions = stackalloc BufferImageCopy[data.Levels];
        ulong offset = stage.Offset;
        for (int level = 0; level < data.Levels; level++)
        {
            int width = Math.Max(1, data.Width >> level),
                height = Math.Max(1, data.Height >> level);
            regions[level] = new BufferImageCopy
            {
                BufferOffset = offset,
                ImageSubresource = new(
                    aspectMask: ImageAspectFlags.ColorBit,
                    mipLevel: (uint)level,
                    baseArrayLayer: 0,
                    layerCount: 1
                ),
                ImageExtent = new((uint)width, (uint)height, 1),
            };
            offset += (ulong)TextureData.LevelBytes(format: data.Format, width: width, height: height);
        }

        vk.CmdCopyBufferToImage(
            commandBuffer: commandBuffer,
            srcBuffer: stage.Buffer.Handle,
            dstImage: image.Handle,
            dstImageLayout: ImageLayout.TransferDstOptimal,
            regionCount: (uint)regions.Length,
            pRegions: regions
        );
    }

    /// <summary>Blits each level of <paramref name="image"/> below level 0 from the one above it.</summary>
    private void BlitMipChain(CommandBuffer commandBuffer, GpuImage image, uint levels, BarrierBatch barriers)
    {
        Vk vk = device.Vk;
        // Each level is blitted from the one above it, which first becomes a transfer source.
        int width = (int)image.Extent.Width,
            height = (int)image.Extent.Height;
        for (uint level = 1; level < levels; level++)
        {
            barriers.ImageLevels(
                image: image,
                baseMip: level - 1,
                mipCount: 1,
                oldLayout: ImageLayout.TransferDstOptimal,
                newLayout: ImageLayout.TransferSrcOptimal,
                srcStages: PipelineStageFlags2.AllTransferBit,
                srcAccess: AccessFlags2.TransferWriteBit,
                dstStages: PipelineStageFlags2.AllTransferBit,
                dstAccess: AccessFlags2.TransferReadBit
            );
            barriers.Flush(vk, commandBuffer);
            int nextWidth = Math.Max(1, width / 2),
                nextHeight = Math.Max(1, height / 2);
            var blit = new ImageBlit
            {
                SrcSubresource = new(
                    aspectMask: ImageAspectFlags.ColorBit,
                    mipLevel: level - 1,
                    baseArrayLayer: 0,
                    layerCount: 1
                ),
                DstSubresource = new(
                    aspectMask: ImageAspectFlags.ColorBit,
                    mipLevel: level,
                    baseArrayLayer: 0,
                    layerCount: 1
                ),
            };
            blit.SrcOffsets[1] = new(width, height, 1);
            blit.DstOffsets[1] = new(nextWidth, nextHeight, 1);
            vk.CmdBlitImage(
                commandBuffer: commandBuffer,
                srcImage: image.Handle,
                srcImageLayout: ImageLayout.TransferSrcOptimal,
                dstImage: image.Handle,
                dstImageLayout: ImageLayout.TransferDstOptimal,
                regionCount: 1,
                pRegions: &blit,
                filter: Filter.Linear
            );
            width = nextWidth;
            height = nextHeight;
        }
    }

    /// <summary>Returns every level of <paramref name="image"/> to the fragment shaders, and records that state.</summary>
    private void ReturnToShaders(
        CommandBuffer commandBuffer,
        GpuImage image,
        uint levels,
        bool blitted,
        BarrierBatch barriers
    )
    {
        // After the blits, every level but the last is a transfer source, and the last is still a transfer destination.
        // Without blits, every level is a transfer destination.
        uint sources = blitted ? levels - 1 : 0;
        if (sources > 0)
            barriers.ImageLevels(
                image: image,
                baseMip: 0,
                mipCount: sources,
                oldLayout: ImageLayout.TransferSrcOptimal,
                newLayout: ImageLayout.ShaderReadOnlyOptimal,
                srcStages: PipelineStageFlags2.AllTransferBit,
                srcAccess: AccessFlags2.TransferReadBit,
                dstStages: PipelineStageFlags2.FragmentShaderBit,
                dstAccess: AccessFlags2.ShaderSampledReadBit
            );
        barriers.ImageLevels(
            image: image,
            baseMip: sources,
            mipCount: levels - sources,
            oldLayout: ImageLayout.TransferDstOptimal,
            newLayout: ImageLayout.ShaderReadOnlyOptimal,
            srcStages: PipelineStageFlags2.AllTransferBit,
            srcAccess: AccessFlags2.TransferWriteBit,
            dstStages: PipelineStageFlags2.FragmentShaderBit | PipelineStageFlags2.ComputeShaderBit,
            dstAccess: AccessFlags2.ShaderSampledReadBit
        );
        barriers.Flush(device.Vk, commandBuffer);
        image.State = ResourceUses.Describe(ImageUse.SampledFragmentCompute);
    }

    public void Dispose()
    {
        foreach (GpuImage image in images)
            image.Dispose();
        images.Clear();
    }
}
