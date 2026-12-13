using System.Numerics;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The noise phase of the renderer (<see cref="RendererOptions.NoiseSeed"/>): a seed moves the random draws of a frame and
/// leaves its reset alone. The cross-phase gate (<see cref="NoisePhases"/>) renders each measure at five seeds, so a seed
/// must change what a frame's rays draw, and a seed must draw the same rays each time it renders.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class NoiseSeedRenderTests
{
    /// <summary>
    /// The reflection rays' sample of the first frame of a glossy floor of roughness 0.2 below a glowing block, rendered
    /// at <paramref name="seed"/>, and whether that frame reset its histories. The still has no warm-up draws, so its one
    /// draw is the draw that resets.
    /// </summary>
    private static (float[] Sample, bool Reset) FirstSample(uint seed)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: true,
            upscaling: new NoUpscaling(),
            warmUpFrames: 0,
            noiseSeed: seed
        );
        try
        {
            RenderSnapshot scene = Dark();
            scene.Instances.Add(Floor(renderer, Mirror(0.2f)));
            scene.Instances.Add(
                Block(
                    box: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                    material: Glow(renderer, new(3, 2.8f, 2.4f)),
                    center: new(0, FloorHeight + 1.25f, -8),
                    size: new(2.4f, 2.5f, 0.2f)
                )
            );
            scene.Camera.Rotation = Gpu.PitchDown(15 * MathF.PI / 180);
            scene.Camera.PreviousRotation = scene.Camera.Rotation;
            renderer.Render(scene, 1f);
            return (renderer.ReadImage(renderer.ScreenTraceImages.Specular.Sample(0)), renderer.LastDraw.Reset);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void ASeedMovesTheFirstFramesRaySampleAndTheFrameStillResets()
    {
        (float[] Sample, bool Reset) unseeded = FirstSample(seed: 0);
        (float[] Sample, bool Reset) seeded = FirstSample(seed: 37);

        unseeded.Reset.Should().BeTrue("the first frame resets every history");
        seeded.Reset.Should().BeTrue("the seed leaves the reset alone");
        unseeded.Sample.Count(value => value > 0).Should().BeGreaterThan(1000, "the floor reflects the glowing block");
        int moved = unseeded.Sample.Zip(seeded.Sample).Count(pair => pair.First != pair.Second);
        moved.Should().BeGreaterThan(1000, "seed 37 draws other rays than seed 0 in the same first frame");
    }

    [Fact]
    public void ASeedDrawsTheSameRaysEachTimeItRenders()
    {
        float[] first = FirstSample(seed: 37).Sample;
        float[] again = FirstSample(seed: 37).Sample;

        again.Should().Equal(first, "the seed, not the run, picks the rays");
    }
}
