using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE MAP'S FADE (#191): a surface takes its diffuse light and its broad reflection from the light volume near the camera
/// and from the map at the eye far from it, with a wide smooth fade between, because the two lights differ. A read that
/// takes the environment through the volume's transmission counts the weight that no grid reads as open, so it keeps the
/// grid's whole reach: a nearer fade would open a closed room. A probe (volume_map_fade_probe.comp) reads the weights at
/// places from 4 to 9 m ahead of the camera, as the per-pixel read does.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeMapFadeTests
{
    /// <summary>
    /// A place of the probe: its largest distance from the camera along an axis in m, the map's weight in its diffuse light,
    /// its broad reflection and its sharp reflection, the environment's share in a missed reflection ray, the outer grid's
    /// light on a floor and on a ceiling that leans away from the camera, and whether the border carries the far light.
    /// </summary>
    private readonly record struct Place(
        float Distance,
        float Diffuse,
        float Broad,
        float Sharp,
        float Missed,
        float FloorLight,
        float LeaningLight,
        bool Carried
    );

    [Fact]
    public void ASurfaceTakesTheVolumeAloneUpToFiveMetersAndTheMapAloneFromEight()
    {
        Place[] places = OpenFloor(camera: 0);

        places.Should().OnlyContain(p => p.Carried, "the far store lights the border");
        places.Where(p => p.Distance <= 5).Should().OnlyContain(p => p.Diffuse < 1e-4f && p.Broad < 1e-4f);
        places.Where(p => p.Distance >= 8).Should().OnlyContain(p => p.Diffuse > 0.9999f && p.Broad > 0.9999f);
        At(places, 6.5f).Diffuse.Should().BeApproximately(0.5f, 0.002f, "the two lights share the fade's middle");
    }

    /// <summary>The change of the map's weight per meter never steps by more than a smooth curve's between neighbors 1/8 m apart. A linear fade over 3 m would step by 0.33 at each end.</summary>
    [Fact]
    public void TheFadeHasNoKinkAtEitherEnd()
    {
        Place[] places = OpenFloor(camera: 0);
        const float Spacing = 0.125f;
        float[] weights = [.. Enumerable.Range(0, 37).Select(i => At(places, 4.25f + i * Spacing).Diffuse)];
        float[] slopes = [.. weights.Zip(weights.Skip(1), (near, far) => (far - near) / Spacing)];
        float[] bends = [.. slopes.Zip(slopes.Skip(1), (near, far) => MathF.Abs(far - near))];

        slopes.Min().Should().BeGreaterThan(-1e-3f, "the map only gains weight with distance");
        bends.Max().Should().BeLessThan(0.1f, "the fade starts and ends flat");
    }

    /// <summary>The scene moves with the camera, whose place within the outer grid's 1 m cell takes both sides of a snap.</summary>
    [Fact]
    public void TheFadeFollowsTheCameraWhereverTheGridSnaps()
    {
        Place[] middle = OpenFloor(camera: 0);
        foreach (float camera in new[] { -0.51f, -0.49f, 0.3f, 0.49f, 0.51f })
        {
            Place[] moved = OpenFloor(camera);
            moved
                .Zip(middle, (a, b) => MathF.Abs(a.Diffuse - b.Diffuse))
                .Max()
                .Should()
                .BeLessThan(1e-3f, $"the weight at a distance is the same with the camera at {camera} m");
        }
    }

    /// <summary>
    /// The read of a surface that leans away from the camera lies up to 0.45 cell farther out than its place, so near 8 m it
    /// can pass the last cell centers, where it keeps the last cells' light. The scene moves with the camera. Across the
    /// snap, the light that such a surface takes from the volume must change by less than 1% of the outer grid's own light
    /// there.
    /// </summary>
    [Fact]
    public void ASurfaceThatLeansAwayFromTheCameraTakesTheSameVolumeLightOnBothSidesOfASnap()
    {
        Place[] before = OpenFloor(camera: 0.499f);
        Place[] after = OpenFloor(camera: 0.501f);

        foreach (float distance in new[] { 6.5f, 7f, 7.5f, 7.6f, 7.7f, 7.8f, 7.9f, 7.99f })
        {
            Place a = At(before, distance),
                b = At(after, distance);
            VolumeTestReport.Write(
                $"leaning surface {distance} m ahead: the outer grid's light {a.LeaningLight:G4} before the snap and {b.LeaningLight:G4} after, floor {a.FloorLight:G4} and {b.FloorLight:G4}, the volume's weight {1 - a.Diffuse:G4}"
            );
        }
        before.Min(p => p.LeaningLight).Should().BeGreaterThan(0.1f, "the emitter below lights the leaning surface");
        before
            .Zip(
                after,
                (a, b) =>
                    MathF.Abs((1 - a.Diffuse) * a.LeaningLight - (1 - b.Diffuse) * b.LeaningLight) / a.LeaningLight
            )
            .Max()
            .Should()
            .BeLessThan(0.01f, "the snap changes no light that a pixel reads");
    }

    [Fact]
    public void TheSharpReflectionsInAClosedHallStayClosedThroughTheGridsWholeReach()
    {
        Place[] places = ClosedHall(environmentMap: true);

        places.Should().OnlyContain(p => p.Carried, "the far store lights the border");
        Place[] reached = [.. places.Where(p => p.Distance < 6.5f)];
        VolumeTestReport.Write(
            $"closed hall with the map, up to 6.5 m: sharp {reached.Max(p => p.Sharp):G4}, missed {reached.Max(p => p.Missed):G4}"
        );
        reached.Max(p => p.Sharp).Should().BeLessThan(0.01f, "the hall's walls close every line to the environment");
        reached.Max(p => p.Missed).Should().BeLessThan(0.01f, "the hall's walls close every line to the environment");
    }

    /// <summary>Without the map, the ambient sky lights a surface through the volume's transmission, so the wide fade must not open the hall to it.</summary>
    [Fact]
    public void WithoutTheMapNoSkyReachesTheFloorOfAClosedHallThroughTheGridsWholeReach()
    {
        Place[] places = ClosedHall(environmentMap: false);

        places.Should().OnlyContain(p => !p.Carried, "no far store lights the border");
        Place[] reached = [.. places.Where(p => p.Distance < 6.5f)];
        VolumeTestReport.Write(
            $"closed hall without the map, up to 6.5 m: diffuse {reached.Max(p => p.Diffuse):G4}, broad {reached.Max(p => p.Broad):G4}"
        );
        reached.Max(p => p.Diffuse).Should().BeLessThan(0.01f, "the hall's walls close every line to the sky");
        reached.Max(p => p.Broad).Should().BeLessThan(0.01f, "the hall's walls close every line to the sky");
    }

    /// <summary>The place nearest <paramref name="distance"/> m from the camera.</summary>
    private static Place At(Place[] places, float distance) => places.MinBy(p => MathF.Abs(p.Distance - distance));

    /// <summary>The probe over open space, with the camera at z = <paramref name="camera"/> m and a red emitter 3 m below it, 12 m wide. The emitter lies inside the outer grid's box on both sides of a snap, so no light enters or leaves the box there.</summary>
    private static Place[] OpenFloor(float camera) =>
        Probe(
            environmentMap: true,
            camera: camera,
            emission: 8,
            panels: [(Center: new(0, -3, camera), Size: new(12, 0.1f, 12))]
        );

    /// <summary>The probe in a closed hall of black walls around the camera, 6 m wide, 4 m high and 16 m long, whose floor lies 1.7 m below the camera. Every wall lies inside the outer grid's box.</summary>
    private static Place[] ClosedHall(bool environmentMap) =>
        Probe(
            environmentMap: environmentMap,
            camera: 0,
            emission: 0,
            panels:
            [
                (Center: new(0, -1.75f, 0), Size: new(6.2f, 0.1f, 16.2f)),
                (Center: new(0, 2.35f, 0), Size: new(6.2f, 0.1f, 16.2f)),
                (Center: new(-3.05f, 0.3f, 0), Size: new(0.1f, 4.2f, 16.2f)),
                (Center: new(3.05f, 0.3f, 0), Size: new(0.1f, 4.2f, 16.2f)),
                (Center: new(0, 0.3f, -8.05f), Size: new(6.2f, 4.2f, 0.1f)),
                (Center: new(0, 0.3f, 8.05f), Size: new(6.2f, 4.2f, 0.1f)),
            ]
        );

    /// <summary>The probe's places with the camera at z = <paramref name="camera"/> m among black boxes that emit <paramref name="emission"/> of red.</summary>
    private static Place[] Probe(
        bool environmentMap,
        float camera,
        float emission,
        (Vector3 Center, Vector3 Size)[] panels
    )
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer(
            screenTrace: true,
            environmentMap: environmentMap,
            mapFaceSize: SceneEnvironmentMap.Default.FaceSize
        );
        try
        {
            var probe = ScreenTraceProbe.On(renderer, "volume_map_fade_probe.comp");
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId black = EnvironmentScenes.Emissive(renderer, new(emission, 0, 0));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Camera.Position = new(0, 0, camera);
            scene.Camera.PreviousPosition = scene.Camera.Position;
            foreach ((Vector3 center, Vector3 size) in panels)
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: black,
                        position: center,
                        scale: size,
                        chainDepth: TestChains.CamerasFrame,
                        entity: (uint)scene.Instances.Count + 1
                    )
                );
            for (int frame = 0; frame < 4; frame++)
            {
                scene.Time += 1.0 / 60;
                renderer.Render(scene, 1f);
            }
            float[] image = probe.Read();
            return
            [
                .. image
                    .Chunk(8)
                    .Select(v => new Place(
                        Distance: v[0],
                        Diffuse: v[1],
                        Broad: v[2],
                        Sharp: v[3],
                        Missed: v[4],
                        FloorLight: v[5],
                        LeaningLight: v[6],
                        Carried: v[7] > 0.5f
                    )),
            ];
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
