using System.Numerics;
using Silk.NET.Vulkan;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The placement history (https://github.com/alexispurslane/tertius/wiki/temporal-renderer, "The placement history"): the batch joins the snapshot's
/// instances with the keys and the rows of the last drawn frame, and gives each placed instance its motion row. An
/// instance that the last frame drew moves from the rows that the last frame drew; a new key, a new generation or a new
/// mesh is new; an instance without an identity is still in the camera's frame. No GPU needed.
/// </summary>
public sealed class BatcherMotionTests
{
    private const int Width = 1600,
        Height = 900;

    private static readonly MeshInfo[] Meshes =
    [
        new(
            FirstIndex: 0,
            IndexCount: 36,
            VertexOffset: 0,
            VertexCount: 24,
            Radius: 0.866f,
            Deform: null,
            Closed: true
        ),
        new(
            FirstIndex: 36,
            IndexCount: 600,
            VertexOffset: 24,
            VertexCount: 276,
            Radius: 1f,
            Deform: null,
            Closed: true
        ),
    ];

    private static readonly Extent2D Size = new(Width, Height);

    private readonly FrameHistory history = new(StillRule.Window);
    private readonly SceneBatcher batcher = Batchers.Default();

    /// <summary>Batches <paramref name="snapshot"/> as the frame after the ones drawn so far, and commits it as drawn.</summary>
    private PreparedScene Draw(RenderSnapshot snapshot, float alpha = 1f)
    {
        var scene = new PreparedScene();
        FrameHistory.PendingFrame pending = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: snapshot,
            outputSize: Size,
            renderSize: Size
        );
        batcher.Prepare(
            snapshot: snapshot,
            alpha: alpha,
            highestStops: Batchers.HighestStops,
            meshes: Meshes,
            materials: MaterialSlots.Of(8),
            models: [],
            environment: default,
            region: DeformRegion.None,
            frame: pending,
            scene: scene
        );
        history.Drew(pending);
        return scene;
    }

    /// <summary>A snapshot with one instance of <paramref name="mesh"/> at <paramref name="position"/>, keyed by slot, generation and part.</summary>
    private static RenderSnapshot WithInstance(
        Vector3 position,
        uint slot = 3,
        uint generation = 1,
        int mesh = 0,
        Double3 origin = default,
        ushort part = 0
    )
    {
        RenderSnapshot snapshot = Gpu.Snapshot(Vector3.UnitY);
        snapshot.OriginInFrame = origin;
        RenderInstance instance = Gpu.Instance(
            mesh: new(mesh),
            material: new(0),
            position: position,
            scale: Vector3.One,
            chainDepth: TestChains.CamerasFrame,
            entity: slot
        );
        instance.EntityGeneration = generation;
        instance.Part = part;
        snapshot.Instances.Add(instance);
        return snapshot;
    }

    private static Vector3 TranslationOf(in GpuMotion motion) =>
        new(motion.PreviousRow0.W, motion.PreviousRow1.W, motion.PreviousRow2.W);

    [Fact]
    public void AnInstanceThatTheLastFrameDrewMovesFromTheRowsThatItDrew()
    {
        Draw(WithInstance(position: new(0, 0, -10)));

        PreparedScene scene = Draw(WithInstance(position: new(1, 0, -10)));

        GpuMotion motion = scene.Motions[0];
        ((MotionKind)motion.Kind).Should().Be(MotionKind.Moved);
        TranslationOf(motion).Should().Be(new Vector3(0, 0, -10));
        motion.PreviousRow0.Should().Be(Vector4.UnitX, "the instance did not turn or grow");
    }

    [Fact]
    public void ThePreviousRowsAreTheRowsThatTheLastFrameDrewAtItsInterpolationFraction()
    {
        RenderSnapshot snapshot = WithInstance(position: new(2, 0, -10));
        RenderInstance moving = snapshot.Instances[0];
        moving.PreviousPosition = new(0, 0, -10);
        snapshot.Instances[0] = moving;
        Draw(snapshot, alpha: 0.5f);

        PreparedScene scene = Draw(snapshot, alpha: 1f);

        TranslationOf(scene.Motions[0])
            .Should()
            .Be(
                new Vector3(1, 0, -10),
                "the last frame drew the instance halfway, not at the snapshot's previous place"
            );
    }

    [Fact]
    public void ThePreviousRowsOfAStillObjectAreRelativeToTheLastFramesEye()
    {
        // The camera rose by 1 m, so the object, still in the frame, stands 1 m lower relative to this eye.
        Draw(WithInstance(position: new(0, 0, -10)));

        PreparedScene scene = Draw(WithInstance(position: new(0, -1, -10), origin: new(0, 1, 0)));

        TranslationOf(scene.Motions[0]).Should().Be(new Vector3(0, 0, -10));
        scene.Constants.PreviousEye.Should().Be(new Vector4(x: 0, y: -1, z: 0, w: 0));
    }

    [Fact]
    public void AnInstanceThatTheLastFrameDidNotDrawIsNew()
    {
        Draw(WithInstance(position: new(0, 0, -10), slot: 3));

        PreparedScene scene = Draw(WithInstance(position: new(0, 0, -10), slot: 4));

        ((MotionKind)scene.Motions[0].Kind).Should().Be(MotionKind.New);
    }

    [Fact]
    public void EveryInstanceOfTheFirstFrameIsNew()
    {
        PreparedScene scene = Draw(WithInstance(position: new(0, 0, -10)));

        ((MotionKind)scene.Motions[0].Kind).Should().Be(MotionKind.New);
    }

    [Fact]
    public void AnInstanceInAReusedSlotWithAnotherGenerationIsNew()
    {
        Draw(WithInstance(position: new(0, 0, -10), generation: 1));

        PreparedScene scene = Draw(WithInstance(position: new(0, 0, -10), generation: 2));

        ((MotionKind)scene.Motions[0].Kind).Should().Be(MotionKind.New);
    }

    [Theory]
    [InlineData(0u, uint.MaxValue)]
    [InlineData(uint.MaxValue, 1u)]
    public void AnInstanceInAReusedSlotStartsItsOwnMotionHistory(uint oldGeneration, uint newGeneration)
    {
        Draw(WithInstance(position: new(0, 0, -10), generation: oldGeneration));
        PreparedScene replacement = Draw(WithInstance(position: new(2, 0, -10), generation: newGeneration));

        PreparedScene continued = Draw(WithInstance(position: new(3, 0, -10), generation: newGeneration));

        ((MotionKind)replacement.Motions[0].Kind).Should().Be(MotionKind.New);
        TranslationOf(replacement.Motions[0]).Should().Be(new Vector3(2, 0, -10));
        ((MotionKind)continued.Motions[0].Kind).Should().Be(MotionKind.Moved);
        TranslationOf(continued.Motions[0]).Should().Be(new Vector3(2, 0, -10));
    }

    [Fact]
    public void RenderPartsOfTheSameEntityKeepTheirOwnPreviousRows()
    {
        RenderSnapshot first = WithInstance(position: new(0, 0, -10), part: 0);
        first.Instances.Add(WithInstance(position: new(4, 0, -10), part: ushort.MaxValue).Instances[0]);
        Draw(first);
        RenderSnapshot second = WithInstance(position: new(1, 0, -10), part: 0);
        second.Instances.Add(WithInstance(position: new(5, 0, -10), part: ushort.MaxValue).Instances[0]);

        PreparedScene scene = Draw(second);

        ((MotionKind)scene.Motions[0].Kind).Should().Be(MotionKind.Moved);
        TranslationOf(scene.Motions[0]).Should().Be(new Vector3(0, 0, -10));
        ((MotionKind)scene.Motions[1].Kind).Should().Be(MotionKind.Moved);
        TranslationOf(scene.Motions[1]).Should().Be(new Vector3(4, 0, -10));
    }

    [Fact]
    public void ARenderPartThatTheLastFrameDidNotDrawIsNew()
    {
        Draw(WithInstance(position: new(0, 0, -10), part: 0));

        PreparedScene scene = Draw(WithInstance(position: new(1, 0, -10), part: 1));

        ((MotionKind)scene.Motions[0].Kind).Should().Be(MotionKind.New);
        TranslationOf(scene.Motions[0]).Should().Be(new Vector3(1, 0, -10));
    }

    [Fact]
    public void ANewLowerRenderPartDoesNotBorrowAHigherPartsPreviousRows()
    {
        Draw(WithInstance(position: new(4, 0, -10), part: 1));

        PreparedScene scene = Draw(WithInstance(position: new(1, 0, -10), part: 0));

        ((MotionKind)scene.Motions[0].Kind).Should().Be(MotionKind.New);
        TranslationOf(scene.Motions[0]).Should().Be(new Vector3(1, 0, -10));
    }

    [Theory]
    [InlineData(0u, 1u)]
    [InlineData(65535u, 65536u)]
    public void TheLastRenderPartOfASlotDoesNotHideTheNextSlotsMotion(uint slot, uint nextSlot)
    {
        RenderSnapshot first = WithInstance(position: new(0, 0, -10), slot: slot, part: ushort.MaxValue);
        first.Instances.Add(WithInstance(position: new(4, 0, -10), slot: nextSlot, part: 0).Instances[0]);
        Draw(first);
        RenderSnapshot second = WithInstance(position: new(1, 0, -10), slot: slot, part: ushort.MaxValue);
        second.Instances.Add(WithInstance(position: new(5, 0, -10), slot: nextSlot, part: 0).Instances[0]);

        PreparedScene scene = Draw(second);

        ((MotionKind)scene.Motions[0].Kind).Should().Be(MotionKind.Moved);
        TranslationOf(scene.Motions[0]).Should().Be(new Vector3(0, 0, -10));
        ((MotionKind)scene.Motions[1].Kind).Should().Be(MotionKind.Moved);
        TranslationOf(scene.Motions[1]).Should().Be(new Vector3(4, 0, -10));
        history.Invoking(record => record.AssertInvariants()).Should().NotThrow();
    }

    [Fact]
    public void SlotOrderFindsMotionWhenGenerationsRunInTheOppositeOrder()
    {
        RenderSnapshot first = WithInstance(
            position: new(0, 0, -10),
            slot: 0,
            generation: uint.MaxValue,
            part: ushort.MaxValue
        );
        first.Instances.Add(WithInstance(position: new(4, 0, -10), slot: uint.MaxValue, generation: 0).Instances[0]);
        Draw(first);
        RenderSnapshot second = WithInstance(
            position: new(1, 0, -10),
            slot: 0,
            generation: uint.MaxValue,
            part: ushort.MaxValue
        );
        second.Instances.Add(WithInstance(position: new(5, 0, -10), slot: uint.MaxValue, generation: 0).Instances[0]);

        PreparedScene scene = Draw(second);

        ((MotionKind)scene.Motions[0].Kind).Should().Be(MotionKind.Moved);
        TranslationOf(scene.Motions[0]).Should().Be(new Vector3(0, 0, -10));
        ((MotionKind)scene.Motions[1].Kind).Should().Be(MotionKind.Moved);
        TranslationOf(scene.Motions[1]).Should().Be(new Vector3(4, 0, -10));
        history.Invoking(h => h.AssertInvariants()).Should().NotThrow();
    }

    [Theory]
    [InlineData(1u, 2u)]
    [InlineData(2u, 1u)]
    public void AnotherGenerationOfTheSameSlotAndPartIsStillInTheCamerasFrame(uint generation, uint duplicateGeneration)
    {
        RenderSnapshot snapshot = WithInstance(position: new(0, 0, -10), generation: generation);
        snapshot.Instances.Add(WithInstance(position: new(4, 0, -10), generation: duplicateGeneration).Instances[0]);

        PreparedScene scene = Draw(snapshot);

        ((MotionKind)scene.Motions[1].Kind).Should().Be(MotionKind.Still);
        TranslationOf(scene.Motions[1]).Should().Be(new Vector3(4, 0, -10));
        history.DrawnPlacements.Length.Should().Be(1, "a duplicate slot and part cannot enter the placement history");
        history.Invoking(h => h.AssertInvariants()).Should().NotThrow();
    }

    [Fact]
    public void AnInstanceWhoseMeshChangedIsNew()
    {
        Draw(WithInstance(position: new(0, 0, -10), mesh: 0));

        PreparedScene scene = Draw(WithInstance(position: new(0, 0, -10), mesh: 1));

        ((MotionKind)scene.Motions[0].Kind).Should().Be(MotionKind.New);
    }

    [Fact]
    public void AnInstanceAfterAKeyThatTheLastFrameDidNotDrawStillFindsItsOwnKey()
    {
        RenderSnapshot first = WithInstance(position: new(0, 0, -10), slot: 3);
        first.Instances.Add(WithInstance(position: new(0, 0, -20), slot: 8).Instances[0]);
        Draw(first);
        RenderSnapshot second = WithInstance(position: new(0, 0, -10), slot: 5);
        second.Instances.Add(WithInstance(position: new(0, 0, -21), slot: 8).Instances[0]);

        PreparedScene scene = Draw(second);

        ((MotionKind)scene.Motions[0].Kind).Should().Be(MotionKind.New);
        ((MotionKind)scene.Motions[1].Kind).Should().Be(MotionKind.Moved);
        TranslationOf(scene.Motions[1]).Should().Be(new Vector3(0, 0, -20));
    }

    [Fact]
    public void AnInstanceOfSlotZeroThatTheLastFrameDrewMovesFromTheRowsThatItDrew()
    {
        Draw(WithInstance(position: new(0, 0, -10), slot: 0));

        PreparedScene scene = Draw(WithInstance(position: new(1, 0, -10), slot: 0));

        ((MotionKind)scene.Motions[0].Kind)
            .Should()
            .Be(MotionKind.Moved, "slot 0 and part 0 is the lowest key, not none");
        TranslationOf(scene.Motions[0]).Should().Be(new Vector3(0, 0, -10));
    }

    [Fact]
    public void AnInstanceWhoseKeyIsNotAboveTheOneBeforeItIsStillInTheCamerasFrame()
    {
        // A hand-built snapshot whose two instances both keep slot 0 and part 0: the second has no identity.
        RenderSnapshot first = WithInstance(position: new(0, 0, -10), slot: 0);
        first.Instances.Add(WithInstance(position: new(4, 0, -10), slot: 0).Instances[0]);
        Draw(first);
        var origin = new Double3(1, 2, -3);
        RenderSnapshot second = WithInstance(position: new(-1, -2, -7), slot: 0, origin: origin);
        second.Instances.Add(WithInstance(position: new(3, -2, -7), slot: 0, origin: origin).Instances[0]);

        PreparedScene scene = Draw(second);

        GpuMotion still = scene.Motions[1];
        ((MotionKind)still.Kind).Should().Be(MotionKind.Still);
        TranslationOf(still).Should().Be(new Vector3(4, 0, -10), "this frame's place, moved by the eye's step");
    }

    [Fact]
    public void AGrowingInstanceDrawsAtItsInterpolatedScale()
    {
        RenderSnapshot snapshot = WithInstance(position: new(0, 0, -10));
        RenderInstance growing = snapshot.Instances[0];
        growing.Scale = new(3);
        growing.PreviousScale = new(1);
        snapshot.Instances[0] = growing;

        PreparedScene scene = Draw(snapshot, alpha: 0.5f);

        scene.Placed[0].Scale.Should().Be(new Vector3(2));
    }

    [Fact]
    public void AnInstanceWithoutAPreviousScaleDrawsAtItsScale()
    {
        RenderSnapshot snapshot = WithInstance(position: new(0, 0, -10));
        RenderInstance instance = snapshot.Instances[0];
        instance.Scale = new(3);
        instance.PreviousScale = Vector3.Zero;
        snapshot.Instances[0] = instance;

        PreparedScene scene = Draw(snapshot, alpha: 0.5f);

        scene.Placed[0].Scale.Should().Be(new Vector3(3));
    }

    [Fact]
    public void AnInstanceWhosePreviousScaleIsTooSmallToDrawDrawsAtItsScale()
    {
        RenderSnapshot snapshot = WithInstance(position: new(0, 0, -10));
        RenderInstance instance = snapshot.Instances[0];
        instance.Scale = new(3);
        instance.PreviousScale = new(1e-20f);
        snapshot.Instances[0] = instance;

        PreparedScene scene = Draw(snapshot, alpha: 0.5f);

        scene.Placed[0].Scale.Should().Be(new Vector3(3), "a scale that no view draws counts as the current scale");
    }

    [Fact]
    public void ThePreviousEyeFollowsTheEyesOffsetFromTheRenderOrigin()
    {
        Draw(WithInstance(position: new(0, 0, -10)));
        RenderSnapshot moved = WithInstance(position: new(0, 0, -10));
        moved.Camera.Position = new(1, 2, 3);
        moved.Camera.PreviousPosition = new(1, 2, 3);

        PreparedScene scene = Draw(moved);

        scene.Constants.PreviousEye.Should().Be(new Vector4(x: -1, y: -2, z: -3, w: 0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void AnInstanceThatMirrorsBetweenTwoTicksDrawsAtItsScaleNotAFlatOne(int axis)
    {
        RenderSnapshot snapshot = WithInstance(position: new(0, 0, -10));
        RenderInstance mirrored = snapshot.Instances[0];
        mirrored.Scale = new(1, 1, 1);
        Vector3 previous = Vector3.One;
        previous[axis] = -1;
        mirrored.PreviousScale = previous;
        snapshot.Instances[0] = mirrored;

        PreparedScene scene = Draw(snapshot, alpha: 0.5f);

        scene.Placed[0].Scale.Should().Be(new Vector3(1, 1, 1), "half way between −1 and 1 the mesh has no volume");
    }

    [Theory]
    [InlineData(0f, 0f, 0f)]
    [InlineData(0.3f, 0f, 0f)]
    [InlineData(0.2f, -0.4f, 0.1f)]
    public void TheMotionProjectionPlacesAPointWhereTheTurnedCameraSeesIt(float yaw, float pitch, float roll)
    {
        var rotation = Quaternion.CreateFromYawPitchRoll(yaw, pitch, roll);
        float tanY = MathF.Tan(Gpu.Fov / 2);
        float tanX = tanY * Width / Height;
        Matrix4x4 projection = SceneBatcher.MotionProjection(rotation: rotation, tanHalfX: tanX, tanHalfY: tanY);

        foreach (Vector3 inView in (Vector3[])[new(0, 0, -5), new(1.5f, 0.8f, -6), new(-2, -1, -4)])
        {
            var point = Vector3.Transform(inView, rotation);
            var clip = Vector4.Transform(new Vector4(point, 1), projection);
            var pixel = new Vector2((clip.X / clip.W * 0.5f + 0.5f) * Width, (clip.Y / clip.W * 0.5f + 0.5f) * Height);

            Vector2 expected = Gpu.Project(point: point, cameraRotation: rotation, width: Width, height: Height);
            (pixel - expected).Length().Should().BeLessThan(1e-3f, "the point {0} in the camera's view", inView);
            clip.W.Should().BeApproximately(-inView.Z, 1e-5f, "clip w is the view depth");
        }
    }

    [Fact]
    public void AGrowingInstancesBoundFollowsItsInterpolatedSize()
    {
        RenderSnapshot snapshot = WithInstance(position: new(0, 0, -10));
        RenderInstance growing = snapshot.Instances[0];
        growing.Scale = new(4);
        growing.PreviousScale = new(2);
        snapshot.Instances[0] = growing;

        PreparedScene scene = Draw(snapshot, alpha: 0.5f);

        scene.Placed[0].Radius.Should().BeApproximately(3 * Meshes[0].Radius, 1e-5f);
    }

    [Fact]
    public void TheFrameConstantsHoldTheLastFramesCameraAndRenderSize()
    {
        RenderSnapshot first = WithInstance(position: new(0, 0, -10));
        first.Camera.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.2f);
        first.Camera.PreviousRotation = first.Camera.Rotation;
        Draw(first);

        PreparedScene scene = Draw(WithInstance(position: new(0, 0, -10)));

        var lastForward = Vector3.Transform(-Vector3.UnitZ, first.Camera.Rotation);
        var forward = new Vector3(
            scene.Constants.PreviousCameraForward.X,
            scene.Constants.PreviousCameraForward.Y,
            scene.Constants.PreviousCameraForward.Z
        );
        (forward - lastForward).Length().Should().BeLessThan(1e-6f);
        scene.Constants.PreviousViewport.Should().Be(new Vector4(x: Width, y: Height, z: 1f / Width, w: 1f / Height));
    }

    [Fact]
    public void TheHistoryKeepsTheInvariantsOfItsPlacementsAfterABatch()
    {
        RenderSnapshot snapshot = WithInstance(position: new(0, 0, -10), slot: 2);
        snapshot.Instances.Add(WithInstance(position: new(1, 0, -10), slot: 2).Instances[0]);
        snapshot.Instances.Add(WithInstance(position: new(2, 0, -10), slot: 6).Instances[0]);

        Draw(snapshot);

        history.Invoking(h => h.AssertInvariants()).Should().NotThrow();
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The step back (#258): where each point of an instance lay in the last frame, relative to this frame's eye.
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>A snapshot of one instance per place in <paramref name="places"/>, each of its own entity and turned by <paramref name="turn"/>.</summary>
    private static RenderSnapshot WithInstances(Quaternion turn, params Vector3[] places)
    {
        RenderSnapshot snapshot = Gpu.Snapshot(Vector3.UnitY);
        for (int i = 0; i < places.Length; i++)
        {
            RenderInstance instance = Gpu.Instance(
                mesh: new(0),
                material: new(0),
                position: places[i],
                scale: Vector3.One,
                chainDepth: TestChains.CamerasFrame,
                entity: (uint)(3 + i)
            );
            instance.Rotation = turn;
            instance.PreviousRotation = turn;
            instance.EntityGeneration = 1;
            snapshot.Instances.Add(instance);
        }
        return snapshot;
    }

    /// <summary>The step back of each placed instance of <paramref name="scene"/>, by the x of its place, from left to right.</summary>
    private static StepBack?[] StepsBackOf(PreparedScene scene) =>
        [
            .. scene
                .PlacedSpan.ToArray()
                .OrderBy(p => p.Position.X)
                .Select(p =>
                    scene
                        .Motions[p.PlacedIndex]
                        .StepBackSinceLastFrame(
                            GpuInstance.RowsOf(position: p.Position, rotation: p.Rotation, scale: p.Scale),
                            scene.PreviousView.Eye
                        )
                ),
        ];

    /// <summary>The camera-relative places of <paramref name="scene"/>'s placed instances, by their x, from left to right.</summary>
    private static Vector3[] PlacesOf(PreparedScene scene) =>
        [.. scene.PlacedSpan.ToArray().OrderBy(p => p.Position.X).Select(p => p.Position)];

    [Fact]
    public void AnObjectThatSlidStepsItsPointsBackToTheirLastPlaces()
    {
        Draw(WithInstances(Quaternion.Identity, new(-1, 0, -10), new(1, 0, -10)));

        PreparedScene scene = Draw(WithInstances(Quaternion.Identity, new(-1, 0, -10), new(1.01f, 0, -10)));
        StepBack?[] steps = StepsBackOf(scene);
        Vector3 point = PlacesOf(scene)[1] + new Vector3(0.2f, 0.3f, 0);

        Vector3
            .Distance(steps[1]!.Value.LastPlaceOf(point), point - new Vector3(0.01f, 0, 0))
            .Should()
            .BeLessThan(1e-4f, "the object slid 1 cm");
        Vector3
            .Distance(steps[0]!.Value.LastPlaceOf(point), point)
            .Should()
            .BeLessThan(1e-4f, "the left object stood still");
    }

    [Fact]
    public void TwoObjectsThatTurnedTogetherAboutAPointStepAPointBackToOnePlace()
    {
        Vector3 pivot = new(0, 0, -10);
        Vector3[] places = [new(-1, 0, -10), new(1, 0, -10), new(5, 0, -20)];
        Draw(WithInstances(Quaternion.Identity, places));
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.01f);
        Vector3 Turned(Vector3 place) => pivot + Vector3.Transform(place - pivot, turn);

        RenderSnapshot turned = WithInstances(turn, Turned(places[0]), Turned(places[1]), places[2]);
        RenderInstance still = turned.Instances[2];
        still.Rotation = Quaternion.Identity;
        still.PreviousRotation = Quaternion.Identity;
        turned.Instances[2] = still;
        PreparedScene scene = Draw(turned);
        StepBack?[] steps = StepsBackOf(scene);
        Vector3 point = PlacesOf(scene)[2] + new Vector3(0, 1, 0);

        Vector3
            .Distance(steps[0]!.Value.LastPlaceOf(point), steps[1]!.Value.LastPlaceOf(point))
            .Should()
            .BeLessThan(1e-4f, "the two objects turned by 0.01 rad together, as the parts of a ship do");
        Vector3
            .Distance(steps[0]!.Value.LastPlaceOf(point), point)
            .Should()
            .BeGreaterThan(0.05f, "a point 11 m from the pivot moved about 11 cm by the turn");
        Vector3
            .Distance(steps[2]!.Value.LastPlaceOf(point), point)
            .Should()
            .BeLessThan(1e-4f, "the third object stood still");
    }

    [Fact]
    public void AStillObjectSeenByAMovingEyeStepsItsPointsBackToThemselves()
    {
        Draw(WithInstance(position: new(0, 0, -10)));

        PreparedScene scene = Draw(WithInstance(position: new(0, -1, -10), origin: new(0, 1, 0)));
        Vector3 point = PlacesOf(scene)[0] + new Vector3(0.5f, 0, 0);

        Vector3
            .Distance(StepsBackOf(scene)[0]!.Value.LastPlaceOf(point), point)
            .Should()
            .BeLessThan(1e-4f, "only the eye rose, by 1 m");
    }

    [Fact]
    public void ANewObjectHasNoStepBack()
    {
        Draw(WithInstances(Quaternion.Identity, new Vector3(-1, 0, -10)));

        StepBack?[] steps = StepsBackOf(Draw(WithInstances(Quaternion.Identity, new(-1, 0, -10), new(1, 0, -10))));

        steps[1].Should().BeNull("the last frame held none of the new object's light");
        steps[0].Should().NotBeNull("the left object stood in the last frame too");
    }
}
