using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// The images and the lists of the screen tracer (https://github.com/alexispurslane/tertius/wiki/temporal-renderer, section 6, "The resolve"): the ray
/// plan's bits at each pixel, the records of each 2 × 2 block's ray and of each pixel's own ray for glossy reflections, and the
/// own-ray list for glossy reflections. Its two sets, one per parity of the drawn frames, also bind what the tracer reads: the direct
/// light's two images, the surface test image, the motion target and the
/// reflection history images of that parity (<see cref="TemporalSignal.HitImages"/>), whose samples the resolve writes. The
/// composite owns the separate light set that binds the direct images and the slow histories (<see cref="CompositePass"/>). Every image holds the render
/// targets' size, the block records a quarter of it, and each stays in the General layout, but the light-change mask,
/// which FSR samples.
/// </summary>
internal sealed class ScreenTraceImages : IDisposable
{
    /// <summary>The format of the plan's bits: bit 0 marks an individual reflection ray (screen_trace.glsl).</summary>
    public const Format PlanFormat = Format.R8Uint;

    /// <summary>The format of a record's light: rgb linear scene radiance in W/(m² sr), a bounded hit distance in m.</summary>
    public const Format LightFormat = Format.R32G32B32A32Sfloat;

    /// <summary>
    /// The format of the hit light: rgb the linear scene radiance that leaves a pixel toward a reflection ray, in W/(m² sr), and a the pixel's moved mark, 1 or 0.
    /// </summary>
    public const Format HitLightFormat = Format.R32G32B32A32Sfloat;

    /// <summary>The format of a record's ray: the direction's octahedral code, the half bits of log2 of its density, and RayTraced.</summary>
    public const Format RayFormat = Format.R16G16B16A16Uint;

    /// <summary>
    /// The format of the light-age record of a precise specular history: r the exact light at the pixel, g
    /// its age in frames or <see cref="NoLightAge"/>.
    /// </summary>
    public const Format LightAgeFormat = Format.R32G32Sfloat;

    /// <summary>The format of the light-change mask: AMD's transparency and composition mask, from 0 to 1.</summary>
    public const Format LightChangeMaskFormat = Format.R8Unorm;

    /// <summary>
    /// The light-age record's age of a pixel whose light was never seen to change, in the frame that first shows it: no
    /// evidence. Each later frame that shows it unchanged lowers the value by one, so the record holds −(N + 1) for a
    /// pixel seen for N frames, and an age of 0 or more once its light changed.
    /// </summary>
    public const float NoLightAge = -1;

    private readonly VulkanDevice device;
    private readonly DeviceAllocator allocator;
    private readonly DescriptorLayouts layouts;
    private readonly RenderTargets targets;
    private readonly SurfaceHistory surfaces;

    /// <param name="specular">The specular signal, of one part.</param>
    public ScreenTraceImages(
        VulkanDevice device,
        DeviceAllocator allocator,
        DescriptorLayouts layouts,
        RenderTargets targets,
        SurfaceHistory surfaces,
        TemporalSignal specular
    )
    {
        this.device = device;
        this.allocator = allocator;
        this.layouts = layouts;
        this.targets = targets;
        this.surfaces = surfaces;

        Specular = specular;
        Sets = [layouts.AllocateScreenTraceSet(), layouts.AllocateScreenTraceSet()];
        Create();
    }

    /// <summary>The plan's bits at each pixel.</summary>
    public GpuImage Plan { get; private set; }

    /// <summary>The light of each block's ray.</summary>
    public GpuImage BlockLight { get; private set; }

    /// <summary>The direction, density and RayTraced of each block's ray.</summary>
    public GpuImage BlockRay { get; private set; }

    /// <summary>The light of each pixel's own ray.</summary>
    public GpuImage OwnLight { get; private set; }

    /// <summary>The direction, density and RayTraced of each pixel's own ray.</summary>
    public GpuImage OwnRay { get; private set; }

    /// <summary>
    /// The hit light (ticket ter-67y3): at each pixel that shows a surface (screen_trace.glsl, <c>hittable</c>), the light
    /// that leaves it toward a ray of the kind, which the leaving light pass writes and a ray's hit reads. With a precise
    /// specular history, alpha holds the pixel's moved mark, 1 where its surface moved since the last draw, which a hit carries
    /// into its ray's record (https://github.com/alexispurslane/tertius/wiki/bounce-light-confidence, section 8.4).
    /// Otherwise alpha is 0.
    /// </summary>
    public GpuImage HitLight { get; private set; }

