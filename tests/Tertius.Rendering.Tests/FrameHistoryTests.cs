using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using Silk.NET.Vulkan;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The record of the last drawn frame and the rules that relate each draw to it (https://github.com/alexispurslane/tertius/wiki/temporal-renderer, "The
/// frame history" and "Resets"): which draws reset every history, the draw index since the last reset, the parity of the
/// images that alternate, the previous camera relative to this draw's eye, and the commit after the submission, so that a
/// draw that throws changes nothing. No GPU needed.
/// </summary>
public sealed class FrameHistoryTests
{
    private static readonly Extent2D Output = new(1280, 720);

    /// <summary>
    /// A snapshot whose camera's frame is <paramref name="frameId"/>, with the render origin and the cut count given, and
    /// the frames of <paramref name="parents"/> above it in its chain.
    /// </summary>
    private static RenderSnapshot Snapshot(
        long cuts = 1,
        Double3 origin = default,
        long frameId = 7,
        params DrawnChainFrame[] parents
    )
    {
        var snapshot = new RenderSnapshot { CameraCuts = cuts, OriginInFrame = origin };
        snapshot.Chain.Add(new(FrameId: frameId, Rotation: Quaternion.Identity, PreviousRotation: Quaternion.Identity));
        foreach (DrawnChainFrame parent in parents)
            snapshot.Chain.Add(
                new(FrameId: parent.FrameId, Rotation: parent.Axes, PreviousRotation: parent.Axes)
                {
                    Origin = parent.Origin,
                    PreviousOrigin = parent.Origin,
                }
            );
        return snapshot;
    }

    // The boarding of the shuttle in demo-surface, in small: the camera walks 0.05 m along x from the surface's frame 7 into
    // the shuttle's frame 8, whose origin stands 6,371,004.92 m above the surface's, with the surface's axes.
    private static readonly Double3 EyeInSurface = new(10, 6_371_002.45, 0);
    private static readonly Double3 EyeInShuttle = new(9.95, -2.47, 0);
    private const long Surface = 7;
    private const long Shuttle = 8;

    /// <summary>The surface's frame as the chain of a camera in the shuttle with its eye at <see cref="EyeInShuttle"/> holds it.</summary>
    private static DrawnChainFrame SurfaceAboveTheShuttle(DQuaternion axes) =>
        new(FrameId: Surface, Axes: axes, Origin: -axes.Rotate(new Double3(9.95, 6_371_002.45, 0)));

    /// <summary>The camera that a batch would write for <paramref name="snapshot"/>, with its eye at <paramref name="offset"/> from the origin.</summary>
    private static DrawnCamera CameraOf(RenderSnapshot snapshot, Vector3 offset = default) =>
        new(
            EyeInFrame: snapshot.OriginInFrame + (Double3)offset,
            FrameId: snapshot.OriginFrameId,
            Rotation: Quaternion.Identity,
            TanHalfX: 1f,
            TanHalfY: 0.5625f,
            RootRotation: Quaternion.Identity
        );

    /// <summary>Begins a draw of <paramref name="snapshot"/>, writes its camera as the batch does, and commits it.</summary>
    private static FrameHistory.PendingFrame Draw(
        FrameHistory history,
        RenderSnapshot snapshot,
        Extent2D? output = null,
        Extent2D? renderSize = null
    )
    {
        FrameHistory.PendingFrame pending = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: snapshot,
            outputSize: output ?? Output,
            renderSize: renderSize ?? output ?? Output
        );
        pending.Write(CameraOf(snapshot));
        history.Drew(pending);
        return pending;
    }

    [Fact]
    public void TheFirstDrawResetsEveryHistory()
    {
        var history = new FrameHistory(StillRule.Window);

        FrameHistory.PendingFrame pending = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(),
            outputSize: Output,
            renderSize: Output
        );

        pending.Reset.Should().BeTrue();
        pending.DrawIndex.Should().Be(0);
    }

    [Fact]
    public void ADrawOfTheSameCutAfterADrawnFrameContinuesIt()
    {
        var history = new FrameHistory(StillRule.Window);
        Draw(history: history, snapshot: Snapshot());

        FrameHistory.PendingFrame pending = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(),
            outputSize: Output,
            renderSize: Output
        );

        pending.Reset.Should().BeFalse();
        pending.DrawIndex.Should().Be(1);
    }

    [Fact]
    public void ADrawWhoseSnapshotCountsAnotherCutResets()
    {
        var history = new FrameHistory(StillRule.Window);
        Draw(history: history, snapshot: Snapshot(cuts: 1));

        FrameHistory.PendingFrame pending = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(cuts: 2),
            outputSize: Output,
            renderSize: Output
        );

        pending.Reset.Should().BeTrue();
        pending.DrawIndex.Should().Be(0);
    }

    [Fact]
    public void ADrawAfterASkippedSnapshotThatHeldACutResets()
    {
        // The builder counted a cut in a snapshot that the renderer never drew, and the snapshot after it counts no new cut.
        var history = new FrameHistory(StillRule.Window);
        Draw(history: history, snapshot: Snapshot(cuts: 1));

        FrameHistory.PendingFrame pending = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(cuts: 2),
            outputSize: Output,
            renderSize: Output
        );

        pending
            .Reset.Should()
            .BeTrue("the count differs from the drawn frame's, though this snapshot cut nothing itself");
    }

    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(1920, 720)]
    [InlineData(1280, 1080)]
    public void ADrawAtAnotherOutputSizeResets(int width, int height)
    {
        var history = new FrameHistory(StillRule.Window);
        Draw(history: history, snapshot: Snapshot());

        FrameHistory.PendingFrame pending = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(),
            outputSize: new((uint)width, (uint)height),
            renderSize: new((uint)width, (uint)height)
        );

        pending.Reset.Should().BeTrue("the output's width or height or both changed");
    }

    [Fact]
    public void ADrawAtAnotherRenderSizeDoesNotReset()
    {
        var history = new FrameHistory(StillRule.Window);
        Draw(history: history, snapshot: Snapshot(), renderSize: new(1280, 720));

        FrameHistory.PendingFrame pending = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(),
            outputSize: Output,
            renderSize: new(960, 540)
        );

        pending.Reset.Should().BeFalse();
        pending.PreviousRenderSize.Should().Be(new Extent2D(1280, 720));
    }

    [Fact]
    public void ACutThatKeepsTheCamerasFrameRefreshesEveryFaceOfTheMaps()
    {
        var history = new FrameHistory(StillRule.Window);
        Draw(history: history, snapshot: Snapshot(cuts: 1, frameId: 7));

        FrameHistory.PendingFrame pending = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(cuts: 2, frameId: 7),
            outputSize: Output,
            renderSize: Output
        );

        pending
            .RefreshesEveryFace.Should()
            .BeTrue("the eye jumped inside the camera's frame, and every map is captured at the eye");
        pending.CutsTheCamera.Should().BeTrue("the maps' last captures show the place that the camera left");
    }

    [Fact]
    public void AHandOffIntoAFrameUnderTheLastOneResetsNoHistoryAndLeavesTheMapsToTheChain()
    {
        var history = new FrameHistory(StillRule.Window);
        Draw(history: history, snapshot: Snapshot(cuts: 1, frameId: Surface));

        FrameHistory.PendingFrame pending = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(cuts: 1, frameId: Shuttle, parents: [SurfaceAboveTheShuttle(Quaternion.Identity)]),
            outputSize: Output,
            renderSize: Output
        );

        pending.Reset.Should().BeFalse("a hand-off changes the coordinates, not the world (issue #237)");
        pending
            .KeepsTheLastAxes.Should()
            .BeTrue("the shuttle has the surface's axes, so the new camera's map takes the old one without a refresh");
        pending
            .RefreshesEveryFace.Should()
            .BeFalse("the chain's Keeps refreshes the maps whose frames changed, and a doorway hides no extra cost");
    }

    [Fact]
    public void AHandOffBetweenChainsThatShareNoFrameResetsEveryHistory()
    {
        var history = new FrameHistory(StillRule.Window);
        Draw(history: history, snapshot: Snapshot(cuts: 1, frameId: Surface));

        FrameHistory.PendingFrame pending = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(
                cuts: 1,
                frameId: Shuttle,
                parents: [new DrawnChainFrame(FrameId: 2, Axes: Quaternion.Identity, Origin: Double3.Zero)]
            ),
            outputSize: Output,
            renderSize: Output
        );

        pending.Reset.Should().BeTrue("no frame relates the two eyes");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AcrossAHandOffTheLastEyeComesThroughTheFrameThatBothChainsHold(bool boarding)
    {
        var history = new FrameHistory(StillRule.Window);
        RenderSnapshot inSurface = Snapshot(
            origin: boarding ? EyeInSurface : EyeInSurface - new Double3(0.1, 0, 0),
            frameId: Surface
        );
        RenderSnapshot inShuttle = Snapshot(
            origin: EyeInShuttle,
            frameId: Shuttle,
            parents: [SurfaceAboveTheShuttle(Quaternion.Identity)]
        );
        (RenderSnapshot left, RenderSnapshot entered) = boarding ? (inSurface, inShuttle) : (inShuttle, inSurface);
        DrawThroughTheBatch(history, left);
        FrameHistory.PendingFrame pending = BeginThroughTheBatch(history, entered);

        PreviousView previous = pending.PreviousViewOf(CameraOf(entered));

        // Either way, the eye walked 0.05 m along -x, so the last eye stands 0.05 m along x from this one.
        Vector3 expected = new(0.05f, 0, 0);
        Vector3.Distance(previous.Eye, expected).Should().BeLessThan(1e-6f, $"the last eye is {previous.Eye}");
        previous.Turn.Should().Be(Quaternion.Identity, "the shuttle has the surface's axes");
    }

    /// <summary>
    /// A hand-off into a shuttle turned a quarter about y in the surface, whose origin lies 6,371 km from the eye. A hand-off
    /// changes the coordinates and not the world, whatever the turn of the axes, so it resets no history (#241). The last
    /// eye comes through the surface to a millimeter, and the last camera and the placements turn with the axes. The old
    /// camera's map lies in the surface's axes, so the new camera's map cannot take it.
    /// </summary>
    [Fact]
    public void AHandOffIntoAxesTurnedAQuarterResetsNoHistoryAndTheLastEyeComesToAMillimeter()
    {
        var history = new FrameHistory(StillRule.Window);
        FrameHistory.PendingFrame first = BeginThroughTheBatch(
            history,
            Snapshot(origin: EyeInSurface, frameId: Surface)
        );
        first.Place(
            Placement(slot: 3) with
            {
                Row0 = new(x: 1, y: 0, z: 0, w: 2),
                Row1 = new(x: 0, y: 1, z: 0, w: 1e4f),
            }
        );
        history.Drew(first);
        var quarter = DQuaternion.FromAxisAngle(new Double3(0, 1, 0), Math.PI / 2);
        RenderSnapshot inShuttle = Snapshot(
            origin: EyeInShuttle,
            frameId: Shuttle,
            parents: [SurfaceAboveTheShuttle(quarter)]
        );

        FrameHistory.PendingFrame pending = BeginThroughTheBatch(history, inShuttle);
        PreviousView previous = pending.PreviousViewOf(CameraOf(inShuttle));

        pending.Reset.Should().BeFalse("a hand-off changes the coordinates, not the world, at any turn of the axes");
        pending.KeepsTheLastAxes.Should().BeFalse("the old camera's map lies in the surface's axes");
        // The eye walked 0.05 m along the surface's -x, which the quarter turn makes the shuttle's +z.
        var expected = quarter.Rotate(new Double3(0.05, 0, 0)).ToVector3();
        Vector3.Distance(previous.Eye, expected).Should().BeLessThan(1e-3f, $"the last eye is {previous.Eye}");
        Vector3
            .Distance(Vector3.Transform(Vector3.UnitX, previous.Rotation), quarter.Rotate(Vector3.UnitX))
            .Should()
            .BeLessThan(1e-6f, "the last camera looked along the surface's axes");
        pending.PreviousPlacements.Length.Should().Be(1, "the placements continue across the hand-off");
        KeptPlacement turned = pending.PreviousPlacements[0];
        new Vector3(turned.Row0.W, turned.Row1.W, turned.Row2.W)
            .Should()
            .Match<Vector3>(
                v => Vector3.Distance(v, quarter.Rotate(new Double3(2, 1e4, 0)).ToVector3()) < 1e-3f,
                "its place turns with the axes"
            );
    }

    /// <summary>
    /// A hand-off into a shuttle turned 8 µrad about x in the surface.
    /// The surface's origin lies 6,371 km from the eye, so the turn moves it by 51 m, and the last eye comes through it to
    /// 1 mm. The surface's origin is turned in doubles, as the snapshot builder turns it, and the history turns it by the
    /// float axes of the chain. The last camera and the placements turn with the axes.
    /// </summary>
    [Fact]
    public void AcrossAHandOffIntoAxesTurnedUnderTheToleranceTheLastEyeComesToAMillimeter()
    {
        var history = new FrameHistory(StillRule.Window);
        RenderSnapshot inSurface = Snapshot(origin: EyeInSurface, frameId: Surface);
        FrameHistory.PendingFrame first = BeginThroughTheBatch(history, inSurface);
        first.Place(
            Placement(slot: 3) with
            {
                Row0 = new(x: 1, y: 0, z: 0, w: 2),
                Row1 = new(x: 0, y: 1, z: 0, w: 1e4f),
            }
        );
        history.Drew(first);
        var exact = DQuaternion.FromAxisAngle(new Double3(1, 0, 0), 8e-6);
        var axes = exact.ToQuaternion();
        RenderSnapshot inShuttle = Snapshot(
            origin: EyeInShuttle,
            frameId: Shuttle,
            parents:
            [
                new DrawnChainFrame(
                    FrameId: Surface,
                    Axes: axes,
                    Origin: -exact.Rotate(new Double3(9.95, 6_371_002.45, 0))
                ),
            ]
        );
        FrameHistory.PendingFrame pending = BeginThroughTheBatch(history, inShuttle);

        PreviousView previous = pending.PreviousViewOf(CameraOf(inShuttle));

        pending.Reset.Should().BeFalse("a hand-off changes the coordinates, not the world");
        pending
            .KeepsTheLastAxes.Should()
            .BeTrue("a turn of 8 µrad moves a face of the map by less than a texel, so the map can take the old one");
        var expected = exact.Rotate(new Double3(0.05, 0, 0)).ToVector3();
        Vector3.Distance(previous.Eye, expected).Should().BeLessThan(1e-3f, $"the last eye is {previous.Eye}");
        previous.Turn.Should().Be(axes);
        previous.Rotation.Should().Be(axes, "the last camera looked along the surface's axes");
        // The placement stood 10 km along the surface's y from the last eye: the turn about x moves it 8 cm along z.
        KeptPlacement turned = pending.PreviousPlacements[0];
        new Vector3(turned.Row0.W, turned.Row1.W, turned.Row2.W)
            .Should()
            .Match<Vector3>(
                v => Vector3.Distance(v, exact.Rotate(new Double3(2, 1e4, 0)).ToVector3()) < 1e-3f,
                "its place turns with the axes"
            );
    }

    /// <summary>
    /// Begins a draw of <paramref name="snapshot"/> and writes its camera and its chain above the camera's frame, as the
    /// batch does at an alpha of 1.
    /// </summary>
    private static FrameHistory.PendingFrame BeginThroughTheBatch(FrameHistory history, RenderSnapshot snapshot)
    {
        FrameHistory.PendingFrame pending = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: snapshot,
            outputSize: Output,
            renderSize: Output
        );
        DrawnChainFrame[] parents =
        [
            .. snapshot.Chain.Skip(1).Select(frame => new DrawnChainFrame(frame.FrameId, frame.Rotation, frame.Origin)),
        ];
        pending.Write(CameraOf(snapshot), parents);
        return pending;
    }

    private static void DrawThroughTheBatch(FrameHistory history, RenderSnapshot snapshot) =>
        history.Drew(BeginThroughTheBatch(history, snapshot));

    [Fact]
    public void ASwitchToACameraInAnotherFrameRefreshesEveryFaceOfTheMaps()
    {
        var history = new FrameHistory(StillRule.Window);
        Draw(history: history, snapshot: Snapshot(cuts: 1, frameId: 7));

        FrameHistory.PendingFrame pending = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(cuts: 2, frameId: 8),
            outputSize: Output,
            renderSize: Output
        );

        pending.RefreshesEveryFace.Should().BeTrue("a different camera jumps the eye even across a frame boundary");
    }

    [Fact]
    public void ADrawAtAnotherOutputSizeResetsTheHistoriesButKeepsTheMaps()
    {
        var history = new FrameHistory(StillRule.Window);
        Draw(history: history, snapshot: Snapshot());

        FrameHistory.PendingFrame pending = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(),
            outputSize: new(1920, 1080),
            renderSize: new(1920, 1080)
        );

        pending.Reset.Should().BeTrue();
        pending.RefreshesEveryFace.Should().BeFalse("a new output size does not move the eye, so the maps stay right");
    }

    [Fact]
    public void ADrawThatContinuesTheLastOneKeepsTheMaps()
    {
        var history = new FrameHistory(StillRule.Window);
        Draw(history: history, snapshot: Snapshot());

        FrameHistory.PendingFrame pending = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(),
            outputSize: Output,
            renderSize: Output
        );

        pending.RefreshesEveryFace.Should().BeFalse();
    }

    [Fact]
    public void AfterTheCamerasFrameChangesThePreviousRenderSizeIsStillTheLastDrawnFramesSize()
    {
        // Reset readers still need the previous images' actual extent for their resource accesses.
        var history = new FrameHistory(StillRule.Window);
        Draw(history: history, snapshot: Snapshot(frameId: 7), renderSize: new(1280, 720));

        FrameHistory.PendingFrame pending = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(frameId: 8),
            outputSize: Output,
            renderSize: new(960, 540)
        );

        pending.Reset.Should().BeTrue("a frame handoff invalidates motion in the previous frame's coordinates");
        pending.PreviousRenderSize.Should().Be(new Extent2D(1280, 720));
    }

    [Fact]
    public void TheDrawIndexCountsTheDrawnFramesSinceTheLastReset()
    {
        var history = new FrameHistory(StillRule.Window);
        Draw(history: history, snapshot: Snapshot(cuts: 1));
        Draw(history: history, snapshot: Snapshot(cuts: 1));
        Draw(history: history, snapshot: Snapshot(cuts: 2));
        Draw(history: history, snapshot: Snapshot(cuts: 2));

        FrameHistory.PendingFrame pending = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(cuts: 2),
            outputSize: Output,
            renderSize: Output
        );

        pending.DrawIndex.Should().Be(2, "the third draw reset, and two draws followed it");
        pending.DrawnFrames.Should().Be(4);
    }

    [Fact]
    public void ANoiseSeedMovesTheNoiseIndexAndKeepsTheResetsAndTheCatchUpDraws()
    {
        var unseeded = new FrameHistory(StillRule.Window);
        var seeded = new FrameHistory(StillRule.Window, noiseSeed: 37);
        long[] cuts = [1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2, 2, 2];

        var plain = cuts.Select(cut => Draw(history: unseeded, snapshot: Snapshot(cuts: cut))).Select(Of).ToList();
        var moved = cuts.Select(cut => Draw(history: seeded, snapshot: Snapshot(cuts: cut))).Select(Of).ToList();

        moved
            .Select(draw => (draw.Reset, draw.DrawIndex, draw.Cost, draw.Spread))
            .Should()
            .Equal(
                plain.Select(draw => (draw.Reset, draw.DrawIndex, draw.Cost, draw.Spread)),
                "the seed moves only the random draws, never the histories' resets and lengths"
            );
        plain
            .Select(draw => (long)draw.NoiseIndex)
            .Should()
            .Equal(
                plain.Select(draw => draw.DrawIndex),
                "seed 0 draws the noise of the draw index, as before the seed"
            );
        moved
            .Select(draw => (long)draw.NoiseIndex)
            .Should()
            .Equal(moved.Select(draw => draw.DrawIndex + 37), "seed 37 draws the noise 37 draws later");

        static (bool Reset, long DrawIndex, DrawCost Cost, int Spread, uint NoiseIndex) Of(
            FrameHistory.PendingFrame pending
        ) => (pending.Reset, pending.DrawIndex, pending.Cost, pending.SurfaceShareSpread, pending.NoiseIndex);
    }

    [Fact]
    public void ANoiseSeedJittersEachDrawAsTheDrawThatManyDrawsLaterWithoutASeed()
    {
        var unseeded = new FrameHistory(StillRule.Window);
        var seeded = new FrameHistory(StillRule.Window, noiseSeed: 3);

        Vector2[] plain =
        [
            .. Enumerable.Range(0, 13).Select(_ => Draw(history: unseeded, snapshot: Snapshot()).Jitter),
        ];
        Vector2[] moved = [.. Enumerable.Range(0, 10).Select(_ => Draw(history: seeded, snapshot: Snapshot()).Jitter)];

        moved.Should().Equal(plain[3..], "the jitter's phase is a random draw, which the seed moves");
    }

    [Fact]
    public void TheSurfaceSharesSpreadGrowsByOneInEachDrawAfterTheResetUpToTheJittersPhaseCount()
    {
        var history = new FrameHistory(StillRule.Window);

        int[] spreads =
        [
            .. Enumerable.Range(0, 11).Select(_ => Draw(history: history, snapshot: Snapshot()).SurfaceShareSpread),
        ];

        spreads
            .Should()
            .Equal(
                [1, 2, 3, 4, 5, 6, 7, 8, 8, 8, 8],
                "the jitter has 8 phases where the render size is the output size"
            );
    }

    [Fact]
    public void ACameraCutStartsTheSurfaceSharesSpreadAgainAtOne()
    {
        var history = new FrameHistory(StillRule.Window);
        for (int draw = 0; draw < 5; draw++)
            Draw(history: history, snapshot: Snapshot(cuts: 1));

        FrameHistory.PendingFrame cut = Draw(history: history, snapshot: Snapshot(cuts: 2));

        cut.SurfaceShareSpread.Should().Be(1, "the cut resets every history");
    }

    [Fact]
    public void TheSurfaceSharesSpreadStopsAtThePhaseCountOfTheDrawsRenderSize()
    {
        var history = new FrameHistory(StillRule.Window);
        var twoThirds = new Extent2D(853, 480);

        int[] spreads =
        [
            .. Enumerable
                .Range(0, 30)
                .Select(_ => Draw(history: history, snapshot: Snapshot(), renderSize: twoThirds).SurfaceShareSpread),
        ];

        spreads.Max().Should().Be(18, "a render width of 853 of 1280 gives 8 · (1280 / 853)² phases");
    }

    [Fact]
    public void TheDrawsOfTheCatchUpLengthAfterAResetAreCatchUpDraws()
    {
        var history = new FrameHistory(StillRule.Window);
        var costs = new List<DrawCost>();

        for (int draw = 0; draw < FrameHistory.CatchUpDraws; draw++)
            costs.Add(Draw(history: history, snapshot: Snapshot()).Cost);

        costs
            .Should()
            .AllBeEquivalentTo(DrawCost.CatchUp, "their young histories trace an own ray at nearly every pixel");
    }

    [Fact]
    public void TheDrawAfterTheCatchUpLengthIsAnOrdinaryDraw()
    {
        var history = new FrameHistory(StillRule.Window);
        for (int draw = 0; draw < FrameHistory.CatchUpDraws; draw++)
            Draw(history: history, snapshot: Snapshot());

        Draw(history: history, snapshot: Snapshot()).Cost.Should().Be(DrawCost.Ordinary);
    }

    [Fact]
    public void ACameraCutMakesTheNextDrawACatchUpDrawAgain()
    {
        var history = new FrameHistory(StillRule.Window);
        for (int draw = 0; draw < 20; draw++)
            Draw(history: history, snapshot: Snapshot(cuts: 1));

        Draw(history: history, snapshot: Snapshot(cuts: 2)).Cost.Should().Be(DrawCost.CatchUp);
    }

    [Fact]
    public void TheCostOfTheNextDrawIsTheCostThatItsBeginDerives()
    {
        var history = new FrameHistory(StillRule.Window);
        var told = new List<DrawCost>();
        var derived = new List<DrawCost>();
        // A start, a cut at draw 12 and a change of the output size at draw 30.
        for (int draw = 0; draw < 40; draw++)
        {
            RenderSnapshot snapshot = Snapshot(cuts: draw < 12 ? 1 : 2);
            Extent2D output = draw < 30 ? Output : new(1920, 1080);
            told.Add(
                history.CostOf(snapshot: snapshot, step: FrameHistoryTesting.FilmStep, draw: 0, outputSize: output)
            );
            derived.Add(Draw(history: history, snapshot: snapshot, output: output).Cost);
        }

        told.Should().Equal(derived);
        told.Count(cost => cost == DrawCost.CatchUp).Should().Be(3 * FrameHistory.CatchUpDraws);
    }

    [Fact]
    public void TheCatchUpLengthIsTheHistoryLengthBelowWhichThePlanTracesAnOwnRay()
    {
        string sampleAge = File.ReadAllText(
            Path.Combine(Gpu.RepositoryRoot, "src", "Tertius.Rendering", "Shaders", "sample_age.glsl")
        );

        Match length = Regex.Match(sampleAge, @"const\s+float\s+FullRateFrames\s*=\s*([0-9.]+)");

        length.Success.Should().BeTrue("sample_age.glsl declares the plan's own-ray length (t58-aqrg: one store)");
        float.Parse(length.Groups[1].Value, CultureInfo.InvariantCulture).Should().Be(FrameHistory.CatchUpDraws);
    }

    [Fact]
    public void ADrawThatThrowsBeforeDrewDoesNotConsumeItsCut()
    {
        var history = new FrameHistory(StillRule.Window);
        Draw(history: history, snapshot: Snapshot(cuts: 1));
        history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(cuts: 2),
            outputSize: Output,
            renderSize: Output
        );

        FrameHistory.PendingFrame again = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(cuts: 2),
            outputSize: Output,
            renderSize: Output
        );

        again.Reset.Should().BeTrue("the draw that threw never committed the count of 2");
    }

    [Fact]
    public void ADrawThatThrowsBeforeDrewLeavesTheDrawIndexAndTheParityAsTheyWere()
    {
        var history = new FrameHistory(StillRule.Window);
        Draw(history: history, snapshot: Snapshot());
        FrameHistory.PendingFrame thrown = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(),
            outputSize: Output,
            renderSize: Output
        );
        thrown.Write(CameraOf(Snapshot()));
        int thrownParity = thrown.Parity;

        FrameHistory.PendingFrame again = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(),
            outputSize: Output,
            renderSize: Output
        );

        again.DrawIndex.Should().Be(1);
        again.DrawnFrames.Should().Be(1);
        again.Parity.Should().Be(thrownParity, "the next draw writes the images that the draw which threw wrote");
    }

    [Fact]
    public void ACommitOfADrawWhoseBatchWroteNoCameraThrowsAndCommitsNothing()
    {
        var history = new FrameHistory(StillRule.Window);
        Draw(history: history, snapshot: Snapshot(cuts: 1));
        FrameHistory.PendingFrame pending = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(cuts: 2),
            outputSize: Output,
            renderSize: Output
        );

        FluentActions.Invoking(() => history.Drew(pending)).Should().Throw<InvalidOperationException>();

        history.DrawnFrames.Should().Be(1);
        history
            .Begin(
                step: FrameHistoryTesting.FilmStep,
                draw: 0,
                snapshot: Snapshot(cuts: 2),
                outputSize: Output,
                renderSize: Output
            )
            .Reset.Should()
            .BeTrue("the commit that threw kept the count of 1 cut");
    }

    [Fact]
    public void TheCountOfDrawnFramesGrowsOnlyWithACommittedDraw()
    {
        var history = new FrameHistory(StillRule.Window);
        Draw(history: history, snapshot: Snapshot());
        Draw(history: history, snapshot: Snapshot());
        history
            .Begin(
                step: FrameHistoryTesting.FilmStep,
                draw: 0,
                snapshot: Snapshot(),
                outputSize: Output,
                renderSize: Output
            )
            .Write(CameraOf(Snapshot()));

        history.DrawnFrames.Should().Be(2, "the third draw threw before Drew");
    }

    [Fact]
    public void ACommittedDrawKeepsTheParityOfTheImagesThatItWrote()
    {
        var history = new FrameHistory(StillRule.Window);
        Draw(history: history, snapshot: Snapshot());

        FrameHistory.PendingFrame drawn = Draw(history: history, snapshot: Snapshot());

        drawn.Parity.Should().Be(1, "a read of the draw's images after its commit finds the ones that it wrote");
    }

    [Fact]
    public void ADrawThatThrowsBeforeDrewLeavesThePlacementHistoryAsItWas()
    {
        var history = new FrameHistory(StillRule.Window);
        FrameHistory.PendingFrame first = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(),
            outputSize: Output,
            renderSize: Output
        );
        first.Write(CameraOf(Snapshot()));
        first.Place(Placement(slot: 3));
        history.Drew(first);
        FrameHistory.PendingFrame thrown = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(),
            outputSize: Output,
            renderSize: Output
        );
        thrown.Place(Placement(slot: 5));

        FrameHistory.PendingFrame again = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(),
            outputSize: Output,
            renderSize: Output
        );

        again.PreviousPlacements.ToArray().Select(p => p.Key.Entity.Index).Should().Equal(3u);
    }

    [Fact]
    public void TheParityAlternatesWithEachDrawnFrame()
    {
        var history = new FrameHistory(StillRule.Window);
        int firstParity = Draw(history: history, snapshot: Snapshot()).Parity;

        FrameHistory.PendingFrame second = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(),
            outputSize: Output,
            renderSize: Output
        );

        second.Parity.Should().Be(1 - firstParity);
    }

    [Fact]
    public void ThePreviousEyeAfterAStepOfTenKilometersFarFromTheFramesOriginIsExactToAMillimeter()
    {
        var history = new FrameHistory(StillRule.Window);
        var start = new Double3(6.4e6, 0, 0);
        RenderSnapshot before = Snapshot(origin: start);
        FrameHistory.PendingFrame first = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: before,
            outputSize: Output,
            renderSize: Output
        );
        first.Write(CameraOf(before, offset: new(0.25f, 0, 0)));
        history.Drew(first);
        RenderSnapshot after = Snapshot(origin: start + new Double3(10_000.0004, 0, 0));
        FrameHistory.PendingFrame pending = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: after,
            outputSize: Output,
            renderSize: Output
        );

        PreviousView previous = pending.PreviousViewOf(CameraOf(after, offset: new(0.25f, 0, 0)));

        previous.Eye.X.Should().BeApproximately(-10_000.0004f, 1e-3f);
        previous.Eye.Y.Should().Be(0);
        previous.Eye.Z.Should().Be(0);
    }

    [Fact]
    public void AResetByTheOutputSizeKeepsThePreviousCamera()
    {
        var history = new FrameHistory(StillRule.Window);
        RenderSnapshot before = Snapshot();
        FrameHistory.PendingFrame first = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: before,
            outputSize: Output,
            renderSize: Output
        );
        first.Write(CameraOf(before, offset: new(0, 2, 0)));
        history.Drew(first);
        FrameHistory.PendingFrame pending = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(),
            outputSize: new(1920, 1080),
            renderSize: new(1920, 1080)
        );

        PreviousView previous = pending.PreviousViewOf(CameraOf(Snapshot()));

        previous.Eye.Should().Be(new Vector3(0, 2, 0), "the motion vectors stay exact across a reset");
    }

    [Fact]
    public void ADrawInAnotherFrameOfTheCameraContinuesNoPreviousCameraOrPlacement()
    {
        var history = new FrameHistory(StillRule.Window);
        FrameHistory.PendingFrame first = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(frameId: 7),
            outputSize: Output,
            renderSize: Output
        );
        first.Write(CameraOf(Snapshot(frameId: 7), offset: new(0, 2, 0)));
        first.Place(Placement(slot: 3));
        history.Drew(first);
        RenderSnapshot elsewhere = Snapshot(cuts: 2, frameId: 9);
        FrameHistory.PendingFrame pending = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: elsewhere,
            outputSize: Output,
            renderSize: Output
        );

        PreviousView previous = pending.PreviousViewOf(CameraOf(elsewhere));

        previous.Eye.Should().Be(Vector3.Zero, "a position in another frame's axes means nothing in this one's");
        pending.PreviousPlacements.Length.Should().Be(0);
    }

    [Fact]
    public void TheFirstDrawSeesItsOwnCameraAsThePreviousOne()
    {
        var history = new FrameHistory(StillRule.Window);
        RenderSnapshot snapshot = Snapshot();
        FrameHistory.PendingFrame pending = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: snapshot,
            outputSize: Output,
            renderSize: Output
        );
        DrawnCamera camera = CameraOf(snapshot) with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.3f) };

        PreviousView previous = pending.PreviousViewOf(camera);

        previous
            .Should()
            .Be(
                new PreviousView(
                    Eye: Vector3.Zero,
                    Rotation: camera.Rotation,
                    TanHalfX: camera.TanHalfX,
                    TanHalfY: camera.TanHalfY,
                    RootRotation: camera.RootRotation,
                    Turn: Quaternion.Identity,
                    RenderSize: Output
                )
            );
    }

    [Fact]
    public void ThePreviousCameraIsTheDrawnFramesCamera()
    {
        var history = new FrameHistory(StillRule.Window);
        RenderSnapshot before = Snapshot();
        FrameHistory.PendingFrame first = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: before,
            outputSize: Output,
            renderSize: new(640, 360)
        );
        DrawnCamera drawn = CameraOf(before) with
        {
            Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.3f),
            TanHalfX = 2f,
            TanHalfY = 1f,
            RootRotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.1f),
        };
        first.Write(drawn);
        history.Drew(first);
        FrameHistory.PendingFrame pending = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(),
            outputSize: Output,
            renderSize: Output
        );

        PreviousView previous = pending.PreviousViewOf(CameraOf(Snapshot()));

        previous
            .Should()
            .Be(
                new PreviousView(
                    Eye: Vector3.Zero,
                    Rotation: drawn.Rotation,
                    TanHalfX: 2f,
                    TanHalfY: 1f,
                    RootRotation: drawn.RootRotation,
                    Turn: Quaternion.Identity,
                    RenderSize: new(640, 360)
                )
            );
    }

    [Fact]
    public void TheRecordKeepsItsInvariantsThroughDrawsResetsAndDrawsThatThrow()
    {
        var history = new FrameHistory(StillRule.Window);
        Draw(history: history, snapshot: Snapshot(cuts: 1));
        history
            .Begin(
                step: FrameHistoryTesting.FilmStep,
                draw: 0,
                snapshot: Snapshot(cuts: 2),
                outputSize: Output,
                renderSize: Output
            )
            .Place(Placement(slot: 1));
        FrameHistory.PendingFrame pending = history.Begin(
            step: FrameHistoryTesting.FilmStep,
            draw: 0,
            snapshot: Snapshot(cuts: 2),
            outputSize: Output,
            renderSize: Output
        );
        pending.Write(CameraOf(Snapshot(cuts: 2)));
        pending.Place(Placement(slot: 1));
        pending.Place(Placement(slot: 4));
        history.Drew(pending);

        history.Invoking(h => h.AssertInvariants()).Should().NotThrow();
    }

    private static KeptPlacement Placement(uint slot) =>
        new(
            Key: new(Entity: new(Index: slot, Generation: 1), Part: 0),
            Row0: Vector4.UnitX,
            Row1: Vector4.UnitY,
            Row2: Vector4.UnitZ,
            Mesh: 0,
            Copy: null
        );
}
