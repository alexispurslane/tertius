using Silk.NET.Vulkan;
using Silk.NET.Vulkan.Extensions.KHR;
using Semaphore = Silk.NET.Vulkan.Semaphore;

namespace Tertius.Rendering;

/// <summary>
/// A swapchain on the window surface. It is recreated when the size changes or the surface reports it out of
/// date or suboptimal. Each image has its own render-finished semaphore, so a semaphore is only reused after its
/// image comes back from the presentation engine. A frame that throws after its acquire leaves its image held for its
/// retry, and no recreation comes while an image is held (#392).
/// </summary>
internal sealed unsafe class SwapchainTarget : IOutputTarget
{
    private readonly VulkanDevice device;
    private readonly KhrSwapchain api;
    private readonly KhrSurface surfaceApi;
    private readonly bool vsync;
    private readonly UpscalingSetting upscaling;
    private readonly List<Semaphore> renderFinished = [];
    private readonly SurfaceFormatKHR surfaceFormat;
    private SwapchainKHR swapchain;
    private GpuImage[] images = [];
    private Extent2D requested;
    private uint imageIndex;
    private bool stale;

    /// <summary>
    /// The image that a frame acquired and that no submission has waited for yet, and the frame slot whose
    /// image-available semaphore its acquire signals; null when no frame holds one. The acquire is the one step of a
    /// frame that the present engine acts on before the frame's submission, and only a present gives the image back. So a
    /// frame that throws after its acquire leaves the image here, and its retry, which draws in the same slot, takes it
    /// in place of a second acquire on a semaphore that is still signaled (#392).
    /// </summary>
    private HeldImage? held;

    /// <summary>A swapchain of <paramref name="extent"/>, or of the surface's own extent, that draws only an output that
    /// <paramref name="upscaling"/> supports.</summary>
    public SwapchainTarget(VulkanDevice device, Extent2D extent, bool vsync, UpscalingSetting upscaling)
    {
        this.device = device;
        api = device.SwapchainApi ?? throw new InvalidOperationException("The device has no swapchain support.");
        surfaceApi = device.SurfaceApi ?? throw new InvalidOperationException("The device has no surface.");
        this.vsync = vsync;
        this.upscaling = upscaling;
        requested = extent;
        surfaceFormat = ChooseFormat();
        Create();
    }

    public Format Format => surfaceFormat.Format;
    public Extent2D Extent { get; private set; }

    public bool EncodeSrgbInShader =>
        Format is Format.B8G8R8A8Unorm or Format.R8G8B8A8Unorm or Format.A2B10G10R10UnormPack32;

    public bool BgraOrder => Format is Format.B8G8R8A8Srgb or Format.B8G8R8A8Unorm;

    /// <summary>The number of times the swapchain was created, including the first. A test hook.</summary>
    public int Generation { get; private set; }

    /// <summary>The current swapchain, or a null handle while there is none. A test hook.</summary>
    internal SwapchainKHR Handle => swapchain;

    /// <summary>The swapchain images can be captured, so <see cref="VulkanRenderer.CaptureNextFrame"/> works.</summary>
    public bool CanCapture { get; private set; }

    /// <summary>
    /// The frame's image: the image that the last try of the same frame acquired and did not submit, or else a newly
    /// acquired one. A held image keeps its swapchain, so no recreation comes before its frame's submission.
    /// </summary>
    public GpuImage? Acquire(FrameResources frame)
    {
        HeldImage image;
        if (held is { } kept)
            image = kept;
        else if (AcquireNext(frame) is { } next)
            held = image = next;
        else
            return null;

        // A thrown frame keeps its frame number, so its retry draws in the slot whose semaphore the acquire signals.
        Contract.Requires(image.Slot == frame.Index);
        imageIndex = image.Index;
        GpuImage acquired = images[image.Index];
        // The previous contents do not matter. The barrier out of this state waits for the acquire semaphore,
        // which the submit waits on at the color attachment output stage. A retry starts from it again, because the
        // first try's barriers never ran.
        acquired.State = new(ImageLayout.Undefined, PipelineStageFlags2.ColorAttachmentOutputBit, AccessFlags2.None);
        return acquired;
    }

