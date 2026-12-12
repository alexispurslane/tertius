using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// A white metal floor under a uniform sky (#286): every direction brings the sky's light, so a metal whose compensated
/// albedo is 1 reflects exactly the sky's light at every view angle, at every roughness. The eye stands pitched 15° down,
/// and the floor's rows from just below the horizon to the bottom are read in bands of <see cref="BandRows"/>. The probes
/// serve the floor's reflection from roughness 0.25 up. Two sky levels, one far below the display level of 1 at which
/// the probes' sparkle weight takes light and one at it, check that neither the cells' directions nor their weights lose
/// light under a sky with an exact answer.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class UniformSkyReflectionTests(ITestOutputHelper output)
{
    /// <summary>The floor's first row, just below the horizon of the eye pitched 15° down, and the rows of one band.</summary>
    private const int FirstRow = 110,
        BandRows = 20;

    /// <summary>The frames before the read: the probes' histories and cache settle.</summary>
    private const int SettlingFrames = 64;

    /// <summary>The most that any band's light may differ from the sky's, as a share of the sky's.</summary>
    private const float SkyShare = 0.03f;

    /// <summary>
    /// Under a uniform sky of <paramref name="sky"/>, a white metal floor of roughness <paramref name="roughness255"/>/255
    /// reflects the sky's light within <see cref="SkyShare"/> in every band of rows.
    /// </summary>
    [Theory]
    [InlineData(0.05f, 64)]
    [InlineData(0.05f, 128)]
    [InlineData(0.05f, 204)]
    [InlineData(1f, 64)]
    [InlineData(1f, 128)]
    [InlineData(1f, 204)]
    public void AWhiteMetalFloorUnderAUniformSkyReflectsTheSkysLightInEveryBand(float sky, int roughness255)
    {
        float[] rgba = FloorUnderAUniformSky(sky, roughness255 / 255f);
        var shares = new List<float>();
        for (int top = FirstRow; top + BandRows <= Height; top += BandRows)
        {
            float share = BandMean(rgba, top) / sky;
            shares.Add(share);
            output.WriteLine(
                $"sky {sky}, roughness {roughness255 / 255f:F2}, rows {top}-{top + BandRows - 1}: {share:F4} of the sky"
            );
        }
        shares
            .Should()
            .OnlyContain(
                s => s >= 1 - SkyShare && s <= 1 + SkyShare,
                "a white metal reflects a uniform sky's own light in every direction"
            );
    }

    private static float[] FloorUnderAUniformSky(float sky, float roughness)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: true,
            upscaling: new NoUpscaling()
        );
        try
        {
            RenderSnapshot scene = Gray(sky);
            scene.Camera.Rotation = Gpu.PitchDown(15 * MathF.PI / 180);
            scene.Camera.PreviousRotation = scene.Camera.Rotation;
            scene.Instances.Add(Floor(renderer, Mirror(roughness)));
            for (int frame = 0; frame < SettlingFrames; frame++)
            {
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
            }
            return renderer.ReadHdr();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static float BandMean(float[] rgba, int top)
    {
        float sum = 0;
        for (int y = top; y < top + BandRows; y++)
        for (int x = 0; x < Width; x++)
            sum += At(rgba, (x, y)).Y;
        return sum / (BandRows * Width);
    }
}
