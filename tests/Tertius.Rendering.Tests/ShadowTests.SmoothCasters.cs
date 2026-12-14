using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

// Casters whose vertex normals are smoothed across their faces (#309, #235).
public sealed partial class ShadowTests
{
    /// <summary>
    /// A coarse sphere of smooth normals, 16 segments by 8 rings, stands 8 m in front of the camera under a low sun
    /// that lights the side facing the camera. A sphere is convex, so where the sun lights it, nothing of it lies
    /// between the sun and its surface: its lit pixels must come out the same whether it casts or not. The cascades'
    /// filter compares against the receiver's plane, which follows the vertex normal rather than the facet, so the
    /// facets near the light's terminator test that plane. Main a5278e5ef, which biased every caster by 2.5 times its
    /// slope, changed 707 and 859 lit pixels at the terminator, and 63b4c52f8 changed 88 and 321 (#235).
    /// </summary>
    [Theory]
    [InlineData(10f)]
    [InlineData(25f)]
    public void ASmoothSphereUnderALowSunDoesNotShadowItsLitSide(float sunElevationDegrees)
    {
        VulkanRenderer renderer = Gpu.Headless(width: 640, height: 360);
        try
        {
            var kit = Kit.Create(renderer);
            MeshId sphere = renderer.CreateMesh(Primitives.Sphere(2f, segments: 16, rings: 8));
            float elevation = sunElevationDegrees * MathF.PI / 180f,
                azimuth = 35f * MathF.PI / 180f;
            var sun = new Vector3(
                MathF.Sin(azimuth) * MathF.Cos(elevation),
                MathF.Sin(elevation),
                MathF.Cos(azimuth) * MathF.Cos(elevation)
            );
            Capture Render(bool sphereCasts, string suffix)
            {
                RenderSnapshot snapshot = Gpu.Snapshot(sun);
                snapshot.Instances.Add(
                    Gpu.Instance(
                        mesh: sphere,
                        material: kit.White,
                        position: new(0, 0, -8),
                        scale: Vector3.One,
                        flags: sphereCasts ? Caster : RenderFlags.None,
                        chainDepth: TestChains.CamerasFrame
                    )
                );
                // Something else casts, so the cascades are drawn in both images.
                snapshot.Instances.Add(
                    Gpu.Instance(
                        mesh: kit.Box,
                        material: kit.White,
                        position: new(-40f, -10f, -30f),
                        scale: new(2f),
                        flags: Caster,
                        chainDepth: TestChains.CamerasFrame
                    )
                );
                return Gpu.RenderAndCapture(
                    renderer: renderer,
                    snapshot: snapshot,
                    name: $"smooth-sphere-{sunElevationDegrees:F0}{suffix}"
                );
            }

            Capture reference = Render(sphereCasts: false, suffix: "-reference");
            Capture image = Render(sphereCasts: true, suffix: "");
            AssertLitPixelsUnchanged(reference: reference, image: image, least: 5_000, what: "the sphere's lit side");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Checks that <paramref name="reference"/> holds at least <paramref name="least"/> lit pixels, and that
    /// <paramref name="image"/> differs from it in at most one in a thousand of them.
    /// </summary>
    private static void AssertLitPixelsUnchanged(Capture reference, Capture image, int least, string what)
    {
        int lit = 0,
            differing = 0;
        for (int y = 0; y < image.Height; y++)
        for (int x = 0; x < image.Width; x++)
        {
            float expected = reference.Luma(x, y);
            if (expected < 0.15f)
                continue;
            lit++;
            if (MathF.Abs(image.Luma(x, y) - expected) > 2.5f / 255f)
                differing++;
        }

        lit.Should().BeGreaterThan(least, "the sun lights {0}", what);
        differing.Should().BeLessThanOrEqualTo(lit / 1000, "casting must not change {0} ({1} lit pixels)", what, lit);
    }
}