    /// <summary>
    /// Acquires the next image with <paramref name="frame"/>'s image-available semaphore, after a recreation that a
    /// change of size or a stale swapchain asks for. Null when there is no image to draw: no swapchain, or one out of
    /// date.
    /// </summary>
    private HeldImage? AcquireNext(FrameResources frame)
    {
        if (stale)
            Recreate();
        if (swapchain.Handle == 0)
            return null;
        uint index;
        Result result = api.AcquireNextImage(
            device: device.Device,
            swapchain: swapchain,
            timeout: ulong.MaxValue,
            semaphore: frame.ImageAvailable,
            fence: default,
            pImageIndex: &index
        );
        if (result == Result.ErrorOutOfDateKhr)
        {
            // The semaphore was not signaled, so it can be used again next frame.
            stale = true;
            return null;
        }

        if (result == Result.SuboptimalKhr)
            stale = true;
        else
            result.Check("vkAcquireNextImageKHR");
        return new HeldImage(Index: index, Slot: frame.Index);
    }

    public void FinishRecording(BarrierBatch barriers, CommandBuffer commandBuffer)
    {
        barriers.Image(images[imageIndex], ImageUse.Present);
        barriers.Flush(device.Vk, commandBuffer);
    }

    public void SubmitAndPresent(FrameResources frame)
    {
        Semaphore finished = renderFinished[(int)imageIndex];
        QueueSubmission.Submit(
            device: device,
            frame: frame,
            wait: frame.ImageAvailable,
            waitStages: PipelineStageFlags2.ColorAttachmentOutputBit,
            signal: finished
        );
        // The submission waits for the acquire's semaphore, and the present below gives the image back.
        held = null;
        SwapchainKHR target = swapchain;
        uint index = imageIndex;
        var present = new PresentInfoKHR
        {
            SType = StructureType.PresentInfoKhr,
            WaitSemaphoreCount = 1,
            PWaitSemaphores = &finished,
            SwapchainCount = 1,
            PSwapchains = &target,
            PImageIndices = &index,
        };
        Result result = api.QueuePresent(device.Queue, &present);
        if (result is Result.ErrorOutOfDateKhr or Result.SuboptimalKhr)
            stale = true;
        else
            result.Check("vkQueuePresentKHR");
    }

    /// <summary>
    /// Asks for a swapchain of <paramref name="extent"/>. While a thrown frame holds an image, the recreation waits for
    /// the next acquire after the frame's retry: the retry draws and presents the held image at the old size, so that
    /// the image goes back to the swapchain before the swapchain goes.
    /// </summary>
    public void Resize(Extent2D extent)
    {
        requested = extent;
        if (held != null)
            stale = true;
        else
            Recreate();
    }

    private void Recreate()
    {
        device.WaitIdle();
        Create();
    }

    private void Create()
    {
        stale = false;
        surfaceApi
            .GetPhysicalDeviceSurfaceCapabilities(
                device.PhysicalDevice,
                device.Surface,
                out SurfaceCapabilitiesKHR capabilities
            )
            .Check("vkGetPhysicalDeviceSurfaceCapabilitiesKHR");
        Extent2D extent =
            capabilities.CurrentExtent.Width != uint.MaxValue
                ? capabilities.CurrentExtent
                : new(
                    Math.Clamp(requested.Width, capabilities.MinImageExtent.Width, capabilities.MaxImageExtent.Width),
                    Math.Clamp(requested.Height, capabilities.MinImageExtent.Height, capabilities.MaxImageExtent.Height)
                );

        SwapchainKHR old = swapchain;
        DestroyViews();
        if (!upscaling.Supports(extent))
        {
            // Minimized, or a size that the upscaling cannot draw at exactly its aspect, such as a window in the middle
            // of its fit: no swapchain until the window has such a size. Stale, so that each acquire asks the surface.
            if (old.Handle != 0)
                api.DestroySwapchain(device.Device, old, null);
            swapchain = default;
            Extent = extent;
            stale = true;
            return;
        }

        SwapchainKHR created = CreateSwapchain(capabilities: capabilities, extent: extent, old: old);
        if (old.Handle != 0)
            api.DestroySwapchain(device.Device, old, null);
        swapchain = created;
        Extent = extent;
        Generation++;
        WrapImages(extent);
        AddRenderFinishedSemaphores();
    }

