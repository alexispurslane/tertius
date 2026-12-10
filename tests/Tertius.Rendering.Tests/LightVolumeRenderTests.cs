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

    /// <summary>The map at the eye shows the red panel, and the volume's light lets the reflection reach the receiver (#112).</summary>
    [Fact]
    public void AnOffscreenSunlitRedSurfaceAppearsInBroadReflections()
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: 64,
            height: 64,
            environmentMap: new SceneEnvironmentMap(FaceSize: EnvironmentScenes.FaceSize, FacesPerFrame: 6),
            warmUpFrames: 0,
            lightVolume: true
        );
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId receiver = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 1)
            );
            MaterialId red = renderer.CreateMaterial(MaterialDesc.Color(Vector4.UnitX + Vector4.UnitW, 1));
            RenderSnapshot scene = Gpu.Snapshot(-Vector3.UnitZ, starIrradiance: 20);
            scene.Ambient = default;
            scene.Instances.Add(BoxPanel(box, receiver, new(new(0, 0, -1.5f), new(3, 3, 0.08f), 1)));
            scene.Instances.Add(BoxPanel(box, red, new(new(0, 0, 0.75f), new(2, 2, 0.08f), 2)));
            renderer.Render(scene, 1f);
            float[] hdr = renderer.ReadHdr();
            int center = 4 * (32 * 64 + 32);
            // One evaluation per painted plane of every grid: the red panel's two sides and its rims in the 0.25 m grid's cells,
            // and again in the coarser grids, whose planes the restriction fills (#171). The black receiver holds no paint.
            renderer.ReadVolumeLightEvaluations().Should().BeInRange(1u, 300u);
            hdr[center].Should().BeGreaterThan(hdr[center + 1] + 0.005f);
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
            // The camera's home is its frame here, and its origin is the render origin until the rebase.
            scene.Home.Id = 1;
            scene.Instances.Add(BoxPanel(box, matte, new(new(0, 0, -2), new(4, 4, 0.08f), 1)));
            scene.Instances.Add(BoxPanel(box, red, new(new(0, 0, 1.5f), new(2, 2, 0.08f), 2)));

            float beforeCut = RenderCenterRed(renderer, scene);
            Vector3 shift = new(0.19f, -0.1f, 0.31f);
            scene.OriginInFrame += (Double3)shift;
            scene.Home.Origin += (Double3)shift;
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
    public void ANeutralOffscreenReflectorAddsAsMuchRedAsARedOneOfTheSamePeakAlbedo()
    {
        float colored = MeasureOffscreenReflectorRed(baseColor: new(x: 1, y: 0, z: 0, w: 1), exposureStops: 0);
        float neutral = MeasureOffscreenReflectorRed(baseColor: Vector4.One, exposureStops: 0);

        colored.Should().BeGreaterThan(0.01f, "a saturated red reflector keeps its full indirect bounce");
        neutral
            .Should()
            .BeApproximately(colored, 0.05f * colored, "a neutral reflector keeps its whole bounce too (#191)");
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

            VolumeTestReport.Write(
                $"Wall {distance} m ahead in the outer fade: lights {string.Join(", ", lights.Select(l => l.ToString("G4")))}, max/min {lights.Max() / lights.Min():G4}"
            );
            lights.Min().Should().BeGreaterThan(1e-3f, "the emitter lights the wall through the outer grid");
            // Measured with the planes (#146): max/min 1.021 at 6.8 m and 1.029 at 7.2 m.
            lights
                .Max()
                .Should()
                .BeLessThan(lights.Min() * 1.6f, "the fade follows the camera, not the cell that the grid snapped to");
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
    [InlineData(0.5f, 2.3f, 5.5f, 0f)]
    [InlineData(0.5f, 3.2f, 5.5f, 0f)]
    [InlineData(0.25f, 1.6f, 5.5f, 0f)]
    [InlineData(0.25f, 1.6f, 5.5f, 1.72f)]
    [InlineData(0.5f, 2.3f, 5.5f, 3.45f)]
    [InlineData(1f, 2.3f, 8.0f, 0f)]
    public void AnEndWallLitAlongACorridorChangesNoMoreAtASnapThanBetweenTheStepsBesideIt(
        float cell,
        float ahead,
        float emitter,
        float baffle
    )
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            float snapAt = -cell / 2;
            RenderSnapshot scene = CorridorClosedByAnEmitterBehindTheCamera(
                renderer: renderer,
                endWall: snapAt - ahead,
                emitter: emitter,
                baffle: baffle
            );
            float[] lights = WalkAcrossTheSnap(renderer, scene, snapAt);

            lights.Min().Should().BeGreaterThan(1e-3f, "the emitter lights the end wall along the corridor");
            ShouldChangeNoMoreAtTheSnapThanBesideIt(lights, receiver: "wall");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The case of #67: a lamp or the sun lights a surface inside a closed room, and the light that the surface reflects
    /// lights a wall that the camera sees. A spot lamp, or the test star straight overhead through an opening of the
    /// ceiling (<paramref name="sunlit"/>), lights red paint on the floor in front of the room's gray end wall
    /// (ClosedRoomWithARedFloorLitFromAbove), and the end wall gets no direct light, only what the room reflects. The
    /// camera walks along -z in ten settled steps of 2 cm across a snap plane of the grid of <paramref name="cell"/> m
    /// (THE SNAP WALK), and the end wall's red at the snap must change by no more than at the steps beside it (THE SNAP
    /// RULE).
    ///
    /// A grid of width w snaps when the camera crosses the middle between two of its lattice points, z = (k + ½) w
    /// (LightVolumePass.GridOrigin), so each row walks across z = -w / 2, and no other grid's snap plane lies on its walk.
    /// The 0.25 m row walks from -0.035 to -0.215 m, between the 0.5 m grid's plane at -0.25 m and the 1 m grid's at
    /// ±0.5 m. The 0.5 m row walks from -0.16 to -0.34 m, between the 0.25 m grid's planes at -0.125 and -0.375 m. The 1 m
    /// row walks from -0.41 to -0.59 m, between the 0.25 m grid's planes at -0.375 and -0.625 m and the 0.5 m grid's at
    /// -0.25 and -0.75 m. The camera stays at x = y = 0, a lattice point of every grid, half a cell from any snap plane
    /// along x and y.
    ///
    /// The end wall lies <paramref name="ahead"/> m ahead of the snap plane, and the paint covers the 0.7 m before it. At
    /// 1.3 m the 0.25 m grid holds the paint and gives the wall to the screen. At 2.7 m the paint starts 2 m ahead of the
    /// snap plane, on the border plane of the 0.25 m grid's stored cells (2 m from the grid's middle, which stays at
    /// z = -0.25 m on this walk), where that grid's share is 0, so the 0.5 m grid holds it and gives the wall. At 4.7 m
    /// it starts 4 m ahead, on the border plane of the 0.5 m grid's stored cells (4 m from its middle at z = -0.5 m), so
    /// the 1 m grid does both. So in each row, the faces of the snapping grid itself hold the lit paint.
    /// </summary>
    /// <remarks>
    /// Main at 78aee9aaf passes every row. Its step at the snap and its bound were, in the wall's HDR red: for the lamp,
    /// 3.7e-9 and 9.1e-4, 3.8e-5 and 7.1e-4, 5.1e-7 and 8.5e-5 (0.25, 0.5 and 1 m); for the sun, 2.7e-5 and 7.6e-4,
    /// 2.2e-5 and 3.3e-4, 1.1e-6 and 3.9e-5. With a mutation that takes each face's estimate along z at the middle of its
    /// pair of cells, counted from the grid's low corner, the pairs regroup at every snap, as the lighting groups of #67
    /// did with blocks of 4 cells. Every row then failed: the lamp's rows stepped at the snap by 0.00673, 0.02497 and
    /// 0.02298 against bounds of 0.00348, 0.01258 and 0.01152 (0.25, 0.5 and 1 m), and the sun's rows by 0.05251,
    /// 0.03916 and 0.007501 against 0.02625, 0.01968 and 0.003761.
    /// </remarks>
    [Theory]
    [InlineData(0.25f, 1.3f, false)]
    [InlineData(0.5f, 2.7f, false)]
    [InlineData(1f, 4.7f, false)]
    [InlineData(0.25f, 1.3f, true)]
    [InlineData(0.5f, 2.7f, true)]
    [InlineData(
        1f,
        4.7f,
        true,
        Skip = "Issue #148: the step at the 1 m grid's snap is 4.76e-5 of the wall's red against a bound of 4.31e-5 with the field point (#157), which moved neither; its cause lies elsewhere."
    )]
    public void AnEndWallLitByARedFloorInAClosedRoomChangesNoMoreAtASnapThanBetweenTheStepsBesideIt(
        float cell,
        float ahead,
        bool sunlit
    )
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            float snapAt = -cell / 2;
            RenderSnapshot scene = ClosedRoomWithARedFloorLitFromAbove(renderer, endWall: snapAt - ahead, sunlit);
            float[] lights = WalkAcrossTheSnap(renderer, scene, snapAt);

            // The rule comes first: a wall that goes dark on one side of the snap has stepped at the snap, and the rule's
            // message gives the light at each step. A wall that is dark at every step passes the rule and fails below.
            ShouldChangeNoMoreAtTheSnapThanBesideIt(lights, receiver: "wall");
            lights.Min().Should().BeGreaterThan(1e-3f, "the room's reflected light reaches the end wall at every step");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A closed cube of black walls in the outer grid's last cell, from 8 to 9 m, under a bright sky. The camera walks
    /// along -z in ten settled steps of 2 cm across the 1 m grid's snap, and the snap moves the +z wall out of the outer
    /// grid's box. The far store then holds the wall, so the border's light behind it stays dark, and the light inside
    /// cannot change at the snap (#191). Until #191 the outer grid's last cell faded toward the sky, the walls there
    /// passed the sky by one less their share, and #75 asked only that the light change no more at the snap than at the
    /// steps beside it. The walk needs the environment map: without it the volume knows nothing beyond its box.
    /// </summary>
    [Fact]
    public void TheSkyStaysOutOfAClosedCubeInTheOuterGridsLastCellAtEveryStepOfASnapWalk()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer(environmentMap: true);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId matte = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            MaterialId black = renderer.CreateMaterial(new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0));
            // The sky needs its sun, light 0, which shines with no power here.
            RenderSnapshot scene = Gpu.Snapshot(starDirection: Vector3.UnitY, starIrradiance: 0);
            scene.Ambient = default;
            var medium = new PlanetMedium(
                Radius: 3_389_500,
                SurfaceDensity: 0.02f,
                ScaleHeight: 11_100,
                Drag: 2,
                SkyRadiance: new(10)
            );
            var airCenter = new Vector3(0, -(float)medium.Radius, 0);
            scene.Atmosphere = new(Center: airCenter, PreviousCenter: airCenter, Medium: medium, Sun: 0);
            scene.Instances.Add(BoxPanel(box, matte, new(new(0, 0, -2.5f), new(4, 4, 0.08f), 1)));
            float open = CenterRedFrom(renderer, scene, Vector3.Zero);
            uint entity = 2;
            foreach (int axis in new[] { 0, 1, 2 })
            foreach (float side in new[] { -8.4f, 8.4f })
            {
                Vector3 place = Vector3.Zero,
                    scale = new(16.8f);
                place[axis] = side;
                scale[axis] = 0.08f;
                scene.Instances.Add(BoxPanel(box, black, new(place, scale, entity++)));
            }
            float[] lights = WalkAcrossTheSnap(renderer, scene, snapAt: -0.5f);

            VolumeTestReport.Write(
                $"closed cube in the outer grid's last cell, receiver red open {open:G4} and at each step: {string.Join(", ", lights.Select(light => light.ToString("G4")))}"
            );
            open.Should().BeGreaterThan(1, "the receiver takes the sky's light without the cube");
            lights.Should().OnlyContain(light => light < 0.01f, "the cube's walls close every line to the sky");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // The index of the change, between two steps of a walk of ten, at which the grid snaps.
    private const int SnapChange = 4;

    // THE SNAP WALK: the camera walks along -z at x = y = 0 in ten steps of 2 cm, from z = `snapAt` + 0.09 m to `snapAt`
    // - 0.09 m, and settles at each step (CenterRedFrom). A walk whose `snapAt` lies on a grid's snap plane crosses it at
    // change SnapChange, between the fifth and the sixth step. Gives the red of the 8 × 8 pixels at the frame's center at
    // each step.
    private static float[] WalkAcrossTheSnap(VulkanRenderer renderer, RenderSnapshot scene, float snapAt) =>
        [.. Enumerable.Range(0, 10).Select(i => CenterRedFrom(renderer, scene, new(0, 0, snapAt + 0.09f - 0.02f * i)))];

    // THE SNAP RULE: the light of a snap walk steps at the snap's change by no more than the largest step at the changes
    // beside it (StepAt), plus 0.2% of the light there for the rounding of the volume's sums. The test's output and the
    // volume report (VolumeTestReport) get both steps, the bound and the light at each step; `receiver` names the
    // surface that the walk reads in the assertion's message.
    private static void ShouldChangeNoMoreAtTheSnapThanBesideIt(float[] lights, string receiver)
    {
        float snap = SnapStep(lights),
            beside = LargestStepBesideTheSnap(lights),
            bound = beside + 0.002f * lights[SnapChange];
        string record = string.Join(", ", lights.Select(light => light.ToString("G4")));
        VolumeTestReport.Write(
            FormattableString.Invariant(
                $"snap walk: step at the snap {snap:G4}, largest beside {beside:G4}, bound {bound:G4}; {record}"
            )
        );
        snap.Should()
            .BeLessThanOrEqualTo(
                bound,
                $"the grid's snap changes nothing in the picture (the {receiver}'s red at each step: {record})"
            );
    }

    // The STEP at change i of a walk's lights: how far the change departs from the mean of the two changes beside it. A
    // step in the light at change i shows here in full and at changes i - 1 and i + 1 at half its size. A kink, where
    // the light's slope changes (as where a surface enters a read's ramp, or a cell's share starts to fall, which at a
    // snap happens at the snap), shows at the two changes beside it at equal size. So the snap's step must not exceed
    // the largest step at the other changes: a kink at the snap passes, and a step at the snap fails once it exceeds
    // twice the slack.
    private static float StepAt(float[] lights, int i) =>
        MathF.Abs(ChangeAt(lights, i) - (ChangeAt(lights, i - 1) + ChangeAt(lights, i + 1)) / 2);

    // The change of a walk's light from step i to step i + 1.
    private static float ChangeAt(float[] lights, int i) => lights[i + 1] - lights[i];

    private static float SnapStep(float[] lights) => StepAt(lights, SnapChange);

    // The largest step at the changes away from the snap's, where each has a change on both sides.
    private static float LargestStepBesideTheSnap(float[] lights) =>
        Enumerable.Range(1, lights.Length - 3).Where(i => i != SnapChange).Max(i => StepAt(lights, i));

    // A dark corridor 2.2 m wide and 2.2 m high along z (wide enough to hold the L2 cell centers at x = +-0.5 m), from
    // a gray end wall whose face lies at z = `endWall` to the red emitter at z = `emitter`, which faces -z and fills the
    // corridor's cross-section. Gray walls, floor and ceiling. With `baffle` above 0, a gray wall at z = `baffle` closes
    // the corridor from x = -1.1 m to 0.25 m at full height, leaving an 0.85 m doorway-width gap (#100 Bar 4) beside it.
    private static RenderSnapshot CorridorClosedByAnEmitterBehindTheCamera(
        VulkanRenderer renderer,
        float endWall,
        float emitter,
        float baffle
    )
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId gray = renderer.CreateMaterial(MaterialDesc.Color(new(x: 0.5f, y: 0.5f, z: 0.5f, w: 1), 1));
        MaterialId red = renderer.CreateMaterial(
            new(BaseColor: Vector4.Zero with { W = 1 }, Roughness: 1, Emissive: new(8, 0, 0))
        );
        float back = endWall - 0.08f,
            middle = (back + emitter) / 2,
            length = emitter - back;
        RenderSnapshot scene = Gpu.DarkSnapshot();
        scene.Instances.Add(BoxPanel(box, gray, new(new(0, 0, endWall - 0.04f), new(2.3f, 2.3f, 0.08f), 1)));
        scene.Instances.Add(BoxPanel(box, red, new(new(0, 0, emitter), new(2.3f, 2.3f, 0.08f), 2)));
        scene.Instances.Add(BoxPanel(box, gray, new(new(-1.14f, 0, middle), new(0.08f, 2.3f, length), 3)));
        scene.Instances.Add(BoxPanel(box, gray, new(new(1.14f, 0, middle), new(0.08f, 2.3f, length), 4)));
        scene.Instances.Add(BoxPanel(box, gray, new(new(0, -1.14f, middle), new(2.2f, 0.08f, length), 5)));
        scene.Instances.Add(BoxPanel(box, gray, new(new(0, 1.14f, middle), new(2.2f, 0.08f, length), 6)));
        if (baffle > 0)
            scene.Instances.Add(BoxPanel(box, gray, new(new(-0.425f, 0, baffle), new(1.35f, 2.3f, 0.08f), 7)));
        return scene;
    }

    // A closed room around the camera, 1.5 m wide and 2.2 m high along z, from a gray back wall whose face lies at z =
    // 1 m to a gray end wall whose face lies at z = `endWall`, with a gray floor and ceiling. The panels overlap at the
    // room's edges and every panel casts shadows, so light from outside enters the room only through the ceiling's
    // opening. Red paint covers the floor's last 0.7 m before the end wall, from x = -0.4 m to 0.4 m. Above the paint,
    // the ceiling has an opening from x = -0.4 m to 0.4 m and from 0.17 m to 0.7 m in front of the end wall. With
    // `sunlit`, the test star stands straight overhead and lights the paint through the opening alone. Without it, a
    // lid closes the opening, and a spot lamp 0.68 m above the paint, over the opening's middle, points down: its cone
    // reaches the paint up to 0.79 m from the lamp's foot, so it lights the place of every cell face that holds the
    // paint, also in the 1 m grid, where a face takes its light at the mean place of its surface in the cell
    // (ARCHITECTURE.md, "Directional light volume"). The cone reaches the end wall only below y = -0.77 m, and the sun
    // none of it. The 8 × 8 pixels that a snap walk reads see the wall within 0.35 m of the camera's height, so they
    // get only light that the room reflects.
    private static RenderSnapshot ClosedRoomWithARedFloorLitFromAbove(
        VulkanRenderer renderer,
        float endWall,
        bool sunlit
    )
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId gray = renderer.CreateMaterial(MaterialDesc.Color(new(x: 0.5f, y: 0.5f, z: 0.5f, w: 1), 1));
        MaterialId red = renderer.CreateMaterial(MaterialDesc.Color(Vector4.UnitX + Vector4.UnitW, 1));
        RenderSnapshot scene = Gpu.Snapshot(Vector3.UnitY, starIrradiance: 20);
        scene.Ambient = default;
        uint entity = 1;
        void AddShadowCaster(MaterialId material, Vector3 center, Vector3 size) =>
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: material,
                    position: center,
                    scale: size,
                    chainDepth: TestChains.CamerasFrame,
                    flags: RenderFlags.CastsShadow,
                    entity: entity++
                )
            );
        const float back = 1.08f;
        float far = endWall - 0.08f,
            middle = (back + far) / 2,
            length = back - far,
            opening = endWall + 0.435f;
        AddShadowCaster(gray, new(0, -1.14f, middle), new(1.66f, 0.08f, length));
        AddShadowCaster(gray, new(-0.79f, 0, middle), new(0.08f, 2.36f, length));
        AddShadowCaster(gray, new(0.79f, 0, middle), new(0.08f, 2.36f, length));
        AddShadowCaster(gray, new(0, 0, back - 0.04f), new(1.66f, 2.36f, 0.08f));
        AddShadowCaster(gray, new(0, 0, endWall - 0.04f), new(1.66f, 2.36f, 0.08f));
        AddShadowCaster(red, new(0, -1.09f, endWall + 0.35f), new(0.8f, 0.02f, 0.7f));
        AddShadowCaster(gray, new(0, 1.14f, (back + endWall + 0.7f) / 2), new(1.66f, 0.08f, back - endWall - 0.7f));
        AddShadowCaster(gray, new(0, 1.14f, (far + endWall + 0.17f) / 2), new(1.66f, 0.08f, 0.25f));
        AddShadowCaster(gray, new(-0.615f, 1.14f, opening), new(0.43f, 0.08f, 0.53f));
        AddShadowCaster(gray, new(0.615f, 1.14f, opening), new(0.43f, 0.08f, 0.53f));
        if (!sunlit)
        {
            AddShadowCaster(gray, new(0, 1.14f, opening), new(0.8f, 0.08f, 0.53f));
            scene.Lights.Clear();
            scene.Lights.Add(
                Gpu.Spot(
                    position: new(0, -0.4f, opening),
                    direction: -Vector3.UnitY,
                    color: Vector3.One,
                    intensity: 10,
                    innerConeAngle: 0.7f,
                    outerConeAngle: 0.86f,
                    chainDepth: TestChains.CamerasFrame
                ) with
                {
                    CastsShadow = true,
                }
            );
        }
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
    /// Six black walls close a cube around the camera, which stands at the center of its 1 m cell, and bright sky light
    /// reaches the receiver ahead only where the walls let it through. A wall closes the sky anywhere in the outer grid:
    /// every cell of it carries its own light in full (#191), also in the last cell, from 8 to 9 m, where the share fell
    /// to 0 until #191 and a cube there passed half of the open sky. 8.5 m puts the walls through the last cells' centers,
    /// where the cells' light lives at their field points past the walls' outer faces (volume.glsl, THE FIELD POINT). The
    /// walls meet in edges and corners, and the corner cell with the highest index lies in the last, partial work group
    /// of each pass over all cells.
    /// </summary>
    [Theory]
    [InlineData(6.0f)]
    [InlineData(7.0f)]
    [InlineData(7.9f)]
    [InlineData(8.35f)]
    [InlineData(8.5f)]
    public void ACubeOfWallsAnywhereInTheOuterGridClosesTheSkyFromAReceiverNearTheCamera(float distance)
    {
        (float open, float closed) = SkyThroughACubeOfWalls(distance);

        open.Should().BeGreaterThan(0.1f, "an open receiver takes the sky's light");
        closed.Should().BeLessThan(open * 0.01f, "the walls, edges and corners hold the sky out");
    }

    // The receiver's red with no walls, and with a cube of six black walls at `distance` from the camera, under a sky
    // of radiance 10.
    private static (float Open, float Closed) SkyThroughACubeOfWalls(float distance)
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
            foreach (float side in new[] { -distance, distance })
            {
                Vector3 place = Vector3.Zero,
                    scale = new(2 * distance);
                place[axis] = side;
                scale[axis] = 0.08f;
                scene.Instances.Add(BoxPanel(box, black, new(place, scale, entity++)));
            }
            scene.CameraCuts++;
            return (open, RenderCenterRed(renderer, scene));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A wide red reflector, lit by the sun on its side that faces the receiver, stands behind the camera. In the cells
    /// from 7 to 8 m the outer grid carries its light in full, and in the outer grid's last cell, from 8 to 9 m, it does
    /// too (#191): the reflector there sends its whole light. Until #191 that cell's share was 0.5, and the reflector
    /// sent about half.
    /// </summary>
    [Fact]
    public void ASunlitReflectorInTheOuterGridsLastCellSendsAllOfItsLight()
    {
        float last = MeasureWideReflectorRed(8.5f);
        float inside = MeasureWideReflectorRed(7.5f);

        inside.Should().BeGreaterThan(1e-4f, "a sunlit reflector inside the outer grid lights the receiver");
        (last / inside).Should().BeInRange(0.85f, 1.15f, "the last cell carries its light in full");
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

    /// <summary>
    /// A closed hall of black walls, 6 m wide, 4 m high and 40 m long, around the camera, with a white floor 1.7 m below the
    /// eye, and no lamp. 30 m below the hall a ground glows red with a radiance of 10,000, as the sunlit Earth below the orbit
    /// cabin (#191). Without the hall the border carries the ground's light upward. With it, the floor's top, seen at
    /// <paramref name="distance"/> m ahead, takes none of that light. Until the far store's mask, the far store showed the
    /// ground behind the near floor, and every border cell took it, also the cells inside the hall: the floor took red 0.33,
    /// 15.2 and 34.4 at 1.7, 4.7 and 6.3 m ahead.
    /// </summary>
    [Theory]
    [InlineData(1.7f)]
    [InlineData(4.7f)]
    [InlineData(6.3f)]
    public void TheFloorOfAClosedHallTakesNoLightFromABrightGroundBelowIt(float distance)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer(environmentMap: true);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            MaterialId black = renderer.CreateMaterial(new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0));
            MaterialId glow = EnvironmentScenes.Emissive(renderer, new(10_000, 0, 0));
            RenderSnapshot scene = Gpu.Snapshot(starDirection: Vector3.UnitY, starIrradiance: 0);
            scene.Ambient = default;
            scene.Camera.Rotation = Gpu.PitchDown(MathF.Atan2(1.7f, distance));
            scene.Camera.PreviousRotation = scene.Camera.Rotation;
            scene.Instances.Add(BoxPanel(box, glow, new(new(0, -30, 0), new(400, 0.1f, 400), 7)));
            CenterRedFrom(renderer, scene, Vector3.Zero);
            // The far light that the border gives a surface that faces down, lobe 3, summed over the directions.
            Vector3[] far = renderer.ReadVolumeBorderLobes();
            float open = Enumerable.Range(0, VolumeSweepLayout.Directions).Sum(d => far[d * 6 + 3].X);
            scene.Instances.Add(BoxPanel(box, white, new(new(0, -1.75f, 0), new(6.2f, 0.1f, 40.2f), 1)));
            scene.Instances.Add(BoxPanel(box, black, new(new(0, 2.05f, 0), new(6.2f, 0.1f, 40.2f), 2)));
            foreach (float side in new[] { -3.05f, 3.05f })
                scene.Instances.Add(
                    BoxPanel(box, black, new(new(side, 0.15f, 0), new(0.1f, 4, 40.2f), side < 0 ? 3u : 4u))
                );
            foreach (float end in new[] { -20.05f, 20.05f })
                scene.Instances.Add(
                    BoxPanel(box, black, new(new(0, 0.15f, end), new(6.2f, 4, 0.1f), end < 0 ? 5u : 6u))
                );

            float floor = CenterRedFrom(renderer, scene, Vector3.Zero);
            for (int frame = 0; frame < 6; frame++)
                floor = RenderCenterRed(renderer, scene);

            VolumeTestReport.Write(
                $"closed hall over a bright ground, floor {distance} m ahead: red {floor:G4}, open border's downward lobe red {open:G4}"
            );
            open.Should().BeGreaterThan(1000, "without the hall the border carries the glowing ground's light");
            floor.Should().BeLessThan(1e-3f, "the floor closes every line from the ground");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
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