    /// <summary>The light-age records, one per parity, with a precise specular history: none with the original.</summary>
    private GpuImage[] lightAges = [];

    /// <summary>
    /// The light-age record that a frame of <paramref name="parity"/> writes, or null with the original specular history
    /// (the light-change age, ticket tiunr-7haj): per pixel the exact light, the luminance of the demodulated direct
    /// diffuse light and of the glow that the pixel sends, with the pre-exposure undone, and the frames since it last
    /// changed.
    /// </summary>
    public GpuImage? LightAge(int parity) => lightAges.Length == 0 ? null : lightAges[parity];

    /// <summary>The light-age record that the last drawn frame wrote, for a frame of <paramref name="parity"/>.</summary>
    public GpuImage? LastLightAge(int parity) => lightAges.Length == 0 ? null : lightAges[1 - parity];

    /// <summary>
    /// FSR 3.1's transparency and composition mask, or null with the original specular history: per pixel, how much FSR's
    /// history keeps to this frame's light, which the resolve writes from this frame's light-age records (ticket t1-4hij).
    /// </summary>
    public GpuImage? LightChangeMask { get; private set; }

    /// <summary>The own-ray list for glossy reflections, in the layout of <see cref="OwnRayList"/>.</summary>
    public GpuBuffer OwnRays { get; private set; }

    /// <summary>Prepacked per-2×2-block sender surface records (16 bytes/block) written by block rays and read by resolve.</summary>
    public GpuBuffer BlockSenders { get; private set; }

    /// <summary>The tracer set of each parity of the drawn frames: the one that a draw of that parity binds.</summary>
    public DescriptorSet[] Sets { get; }

    /// <summary>The surface test image, whose pass bits a hit's history and the leaving light pass's lengths
    /// read.</summary>
    public GpuImage SurfaceTest => surfaces.Test;

    /// <summary>The G-buffer's motion target.</summary>
    public GpuImage Motion => targets.Motion;

    /// <summary>The specular signal.</summary>
    public TemporalSignal Specular { get; }

    /// <summary>The images that the tracer writes and reads again: the plan and the four record images.</summary>
    public IEnumerable<GpuImage> Records => [Plan, BlockLight, BlockRay, OwnLight, OwnRay];

    /// <summary>
    /// Recreates the images and the lists at the targets' size and rewrites both sets. The device must be idle, and the
    /// targets, the surface history and the reflection history resize first, because the sets point at their images.
    /// </summary>
    public void Resize()
    {
        Dispose();
        Create();
    }

    [MemberNotNull(
        nameof(Plan),
        nameof(BlockLight),
        nameof(BlockRay),
        nameof(OwnLight),
        nameof(OwnRay),
        nameof(HitLight),
        nameof(OwnRays),
        nameof(BlockSenders)
    )]
    private void Create()
    {
        Extent2D extent = targets.Extent;
        var blocks = new Extent2D((extent.Width + 1) / 2, (extent.Height + 1) / 2);
        Plan = CreateImage(extent: extent, format: PlanFormat, name: "screen trace plan");

        BlockLight = CreateImage(extent: blocks, format: LightFormat, name: "screen trace block light");
        BlockRay = CreateImage(extent: blocks, format: RayFormat, name: "screen trace block rays");
        OwnLight = CreateImage(extent: extent, format: LightFormat, name: "screen trace own light");
        OwnRay = CreateImage(extent: extent, format: RayFormat, name: "screen trace own rays");
        HitLight = CreateImage(extent: extent, format: HitLightFormat, name: "screen trace hit light");

        OwnRays = CreateOwnRayList(extent);
        BlockSenders = GpuBuffer.Create(
            device: device,
            allocator: allocator,
            size: Math.Max(16UL, (ulong)blocks.Width * blocks.Height * 16UL),
            usage: BufferUsageFlags.StorageBufferBit | BufferUsageFlags.ShaderDeviceAddressBit,
            memoryUsage: MemoryUsage.GpuOnly,
            name: "screen trace block senders"
        );
        lightAges = Specular.KeepsLightAge
            ?
            [
                CreateImage(extent: extent, format: LightAgeFormat, name: "screen trace light age 0"),
                CreateImage(extent: extent, format: LightAgeFormat, name: "screen trace light age 1"),
            ]
            : [];
        LightChangeMask = Specular.HistoryMode.KeepsLightAge
            ? CreateImage(
                extent: extent,
                format: LightChangeMaskFormat,
                name: "screen trace light-change mask",
                sampled: true
            )
            : null;
        for (int parity = 0; parity < Sets.Length; parity++)
            WriteSet(parity);
    }