    /// <summary>
    /// Creates a swapchain of <paramref name="extent"/> that replaces <paramref name="old"/>, and sets
    /// <see cref="CanCapture"/> for its images.
    /// </summary>
    private SwapchainKHR CreateSwapchain(in SurfaceCapabilitiesKHR capabilities, Extent2D extent, SwapchainKHR old)
    {
        uint imageCount = capabilities.MinImageCount + 1;
        if (capabilities.MaxImageCount > 0)
            imageCount = Math.Min(imageCount, capabilities.MaxImageCount);
        ImageUsageFlags usage = ImageUsageFlags.ColorAttachmentBit;
        // Captures copy out of the swapchain image.
        if ((capabilities.SupportedUsageFlags & ImageUsageFlags.TransferSrcBit) != 0)
            usage |= ImageUsageFlags.TransferSrcBit;
        CanCapture = CanCaptureImages(usage, surfaceFormat.Format);
        CompositeAlphaFlagsKHR alpha =
            (capabilities.SupportedCompositeAlpha & CompositeAlphaFlagsKHR.OpaqueBitKhr) != 0
                ? CompositeAlphaFlagsKHR.OpaqueBitKhr
                : (CompositeAlphaFlagsKHR)(
                    (uint)capabilities.SupportedCompositeAlpha & (uint)-(int)capabilities.SupportedCompositeAlpha
                );

        var info = new SwapchainCreateInfoKHR
        {
            SType = StructureType.SwapchainCreateInfoKhr,
            Surface = device.Surface,
            MinImageCount = imageCount,
            ImageFormat = surfaceFormat.Format,
            ImageColorSpace = surfaceFormat.ColorSpace,
            ImageExtent = extent,
            ImageArrayLayers = 1,
            ImageUsage = usage,
            ImageSharingMode = SharingMode.Exclusive,
            PreTransform = capabilities.CurrentTransform,
            CompositeAlpha = alpha,
            PresentMode = ChoosePresentMode(),
            Clipped = true,
            OldSwapchain = old,
        };
        api.CreateSwapchain(
                device: device.Device,
                pCreateInfo: &info,
                pAllocator: null,
                pSwapchain: out SwapchainKHR created
            )
            .Check("vkCreateSwapchainKHR");
        return created;
    }

    /// <summary>Wraps each image of the current swapchain, of <paramref name="extent"/>, in a <see cref="GpuImage"/>.</summary>
    private void WrapImages(Extent2D extent)
    {
        uint count = 0;
        api.GetSwapchainImages(
                device: device.Device,
                swapchain: swapchain,
                pSwapchainImageCount: &count,
                pSwapchainImages: null
            )
            .Check("vkGetSwapchainImagesKHR");
        var handles = new Image[count];
        fixed (Image* p = handles)
        {
            api.GetSwapchainImages(
                    device: device.Device,
                    swapchain: swapchain,
                    pSwapchainImageCount: &count,
                    pSwapchainImages: p
                )
                .Check("vkGetSwapchainImagesKHR");
        }

        images = new GpuImage[count];
        for (int i = 0; i < count; i++)
            images[i] = GpuImage.Wrap(
                device: device,
                image: handles[i],
                format: surfaceFormat.Format,
                extent: extent,
                name: $"swapchain image {i}"
            );
    }

    /// <summary>Creates a render-finished semaphore for each swapchain image that has none yet.</summary>
    private void AddRenderFinishedSemaphores()
    {
        var semaphoreInfo = new SemaphoreCreateInfo { SType = StructureType.SemaphoreCreateInfo };
        while (renderFinished.Count < images.Length)
        {
            device
                .Vk.CreateSemaphore(
                    device: device.Device,
                    pCreateInfo: &semaphoreInfo,
                    pAllocator: null,
                    pSemaphore: out Semaphore semaphore
                )
                .Check("vkCreateSemaphore");
            device.SetName(ObjectType.Semaphore, semaphore.Handle, $"render finished {renderFinished.Count}");
            renderFinished.Add(semaphore);
        }
    }

