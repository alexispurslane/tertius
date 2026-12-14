namespace Tertius.Rendering.Tests;

/// <summary>
/// The scratch images that the signals share (<see cref="SignalScratch"/>, #8): a renderer keeps scratch images only for
/// the parts of the signals that it has, so no image waits in device memory for a part that no signal draws.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class SignalScratchTests
{
    private const int Width = 64,
        Height = 36;

    [Fact]
    public void ARendererWhoseReflectionsAreItsOnlySignalKeepsScratchForOnePart()
    {
        VulkanRenderer renderer = Gpu.Headless(width: Width, height: Height, screenTrace: ScreenTrace.Default);
        try
        {
            renderer.SignalScratchParts.Should().Be(1, "the reflections, the renderer's one signal, have one part");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void ARendererWithoutTheScreenTracerKeepsNoScratch()
    {
        VulkanRenderer renderer = Gpu.Headless(width: Width, height: Height, screenTrace: new NoScreenTrace());
        try
        {
            renderer.SignalScratchParts.Should().Be(0, "without the screen tracer the renderer has no signal");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void ASignalOfTwoPartsGrowsTheScratchToTwoParts()
    {
        VulkanRenderer renderer = Gpu.Headless(width: Width, height: Height, screenTrace: ScreenTrace.Default);
        try
        {
            renderer.CreateSignal(parameters: AccumulatorRenderTests.DiffuseTestSignal, name: "test", parts: 2);

            renderer.SignalScratchParts.Should().Be(2, "the new signal accumulates two parts");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void AResizeKeepsTheScratchOfOnePart()
    {
        VulkanRenderer renderer = Gpu.Headless(width: Width, height: Height, screenTrace: ScreenTrace.Default);
        try
        {
            renderer.ResizeTargets(new(Width * 2, Height * 2));

            renderer.SignalScratchParts.Should().Be(1, "a resize makes the images of the parts that the scratch held");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
