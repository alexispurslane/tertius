using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The impostor decisions on the CPU, through the real batcher: hysteresis, the 2 / h recapture rule for every
/// error term, the capture budget and priorities, tile eviction, exclusions and allocation.
/// </summary>
public sealed class ImpostorManagerTests
{
    private const int Width = 1280,
        Height = 720;
    private const int Sphere = 1;
    private const int MorphingBox = 2;

    private static readonly MeshData MorphingBoxData = Primitives.MorphingBox(new(0.5f));

    private static readonly MeshInfo[] Meshes =
    [
        new(
            FirstIndex: 0,
            IndexCount: 36,
            VertexOffset: 0,
            VertexCount: 24,
            Radius: MathF.Sqrt(0.75f),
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
        new(
            FirstIndex: 636,
            IndexCount: (uint)MorphingBoxData.Indices.Length,
            VertexOffset: 324,
            VertexCount: (uint)MorphingBoxData.Vertices.Length,
            Radius: GeometryStore.Radius(MorphingBoxData.Vertices),
            Deform: MeshDeform.Pack(StagedMesh.Of(MorphingBoxData))!.Deform,
            Closed: true
        ),
    ];

    private static readonly MaterialId BallMaterial = new(0);
    private static readonly MaterialId OtherMaterial = new(1);
    private static readonly MaterialId GlassMaterial = MaterialSlots.Glass;
    private static readonly MaterialId FringedMaterial = MaterialSlots.Fringed;
    private static readonly MaterialId CutoutMaterial = MaterialSlots.Cutout;

    /// <summary>
    /// The material slots: every one opaque but those of <see cref="GlassMaterial"/>, <see cref="FringedMaterial"/> and
    /// <see cref="CutoutMaterial"/>.
    /// </summary>
    private static readonly MaterialInfo[] Materials = MaterialSlots.Of(8);

    private static readonly Vector3 SunDirection = Vector3.Normalize(new(0.3f, 0.8f, 0.5f));

    private sealed class Harness
    {
        public readonly SceneBatcher Batcher;
        public readonly PreparedScene Scene = new();
        public readonly ImpostorManager Manager;

        private readonly DeformRegion region;
        private readonly ModelDesc[] models;
        private readonly FrameHistory history = new(StillRule.Window);

        /// <param name="screenProbes">Whether the batcher prepares frames for the screen probes, whose forward objects take their own light.</param>
        public Harness(
            int tiles = 64,
            DeformRegion region = default,
            ModelDesc[]? models = null,
            bool screenProbes = false
        )
        {
            Batcher = screenProbes ? ProbesBatcher() : Batchers.Default();
            Manager = new(tiles);
            Batcher.Processors.Add(Manager);
            this.region = region;
            this.models = models ?? [];
        }

        /// <summary>Batches <paramref name="snapshot"/> as the frame after the ones before it, and commits it as drawn.</summary>
        public PreparedScene Run(RenderSnapshot snapshot, EnvironmentDraw environment = default)
        {
            FrameHistory.PendingFrame frame = history.Begin(
                snapshot: snapshot,
                step: FrameHistoryTesting.FilmStep,
                draw: 0,
                outputSize: new(Width, Height),
                renderSize: new(Width, Height)
            );
            Batcher.Prepare(
                snapshot: snapshot,
                alpha: 1f,
                highestStops: Batchers.HighestStops,
                meshes: Meshes,
                materials: Materials,
                models: models,
                environment: environment,
                region: region,
                frame: frame,
                scene: Scene
            );
            history.Drew(frame);
            return Scene;
        }

        /// <summary>
        /// Batches <paramref name="snapshot"/> twice: the frame that captures its new impostors, and the frame that first
        /// draws those captures.
        /// </summary>
        public PreparedScene Settle(RenderSnapshot snapshot)
        {
            Run(snapshot);
            return Run(snapshot);
        }

        public ImpostorStatus Status(uint entity, ushort part = 0, MaterialId? material = null)
        {
            ImpostorStatus? status = Manager.Status(Key(entity, part, material));
            status.Should().NotBeNull("entity {0} part {1} must be known", entity, part);
            return status.Value;
        }
    }

    /// <summary>A batcher with the default cascaded lights for a renderer under the screen probes.</summary>
    private static SceneBatcher ProbesBatcher() =>
        new(
            cascadedLights: new RendererOptions().CascadedLights,
            shadowMapSize: ShadowMap.DefaultSize,
            depthRangeScale: 16f,
            raysLeaveTheScreen: true,
            screenProbes: true
        );

    private static RenderSnapshot Snapshot(Vector3? sun = null, float intensity = 3f)
    {
        RenderSnapshot snapshot = Gpu.Snapshot(sun ?? SunDirection, intensity);
        return snapshot;
    }

    /// <summary>The distance at which a unit sphere has projected height <paramref name="height"/> on the 720 px output.</summary>
    private static float DistanceFor(float height, float radius = 1f)
    {
        float tangent = height * MathF.Tan(Gpu.Fov / 2) / Height;
        return radius * MathF.Sqrt(1 + tangent * tangent) / tangent;
    }

    /// <summary>The key of a ball: its entity, of generation 0 as Gpu.Instance makes it, its part, the sphere mesh, and its material's slot.</summary>
    private static ImpostorKey Key(uint entity, ushort part = 0, MaterialId? material = null) =>
        new(
            Entity: new(Index: entity, Generation: 0),
            Part: part,
            Mesh: Sphere,
            Material: MaterialStore.Slot(material ?? BallMaterial)
        );

    private static RenderInstance Ball(
        uint entity,
        Vector3 position,
        Quaternion? rotation = null,
        RenderFlags flags = RenderFlags.None,
        Vector3? scale = null,
        ushort part = 0,
        MaterialId? material = null,
        HemisphereUp? hemisphere = null
    )
    {
        RenderInstance ball = Gpu.Instance(
            mesh: new(Sphere),
            material: material ?? BallMaterial,
            position: position,
            scale: scale ?? Vector3.One,
            rotation: rotation,
            flags: flags,
            entity: entity,
            part: part,
            chainDepth: TestChains.CamerasFrame
        );
        ball.Hemisphere = hemisphere ?? ball.Hemisphere;
        return ball;
    }

    /// <summary>An invisible sphere of <paramref name="radius"/> that casts a far shadow: a moon, for an eclipse.</summary>
    private static RenderInstance Moon(Vector3 center, float radius) =>
        RenderInstance.Create(
            mesh: new(Sphere),
            material: BallMaterial,
            position: center,
            rotation: Quaternion.Identity,
            scale: new(radius),
            boundingRadius: 0,
            hemisphere: HemisphereUp.Even,
            chainDepth: TestChains.CamerasFrame,
            flags: RenderFlags.CastsShadow,
            entityIndex: 9_999,
            part: 0
        );

    [Fact]
    public void ProjectedHeightIsTheDiameterOfTheSpheresImageAtTheCenterOfTheScreen()
    {
        var camera = new CameraView
        {
            Height = Height,
            TanHalfX = MathF.Tan(Gpu.Fov / 2) * Width / Height,
            TanHalfY = MathF.Tan(Gpu.Fov / 2),
        };
        float distance = 12f,
            radius = 2f;
        // The tangent cone's half angle, projected: the image's top and bottom edges are at ±tan(asin(r / d)).
        float top = Gpu.Project(
            point: new(0, distance * MathF.Tan(MathF.Asin(radius / distance)), -distance),
            width: Width,
            height: Height
        ).Y;
        float bottom = Gpu.Project(
            point: new(0, -distance * MathF.Tan(MathF.Asin(radius / distance)), -distance),
            width: Width,
            height: Height
        ).Y;
        ImpostorManager.ProjectedHeight(distance, radius, camera).Should().BeApproximately(bottom - top, 0.01f);
        ImpostorManager
            .ProjectedHeight(1.5f, 2f, camera)
            .Should()
            .Be(float.PositiveInfinity, "the eye is inside the sphere");
        ImpostorManager.ProjectedHeight(DistanceFor(200, 3f), 3f, camera).Should().BeApproximately(200f, 0.01f);
    }

    [Fact]
    public void HysteresisSwitchesBelow200AndBackAbove300()
    {
        var harness = new Harness();
        (float Height, bool Impostor)[] steps =
        [
            (320, false),
            (250, false),
            (199, true),
            (250, true),
            (299, true),
            (301, false),
            (201, false),
            (150, true),
        ];
        foreach ((float h, bool expected) in steps)
        {
            RenderSnapshot snapshot = Snapshot();
            snapshot.Instances.Add(Ball(entity: 1, position: new(0, 0, -DistanceFor(h))));
            PreparedScene scene = harness.Settle(snapshot);
            harness.Status(1).Impostor.Should().Be(expected, "at {0} px", h);
            // An impostor with a capture leaves the mesh batch; geometry stays in it.
            scene.VisibleCount.Should().Be(expected ? 0 : 1);
            harness.Manager.Draws.Length.Should().Be(expected ? 1 : 0);
        }
    }

    [Fact]
    public void EachPartOfAFarModelIsAnImpostorOfItsOwn()
    {
        // Two balls of the other material, 3 m apart along the entity's X.
        var pair = new ModelDesc([
            new(
                Mesh: new(Sphere),
                Material: OtherMaterial,
                Offset: Pose.Identity,
                Scale: Vector3.One,
                BoundingRadius: 1
            ),
            new(
                Mesh: new(Sphere),
                Material: OtherMaterial,
                Offset: new(new(3, 0, 0), Quaternion.Identity),
                Scale: Vector3.One,
                BoundingRadius: 1
            ),
        ]);
        var harness = new Harness(models: [pair]);
        RenderSnapshot snapshot = Snapshot();
        RenderInstance far = Ball(entity: 5, position: new(0, 0, -DistanceFor(100)));
        far.Mesh = MeshId.None;
        far.Material = MaterialId.None;
        far.Model = new(0);
        snapshot.Instances.Add(far);

        harness.Settle(snapshot);

        harness.Status(5, part: 0, material: OtherMaterial).Impostor.Should().BeTrue();
        harness.Status(5, part: 1, material: OtherMaterial).Impostor.Should().BeTrue();
        harness.Manager.Draws.Length.Should().Be(2, "each part keeps its own tile");
    }

    [Fact]
    public void NoImpostorCelestialAndNearlyEnclosingObjectsStayGeometry()
    {
        var harness = new Harness();
        RenderSnapshot snapshot = Snapshot();
        snapshot.Instances.Add(Ball(entity: 1, position: new(-30, 0, -200), flags: RenderFlags.NoImpostor));
        snapshot.Instances.Add(Ball(entity: 2, position: new(-10, 0, -200), flags: RenderFlags.Celestial));
        snapshot.Instances.Add(Ball(entity: 4, position: new(30, 0, -200)));
        PreparedScene scene = harness.Settle(snapshot);
        scene.VisibleCount.Should().Be(2, "the impostor leaves the geometry");
        harness.Manager.Draws.Length.Should().Be(1);
        harness.Manager.Status(Key(1)).Should().BeNull("NoImpostor objects are never considered");
        harness.Manager.Status(Key(2)).Should().BeNull("Celestial objects are never impostors");
        harness.Status(4).Impostor.Should().BeTrue();
    }

    /// <summary>A snapshot with one posed morphing box at rest, 150 px high on the output.</summary>
    private static RenderSnapshot SmallPosedBox()
    {
        RenderSnapshot snapshot = Snapshot();
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: new(MorphingBox),
                material: BallMaterial,
                position: new(0, 0, -DistanceFor(150, radius: Meshes[MorphingBox].Radius)),
                scale: Vector3.One,
                entity: 1,
                chainDepth: TestChains.CamerasFrame
            )
        );
        RigPose rest = MorphingBoxData.Rigging!.Rig.Rest;
        snapshot.AddRigPose(
            instance: 0,
            joints: rest.Joints.AsSpan(),
            previousJoints: rest.Joints.AsSpan(),
            weights: rest.Weights.AsSpan(),
            previousWeights: rest.Weights.AsSpan()
        );
        return snapshot;
    }

    [Fact]
    public void DeformedInstanceNeverBecomesAnImpostor()
    {
        var harness = new Harness(region: new(Base: 1_024, Capacity: 1_000, PoseRowCapacity: 1_000, JobCapacity: 100));

        PreparedScene scene = harness.Run(SmallPosedBox());

        scene.Deforms.Length.Should().Be(1);
        harness.Manager.Draws.Length.Should().Be(0, "an impostor's capture knows nothing of the pose");
        scene.VisibleCount.Should().Be(1);
    }

    [Fact]
    public void PosedInstanceDrawnAsUploadedCanBecomeAnImpostor()
    {
        var harness = new Harness(region: DeformRegion.None);

        PreparedScene scene = harness.Settle(SmallPosedBox());

        scene.UndeformedPosedInstances.Should().Be(1);
        harness.Manager.Draws.Length.Should().Be(1, "drawn as uploaded, it is a static instance");
    }

    [Fact]
    public void AGlassMaterialNeverBecomesAnImpostor()
    {
        var harness = new Harness();
        RenderSnapshot snapshot = Snapshot();
        snapshot.Instances.Add(Ball(entity: 3, position: new(10, 0, -200), material: GlassMaterial));
        snapshot.Instances.Add(Ball(entity: 4, position: new(30, 0, -200)));

        harness.Run(snapshot);

        harness.Manager.Status(Key(3, material: GlassMaterial)).Should().BeNull("a capture has no transparent pass");
        harness.Status(4).Impostor.Should().BeTrue("an opaque ball as small on the screen does become one");
    }

    [Fact]
    public void ACutoutMaterialMayBecomeAnImpostor()
    {
        var harness = new Harness();
        RenderSnapshot snapshot = Snapshot();
        snapshot.Instances.Add(Ball(entity: 3, position: new(10, 0, -200), material: CutoutMaterial));

        harness.Run(snapshot);

        harness
            .Manager.Status(Key(3, material: CutoutMaterial))!
            .Value.Impostor.Should()
            .BeTrue("its capture discards the texels below the cutoff, as the G-buffer pass does");
        harness
            .Manager.Captures[0]
            .Alpha.Should()
            .Be(new AlphaMode(new CutoutAlpha(Cutoff: 0.5f)), "the capture pass chooses its cutout pipeline by it");
    }

    [Fact]
    public void AFringedMaterialNeverBecomesAnImpostor()
    {
        var harness = new Harness();
        RenderSnapshot snapshot = Snapshot();
        snapshot.Instances.Add(Ball(entity: 3, position: new(10, 0, -200), material: FringedMaterial));
        snapshot.Instances.Add(Ball(entity: 4, position: new(30, 0, -200)));

        harness.Run(snapshot);

        harness
            .Manager.Status(Key(3, material: FringedMaterial))
            .Should()
            .BeNull(
                "a capture has no transparent pass to draw the fringe in (https://github.com/alexispurslane/tertius/wiki/skin-and-hair, decision 24)"
            );
        harness.Status(4).Impostor.Should().BeTrue("an opaque ball as small on the screen does become one");
    }

    [Fact]
    public void ASecondInstanceWithTheSameKeyInOneFrameStaysGeometry()
    {
        // The same entity and part twice, as a faulty snapshot could have it.
        var harness = new Harness();
        RenderSnapshot snapshot = Snapshot();
        snapshot.Instances.Add(Ball(entity: 5, position: new(-5, 0, -100)));
        snapshot.Instances.Add(Ball(entity: 5, position: new(5, 0, -100)));
        harness.Run(snapshot);
        harness.Manager.Captures.Length.Should().Be(1);
        PreparedScene scene = harness.Run(snapshot);
        harness.Manager.Draws.Length.Should().Be(1);
        scene.VisibleCount.Should().Be(1);
    }

    [Fact]
    public void AnInstanceInTheSlotOfADestroyedOneWithTheSamePartMeshAndMaterialGetsItsOwnImpostorState()
    {
        var harness = new Harness();
        RenderSnapshot first = Snapshot();
        first.Instances.Add(Ball(entity: 1, position: new(0, 0, -DistanceFor(150))) with { EntityGeneration = 1 });
        harness.Settle(first);
        harness.Manager.Draws.Length.Should().Be(1, "the old ball draws as an impostor below 200 px");
        RenderSnapshot second = Snapshot();
        second.Instances.Add(Ball(entity: 1, position: new(0, 0, -DistanceFor(250))) with { EntityGeneration = 2 });

        PreparedScene scene = harness.Run(second);

        harness.Manager.Draws.Length.Should().Be(0, "the new ball's own state starts as geometry, above 200 px");
        scene.VisibleCount.Should().Be(1);
    }

    [Fact]
    public void TwoPartsOfOneEntitySharingAMeshAndAMaterialAreSeparateImpostors()
    {
        var harness = new Harness();
        float far = DistanceFor(120f),
            close = DistanceFor(400f);
        Vector3 left = Vector3.Normalize(new(-3, 0, -far)),
            right = Vector3.Normalize(new(3, 0, -far));

        RenderSnapshot Scene(float rightDistance, MaterialId? leftMaterial = null)
        {
            RenderSnapshot snapshot = Snapshot();
            snapshot.Instances.Add(Ball(entity: 1, position: left * far, part: 0, material: leftMaterial));
            snapshot.Instances.Add(Ball(entity: 1, position: right * rightDistance, part: 1));
            return snapshot;
        }

        // Both parts are below 200 px: each gets its own capture and tile, and both draw as impostors from the next frame.
        harness.Run(Scene(far));
        harness.Manager.Captures.Length.Should().Be(2);
        PreparedScene scene = harness.Run(Scene(far));
        harness.Manager.Draws.Length.Should().Be(2);
        scene.VisibleCount.Should().Be(0);
        ImpostorStatus first = harness.Status(1, part: 0),
            second = harness.Status(1, part: 1);
        first.Impostor.Should().BeTrue();
        second.Impostor.Should().BeTrue();
        second.Tile.Should().NotBe(first.Tile, "each part has its own capture");

        // Part 1 comes close and returns to geometry. Part 0 stays an impostor and keeps its capture.
        scene = harness.Run(Scene(close));
        harness.Status(1, part: 0).Impostor.Should().BeTrue();
        harness.Status(1, part: 1).Impostor.Should().BeFalse();
        harness.Manager.Captures.Length.Should().Be(0);
        harness.Manager.Draws.ToArray().Should().ContainSingle().Which.Tile.Should().Be(first.Tile);
        scene.VisibleSpan.ToArray().Should().ContainSingle().Which.Part.Should().Be(1);

        // Part 1 goes back: it is an impostor again with its own capture, which is still current.
        scene = harness.Run(Scene(far));
        harness.Status(1, part: 1).Impostor.Should().BeTrue();
        harness.Manager.Captures.Length.Should().Be(0);
        harness.Manager.Draws.ToArray().Select(d => d.Tile).Should().BeEquivalentTo([first.Tile, second.Tile]);
        scene.VisibleCount.Should().Be(0);

        // A part that changes its material is a new key: it never draws the old capture, and the other part is untouched.
        harness.Run(Scene(far, leftMaterial: OtherMaterial));
        harness
            .Manager.Captures.ToArray()
            .Should()
            .ContainSingle()
            .Which.Material.Should()
            .Be(MaterialStore.Slot(OtherMaterial));
        harness.Status(1, part: 0, material: OtherMaterial).Tile.Should().NotBe(first.Tile).And.NotBe(second.Tile);
        harness.Status(1, part: 1).Tile.Should().Be(second.Tile);
    }

    /// <summary>
    /// Captures an object at <paramref name="height"/> px, draws the capture in the next frame, and returns the harness and
    /// the object's distance.
    /// </summary>
    private static (Harness Harness, float Distance) Captured(
        float height,
        Vector3? sun = null,
        HemisphereUp? hemisphere = null
    )
    {
        var harness = new Harness();
        float distance = DistanceFor(height);
        RenderSnapshot snapshot = Snapshot(sun);
        snapshot.Instances.Add(Ball(entity: 1, position: new(0, 0, -distance), hemisphere: hemisphere));
        harness.Run(snapshot);
        harness.Manager.Captures.Length.Should().Be(1, "the first sight of an impostor is captured");
        harness.Run(snapshot);
        harness.Manager.Draws.Length.Should().Be(1, "the next frame draws the capture");
        return (harness, distance);
    }

    private static int CapturesAfter(
        Harness harness,
        RenderInstance instance,
        Vector3? sun = null,
        float intensity = 3f,
        Quaternion? camera = null
    )
    {
        RenderSnapshot snapshot = Snapshot(sun, intensity);
        if (camera is Quaternion rotation)
        {
            snapshot.Camera.Rotation = rotation;
            snapshot.Camera.PreviousRotation = rotation;
        }

        snapshot.Instances.Add(instance);
        harness.Run(snapshot);
        harness.Manager.Draws.Length.Should().Be(1, "the object stays an impostor");
        return harness.Manager.Captures.Length;
    }

    [Theory]
    [InlineData(150f)]
    [InlineData(60f)]
    [InlineData(12f)]
    public void ChangingTheViewDirectionRecapturesAfterTwoOverH(float height)
    {
        // The camera orbits the object at a constant distance: the view direction turns by the angle, nothing else changes.
        (Harness harness, float distance) = Captured(height);
        float limit = 2f / height;

        Vector3 At(float angle) =>
            Vector3.Transform(new(0, 0, -distance), Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle));

        CapturesAfter(harness: harness, instance: Ball(entity: 1, position: At(0.5f * limit))).Should().Be(0);
        CapturesAfter(harness: harness, instance: Ball(entity: 1, position: At(0.95f * limit))).Should().Be(0);
        CapturesAfter(harness: harness, instance: Ball(entity: 1, position: At(1.05f * limit))).Should().Be(1);
        // Measured from the new capture now.
        CapturesAfter(harness: harness, instance: Ball(entity: 1, position: At(1.95f * limit))).Should().Be(0);
        CapturesAfter(harness: harness, instance: Ball(entity: 1, position: At(2.1f * limit))).Should().Be(1);
    }

    [Fact]
    public void TheObjectsOwnRotationCountsButARollAboutTheViewAxisDoesNot()
    {
        // The sun is behind the camera, on the view axis, so a roll about that axis leaves it unchanged in object space too.
        // No way is up, so a roll leaves the ambient light unchanged as well: with an up, the sky would light another side.
        float height = 80f;
        (Harness harness, float distance) = Captured(height, sun: Vector3.UnitZ, hemisphere: HemisphereUp.Even);
        Vector3 position = new(0, 0, -distance);
        float limit = 2f / height;
        static Quaternion Turn(float angle) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle);
        CapturesAfter(
                harness: harness,
                instance: Ball(
                    entity: 1,
                    position: position,
                    rotation: Turn(0.9f * limit),
                    hemisphere: HemisphereUp.Even
                ),
                sun: Vector3.UnitZ
            )
            .Should()
            .Be(0);
        CapturesAfter(
                harness: harness,
                instance: Ball(
                    entity: 1,
                    position: position,
                    rotation: Turn(1.1f * limit),
                    hemisphere: HemisphereUp.Even
                ),
                sun: Vector3.UnitZ
            )
            .Should()
            .Be(1);

        // A large roll about the view axis: no recapture, and the billboard turns with the object.
        Quaternion roll = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1.2f) * Turn(1.1f * limit);
        CapturesAfter(
                harness: harness,
                instance: Ball(entity: 1, position: position, rotation: roll, hemisphere: HemisphereUp.Even),
                sun: Vector3.UnitZ
            )
            .Should()
            .Be(0);
        ImpostorDraw draw = harness.Manager.Draws[0];
        float angle = MathF.Atan2(draw.Right.Y, draw.Right.X);
        angle.Should().BeApproximately(1.2f, 0.02f);
    }

    [Fact]
    public void TurningTheCameraInPlaceDoesNotRecapture()
    {
        (Harness harness, float distance) = Captured(120f);
        var turned = Quaternion.CreateFromYawPitchRoll(0.2f, 0.15f, 0.3f);
        CapturesAfter(harness: harness, instance: Ball(entity: 1, position: new(0, 0, -distance)), camera: turned)
            .Should()
            .Be(0);
    }

    [Fact]
    public void AStarThatTurnsAgainstAnObjectRecapturesItByTheTwoOverHRule()
    {
        float height = 100f;
        (Harness harness, float distance) = Captured(height);
        var position = new Vector3(0, 0, -distance);

        static Vector3 Sun(float angle) =>
            Vector3.Transform(
                SunDirection,
                Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(SunDirection, Vector3.UnitX)), angle)
            );

        float limit = 2f / height;
        CapturesAfter(harness: harness, instance: Ball(entity: 1, position: position), sun: Sun(0.9f * limit))
            .Should()
            .Be(0);
        CapturesAfter(harness: harness, instance: Ball(entity: 1, position: position), sun: Sun(1.1f * limit))
            .Should()
            .Be(1);
    }

    [Fact]
    public void ChangingTheDistanceRecapturesWhenThePerspectiveChangesByAboutAPixel()
    {
        // The parallax term: |Δ(r / d)| · h > 2.
        float height = 150f;
        (Harness harness, float distance) = Captured(height);
        float parallax = 1f / distance;

        // Distances whose r / d differ from the capture's by 0.9 and 1.1 times 2 / h (h barely changes over this step).
        float Closer(float factor) => 1f / (parallax + factor * 2f / height);
        CapturesAfter(harness: harness, instance: Ball(entity: 1, position: new(0, 0, -Closer(0.9f)))).Should().Be(0);
        CapturesAfter(harness: harness, instance: Ball(entity: 1, position: new(0, 0, -Closer(1.1f)))).Should().Be(1);
    }

    [Fact]
    public void ALightingChangeRecapturesButASmallOneDoesNot()
    {
        float height = 100f;
        (Harness harness, float distance) = Captured(height);
        var position = new Vector3(0, 0, -distance);
        // The ambient total is small next to the sun (3 × white), so 0.5% of the sun is below 2 / h of the total.
        CapturesAfter(harness: harness, instance: Ball(entity: 1, position: position), intensity: 3f * 1.005f)
            .Should()
            .Be(0);
        CapturesAfter(harness: harness, instance: Ball(entity: 1, position: position), intensity: 3f * 1.5f)
            .Should()
            .Be(1);

        // An eclipse: a moon slides in front of the sun as seen from the object.
        RenderSnapshot snapshot = Snapshot(intensity: 3f * 1.5f);
        snapshot.Instances.Add(Ball(entity: 1, position: position));
        snapshot.Instances.Add(Moon(position + SunDirection * 50_000f, 1_000f));
        harness.Run(snapshot);
        harness.Manager.Captures.Length.Should().Be(1, "the eclipse changes the light that reaches the object");

        // A star that stops shining (a zero or negative power) is a lighting change too: the capture bakes no starlight.
        RenderSnapshot clear = Snapshot(intensity: 3f * 1.5f);
        clear.Instances.Add(Ball(entity: 1, position: position));
        harness.Run(clear);
        harness.Manager.Captures.Length.Should().Be(1, "the eclipse is over");
        Gpu.Star(snapshot: clear, irradiance: -1f);
        harness.Run(clear);
        harness.Manager.Captures.Length.Should().Be(1, "the star went out");
        harness.Run(clear);
        harness.Manager.Captures.Length.Should().Be(0, "a star that does not shine stays out");
    }

    [Fact]
    public void AnImpostorLitAtTheIrradianceCapRecapturesWhenItsLightMovesToItsOtherSide()
    {
        // A lamp of 10³³ W/sr 2 m from the ball sends 2.5 × 10³² W/m², which the cap holds at 2^64 in each channel: a
        // length of single floats would square past the float range there.
        (Harness harness, float distance) = Captured(100f);
        var position = new Vector3(0, 0, -distance);
        RenderSnapshot Lit(Vector3 side)
        {
            RenderSnapshot snapshot = Snapshot();
            snapshot.Instances.Add(Ball(entity: 1, position: position));
            snapshot.Lights.Add(
                Gpu.Lamp(
                    position: position + side,
                    color: Vector3.One,
                    intensity: 1e33f,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            return snapshot;
        }

        harness.Run(Lit(new(2, 0, 0)));
        harness.Manager.Captures.Length.Should().Be(1, "the lamp changes the light that reaches the object");
        harness.Run(Lit(new(-2, 0, 0)));

        harness.Manager.Captures.Length.Should().Be(1, "the lamp now lights the other side of the object");
    }

    [Fact]
    public void AnImpostorLitAtTheIrradianceCapSettles()
    {
        (Harness harness, float distance) = Captured(100f);
        var position = new Vector3(0, 0, -distance);
        RenderSnapshot snapshot = Snapshot();
        snapshot.Instances.Add(Ball(entity: 1, position: position));
        snapshot.Lights.Add(
            Gpu.Lamp(
                position: position + new Vector3(2, 0, 0),
                color: Vector3.One,
                intensity: 1e33f,
                chainDepth: TestChains.CamerasFrame
            )
        );
        harness.Run(snapshot);

        harness.Run(snapshot);

        harness.Manager.Captures.Length.Should().Be(0, "nothing changed since the capture");
    }

    [Fact]
    public void AnImpostorUnderManyLampsAtTheIrradianceCapKeepsItsCaptureWhenOneGoesOut()
    {
        // 200 lamps at the cap: one that goes out changes the light by 1/200 of it, and its direction weight as much, so
        // the change of 2/200 stays below 2 / h. Each of the two changes, 2^64 √3 W/m², squares past the float range.
        const int lamps = 200;
        (Harness harness, float distance) = Captured(100f);
        var position = new Vector3(0, 0, -distance);
        RenderSnapshot Lit(int count)
        {
            RenderSnapshot snapshot = Snapshot(intensity: 0);
            snapshot.Instances.Add(Ball(entity: 1, position: position));
            for (int i = 0; i < count; i++)
                snapshot.Lights.Add(
                    Gpu.Lamp(
                        position: position + new Vector3(2, 0, 0),
                        color: Vector3.One,
                        intensity: 1e33f,
                        chainDepth: TestChains.CamerasFrame
                    )
                );
            return snapshot;
        }

        harness.Run(Lit(lamps));
        harness.Manager.Captures.Length.Should().Be(1, "the lamps change the light that reaches the object");
        harness.Run(Lit(lamps - 1));

        harness.Manager.Captures.Length.Should().Be(0, "one lamp of 200 changes the light by less than 2 / h");
    }

    [Fact]
    public void TheHemispheresUpIsBakedSoTurningItAgainstTheObjectRecapturesButASmallTurnDoesNot()
    {
        // The ball was captured with up along +Y. The sky and the ground differ by 0.14, against about 5.3 of light in all.
        (Harness harness, float distance) = Captured(100f);
        var position = new Vector3(0, 0, -distance);

        RenderInstance Tilted(float angle)
        {
            RenderInstance ball = Ball(entity: 1, position: position);
            ball.Hemisphere = HemisphereUp.Along(
                Vector3.Transform(Vector3.UnitY, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angle))
            );
            return ball;
        }

        CapturesAfter(harness: harness, instance: Tilted(0.05f)).Should().Be(0);
        CapturesAfter(harness: harness, instance: Tilted(MathF.PI / 2)).Should().Be(1);
    }

    [Fact]
    public void WithAnUpARollAboutTheViewAxisTurnsTheSkyLitSideSoItRecaptures()
    {
        // As in the test above, but up is +Y: the roll turns the up in object space by 1.2 rad. The sky and the ground
        // differ by 0.134 against 5.24 of light in all, so the change is 0.134 · 2 sin(0.6) / 5.24, times 80 px: about 2.3.
        (Harness harness, float distance) = Captured(80f, sun: Vector3.UnitZ);
        var roll = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1.2f);

        CapturesAfter(
                harness: harness,
                instance: Ball(entity: 1, position: new(0, 0, -distance), rotation: roll),
                sun: Vector3.UnitZ
            )
            .Should()
            .Be(1);
    }

    [Fact]
    public void AnUpAwayFromAFarCenterIsBakedAsTheDirectionAwayFromItSoSwingingTheCenterAroundTheObjectRecaptures()
    {
        // The center is 100 m below the ball, so up is +Y at the ball. The center swings to 100 m to the left of the ball,
        // so up is +X: a quarter turn, as in the test of a tilted direction above.
        (Harness harness, float distance) = Captured(100f, hemisphere: HemisphereUp.AwayFrom(new(0, -100, 0)));
        var position = new Vector3(0, 0, -distance);

        CapturesAfter(
                harness: harness,
                instance: Ball(entity: 1, position: position, hemisphere: HemisphereUp.AwayFrom(new(0, -99, 0)))
            )
            .Should()
            .Be(0, "a center that stays below leaves up where it was");
        CapturesAfter(
                harness: harness,
                instance: Ball(entity: 1, position: position, hemisphere: HemisphereUp.Along(Vector3.UnitY))
            )
            .Should()
            .Be(0, "up away from a center below is up along +Y");
        CapturesAfter(
                harness: harness,
                instance: Ball(entity: 1, position: position, hemisphere: HemisphereUp.AwayFrom(new(-100, 0, 0)))
            )
            .Should()
            .Be(1);
    }

    [Fact]
    public void ACenterInsideTheObjectGivesEverySideItsOwnUpSoMovingItDoesNotRecapture()
    {
        // A planet's own center is inside it: there is no one up to bake, so the light of the capture has none. The
        // center moves from below the middle to the right of it, still inside the ball of radius 1 m.
        (Harness harness, float distance) = Captured(100f, hemisphere: HemisphereUp.AwayFrom(new(0, -0.5f, 0)));
        var position = new Vector3(0, 0, -distance);

        CapturesAfter(
                harness: harness,
                instance: Ball(entity: 1, position: position, hemisphere: HemisphereUp.AwayFrom(new(0.5f, 0, 0)))
            )
            .Should()
            .Be(0);
    }

    [Fact]
    public void WhenTheSkyAndTheGroundHaveOneColorTheUpDoesNotMatter()
    {
        var harness = new Harness();
        var position = new Vector3(0, 0, -DistanceFor(100f));

        RenderSnapshot Scene(Vector3 up)
        {
            RenderSnapshot snapshot = Snapshot();
            snapshot.Ambient = new()
            {
                SkyColor = new(0.1f),
                GroundColor = new(0.1f),
                Intensity = 1,
            };
            snapshot.Instances.Add(Ball(entity: 1, position: position, hemisphere: HemisphereUp.Along(up)));
            return snapshot;
        }

        harness.Run(Scene(Vector3.UnitY));
        harness.Manager.Captures.Length.Should().Be(1);

        harness.Run(Scene(Vector3.UnitX));

        harness.Manager.Captures.Length.Should().Be(0, "every side gets the same ambient light whichever way is up");
    }

    // The ambient part of the signature. The map's light counts as the irradiance that it sends to a surface, π / 24 times
    // the summed lengths of the 24 texels, so a texel of (L, L, L) adds √3 · L · π / 24 ≈ 0.23 · L. The sun,
    // 3 × (1, 0.96, 0.9), sends about 4.8 of light to the ball, so at 100 px a capture goes stale when the light changes by
    // 2 / 100 of a total of about 5 to 6.

    /// <summary>
    /// A reading of a map whose irradiance holds <paramref name="light"/> in every channel of the first texel of its last
    /// level and <paramref name="other"/> in the fifth, the first of the second face.
    /// </summary>
    private static EnvironmentDraw MapReading(float light, Vector3 other = default) =>
        new WithMap(Faces: new[] { FaceMask.None }, Irradiance: new IrradianceReading?[] { Reading(light, other) });

    /// <summary>A reading as <see cref="MapReading"/> describes it.</summary>
    private static IrradianceReading Reading(float light, Vector3 other = default)
    {
        var texels = new Vector3[Irradiance.Texels];
        texels[0] = new(light);
        texels[4] = other;
        return new(Frame: 0, Irradiance: new(texels));
    }

    /// <summary>A reading of a uniform map of <paramref name="radiance"/> in every channel: D is the radiance at every texel.</summary>
    private static EnvironmentDraw UniformMapReading(float radiance)
    {
        var texels = new Vector3[Irradiance.Texels];
        Array.Fill(texels, new Vector3(radiance));
        return new WithMap(
            Faces: new[] { FaceMask.None },
            Irradiance: new IrradianceReading?[] { new(Frame: 0, Irradiance: new(texels)) }
        );
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public void AnImpostorsSignatureReadsTheIrradianceOfItsOwnMap(int chainDepth)
    {
        // Two maps: a ball in the root, one frame above the camera's, takes map 0, and a ball in the camera's frame map 1.
        var harness = new Harness();
        var position = new Vector3(0, 0, -DistanceFor(100f));

        int CapturesUnder(float ownMap, float otherMap)
        {
            RenderSnapshot snapshot = Snapshot();
            TestChains.Of(snapshot, (1, Quaternion.Identity), (0, Quaternion.Identity));
            snapshot.Instances.Add(
                Gpu.Instance(
                    mesh: new(Sphere),
                    material: BallMaterial,
                    position: position,
                    scale: Vector3.One,
                    entity: 1,
                    chainDepth: (ushort)chainDepth
                )
            );
            IrradianceReading?[] readings =
                chainDepth == 1 ? [Reading(ownMap), Reading(otherMap)] : [Reading(otherMap), Reading(ownMap)];
            harness.Run(snapshot, new WithMap(Faces: new[] { FaceMask.None, FaceMask.None }, Irradiance: readings));
            return harness.Manager.Captures.Length;
        }

        CapturesUnder(ownMap: 2f, otherMap: 2f).Should().Be(1, "the first sight of an impostor is captured");
        CapturesUnder(ownMap: 2f, otherMap: 6f).Should().Be(0, "the light of another map does not reach it");
        CapturesUnder(ownMap: 3f, otherMap: 6f).Should().Be(1, "its own map's light changed by 0.23 of 5.5");
    }

    [Fact]
    public void AChangeOfTheMapsIrradianceMakesACaptureStale()
    {
        var harness = new Harness();
        var position = new Vector3(0, 0, -DistanceFor(100f));

        int CapturesUnder(EnvironmentDraw map)
        {
            RenderSnapshot snapshot = Snapshot();
            snapshot.Instances.Add(Ball(entity: 1, position: position));
            harness.Run(snapshot, map);
            return harness.Manager.Captures.Length;
        }

        CapturesUnder(MapReading(2f)).Should().Be(1, "the first sight of an impostor is captured");
        CapturesUnder(MapReading(2.05f)).Should().Be(0, "0.01 of 5.3 is below 2 / h");
        CapturesUnder(MapReading(3f)).Should().Be(1, "0.23 of 5.5 is above 2 / h");
        CapturesUnder(MapReading(3f, other: new(2f, 0, 0)))
            .Should()
            .Be(1, "every texel counts, and 0.26 of 5.7 is above 2 / h");
    }

    [Fact]
    public void AMapLightThatMovesToAnotherSideOfTheObjectMakesACaptureStale()
    {
        var harness = new Harness();
        var position = new Vector3(0, 0, -DistanceFor(100f));

        int CapturesUnder(EnvironmentDraw map)
        {
            RenderSnapshot snapshot = Snapshot();
            snapshot.Instances.Add(Ball(entity: 1, position: position));
            harness.Run(snapshot, map);
            return harness.Manager.Captures.Length;
        }

        CapturesUnder(MapReading(3f)).Should().Be(1, "the first sight of an impostor is captured");
        CapturesUnder(MapReading(0f, other: new(3f)))
            .Should()
            .Be(
                1,
                "the total stays, but the texel that the light left and the one that it reached change by 0.68 each, of 5.5"
            );
    }

    [Fact]
    public void AMapLightThatChangesItsColorButNotItsBrightnessMakesACaptureStale()
    {
        var harness = new Harness();
        var position = new Vector3(0, 0, -DistanceFor(100f));

        int CapturesUnder(Vector3 texel)
        {
            RenderSnapshot snapshot = Snapshot();
            snapshot.Instances.Add(Ball(entity: 1, position: position));
            harness.Run(snapshot, MapReading(0f, other: texel));
            return harness.Manager.Captures.Length;
        }

        CapturesUnder(new(3f, 0, 0)).Should().Be(1, "the first sight of an impostor is captured");
        CapturesUnder(new(0, 3f, 0))
            .Should()
            .Be(1, "the texel's length stays 3, but its change from red to green is 3 √2 · π / 24 ≈ 0.56, of 5.2");
    }

    [Fact]
    public void TheMapsLightWeighsAgainstTheSunsAsTheIrradianceThatItSendsToTheObject()
    {
        var harness = new Harness();
        var position = new Vector3(0, 0, -DistanceFor(100f));
        // A uniform map of radiance 1 sends π · |(1, 1, 1)| ≈ 5.4 of light to every side of the ball, beside the sun's 4.8.
        EnvironmentDraw map = UniformMapReading(1f);

        int CapturesUnder(float sun)
        {
            RenderSnapshot snapshot = Snapshot(intensity: sun);
            snapshot.Instances.Add(Ball(entity: 1, position: position));
            harness.Run(snapshot, map);
            return harness.Manager.Captures.Length;
        }

        CapturesUnder(3f).Should().Be(1, "the first sight of an impostor is captured");
        CapturesUnder(3f * 1.005f)
            .Should()
            .Be(0, "0.5 % more sun changes its light and its weighted direction by 0.05 of 10.2, below 2 / h");
        CapturesUnder(3f * 1.05f)
            .Should()
            .Be(1, "5 % more sun changes them by 0.48 of 10.5, above 2 / h, with the map's light weighed as 5.4");
    }

    [Fact]
    public void ALampsChangeWeighsAgainstTheLampsLightAndTheMapsTogether()
    {
        var harness = new Harness();
        var position = new Vector3(0, 0, -DistanceFor(100f));
        // A uniform map of radiance 1 weighs π · |(1, 1, 1)| ≈ 5.4. The lamp, 2.7 m from the ball, sends it √3 · 21 / 7.25
        // ≈ 5.0, so the total is about 10.4. A change of the lamp changes its light and its weighted direction alike.
        EnvironmentDraw map = UniformMapReading(1f);

        int CapturesUnder(float lamp)
        {
            RenderSnapshot snapshot = Snapshot(intensity: 0);
            snapshot.Instances.Add(Ball(entity: 1, position: position));
            snapshot.Lights.Add(
                Gpu.Lamp(
                    position: position + new Vector3(2.5f, 1f, 0),
                    color: Vector3.One,
                    intensity: lamp,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            harness.Run(snapshot, map);
            return harness.Manager.Captures.Length;
        }

        CapturesUnder(21f).Should().Be(1, "the first sight of an impostor is captured");
        CapturesUnder(21f * 1.015f)
            .Should()
            .Be(
                0,
                "1.5 % more lamp changes the signature by 0.15 of 10.4, below 2 / h, though by 3 % of the lamp's own 5.0"
            );
        CapturesUnder(21f * 1.035f)
            .Should()
            .Be(
                1,
                "3.5 % more lamp changes it by 0.35 of 10.6, above 2 / h, with the map's light weighed as 5.4, not 41.6"
            );
    }

    [Fact]
    public void TheFirstReadingOfTheMapRecapturesWhatWasCapturedBeforeIt()
    {
        var harness = new Harness();
        var position = new Vector3(0, 0, -DistanceFor(100f));

        int CapturesUnder(EnvironmentDraw map)
        {
            RenderSnapshot snapshot = Snapshot();
            snapshot.Instances.Add(Ball(entity: 1, position: position));
            harness.Run(snapshot, map);
            return harness.Manager.Captures.Length;
        }

        var unread = new WithMap(Faces: new[] { FaceMask.All }, Irradiance: new IrradianceReading?[1]);
        CapturesUnder(unread).Should().Be(1, "the first sight of an impostor is captured");
        CapturesUnder(unread).Should().Be(0, "nothing changed");
        CapturesUnder(MapReading(1f)).Should().Be(1, "before the first reading the map's irradiance counts as zero");
    }

    [Fact]
    public void UnderTheMapTheHemisphereLeavesACaptureFresh()
    {
        var harness = new Harness();
        var position = new Vector3(0, 0, -DistanceFor(100f));

        int CapturesUnder(Vector3 sky, Vector3 up)
        {
            RenderSnapshot snapshot = Snapshot();
            snapshot.Ambient = new()
            {
                SkyColor = sky,
                GroundColor = new(0.05f),
                Intensity = 1,
            };
            snapshot.Instances.Add(Ball(entity: 1, position: position, hemisphere: HemisphereUp.Along(up)));
            harness.Run(snapshot, MapReading(2f));
            return harness.Manager.Captures.Length;
        }

        CapturesUnder(sky: new(0.1f), up: Vector3.UnitY).Should().Be(1, "the first sight of an impostor is captured");
        CapturesUnder(sky: new(3f), up: Vector3.UnitX).Should().Be(0, "the map, not the hemisphere, lights the ball");
    }

    [Fact]
    public void UnderTheHemisphereTheSignatureIsTheColorsAndTheUp()
    {
        var harness = new Harness();
        var position = new Vector3(0, 0, -DistanceFor(100f));

        int CapturesUnder(Vector3 sky, Vector3 ground, HemisphereUp up)
        {
            RenderSnapshot snapshot = Snapshot();
            snapshot.Ambient = new()
            {
                SkyColor = sky,
                GroundColor = ground,
                Intensity = 1,
            };
            snapshot.Instances.Add(Ball(entity: 1, position: position, hemisphere: up));
            harness.Run(snapshot, new WithoutMap());
            return harness.Manager.Captures.Length;
        }

        // A center inside the ball gives it no one up, so the first steps change the colors alone.
        var noUp = HemisphereUp.AwayFrom(new(0, -0.5f, 0));
        Vector3 sky = new(0.09f, 0.11f, 0.15f),
            ground = new(0.05f, 0.045f, 0.04f);
        CapturesUnder(sky: sky, ground: ground, up: noUp).Should().Be(1, "the first sight of an impostor is captured");
        CapturesUnder(sky: sky * 3, ground: ground, up: noUp).Should().Be(1, "the sky changed by 0.41 of 5.5");
        CapturesUnder(sky: sky * 3, ground: ground * 5, up: noUp).Should().Be(1, "the ground changed by 0.31 of 5.8");
        CapturesUnder(sky: sky * 3, ground: ground * 5, up: HemisphereUp.Along(Vector3.UnitY))
            .Should()
            .Be(1, "an up of 0.27, the difference of the two colors, appeared: 0.27 of 5.8");
        CapturesUnder(sky: sky * 3, ground: ground * 5, up: HemisphereUp.Along(Vector3.UnitX))
            .Should()
            .Be(1, "a quarter turn of the up moves the sky-lit side by 0.38 of 5.8");
        CapturesUnder(sky: sky * 3, ground: ground * 5, up: HemisphereUp.Along(Vector3.UnitX))
            .Should()
            .Be(0, "nothing changed");
    }

    [Fact]
    public void ARectangleLightThatTurnsItsBackOnTheObjectRecapturesIt()
    {
        var harness = new Harness();
        var position = new Vector3(0, 0, -DistanceFor(100f));
        // A panel 1 m square 3 m to the +X side of the object. A quarter turn about Y takes its front, local +Z, to −X,
        // toward the object, or the other way to +X, away from it.
        RenderSnapshot Scene(float turn)
        {
            RenderSnapshot snapshot = Snapshot();
            snapshot.Instances.Add(Ball(entity: 1, position: position));
            Vector3 place = position + new Vector3(3, 0, 0);
            var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn);
            snapshot.Lights.Add(
                new RectRenderLight(
                    EntityIndex: Gpu.LampEntity,
                    EntityGeneration: 0,
                    Position: place,
                    PreviousPosition: place,
                    Rotation: rotation,
                    PreviousRotation: rotation,
                    Color: Vector3.One,
                    Power: 50,
                    Width: 1,
                    Height: 1,
                    CastsShadow: false,
                    ChainDepth: TestChains.CamerasFrame
                )
            );
            return snapshot;
        }

        harness.Run(Scene(turn: -MathF.PI / 2));
        harness.Manager.Captures.Length.Should().Be(1, "the panel faces the object and lights it");
        harness.Run(Scene(turn: MathF.PI / 2));

        harness.Manager.Captures.Length.Should().Be(1, "the panel's back sends no light, so the object went dark");
    }

    [Fact]
    public void PointAndSpotLightsAreBakedSoChangingThemRecaptures()
    {
        float height = 100f;
        var harness = new Harness();
        float distance = DistanceFor(height);
        var position = new Vector3(0, 0, -distance);

        RenderSnapshot Scene(Vector3 lightOffset, float intensity = 5f, bool spot = false, float spotTurn = 0f)
        {
            RenderSnapshot snapshot = Snapshot();
            snapshot.Instances.Add(Ball(entity: 1, position: position));
            Vector3 lightPosition = position + lightOffset;
            Vector3 color = new(1f, 0.8f, 0.6f);
            // A point light has no direction. Only the spot light is turned.
            var direction = Vector3.Transform(
                Vector3.Normalize(position - lightPosition),
                Quaternion.CreateFromAxisAngle(Vector3.UnitZ, spotTurn)
            );
            snapshot.Lights.Add(
                spot
                    ? Gpu.Spot(
                        position: lightPosition,
                        direction: direction,
                        color: color,
                        intensity: intensity,
                        innerConeAngle: 0.3f,
                        outerConeAngle: 0.5f,
                        chainDepth: TestChains.CamerasFrame
                    )
                    : Gpu.Lamp(
                        position: lightPosition,
                        color: color,
                        intensity: intensity,
                        chainDepth: TestChains.CamerasFrame
                    )
            );
            return snapshot;
        }

        int Captures(RenderSnapshot snapshot)
        {
            harness.Run(snapshot);
            return harness.Manager.Captures.Length;
        }

        Captures(Scene(lightOffset: new(2.5f, 1f, 0))).Should().Be(1);
        Captures(Scene(lightOffset: new(2.5f, 1f, 0))).Should().Be(0);
        // The light goes around the object at the same distance: same irradiance, other direction.
        Captures(Scene(lightOffset: new(-2.5f, 1f, 0))).Should().Be(1);
        // It brightens.
        Captures(Scene(lightOffset: new(-2.5f, 1f, 0), intensity: 8f)).Should().Be(1);
        // It moves away: the object gets less of its light.
        Captures(Scene(lightOffset: new(-9f, 1f, 0), intensity: 8f)).Should().Be(1);
        // A spot light aimed at the object, then turned away from it.
        Captures(Scene(lightOffset: new(0, 3f, 0), spot: true)).Should().Be(1);
        Captures(Scene(lightOffset: new(0, 3f, 0), spot: true)).Should().Be(0);
        Captures(Scene(lightOffset: new(0, 3f, 0), spot: true, spotTurn: 0.8f)).Should().Be(1);
    }

    /// <summary>
    /// A Mars-sized air whose tint keeps half the sun's green and a quarter of its blue, with its surface
    /// <paramref name="height"/> m below the eye and the test star as its sun.
    /// </summary>
    private static RenderAtmosphere TintedAir(float height)
    {
        const float radius = 3_389_500;
        var center = new Vector3(0, -(radius + height), 0);
        var air = new PlanetMedium(
            Radius: radius,
            SurfaceDensity: 0.02f,
            ScaleHeight: 11_100,
            Drag: 2,
            SunTint: new(1, 0.5f, 0.25f)
        );
        return new(Center: center, PreviousCenter: center, Medium: air, Sun: 0);
    }

    private static int CapturesIn(Harness harness, Vector3 position, RenderAtmosphere? air)
    {
        RenderSnapshot snapshot = Snapshot();
        snapshot.Atmosphere = air;
        snapshot.Instances.Add(Ball(entity: 1, position: position));
        harness.Run(snapshot);
        return harness.Manager.Captures.Length;
    }

    [Fact]
    public void TheSunsTintIsBakedSoACameraThatEntersATintedAirRecaptures()
    {
        (Harness harness, float distance) = Captured(100f);
        var position = new Vector3(0, 0, -distance);

        CapturesIn(harness, position, TintedAir(height: 0))
            .Should()
            .Be(1, "at the surface the air takes half the sun's green and three quarters of its blue");
        CapturesIn(harness, position, TintedAir(height: 0)).Should().Be(0, "nothing changed");
    }

    [Fact]
    public void ATintedAirFarBelowTheObjectChangesNoSignature()
    {
        (Harness harness, float distance) = Captured(100f);

        CapturesIn(harness, new(0, 0, -distance), TintedAir(height: 500_000))
            .Should()
            .Be(0, "45 scale heights up, the air is gone, so the sun's light keeps its color");
    }

    [Fact]
    public void OnlyTheSunTakesTheTintSoAnAirWithoutASunChangesNoLampLitSignature()
    {
        float distance = DistanceFor(100f);
        var position = new Vector3(0, 0, -distance);
        var harness = new Harness();

        int Captures(RenderAtmosphere? air)
        {
            RenderSnapshot snapshot = Snapshot(intensity: 0);
            snapshot.Atmosphere = air;
            snapshot.Instances.Add(Ball(entity: 1, position: position));
            snapshot.Lights.Add(
                Gpu.Lamp(
                    position: position + new Vector3(2.5f, 1, 0),
                    color: Vector3.One,
                    intensity: 5,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            harness.Run(snapshot);
            return harness.Manager.Captures.Length;
        }

        Captures(null).Should().Be(1, "the first sight of an impostor is captured");
        Captures(TintedAir(height: 0) with { Sun = null }).Should().Be(0, "the air has no sun to tint");
    }

    [Fact]
    public void ALampBesideTheAirsSunTakesNoTint()
    {
        float distance = DistanceFor(100f);
        var position = new Vector3(0, 0, -distance);
        var harness = new Harness();

        // The star (light 0) gives no light. The lamp beside the ball is light 1. Light 2, the air's sun here, is a
        // faint lamp in front of the eye: it is in the list, but its reach, about 1.6 m, ends far short of the ball.
        int Captures(RenderAtmosphere? air)
        {
            RenderSnapshot snapshot = Snapshot(intensity: 0);
            snapshot.Atmosphere = air;
            snapshot.Instances.Add(Ball(entity: 1, position: position));
            snapshot.Lights.Add(
                Gpu.Lamp(
                    position: position + new Vector3(2.5f, 1, 0),
                    color: Vector3.One,
                    intensity: 5,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            snapshot.Lights.Add(
                Gpu.Lamp(
                    position: new(0, 0, -3),
                    color: Vector3.One,
                    intensity: 1e-6f,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            harness.Run(snapshot);
            return harness.Manager.Captures.Length;
        }

        Captures(null).Should().Be(1, "the first sight of an impostor is captured");
        Captures(TintedAir(height: 0) with { Sun = 2 })
            .Should()
            .Be(0, "only the sun's light takes the tint, and the sun's light does not reach the ball");
    }

    [Fact]
    public void ALampThatBrightensRecapturesTheObjectsItReaches()
    {
        var harness = new Harness();
        var near = new Vector3(0, 0, -DistanceFor(100f));
        // At the default exposure's highest 10 stops the cutoff irradiance is π · 2^−13 / 2^10 ≈ 3.7e-7 W/m², so a lamp of
        // 8 W/sr reaches √(8 / 3.7e-7) ≈ 4.6 km. The far ball, 100 m in radius and about 6.2 km away, is beyond it.
        var far = new Vector3(0, 0, -DistanceFor(20f, 100f));

        // The lamp is the only light, so all the light of the near ball changes with it, and the far ball has none to change.
        int[] CapturedEntities(float intensity)
        {
            RenderSnapshot snapshot = Snapshot(intensity: 0);
            snapshot.Ambient.Intensity = 0;
            snapshot.Instances.Add(Ball(entity: 1, position: near));
            snapshot.Instances.Add(Ball(entity: 2, position: far, scale: new Vector3(100f)));
            snapshot.Lights.Add(
                Gpu.Lamp(
                    position: near + new Vector3(2.5f, 1f, 0),
                    color: Vector3.One,
                    intensity: intensity,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            harness.Run(snapshot);
            return
            [
                .. harness
                    .Manager.Captures.ToArray()
                    .Select(capture => (int)harness.Manager.TileOwner(capture.Tile)!.Value.Entity.Index)
                    .Order(),
            ];
        }

        CapturedEntities(5f).Should().Equal([1, 2], "the first sight of each impostor is captured");
        CapturedEntities(5f).Should().BeEmpty("nothing changed");
        CapturedEntities(8f).Should().Equal([1], "only the near ball is within the lamp's reach");
    }

    [Fact]
    public void AnImpostorAtTheEdgeOfTheScreenKeepsItsCaptureWhenALampThatOnlyAFaceOfTheMapKeepsLeavesTheList()
    {
        var harness = new Harness();
        // The right side plane passes through the eye: its outward normal, and its direction in the plane y = 0. The
        // ball's center lies on it, so its inner half shows.
        float tanHalfX = MathF.Tan(Gpu.Fov / 2) * Width / Height;
        var outward = Vector3.Normalize(new(1, 0, tanHalfX));
        var along = Vector3.Normalize(new(tanHalfX, 0, -1));
        Vector3 center = DistanceFor(100f) * along;
        // A lamp 2 cm off the ball's surface, 30° from the outward normal toward the eye, with a reach of 0.5 m: its reach
        // sphere lies 0.38 m outside the plane, so only a face of the map keeps it, and it reaches the ball's off-screen half.
        Vector3 toward = MathF.Cos(MathF.PI / 6) * outward - MathF.Sin(MathF.PI / 6) * along;
        const float reach = 0.5f;
        double cutoff = LightUnits.CutoffIrradiance(Batchers.HighestStops);

        int CapturesUnder(FaceMask faces)
        {
            // The lamp is the only light, so all the light of the ball comes from it.
            RenderSnapshot snapshot = Snapshot(intensity: 0);
            snapshot.Instances.Add(Ball(entity: 1, position: center));
            snapshot.Lights.Add(
                Gpu.Lamp(
                    position: center + 1.02f * toward,
                    color: Vector3.One,
                    intensity: (float)(reach * reach * cutoff),
                    chainDepth: TestChains.CamerasFrame
                )
            );
            harness.Run(
                snapshot,
                new WithMap(Faces: new[] { faces }, Irradiance: new IrradianceReading?[] { Reading(0f) })
            );
            return harness.Manager.Captures.Length;
        }

        CapturesUnder(FaceMask.All).Should().Be(1, "the first sight of an impostor is captured");
        harness
            .Scene.LightSpan.ToArray()
            .Select(light => light.InMainView)
            .Should()
            .Equal([false], "the faces keep the lamp, and the main view does not");
        CapturesUnder(FaceMask.None).Should().Be(0, "the ball takes only the lights that the main view keeps");
        harness.Scene.LightCount.Should().Be(0, "no drawn face keeps the lamp");
    }

    [Fact]
    public void ANonUniformScaleChangeRecapturesButAUniformOneOnlyResizesTheBillboard()
    {
        float height = 100f;
        (Harness harness, float distance) = Captured(height);
        var position = new Vector3(0, 0, -distance);
        float extent = harness.Manager.Draws[0].Right.Length();
        // Uniform: the bounding radius grows with it, so r / d changes; keep r / d by moving away by the same factor.
        CapturesAfter(harness: harness, instance: Ball(entity: 1, position: position * 1.5f, scale: new Vector3(1.5f)))
            .Should()
            .Be(0);
        harness.Manager.Draws[0].Right.Length().Should().BeApproximately(1.5f * extent, 0.001f);
        CapturesAfter(
                harness: harness,
                instance: Ball(entity: 1, position: position * 1.5f, scale: new Vector3(1.5f, 1.5f, 1.8f))
            )
            .Should()
            .Be(1);
    }

    [Fact]
    public void TheBudgetIsFourCapturesPerFrameInOrderOfPriority()
    {
        var harness = new Harness(tiles: 64);
        // 50 spheres between 40 and 189 px. All want to be impostors; the largest have the highest priority (π · h).
        RenderSnapshot snapshot = Snapshot();
        for (uint i = 0; i < 50; i++)
        {
            float h = 40f + 3f * i;
            float angle = (i % 10 - 4.5f) * 0.08f;
            float distance = DistanceFor(h);
            snapshot.Instances.Add(
                Ball(
                    entity: i,
                    position: Vector3.Transform(
                        new(0, 0, -distance),
                        Quaternion.CreateFromYawPitchRoll(angle, ((int)(i / 10) - 2) * 0.06f, 0)
                    )
                )
            );
        }

        int frames = 0,
            captured = 0;
        while (captured < 50)
        {
            PreparedScene scene = harness.Run(snapshot);
            frames++;
            int captures = harness.Manager.Captures.Length;
            captures.Should().Be(Math.Min(4, 50 - captured));
            // The captures of the earlier frames draw; this frame's draw from the next.
            int drawn = captured;
            captured += captures;
            harness.Manager.Draws.Length.Should().Be(drawn);
            harness.Manager.Waiting.Should().Be(50 - drawn);
            // Waiting objects still draw as geometry.
            scene.VisibleCount.Should().Be(50 - drawn);
            harness.Manager.TilesInUse.Should().Be(captured);
        }

        frames.Should().Be(13);
        // The tallest were captured first.
        for (uint i = 0; i < 50; i++)
            harness
                .Status(49 - i)
                .CapturedFrame.Should()
                .Be(1 + i / 4, "entity {0} is the {1}th tallest", 49 - i, i + 1);
        // Steady: nothing changes, nothing is captured.
        harness.Run(snapshot);
        harness.Manager.Captures.Length.Should().Be(0);
    }

    [Fact]
    public void RecapturesWithLargerErrorGoFirst()
    {
        var harness = new Harness();
        float[] heights = [100f, 110f, 120f, 130f, 140f, 150f];

        RenderSnapshot Scene(float turn)
        {
            RenderSnapshot snapshot = Snapshot();
            for (int i = 0; i < heights.Length; i++)
            {
                var position = new Vector3((i - 2.5f) * 2f, 0, -DistanceFor(heights[i]));
                // Object i turns i + 1 times as far: its error × h grows with i.
                snapshot.Instances.Add(
                    Ball(
                        entity: (uint)i,
                        position: position,
                        rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn * (i + 1))
                    )
                );
            }

            return snapshot;
        }

        harness.Run(Scene(0));
        harness.Run(Scene(0));
        harness.Run(Scene(0));
        harness.Manager.Draws.Length.Should().Be(6);
        harness.Run(Scene(0.05f));
        harness.Manager.Captures.Length.Should().Be(4);

        uint[] CapturedEntities() =>
            [.. harness.Manager.Captures.ToArray().Select(c => harness.Manager.TileOwner(c.Tile)!.Value.Entity.Index)];

        CapturedEntities().Should().Equal(5u, 4u, 3u, 2u);
        harness.Run(Scene(0.05f));
        CapturedEntities().Should().Equal(1u, 0u);
    }

    [Fact]
    public void AStaleCaptureIsDrawnOnlyByAnImpostorThatWasDrawnLastFrame()
    {
        var harness = new Harness();
        float far = DistanceFor(150f),
            close = DistanceFor(400f);

        Vector3 At(float distance, float angle) =>
            Vector3.Transform(new(0, 0, -distance), Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle));

        // Four tall objects keep wanting first captures with a higher priority than any recapture below.
        RenderSnapshot Scene(Vector3 position, uint crowdStart)
        {
            RenderSnapshot snapshot = Snapshot();
            snapshot.Instances.Add(Ball(entity: 1, position: position));
            for (uint i = 0; i < 4; i++)
                snapshot.Instances.Add(
                    Ball(entity: crowdStart + i, position: new((i - 1.5f) * 1.5f, 3f, -DistanceFor(190f)))
                );
            return snapshot;
        }

        RenderSnapshot first = Snapshot();
        first.Instances.Add(Ball(entity: 1, position: At(far, 0f)));
        harness.Run(first);
        harness.Status(1).Tile.Should().Be(0);
        // The object turns a little while it stays an impostor: the crowd takes the budget, so it keeps its stale
        // capture rather than flickering to geometry.
        harness.Run(Scene(At(far, 0f), 200));
        PreparedScene scene = harness.Run(Scene(At(far, 0.1f), 300));
        harness
            .Manager.Captures.ToArray()
            .Should()
            .NotContain(c => c.Tile == 0, "the crowd's first captures take the budget");
        harness
            .Manager.Draws.ToArray()
            .Should()
            .Contain(d => d.Tile == 0, "a stale capture still draws while the impostor waits");

        // It comes close (geometry), the camera goes around it, and it recedes: its old capture is far off, and it
        // was not drawn last frame, so it draws as geometry until its recapture.
        harness.Run(Scene(At(close, 0.6f), 400));
        harness.Status(1).Impostor.Should().BeFalse();
        scene = harness.Run(Scene(At(far, 0.6f), 500));
        harness.Status(1).Impostor.Should().BeTrue();
        harness.Manager.Captures.ToArray().Should().NotContain(c => c.Tile == 0);
        harness
            .Manager.Draws.ToArray()
            .Should()
            .NotContain(d => d.Tile == 0, "a stale capture is not drawn after a spell as geometry");
        scene.VisibleSpan.ToArray().Should().Contain(v => v.Entity.Index == 1, "it draws as geometry meanwhile");
        // With the budget free again it is recaptured, and the next frame draws the recapture.
        RenderSnapshot alone = Snapshot();
        alone.Instances.Add(Ball(entity: 1, position: At(far, 0.6f)));
        harness.Run(alone);
        harness.Manager.Captures[0].Tile.Should().Be(0);
        harness.Manager.Draws.Length.Should().Be(0, "the stale capture is not drawn after a spell as geometry");
        harness.Run(alone);
        harness.Manager.Draws[0].Tile.Should().Be(0);
    }

    /// <summary>
    /// A capture is drawn from the frame after it: the capture pass runs after the forward light pass, whose probe it reads
    /// (issue #375), and so after the G-buffer pass. Until then the object draws as geometry.
    /// </summary>
    [Fact]
    public void AFirstCaptureDrawsFromTheNextFrameAndTheObjectDrawsAsGeometryUntilThen()
    {
        var harness = new Harness();
        RenderSnapshot snapshot = Snapshot();
        snapshot.Instances.Add(Ball(entity: 1, position: new(0, 0, -DistanceFor(150f))));

        PreparedScene scene = harness.Run(snapshot);
        harness.Manager.Captures.Length.Should().Be(1, "the first sight of an impostor is captured");
        harness.Manager.Draws.Length.Should().Be(0, "the capture is rendered after the G-buffer pass of its frame");
        scene.VisibleSpan.ToArray().Should().ContainSingle("the object draws as geometry meanwhile");
        harness.Manager.Waiting.Should().Be(1);

        scene = harness.Run(snapshot);
        harness.Manager.Captures.Length.Should().Be(0);
        harness.Manager.Draws.ToArray().Should().ContainSingle().Which.Tile.Should().Be(harness.Status(1).Tile);
        scene.VisibleCount.Should().Be(0);
        harness.Manager.Waiting.Should().Be(0);
    }

    /// <summary>
    /// A capture is the newest picture of its object, so the frame after it draws it even when the object has already
    /// turned past the 2 / h rule. An object that the camera orbits fast is an impostor from its second frame on, and
    /// takes one recapture in each frame (review of issue #375).
    /// </summary>
    [Fact]
    public void AnObjectThatTurnsPastTheRuleInEveryFrameDrawsAsAnImpostorFromItsSecondFrame()
    {
        const float height = 150f;
        var harness = new Harness();
        float distance = DistanceFor(height);
        const float step = 3f / height;

        RenderSnapshot Scene(int frame)
        {
            RenderSnapshot snapshot = Snapshot();
            snapshot.Instances.Add(
                Ball(
                    entity: 1,
                    position: Vector3.Transform(
                        new(0, 0, -distance),
                        Quaternion.CreateFromAxisAngle(Vector3.UnitY, frame * step)
                    )
                )
            );
            return snapshot;
        }

        PreparedScene scene = harness.Run(Scene(0));
        harness.Manager.Captures.Length.Should().Be(1);
        scene.VisibleCount.Should().Be(1, "the first capture is not drawn in its own frame");
        for (int frame = 1; frame < 6; frame++)
        {
            scene = harness.Run(Scene(frame));
            harness.Manager.Draws.Length.Should().Be(1, $"frame {frame} draws last frame's capture");
            scene.VisibleCount.Should().Be(0, $"frame {frame} does not draw the object as geometry");
            harness.Manager.Captures.Length.Should().Be(1, $"frame {frame} recaptures the turned object");
        }
    }

    /// <summary>
    /// In the frame of a recapture the billboard still shows the tile's previous capture, so it keeps the axes that capture
    /// was taken with. The next frame shows the new capture with its own axes.
    /// </summary>
    [Fact]
    public void ARecapturesFrameDrawsThePreviousCaptureWithTheAxesItWasTakenWith()
    {
        (Harness harness, float distance) = Captured(150f);

        RenderSnapshot Scene(float angle)
        {
            RenderSnapshot snapshot = Snapshot();
            snapshot.Instances.Add(
                Ball(
                    entity: 1,
                    position: Vector3.Transform(
                        new(0, 0, -distance),
                        Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle)
                    )
                )
            );
            return snapshot;
        }

        Vector3 Toward() => Vector3.Normalize(harness.Manager.Draws[0].Toward);

        harness.Run(Scene(0f));
        Vector3 before = Toward();

        // The camera orbits the object far past the 2 / h rule: the object is recaptured from the new side.
        const float turn = 0.1f;
        harness.Run(Scene(turn));
        harness.Manager.Captures.Length.Should().Be(1);
        Vector3
            .Distance(Toward(), before)
            .Should()
            .BeLessThan(1e-5f, "the tile still holds the capture from before the turn");

        harness.Run(Scene(turn));
        harness.Manager.Captures.Length.Should().Be(0);
        Vector3 eye = -Vector3.Normalize(
            Vector3.Transform(new(0, 0, -distance), Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn))
        );
        Vector3.Distance(Toward(), eye).Should().BeLessThan(1e-5f, "the new capture was taken from the eye's new side");
    }

    /// <summary>
    /// Under the screen probes, each capture of the frame takes its ambient light from a forward light probe of its own
    /// place (issue #375): a box around the object, named by its entity and part, as a pane of glass has one.
    /// </summary>
    [Fact]
    public void UnderTheProbesEachCaptureReadsAForwardLightProbeOfItsOwnPlace()
    {
        var harness = new Harness(screenProbes: true);
        var position = new Vector3(1, 0.5f, -DistanceFor(150f));
        RenderSnapshot snapshot = Snapshot();
        snapshot.Instances.Add(Ball(entity: 7, position: position, part: 2));

        PreparedScene scene = harness.Run(snapshot);
        ImpostorCapture capture = harness.Manager.Captures.ToArray().Should().ContainSingle().Subject;
        capture.ForwardLight.Should().NotBe(GpuInstance.NoForwardLight);
        int slot = (int)capture.ForwardLight;
        slot.Should().BeLessThan(scene.ForwardObjectCount);
        scene.ForwardObjectKeys[slot].Should().Be(new ForwardObjectKey(new(Index: 7, Generation: 0), 2));
        Vector3.Distance(scene.ForwardObjects[slot].Middle, position).Should().BeLessThan(1e-3f);

        // A frame without a capture traces no probe for the impostor.
        scene = harness.Run(snapshot);
        harness.Manager.Captures.Length.Should().Be(0);
        scene.ForwardObjectCount.Should().Be(0);
    }

    /// <summary>Without the screen probes the environment map holds the scene, and a capture reads it.</summary>
    [Fact]
    public void WithoutTheProbesACaptureReadsItsMap()
    {
        var harness = new Harness();
        RenderSnapshot snapshot = Snapshot();
        snapshot.Instances.Add(Ball(entity: 1, position: new(0, 0, -DistanceFor(150f))));
        PreparedScene scene = harness.Run(snapshot);
        harness
            .Manager.Captures.ToArray()
            .Should()
            .ContainSingle()
            .Which.ForwardLight.Should()
            .Be(GpuInstance.NoForwardLight);
        scene.ForwardObjectCount.Should().Be(0);
    }

    [Fact]
    public void TilesAreEvictedLeastRecentlyUsedFirstAndOnlyFromKeysThatAreGoneOrGeometry()
    {
        var harness = new Harness(tiles: 4);
        float far = DistanceFor(100f),
            close = DistanceFor(400f);

        RenderSnapshot Scene(params (uint Entity, float Distance)[] objects)
        {
            RenderSnapshot snapshot = Snapshot();
            foreach ((uint entity, float distance) in objects)
                snapshot.Instances.Add(
                    Ball(entity: entity, position: new((entity - 4f) * 0.5f * (distance / 10f), 0, -distance))
                );
            return snapshot;
        }

        int Tile(uint entity) => harness.Status(entity).Tile;

        // Frame 1: A, B, C, D fill the atlas.
        harness.Run(Scene((0, far), (1, far), (2, far), (3, far)));
        harness.Manager.TilesInUse.Should().Be(4);
        int[] tiles = [Tile(0), Tile(1), Tile(2), Tile(3)];
        // Frame 2: A is gone; B, C, D are drawn, so A's tile is now the least recently used.
        harness.Run(Scene((1, far), (2, far), (3, far)));
        // Frame 3: B is gone too and E appears. A and B could both go; A was used longer ago.
        harness.Run(Scene((2, far), (3, far), (4, far)));
        Tile(4).Should().Be(tiles[0]);
        Tile(0).Should().Be(-1);
        Tile(1).Should().Be(tiles[1]);
        // Frame 4: F appears; B's is the only evictable tile.
        harness.Run(Scene((2, far), (3, far), (4, far), (5, far)));
        Tile(5).Should().Be(tiles[1]);
        Tile(1).Should().Be(-1);
        // Frame 5: G appears, but every tile belongs to an impostor drawn this frame: G waits as geometry.
        PreparedScene scene = harness.Run(Scene((2, far), (3, far), (4, far), (5, far), (6, far)));
        harness.Manager.Captures.Length.Should().Be(0);
        harness.Manager.Waiting.Should().Be(1);
        scene.VisibleCount.Should().Be(1);
        Tile(6).Should().Be(-1);
        // Frame 6: C comes close and returns to geometry, which frees its tile for G.
        harness.Run(Scene((2, close), (3, far), (4, far), (5, far), (6, far)));
        harness.Status(2).Impostor.Should().BeFalse();
        Tile(6).Should().Be(tiles[2]);
        harness.Manager.Waiting.Should().Be(1, "G draws its capture from the next frame");
        harness.Manager.TilesInUse.Should().Be(4);
        harness.Manager.TileOwner(tiles[2]).Should().Be(Key(6));
    }

    [Fact]
    public void KeysWithoutATileAreForgottenAfterTheirLifetime()
    {
        var harness = new Harness(tiles: 1);
        float far = DistanceFor(100f);
        RenderSnapshot both = Snapshot();
        both.Instances.Add(Ball(entity: 1, position: new(-3, 0, -far)));
        both.Instances.Add(Ball(entity: 2, position: new(3, 0, -far)));
        harness.Run(both);
        // One tile: entity 1 (first in order at equal priority) has it, entity 2 waits.
        harness.Status(1).Tile.Should().Be(0);
        harness.Status(2).Tile.Should().Be(-1);
        RenderSnapshot empty = Snapshot();
        for (int i = 0; i < ImpostorManager.StateLifetime; i++)
            harness.Run(empty);
        harness.Manager.Status(Key(2)).Should().NotBeNull("the lifetime has not run out yet");
        harness.Run(empty);
        harness.Manager.Status(Key(2)).Should().BeNull("a key without a tile is forgotten after its lifetime");
        // The key with a tile is kept, so its capture can be reused.
        harness.Manager.Status(Key(1)).Should().NotBeNull("a key that holds a tile is kept");
        RenderSnapshot again = Snapshot();
        again.Instances.Add(Ball(entity: 1, position: new(-3, 0, -far)));
        harness.Run(again);
        harness.Manager.Captures.Length.Should().Be(0);
        harness.Manager.Draws.Length.Should().Be(1);
    }

    [Fact]
    public void BillboardsGoInTheRangeOfTheirCenterAndAnyNearerRangeTheyReach()
    {
        var harness = new Harness();
        RenderSnapshot snapshot = Snapshot();
        // Straddles 2 km with its center beyond it; one in the middle range; one in the near range.
        snapshot.Instances.Add(Ball(entity: 1, position: new(0, 0, -2_050f), scale: new Vector3(300f)));
        snapshot.Instances.Add(Ball(entity: 2, position: new(0, 0, -50_000f), scale: new Vector3(300f)));
        snapshot.Instances.Add(Ball(entity: 3, position: new(0, 0, -200f)));
        harness.Settle(snapshot);
        ImpostorDraw[] draws = harness.Manager.Draws.ToArray();
        draws.Should().HaveCount(3);
        int Ranges(float z) => draws.Single(d => MathF.Abs(d.Center.Z - z) < 1f).Ranges;
        Ranges(-2_050f).Should().Be((1 << DepthRanges.Middle) | (1 << DepthRanges.Near));
        Ranges(-50_000f).Should().Be(1 << DepthRanges.Middle);
        Ranges(-200f).Should().Be(1 << DepthRanges.Near);
    }

    [Fact]
    public void CaptureProjectionMapsTheTangentConeToTheTileAndTheSphereDepthToReversedZ()
    {
        var center = new Vector3(3f, -2f, -40f);
        float radius = 4f,
            distance = center.Length();
        Vector3 toward = -center / distance;
        var right = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, toward));
        var up = Vector3.Cross(toward, right);
        float tan = radius / MathF.Sqrt(distance * distance - radius * radius);
        Matrix4x4 m = ImpostorPass.CaptureProjection(
            right: right,
            up: up,
            toward: toward,
            distance: distance,
            radius: radius,
            tanHalfAngle: tan
        );
        Vector4 Clip(Vector3 p) => Vector4.Transform(new Vector4(p, 1), m);

        // The center maps to the tile's center, at relative depth 1 (clip w).
        Vector4 c = Clip(center);
        (c.X / c.W).Should().BeApproximately(0f, 1e-5f);
        (c.Y / c.W).Should().BeApproximately(0f, 1e-5f);
        c.W.Should().BeApproximately(1f, 1e-5f);
        // A tangent point of the cone on the right maps to x = 1; one on top to y = −1 (Vulkan's top).
        float tangentDistance = MathF.Sqrt(distance * distance - radius * radius);
        Vector3 rightTangent = Vector3.Normalize(-toward * tangentDistance + right * radius) * tangentDistance;
        (Clip(rightTangent).X / Clip(rightTangent).W).Should().BeApproximately(1f, 1e-4f);
        Vector3 topTangent = Vector3.Normalize(-toward * tangentDistance + up * radius) * tangentDistance;
        (Clip(topTangent).Y / Clip(topTangent).W).Should().BeApproximately(-1f, 1e-4f);
        // The sphere's front and back are inside the reversed depth range, front nearer (greater).
        Vector4 front = Clip(center + toward * radius),
            back = Clip(center - toward * radius);
        (front.Z / front.W).Should().BeInRange(0.99f, 1f);
        (back.Z / back.W).Should().BeInRange(0f, 0.01f);
        front.W.Should().BeApproximately(1f - radius / distance, 1e-5f);
    }

    [Fact]
    public void EclipseMatchesTheShaderCases()
    {
        Vector3 sun = Vector3.UnitY;
        float sunRadius = 0.00467f;
        Eclipse
            .Visibility(position: Vector3.Zero, towardLight: sun, angularRadius: sunRadius, occluders: [])
            .Should()
            .Be(1f);
        // A planet straight toward the sun hides it; one off to the side does not.
        Eclipse
            .Visibility(
                position: Vector3.Zero,
                towardLight: sun,
                angularRadius: sunRadius,
                occluders: [new(x: 0, y: 1e7f, z: 0, w: 6e6f)]
            )
            .Should()
            .BeApproximately(0f, 1e-6f);
        Eclipse
            .Visibility(
                position: Vector3.Zero,
                towardLight: sun,
                angularRadius: sunRadius,
                occluders: [new(x: 1e7f, y: 0, z: 0, w: 6e6f)]
            )
            .Should()
            .Be(1f);
        // A moon of the sun's angular size centered on it hides it all. Offset by one radius, the two discs overlap
        // in a lens of r² (2π/3 − √3/2), which leaves 1 − (2π/3 − √3/2) / π ≈ 0.609 of the sun.
        float moonDistance = 1e6f,
            moonRadius = moonDistance * MathF.Sin(sunRadius);
        Eclipse
            .Visibility(
                position: Vector3.Zero,
                towardLight: sun,
                angularRadius: sunRadius,
                occluders: [new(x: 0, y: moonDistance, z: 0, w: moonRadius)]
            )
            .Should()
            .BeApproximately(0f, 1e-3f);
        float partial = Eclipse.Visibility(
            position: Vector3.Zero,
            towardLight: sun,
            angularRadius: sunRadius,
            occluders: [new(x: moonDistance * MathF.Tan(sunRadius), y: moonDistance, z: 0, w: moonRadius)]
        );
        partial.Should().BeApproximately(1f - (2f * MathF.PI / 3f - MathF.Sqrt(3f) / 2f) / MathF.PI, 0.005f);
    }

    [Fact]
    public void ASphereShadowsPointsOutsideItAndNeverAPointInsideIt()
    {
        Vector3 sun = Vector3.UnitY;
        const float sunRadius = 0.00467f;
        // The sphere's center lies 5 m toward the sun from a point inside it: its own caster's surface, or the ground of a
        // planet, which faces away from the sun at night anyway.
        Eclipse
            .Visibility(
                position: Vector3.Zero,
                towardLight: sun,
                angularRadius: sunRadius,
                occluders: [new(x: 0, y: 5, z: 0, w: 10)]
            )
            .Should()
            .Be(1f);
        Eclipse
            .Visibility(
                position: new(0, -20, 0),
                towardLight: sun,
                angularRadius: sunRadius,
                occluders: [new(x: 0, y: 0, z: 0, w: 10)]
            )
            .Should()
            .BeApproximately(0f, 1e-6f);
    }

    [Fact]
    public void AFarShadowCasterThatMovesIntoAPlanetsShadowIsRecaptured()
    {
        var harness = new Harness();
        // A ball of 100 m radius, about 3.1 km away and 40 px tall: an impostor, and a far-shadow caster itself.
        var position = new Vector3(0, 0, -DistanceFor(40f, 100f));
        RenderInstance ball = Ball(
            entity: 1,
            position: position,
            flags: RenderFlags.CastsShadow,
            scale: new Vector3(100f)
        );
        RenderSnapshot lit = Snapshot();
        lit.Instances.Add(ball);
        harness.Run(lit);
        harness.Manager.Captures.Length.Should().Be(1, "the first sight of an impostor is captured");
        harness.Run(lit);
        harness.Manager.Captures.Length.Should().Be(0, "nothing changed");

        // A planet comes between the ball and the sun.
        RenderSnapshot dark = Snapshot();
        dark.Instances.Add(ball);
        dark.Instances.Add(
            RenderInstance.Create(
                mesh: new(Sphere),
                material: BallMaterial,
                position: position + SunDirection * 1e7f,
                rotation: Quaternion.Identity,
                scale: new(6e6f),
                boundingRadius: 0,
                hemisphere: HemisphereUp.Even,
                chainDepth: TestChains.CamerasFrame,
                flags: RenderFlags.CastsShadow,
                entityIndex: 9_998,
                part: 0
            )
        );
        harness.Run(dark);

        harness.Manager.Captures.Length.Should().Be(1, "the planet's shadow changes the light that reaches the ball");
    }

    [Fact]
    public void SteadyStateProcessingDoesNotAllocate()
    {
        var harness = new Harness(tiles: 16);
        RenderSnapshot snapshot = Snapshot();
        snapshot.Instances.Add(Moon(new(0, 1e7f, 0), 1e6f));
        for (uint i = 0; i < 40; i++)
            snapshot.Instances.Add(
                Ball(entity: i, position: new((i % 8 - 3.5f) * 4f, (i / 8 - 2f) * 4f, -DistanceFor(60f + i)))
            );
        for (int i = 0; i < 20; i++)
            harness.Run(snapshot);
        // 16 impostors drawn with current captures, 24 waiting with no tile to take.
        harness.Manager.Draws.Length.Should().Be(16);
        harness.Manager.Waiting.Should().Be(24);
        long allocated = Allocations.Fewest(() =>
        {
            for (int i = 0; i < 50; i++)
                harness.Run(snapshot);
        });
        allocated.Should().Be(0, "a steady state allocates nothing");
    }
}
