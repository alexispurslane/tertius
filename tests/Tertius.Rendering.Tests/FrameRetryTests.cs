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
    /// The ticks whose first try throws. After frame 0, whose ray scene builds the static levels (#368 covers a throw
    /// there), and on both parities of the slots and the surface history.
    /// </summary>
    private static readonly int[] ThrowingTicks = [2, 3, 6];

    /// <summary>The same flight with no throw, which every retried flight must match.</summary>
    private static readonly Lazy<Capture> Unthrown = new(() => Fly(stage: null, inPrepare: false, throwing: []));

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
    /// Regression test of #379: the first try of three frames throws in one step of the frame, after the passes before it
    /// in its stage. Each retry starts from the images' and buffers' states and the passes' carried state of the last
    /// submitted frame, so the validation layer reports nothing, and the last frame matches that of the same flight with
    /// no throw.
    /// </summary>
    [Theory]
    [MemberData(nameof(Steps))]
    public void AFrameThatThrowsInAnyStepDrawsAgainFromTheStatesOfTheLastSubmittedFrame(string stage, bool inPrepare)
    {
        Capture control = Unthrown.Value;
        Capture retried = Fly(
            stage: Enum.Parse<FrameGraph.Stage>(stage),
            inPrepare: inPrepare,
            throwing: ThrowingTicks
        );

        int differing = 0;
        for (int i = 0; i < control.Rgba.Length; i++)
            if (control.Rgba[i] != retried.Rgba[i])
                differing++;
        differing.Should().Be(0, "a retried frame draws what the frame would have drawn with no throw");
    }

    /// <summary>
    /// Draws <see cref="Ticks"/> ticks of the test scene with every feature that keeps state between frames on, and
    /// returns the last frame. The first try of each tick in <paramref name="throwing"/> throws in
    /// <paramref name="stage"/>, in its prepare when <paramref name="inPrepare"/> and else in its record, after the
    /// passes before it in that stage, and the tick draws again.
    /// </summary>
    private static Capture Fly(FrameGraph.Stage? stage, bool inPrepare, int[] throwing)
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
            Capture? last = null;
            for (int tick = 0; tick < Ticks; tick++)
            {
                snapshot.Time = tick / 60.0;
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
                Gpu.AssertClean(renderer);
            }

            return last!;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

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
