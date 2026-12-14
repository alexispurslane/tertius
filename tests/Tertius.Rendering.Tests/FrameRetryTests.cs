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

    /// <summary>The tick whose snapshot first draws a new mesh with a new texture and a new material.</summary>
    private const int NewResourcesTick = 4;

    /// <summary>
    /// The ticks whose first try throws. Tick 0 uploads the scene's resources, the BRDF tables and the scatter kernel,
    /// builds the ray scene's static levels and takes the first impostor captures. <see cref="NewResourcesTick"/> uploads a
    /// new mesh, texture and material, builds the mesh's static level and takes its first capture. Ticks 1, 2, 3 and 6
    /// throw on both parities of the slots and the surface history.
    /// </summary>
    private static readonly int[] ThrowingTicks = [0, 1, 2, 3, NewResourcesTick, 6];

    /// <summary>The same flight with no throw, which every retried flight must match.</summary>
    private static readonly Lazy<Flight> Unthrown = new(() => Fly(stage: null, inPrepare: false, throwing: []));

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
    /// stores' uploads, the ray scene's static levels and the impostor captures of the last submitted frame, so the
    /// validation layer reports nothing, each tick takes the impostor captures that it takes with no throw, and the last
    /// frame matches that of the same flight with no throw.
    /// </summary>
    [Theory]
    [MemberData(nameof(Steps))]
    public void AFrameThatThrowsInAnyStepDrawsAgainFromTheStatesOfTheLastSubmittedFrame(string stage, bool inPrepare)
    {
        Flight control = Unthrown.Value;
        Flight retried = Fly(stage: Enum.Parse<FrameGraph.Stage>(stage), inPrepare: inPrepare, throwing: ThrowingTicks);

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
    /// The flight with no throw takes its first impostor captures in tick 0, and the new mesh's in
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

    /// <summary>
    /// Draws <see cref="Ticks"/> ticks of the test scene with every feature that keeps state between frames on, and a new
    /// textured mesh from <see cref="NewResourcesTick"/>, and returns the last frame and the impostor manager's counts
    /// after each tick. The first try of each tick in <paramref name="throwing"/> throws in <paramref name="stage"/>, in its prepare
    /// when <paramref name="inPrepare"/> and else in its record, after the passes before it in that stage, and the tick
    /// draws again.
    /// </summary>
    private static Flight Fly(FrameGraph.Stage? stage, bool inPrepare, int[] throwing)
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
            contactOcclusion: true
        );
        try
        {
            var thrower = new ThrowsOnce(inPrepare);
            renderer.Graph.Add(stage ?? FrameGraph.Stage.Readback, thrower);
            var scene = TestScene.Create(renderer);
            RenderSnapshot snapshot = scene.Snapshot();
            var impostors = new ImpostorCount[Ticks];
            Capture? last = null;
            for (int tick = 0; tick < Ticks; tick++)
            {
                snapshot.Time = tick / 60.0;
                if (tick == NewResourcesTick)
                    AddNewTexturedMesh(renderer, snapshot);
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
                    Gpu.AssertClean(renderer);
                }

                if (tick == Ticks - 1)
                    last = Gpu.RenderAndCapture(renderer: renderer, snapshot: snapshot, name: "retried-frame");
                else
                    renderer.Render(snapshot, 1f);
                impostors[tick] = new(Frame: renderer.Impostors!.Frame, TilesInUse: renderer.Impostors.TilesInUse);
                Gpu.AssertClean(renderer);
            }

            return new(Last: last!, Impostors: impostors);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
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

    /// <summary>What a flight drew: its last frame, and the impostor manager's counts after each tick.</summary>
    private sealed record Flight(Capture Last, ImpostorCount[] Impostors);

    /// <summary>The impostor manager's count of the frames that it processed, and of the atlas tiles that hold a capture.</summary>
    private readonly record struct ImpostorCount(long Frame, int TilesInUse);

    /// <summary>A pass that throws once when armed, in its prepare when <paramref name="inPrepare"/> and else in its record.</summary>
    private sealed class ThrowsOnce(bool inPrepare) : RenderPass
    {
        public bool Armed { get; set; }

        public override string Name => "throws once";

        public override void Prepare(FrameContext context)
        {
            if (inPrepare)
                ThrowIfArmed();
        }

        public override void Record(FrameContext context)
        {
            if (!inPrepare)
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
}
