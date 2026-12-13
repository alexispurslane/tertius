using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// The scratch images of the signals' accumulations, one per part, RGBA16F diffuse scratch and RGBA32F glossy scratch in every history mode: the temporal dispatch
/// writes its slow history into one, and the spatial dispatch reads its neighbors from it (https://github.com/alexispurslane/tertius/wiki/temporal-renderer,
/// section 8, "Images"). The signals accumulate one after another, so they share these images.
/// </summary>
/// <remarks>
/// The scratch holds as many parts as the signal with the most parts that uses it (<see cref="Reserve"/>). The
/// renderer's one signal, the reflections, has one part, so a renderer keeps one image of each format, and a renderer
/// without the screen tracer keeps none (#8). Only a test's signal of two parts makes the second.
/// </remarks>
internal sealed class SignalScratch : IDisposable
{
    private readonly VulkanDevice device;
    private readonly DeviceAllocator allocator;
    private readonly RenderTargets targets;
    private readonly DescriptorLayouts layouts;
    private readonly List<GpuImage> images = [];
    private readonly List<GpuImage> sceneImages = [];

    /// <param name="targets">The render targets, whose size the images take.</param>
    /// <param name="layouts">The renderer's layouts, which own its specular history and its instrumentation.</param>
    public SignalScratch(
        VulkanDevice device,
        DeviceAllocator allocator,
        RenderTargets targets,
        DescriptorLayouts layouts
    )
    {
        this.device = device;
        this.allocator = allocator;
        this.targets = targets;
        this.layouts = layouts;
    }

    /// <summary>The renderer's specular history, which the layouts own (<see cref="DescriptorLayouts.HistoryMode"/>).</summary>
    public SpecularHistoryMode HistoryMode => layouts.HistoryMode;

    /// <summary>The instrumentation of the specular history, which the layouts own.</summary>
    public HistoryInstrumentation Instrumentation => layouts.Instrumentation;

    /// <summary>The number of parts that the scratch holds an image of each format for.</summary>
    public int Parts => images.Count;

    /// <summary>The scratch image of a signal's part.</summary>
    public GpuImage Part(int part, SignalLight light = SignalLight.Diffuse) =>
        light == SignalLight.Diffuse ? images[part] : sceneImages[part];

    /// <summary>
    /// Makes the images of the parts up to <paramref name="parts"/> that the scratch does not hold yet, for a new signal of
    /// that many parts. The images of the parts that it holds stay, so the sets of the signals that bind them stay valid.
    /// </summary>
    public void Reserve(int parts)
    {
        while (images.Count < parts)
        {
            int part = images.Count;
            GpuImage diffuse = Create(part: part, format: TemporalSignal.SignalFormat);
            GpuImage scene;
            try
            {
                scene = Create(part: part, format: Format.R32G32B32A32Sfloat);
            }
            catch
            {
                diffuse.Dispose();
                throw;
            }

            images.Add(diffuse);
            sceneImages.Add(scene);
        }
    }

    /// <summary>Recreates the images at the targets' size. The device must be idle, and the signals resize after it,
    /// because their sets point at these images.</summary>
    public void Resize()
    {
        int parts = Parts;
        Dispose();
        Reserve(parts);
    }

    private GpuImage Create(int part, Format format) =>
        GpuImage.Create(
            device: device,
            allocator: allocator,
            extent: targets.Extent,
            format: format,
            usage: ImageUsageFlags.StorageBit,
            mipLevels: 1,
            name: $"signal scratch {part} {format}"
        );

    public void Dispose()
    {
        foreach (GpuImage image in sceneImages)
            image.Dispose();
        foreach (GpuImage image in images)
            image.Dispose();
        sceneImages.Clear();
        images.Clear();
    }
}