    /// <summary>
    /// Whether swapchain images of <paramref name="usage"/> and <paramref name="format"/> can be captured. The capture
    /// pass copies them, so they must allow transfer reads. A capture hands its sink 4 bytes per pixel, red, green and
    /// blue with sRGB encoding, so the format must be one of the four 8-bit formats whose bytes are that, in RGBA or
    /// BGRA order. A surface that offers none of them (a 10-bit or a float format) cannot be captured.
    /// </summary>
    internal static bool CanCaptureImages(ImageUsageFlags usage, Format format) =>
        (usage & ImageUsageFlags.TransferSrcBit) != 0
        && format is Format.B8G8R8A8Srgb or Format.R8G8B8A8Srgb or Format.B8G8R8A8Unorm or Format.R8G8B8A8Unorm;

    private SurfaceFormatKHR ChooseFormat()
    {
        uint count = 0;
        surfaceApi
            .GetPhysicalDeviceSurfaceFormats(
                physicalDevice: device.PhysicalDevice,
                surface: device.Surface,
                pSurfaceFormatCount: &count,
                pSurfaceFormats: null
            )
            .Check("vkGetPhysicalDeviceSurfaceFormatsKHR");
        var formats = new SurfaceFormatKHR[count];
        fixed (SurfaceFormatKHR* p = formats)
        {
            surfaceApi
                .GetPhysicalDeviceSurfaceFormats(
                    physicalDevice: device.PhysicalDevice,
                    surface: device.Surface,
                    pSurfaceFormatCount: &count,
                    pSurfaceFormats: p
                )
                .Check("vkGetPhysicalDeviceSurfaceFormatsKHR");
        }

        if (count == 0)
            throw new NotSupportedException("The surface reports no formats.");
        // An sRGB format lets the hardware apply the transfer curve; UNORM falls back to the shader.
        foreach (
            Format preferred in (Format[])
                [Format.B8G8R8A8Srgb, Format.R8G8B8A8Srgb, Format.B8G8R8A8Unorm, Format.R8G8B8A8Unorm]
        )
        foreach (SurfaceFormatKHR format in formats)
            if (format.Format == preferred && format.ColorSpace == ColorSpaceKHR.SpaceSrgbNonlinearKhr)
                return format;

        return formats[0];
    }

    private PresentModeKHR ChoosePresentMode()
    {
        if (vsync)
            return PresentModeKHR.FifoKhr;
        uint count = 0;
        surfaceApi
            .GetPhysicalDeviceSurfacePresentModes(
                physicalDevice: device.PhysicalDevice,
                surface: device.Surface,
                pPresentModeCount: &count,
                pPresentModes: null
            )
            .Check("vkGetPhysicalDeviceSurfacePresentModesKHR");
        var modes = new PresentModeKHR[count];
        fixed (PresentModeKHR* p = modes)
        {
            surfaceApi
                .GetPhysicalDeviceSurfacePresentModes(
                    physicalDevice: device.PhysicalDevice,
                    surface: device.Surface,
                    pPresentModeCount: &count,
                    pPresentModes: p
                )
                .Check("vkGetPhysicalDeviceSurfacePresentModesKHR");
        }

        if (modes.Contains(PresentModeKHR.MailboxKhr))
            return PresentModeKHR.MailboxKhr;
        if (modes.Contains(PresentModeKHR.ImmediateKhr))
            return PresentModeKHR.ImmediateKhr;
        return PresentModeKHR.FifoKhr;
    }

    private void DestroyViews()
    {
        foreach (GpuImage image in images)
            image.Dispose();
        images = [];
    }

    public void Dispose()
    {
        DestroyViews();
        if (swapchain.Handle != 0)
            api.DestroySwapchain(device.Device, swapchain, null);
        swapchain = default;
        foreach (Semaphore semaphore in renderFinished)
            device.Vk.DestroySemaphore(device.Device, semaphore, null);
        renderFinished.Clear();
    }

    /// <summary>A swapchain image that a frame acquired, by its index, and the frame slot whose semaphore the acquire signals.</summary>
    private readonly record struct HeldImage(uint Index, int Slot);
}
