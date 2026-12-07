using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Renderers that borrow one device in turn, as the GPU tests of one process do (ARCHITECTURE.md, "Device objects"):
/// the device outlives each renderer, a later renderer makes no immutable object again, and no renderer sees what an
/// earlier one drew or reported. Each test makes its own device.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class BorrowedDeviceTests
{
    private static VulkanDevice NewDevice() =>
        VulkanDevice.Create(validation: true, surfaceExtensions: [], createSurface: null, everyMessage: true);

    private static RendererOptions Options(bool validation = true) =>
        new()
        {
            Validation = validation,
            Width = 96,
            Height = 64,
            Impostors = false,
            Exposure = new FixedExposure(0),
            Bloom = new NoBloom(),
            Upscaling = new NoUpscaling(),
            EnvironmentMap = new NoEnvironmentMap(),
        };

    /// <summary>A lit box 4 m ahead in a renderer's own mesh and material, tinted <paramref name="color"/>.</summary>
    private static RenderSnapshot Box(VulkanRenderer renderer, Vector4 color)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId paint = renderer.CreateMaterial(MaterialDesc.Color(color, roughness: 0.5f));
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

    [Fact]
    public void ASecondRendererWithTheSameOptionsAddsNoObjectToTheDevicesStore()
    {
        using VulkanDevice device = NewDevice();
        var first = VulkanRenderer.CreateHeadless(Options(), borrow: () => device);
        Gpu.DisposeAndAssertClean(first);
        int made = device.Objects.Count;

        var second = VulkanRenderer.CreateHeadless(Options(), borrow: () => device);
        int afterSecond = device.Objects.Count;
        Gpu.DisposeAndAssertClean(second);

        made.Should().BePositive();
        afterSecond
            .Should()
            .Be(made, "every pipeline, layout and sampler of the second renderer is one of the first's");
    }

    [Fact]
    public void ARendererOnABorrowedDeviceLeavesTheDeviceToTheNextRenderer()
    {
        using VulkanDevice device = NewDevice();
        Gpu.DisposeAndAssertClean(VulkanRenderer.CreateHeadless(Options(), borrow: () => device));

        var next = VulkanRenderer.CreateHeadless(Options(), borrow: () => device);
        try
        {
            Capture image = Gpu.RenderAndCapture(renderer: next, snapshot: Box(next, Vector4.One), name: "next");

            image.Width.Should().Be(96);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(next);
        }
    }

    [Fact]
    public void ASceneRendersTheSameImageOnADeviceThatAnotherRendererUsedAsOnAFreshDevice()
    {
        byte[] Render(VulkanDevice device)
        {
            var renderer = VulkanRenderer.CreateHeadless(Options(), borrow: () => device);
            try
            {
                return Gpu.RenderAndCapture(
                    renderer: renderer,
                    snapshot: Box(renderer, new(x: 0.8f, y: 0.6f, z: 0.4f, w: 1f)),
                    name: "box"
                ).Rgba;
            }
            finally
            {
                Gpu.DisposeAndAssertClean(renderer);
            }
        }

        byte[] fresh;
        using (VulkanDevice device = NewDevice())
            fresh = Render(device);
        using VulkanDevice used = NewDevice();
        // Another scene first, in other meshes, materials and colors.
        var other = VulkanRenderer.CreateHeadless(Options(), borrow: () => used);
        Gpu.RenderAndCapture(
            renderer: other,
            snapshot: Box(other, new(x: 0.1f, y: 0.9f, z: 0.2f, w: 1f)),
            name: "other"
        );
        Gpu.DisposeAndAssertClean(other);

        byte[] after = Render(used);

        after.Should().Equal(fresh);
    }

    [Fact]
    public void ARendererReportsOnlyTheValidationMessagesThatCameAfterItWasMade()
    {
        using VulkanDevice device = NewDevice();
        device.Log.Add("[error] an earlier renderer's message");

        var renderer = VulkanRenderer.CreateHeadless(Options(), borrow: () => device);

        renderer.ValidationMessages.Should().BeEmpty();
        Gpu.DisposeAndAssertClean(renderer);
    }

    [Fact]
    public void ARendererWhoseValidationDiffersFromTheBorrowedDevicesIsRefused()
    {
        using VulkanDevice device = NewDevice();

        Action create = () => VulkanRenderer.CreateHeadless(Options(validation: false), borrow: () => device);

        create.Should().ThrowExactly<ArgumentException>();
    }
}

/// <summary>
/// The guard of <see cref="SharedGpuDevice"/>: only the collections that run one test at a time may borrow it. This
/// class has a collection of its own, as every class without a collection attribute does.
/// </summary>
public sealed class SharedGpuDeviceGuardTests
{
    [Fact]
    public void ATestOutsideTheCollectionsThatRunOneTestAtATimeCannotBorrowTheSharedDevice()
    {
        Func<VulkanDevice> borrow = () => SharedGpuDevice.Device;

        borrow.Should().ThrowExactly<InvalidOperationException>().WithMessage("*'GPU' and 'Process environment'*");
    }
}
