using System.Numerics;
using Silk.NET.Vulkan;
using Silk.NET.Vulkan.Extensions.EXT;
using Silk.NET.Vulkan.Extensions.KHR;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// A windowed frame that throws after it acquired its swapchain image, and draws again (#392). The acquire is the one
/// step of a frame that the present engine acts on before the frame's submission: it signals the slot's image-available
/// semaphore and hands the frame an image, which only a present gives back. So a retry must neither acquire again on that
/// semaphore nor leave the image unpresented. The swapchain here is on a headless surface (VK_EXT_headless_surface), so
/// the tests run with no window.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed unsafe class SwapchainRetryTests
{
    private const int Width = 320;
    private const int Height = 180;

    /// <summary>
    /// Regression test of #392: ten frames throw after their acquire, each draws again, and the validation layer reports
    /// nothing. Afterwards the swapchain gives out every one of its images, as it does after a flight with no throw.
    /// </summary>
    [Fact]
    public void FramesThatThrowAfterTheirAcquireDrawAgainAndLoseNoSwapchainImage()
    {
        // Given a windowed renderer whose test pass throws in the first try of ten frames
        using var flight = new Flight();
        for (int retry = 0; retry < 10; retry++)
        {
            // When the frame throws after its acquire, and the next call draws it again
            flight.Throw();
            flight.Draw();
        }

        // Then every swapchain image is free to acquire again
        flight
            .FreeImages()
            .Should()
            .Be(flight.Images, "each retried frame presented the image that its first try acquired");
    }

    /// <summary>
    /// A frame throws after its acquire, and the renderer is disposed before any retry. The validation layer reports
    /// nothing, at the renderer's end or at the device's.
    /// </summary>
    [Fact]
    public void ARendererDisposedAfterAFrameThrewAfterItsAcquireEndsWithNoValidationMessage()
    {
        // Given a windowed renderer that drew a frame
        using var flight = new Flight();

        // When the next frame throws after its acquire, and the renderer ends
        flight.Throw();
        Action end = flight.Dispose;

        // Then no layer message is reported
        end.Should().NotThrow();
    }

    /// <summary>
    /// A frame throws after its acquire, the window then changes size, and the frame draws again. The retry and the frames
    /// after it draw with no validation message, and afterwards the swapchain gives out every one of its images.
    /// </summary>
    [Fact]
    public void AFrameThatThrowsAfterItsAcquireDrawsAgainAfterTheWindowChangedSize()
    {
        // Given a windowed renderer whose frame threw after its acquire
        using var flight = new Flight();
        flight.Throw();

        // When the window changes size before the retry, and the renderer draws three frames
        flight.Renderer.Resize(Width * 2, Height * 2);
        for (int frame = 0; frame < 3; frame++)
            flight.Draw();

        // Then the frames draw at the new size, and every swapchain image is free to acquire again
        flight.Target.Extent.Should().Be(new Extent2D(Width * 2, Height * 2));
        flight.FreeImages().Should().Be(flight.Images, "the held image was presented or retired with its swapchain");
    }

    /// <summary>
    /// The model check of the acquire's lifecycle: seeded sequences of drawn frames, frames that throw after their acquire
    /// and changes of the window's size, each ending with a drawn frame. The naive model of the present engine: a drawn
    /// frame presents the image that its frame acquired, so after it the renderer holds no image, and a thrown frame's image
    /// waits for the frame's retry. The validation layer reports nothing after any step, and at the end every swapchain
    /// image is free to acquire.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void AnySequenceOfDrawnFramesThrownFramesAndResizesLosesNoSwapchainImage(int seed)
    {
        var random = new Random(seed);
        using var flight = new Flight();
        var steps = new List<string>();
        for (int step = 0; step < 16; step++)
        {
            switch (random.Next(3))
            {
                case 0:
                    steps.Add("draw");
                    flight.Draw();
                    break;
                case 1:
                    steps.Add("throw");
                    flight.Throw();
                    break;
                default:
                    int scale = 1 + random.Next(2);
                    steps.Add($"resize ×{scale}");
                    flight.Renderer.Resize(Width * scale, Height * scale);
                    break;
            }
        }

        flight.Draw();
        flight
            .FreeImages()
            .Should()
            .Be(flight.Images, "after the steps {0} the renderer holds no image", string.Join(", ", steps));
    }

    /// <summary>
    /// A renderer that draws a lit box into a swapchain on a headless surface of its own device, with a test pass at the
    /// end of the frame that throws when armed. Each step checks that the validation layer stayed silent.
    /// </summary>
    private sealed class Flight : IDisposable
    {
        private readonly VulkanDevice device;
        private readonly ThrowsOnce thrower = new();
        private readonly RenderSnapshot snapshot;
        private bool disposed;
        private int tick;

        public Flight()
        {
            device = VulkanDevice.Create(
                validation: true,
                surfaceExtensions: [KhrSurface.ExtensionName, ExtHeadlessSurface.ExtensionName],
                createSurface: CreateHeadlessSurface,
                everyMessage: true
            );
            var options = new RendererOptions
            {
                Validation = true,
                Width = Width,
                Height = Height,
                Impostors = false,
                Exposure = new FixedExposure(0),
                Bloom = new NoBloom(),
                Upscaling = new NoUpscaling(),
                EnvironmentMap = new NoEnvironmentMap(),
            };
            SwapchainTarget? made = null;
            Renderer = VulkanRenderer.CreateOffscreen(
                options: options,
                createOutput: (d, _, extent) =>
                    made = new SwapchainTarget(device: d, extent: extent, vsync: false, upscaling: options.Upscaling),
                headless: false,
                borrow: () => device
            );
            Target = made ?? throw new InvalidOperationException("The renderer made no output.");
            Renderer.Graph.Add(FrameGraph.Stage.Readback, thrower);
            snapshot = Box(Renderer);
            Draw();
        }

        public VulkanRenderer Renderer { get; }

        public SwapchainTarget Target { get; }

        /// <summary>How many images the swapchain has.</summary>
        public int Images
        {
            get
            {
                uint count = 0;
                device
                    .SwapchainApi!.GetSwapchainImages(
                        device: device.Device,
                        swapchain: Target.Handle,
                        pSwapchainImageCount: &count,
                        pSwapchainImages: null
                    )
                    .Check("vkGetSwapchainImagesKHR");
                return (int)count;
            }
        }

        /// <summary>Draws the next tick, and checks that the layer stayed silent.</summary>
        public void Draw()
        {
            snapshot.Time = tick++ / 60.0;
            Renderer.Render(snapshot, 1f);
            Gpu.AssertClean(Renderer);
        }

        /// <summary>Makes the first try of the next tick throw after its acquire, and checks that the layer stayed silent.</summary>
        public void Throw()
        {
            snapshot.Time = tick / 60.0;
            thrower.Armed = true;
            Action failedTry = () => Renderer.Render(snapshot, 1f);
            failedTry.Should().Throw<RetriedFrame>();
            Gpu.AssertClean(Renderer);
        }

        /// <summary>
        /// How many images of the swapchain the test can acquire at once, after the device has finished every frame: each
        /// acquire waits for no image and signals a fence of its own. The images stay acquired, so this ends the flight's
        /// drawing.
        /// </summary>
        public int FreeImages()
        {
            device.WaitIdle();
            var fences = new List<Fence>();
            try
            {
                for (int attempt = 0; attempt < 64; attempt++)
                {
                    var info = new FenceCreateInfo { SType = StructureType.FenceCreateInfo };
                    device
                        .Vk.CreateFence(
                            device: device.Device,
                            pCreateInfo: &info,
                            pAllocator: null,
                            pFence: out Fence fence
                        )
                        .Check("vkCreateFence");
                    uint index;
                    Result result = device.SwapchainApi!.AcquireNextImage(
                        device: device.Device,
                        swapchain: Target.Handle,
                        timeout: 0,
                        semaphore: default,
                        fence: fence,
                        pImageIndex: &index
                    );
                    if (result is not (Result.Success or Result.SuboptimalKhr))
                    {
                        device.Vk.DestroyFence(device.Device, fence, null);
                        break;
                    }

                    fences.Add(fence);
                }

                if (fences.Count > 0)
                {
                    Fence[] all = [.. fences];
                    fixed (Fence* p = all)
                        device
                            .Vk.WaitForFences(
                                device: device.Device,
                                fenceCount: (uint)all.Length,
                                pFences: p,
                                waitAll: true,
                                timeout: ulong.MaxValue
                            )
                            .Check("vkWaitForFences");
                }

                return fences.Count;
            }
            finally
            {
                foreach (Fence fence in fences)
                    device.Vk.DestroyFence(device.Device, fence, null);
            }
        }

        /// <summary>Ends the renderer and the device, and fails if the layer reported anything at either end.</summary>
        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            Gpu.DisposeAndAssertClean(Renderer);
            device.Dispose();
            device.Log.Snapshot().Should().BeEmpty("the validation layer must stay silent at the device's end");
        }

        private static SurfaceKHR CreateHeadlessSurface(Instance instance)
        {
            var vk = Vk.GetApi();
            if (!vk.TryGetInstanceExtension(instance, out ExtHeadlessSurface headless))
                throw new NotSupportedException("VK_EXT_headless_surface is not available.");
            var info = new HeadlessSurfaceCreateInfoEXT { SType = StructureType.HeadlessSurfaceCreateInfoExt };
            headless
                .CreateHeadlessSurface(
                    instance: instance,
                    pCreateInfo: &info,
                    pAllocator: null,
                    pSurface: out SurfaceKHR surface
                )
                .Check("vkCreateHeadlessSurfaceEXT");
            return surface;
        }

        /// <summary>A lit box 4 m ahead.</summary>
        private static RenderSnapshot Box(VulkanRenderer renderer)
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId paint = renderer.CreateMaterial(
                MaterialDesc.Color(new Vector4(x: 0.8f, y: 0.3f, z: 0.2f, w: 1), roughness: 0.5f)
            );
            RenderSnapshot snapshot = Gpu.Snapshot(new(0.3f, 1f, 0.4f));
            snapshot.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: paint,
                    position: new(0, 0, -4),
                    scale: new(2, 2, 2),
                    chainDepth: TestChains.CamerasFrame,
                    entity: 1
                )
            );
            return snapshot;
        }
    }

    /// <summary>A pass at the end of the frame, after the acquire, that throws once when armed.</summary>
    private sealed class ThrowsOnce : RenderPass
    {
        public bool Armed { get; set; }

        public override string Name => "throws once";

        public override void Record(FrameContext context)
        {
            if (!Armed)
                return;
            Armed = false;
            throw new RetriedFrame();
        }
    }

    private sealed class RetriedFrame() : Exception("The test throws in the first try of a frame.");
}
