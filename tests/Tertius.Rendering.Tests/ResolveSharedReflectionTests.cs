using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The resolve's weight of a reflection ray at a pixel that takes it (#284): the pixel's own lobe toward the ray's hit
/// over the density with which the tracing pixel drew it, in the ratio estimate Σ w L / Σ w.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ResolveSharedReflectionTests
{
    /// <summary>A roughness of about 0.2 that 8 bits hold, below the hand-over band: the specular sample is the reflection ray's alone.</summary>
    private const float Roughness = 51 / 255f;

    /// <summary>
    /// How far a sample may lie from the one that the recorded densities predict, as a share of it. A record holds log2
    /// of its density as a half float, whose step is 1/128 stop at the floor's log2 densities, from 8 to 16. The Vulkan
    /// spec lets packHalf2x16 round toward zero, as RADV does (issue #131), so each record can lie one whole step, 0.54 %,
    /// from its density, and the own ray's and the shared ray's records can lie apart by two steps. The rest is room for
    /// the float rounding of the weights.
    /// </summary>
    private const float RecordedDensityShare = 0.015f;

    /// <summary>
    /// The ratio estimate cancels the weights' scale: rays of one light give that light, whatever density the tracer
    /// recorded for them and whatever the pixel's material factor. A mean of weighed rays gave the light times the
    /// weight, which a recorded density 4 times too high made 4 times too dark.
    /// </summary>
    [Theory]
    [InlineData("shared_reflection_setup_low.comp")]
    [InlineData("shared_reflection_setup_high.comp")]
    public void APixelsSampleOfRaysOfOneLightIsThatLightWhateverDensityTheTracerRecorded(string sharedSetup)
    {
        float[] shared = SpecularSamples(sharedSetup);

        int compared = 0;
        for (int at = 0; at < shared.Length; at += 4)
        {
            if (!InsideAGroupOnTheFloor(shared, at / 4))
                continue;
            for (int channel = 0; channel < 3; channel++)
                shared[at + channel]
                    .Should()
                    .BeApproximately(1, 1e-5f, "every ray that the pixel takes brings a light of 1");
            compared++;
        }
        compared.Should().BeGreaterThan(12_000, "the floor fills the lower half of the image");
    }

    /// <summary>
    /// A ray counts over the density with which its sender drew it: shared rays recorded at 16 times the density weigh 16
    /// times less against the pixel's own ray. Each floor pixel inside a group takes its own ray of light 1 and four
    /// shared rays of no light, so its sample is 1 / (1 + B), where B is the shared rays' weight over the own ray's. At a
    /// quarter of the density B is 16 times what it is at 4 times the density, and the one sample predicts the other.
    /// </summary>
    [Fact]
    public void APixelWeighsASharedRayOverTheDensityThatItsSenderRecorded()
    {
        float[] low = SpecularSamples("shared_reflection_setup_own_dark_low.comp");
        float[] high = SpecularSamples("shared_reflection_setup_own_dark_high.comp");

        int compared = 0,
            apart = 0;
        for (int at = 0; at < low.Length; at += 4)
        {
            if (!InsideAGroupOnTheFloor(low, at / 4))
                continue;
            float predicted = 1 / (1 + (1 / low[at] - 1) / 16);
            high[at]
                .Should()
                .BeApproximately(
                    predicted,
                    RecordedDensityShare * predicted,
                    "the shared rays' weight falls 16 times from a quarter of the density to 4 times it"
                );
            if (high[at] - low[at] > 0.1f)
                apart++;
            compared++;
        }
        compared.Should().BeGreaterThan(12_000, "the floor fills the lower half of the image");
        apart.Should().BeGreaterThan(compared / 2, "the shared rays count far more at a quarter of the density");
    }

    /// <summary>
    /// The resolve takes a block's ray only where the block's chosen pixel is the pixel or fits it (#255). Every block's
    /// ray runs along the floor's mirror direction, so a floor pixel would weigh a wall block's ray as its own. Only the
    /// rule keeps the wall's rays out of the floor's samples along the crease.
    /// </summary>
    [Fact]
    public void AFloorPixelTakesNoRayOfABlockWhoseChosenPixelLiesOnTheWallBesideIt()
    {
        float[] dim = SpecularSamples("fitting_rays_setup_dim_wall.comp", wall: true);
        float[] bright = SpecularSamples("fitting_rays_setup_bright_wall.comp", wall: true);

        int lit = Enumerable.Range(0, dim.Length / 4).Count(pixel => dim[4 * pixel] > 0);
        lit.Should().BeGreaterThan(Width * Height / 4, "the floor's pixels take the floor blocks' rays");
        bright.Should().Equal(dim, "no floor pixel takes the light of a ray whose chosen pixel lies on the wall");
    }

    /// <summary>
    /// The rays estimate the light of the pixel's own 7.2° core, L_rays(core) of reflection_core.glsl, and the probes carry
    /// the rest of the lobe (#281). So a ray toward a hit outside the pixel's core counts at no weight, however much of
    /// the pixel's lobe lies along it. Every block's ray of no light turns 40° from the mirror direction, and each floor
    /// pixel's sample is its own ray's light of 1. At roughness 0.38, where the lobe is wider than the core, a pixel that
    /// weighed those rays by its whole lobe took a share of their dark into its sample.
    /// </summary>
    /// <summary>The height of the ceiling's underside over the eye, in m: 2.5 m above the floor.</summary>
    private const float CeilingHeight = 1f;

    /// <summary>
    /// How far a rebuilt hit may lie from the ceiling, in m: the float rounding of a hit 50 m away, about 10^-5 m, with
    /// room. Two origins that differ by their offset rules put the rebuilt hits millimetres to centimetres off.
    /// </summary>
    private const float RebuiltHitTolerance = 5e-4f;

    /// <summary>
    /// The resolve rebuilds a borrowed ray's hit from its sender's origin, its direction and its recorded hit distance
    /// (#340). That origin must be the one that the ray was traced from: then the rebuilt hit lies where the ray hit.
    /// Under a flat ceiling every ray that rises from the mirror floor and hits something hits the ceiling, so every
    /// rebuilt hit lies at the ceiling's height.
    /// </summary>
    [Fact]
    public void ABorrowedRaysHitRebuiltFromItsSendersOriginLiesWhereTheRayHit()
    {
        // Given a mirror floor under a flat ceiling
        VulkanRenderer renderer = Gpu.Headless(width: Width, height: Height, screenTrace: RaysToHalf, warmUpFrames: 0);
        float[] blocks;
        try
        {
            RenderSnapshot scene = Gpu.Snapshot(new(0.3f, 1f, 0.4f), starIrradiance: 3);
            scene.Instances.Add(Floor(renderer, Mirror(roughness: 0.3f)));
            scene.Instances.Add(
                Block(
                    box: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                    material: renderer.CreateMaterial(
                        new MaterialDesc(BaseColor: new(x: 0.5f, y: 0.5f, z: 0.5f, w: 1), Roughness: 0.8f)
                    ),
                    center: new(0, CeilingHeight + 0.25f, -20),
                    size: new(60, 0.5f, 60)
                )
            );
            // When the tracer traces the floor's reflection rays, and the probe rebuilds each block ray's hit
            var probe = ScreenTraceProbe.On(renderer, "rebuilt_hit_probe.comp");
            renderer.Render(scene, 1f);
            blocks = probe.Read();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }

        // Then every rebuilt hit lies on the ceiling
        (float Height, float Distance)[] hits =
        [
            .. from y in Enumerable.Range(0, Height / 2)
            from x in Enumerable.Range(0, Width / 2)
            let at = 4 * (y * Width + x)
            where blocks[at + 1] == 1
            select (blocks[at], blocks[at + 2]),
        ];
        hits.Length.Should().BeGreaterThan(Width * Height / 32, "the floor fills the lower half of the blocks");
        hits.Should()
            .OnlyContain(
                hit => MathF.Abs(hit.Height - CeilingHeight) <= RebuiltHitTolerance,
                "the resolve rebuilds each hit from the origin that its ray started at"
            );
    }

    [Fact]
    public void APixelGivesARayOutsideItsCoreNoWeight()
    {
        float[] samples = SpecularSamples("core_reflection_setup_turned.comp", roughness: 97 / 255f);

        int compared = 0;
        for (int at = 0; at < samples.Length; at += 4)
        {
            if (samples[at] <= 0)
                continue;
            samples[at].Should().BeApproximately(1, 1e-5f, "only the pixel's own ray lies inside its core");
            compared++;
        }
        compared.Should().BeGreaterThan(Width * Height / 4, "the floor fills the lower half of the image");
    }

    /// <summary>
    /// Whether the four nearest blocks of <paramref name="pixel"/>, whose rays its sample takes where they fit it, all lie
    /// in its group of 2 x 2 blocks, which hold one ray (shared_reflection_setup.glsl): its column and its row are 1 or 2
    /// modulo 4. The whole group must lie on the floor, where every pixel's sample in <paramref name="samples"/> holds
    /// light: the setup writes no ray for a group whose first pixel lies off the floor.
    /// </summary>
    private static bool InsideAGroupOnTheFloor(float[] samples, int pixel)
    {
        int x = pixel % Width,
            y = pixel / Width;
        if (x % 4 is not (1 or 2) || y % 4 is not (1 or 2))
            return false;
        for (int row = y - y % 4; row < y - y % 4 + 4; row++)
        for (int column = x - x % 4; column < x - x % 4 + 4; column++)
            if (samples[4 * (row * Width + column)] <= 0)
                return false;
        return true;
    }

    /// <summary>
    /// The specular sample of every pixel of a floor of <paramref name="roughness"/> after the resolve of the rays that
    /// <paramref name="setup"/> writes, with a mirror wall of the same roughness standing on the floor 7 m ahead where
    /// <paramref name="wall"/> holds.
    /// </summary>
    private static float[] SpecularSamples(string setup, bool wall = false, float roughness = Roughness)
    {
        ScreenTrace trace = ScreenTrace.Default;
        VulkanRenderer renderer = Gpu.Headless(width: Width, height: Height, screenTrace: trace, warmUpFrames: 0);
        try
        {
            RenderSnapshot scene = Dark();
            scene.Instances.Add(Floor(renderer, Mirror(roughness)));
            if (wall)
                scene.Instances.Add(
                    Block(
                        box: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                        material: renderer.CreateMaterial(Mirror(roughness)),
                        center: new(0, 2, -7.5f),
                        size: new(30, 7, 1)
                    )
                );
            ScreenTraceProbe.On(renderer, setup);
            var resolve = ScreenTraceProbe.On(renderer, "screen_trace_resolve.comp");
            renderer.Render(scene, 1f);
            return resolve.Read();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
