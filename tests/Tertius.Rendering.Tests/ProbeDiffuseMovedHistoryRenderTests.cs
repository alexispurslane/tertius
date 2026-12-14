using System.Numerics;
using Tertius.Testing;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// A distant small dark moving or deformed body must not collapse the diffuse temporal history of a room lit through
/// narrow openings (issue #403), while a moving bright light source or a dark blocker occluding a bright opening still
/// makes the diffuse history follow quickly. The eye stands at one end of a matte corridor looking at a far matte wall
/// 15 m ahead, lit indirectly through a narrow glowing skylight in the ceiling.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ProbeDiffuseMovedHistoryRenderTests(ITestOutputHelper output)
{
    private const int SettlingFrames = 120;
    private const int BoilFrames = 60;

    /// <summary>The far wall's z coordinate, in m from the eye.</summary>
    private const float FarWallZ = -15f;

    /// <summary>The body's z coordinate, 6.75 m in front of the far wall, matching demo-exit's pilot distance.</summary>
    private const float BodyZ = FarWallZ + 6.75f;

    /// <summary>The region on the far wall's right flank, clear of the body's silhouette.</summary>
    private const int WallTop = 100,
        WallBottom = 260,
        WallLeft = 380,
        WallRight = 540;

    /// <summary>The least mean diffuse history length, in frames, that the far wall must keep while a distant dark body moves.</summary>
    private const float CalmHistoryFloor = 40f;

    /// <summary>The most diffuse boil on the far wall, as a share of its mean light, while a distant dark body moves. Main reads 0.0379 (deformed) and 0.0320 (fast rigid).</summary>
    private const float CalmBoilCeiling = 0.02f;

    /// <summary>The most diffuse history length, in frames, on the far wall when a bright light moves or a blocker covers the opening.</summary>
    private const float FollowHistoryCeiling = 16f;

    private static VulkanRenderer Demo(int seed = 0) =>
        Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            upscaling: new NoUpscaling(),
            screenTrace: ScreenTrace.Default,
            screenProbes: true,
            noiseSeed: (uint)seed
        );

    /// <summary>
    /// A small dark deformed or fast-moving rigid body 6.75 m in front of the far wall in a corridor lit through a
    /// narrow overhead skylight must keep the far wall's diffuse history near LongCap (48 frames) and its boil calm
    /// (#403). On main, unconditional RayMoved on deformed meshes and the binary diffuse OR collapse history to ~2 frames
    /// and expose raw first-bounce skylight noise.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADistantSmallDarkMovingOrDeformedBodyKeepsTheFarWallsDiffuseHistoryLongAndCalm(bool deformed)
    {
        (float meanFrames, float boil) = MeasureRoomWithDarkBody(deformed);
        string kind = deformed ? "deformed" : "fast rigid";
        Report($"distant dark {kind} body: far wall diffuse history {meanFrames:F1} frames, boil {boil:F4}");
        meanFrames
            .Should()
            .BeGreaterThanOrEqualTo(
                CalmHistoryFloor,
                $"a small distant dark {kind} body in front of a dark corridor must not collapse the room's diffuse history"
            );
        boil.Should()
            .BeLessThanOrEqualTo(
                CalmBoilCeiling,
                $"a small distant dark {kind} body must leave the far wall's diffuse light calm"
            );
    }

    /// <summary>
    /// A small bright glowing box swinging across the corridor carries a large share of the far wall's indirect light,
    /// so the far wall's diffuse history must cut down to follow it quickly (#403, #258).
    /// </summary>
    [Fact]
    public void AMovingBrightLightCutsTheFarWallsDiffuseHistoryToFollowIt()
    {
        float meanFrames = MeasureRoomWithBrightMover();
        Report($"moving bright box: far wall diffuse history {meanFrames:F1} frames");
        meanFrames
            .Should()
            .BeLessThanOrEqualTo(
                FollowHistoryCeiling,
                "a bright moving light that carries a large share of the probe's irradiance must cut diffuse history"
            );
    }

    /// <summary>
    /// A dark panel sliding directly across the narrow bright skylight changes the bright cells' light from last frame's
    /// bright level to dark, so weighting moved cells by max(light, last) * facing must cut the far wall's diffuse history
    /// to follow the darkening quickly (#403).
    /// </summary>
    [Fact]
    public void ADarkBlockerCrossingABrightOpeningCutsTheFarWallsDiffuseHistoryToFollowIt()
    {
        float meanFrames = MeasureRoomWithDarkBlockerOnOpening();
        Report($"dark blocker crossing skylight: far wall diffuse history {meanFrames:F1} frames");
        meanFrames
            .Should()
            .BeLessThanOrEqualTo(
                FollowHistoryCeiling,
                "a dark blocker covering a bright opening must cut diffuse history through last frame's bright cells"
            );
    }

    /// <summary>
    /// A large dark slab covering a substantial share of the far wall's cosine-weighted hemisphere in a lit room, without
    /// occluding the ceiling skylight, must cut diffuse history through the solid-angle blocker floor (#403), including
    /// across ray-steered merged 2 × 2 blocks.
    /// </summary>
    [Fact]
    public void ALargeDarkBlockerInALitRoomCutsTheFarWallsDiffuseHistoryThroughSolidAngle()
    {
        float meanFrames = MeasureRoomWithLargeLitRoomBlocker();
        Report($"large dark blocker in lit room: far wall diffuse history {meanFrames:F1} frames");
        meanFrames
            .Should()
            .BeLessThanOrEqualTo(
                FollowHistoryCeiling,
                "a large dark blocker covering a substantial share of the hemisphere in a lit room must cut diffuse history"
            );
    }

    /// <summary>
    /// A nearby glowing deforming cylinder whose rigid root stands completely still (zero root step back) must still cut
    /// diffuse history on the close wall through RayDeformed and DeformedMargin (#403).
    /// </summary>
    [Fact]
    public void ANearbyDeformingMeshWithAStillRootCutsTheCloseWallsDiffuseHistory()
    {
        float meanFrames = MeasureCloseWallWithStillRootDeformingMesh();
        Report($"nearby still-root deforming mesh: close wall diffuse history {meanFrames:F1} frames");
        meanFrames
            .Should()
            .BeLessThanOrEqualTo(
                FollowHistoryCeiling,
                "a close-up deforming mesh with a still root must register through RayDeformed and DeformedMargin"
            );
    }

    private static (float MeanFrames, float Boil) MeasureRoomWithDarkBody(bool deformed)
    {
        VulkanRenderer renderer = Demo();
        try
        {
            (RenderSnapshot scene, MeshId box) = BuildCorridor(renderer);
            MaterialId dark = renderer.CreateMaterial(
                MaterialDesc.Color(new(x: 0.05f, y: 0.05f, z: 0.05f, w: 1), roughness: 1)
            );
            MeshData? cylinderData = deformed ? Primitives.BendingCylinder(radius: 0.2f, length: 1.7f) : null;
            MeshId bodyMesh = deformed ? renderer.CreateMesh(cylinderData!) : box;
            Rig? rig = cylinderData?.Rigging?.Rig;
            int bodyIndex = scene.Instances.Count;
            float bodyY = -1.5f + (deformed ? 0f : 0.85f);
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: bodyMesh,
                    material: dark,
                    position: new(-1.2f, bodyY, BodyZ),
                    scale: deformed ? Vector3.One : new(0.4f, 1.7f, 0.3f),
                    radius: 1.2f,
                    entity: 20,
                    chainDepth: TestChains.CamerasFrame
                )
            );

            for (int frame = 0; frame < SettlingFrames; frame++)
            {
                PlaceDarkBody(scene: scene, bodyIndex: bodyIndex, bodyY: bodyY, rig: rig, frame: frame);
                Step(renderer, scene);
            }

            var blockSeries = new List<float[]>();
            double framesSum = 0;
            for (int frame = 0; frame < BoilFrames; frame++)
            {
                PlaceDarkBody(
                    scene: scene,
                    bodyIndex: bodyIndex,
                    bodyY: bodyY,
                    rig: rig,
                    frame: SettlingFrames + frame
                );
                Step(renderer, scene);
                framesSum += MeanWallFrames(renderer.ReadScreenProbeDiffuseFrames());
                blockSeries.Add(WallBlockMeans(renderer.ReadHdr()));
            }

            return ((float)(framesSum / BoilFrames), BlockSeriesBoil(blockSeries));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static void PlaceDarkBody(RenderSnapshot scene, int bodyIndex, float bodyY, Rig? rig, int frame)
    {
        // Deformed walks gently (0.02 m/frame, matching a walking pilot) with limb bend;
        // rigid moves fast (0.08 m/frame) so LongCap * change >> FollowFull.
        float amplitude = rig is not null ? 0.20f : 0.80f;
        float xNow = -1.2f + (amplitude * MathF.Sin(frame * MathF.Tau / 60f));
        float xPrev = -1.2f + (amplitude * MathF.Sin((frame - 1) * MathF.Tau / 60f));
        RenderInstance body = scene.Instances[bodyIndex];
        body.Position = new(xNow, bodyY, BodyZ);
        body.PositionInHome = body.Position;
        body.PreviousPosition = new(xPrev, bodyY, BodyZ);
        scene.Instances[bodyIndex] = body;
        scene.RigPoses.Clear();
        scene.JointPoses.Clear();
        scene.MorphWeights.Clear();
        if (rig is null)
            return;
        RigPose nowPose = BentTipPose(rig, angle: 0.25f * MathF.Sin(frame * MathF.Tau / 60f));
        RigPose prevPose = BentTipPose(rig, angle: 0.25f * MathF.Sin((frame - 1) * MathF.Tau / 60f));
        scene.AddRigPose(
            instance: bodyIndex,
            joints: nowPose.Joints.AsSpan(),
            previousJoints: prevPose.Joints.AsSpan(),
            weights: nowPose.Weights.AsSpan(),
            previousWeights: prevPose.Weights.AsSpan()
        );
    }

    private static RigPose BentTipPose(Rig rig, float angle)
    {
        int tip = rig.JointNamed("Tip")!.Value;
        RigPose rest = rig.Rest;
        return rest with
        {
            Joints = rest.Joints.SetItem(
                tip,
                rest.Joints[tip] with
                {
                    Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angle),
                }
            ),
        };
    }

    private static float MeasureRoomWithBrightMover()
    {
        VulkanRenderer renderer = Demo();
        try
        {
            (RenderSnapshot scene, MeshId box) = BuildCorridor(renderer);
            MaterialId bright = Glow(renderer, new(30, 30, 30));
            int moverIndex = scene.Instances.Count;
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: bright,
                    position: new(0, 0.5f, BodyZ),
                    scale: new(1.2f, 1.2f, 0.4f),
                    radius: 1f,
                    entity: 21,
                    chainDepth: TestChains.CamerasFrame
                )
            );

            void PlaceMover(int frame)
            {
                float xNow = 1.5f * MathF.Sin(frame * MathF.Tau / 60f);
                float xPrev = 1.5f * MathF.Sin((frame - 1) * MathF.Tau / 60f);
                RenderInstance mover = scene.Instances[moverIndex];
                mover.Position = new(xNow, 0.5f, BodyZ);
                mover.PositionInHome = mover.Position;
                mover.PreviousPosition = new(xPrev, 0.5f, BodyZ);
                scene.Instances[moverIndex] = mover;
            }

            for (int frame = 0; frame < SettlingFrames; frame++)
            {
                PlaceMover(frame);
                Step(renderer, scene);
            }

            double framesSum = 0;
            const int measureFrames = 20;
            for (int frame = 0; frame < measureFrames; frame++)
            {
                PlaceMover(SettlingFrames + frame);
                Step(renderer, scene);
                framesSum += MeanWallFrames(renderer.ReadScreenProbeDiffuseFrames());
            }

            return (float)(framesSum / measureFrames);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static float MeasureRoomWithDarkBlockerOnOpening()
    {
        VulkanRenderer renderer = Demo();
        try
        {
            (RenderSnapshot scene, MeshId box) = BuildCorridor(renderer);
            MaterialId dark = renderer.CreateMaterial(
                MaterialDesc.Color(new(x: 0.02f, y: 0.02f, z: 0.02f, w: 1), roughness: 1)
            );
            int shutterIndex = scene.Instances.Count;
            // Shutter starts parked away from the skylight at x = -4, then sweeps rapidly across the skylight at x = 0.
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: dark,
                    position: new(-4f, 2.30f, -12f),
                    scale: new(2.4f, 0.1f, 1.4f),
                    radius: 1.5f,
                    entity: 22,
                    chainDepth: TestChains.CamerasFrame
                )
            );

            for (int frame = 0; frame < SettlingFrames; frame++)
                Step(renderer, scene);

            float minFrames = float.MaxValue;
            // Sweep the dark shutter across the bright skylight in 8 frames (0.5 m/frame).
            for (int frame = 1; frame <= 10; frame++)
            {
                float xNow = -4f + (0.5f * frame);
                float xPrev = -4f + (0.5f * (frame - 1));
                RenderInstance shutter = scene.Instances[shutterIndex];
                shutter.Position = new(xNow, 2.30f, -12f);
                shutter.PositionInHome = shutter.Position;
                shutter.PreviousPosition = new(xPrev, 2.30f, -12f);
                scene.Instances[shutterIndex] = shutter;
                Step(renderer, scene);
                minFrames = MathF.Min(minFrames, MeanWallFrames(renderer.ReadScreenProbeDiffuseFrames()));
            }

            return minFrames;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static float MeasureRoomWithLargeLitRoomBlocker()
    {
        VulkanRenderer renderer = Demo();
        try
        {
            (RenderSnapshot scene, MeshId box) = BuildCorridor(renderer);
            MaterialId dark = renderer.CreateMaterial(
                MaterialDesc.Color(new(x: 0.02f, y: 0.02f, z: 0.02f, w: 1), roughness: 1)
            );
            // Settle with the skylight lit (e.x > 0), then place a large dark slab 2.2 m in front of the far wall,
            // below the skylight and clear of the upper-wall pixels measured in rows 60..115.
            for (int frame = 0; frame < SettlingFrames; frame++)
                Step(renderer, scene);

            int slabIndex = scene.Instances.Count;
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: dark,
                    position: new(0, -0.55f, FarWallZ + 2.2f),
                    scale: new(7.0f, 1.9f, 0.2f),
                    radius: 4.0f,
                    entity: 23,
                    chainDepth: TestChains.CamerasFrame
                )
            );

            float minFrames = float.MaxValue;
            for (int frame = 1; frame <= 8; frame++)
            {
                // Move slab slightly along X at 0.35 m/frame so it stays fast after its spawn frame too.
                float xNow = 0.35f * (frame - 4);
                float xPrev = 0.35f * (frame - 5);
                RenderInstance slab = scene.Instances[slabIndex];
                slab.Position = new(xNow, -0.55f, FarWallZ + 2.2f);
                slab.PositionInHome = slab.Position;
                slab.PreviousPosition = new(xPrev, -0.55f, FarWallZ + 2.2f);
                scene.Instances[slabIndex] = slab;
                Step(renderer, scene);
                if (frame >= 2)
                    minFrames = MathF.Min(
                        minFrames,
                        MeanRegionFrames(
                            frames: renderer.ReadScreenProbeDiffuseFrames(),
                            top: 70,
                            bottom: 120,
                            left: 220,
                            right: 420
                        )
                    );
            }

            return minFrames;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static float MeasureCloseWallWithStillRootDeformingMesh()
    {
        VulkanRenderer renderer = Demo();
        try
        {
            (RenderSnapshot scene, _) = BuildCorridor(renderer);
            // Stand 2.0 m from the far wall so max(t, length(position)) <= 2.2 m and DeformedMargin reaches FollowFull.
            Vector3 closeEye = new(0, 0.5f, FarWallZ + 2.0f);
            scene.Camera.Position = closeEye;
            scene.Camera.PreviousPosition = closeEye;

            MeshData cylinderData = Primitives.BendingCylinder(radius: 0.35f, length: 1.7f);
            MeshId cylinderMesh = renderer.CreateMesh(cylinderData);
            Rig rig = cylinderData.Rigging!.Rig;
            int cylinderIndex = scene.Instances.Count;
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: cylinderMesh,
                    material: Glow(renderer, new(25, 25, 25)),
                    position: new(-0.85f, -0.35f, FarWallZ + 1.0f),
                    scale: Vector3.One,
                    radius: 1.2f,
                    entity: 24,
                    chainDepth: TestChains.CamerasFrame
                )
            );

            for (int frame = 0; frame < SettlingFrames; frame++)
            {
                PoseBentCylinder(scene: scene, instanceIndex: cylinderIndex, rig: rig, frame: frame);
                Step(renderer, scene);
            }

            double framesSum = 0;
            const int measureFrames = 20;
            for (int frame = 0; frame < measureFrames; frame++)
            {
                PoseBentCylinder(scene: scene, instanceIndex: cylinderIndex, rig: rig, frame: SettlingFrames + frame);
                Step(renderer, scene);
                framesSum += MeanWallFrames(renderer.ReadScreenProbeDiffuseFrames());
            }

            return (float)(framesSum / measureFrames);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static void PoseBentCylinder(RenderSnapshot scene, int instanceIndex, Rig rig, int frame)
    {
        scene.RigPoses.Clear();
        scene.JointPoses.Clear();
        scene.MorphWeights.Clear();
        RigPose nowPose = BentTipPose(rig, angle: 0.3f * MathF.Sin(frame * MathF.Tau / 60f));
        RigPose prevPose = BentTipPose(rig, angle: 0.3f * MathF.Sin((frame - 1) * MathF.Tau / 60f));
        scene.AddRigPose(
            instance: instanceIndex,
            joints: nowPose.Joints.AsSpan(),
            previousJoints: prevPose.Joints.AsSpan(),
            weights: nowPose.Weights.AsSpan(),
            previousWeights: prevPose.Weights.AsSpan()
        );
    }

    /// <summary>
    /// A matte corridor 8 m wide, 4 m tall and 20 m long ending at <see cref="FarWallZ"/>, lit indirectly through one
    /// narrow glowing skylight panel in the ceiling (2 m × 0.8 m at z = −12 m).
    /// </summary>
    private static (RenderSnapshot Scene, MeshId Box) BuildCorridor(VulkanRenderer renderer)
    {
        RenderSnapshot scene = Dark();
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId wall = renderer.CreateMaterial(
            MaterialDesc.Color(new(x: 0.45f, y: 0.45f, z: 0.45f, w: 1), roughness: 1)
        );
        MaterialId skylight = Glow(renderer, new(40, 40, 40));

        RenderInstance Slab(MaterialId material, Vector3 center, Vector3 size, uint entity) =>
            Gpu.Instance(
                mesh: box,
                material: material,
                position: center,
                scale: size,
                radius: size.Length() / 2,
                entity: entity,
                chainDepth: TestChains.CamerasFrame
            );

        // Floor, ceiling, far wall, back wall, left wall, right wall.
        scene.Instances.Add(Slab(material: wall, center: new(0, -1.6f, -6), size: new(8, 0.2f, 20), entity: 2));
        scene.Instances.Add(Slab(material: wall, center: new(0, 2.6f, -6), size: new(8, 0.2f, 20), entity: 3));
        scene.Instances.Add(
            Slab(material: wall, center: new(0, 0.5f, FarWallZ - 0.1f), size: new(8, 4.4f, 0.2f), entity: 4)
        );
        scene.Instances.Add(Slab(material: wall, center: new(0, 0.5f, 4.1f), size: new(8, 4.4f, 0.2f), entity: 5));
        scene.Instances.Add(Slab(material: wall, center: new(-4.1f, 0.5f, -6), size: new(0.2f, 4.4f, 20), entity: 6));
        scene.Instances.Add(Slab(material: wall, center: new(4.1f, 0.5f, -6), size: new(0.2f, 4.4f, 20), entity: 7));
        // Narrow skylight panel in the ceiling, 3 m in front of the far wall.
        scene.Instances.Add(
            Slab(material: skylight, center: new(0, 2.48f, -12), size: new(2.0f, 0.08f, 0.8f), entity: 8)
        );
        return (scene, box);
    }

    private static float MeanWallFrames(float[] frames) =>
        MeanRegionFrames(frames: frames, top: WallTop, bottom: WallBottom, left: WallLeft, right: WallRight);

    private static float MeanRegionFrames(float[] frames, int top, int bottom, int left, int right)
    {
        double sum = 0;
        int count = 0;
        for (int y = top; y <= bottom; y++)
        for (int x = left; x <= right; x++)
        {
            sum += frames[(y * Width) + x];
            count++;
        }

        return (float)(sum / count);
    }

    private static float[] WallBlockMeans(float[] hdr)
    {
        const int side = 16;
        int rows = (WallBottom - WallTop + 1) / side;
        int cols = (WallRight - WallLeft + 1) / side;
        float[] means = new float[rows * cols];
        for (int by = 0; by < rows; by++)
        for (int bx = 0; bx < cols; bx++)
        {
            float sum = 0;
            for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                int at = 4 * (((WallTop + (by * side) + y) * Width) + WallLeft + (bx * side) + x);
                sum += (0.2126f * hdr[at]) + (0.7152f * hdr[at + 1]) + (0.0722f * hdr[at + 2]);
            }

            means[(by * cols) + bx] = sum / (side * side);
        }

        return means;
    }

    private static float BlockSeriesBoil(IReadOnlyList<float[]> frames)
    {
        int blocks = frames[0].Length;
        float spread = 0,
            light = 0;
        for (int b = 0; b < blocks; b++)
        {
            float mean = frames.Average(f => f[b]);
            spread += MathF.Sqrt(frames.Average(f => (f[b] - mean) * (f[b] - mean)));
            light += mean;
        }

        return spread / light;
    }

    private static void Step(VulkanRenderer renderer, RenderSnapshot scene)
    {
        scene.Time += FrameHistoryTesting.FilmStep;
        renderer.Render(scene, 1f);
    }

    private void Report(string line)
    {
        output.WriteLine(line);
        TestReport.Write(line);
    }
}
