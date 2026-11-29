using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// The contact occlusion pass, under <see cref="ScreenTrace"/> and <see cref="RendererOptions.ContactOcclusion"/> (issue
/// #70): one dispatch of contact_occlusion.comp after the depth pyramid writes each pixel's open share, the share of its
/// diffuse indirect light that geometry within 0.25 m lets through, blended into a short history. The composite
/// multiplies the pixel's diffuse indirect light by <see cref="OpenShare"/>.
/// </summary>
/// <remarks>
/// <para>
/// The pass owns two histories, which alternate between frames by the parity of the drawn frames, the open share that
/// the composite reads, and one set per parity. The composite's one light set cannot follow the parity, so the pass
/// writes the open share apart from the history. Every image stays in the General layout.
/// </para>
/// <para>Invariants, checked by <see cref="AssertInvariants"/>:</para>
/// <list type="bullet">
/// <item>Every image has the size of the targets that the sets bind.</item>
/// <item>The two histories and the open share are three distinct images: the dispatch reads one history while it writes
/// the other and the open share.</item>
/// <item>The set of each parity binds the other parity's history to read, its own history to write, and the open share,
/// as the pass made them last.</item>
/// </list>
/// <para>
/// The composite's light set binds <see cref="OpenShare"/> too, so the renderer resizes this pass before the composite
/// (<see cref="CompositePass.AssertInvariants"/>).
/// </para>
/// </remarks>
internal sealed unsafe class ContactOcclusionPass : RenderPass
{
    /// <summary>The format of each image: R the open share, from 0 to 1, G the history's length in draws.</summary>
    public const Format ShareFormat = Format.R16G16Sfloat;

    /// <summary>The width and the height of a workgroup: the shader's local size.</summary>
    private const uint GroupSize = 8;

    private readonly VulkanDevice device;
    private readonly DeviceAllocator allocator;
    private readonly DescriptorLayouts layouts;
    private readonly Pipeline pipeline;
    private readonly GpuImage[] histories = new GpuImage[2];
    private readonly DescriptorSet[] sets;

    /// <summary>The images that the set of each parity binds, as <see cref="Create"/> wrote them: read, write and share.</summary>
    private readonly (GpuImage Last, GpuImage This, GpuImage Share)[] bound = new (
        GpuImage Last,
        GpuImage This,
        GpuImage Share
    )[2];
    private RenderTargets targets;
    private SurfaceHistory surfaces;

    /// <param name="targets">The targets, whose pyramid and motion target the sets bind, and whose size the images take.</param>
    /// <param name="surfaces">The surface history, whose test image the sets bind.</param>
    /// <param name="constants">The shading constants, which hold the slices per draw.</param>
    /// <exception cref="NotSupportedException"><see cref="ShareFormat"/> is not a storage image on the device.</exception>
    public ContactOcclusionPass(
        VulkanDevice device,
        DeviceAllocator allocator,
        ShaderLibrary shaders,
        DescriptorLayouts layouts,
        RenderTargets targets,
        SurfaceHistory surfaces,
        ShaderConstants constants
    )
    {
        if ((device.FormatProperties(ShareFormat).OptimalTilingFeatures & FormatFeatureFlags.StorageImageBit) == 0)
            throw new NotSupportedException($"{ShareFormat} cannot be a storage image on {device.DeviceName}.");
        this.device = device;
        this.allocator = allocator;
        this.layouts = layouts;
        this.targets = targets;
        this.surfaces = surfaces;
        sets = [layouts.AllocateContactOcclusionSet(), layouts.AllocateContactOcclusionSet()];
        Create();
        pipeline = new ComputePipelineDesc
        {
            Name = "contact occlusion",
            Shader = "contact_occlusion.comp",
            Layout = layouts.ContactOcclusionLayout,
            Constants = constants,
        }.Create(device, shaders);
    }

    public override string Name => "contact occlusion";

    /// <summary>The open share of each pixel after the pass, which the composite reads: R the share, G the history's length.</summary>
    public GpuImage OpenShare { get; private set; }

