using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE LOCAL REFLECTION (#112): a rough surface takes the reflection that no ray gives from the environment, darkened by
/// the share of the environment's light around the reflection's direction that reaches the surface. So the environment
/// at the eye never lights a dark place, and a place that is brighter than the eye's never brightens it. A probe
/// (volume_local_reflection_probe.comp) reads a surface 3 m ahead of the camera and one 10 m ahead, past the light volume.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeLocalReflectionTests
{
    /// <summary>
    /// A surface of the probe, in luminance: its broad reflection, the environment's, the light that reaches it around the
    /// reflection's direction and the environment's around the same direction.
    /// </summary>
    private readonly record struct Surface(float Reflection, float Environment, float Light, float EnvironmentLight);

    /// <summary>
    /// A surface of roughness 0.45 without a ray, in luminance: its whole reflection, the environment's and its broad
    /// reflection, with the share of the sharp part in the whole.
    /// </summary>
    private readonly record struct Untraced(float Reflection, float Environment, float Broad, float SharpShare);

    /// <summary>
    /// The probe's surfaces: 3 m ahead and 10 m ahead with a roughness of 0.8, and 3 m ahead with 0.45, where the rays hand
    /// over to the map, with and without a ray for the sharp part. Then two surfaces that the finest grid does not see
    /// (THE HAND-DOWN), with a roughness of 0.8. Last, the surfaces of that roughness at 5, 5.5, … 8 m ahead, through the fade
    /// of the volume into the map.
    /// </summary>
    private readonly record struct Surfaces(
        Surface Near,
        Surface Far,
        Surface HandOver,
        Untraced WithoutRay,
        Surface UnderPlatesEdge,
        Surface UnderPlatesMiddle,
        Surface[] Fade
    );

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
        Surface inside = Probe(environmentMap: environmentMap, build: add => Room(add: add, radiance: 4)).Near;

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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASurfaceWhereTheRaysHandOverToTheMapReflectsNoSkyInAClosedDarkRoom(bool environmentMap)
    {
        Surface inside = Probe(environmentMap: environmentMap, build: add => Room(add: add, radiance: 0)).HandOver;

        inside.Environment.Should().BeGreaterThan(0.1f, "the camera stands under the open sky");
        inside.Reflection.Should().BeLessThan(0.01f * inside.Environment, "the room's walls close the sky");
    }

    [Fact]
    public void TheSharpPartThatNoRayGivesTakesItsOwnOpennessAndNotTheBroadPartsShareToo()
    {
        Untraced inside = Probe(environmentMap: true, build: Trench).WithoutRay;

        inside.SharpShare.Should().BeApproximately(0.5f, 0.01f);
        inside.Broad.Should().BeInRange(0.05f * inside.Environment, 0.85f * inside.Environment, "the walls hide sky");
        float sharp = (inside.Reflection - (1 - inside.SharpShare) * inside.Broad) / inside.SharpShare;
        sharp.Should().BeGreaterThan(inside.Broad, "the narrow lobe along the trench sees more sky than the wide one");
        sharp.Should().BeLessThan(inside.Environment);
    }

    [Fact]
    public void ASurfaceThatTheFinestGridDoesNotSeeTakesTheShareThatTheNextGridSees()
    {
        Surface edge = Probe(environmentMap: false, build: UnderAPlate).UnderPlatesEdge;

        float share = edge.Light / edge.EnvironmentLight;
        share.Should().BeInRange(0.02f, 0.95f, "the 0.5 m grid sees the panel past the plate's edge");
        edge.Reflection.Should().BeApproximately(share * edge.Environment, 1e-3f * edge.Environment);
    }

    [Fact]
    public void ASurfaceThatNoGridSeesReflectsNoSky()
    {
        Surface middle = Probe(environmentMap: false, build: UnderAPlate).UnderPlatesMiddle;

        middle.Environment.Should().BeGreaterThan(0.1f, "the camera stands under the open sky");
        middle.Reflection.Should().BeLessThan(0.01f * middle.Environment, "the weight that no grid sees stays dark");
    }

    [Fact]
    public void AReflectionIsComparedWithTheMapsLightTowardThePlaceThatItMeets()
    {
        // The reflection of the surface below and ahead of the eye rises by 50° and meets the wall ahead at the eye's
        // height. So the map's light to compare it with comes from straight ahead, not from 50° up.
        Surface wall = Probe(environmentMap: true, build: add => Hall(add: add, lit: -Vector3.UnitZ)).HandOver;
        Surface ceiling = Probe(environmentMap: true, build: add => Hall(add: add, lit: Vector3.UnitY)).HandOver;

        wall.EnvironmentLight.Should().BeGreaterThan(2 * ceiling.EnvironmentLight);
    }

    [Fact]
    public void TheHemispheresLightAroundAReflectionIsItsReflection()
    {
        // The hemisphere has one light per direction, so a surface in the open keeps its whole reflection only if both
        // sides of the share read the same direction.
        Surface open = Probe(environmentMap: false, build: _ => { }).Near;

        open.EnvironmentLight.Should().BeApproximately(open.Environment, 1e-4f * open.Environment);
        open.Reflection.Should().BeApproximately(open.Environment, 1e-3f * open.Environment);
    }

    [Fact]
    public void ARoughSurfacePastTheVolumeReflectsTheMap()
    {
        Surface far = Probe(environmentMap: true, build: add => Room(add: add, radiance: 0)).Far;

        far.Reflection.Should().BeApproximately(far.Environment, 1e-3f * far.Environment);
    }

    [Fact]
    public void ARoughSurfaceInTheOpenReflectsTheWholeMapAllThroughTheFadeOfTheVolume()
    {
        Surface[] fade = Probe(environmentMap: true, build: _ => { }).Fade;

        fade.Should().AllSatisfy(place => (place.Reflection / place.Environment).Should().BeInRange(0.97f, 1.001f));
    }

    /// <summary>
    /// A black floor under the near surface, a panel of <paramref name="radiance"/> 4 m ahead of it at the eye's height, and
    /// a black screen between the two that the eye looks over.
    /// </summary>
    private static void Screened(Action<Vector3, Vector3, float> add, float radiance)
    {
        add(new(0, -3.1f, -3), new(8, 0.2f, 8), 0);
        add(new(0, 0, -7), new(6, 2, 0.2f), radiance);
        add(new(0, -2, -4), new(6, 2.4f, 0.2f), 0);
    }

    /// <summary>
    /// Two black walls, 2 m high and 1.4 m apart, on both sides of the near surface. The eye stands above them, so they
    /// take nothing from the map where the surface's reflection reads it.
    /// </summary>
    private static void Trench(Action<Vector3, Vector3, float> add)
    {
        foreach (float side in new[] { -1f, 1f })
            add(new(side * 0.8f, -2.1f, -3), new(0.2f, 2, 5), 0);
    }

    /// <summary>A black hall of 12 m on a side around the eye, whose side toward <paramref name="lit"/> glows.</summary>
    private static void Hall(Action<Vector3, Vector3, float> add, Vector3 lit)
    {
        foreach (Vector3 axis in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
        foreach (float side in new[] { -1f, 1f })
            add(side * 6.1f * axis, new Vector3(12.4f) - 12.2f * axis, side * axis == lit ? 10 : 0);
    }

    /// <summary>
    /// The receiver of LightVolumeHandDownTests, its small plate 0.16 m over the receiver, and a dim panel over both that
    /// closes the sky.
    /// </summary>
    private static void UnderAPlate(Action<Vector3, Vector3, float> add)
    {
        Solid(add, new(-1, -0.75f, -1.12f), new(1, 0.75f, -1.08f));
        Solid(add, new(-0.122f, -0.1f, -0.9215f), new(0.12f, 0.12f, -0.9115f));
        add(new(0, 0, -0.4475f), new(2, 1.5f, 0.015f), 0.3f);
    }

    /// <summary>Adds a black box from <paramref name="min"/> to <paramref name="max"/> (m).</summary>
    private static void Solid(Action<Vector3, Vector3, float> add, Vector3 min, Vector3 max) =>
        add((min + max) / 2, max - min, 0);

    /// <summary>A closed black room of 2 m around the near surface, with a lamp of <paramref name="radiance"/> in it.</summary>
    private static void Room(Action<Vector3, Vector3, float> add, float radiance)
    {
        foreach (Vector3 axis in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
        foreach (float side in new[] { -1f, 1f })
            add(new Vector3(0, -2.05f, -3) + side * 1.05f * axis, new Vector3(2.2f) - 2.1f * axis, 0);
        if (radiance > 0)
            add(new(0, -1.5f, -3), new(0.5f), radiance);
    }

    /// <summary>
    /// The surfaces under an open sky, among the boxes that <paramref name="build"/> adds by their centers, sizes and
    /// radiances.
    /// </summary>
    private static Surfaces Probe(bool environmentMap, Action<Action<Vector3, Vector3, float>> build)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer(screenTrace: true, environmentMap: environmentMap);
        try
        {
            var probe = ScreenTraceProbe.On(renderer, "volume_local_reflection_probe.comp");
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            RenderSnapshot scene = EnvironmentScenes.Dark();
            // The map captures the atmosphere's sky. Without the map, the hemisphere stands for it, over a darker ground.
            scene.Ambient = new()
            {
                SkyColor = Vector3.One,
                GroundColor = new(0.2f),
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
                        material: EnvironmentScenes.Emissive(renderer, radiance * new Vector3(0.5f, 1, 1.5f)),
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
            float[] withoutRay = Texel(image, x: 0, y: 2);
            return new(
                Near: At(image, x: 0, y: 0),
                Far: At(image, x: 1, y: 0),
                HandOver: At(image, x: 0, y: 1),
                WithoutRay: new(
                    Reflection: withoutRay[0],
                    Environment: withoutRay[1],
                    Broad: withoutRay[2],
                    SharpShare: withoutRay[3]
                ),
                UnderPlatesEdge: At(image, x: 0, y: 3),
                UnderPlatesMiddle: At(image, x: 0, y: 4),
                Fade: [.. Enumerable.Range(0, 7).Select(step => At(image, x: step, y: 5))]
            );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static Surface At(float[] image, int x, int y)
    {
        float[] texel = Texel(image, x: x, y: y);
        return new(Reflection: texel[0], Environment: texel[1], Light: texel[2], EnvironmentLight: texel[3]);
    }

    /// <summary>The four channels of a pixel of the probe's image of 64 × 64.</summary>
    private static float[] Texel(float[] image, int x, int y) => image.AsSpan(4 * (64 * y + x), 4).ToArray();
}
