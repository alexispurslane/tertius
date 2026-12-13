using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

// Casters thinner than the slope-scaled bias (#309, #235).
public sealed partial class ShadowTests
{
    /// <summary>
    /// A slab 2 cm thick lies on a plinth of its own size, 8 to 48 m in front of the camera, under a low sun, as the
    /// boarding film's pad lies on the yard's slab. The plinth ends where the slab ends, so the slab's own shadow falls
    /// on no surface. Only the slab casts, and only in the image, so its own far face, 2 cm behind its top, is the one
    /// thin caster. Nothing stands between the sun and the slab's top, so its lit pixels must come out the same whether
    /// the slab casts or not. On 63b4c52f8, which left the faces away from the light unbiased, the slab's far face lay
    /// within the filter's reach of its top, and its top took stripes (#309).
    /// </summary>
    [Theory]
    [InlineData(8f)]
    [InlineData(15f)]
    public void AThinSlabOnAFloorUnderALowSunDoesNotShadowItsTop(float sunElevationDegrees)
    {
        VulkanRenderer renderer = Gpu.Headless(width: 640, height: 360);
        try
        {
            var kit = Kit.Create(renderer);
            float elevation = sunElevationDegrees * MathF.PI / 180f,
                azimuth = 35f * MathF.PI / 180f;
            var sun = new Vector3(
                MathF.Sin(azimuth) * MathF.Cos(elevation),
                MathF.Sin(elevation),
                -MathF.Cos(azimuth) * MathF.Cos(elevation)
            );
            Capture Render(bool slabCasts, string suffix)
            {
                RenderSnapshot snapshot = Gpu.Snapshot(sun);
                snapshot.Instances.Add(
                    Gpu.Instance(
                        mesh: kit.Box,
                        material: kit.White,
                        position: new(0, -2.5f, -28),
                        scale: new(20, 1, 40),
                        flags: RenderFlags.None,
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
                snapshot.Instances.Add(
                    Gpu.Instance(
                        mesh: kit.Box,
                        material: kit.White,
                        position: new(0, -1.99f, -28),
                        scale: new(20, 0.02f, 40),
                        flags: slabCasts ? Caster : RenderFlags.None,
                        chainDepth: TestChains.CamerasFrame
                    )
                );
                return Gpu.RenderAndCapture(
                    renderer: renderer,
                    snapshot: snapshot,
                    name: $"thin-slab-{sunElevationDegrees:F0}{suffix}"
                );
            }

            Capture reference = Render(slabCasts: false, suffix: "-reference");
            Capture image = Render(slabCasts: true, suffix: "");
            AssertLitPixelsUnchanged(reference: reference, image: image, least: 5_000, what: "the slab's top");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
