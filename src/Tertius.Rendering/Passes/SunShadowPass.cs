using System.Diagnostics.CodeAnalysis;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// The ray shadows of the cascaded lights in the main view (#325, docs/research/issue-325/README.md), first in
/// <see cref="FrameGraph.Stage.DirectLight"/>. Two dispatches over the render pixels:
/// </summary>
/// <list type="number">
/// <item>The trace (Shaders/sun_shadow_trace.comp) sends one hard ray per pixel and cascaded light toward the center of
/// the light's disc, through the casters of the ray scene (<see cref="RayScenePass"/>), and keeps the distance to the
/// first caster that it finds in <see cref="Hits"/>.</item>
/// <item>The filter (Shaders/sun_shadow_filter.comp) averages the hard results over a disc on the receiver's plane whose
/// radius is the penumbra's half width, tan α times the blocker's distance, and writes the share of the light that the
/// surface sees into <see cref="Shares"/>. It has no random part, so it adds no noise.</item>
/// </list>
/// <remarks>
/// <para>
/// The direct pass and the corner pass of key and fill read <see cref="Shares"/> at <see cref="SharesBinding"/> of the
/// G-buffer set, in place of the cascades. Each image has one layer per cascaded light: a light's cascade set index names
/// its layer. Both images have the targets' largest render size; a frame of a smaller size uses their first texels.
/// </para>
/// <para>
/// The forward shaders, which shade no G-buffer pixel, trace their own hard rays in their <see cref="Variant"/>.
/// </para>
/// </remarks>
internal sealed class SunShadowPass : RenderPass
{
    /// <summary>The binding of <see cref="Shares"/> in the G-buffer set: sunShadowScreen in Shaders/gbuffer_inputs.glsl.</summary>
    public const uint SharesBinding = 9;

    /// <summary>The format of <see cref="Hits"/>: -1 for no lit surface, 0 for a clear ray, else the caster's distance in m.</summary>
    private const Format HitsFormat = Format.R16Sfloat;

    /// <summary>The format of <see cref="Shares"/>: the share of the light's disc that the surface sees, 0 to 1.</summary>
    private const Format SharesFormat = Format.R8Unorm;

    /// <summary>
    /// The format of <see cref="Tiles"/>: per workgroup, TileLit (1) where one of its surfaces reaches the light and
    /// TileShadowed (2) where a caster hides it from one (Shaders/sun_shadow.glsl).
    /// </summary>
    private const Format TilesFormat = Format.R32Uint;

    /// <summary>The width and the height of a workgroup, the shaders' local size, and of a tile of <see cref="Tiles"/>.</summary>
    private const uint GroupSize = 8;

    /// <summary>The suffix of a shader's variant that traces hard rays toward the cascaded lights (Tertius.Rendering.csproj).</summary>
    private const string RaysSuffix = "_rays";

    private readonly VulkanDevice device;
    private readonly DeviceAllocator allocator;
    private readonly DescriptorLayouts layouts;
    private readonly uint lights;
    private readonly DescriptorSet set;
    private readonly Pipeline trace;
    private readonly Pipeline filter;
    private RenderTargets targets;

