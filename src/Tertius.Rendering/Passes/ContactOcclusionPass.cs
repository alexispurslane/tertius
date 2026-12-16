using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// The contact occlusion pass, under <see cref="ScreenTrace"/> and <see cref="RendererOptions.ContactOcclusion"/> (issues
/// #70, #260, #308, #423): two dispatches of contact_occlusion.comp after the pixel slabs. The first writes each pixel's
/// fresh RGBA16F visibility (R open share, BA octahedral world-space bent normal) over an adaptive per-slice world reach
/// from 0.25 m up to 2.5 m along foreshortened grazing slices. The second runs a co-planar 3 x 3 Gaussian bilateral
/// filter, clamps each pixel's history to the raw 3 x 3 fresh open-share range, and blends the filtered fresh open share
/// and bent normal into the history. Both diffuse and rough-specular indirect light read the resulting visibility via
/// contactKept (contact_share.glsl): the screen probes' integration applies it normalized by per-probe visibility, and
/// with the probes off the composite applies it to the environment light.
/// </summary>
/// <remarks>
/// <para>
/// The pass owns two histories, which alternate between frames by the parity of the drawn frames, the open share that
/// the composite reads, the fresh shares, and one set per parity, which both dispatches bind. The composite's one light
/// set cannot follow the parity, so the pass writes the open share apart from the history. Every image stays in the
/// General layout.
/// </para>
/// <para>Invariants, checked by <see cref="AssertInvariants"/>:</para>
/// <list type="bullet">
/// <item>Every image has the size of the targets that the sets bind.</item>
/// <item>The two histories, the open share and the fresh shares are four distinct images: the second dispatch reads one
/// history and the fresh shares while it writes the other history and the open share.</item>
/// </list>
/// <para>
/// The set of each parity binds the other parity's history to read, its own history to write, and the open share.
/// <see cref="Create"/> writes them in one place, so no stored record checks them: the render tests do.
/// </para>
/// <para>
/// The composite's light set binds <see cref="OpenShare"/> too, so the renderer resizes this pass before the composite
/// (<see cref="CompositePass.AssertInvariants"/>).
/// </para>
/// </remarks>
internal sealed unsafe class ContactOcclusionPass : RenderPass
{
    /// <summary>
    /// The format of each visibility image: R the open share from 0 to 1, G the history's length in draws, and BA the
    /// octahedral world-space bent normal (#423).
    /// </summary>
    public const Format ShareFormat = Format.R16G16B16A16Sfloat;

    /// <summary>The format of <see cref="BlockerAlbedo"/>: RGB the albedo.</summary>
    public const Format AlbedoFormat = Format.R8G8B8A8Unorm;

    /// <summary>The width and the height of a workgroup: the shader's local size.</summary>
    private const uint GroupSize = 8;

    private readonly VulkanDevice device;
    private readonly DeviceAllocator allocator;
    private readonly DescriptorLayouts layouts;
    private readonly Pipeline freshPipeline;
    private readonly Pipeline blendPipeline;
    private readonly GpuImage[] histories = new GpuImage[2];
    private readonly DescriptorSet[] sets;

    private RenderTargets targets;
    private SurfaceHistory surfaces;

