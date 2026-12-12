using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The resolve's weight of a block's reflection ray at a pixel that shares it: the pixel's own density along the ray, not
/// the density that the tracing pixel recorded (ticket ter-xo83), and for a guided ray the pixel's own mixture at the share
/// that drew the ray (ter-fe63).
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ResolveSharedReflectionTests
{
    /// <summary>A roughness of about 0.2 that 8 bits hold, below the hand-over band: the specular sample is the reflection ray's alone.</summary>
    private const float Roughness = 51 / 255f;

    /// <summary>
    /// How far the own ray's sample can lie from the shared ray's, as a share of it. The own ray's record holds log2 of the
    /// pixel's density as a half float, whose step is 1/128 stop at the floor's log2 densities, from 8 to 16. The Vulkan
    /// spec lets packHalf2x16 round toward zero, as RADV does (issue #131), so the record can lie one whole step, 0.54 %,
    /// from the density. The rest is room for the float rounding of the weights.
    /// </summary>
    private const float RecordedDensityShare = 0.006f;

    [Theory]
    [InlineData("shared_reflection_setup_low.comp")]
    [InlineData("shared_reflection_setup_high.comp")]
    public void APixelWeighsASharedReflectionRayAsItsOwnRayWhateverDensityTheTracerRecorded(string sharedSetup)
    {
        float[] own = SpecularSamples("shared_reflection_setup_own.comp");
        float[] shared = SpecularSamples(sharedSetup);

        int compared = 0;
        for (int at = 0; at < own.Length; at += 4)
        {
            if (!InsideAGroupOnTheFloor(own, at / 4))
                continue;
            for (int channel = 0; channel < 3; channel++)
                shared[at + channel]
                    .Should()
                    .BeApproximately(
                        OwnRayAlone(own[at + channel], shared[at + channel]),
                        RecordedDensityShare * OwnRayAlone(own[at + channel], shared[at + channel]),
                        "the shared ray counts with the pixel's own density, which the own ray records to 1/128 stop"
                    );
            compared++;
        }
        compared.Should().BeGreaterThan(12_000, "the floor fills the lower half of the image");
    }

    [Fact]
    public void APixelWeighsAGuidedBlockRayByItsOwnMixtureAtTheShareThatDrewTheRay()
    {
        float[] own = SpecularSamples("shared_reflection_setup_own_guided.comp");
        float[] shared = SpecularSamples("shared_reflection_setup_guided.comp");

        int compared = 0;
        for (int at = 0; at < own.Length; at += 4)
        {
            if (!InsideAGroupOnTheFloor(own, at / 4))
                continue;
            shared[at]
                .Should()
                .BeApproximately(
                    OwnRayAlone(own[at], shared[at]),
                    RecordedDensityShare * OwnRayAlone(own[at], shared[at]),
                    "the block's ray was drawn at a share of 1/8, which the pixel's mixture takes from the block guide, "
                        + "though the pixel's own share is 0 in this unlit scene"
                );
            compared++;
        }
        compared.Should().BeGreaterThan(12_000, "the floor fills the lower half of the image");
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
    /// The own ray's weighed light alone, from the own setup's sample <paramref name="own"/> and the shared setup's
    /// <paramref name="shared"/>. Inside a group on the floor, the own setup's sample is the mean of the pixel's own ray
    /// and its four nearest blocks' rays, and each block's ray weighs as in the shared setup, whose sample is that ray
    /// alone. So own = (ownRay + 4 shared) / 5, and a difference between the two rays' weights keeps its full size here
    /// instead of a fifth of it.
    /// </summary>
    private static float OwnRayAlone(float own, float shared) => 5 * own - 4 * shared;

    /// <summary>
    /// Whether the four nearest blocks of <paramref name="pixel"/>, whose rays its sample takes where they fit it, all lie
    /// in its group of 2 x 2 blocks, which hold one ray (shared_reflection_setup.glsl): its column and its row are 1 or 2
    /// modulo 4. The whole group must lie on the floor, where every pixel's own ray brings light in
    /// <paramref name="own"/>: the setup writes no ray for a group whose first pixel lies off the floor.
    /// </summary>
    private static bool InsideAGroupOnTheFloor(float[] own, int pixel)
    {
        int x = pixel % Width,
            y = pixel / Width;
        if (x % 4 is not (1 or 2) || y % 4 is not (1 or 2))
            return false;
        for (int row = y - y % 4; row < y - y % 4 + 4; row++)
        for (int column = x - x % 4; column < x - x % 4 + 4; column++)
            if (own[4 * (row * Width + column)] <= 0)
                return false;
        return true;
    }

    /// <summary>
    /// The specular sample of every pixel of the floor after the resolve of the rays that <paramref name="setup"/> writes,
    /// with a mirror wall of the same roughness standing on the floor 7 m ahead where <paramref name="wall"/> holds.
    /// </summary>
    private static float[] SpecularSamples(string setup, bool wall = false)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            screenTrace: ScreenTrace.Default,
            warmUpFrames: 0
        );
        try
        {
            RenderSnapshot scene = Dark();
            scene.Instances.Add(Floor(renderer, Mirror(Roughness)));
            if (wall)
                scene.Instances.Add(
                    Block(
                        box: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                        material: renderer.CreateMaterial(Mirror(Roughness)),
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
