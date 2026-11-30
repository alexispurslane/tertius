using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

[Collection(GpuCollection.Name)]
public sealed class LightVolumeRenderTests
{
    private readonly record struct Panel(Vector3 Position, Vector3 Scale, uint Entity);

    private static RenderInstance BoxPanel(MeshId box, MaterialId material, Panel panel) =>
        Gpu.Instance(
            mesh: box,
            material: material,
            position: panel.Position,
            scale: panel.Scale,
            chainDepth: TestChains.CamerasFrame,
            entity: panel.Entity
        );

    private static float RenderCenterRed(VulkanRenderer renderer, RenderSnapshot scene)
    {
        scene.Time += 1.0 / 60;
        renderer.Render(scene, 1f);
        return renderer.ReadHdr()[4 * (32 * 64 + 32)];
    }

    [Theory]
    [InlineData(1.0f, true)]
    [InlineData(0.1f, false)]
    public void AnOffscreenSunlitRedSurfaceAppearsInBroadReflections(float roughness, bool broad)
    {
        VulkanRenderer renderer = Gpu.Headless(width: 64, height: 64, warmUpFrames: 0, lightVolume: true);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId receiver = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: roughness, Reflectance: 1)
            );
            MaterialId red = renderer.CreateMaterial(MaterialDesc.Color(Vector4.UnitX + Vector4.UnitW, 1));
            RenderSnapshot scene = Gpu.Snapshot(-Vector3.UnitZ, starIrradiance: 20);
            scene.Ambient = default;
            scene.Instances.Add(BoxPanel(box, receiver, new(new(0, 0, -1.5f), new(3, 3, 0.08f), 1)));
            scene.Instances.Add(BoxPanel(box, red, new(new(0, 0, 0.75f), new(2, 2, 0.08f), 2)));
            renderer.Render(scene, 1f);
            float[] hdr = renderer.ReadHdr();
            int center = 4 * (32 * 64 + 32);
            renderer.ReadVolumeLightEvaluations().Should().BeInRange(1u, 200u);
            if (broad)
                hdr[center].Should().BeGreaterThan(hdr[center + 1] + 0.005f);
            else
                hdr[center].Should().BeLessThan(0.001f);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void AnOffscreenEmitterLightsTheReceiverAndOpaqueSheetsReduceItByProjectedArea()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId matte = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            MaterialId red = renderer.CreateMaterial(
                new(BaseColor: Vector4.Zero with { W = 1 }, Roughness: 1, Emissive: new(8, 0, 0))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(BoxPanel(box, matte, new(new(0, 0, -2), new(4, 4, 0.08f), 1)));
            scene.Instances.Add(BoxPanel(box, red, new(new(0, 0, 1.5f), new(2, 2, 0.08f), 2)));

            float open = RenderCenterRed(renderer, scene);
            open.Should().BeGreaterThan(0.01f, "default lighting includes the offscreen emitter");
            renderer.ReadVolumeLightEvaluations().Should().Be(0, "there are no direct lights to evaluate");

            scene.Instances.Add(BoxPanel(box, matte, new(new(0, 0, 0.6f), new(6, 6, 0.08f), 3)));
            RenderCenterRed(renderer, scene).Should().BeLessThan(open * 0.25f);

            scene.Instances[2] = BoxPanel(box, matte, new(new(0, 0, 0.6f), new(0.6f, 0.6f, 0.08f), 3));
            float partial = RenderCenterRed(renderer, scene);
            partial.Should().BeInRange(open * 0.05f, open * 0.98f);

            RenderInstance edgeOn = scene.Instances[2];
            edgeOn.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);
            edgeOn.PreviousRotation = edgeOn.Rotation;
            scene.Instances[2] = edgeOn;
            RenderCenterRed(renderer, scene).Should().BeGreaterThan(partial, "an edge-on sheet intercepts less light");

            scene.Instances.RemoveAt(2);
            RenderCenterRed(renderer, scene).Should().BeApproximately(open, open * 0.02f);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void RebasingTheSnapshotOriginAcrossACameraCutPreservesVolumeLighting()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId matte = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            MaterialId red = renderer.CreateMaterial(
                new(BaseColor: Vector4.Zero with { W = 1 }, Roughness: 1, Emissive: new(8, 0, 0))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(BoxPanel(box, matte, new(new(0, 0, -2), new(4, 4, 0.08f), 1)));
            scene.Instances.Add(BoxPanel(box, red, new(new(0, 0, 1.5f), new(2, 2, 0.08f), 2)));

            float beforeCut = RenderCenterRed(renderer, scene);
            Vector3 shift = new(0.19f, -0.1f, 0.31f);
            scene.OriginInFrame += (Double3)shift;
            scene.Camera.Position -= shift;
            scene.Camera.PreviousPosition -= shift;
            for (int i = 0; i < scene.Instances.Count; i++)
            {
                RenderInstance instance = scene.Instances[i];
                instance.Position -= shift;
                instance.PreviousPosition -= shift;
                scene.Instances[i] = instance;
            }
            scene.CameraCuts++;

            RenderCenterRed(renderer, scene).Should().BeApproximately(beforeCut, beforeCut * 0.02f);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void ASourceOutsideTheFineGridStillLightsTheReceiverThroughTheCoarseGrid()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId matte = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            MaterialId red = renderer.CreateMaterial(
                new(BaseColor: Vector4.Zero with { W = 1 }, Roughness: 1, Emissive: new(8, 0, 0))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(BoxPanel(box, matte, new(new(0, 0, -2), new(4, 4, 0.08f), 1)));
            scene.Instances.Add(BoxPanel(box, red, new(new(0, 0, 1.5f), new(2, 2, 0.08f), 2)));
            float near = RenderCenterRed(renderer, scene);

            scene.Instances[1] = BoxPanel(box, red, new(new(0, 0, 6.5f), new(2, 2, 0.08f), 2));
            RenderCenterRed(renderer, scene)
                .Should()
                .BeInRange(near * 0.001f, near * 0.5f, "a source outside the fine grid subtends a smaller solid angle");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void ANeutralOffscreenReflectorAddsFarLessIndirectLightThanAColoredOneOfTheSamePeakAlbedo()
    {
        float colored = MeasureOffscreenReflectorRed(baseColor: new(x: 1, y: 0, z: 0, w: 1), exposureStops: 0);
        float neutral = MeasureOffscreenReflectorRed(baseColor: Vector4.One, exposureStops: 0);

        colored.Should().BeGreaterThan(0.01f, "a saturated red reflector keeps its full indirect bounce");
        neutral.Should().BeGreaterThan(0.0001f, "neutral bounce is restrained rather than removed");
        neutral.Should().BeLessThan(colored * 0.1f, "low-saturation diffuse fill is restrained relative to color");
    }

    [Fact]
    public void ChangingExposureKeepsTheVolumesSceneRadianceUnchanged()
    {
        float baseReflector = MeasureOffscreenReflectorRed(baseColor: Vector4.One, exposureStops: 0);
        float boostedReflector = MeasureOffscreenReflectorRed(baseColor: Vector4.One, exposureStops: 4);
        float baseEmitter = MeasureOffscreenEmitterRed(emissive: new(8, 8, 8), exposureStops: 0);
        float boostedEmitter = MeasureOffscreenEmitterRed(emissive: new(8, 8, 8), exposureStops: 4);

        (boostedReflector / baseReflector)
            .Should()
            .BeApproximately(1f, 0.025f, "display exposure does not change the scene-referred diffuse bounce");
        (boostedEmitter / baseEmitter)
            .Should()
            .BeApproximately(1f, 0.025f, "display exposure does not change the scene-referred emission bounce");
    }

    [Fact]
    public void AGlossySurfaceOccludesOffscreenEnvironmentMissesBehindAnOpaqueWall()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer(screenTrace: true);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId glossy = renderer.CreateMaterial(new(BaseColor: Vector4.UnitW, Roughness: 0.2f, Reflectance: 1));
            MaterialId black = renderer.CreateMaterial(new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Ambient = new AmbientLight
            {
                SkyColor = new(10),
                GroundColor = new(10),
                Intensity = 1,
            };
            scene.Instances.Add(BoxPanel(box, glossy, new(new(0, 0, -1.5f), new(3, 3, 0.08f), 1)));
            float open = RenderCenterRed(renderer, scene);

            scene.Instances.Add(BoxPanel(box, black, new(new(0, 0, 1.0f), new(8, 8, 0.08f), 2)));
            scene.CameraCuts++;
            float occluded = RenderCenterRed(renderer, scene);

            open.Should().BeGreaterThan(0.1f, "an open room reflects the offscreen environment on a miss");
            occluded
                .Should()
                .BeLessThan(open * 0.25f, "an opaque wall behind the camera occludes offscreen environment misses");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void AGlossyHitSurfaceWithoutSpecularHistoryOccludesEnvironmentReflectionsOnAResetFrame()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer(screenTrace: true);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId floorMat = renderer.CreateMaterial(
                new(BaseColor: Vector4.One, Roughness: 0.05f, Model: new StandardShading(Metallic: 1))
            );
            MaterialId hitMat = renderer.CreateMaterial(
                new(BaseColor: Vector4.One, Roughness: 0.2f, Model: new StandardShading(Metallic: 1))
            );
            MaterialId black = renderer.CreateMaterial(new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Ambient = new AmbientLight
            {
                SkyColor = new(10),
                GroundColor = new(10),
                Intensity = 1,
            };
            scene.Instances.Add(BoxPanel(box, floorMat, new(new(0, -0.5f, -2.0f), new(6, 0.08f, 6), 1)));
            scene.Instances.Add(BoxPanel(box, hitMat, new(new(0, 0, -3.2f), new(6, 4, 0.08f), 2)));
            renderer.Render(scene, 1f);
            float open = renderer.ReadHdr()[4 * (54 * 64 + 32)];

            scene.Instances.Add(BoxPanel(box, black, new(new(0, 0, 1.0f), new(8, 6, 0.08f), 3)));
            scene.Instances.Add(BoxPanel(box, black, new(new(0, 2.0f, -1.0f), new(8, 0.08f, 8), 4)));
            scene.Instances.Add(BoxPanel(box, black, new(new(-2.8f, 0, -1.0f), new(0.08f, 6, 8), 5)));
            scene.Instances.Add(BoxPanel(box, black, new(new(2.8f, 0, -1.0f), new(0.08f, 6, 8), 6)));
            scene.CameraCuts++;
            scene.Time += 1.0 / 60;
            renderer.Render(scene, 1f);
            float closed = renderer.ReadHdr()[4 * (54 * 64 + 32)];

            open.Should().BeGreaterThan(1f, "an open room reflects the bright environment via the glossy wall");
            closed
                .Should()
                .BeLessThan(
                    open * 0.25f,
                    "a glossy hit surface with no specular history must obey volume occlusion inside a closed room"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The camera walks along -z in steps of 2 cm, from z = -0.45 m to -0.55 m. The step from -0.49 m to -0.51 m crosses
    /// the place where the 1 m grid moves by a whole cell, and the other steps stay within a cell. A matte wall faces the
    /// camera about <paramref name="distance"/> m ahead, inside the outer grid's fade. A wide red emitter behind the
    /// camera lights it through the grid alone. The grid carries light along 32 fixed directions, so a small emitter's
    /// beams would miss a wall this far away.
    /// </summary>
    [Theory]
    [InlineData(6.7f)]
    [InlineData(7.0f)]
    [InlineData(7.3f)]
    public void AWallInTheOuterFadeChangesNoMoreWhenTheCameraStepsAcrossAWholeCellThanWithinOne(float distance)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            RenderSnapshot scene = WallBeforeAWideEmitter(renderer, wall: -0.5f - distance, emitter: 1.5f);
            float[] lights =
            [
                .. new[] { -0.45f, -0.47f, -0.49f, -0.51f, -0.53f, -0.55f }.Select(z =>
                    RenderCenterRedFrom(renderer, scene, new(0, 0, z))
                ),
            ];
            float[] changes = [.. lights.Zip(lights.Skip(1), (before, after) => after - before)];
            float within = (changes[0] + changes[1] + changes[3] + changes[4]) / 4;

            lights.Min().Should().BeGreaterThan(1e-3f, "the emitter lights the wall through the outer grid");
            changes[2]
                .Should()
                .BeApproximately(within, lights[2] * 0.01f, "the fade follows the camera, so the snap adds no step");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The scene moves with the camera, so the wall stays <paramref name="distance"/> m ahead in the outer grid's fade,
    /// while the camera's place within its 1 m cell, and so the cell that the grid snaps to, takes five values across
    /// the cell.
    /// </summary>
    [Theory]
    [InlineData(6.8f)]
    [InlineData(7.2f)]
    public void AWallAtAFixedDistanceInTheOuterFadeGetsTheSameLightWhereverTheGridSnaps(float distance)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            var lights = new List<float>();
            foreach (float place in new[] { -0.45f, -0.2f, 0f, 0.2f, 0.45f })
            {
                RenderSnapshot scene = WallBeforeAWideEmitter(renderer, wall: place - distance, emitter: place + 2);
                lights.Add(RenderCenterRedFrom(renderer, scene, new(0, 0, place)));
            }

            lights.Min().Should().BeGreaterThan(1e-3f, "the emitter lights the wall through the outer grid");
            lights
                .Max()
                .Should()
                .BeLessThan(lights.Min() * 1.1f, "the fade follows the camera, not the cell that the grid snapped to");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The case of the corridor walk (#67): a shadow edge passes between a colored surface and a gray surface, and the
    /// camera steps 2 cm across the place where the 0.5 m grid moves by a whole cell. A sun from above lights a gray
    /// floor 1.1 m below the camera. A roof casts a shadow on the floor's part left of x = -1 m, and a red strip lies in
    /// that shadow. A gray wall stands at the floor's far end and gets the light that the floor sends, so its red shows
    /// the red strip's light. The camera stands at x = 0.24 m and then at x = 0.26 m, so only the 0.5 m grid snaps, by
    /// one cell along x; the other grids keep their cells. The two settled pictures must agree, whether the strip's
    /// light is right or wrong. The bound is a share of the wall's red with the roof taken away, when the sun reaches
    /// the strip: the camera's 2 cm step changes the wall's red by about 2e-3 of that share within a cell.
    /// </summary>
    /// <remarks>
    /// Main at c0b1d63bf failed this test: the wall's red was 8.9e-5 at x = 0.24 m and 0.0470 at x = 0.26 m, and 0.0839
    /// in the sun. Main evaluated the sun once for a block of 4 × 4 × 4 cells, at the mean place of the block's surfaces,
    /// and the snap moved the block's faces along x by one cell. At x = 0.24 m the strip's block had its mean place in
    /// the shadow; at x = 0.26 m the block held more of the sunlit floor, and its mean place lay in the sun. Since #73
    /// each cell face takes its own estimate at its surface's place.
    /// </remarks>
    [Fact]
    public void AWallBesideAShadowedRedStripGetsTheSameLightWhenTheCameraStepsAcrossASnapOfTheHalfMetreGrid()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            float sunlit = WallRedFrom(renderer, ShadowEdgeBetweenRedAndGray(renderer, roof: false), new(0.24f, 0, 0));
            RenderSnapshot scene = ShadowEdgeBetweenRedAndGray(renderer, roof: true);
            float before = WallRedFrom(renderer, scene, new(0.24f, 0, 0));
            float after = WallRedFrom(renderer, scene, new(0.26f, 0, 0));

            sunlit.Should().BeGreaterThan(0.01f, "the strip lights the wall when the sun reaches it");
            after
                .Should()
                .BeApproximately(before, 0.02f * sunlit, "the light that the strip sends does not depend on the snap");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The shadowed strip of the scene above sends the wall only bounce light, on both sides of the 0.5 m grid's snap
    /// (#73). The roof's shadow edge lies 0.3 m beside the strip, so the sun reaches no part of it. The strip faces up and
    /// sees no sunlit floor beside it, only the wall and the roof's underside, which get no direct sun. Gray light on
    /// gray paint keeps 2% (the restraint, #42), so the strip in the shadow gets at most a few hundredths of the light
    /// that it gets in the sun. The strip's wash is the wall's red with the red strip less the wall's red with a gray
    /// strip, which leaves out the neutral light of the half-lit floor at the shadow's edge. The bound is 0.02 of the
    /// strip's wash in the sun.
    /// </summary>
    /// <remarks>
    /// Main at c0b1d63bf gave 0.001 of the sunlit red at x = 0.24 m and 0.56 at x = 0.26 m, where the strip's lighting
    /// group had its mean place in the sun.
    /// </remarks>
    [Fact]
    public void AShadowedRedStripSendsTheWallOnlyBounceLightOnEitherSideOfTheSnap()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            float Wash(bool roof, float eye) =>
                WallRedFrom(renderer, ShadowEdgeBetweenRedAndGray(renderer, roof), new(eye, 0, 0))
                - WallRedFrom(renderer, ShadowEdgeBetweenRedAndGray(renderer, roof, redStrip: false), new(eye, 0, 0));
            float sunlit = Wash(roof: false, eye: 0.24f);
            float before = Wash(roof: true, eye: 0.24f);
            float after = Wash(roof: true, eye: 0.26f);

            sunlit.Should().BeGreaterThan(0.01f, "the strip lights the wall when the sun reaches it");
            (before / sunlit).Should().BeLessThan(0.02f, "the roof keeps the sun off the strip before the snap");
            (after / sunlit).Should().BeLessThan(0.02f, "the roof keeps the sun off the strip after the snap");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The case of the corridor walk (#75): light that travels along a corridor enters a fine grid at its z face from the
    /// next coarser grid, and the two grids hold different light for the same place. A red emitter closes the corridor
    /// 5.5 m behind the camera, outside both fine grids, and lights a gray end wall <paramref name="ahead"/> m ahead of the
    /// place where the grid of <paramref name="cell"/> m snaps. The camera walks along -z in ten settled steps of 2 cm,
    /// and only that grid snaps on the way, by one cell along z between the fifth and the sixth step. The end wall's red
    /// at that step must change by no more than at the steps beside it, with a slack of 0.2% of the wall's red for the
    /// rounding of the volume's sums. At 2.3 m the 0.5 m grid alone gives the wall to the screen, so the row tests the
    /// transport's hand-over and the capture's. At 3.2 m and 1.6 m the wall lies in the 0.5 m grid's and the 0.25 m
    /// grid's fade, so the rows test the read's hand-over too.
    /// </summary>
    /// <remarks>
    /// Main at 4ed3fea43 failed the row at 2.3 m: the wall's red was 0.01307 at each step before the snap and 0.009834
    /// at each step after it. The 0.5 m grid's sweep took the light at its border from the 1 m grid's cell there, and
    /// the border moved by one cell along z at the snap.
    /// </remarks>
    [Theory]
    [InlineData(0.5f, 2.3f)]
    [InlineData(0.5f, 3.2f)]
    [InlineData(0.25f, 1.6f)]
    public void AnEndWallLitAlongACorridorChangesNoMoreAtASnapThanBetweenTheStepsBesideIt(float cell, float ahead)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            float snapAt = -cell / 2;
            RenderSnapshot scene = CorridorClosedByAnEmitterBehindTheCamera(renderer, endWall: snapAt - ahead);
            float[] lights =
            [
                .. Enumerable
                    .Range(0, 10)
                    .Select(i => CenterRedFrom(renderer, scene, new(0, 0, snapAt + 0.09f - 0.02f * i))),
            ];
            float[] changes = [.. lights.Zip(lights.Skip(1), (before, after) => after - before)];
            const int snap = 4;
            float[] beside = [.. changes.Where((_, i) => i != snap)];
            float mean = beside.Average();
            float spread = beside.Max(change => MathF.Abs(change - mean));
            string record = string.Join(", ", lights.Select(light => light.ToString("G4")));

            lights.Min().Should().BeGreaterThan(1e-3f, "the emitter lights the end wall along the corridor");
            MathF
                .Abs(changes[snap] - mean)
                .Should()
                .BeLessThanOrEqualTo(
                    spread + 0.002f * lights[snap],
                    $"the grid's snap changes nothing in the picture (the wall's red at each step: {record})"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // A dark corridor 1.5 m wide and 2.2 m high along z, from a gray end wall whose face lies at z = `endWall` to the red
    // emitter at z = +5.5 m, which faces -z and fills the corridor's cross-section. Gray walls, floor and ceiling.
    private static RenderSnapshot CorridorClosedByAnEmitterBehindTheCamera(VulkanRenderer renderer, float endWall)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId gray = renderer.CreateMaterial(MaterialDesc.Color(new(x: 0.5f, y: 0.5f, z: 0.5f, w: 1), 1));
        MaterialId red = renderer.CreateMaterial(
            new(BaseColor: Vector4.Zero with { W = 1 }, Roughness: 1, Emissive: new(8, 0, 0))
        );
        const float emitter = 5.5f;
        float back = endWall - 0.08f,
            middle = (back + emitter) / 2,
            length = emitter - back;
        RenderSnapshot scene = Gpu.DarkSnapshot();
        scene.Instances.Add(BoxPanel(box, gray, new(new(0, 0, endWall - 0.04f), new(1.6f, 2.3f, 0.08f), 1)));
        scene.Instances.Add(BoxPanel(box, red, new(new(0, 0, emitter), new(1.6f, 2.3f, 0.08f), 2)));
        scene.Instances.Add(BoxPanel(box, gray, new(new(-0.79f, 0, middle), new(0.08f, 2.3f, length), 3)));
        scene.Instances.Add(BoxPanel(box, gray, new(new(0.79f, 0, middle), new(0.08f, 2.3f, length), 4)));
        scene.Instances.Add(BoxPanel(box, gray, new(new(0, -1.14f, middle), new(1.5f, 0.08f, length), 5)));
        scene.Instances.Add(BoxPanel(box, gray, new(new(0, 1.14f, middle), new(1.5f, 0.08f, length), 6)));
        return scene;
    }

    // Renders three frames from `eye` after a cut and gives the mean red of the 8 × 8 pixels at the frame's center.
    private static float CenterRedFrom(VulkanRenderer renderer, RenderSnapshot scene, Vector3 eye)
    {
        RenderCenterRedFrom(renderer, scene, eye);
        RenderCenterRed(renderer, scene);
        RenderCenterRed(renderer, scene);
        float[] hdr = renderer.ReadHdr();
        float sum = 0;
        for (int row = 28; row < 36; row++)
        for (int col = 28; col < 36; col++)
            sum += hdr[4 * (row * 64 + col)];
        return sum / 64;
    }

    // The floor's top lies 1.1 m below the camera and spans z = -2.1 m to -3.9 m ahead. Gray floor lies at x = -2.3 m to
    // -1.7 m and -1.3 m to 0.3 m, the red strip between them. The roof's shadow covers x < -1 m. The sun leans toward
    // -z, so the wall's face gets no direct light.
    private static RenderSnapshot ShadowEdgeBetweenRedAndGray(VulkanRenderer renderer, bool roof, bool redStrip = true)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId gray = renderer.CreateMaterial(MaterialDesc.Color(new(x: 0.5f, y: 0.5f, z: 0.5f, w: 1), 1));
        MaterialId red = renderer.CreateMaterial(MaterialDesc.Color(Vector4.UnitX + Vector4.UnitW, 1));
        RenderSnapshot scene = Gpu.Snapshot(new(0, 1, -0.2f), starIrradiance: 20);
        scene.Ambient = default;
        scene.Instances.Add(BoxPanel(box, gray, new(new(-2.0f, -1.14f, -3.0f), new(0.6f, 0.08f, 1.8f), 1)));
        scene.Instances.Add(
            BoxPanel(box, redStrip ? red : gray, new(new(-1.5f, -1.14f, -3.0f), new(0.4f, 0.08f, 1.8f), 2))
        );
        scene.Instances.Add(BoxPanel(box, gray, new(new(-0.5f, -1.14f, -3.0f), new(1.6f, 0.08f, 1.8f), 3)));
        scene.Instances.Add(BoxPanel(box, gray, new(new(-1.0f, -0.3f, -3.95f), new(2.6f, 1.6f, 0.08f), 4)));
        if (roof)
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: gray,
                    position: new(-2.25f, 0.9f, -3.0f),
                    scale: new(2.5f, 0.08f, 3.2f),
                    chainDepth: TestChains.CamerasFrame,
                    flags: RenderFlags.CastsShadow,
                    radius: 2.1f,
                    entity: 5
                )
            );
        return scene;
    }

    // Renders three frames from `eye` after a cut and gives the mean red of the wall's pixels at x = -1.9 m to -1.1 m and
    // y = -1.0 m to -0.4 m, beside the strip's far end.
    private static float WallRedFrom(VulkanRenderer renderer, RenderSnapshot scene, Vector3 eye)
    {
        RenderCenterRedFrom(renderer, scene, eye);
        RenderCenterRed(renderer, scene);
        RenderCenterRed(renderer, scene);
        float[] hdr = renderer.ReadHdr();
        float scale = 32 / MathF.Tan(Gpu.Fov / 2);
        const float face = -3.91f;
        int Column(float x) => (int)MathF.Round(32 + (x - eye.X) / -face * scale);
        int Row(float y) => (int)MathF.Round(32 - y / -face * scale);
        float sum = 0;
        int count = 0;
        for (int row = Row(-0.4f); row <= Row(-1.0f); row++)
        for (int col = Column(-1.9f); col <= Column(-1.1f); col++)
        {
            sum += hdr[4 * (row * 64 + col)];
            count++;
        }
        return sum / count;
    }

    /// <summary>
    /// The outer grid's fade ends 7.5 cells from the camera, wherever the grid snaps. A wall 7.6 m ahead gets none of the
    /// grid's light at any of five places of the camera within its 1 m cell, and a wall 7.4 m ahead gets some at each.
    /// </summary>
    [Fact]
    public void TheOuterFadeEndsSevenAndAHalfCellsFromTheCameraWhereverTheGridSnaps()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            var beyond = new List<float>();
            var within = new List<float>();
            foreach (float place in new[] { -0.45f, -0.2f, 0f, 0.2f, 0.45f })
            {
                // The wall's face toward the camera lies 0.04 m nearer than its center.
                RenderSnapshot far = WallBeforeAWideEmitter(renderer, wall: place - 7.64f, emitter: place + 2);
                beyond.Add(RenderCenterRedFrom(renderer, far, new(0, 0, place)));
                RenderSnapshot near = WallBeforeAWideEmitter(renderer, wall: place - 7.44f, emitter: place + 2);
                within.Add(RenderCenterRedFrom(renderer, near, new(0, 0, place)));
            }

            beyond
                .Should()
                .OnlyContain(red => red == 0, "the dark scene's only light reaches the wall through the grid");
            within
                .Should()
                .OnlyContain(red => red > 1e-3f, "the outer grid still gives a twentieth of the wall's light");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The camera reaches z = -0.51 m, in the 1 m grid's cell past a snap, once walking along -z from -0.41 m and once
    /// walking back along +z from -0.61 m, without a cut. A wall 7 m ahead lies in the outer grid's fade.
    /// </summary>
    [Fact]
    public void AWallInTheOuterFadeGetsTheSameLightWhicheverWayTheCameraCame()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            RenderSnapshot scene = WallBeforeAWideEmitter(renderer, wall: -7.5f, emitter: 1.5f);
            float forward = WalkTo(renderer: renderer, scene: scene, from: -0.41f, to: -0.51f);
            float backward = WalkTo(renderer: renderer, scene: scene, from: -0.61f, to: -0.51f);

            forward.Should().BeGreaterThan(1e-3f, "the emitter lights the wall through the outer grid");
            backward.Should().Be(forward, "the volume keeps no state from earlier frames");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Six black walls close a cube of 17 m around the camera, which stands at the center of its 1 m cell. So each wall
    /// lies in the outer grid's shell, the cells from 8 to 9 m from the camera, and the walls meet in the shell's edges
    /// and corners. Bright sky light reaches the receiver only where the shell lets it through. The corner cell with
    /// the highest index lies in the last, partial work group of each pass over all cells.
    /// </summary>
    /// <remarks>
    /// #75 changes this: the outer grid's share is 0 from 7.5 m, and there its transport passes the environment's light,
    /// so the walls at 8.5 m no longer hold the sky out. Main passes. The scene stays until the project orchestrator
    /// chooses the outer grid's stored count (#75), and then the test locks the distance at which a wall closes the sky.
    /// </remarks>
    [Fact(
        Skip = "#75: the share ends the outer grid's transport at 7.5 m; with 18 stored cells the closed receiver keeps "
            + "10.14 of the sky's light, as open"
    )]
    public void WallsInTheOuterGridsShellCloseTheSkyFromAReceiverNearTheCamera()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId matte = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            MaterialId black = renderer.CreateMaterial(new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Ambient = new AmbientLight
            {
                SkyColor = new(10),
                GroundColor = new(10),
                Intensity = 1,
            };
            scene.Instances.Add(BoxPanel(box, matte, new(new(0, 0, -2), new(4, 4, 0.08f), 1)));
            float open = RenderCenterRed(renderer, scene);

            uint entity = 2;
            foreach (int axis in new[] { 0, 1, 2 })
            foreach (float side in new[] { -8.5f, 8.5f })
            {
                Vector3 place = Vector3.Zero,
                    scale = new(17);
                place[axis] = side;
                scale[axis] = 0.08f;
                scene.Instances.Add(BoxPanel(box, black, new(place, scale, entity++)));
            }
            scene.CameraCuts++;
            float closed = RenderCenterRed(renderer, scene);

            open.Should().BeGreaterThan(0.1f, "an open receiver takes the sky's light");
            closed.Should().BeLessThan(open * 0.1f, "the shell's walls, edges and corners hold the sky out");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A wide red reflector, lit by the sun on its side that faces the receiver, stands in the outer grid's shell behind
    /// the camera, in the cells from 8 to 9 m. Those cells form groups of one cell's depth that share one evaluation of
    /// the lights.
    /// </summary>
    /// <remarks>
    /// #75 changes this: the outer grid's share is 0 from 7.5 m, so neither reflector sends light. Main passes. The scene
    /// stays until the project orchestrator chooses the outer grid's stored count (#75).
    /// </remarks>
    [Fact(
        Skip = "#75: the share ends the outer grid's transport at 7.5 m; with 18 stored cells both reflectors send 0"
    )]
    public void ASunlitReflectorInTheOuterGridsShellLightsAReceiverNearTheCamera()
    {
        float shell = MeasureWideReflectorRed(8.5f);
        float inside = MeasureWideReflectorRed(7.5f);

        inside.Should().BeGreaterThan(1e-4f, "a sunlit reflector inside the old outer cube lights the receiver");
        shell.Should().BeGreaterThan(inside * 0.5f, "the shell's groups evaluate the sun like any other group");
    }

    [Fact]
    public void ALightThatReachesOnlyTheOuterGridsShellCanLightTheVolume()
    {
        LightVolumePass.Intersects(center: new(0, 0, 9.3f), radius: 0).Should().BeTrue();
        LightVolumePass.Intersects(center: new(9.3f, -9.3f, 9.3f), radius: 0).Should().BeTrue();
        LightVolumePass.Intersects(center: new(0, 0, 9.6f), radius: 0).Should().BeFalse();
    }

    [Theory]
    [InlineData(4.25f)]
    [InlineData(4.75f)]
    public void AnEmitterJustOutsideTheMiddleGridLightsAReceiverThroughTheOuterGrid(float distance)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId matte = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            MaterialId red = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Emissive: new(8, 0, 0))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(BoxPanel(box, matte, new(new(0, 0, -2), new(4, 4, 0.08f), 1)));
            scene.Instances.Add(BoxPanel(box, red, new(new(0, 0, distance), new(6, 6, 0.08f), 2)));

            RenderCenterRed(renderer, scene)
                .Should()
                .BeGreaterThan(1e-3f, "the middle grid ends at 4 m, so the outer grid must capture the emitter once");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void OppositeFacesOfTheOuterFadeReceiveTheSameLightFromMirroredScenes()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId matte = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            MaterialId red = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Emissive: new(8, 0, 0))
            );
            var lights = new List<float>();
            foreach (float sign in new[] { -1f, 1f })
            {
                RenderSnapshot scene = Gpu.DarkSnapshot();
                scene.Camera.Rotation =
                    sign < 0 ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI);
                scene.Camera.PreviousRotation = scene.Camera.Rotation;
                scene.Instances.Add(BoxPanel(box, matte, new(new(0, 0, sign * 7.3f), new(6, 6, 0.08f), 1)));
                scene.Instances.Add(BoxPanel(box, red, new(new(0, 0, -sign * 2), new(6, 6, 0.08f), 2)));
                lights.Add(RenderCenterRedFrom(renderer, scene, Vector3.Zero));
            }

            lights[0].Should().BeGreaterThan(1e-3f, "the finite emitter lights the wall through the outer grid");
            lights[1]
                .Should()
                .BeApproximately(
                    lights[0],
                    lights[0] * 0.02f,
                    "opposite outer faces have the same interpolation support, including cells beyond index 15"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static RenderSnapshot WallBeforeAWideEmitter(VulkanRenderer renderer, float wall, float emitter)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId matte = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
        MaterialId red = renderer.CreateMaterial(
            new(BaseColor: Vector4.Zero with { W = 1 }, Roughness: 1, Emissive: new(8, 0, 0))
        );
        RenderSnapshot scene = Gpu.DarkSnapshot();
        scene.Instances.Add(BoxPanel(box, matte, new(new(0, 0, wall), new(6, 6, 0.08f), 1)));
        scene.Instances.Add(BoxPanel(box, red, new(new(0, 0, emitter), new(12, 12, 0.08f), 2)));
        return scene;
    }

    // Walks the camera along z in steps of 2 cm with no cut, then gives the red of the center pixel at the end.
    private static float WalkTo(VulkanRenderer renderer, RenderSnapshot scene, float from, float to)
    {
        RenderCenterRedFrom(renderer, scene, new(0, 0, from));
        int steps = (int)MathF.Round(MathF.Abs(to - from) / 0.02f);
        float red = 0;
        for (int i = 1; i <= steps; i++)
        {
            scene.Camera.PreviousPosition = scene.Camera.Position;
            scene.Camera.Position = new(0, 0, from + (to - from) * i / steps);
            red = RenderCenterRed(renderer, scene);
        }
        return red;
    }

    private static float RenderCenterRedFrom(VulkanRenderer renderer, RenderSnapshot scene, Vector3 eye)
    {
        scene.Camera.Position = eye;
        scene.Camera.PreviousPosition = eye;
        scene.CameraCuts++;
        return RenderCenterRed(renderer, scene);
    }

    private static float MeasureWideReflectorRed(float distance)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId receiver = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            MaterialId red = renderer.CreateMaterial(MaterialDesc.Color(Vector4.UnitX + Vector4.UnitW, 1));
            RenderSnapshot scene = Gpu.Snapshot(-Vector3.UnitZ, starIrradiance: 20);
            scene.Ambient = default;
            scene.Instances.Add(BoxPanel(box, receiver, new(new(0, 0, -1.5f), new(3, 3, 0.08f), 1)));
            scene.Instances.Add(BoxPanel(box, red, new(new(0, 0, distance), new(12, 12, 0.08f), 2)));
            return RenderCenterRed(renderer, scene);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static float MeasureOffscreenReflectorRed(Vector4 baseColor, float exposureStops)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer(exposureStops: exposureStops);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId receiver = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            MaterialId source = renderer.CreateMaterial(MaterialDesc.Color(baseColor, 1));
            RenderSnapshot scene = Gpu.Snapshot(-Vector3.UnitZ, starIrradiance: 20);
            scene.Ambient = default;
            scene.Instances.Add(BoxPanel(box, receiver, new(new(0, 0, -1.5f), new(3, 3, 0.08f), 1)));
            scene.Instances.Add(BoxPanel(box, source, new(new(0, 0, 0.75f), new(2, 2, 0.08f), 2)));
            return RenderCenterRed(renderer, scene);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static float MeasureOffscreenEmitterRed(Vector3 emissive, float exposureStops)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer(exposureStops: exposureStops);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId receiver = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            MaterialId source = renderer.CreateMaterial(
                new(BaseColor: Vector4.Zero with { W = 1 }, Roughness: 1, Emissive: emissive)
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(BoxPanel(box, receiver, new(new(0, 0, -2), new(4, 4, 0.08f), 1)));
            scene.Instances.Add(BoxPanel(box, source, new(new(0, 0, 1.5f), new(2, 2, 0.08f), 2)));
            return RenderCenterRed(renderer, scene);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