    public override void Record(FrameContext context)
    {
        Contract.Requires(context.Targets == targets && Fits() && BindsByParity());
        BarrierBatch barriers = context.Barriers;
        int parity = context.History.Parity;
        barriers.Image(targets.Distance, ImageUse.SampledCompute);
        barriers.Image(targets.Normal, ImageUse.SampledCompute);
        barriers.Image(
            targets.Pyramid?.Finest ?? throw new UnreachableException("The screen tracer's targets hold the pyramid."),
            ImageUse.SampledComputeGeneral
        );
        barriers.Image(surfaces.Test, ImageUse.StorageCompute);
        barriers.Image(targets.Motion, ImageUse.StorageCompute);
        barriers.Image(histories[1 - parity], ImageUse.StorageCompute);
        // Discarded: the pass writes every pixel of the active rectangle, and no reader reads beyond it.
        barriers.Image(histories[parity], ImageUse.StorageCompute, discard: true);
        barriers.Image(OpenShare, ImageUse.StorageCompute, discard: true);
        context.BeginComputePass(pipeline: pipeline, layout: layouts.ContactOcclusionLayout, passSet: sets[parity]);
        // The blue noise's frame, as the accumulator's dispatches take the draw index modulo 2^32.
        uint drawIndex = unchecked((uint)context.History.DrawIndex);
        context.Vk.CmdPushConstants(
            commandBuffer: context.CommandBuffer,
            layout: layouts.ContactOcclusionLayout,
            stageFlags: ShaderStageFlags.ComputeBit,
            offset: 0,
            size: sizeof(uint),
            pValues: &drawIndex
        );
        Extent2D extent = context.Extent;
        context.Vk.CmdDispatch(
            commandBuffer: context.CommandBuffer,
            groupCountX: (extent.Width + GroupSize - 1) / GroupSize,
            groupCountY: (extent.Height + GroupSize - 1) / GroupSize,
            groupCountZ: 1
        );
    }

    /// <summary>
    /// Recreates the images at the size of <paramref name="resized"/> and rewrites both sets. The device must be idle, and
    /// the targets and the surface history resized first, because the sets point at their images. A new size resets every
    /// history (<see cref="FrameHistory.Begin"/>), so the images' contents need not survive.
    /// </summary>
    public void Resize(RenderTargets resized, SurfaceHistory resizedSurfaces)
    {
        DestroyImages();
        targets = resized;
        surfaces = resizedSurfaces;
        Create();
        Contract.Ensures(Fits() && Distinct() && BindsByParity());
    }

    /// <summary>Checks the invariants in the class remarks.</summary>
    internal void AssertInvariants()
    {
        Contract.Invariant(Fits());
        Contract.Invariant(Distinct());
        Contract.Invariant(BindsByParity());
    }

    [MemberNotNull(nameof(OpenShare))]
    private void Create()
    {
        Extent2D extent = targets.Extent;
        histories[0] = CreateImage(extent, "open share history 0");
        histories[1] = CreateImage(extent, "open share history 1");
        OpenShare = CreateImage(extent, "open share");
        PyramidImages pyramid =
            targets.Pyramid ?? throw new UnreachableException("The screen tracer's targets hold the pyramid.");
        for (int parity = 0; parity < sets.Length; parity++)
        {
            DescriptorSet set = sets[parity];
            layouts.WriteImage(set: set, binding: 0, view: pyramid.Finest.View, layout: ImageLayout.General);
            layouts.WriteStorageImage(set: set, binding: 1, image: surfaces.Test);
            layouts.WriteStorageImage(set: set, binding: 2, image: targets.Motion);
            layouts.WriteStorageImage(set: set, binding: 3, image: histories[1 - parity]);
            layouts.WriteStorageImage(set: set, binding: 4, image: histories[parity]);
            layouts.WriteStorageImage(set: set, binding: 5, image: OpenShare);
            bound[parity] = (histories[1 - parity], histories[parity], OpenShare);
        }
    }

    private GpuImage CreateImage(Extent2D extent, string name) =>
        GpuImage.Create(
            device: device,
            allocator: allocator,
            extent: extent,
            format: ShareFormat,
            // Transfer source for the renderer's test hooks.
            usage: ImageUsageFlags.StorageBit | ImageUsageFlags.TransferSrcBit,
            mipLevels: 1,
            name: name
        );

    private bool Fits() =>
        SameExtent(OpenShare.Extent, targets.Extent)
        && SameExtent(histories[0].Extent, targets.Extent)
        && SameExtent(histories[1].Extent, targets.Extent);

    private static bool SameExtent(Extent2D a, Extent2D b) => a.Width == b.Width && a.Height == b.Height;

    private bool Distinct() => histories[0] != histories[1] && histories[0] != OpenShare && histories[1] != OpenShare;

    private bool BindsByParity()
    {
        for (int parity = 0; parity < bound.Length; parity++)
            if (bound[parity] != (histories[1 - parity], histories[parity], OpenShare))
                return false;
        return true;
    }

    private void DestroyImages()
    {
        foreach (GpuImage history in histories)
            history.Dispose();
        OpenShare.Dispose();
    }

    // The pool of the layouts frees the sets.
    public override void Dispose()
    {
        DestroyImages();
        device.Vk.DestroyPipeline(device.Device, pipeline, null);
    }
}
