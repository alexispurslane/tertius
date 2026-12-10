using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE LOCAL REFLECTION (#112): a rough surface takes the reflection that no ray gives from the environment, darkened by
/// the share of the environment's light around the reflection's direction that reaches the surface. So the environment at the eye never lights a dark place,
/// and a place that is brighter than the eye's never brightens it. A probe (volume_local_reflection_probe.comp) reads a
/// surface 3 m ahead of the camera and one 10 m ahead, past the light volume.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeLocalReflectionTests
{
    /// <summary>A surface of the probe, in luminance: its reflection, the environment's, the light that reaches it around the reflection's direction and the environment's around the same direction.</summary>
    private readonly record struct Surface(float Reflection, float Environment, float Light, float EnvironmentLight);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARoughSurfaceInAClosedDarkRoomReflectsNoSky(bool environmentMap)
    {
        Surface inside = Probe(environmentMap: environmentMap, build: add => Room(add: add, radiance: 0)).Near;

        inside.Environment.Should().BeGreaterThan(0.1f, "the camera stands under the open sky");
        inside.Reflection.Should().BeLessThan(0.01f * inside.Environment, "the room's walls close the sky");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARoughSurfaceInADimRoomReflectsTheEnvironmentByTheShareOfItsLightThatReachesTheSurface(
        bool environmentMap
    )
    {
        Surface inside = Probe(environmentMap: environmentMap, build: add => Room(add: add, radiance: 2)).Near;

        float share = inside.Light / inside.EnvironmentLight;
        share.Should().BeInRange(0.1f, 0.9f, "the lamp is dimmer than the sky");
        inside.Reflection.Should().BeApproximately(share * inside.Environment, 1e-3f * inside.Environment);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARoughSurfaceInABrightRoomReflectsNoMoreThanTheEnvironment(bool environmentMap)
    {
        Surface inside = Probe(environmentMap: environmentMap, build: add => Room(add: add, radiance: 200)).Near;

        inside.Light.Should().BeGreaterThan(2 * inside.EnvironmentLight, "the lamp is brighter than the sky");
        inside.Reflection.Should().BeApproximately(inside.Environment, 1e-3f * inside.Environment);
    }

    [Fact]
    public void ABrightThingThatTheEyeSeesButTheSurfaceDoesNotAddsLittleToItsReflection()
    {
        // The corridor's bright end: it stands low in the map, so the map's light on the floor's normal hardly counts it,
        // but the map's wide lobe along the floor's reflection does.
        Surface dark = Probe(environmentMap: true, build: add => Screened(add: add, radiance: 0)).Near;
        Surface bright = Probe(environmentMap: true, build: add => Screened(add: add, radiance: 400)).Near;

        bright.Environment.Should().BeGreaterThan(4 * dark.Environment, "the map's lobe takes the panel in");
        bright.Reflection.Should().BeLessThan(2 * dark.Reflection, "the screen hides the panel from the surface");
    }

    [Fact]
    public void ARoughSurfacePastTheVolumeReflectsTheMap()
    {
        Surface far = Probe(environmentMap: true, build: add => Room(add: add, radiance: 0)).Far;

        far.Reflection.Should().BeApproximately(far.Environment, 1e-3f * far.Environment);
    }

    /// <summary>A black floor under the near surface, a panel of <paramref name="radiance"/> 4 m ahead of it at the eye's height, and a black screen between the two that the eye looks over.</summary>
    private static void Screened(Action<Vector3, Vector3, float> add, float radiance)
    {
        add(new(0, -3.1f, -3), new(8, 0.2f, 8), 0);
        add(new(0, 0, -7), new(6, 2, 0.2f), radiance);
        add(new(0, -2, -4), new(6, 2.4f, 0.2f), 0);
    }

    /// <summary>A closed black room of 2 m around the near surface, with a lamp of <paramref name="radiance"/> in it.</summary>
    private static void Room(Action<Vector3, Vector3, float> add, float radiance)
    {
        foreach (Vector3 axis in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
        foreach (float side in new[] { -1f, 1f })
            add(new Vector3(0, -2.05f, -3) + side * 1.05f * axis, new Vector3(2.2f) - 2.1f * axis, 0);
        if (radiance > 0)
            add(new(0, -1.5f, -3), new(0.5f), radiance);
    }

    /// <summary>Both surfaces under a uniform sky, among the boxes that <paramref name="build"/> adds by their centers, sizes and radiances.</summary>
    private static (Surface Near, Surface Far) Probe(bool environmentMap, Action<Action<Vector3, Vector3, float>> build)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer(screenTrace: true, environmentMap: environmentMap);
        try
        {
            var probe = ScreenTraceProbe.On(renderer, "volume_local_reflection_probe.comp");
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            RenderSnapshot scene = EnvironmentScenes.Dark();
            // The map captures the atmosphere's sky, and the hemisphere stands for the same sky without the map.
            scene.Ambient = new()
            {
                SkyColor = Vector3.One,
                GroundColor = Vector3.One,
                Intensity = 1,
            };
            var medium = new PlanetMedium(
                Radius: 3_389_500,
                SurfaceDensity: 0.02f,
                ScaleHeight: 11_100,
                Drag: 2,
                SkyRadiance: Vector3.One
            );
            var airCenter = new Vector3(0, -(float)medium.Radius, 0);
            scene.Atmosphere = new(Center: airCenter, PreviousCenter: airCenter, Medium: medium, Sun: 0);
            void Add(Vector3 center, Vector3 size, float radiance) =>
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: EnvironmentScenes.Emissive(renderer, new(radiance)),
                        position: center,
                        scale: size,
                        chainDepth: TestChains.CamerasFrame,
                        entity: (uint)scene.Instances.Count + 1
                    )
                );
            build(Add);
            for (int frame = 0; frame < 8; frame++)
            {
                scene.Time += 1.0 / 60;
                renderer.Render(scene, 1f);
            }
            float[] image = probe.Read();
            return (At(image, 0), At(image, 1));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static Surface At(float[] image, int pixel) =>
        new(
            Reflection: image[4 * pixel],
            Environment: image[4 * pixel + 1],
            Light: image[4 * pixel + 2],
            EnvironmentLight: image[4 * pixel + 3]
        );
}
