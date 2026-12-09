using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The light volume's border (volume.glsl, THE BORDER): the far light that enters the outer grid along each direction comes
/// from the far store (<see cref="EnvironmentMap.FarLight"/>), the eye-independent light of the fragments outside the
/// volume's box. In open space under a uniform sky, the volume must carry the sky's light unchanged, so that the volume's
/// diffuse light and the map's irradiance agree where one hands a pixel to the other (#191, criterion 3).
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class FarBorderTests
{
    /// <summary>The sky's radiance in every direction.</summary>
    private static readonly Vector3 Sky = new(0.6f, 0.4f, 0.25f);

    /// <summary>A renderer with the map at the tests' face size, drawing every face in each frame, and the light volume on.</summary>
    private static VulkanRenderer Renderer() =>
        Gpu.Headless(
            width: 160,
            height: 90,
            environmentMap: SceneEnvironmentMap.Default with
            {
                FaceSize = EnvironmentScenes.FaceSize,
                FacesPerFrame = CubeFaces.Count,
            },
            lightVolume: true
        );

    /// <summary>No sun, no ambient light and no surface: an atmosphere whose sky has the radiance <see cref="Sky"/> in every direction.</summary>
    private static RenderSnapshot UniformSky()
    {
        RenderSnapshot snapshot = EnvironmentScenes.Dark();
        snapshot.Ambient = default;
        var medium = new PlanetMedium(
            Radius: 3_389_500,
            SurfaceDensity: 0.02f,
            ScaleHeight: 11_100,
            Drag: 2,
            SkyRadiance: Sky
        );
        var airCenter = new Vector3(0, -(float)medium.Radius, 0);
        snapshot.Atmosphere = new(Center: airCenter, PreviousCenter: airCenter, Medium: medium, Sun: 0);
        return snapshot;
    }

    /// <summary>Renders <paramref name="snapshot"/> frozen for a few frames, so that every history settles.</summary>
    private static void Settle(VulkanRenderer renderer, RenderSnapshot snapshot)
    {
        for (int frame = 0; frame < 4; frame++)
            EnvironmentScenes.Still(renderer, snapshot, time: 1);
    }

    /// <summary>Asserts that <paramref name="actual"/> lies within the fraction <paramref name="relative"/> of <paramref name="expected"/> in every channel.</summary>
    private static void ShouldBeWithin(Vector3 actual, Vector3 expected, float relative, string because)
    {
        Vector3 off = Vector3.Abs(actual - expected) / expected;
        MathF
            .Max(off.X, MathF.Max(off.Y, off.Z))
            .Should()
            .BeLessThanOrEqualTo(relative, $"{because} (read {actual}, expected {expected})");
    }

    [Fact]
    public void UnderAUniformSkyEveryDirectionOfTheBorderTakesTheSkysRadiance()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            Settle(renderer, UniformSky());

            Vector3[] border = renderer.ReadVolumeBorderLight();
            border.Should().HaveCount(32);
            for (int d = 0; d < border.Length; d++)
                ShouldBeWithin(
                    actual: border[d],
                    expected: Sky,
                    relative: 0.01f,
                    because: $"direction {d} sees the sky alone"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void InOpenSpaceUnderAUniformSkyTheVolumesLightInEveryCellAndDirectionIsTheMapsIrradiance()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            Settle(renderer, UniformSky());

            Vector3 irradiance = Vector3.Zero;
            for (int face = 0; face < CubeFaces.Count; face++)
            {
                Half[] texels = renderer.ReadEnvironmentFace(
                    map: 0,
                    face: (CubeFace)face,
                    level: 0,
                    image: EnvironmentImage.Irradiance
                );
                int size = (int)MathF.Sqrt(texels.Length / 4);
                irradiance += EnvironmentScenes.AsColor(
                    EnvironmentScenes.Texel(face: texels, size: size, x: size / 2, y: size / 2)
                );
            }
            irradiance /= CubeFaces.Count;
            ShouldBeWithin(
                actual: irradiance,
                expected: Sky,
                relative: 0.02f,
                because: "the map's irradiance under a uniform sky is the sky"
            );

            Vector4[] field = renderer.ReadVolumeField();
            field.Should().NotBeEmpty();
            for (int i = 0; i < field.Length; i++)
            {
                var light = new Vector3(field[i].X, field[i].Y, field[i].Z);
                ShouldBeWithin(
                    actual: light,
                    expected: irradiance,
                    relative: 0.02f,
                    because: $"entry {i} of the field lies in open space"
                );
                field[i].W.Should().BeApproximately(1f, 0.01f, $"entry {i} of the field sees through open space");
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
