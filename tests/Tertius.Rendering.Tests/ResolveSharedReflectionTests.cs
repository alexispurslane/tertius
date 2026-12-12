using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The resolve's weight of a reflection ray at a pixel that takes it (#284): the pixel's own lobe toward the ray's hit
/// over the density with which the tracing pixel drew it, in the ratio estimate Σ w L / Σ w, and where guiding acts over
/// the sum of every sender's mixture density, in the sum Σ w L.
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

    /// <summary>A roughness of 0.4 that 8 bits hold, above the guided ramp's end: guiding acts on every pixel there.</summary>
    private const float GuidedRoughness = 102 / 255f;

    /// <summary>The trace up to roughness 0.6, so that the floor of <see cref="GuidedRoughness"/> traces its rays.</summary>
    private static readonly ScreenTrace GuidedTrace = ScreenTrace.Default with { MaxRoughness = 0.6f };

    /// <summary>
    /// Where guiding acts, a ray counts over the sum of every sender's mixture density toward its hit, each at its own
    /// guided share (#284). Each floor pixel inside a group takes the four blocks' rays of light 1, each drawn at the
    /// share 1/8 with a guided density of 24 times the lobe density l of the group's first pixel. A ray's sum holds its
    /// own record, (7/8 + 3) l, and the other three senders' mixture densities, each of 7/8 of its own lobe density and
    /// 3 l. Records of (7/8 + 12) l with no guided density give the same sums, whatever the other senders' lobe
    /// densities, and so the same sample. Without the other senders' guided densities, the sums would lie 9 l lower.
    /// </summary>
    [Fact]
    public void WhereGuidingActsAPixelWeighsEachRayOverEverySendersMixtureDensityAtItsShare()
    {
        float[] guided = SpecularSamples(
            setup: "shared_reflection_setup_share_guided.comp",
            roughness: GuidedRoughness,
            trace: GuidedTrace
        );
        float[] recorded = SpecularSamples(
            setup: "shared_reflection_setup_share_recorded.comp",
            roughness: GuidedRoughness,
            trace: GuidedTrace
        );

        int compared = 0;
        for (int at = 0; at < guided.Length; at += 4)
        {
            if (!InsideAGroupOnTheFloor(guided, at / 4))
                continue;
            guided[at]
                .Should()
                .BeApproximately(
                    recorded[at],
                    RecordedDensityShare * recorded[at],
                    "each ray's sum holds the guided density 24 l / 8 of each of the other three senders, 9 l"
                );
            compared++;
        }
        compared.Should().BeGreaterThan(5_000, "the floor fills most of the lower half of the image");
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
    /// The specular sample of every pixel of the floor after the resolve of the rays that <paramref name="setup"/> writes,
    /// with a mirror wall of the same roughness standing on the floor 7 m ahead where <paramref name="wall"/> holds.
    /// </summary>
    private static float[] SpecularSamples(string setup, bool wall = false) =>
        SpecularSamples(setup: setup, roughness: Roughness, trace: ScreenTrace.Default, wall: wall);

    /// <summary>
    /// The specular sample of every pixel of a floor of <paramref name="roughness"/> under <paramref name="trace"/> after
    /// the resolve of the rays that <paramref name="setup"/> writes. Above the guided ramp's start, a glowing block 20 m
    /// ahead lights the guide, so that guiding acts, and the third frame's sample is read.
    /// </summary>
    private static float[] SpecularSamples(string setup, float roughness, ScreenTrace trace, bool wall = false)
    {
        VulkanRenderer renderer = Gpu.Headless(width: Width, height: Height, screenTrace: trace, warmUpFrames: 0);
        try
        {
            RenderSnapshot scene = Dark();
            scene.Instances.Add(Floor(renderer, Mirror(roughness)));
            bool guides = roughness > GuidedShares.RampStart;
            if (guides)
                scene.Instances.Add(
                    Block(
                        box: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                        material: Glow(renderer, new(4)),
                        center: new(0, 3, -20),
                        size: new(4, 1, 1)
                    )
                );
            if (wall)
                scene.Instances.Add(
                    Block(
                        box: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                        material: renderer.CreateMaterial(Mirror(Roughness)),
                        center: new(0, 2, -7.5f),
                        size: new(30, 7, 1)
                    )
                );
            ScreenTraceProbe.On(renderer, setup, trace);
            var resolve = ScreenTraceProbe.On(renderer, "screen_trace_resolve.comp", trace);
            for (int frame = 0; frame < (guides ? 3 : 1); frame++)
                renderer.Render(scene, 1f);
            return resolve.Read();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