    /// <param name="targets">The targets, whose size the images take and whose G-buffer set binds <see cref="Shares"/>.</param>
    /// <param name="lights">The cascaded lights, which is the layers of each image. At least 1.</param>
    public SunShadowPass(
        VulkanDevice device,
        DeviceAllocator allocator,
        ShaderLibrary shaders,
        DescriptorLayouts layouts,
        RenderTargets targets,
        int lights
    )
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(lights, 1);
        this.device = device;
        this.allocator = allocator;
        this.layouts = layouts;
        this.targets = targets;
        this.lights = (uint)lights;
        set = layouts.AllocateSunShadowSet();
        Create();
        trace = new ComputePipelineDesc
        {
            Name = "sun shadow trace",
            Shader = "sun_shadow_trace.comp",
            Layout = layouts.SunShadowLayout,
        }.Get(device, shaders);
        filter = new ComputePipelineDesc
        {
            Name = "sun shadow filter",
            Shader = "sun_shadow_filter.comp",
            Layout = layouts.SunShadowLayout,
        }.Get(device, shaders);
    }

    public override string Name => "sun shadows";

    /// <summary>Each pixel's hard result per cascaded light, which the trace writes and the filter reads.</summary>
    public GpuImage Hits { get; private set; }

    /// <summary>Each pixel's share of each cascaded light, which the filter writes and the direct pass reads.</summary>
    public GpuImage Shares { get; private set; }

    /// <summary>
    /// What each workgroup's tile of 8 × 8 pixels holds per cascaded light, which the trace writes. Where the tiles
    /// around a workgroup hold only lit or only shadowed surfaces, the filter keeps each pixel's hard result.
    /// </summary>
    public GpuImage Tiles { get; private set; }

    /// <summary>
    /// The file name of <paramref name="shader"/>'s variant under ray shadows, such as transparent_rays.frag, or
    /// <paramref name="shader"/> itself when <paramref name="rays"/> is false.
    /// </summary>
    public static string Variant(string shader, bool rays)
    {
        if (!rays)
            return shader;
        int dot = shader.LastIndexOf('.');
        return shader[..dot] + RaysSuffix + shader[dot..];
    }

    public override void Record(FrameContext context)
    {
        BarrierBatch barriers = context.Barriers;
        barriers.Image(targets.Distance, ImageUse.SampledCompute);
        barriers.Image(targets.Normal, ImageUse.SampledCompute);
        barriers.Image(targets.BaseColor, ImageUse.SampledCompute);
        // The trace reads each pixel's shading model: a strand takes the light from either side.
        barriers.Image(targets.Shading, ImageUse.SampledCompute);
        // Discarded: each dispatch writes every pixel of the active rectangle in every layer that a light names, and no
        // reader reads beyond it.
        barriers.Image(Hits, ImageUse.StorageCompute, discard: true);
        barriers.Image(Shares, ImageUse.StorageCompute, discard: true);
        barriers.Image(Tiles, ImageUse.StorageCompute, discard: true);
        context.BeginComputePass(pipeline: trace, layout: layouts.SunShadowLayout, passSet: set);
        Dispatch(context);
        context.TimeStep("trace");
        // The filter reads the hard results of each pixel's neighbors, which other groups of the trace wrote. Both
        // pipelines share the layout, so the sets stay bound.
        barriers.Image(Hits, ImageUse.StorageCompute);
        barriers.Image(Shares, ImageUse.StorageCompute);
        barriers.Image(Tiles, ImageUse.StorageCompute);
        barriers.Flush(context.Vk, context.CommandBuffer);
        context.Vk.CmdBindPipeline(context.CommandBuffer, PipelineBindPoint.Compute, filter);
        Dispatch(context);
        context.TimeStep("filter");
        // For the corner pass of key and fill and the direct pass, which read the shares next in this stage.
        barriers.Image(Shares, ImageUse.SampledFragment);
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
    /// Recreates the images at the size of <paramref name="resized"/> and rewrites the set and the G-buffer set's binding.
    /// The device must be idle, and the targets resized first.
    /// </summary>
    public void Resize(RenderTargets resized)
    {
        DestroyImages();
        targets = resized;
        Create();
    }

    [MemberNotNull(nameof(Hits), nameof(Shares), nameof(Tiles))]
    private void Create()
    {
        Hits = CreateImage(
            format: HitsFormat,
            usage: ImageUsageFlags.StorageBit,
            extent: targets.Extent,
            name: "sun shadow hits"
        );
        Shares = CreateImage(
            format: SharesFormat,
            usage: ImageUsageFlags.StorageBit | ImageUsageFlags.SampledBit,
            extent: targets.Extent,
            name: "sun shadow shares"
        );
        Tiles = CreateImage(
            format: TilesFormat,
            usage: ImageUsageFlags.StorageBit,
            extent: new Extent2D(
                (targets.Extent.Width + GroupSize - 1) / GroupSize,
                (targets.Extent.Height + GroupSize - 1) / GroupSize
            ),
            name: "sun shadow tiles"
        );
        layouts.WriteStorageImage(set: set, binding: 0, image: Hits);
        layouts.WriteStorageImage(set: set, binding: 1, image: Shares);
        layouts.WriteStorageImage(set: set, binding: 2, image: Tiles);
        layouts.WriteImage(set: targets.GBufferSet, binding: SharesBinding, arrayElement: 0, image: Shares);
    }

    private GpuImage CreateImage(Format format, ImageUsageFlags usage, Extent2D extent, string name) =>
        GpuImage.Create(
            device: device,
            allocator: allocator,
            extent: extent,
            format: format,
            // Transfer source for the renderer's test hooks.
            usage: usage | ImageUsageFlags.TransferSrcBit,
            mipLevels: 1,
            name: name,
            arrayLayers: lights,
            // The shaders declare arrays, also of one light.
            arrayView: true
        );

    private void DestroyImages()
    {
        Hits.Dispose();
        Shares.Dispose();
        Tiles.Dispose();
    }

    // The pool of the layouts frees the set.
    public override void Dispose() => DestroyImages();
}