    /// <param name="targets">The targets, whose pixel slabs and motion target the sets bind, and whose size the images take.</param>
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
        freshPipeline = new ComputePipelineDesc
        {
            Name = "contact occlusion",
            Shader = "contact_occlusion.comp",
            Layout = layouts.ContactOcclusionLayout,
            Constants = constants with { ContactOcclusionBlend = false },
        }.Get(device, shaders);
        blendPipeline = new ComputePipelineDesc
        {
            Name = "contact occlusion blend",
            Shader = "contact_occlusion.comp",
            Layout = layouts.ContactOcclusionLayout,
            Constants = constants with { ContactOcclusionBlend = true },
        }.Get(device, shaders);
    }

    public override string Name => "contact occlusion";

    /// <summary>The visibility cone of each pixel after the pass: R open share, G history length, BA octahedral bent normal.</summary>
    public GpuImage OpenShare { get; private set; }

    /// <summary>
    /// Each pixel's visibility of this draw alone, before spatial filtering and history: R open share (or -1 for a
    /// pixel without a surface), G unused, BA octahedral world-space bent normal (#423).
    /// </summary>
    private GpuImage freshShare;

    /// <summary>
    /// The albedo of each pixel's blockers in this draw (THE BLOCKERS' OWN LIGHT in contact_occlusion.comp), which the
    /// composite and the screen probes read with <see cref="OpenShare"/>.
    /// </summary>
    public GpuImage BlockerAlbedo { get; private set; }

    public override void Record(FrameContext context)
    {
        Contract.Requires(context.Targets == targets && Fits());
        BarrierBatch barriers = context.Barriers;
        int parity = context.History.Parity;
        barriers.Image(targets.Distance, ImageUse.SampledCompute);
        barriers.Image(targets.Normal, ImageUse.SampledCompute);
        // The blockers' albedo (THE BLOCKERS' OWN LIGHT in contact_occlusion.comp).
        barriers.Image(targets.BaseColor, ImageUse.SampledCompute);
        barriers.Image(targets.Specular, ImageUse.SampledCompute);
        barriers.Image(
            targets.Slabs ?? throw new UnreachableException("The screen tracer's targets hold the slabs."),
            ImageUse.SampledComputeGeneral
        );
        barriers.Image(surfaces.Test, ImageUse.StorageCompute);
        barriers.Image(targets.Motion, ImageUse.StorageCompute);
        barriers.Image(histories[1 - parity], ImageUse.StorageCompute);
        // Discarded: the pass writes every pixel of the active rectangle, and no reader reads beyond it.
        barriers.Image(histories[parity], ImageUse.StorageCompute, discard: true);
        barriers.Image(OpenShare, ImageUse.StorageCompute, discard: true);
        barriers.Image(freshShare, ImageUse.StorageCompute, discard: true);
        barriers.Image(BlockerAlbedo, ImageUse.StorageCompute, discard: true);
        context.BeginComputePass(
            pipeline: freshPipeline,
            layout: layouts.ContactOcclusionLayout,
            passSet: sets[parity]
        );
        // The blue noise's frame, as the accumulator's dispatches take it.
        uint noiseIndex = context.History.NoiseIndex;
        context.Vk.CmdPushConstants(
            commandBuffer: context.CommandBuffer,
            layout: layouts.ContactOcclusionLayout,
            stageFlags: ShaderStageFlags.ComputeBit,
            offset: 0,
            size: sizeof(uint),
            pValues: &noiseIndex
        );
        Dispatch(context);
        // The second dispatch reads the fresh shares of each pixel's neighbors, which other groups of the first wrote. The
        // push constant and the sets stay bound: both pipelines share the layout. The validation layers count every image
        // that the shader's code names as written by both dispatches, whichever the constant culls, so the barrier names
        // the history and the open share too. It costs nothing more: the fresh shares already wait for the whole dispatch.
        barriers.Image(freshShare, ImageUse.StorageCompute);
        barriers.Image(histories[parity], ImageUse.StorageCompute);
        barriers.Image(OpenShare, ImageUse.StorageCompute);
        barriers.Image(BlockerAlbedo, ImageUse.StorageCompute);
        barriers.Flush(context.Vk, context.CommandBuffer);
        context.Vk.CmdBindPipeline(context.CommandBuffer, PipelineBindPoint.Compute, blendPipeline);
        Dispatch(context);
    }

    /// <summary>Records one dispatch of the bound pipeline over the active rectangle.</summary>
    private static void Dispatch(FrameContext context)
    {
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
        Contract.Ensures(Fits() && Distinct());
    }

    /// <summary>Checks the invariants in the class remarks.</summary>
    internal void AssertInvariants()
    {
        Contract.Invariant(Fits());
        Contract.Invariant(Distinct());
    }

    [MemberNotNull(nameof(OpenShare), nameof(freshShare), nameof(BlockerAlbedo))]
    private void Create()
    {
        Extent2D extent = targets.Extent;
        histories[0] = CreateImage(extent, "open share history 0");
        histories[1] = CreateImage(extent, "open share history 1");
        OpenShare = CreateImage(extent, "open share");
        freshShare = CreateImage(extent, "open share fresh");
        BlockerAlbedo = CreateImage(extent: extent, name: "blockers' albedo", format: AlbedoFormat);
        GpuImage slabs = targets.Slabs ?? throw new UnreachableException("The screen tracer's targets hold the slabs.");
        for (int parity = 0; parity < sets.Length; parity++)
        {
            DescriptorSet set = sets[parity];
            layouts.WriteImage(set: set, binding: 0, view: slabs.View, layout: ImageLayout.General);
            layouts.WriteStorageImage(set: set, binding: 1, image: surfaces.Test);
            layouts.WriteStorageImage(set: set, binding: 2, image: targets.Motion);
            layouts.WriteStorageImage(set: set, binding: 3, image: histories[1 - parity]);
            layouts.WriteStorageImage(set: set, binding: 4, image: histories[parity]);
            layouts.WriteStorageImage(set: set, binding: 5, image: OpenShare);
            layouts.WriteStorageImage(set: set, binding: 6, image: freshShare);
            layouts.WriteStorageImage(set: set, binding: 7, image: BlockerAlbedo);
        }
    }

    private GpuImage CreateImage(Extent2D extent, string name, Format format = ShareFormat) =>
        GpuImage.Create(
            device: device,
            allocator: allocator,
            extent: extent,
            format: format,
            // Transfer source for the renderer's test hooks.
            usage: ImageUsageFlags.StorageBit | ImageUsageFlags.TransferSrcBit,
            mipLevels: 1,
            name: name
        );

    private bool Fits() =>
        SameExtent(OpenShare.Extent, targets.Extent)
        && SameExtent(freshShare.Extent, targets.Extent)
        && SameExtent(BlockerAlbedo.Extent, targets.Extent)
        && SameExtent(histories[0].Extent, targets.Extent)
        && SameExtent(histories[1].Extent, targets.Extent);

    private static bool SameExtent(Extent2D a, Extent2D b) => a.Width == b.Width && a.Height == b.Height;

    private bool Distinct()
    {
        GpuImage[] images = [histories[0], histories[1], OpenShare, freshShare, BlockerAlbedo];
        return images.Distinct().Count() == images.Length;
    }

    private void DestroyImages()
    {
        foreach (GpuImage history in histories)
            history.Dispose();
        OpenShare.Dispose();
        freshShare.Dispose();
        BlockerAlbedo.Dispose();
    }

    // The pool of the layouts frees the sets.
    public override void Dispose() => DestroyImages();
}
