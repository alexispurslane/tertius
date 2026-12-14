using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// A frame that throws before its submission keeps its frame number, and the next call draws it again in the same slot
/// (ARCHITECTURE.md, "A frame that throws"). The GPU never runs what the failed try recorded, so the retry must start from the
/// state that the last submitted frame left.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class FrameRetryTests
{
    private const int Width = 320;
    private const int Height = 180;
    private const int Ticks = 8;

    /// <summary>
    /// The tick whose snapshot first draws new resources: a textured mesh, a skin sphere, a big deforming mesh, a model,
    /// and more materials than the material buffer first holds.
    /// </summary>
    private const int NewResourcesTick = 4;

    /// <summary>
    /// The tick whose snapshot first draws a second model of a new mesh, whose id follows the model of
    /// <see cref="NewResourcesTick"/>.
    /// </summary>
    private const int SecondModelTick = 5;

    /// <summary>An upload budget under which each tick that uploads what its snapshot names submits uploads alone first.</summary>
    private const long SmallUploadBudget = 1L << 20;

    /// <summary>
    /// The ticks whose first try throws. Tick 0 uploads the scene's resources, the BRDF tables and the scatter kernel,
    /// builds the ray scene's static levels and takes the first impostor captures. <see cref="NewResourcesTick"/> uploads its
    /// resources, grows the geometry, deform and material buffers, builds the new meshes' static levels and takes a
    /// capture. Ticks 1, 2, 3 and 6 throw on both parities of the slots and the surface history.
    /// </summary>
    private static readonly int[] ThrowingTicks = [0, 1, 2, 3, NewResourcesTick, 6];

    /// <summary>The ticks that upload resources that their snapshot names.</summary>
    private static readonly int[] UploadingTicks = [0, NewResourcesTick, SecondModelTick];

    /// <summary>The same flight with no throw, which every retried flight must match.</summary>
    private static readonly Lazy<Flight> Unthrown = new(() =>
        Fly(stage: null, at: ThrowPoint.Record, throwing: [], uploadBudget: RendererOptions.DefaultUploadBudget)
    );

    /// <summary>The flight with no throw under <see cref="SmallUploadBudget"/>.</summary>
    private static readonly Lazy<Flight> UnthrownUnderSmallBudget = new(() =>
        Fly(stage: null, at: ThrowPoint.Record, throwing: [], uploadBudget: SmallUploadBudget)
    );

    private enum ThrowPoint
    {
        /// <summary>In the prepare of the throwing pass's stage.</summary>
        Prepare,

        /// <summary>In the record of the throwing pass's stage.</summary>
        Record,

        /// <summary>In the first recording of the tick's uploads, before the frame graph.</summary>
        Uploads,
    }

    /// <summary>Every stage of the frame graph, by name, with the throw in its prepare and in its record.</summary>
    public static TheoryData<string, bool> Steps()
    {
        var steps = new TheoryData<string, bool>();
        foreach (string stage in Enum.GetNames<FrameGraph.Stage>())
        {
            steps.Add(stage, true);
            steps.Add(stage, false);
        }

        return steps;
    }

    /// <summary>
    /// Regression test of #379, #368 and #390: the first try of six frames throws in one step of the frame, after the passes
    /// before it in its stage. Each retry starts from the images' and buffers' states, the passes' carried state, the
    /// stores' uploads and growths, the models, the ray scene's static levels and the impostor captures of the last
    /// submitted frame, so the validation layer reports nothing, each tick takes the impostor captures that it takes with
    /// no throw, and the last frame matches that of the same flight with no throw.
    /// </summary>
    [Theory]
    [MemberData(nameof(Steps))]
    public void AFrameThatThrowsInAnyStepDrawsAgainFromTheStatesOfTheLastSubmittedFrame(string stage, bool inPrepare)
    {
        Flight control = Unthrown.Value;
        Flight retried = Fly(
            stage: Enum.Parse<FrameGraph.Stage>(stage),
            at: inPrepare ? ThrowPoint.Prepare : ThrowPoint.Record,
            throwing: ThrowingTicks,
            uploadBudget: RendererOptions.DefaultUploadBudget
        );

        ShouldMatch(retried, control);
    }

    /// <summary>
    /// The flight with no throw takes its first impostor captures in tick 0, and the new textured mesh's in
    /// <see cref="NewResourcesTick"/>, each into a tile of its own, so the throws in those ticks throw in frames that take
    /// captures.
    /// </summary>
    [Fact]
    public void TheFirstTickAndTheTickOfTheNewResourcesTakeImpostorCaptures()
    {
        ImpostorCount[] impostors = Unthrown.Value.Impostors;

        impostors[0].TilesInUse.Should().BePositive("the scene's small objects become impostors in the first frame");
        impostors[NewResourcesTick]
            .TilesInUse.Should()
            .Be(impostors[NewResourcesTick - 1].TilesInUse + 1, "the new mesh becomes an impostor in its first frame");
    }

    /// <summary>The impostor counts and the last frame of <paramref name="retried"/> match those of <paramref name="control"/>.</summary>
    private static void ShouldMatch(Flight retried, Flight control)
    {
        retried
            .Impostors.Should()
            .Equal(
                control.Impostors,
                "a retried frame counts and captures the impostors as the frame does with no throw"
            );
        int differing = 0;
        for (int i = 0; i < control.Last.Rgba.Length; i++)
            if (control.Last.Rgba[i] != retried.Last.Rgba[i])
                differing++;
        differing.Should().Be(0, "a retried frame draws what the frame would have drawn with no throw");
    }

    /// <summary>
    /// Draws <see cref="Ticks"/> ticks of the test scene with a posed morphing box and every feature that keeps state
    /// between frames on, the new resources from <see cref="NewResourcesTick"/> and a second model from
    /// <see cref="SecondModelTick"/>, and returns the last frame, and the impostor counts and upload-only submissions of
    /// each tick. The first try of each tick in <paramref name="throwing"/> throws at <paramref name="at"/>: in
    /// <paramref name="stage"/>, after the passes before it in that stage, or in the tick's first recording of uploads. The
    /// tick then draws again.
    /// </summary>
    private static Flight Fly(FrameGraph.Stage? stage, ThrowPoint at, int[] throwing, long uploadBudget)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: AutoExposure.Default,
            upscaling: new Fsr3Upscaling(new FixedRenderScale(2f / 3), Sharpness: 0),
            environmentMap: SceneEnvironmentMap.Default,
            localShadows: LocalShadowAtlas.Default,
            impostors: true,
            subsurface: SeparableSubsurface.Default,
            screenTrace: ScreenTrace.Default,
            screenProbes: true,
            contactOcclusion: true,
            uploadBudget: uploadBudget
        );
        try
        {
            var thrower = new ThrowsOnce(at);
            renderer.Graph.Add(stage ?? FrameGraph.Stage.Readback, thrower);
            renderer.UploadsRecorded = thrower.UploadsRecorded;
            var scene = TestScene.Create(renderer);
            RenderSnapshot snapshot = scene.Snapshot();
            AddMorphingBox(renderer, snapshot);
            var impostors = new ImpostorCount[Ticks];
            int[] uploadSubmissions = new int[Ticks];
            Capture? last = null;
            for (int tick = 0; tick < Ticks; tick++)
            {
                snapshot.Time = tick / 60.0;
                if (tick == NewResourcesTick)
                    AddNewResources(renderer, snapshot, scene);
                if (tick == SecondModelTick)
                    AddSecondModel(renderer, snapshot, scene);
                // The camera moves, so that each frame's light differs from the last and a retry that reads a stale history shows.
                snapshot.Camera.PreviousPosition = snapshot.Camera.Position;
                snapshot.Camera.Position = new(x: 0.05f * tick, y: 0, z: 0);
                if (throwing.Contains(tick))
                {
                    thrower.Armed = true;
                    Action failedTry = () => renderer.Render(snapshot, 1f);
                    failedTry.Should().Throw<RetriedFrame>();
                    renderer.ResourceStates.IsOpen.Should().BeFalse("the thrown frame rolled the journal back");
                    renderer.ResourceStates.CheckInvariants();
                    renderer.AssertUploadInvariants();
                    Gpu.AssertClean(renderer);
                }

                if (tick == Ticks - 1)
                    last = Gpu.RenderAndCapture(renderer: renderer, snapshot: snapshot, name: "retried-frame");
                else
                    renderer.Render(snapshot, 1f);
                impostors[tick] = new(Frame: renderer.Impostors!.Frame, TilesInUse: renderer.Impostors.TilesInUse);
                uploadSubmissions[tick] = renderer.LastFrameStats.UploadSubmissions;
                renderer.AssertUploadInvariants();
                Gpu.AssertClean(renderer);
            }

            return new(Last: last!, Impostors: impostors, UploadSubmissions: uploadSubmissions);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Adds a box with two morphs, posed by both, to <paramref name="snapshot"/>, in front of the camera to the right. Its
    /// deform vertices and deltas lie first in the deform store, so a growth that loses the copy of the old contents shows.
    /// </summary>
    private static void AddMorphingBox(VulkanRenderer renderer, RenderSnapshot snapshot)
    {
        MeshData box = Primitives.MorphingBox(new(0.3f, 0.2f, 0.3f));
        AddPosed(
            snapshot: snapshot,
            instance: Gpu.Instance(
                mesh: renderer.CreateMesh(box),
                material: renderer.CreateMaterial(MaterialDesc.Color(new(x: 0.8f, y: 0.7f, z: 0.2f, w: 1), 0.4f)),
                position: new(1.2f, -1.3f, -3.5f),
                scale: Vector3.One,
                flags: RenderFlags.CastsShadow,
                chainDepth: TestChains.CamerasFrame
            ),
            pose: box.Rigging!.Rig.Rest with
            {
                Weights = [0.5f, -0.75f],
            }
        );
    }

    /// <summary>
    /// Makes the resources that no frame has uploaded yet and adds what draws them to <paramref name="snapshot"/>: the
    /// textured sphere of <see cref="AddNewTexturedMesh"/>, a skin sphere near the camera, a bent and twisted cylinder
    /// with more deform vertices and deltas than the deform store first holds, a model, and more materials than the
    /// material buffer first holds. So the upload grows the geometry, deform and material buffers.
    /// </summary>
    private static void AddNewResources(VulkanRenderer renderer, RenderSnapshot snapshot, TestScene scene)
    {
        AddNewTexturedMesh(renderer, snapshot);
        MaterialId skin = renderer.CreateMaterial(
            new(BaseColor: new(x: 0.75f, y: 0.42f, z: 0.33f, w: 1), Roughness: 0.5f, Model: new SkinShading())
        );
        // Not an impostor, whose capture draws no scatter.
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: scene.Sphere,
                material: skin,
                position: new(0.55f, -0.35f, -2.2f),
                scale: new(0.25f),
                flags: RenderFlags.CastsShadow | RenderFlags.NoImpostor,
                chainDepth: TestChains.CamerasFrame
            )
        );
        MeshData cylinder = Primitives.TwistingBendingCylinder(radius: 0.15f, length: 1f, segments: 64, rings: 80);
        AddPosed(
            snapshot: snapshot,
            instance: Gpu.Instance(
                mesh: renderer.CreateMesh(cylinder),
                material: scene.Orange,
                position: new(2.2f, -1.5f, -4.5f),
                scale: Vector3.One,
                flags: RenderFlags.CastsShadow,
                chainDepth: TestChains.CamerasFrame
            ),
            pose: cylinder.Rigging!.Rig.Rest with
            {
                Weights = [0.8f],
            }
        );
        for (int i = 0; i < MaterialStore.InitialCapacity; i++)
            renderer.CreateMaterial(MaterialDesc.Color(new(x: 0.5f, y: 0.5f, z: 0.5f, w: 1), 0.5f));
        AddModel(
            renderer: renderer,
            snapshot: snapshot,
            part: new(
                Mesh: scene.Box,
                Material: scene.Red,
                Offset: Pose.Identity,
                Scale: new(0.3f),
                BoundingRadius: 0.3f
            ),
            position: new(-1.8f, -1.2f, -3.2f)
        );
    }

    /// <summary>
    /// Makes a mesh, a texture and a material that no frame has uploaded yet, and adds a small sphere of them in front of
    /// the camera to <paramref name="snapshot"/>, where the rays see it and it draws as an impostor. The sphere has more
    /// vertices and indices than the geometry buffers hold at first, so its upload grows both.
    /// </summary>
    private static void AddNewTexturedMesh(VulkanRenderer renderer, RenderSnapshot snapshot)
    {
        MeshId mesh = renderer.CreateMesh(Primitives.Sphere(1f, segments: 384, rings: 192));
        TextureId texture = renderer.CreateTexture(
            TestTextures.Checker(size: 64, tiles: 4, a: (240, 240, 240), b: (200, 40, 160))
        );
        MaterialId material = renderer.CreateMaterial(
            new(
                BaseColor: Vector4.One,
                Reflectance: 0.5f,
                Roughness: 0.4f,
                BaseColorMap: texture,
                NormalMap: TextureId.None,
                MetallicRoughnessMap: TextureId.None
            )
        );
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: mesh,
                material: material,
                position: new(-0.9f, -1.05f, -3.6f),
                scale: new(0.4f),
                flags: RenderFlags.CastsShadow,
                chainDepth: TestChains.CamerasFrame
            )
        );
    }

    /// <summary>Adds a model of a new sphere mesh, whose bytes exceed <see cref="SmallUploadBudget"/>, to <paramref name="snapshot"/>.</summary>
    private static void AddSecondModel(VulkanRenderer renderer, RenderSnapshot snapshot, TestScene scene) =>
        AddModel(
            renderer: renderer,
            snapshot: snapshot,
            part: new(
                Mesh: renderer.CreateMesh(Primitives.Sphere(1f, segments: 192, rings: 96)),
                Material: scene.Blue,
                Offset: Pose.Identity,
                Scale: new(0.2f),
                BoundingRadius: 0.2f
            ),
            position: new(-0.35f, -1.2f, -2.6f)
        );

    /// <summary>Adds <paramref name="instance"/> to <paramref name="snapshot"/>, still in <paramref name="pose"/>.</summary>
    private static void AddPosed(RenderSnapshot snapshot, RenderInstance instance, RigPose pose)
    {
        snapshot.Instances.Add(instance);
        snapshot.AddRigPose(
            instance: snapshot.Instances.Count - 1,
            joints: pose.Joints.AsSpan(),
            previousJoints: pose.Joints.AsSpan(),
            weights: pose.Weights.AsSpan(),
            previousWeights: pose.Weights.AsSpan()
        );
    }

    /// <summary>
    /// Makes a model of <paramref name="part"/> alone, and adds an instance of it at <paramref name="position"/> to
    /// <paramref name="snapshot"/>. A model instance of another id draws another part there.
    /// </summary>
    private static void AddModel(VulkanRenderer renderer, RenderSnapshot snapshot, ModelPart part, Vector3 position)
    {
        RenderInstance instance = Gpu.Instance(
            mesh: MeshId.None,
            material: MaterialId.None,
            position: position,
            scale: Vector3.One,
            flags: RenderFlags.CastsShadow | RenderFlags.NoImpostor,
            chainDepth: TestChains.CamerasFrame
        );
        instance.Model = renderer.CreateModel(new([part]));
        snapshot.Instances.Add(instance);
    }

    /// <summary>
    /// What a flight drew: its last frame, and after each tick the impostor manager's counts and the upload-only
    /// submissions of the tick's last draw.
    /// </summary>
    private sealed record Flight(Capture Last, ImpostorCount[] Impostors, int[] UploadSubmissions);

    /// <summary>The impostor manager's count of the frames that it processed, and of the atlas tiles that hold a capture.</summary>
    private readonly record struct ImpostorCount(long Frame, int TilesInUse);

    /// <summary>A pass that throws once when armed, at <paramref name="at"/>.</summary>
    private sealed class ThrowsOnce(ThrowPoint at) : RenderPass
    {
        public bool Armed { get; set; }

        public override string Name => "throws once";

        public override void Prepare(FrameContext context)
        {
            if (at == ThrowPoint.Prepare)
                ThrowIfArmed();
        }

        public override void Record(FrameContext context)
        {
            if (at == ThrowPoint.Record)
                ThrowIfArmed();
        }

        /// <summary>The renderer's <see cref="VulkanRenderer.UploadsRecorded"/>.</summary>
        public void UploadsRecorded()
        {
            if (at == ThrowPoint.Uploads)
                ThrowIfArmed();
        }

        private void ThrowIfArmed()
        {
            if (!Armed)
                return;
            Armed = false;
            throw new RetriedFrame();
        }
    }

    private sealed class RetriedFrame() : Exception("The test throws in the first try of a frame.");

    /// <summary>
    /// The flights under <see cref="SmallUploadBudget"/>, where the ticks of <see cref="UploadingTicks"/> submit uploads
    /// alone before they draw (tests/STYLE.md, "Long tests").
    /// </summary>
    [Collection(GpuCollection.Name)]
    public sealed class UnderASmallUploadBudget
    {
        /// <summary>
        /// Regression test of #390: the frame of each uploading tick throws in the G-buffer pass's record, after the tick's
        /// upload-only submissions. Those submissions stand, so the retry draws the batch that they left, and the last
        /// frame matches that of the same flight with no throw.
        /// </summary>
        [Fact]
        public void AFrameThatThrowsAfterAnUploadSubmissionDrawsAgainFromThatSubmission()
        {
            Flight control = UnthrownUnderSmallBudget.Value;
            Flight retried = Fly(
                stage: FrameGraph.Stage.GBuffer,
                at: ThrowPoint.Record,
                throwing: UploadingTicks,
                uploadBudget: SmallUploadBudget
            );

            ShouldSubmitUploadsAlone(control);
            ShouldMatch(retried, control);
        }

        /// <summary>
        /// Regression test of #390: the first upload-only submission of each uploading tick throws after it records its
        /// uploads. The stores drop what it placed, so its retry places the same batch at the same places again, and the
        /// last frame matches that of the same flight with no throw.
        /// </summary>
        [Fact]
        public void AnUploadSubmissionThatThrowsRecordsItsBatchAgain()
        {
            Flight control = UnthrownUnderSmallBudget.Value;
            Flight retried = Fly(
                stage: null,
                at: ThrowPoint.Uploads,
                throwing: UploadingTicks,
                uploadBudget: SmallUploadBudget
            );

            ShouldSubmitUploadsAlone(control);
            ShouldMatch(retried, control);
        }

        /// <summary>
        /// The ticks of the new resources and of the second model make upload-only submissions before they draw, so their
        /// throws come after one, or in one. Tick 0 is a still, whose stats count only its shown draw.
        /// </summary>
        private static void ShouldSubmitUploadsAlone(Flight control)
        {
            control
                .UploadSubmissions[NewResourcesTick]
                .Should()
                .BePositive("the new resources take more than one budget");
            control
                .UploadSubmissions[SecondModelTick]
                .Should()
                .BePositive("the second model waits behind its mesh, which takes more than one budget");
        }
    }
}
