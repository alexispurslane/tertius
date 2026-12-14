using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The noise phase of the renderer (<see cref="RendererOptions.NoiseSeed"/>): a seed moves the random draws of a frame and
/// leaves its reset alone. The cross-phase gate (<see cref="NoisePhases"/>) renders each measure at five seeds, so a seed
/// must change what a frame's rays and probes draw, must leave the probes' cache ages alone, and must draw the same rays
/// each time it renders.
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
        VulkanRenderer renderer = Renderer(seed);
        try
        {
            renderer.Render(FloorBelowABlock(renderer), 1f);
            return (renderer.ReadImage(renderer.ScreenTraceImages.Specular.Sample(0)), renderer.LastDraw.Reset);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The screen probes' records after the first frame of the scene of <see cref="FirstSample"/> at
    /// <paramref name="seed"/>, and the count of the hash grid cache's active cells after <see cref="CacheFrames"/> frames
    /// of the same still view.
    /// </summary>
    private static (float[] Records, uint ActiveCells) Probes(uint seed)
    {
        VulkanRenderer renderer = Renderer(seed);
        try
        {
            RenderSnapshot scene = FloorBelowABlock(renderer);
            renderer.Render(scene, 1f);
            float[] records = renderer.ReadScreenProbes().Records;
            for (int frame = 1; frame < CacheFrames; frame++)
                renderer.Render(scene, 1f);
            return (records, renderer.ReadScreenProbeCacheActiveCells());
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>The frames of a still view after which the cache's active cells are counted: past the cache's decay of 30 frames.</summary>
    private const int CacheFrames = 48;

    private static VulkanRenderer Renderer(uint seed) =>
        Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: true,
            upscaling: new NoUpscaling(),
            warmUpFrames: 0,
            noiseSeed: seed
        );

    /// <summary>A glossy floor of roughness 0.2 below a glowing block 8 m ahead, seen 15° down.</summary>
    private static RenderSnapshot FloorBelowABlock(VulkanRenderer renderer)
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
        return scene;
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

    /// <summary>
    /// A seed moves the probes' draws: the probe that each tile places sits on another of the tile's pixels, and its rays
    /// take other directions (screen_probe_place.comp and the probes' other draws read <c>probeNoiseIndex()</c>).
    /// </summary>
    [Fact]
    public void ASeedMovesWhereTheFirstFramesProbesSit()
    {
        float[] unseeded = Probes(seed: 0).Records;
        float[] seeded = Probes(seed: 37).Records;

        int moved = unseeded.Zip(seeded).Count(pair => pair.First != pair.Second);
        TestReport.Write($"probe record values moved by seed 37: {moved} of {unseeded.Length}");
        moved.Should().BeGreaterThan(unseeded.Length / 4, "seed 37 places the probes on other pixels than seed 0");
    }

    /// <summary>
    /// A seed leaves the probes' cache ages alone: after a still view of <see cref="CacheFrames"/> frames, the hash grid
    /// cache keeps as many active cells at seed 37 as at seed 0, within <see cref="ActiveCellsShare"/>. The cells' heads and
    /// the sweep's decay read the plain frame index. A head that took the seeded index would lie 37 frames in the future of
    /// the sweep's frame index, so the sweep would drop the cell as older than the decay.
    /// </summary>
    [Fact]
    public void ASeedKeepsTheProbesCacheCells()
    {
        uint unseeded = Probes(seed: 0).ActiveCells;
        uint seeded = Probes(seed: 37).ActiveCells;

        TestReport.Write($"active cache cells after {CacheFrames} frames: {unseeded} at seed 0, {seeded} at seed 37");
        unseeded.Should().BeGreaterThan(1000, "the probes' rays fill the cache");
        ((float)seeded)
            .Should()
            .BeInRange(
                unseeded / (1 + ActiveCellsShare),
                unseeded * (1 + ActiveCellsShare),
                "the seed moves the rays, not the cells' ages"
            );
    }

    /// <summary>The most relative difference of the active cells' counts at two seeds.</summary>
    private const float ActiveCellsShare = 0.25f;
}