    /// <summary>Writes the set of <paramref name="parity"/> in the bindings of screen_trace.glsl.</summary>
    private void WriteSet(int parity)
    {
        DescriptorSet set = Sets[parity];
        (GpuImage specularSample, GpuImage lastFastSpecular, GpuImage slowSpecular) = Specular.HitImages(
            part: 0,
            parity
        );
        GpuImage[] storage =
        [
            targets.DirectDiffuse,
            targets.DirectSpecular,
            surfaces.Test,
            targets.Motion,
            lastFastSpecular,
            slowSpecular,
            Plan,
            BlockLight,
            BlockRay,
            OwnLight,
            OwnRay,
            specularSample,
        ];
        for (int image = 0; image < storage.Length; image++)
            layouts.WriteStorageImage(set: set, binding: (uint)(2 + image), image: storage[image]);
        layouts.WriteBuffer(set: set, binding: 14, type: DescriptorType.StorageBuffer, buffer: OwnRays);
        WriteLightAges(set, parity);
        // The diagnostic of uncovered surfaces, whose first channel the resolve writes.
        if (Specular.UncoveredDiagnostic(0) is { } diagnostic)
            layouts.WriteStorageImage(set: set, binding: 19, image: diagnostic);
        layouts.WriteStorageImage(set: set, binding: DescriptorLayouts.ScreenTraceHitLightBinding, image: HitLight);
        // The spread of the specular sample's rays, which the resolve writes beside a precise history.
        if (Specular.SampleSpread(0) is { } spread)
            layouts.WriteStorageImage(set: set, binding: DescriptorLayouts.ScreenTraceSpreadBinding, image: spread);
    }

    /// <summary>
    /// Writes the light-change age's images of <paramref name="parity"/> after the lists, when the frame keeps the age:
    /// the last frame's record, this frame's, the specular sample's age, FSR's light-change mask.
    /// </summary>
    private void WriteLightAges(DescriptorSet set, int parity)
    {
        if (lightAges.Length == 0)
            return;
        layouts.WriteStorageImage(set: set, binding: 15, image: lightAges[1 - parity]);
        layouts.WriteStorageImage(set: set, binding: 16, image: lightAges[parity]);
        layouts.WriteStorageImage(
            set: set,
            binding: 17,
            image: Specular.SampleAge(0) ?? throw new UnreachableException("The light age makes the sample age.")
        );
        layouts.WriteStorageImage(
            set: set,
            binding: 18,
            image: LightChangeMask ?? throw new UnreachableException("The light age makes the light-change mask.")
        );
    }

    /// <summary>
    /// A record image: written and read as a storage image, copied out by the read hooks, and with
    /// <paramref name="sampled"/> sampled by FSR 3.1.
    /// </summary>
    private GpuImage CreateImage(Extent2D extent, Format format, string name, bool sampled = false) =>
        GpuImage.Create(
            device: device,
            allocator: allocator,
            extent: extent,
            format: format,
            usage: ImageUsageFlags.StorageBit
                | ImageUsageFlags.TransferSrcBit
                | (sampled ? ImageUsageFlags.SampledBit : 0),
            mipLevels: 1,
            name: name
        );

    /// <summary>The own-ray list of a kind: appended by the leaving light pass, read by the indirect dispatch, cleared
    /// and read back by transfers.</summary>
    private GpuBuffer CreateOwnRayList(Extent2D screen) =>
        GpuBuffer.Create(
            device: device,
            allocator: allocator,
            size: OwnRayList.Bytes(screen),
            usage: BufferUsageFlags.StorageBufferBit
                | BufferUsageFlags.IndirectBufferBit
                | BufferUsageFlags.TransferDstBit
                | BufferUsageFlags.TransferSrcBit,
            memoryUsage: MemoryUsage.GpuOnly,
            name: "screen trace reflection own rays"
        );

    /// <summary>Destroys the images and the lists, which <see cref="Resize"/> makes again. The device must be idle.</summary>
    public void Dispose()
    {
        foreach (GpuImage image in (GpuImage[])[.. Records, HitLight, .. lightAges])
            image.Dispose();
        lightAges = [];
        LightChangeMask?.Dispose();
        LightChangeMask = null;
        OwnRays.Dispose();
        BlockSenders.Dispose();
    }
}
