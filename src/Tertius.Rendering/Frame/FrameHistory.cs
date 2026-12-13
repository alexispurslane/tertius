using System.Numerics;
using System.Runtime.InteropServices;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// The cost kind of a draw, which the render scale's controller fits a cost model to and requests a scale for
/// (ter-bcwr). The frame history derives it from the draw index since the last reset (<see cref="FrameHistory.CostOf"/>).
/// </summary>
internal enum DrawCost
{
    /// <summary>A draw whose histories are old enough to share the block's rays.</summary>
    Ordinary,

    /// <summary>
    /// One of the first <see cref="FrameHistory.CatchUpDraws"/> draws after a reset: its young histories trace an own ray
    /// at nearly every pixel, so it costs more per unit of render area.
    /// </summary>
    CatchUp,
}

/// <summary>
/// The identity of an instance from frame to frame: its entity and its render part
/// (https://github.com/alexispurslane/tertius/wiki/temporal-renderer, "The key of an object").
/// </summary>
internal readonly record struct PlacementKey(Entity Entity, ushort Part)
{
    /// <summary>
    /// The key's place in the order of the snapshot's instances: by slot, then by part. The generation takes no part,
    /// because one slot holds one entity at a time.
    /// </summary>
    public ulong Order => ((ulong)Entity.Index << 16) | Part;
}

/// <summary>
/// Where a drawn frame wrote an instance's deformed copy: its first vertex in the kept positions. The copy's vertex count
/// is its static mesh's, which <see cref="KeptPlacement.Mesh"/> names.
/// </summary>
internal readonly record struct KeptCopy(int FirstVertex);

/// <summary>
/// One placed instance of a drawn frame, as the placement history keeps it (https://github.com/alexispurslane/tertius/wiki/temporal-renderer, "The
/// placement history").
/// </summary>
/// <param name="Row0">The first row of the 3 × 4 model matrix that the frame drew, relative to that frame's eye.</param>
/// <param name="Mesh">The static mesh of the instance's frame mesh.</param>
/// <param name="Copy">Where the frame kept the instance's deformed copy, or null when it drew the static mesh.</param>
internal readonly record struct KeptPlacement(
    PlacementKey Key,
    Vector4 Row0,
    Vector4 Row1,
    Vector4 Row2,
    int Mesh,
    KeptCopy? Copy
);

/// <summary>
/// Which headless draws are stills, and how many warm-up draws a still takes (https://github.com/alexispurslane/tertius/wiki/temporal-renderer, decision 32):
/// the input of <see cref="FrameHistory"/>'s still rule.
/// </summary>
/// <param name="Headless">Whether the renderer draws headless: a window never draws a still.</param>
/// <param name="WarmUpDraws">The warm-up draws before a still's shown draw.</param>
internal readonly record struct StillRule(bool Headless, int WarmUpDraws)
{
    /// <summary>A window's rule: no draw is a still.</summary>
    public static StillRule Window => new(Headless: false, WarmUpDraws: 0);

    /// <summary>
    /// The rule of a renderer of <paramref name="options"/> (section 10, "The still rule"): <see
    /// cref="RendererOptions.WarmUpFrames"/> warm-up draws under <see cref="ScreenTrace"/>, <see cref="Fsr3Upscaling"/> or
    /// <see cref="RendererOptions.ScreenProbes"/>, whose histories hold more than one frame. Without all three, no history
    /// holds more than one frame, so a still takes 1 warm-up draw under <see cref="AutoExposure"/>, so that the exposure
    /// has a draw to adapt in, and else 0. Under both kinds, at least 1.
    /// </summary>
    public static StillRule For(RendererOptions options, bool headless)
    {
        bool manyFrames =
            options.ScreenTrace is ScreenTrace || options.Upscaling is Fsr3Upscaling || options.ScreenProbes;
        int histories = manyFrames ? options.WarmUpFrames : 0;
        int exposure = options.Exposure is AutoExposure ? 1 : 0;
        return new(Headless: headless, WarmUpDraws: Math.Max(histories, exposure));
    }
}

/// <summary>The camera of a drawn frame, as the batch interpolated it, which the next frame's motion vectors need.</summary>
/// <param name="EyeInFrame">The eye's position in the camera's semantic frame, in m: the render origin plus the eye's offset.</param>
/// <param name="FrameId">The id of the camera's frame, <see cref="RenderSnapshot.OriginFrameId"/>.</param>
/// <param name="Rotation">The camera's axes in the axes of its frame.</param>
/// <param name="TanHalfX">tan of the horizontal half field of view, with no jitter.</param>
/// <param name="TanHalfY">tan of the vertical half field of view, with no jitter.</param>
/// <param name="RootRotation">The axes of the root of the camera's frame tree in the axes of the camera's frame.</param>
internal readonly record struct DrawnCamera(
    Double3 EyeInFrame,
    long FrameId,
    Quaternion Rotation,
    float TanHalfX,
    float TanHalfY,
    Quaternion RootRotation
);

/// <summary>
/// A frame of a drawn camera's chain above the camera's own frame, as the batch interpolated it. The next draw relates its
/// eye to this draw's through the nearest frame that both chains hold, when the camera's frame changed between them.
/// </summary>
/// <param name="FrameId">The frame's id, <see cref="RenderChainFrame.FrameId"/>.</param>
/// <param name="Axes">The frame's axes in the axes of the camera's frame.</param>
/// <param name="Origin">The frame's origin relative to the drawn eye, in the axes of the camera's frame, in m.</param>
internal readonly record struct DrawnChainFrame(long FrameId, DQuaternion Axes, Double3 Origin);

/// <summary>The last drawn frame's camera relative to this draw's eye, which the frame constants hold.</summary>
/// <param name="Eye">Where the last frame's eye was, relative to this draw's eye, in m, in the axes of the camera's frame.</param>
/// <param name="Rotation">The last camera's axes in the axes of this draw's camera's frame.</param>
/// <param name="RootRotation">The axes of the root of the last camera's frame tree in the axes of this draw's camera's frame.</param>
/// <param name="RenderSize">The last frame's render size, the size of every history that it wrote.</param>
/// <param name="Turn">
/// The turn from the axes of the last camera's frame into the axes of this one's: the identity while the camera stays in
/// its frame, and across a hand-off the turn of the shared frame's axes, of any size. The last camera and the placement
/// history take it on the CPU, and the passes take it for the directions and places that their histories and the probes'
/// cache keep in the last camera's frame's axes (#241).
/// </param>
internal readonly record struct PreviousView(
    Vector3 Eye,
    Quaternion Rotation,
    float TanHalfX,
    float TanHalfY,
    Quaternion RootRotation,
    Extent2D RenderSize,
    Quaternion Turn
);

/// <summary>A drawn frame, as the history records it.</summary>
internal readonly record struct DrawnFrame(
    DrawnCamera Camera,
    Extent2D RenderSize,
    Extent2D OutputSize,
    long CameraCuts
);

/// <summary>
/// The record of the last drawn frame, and the rules that relate each draw to it (https://github.com/alexispurslane/tertius/wiki/temporal-renderer, "The
/// frame history"). DrawsOf gives the draws of a snapshot at a clock step: 1, or for a headless still also its warm-up
/// draws. Begin derives one draw's pending state: whether it resets every history, its draw index since the last reset,
/// its exposure step, whether it refreshes every face of every map, the parity of the images that alternate, and the record
/// relative to this draw's eye. The batch writes the draw's camera and placements into the pending state.
/// Drew commits it after the submission. A draw that throws before Drew leaves the record, the count of drawn frames and
/// so every parity as they were. No other owner keeps a copy of these values.
/// </summary>
/// <remarks>
/// Invariants, checked by <see cref="AssertInvariants"/>:
/// <list type="bullet">
/// <item>A record exists exactly when at least one frame was drawn.</item>
/// <item>The draw index of the last drawn frame is below the count of drawn frames.</item>
/// <item>The keys of the placement history, and of the pending placements, rise strictly.</item>
/// </list>
/// </remarks>
/// <example>
/// One draw, as the renderer runs it:
/// <code>
/// for (int draw = 0; draw &lt; history.DrawsOf(step); draw++)
/// PendingFrame pending = history.Begin(snapshot, step, draw, outputSize, renderSize);
/// batcher.Prepare(..., frame: pending, ...);   // writes the camera and the placements
/// graph.Record(context);                       // the passes read pending.Reset and pending.Parity
/// output.SubmitAndPresent(frame);
/// history.Drew(pending);
/// </code>
/// </example>
internal sealed class FrameHistory
{
    /// <summary>
    /// The shortest clock step, in s, after which a headless draw is a still (https://github.com/alexispurslane/tertius/wiki/auto-exposure, "A headless still
    /// after a long step"). It is 5.4 ticks at 60 Hz, so that no step of whole ticks lies on it.
    /// </summary>
    public const float MeteringStepSeconds = 0.09f;

    private readonly StillRule rule;
    private readonly uint noiseSeed;
    private readonly PendingFrame pending;
    private List<KeptPlacement> drawnPlacements = [];
    private List<DrawnChainFrame> drawnParents = [];
    private DrawnFrame? drawn;
    private long lastDrawIndex;

    // The pending state of the draw that the last Begin armed, which only Begin, Drew and the pending frame's own writes
    // change.
    private Derivation derived;
    private List<KeptPlacement> pendingPlacements = [];
    private List<DrawnChainFrame> pendingParents = [];
    private DrawnCamera? pendingCamera;

    // The placement history turned into the axes of this draw's camera's frame, after a hand-off whose axes turn. It serves
    // while placementsTurned is set, and the record serves as it is otherwise.
    private readonly List<KeptPlacement> turnedPlacements = [];
    private bool placementsTurned;
    private bool armed;

    /// <summary>
    /// A history under <paramref name="rule"/>, whose draws take the noise of their draw index plus
    /// <paramref name="noiseSeed"/> (<see cref="PendingFrame.NoiseIndex"/>).
    /// </summary>
    public FrameHistory(StillRule rule, uint noiseSeed = 0)
    {
        Contract.Requires(rule.WarmUpDraws >= 0);
        this.rule = rule;
        this.noiseSeed = noiseSeed;
        pending = new(this);
    }

    /// <summary>
    /// The frames drawn so far: the number of the frame that the renderer draws next. Each owner of two images that
    /// alternate takes its parity from it, through <see cref="PendingFrame.Parity"/>.
    /// </summary>
    public long DrawnFrames { get; private set; }

    /// <summary>The placement history: the last drawn frame's placed instances, keys rising.</summary>
    internal ReadOnlySpan<KeptPlacement> DrawnPlacements => CollectionsMarshal.AsSpan(drawnPlacements);

    /// <summary>
    /// The draws of a snapshot after a clock step of <paramref name="step"/> s: the warm-up draws and the shown draw of a
    /// still, or 1. A headless draw is a still when its step is 0, endless, or at least <see cref="MeteringStepSeconds"/>.
    /// </summary>
    public int DrawsOf(float step) => IsStill(step) ? rule.WarmUpDraws + 1 : 1;

    /// <summary>
    /// The catch-up draws after a reset: the plan traces an own ray at a pixel while its history is shorter than
    /// FullRateFrames (sample_age.glsl), and draw <c>i</c> after a reset reads histories <c>i</c> draws long.
    /// </summary>
    public const int CatchUpDraws = 8;

    /// <summary>
    /// The largest sine of half the turn of the camera's axes across a hand-off by which the new camera's environment map
    /// takes the old camera's map: a turn of 10 µrad. A map's faces lie along its frame's axes, and a copy does not turn
    /// them (see <see cref="PendingFrame.KeepsTheLastAxes"/>). The histories continue at any turn.
    /// </summary>
    public const double MapTurnSine = 5e-6;

    /// <summary>
    /// The cost kind of draw <paramref name="draw"/> of <paramref name="snapshot"/> after a clock step of
    /// <paramref name="step"/> s at <paramref name="outputSize"/>, before its <see cref="Begin"/>: the kind that the
    /// Begin of the same draw derives. It changes no record.
    /// </summary>
    public DrawCost CostOf(RenderSnapshot snapshot, float step, int draw, Extent2D outputSize)
    {
        Contract.Requires(draw >= 0 && draw < DrawsOf(step));
        return CostAt(DrawIndexOf(snapshot: snapshot, step: step, draw: draw, outputSize: outputSize));
    }

    /// <summary>
    /// The one choke point of the resets and the still rule: derives the pending state of draw <paramref name="draw"/> of
    /// <paramref name="snapshot"/> after a clock step of <paramref name="step"/> s, at <paramref name="outputSize"/> and
    /// <paramref name="renderSize"/>, and changes no record. The draw resets when it is the first drawn frame, when the
    /// snapshot's count of camera cuts differs from the drawn frame's, when the output size changed, or when it is the
    /// first draw of a still. A change of the render size resets nothing. The draw refreshes every face of every map when
    /// it is the first draw of a still or the snapshot has a camera discontinuity (<see cref="CutsFrom"/>).
    /// </summary>
    /// <param name="draw">The draw of the snapshot, from 0 to <see cref="DrawsOf"/> − 1. The last one is the shown draw.</param>
    /// <returns>The history's one pending state, armed for this draw. The next Begin arms it again.</returns>
    public PendingFrame Begin(RenderSnapshot snapshot, float step, int draw, Extent2D outputSize, Extent2D renderSize)
    {
        Contract.Requires(draw >= 0 && draw < DrawsOf(step));
        bool still = IsStill(step);
        bool metersNewView = drawn is null || CutsFrom(snapshot);
        float exposureStep = still ? StillExposureStep(step, draw) : step;
        if (metersNewView)
            exposureStep = float.PositiveInfinity;
        long drawIndex = DrawIndexOf(snapshot: snapshot, step: step, draw: draw, outputSize: outputSize);
        DQuaternion? turn = TurnSinceTheLastFrame(snapshot);
        // RESEARCH of #102, never for merge: log each change of the camera's frame.
        if (snapshot.OriginFrameId != researchLastOrigin)
            Console.Error.WriteLine(
                $"ORIGIN drawn={DrawnFrames} {researchLastOrigin} -> {snapshot.OriginFrameId} chain={snapshot.Chain.Count} cuts={snapshot.CameraCuts}"
            );
        researchLastOrigin = snapshot.OriginFrameId;
        if (drawn is { } logged && logged.Camera.FrameId != snapshot.OriginFrameId)
            Console.Error.WriteLine(
                $"HANDOFF drawn={DrawnFrames} from={logged.Camera.FrameId} to={snapshot.OriginFrameId} index={drawIndex} turned={turn is null}"
            );
        derived = new(
            // Only a reset gives the index 0: a continued draw's index is at least 1.
            Reset: drawIndex == 0,
            MetersNewView: metersNewView,
            DrawIndex: drawIndex,
            ExposureStep: exposureStep,
            FsrFrameMilliseconds: still ? 1000f / 60 : step * 1000,
            // A map is captured at the eye, so the maps must hear of the eye's jump from the same source as the histories.
            RefreshesEveryFace: (still && draw == 0) || CutsFrom(snapshot),
            CutsTheCamera: CutsFrom(snapshot),
            DrawnFrames: DrawnFrames,
            RenderSize: renderSize,
            OutputSize: outputSize,
            CameraCuts: snapshot.CameraCuts,
            // A hand-off changes the coordinates, not the world: the record serves through a frame that both chains hold
            // (PreviousViewOf). Without such a frame, a position in the other frame's axes means nothing in this one's.
            Continued: turn is null ? null : drawn,
            KeepsTheLastAxes: turn is { } t && KeepsTheAxes(t),
            // The images keep the size at which the last draw wrote them, in whichever frame its camera was.
            PreviousRenderSize: drawn?.RenderSize ?? renderSize
        );
        pendingCamera = null;
        pendingPlacements.Clear();
        pendingParents.Clear();
        placementsTurned = false;
        armed = true;
        return pending;
    }

    /// <summary>
    /// The index since the last reset of draw <paramref name="draw"/> of <paramref name="snapshot"/> after a clock step of
    /// <paramref name="step"/> s at <paramref name="outputSize"/>: 0 for a draw that resets, else one past the last
    /// drawn frame's.
    /// </summary>
    private long DrawIndexOf(RenderSnapshot snapshot, float step, int draw, Extent2D outputSize) =>
        Resets(snapshot: snapshot, outputSize: outputSize, firstOfAStill: IsStill(step) && draw == 0)
            ? 0
            : lastDrawIndex + 1;

    /// <summary>The cost kind of the draw with the index <paramref name="drawIndex"/> since the last reset.</summary>
    private static DrawCost CostAt(long drawIndex) => drawIndex < CatchUpDraws ? DrawCost.CatchUp : DrawCost.Ordinary;

    /// <summary>
    /// Whether a draw of <paramref name="snapshot"/> at <paramref name="outputSize"/> resets every history: the first drawn
    /// frame, a change of the count of camera cuts or of the output size, a camera chain that does not relate to the last
    /// one (<see cref="TurnSinceTheLastFrame"/>), or <paramref name="firstOfAStill"/>. A hand-off between frames of one
    /// chain resets nothing, at any turn of the axes.
    /// </summary>
    private bool Resets(RenderSnapshot snapshot, Extent2D outputSize, bool firstOfAStill) =>
        drawn is not { } last
        || CutsFrom(snapshot)
        || TurnSinceTheLastFrame(snapshot) is null
        || last.OutputSize.Width != outputSize.Width
        || last.OutputSize.Height != outputSize.Height
        || firstOfAStill
        || (ResearchHandOffResets && last.Camera.FrameId != snapshot.OriginFrameId);

    private long researchLastOrigin = -1;

    // RESEARCH of #102, never for merge: the positive control, a hand-off that resets every history as before #237.
    private static readonly bool ResearchHandOffResets =
        Environment.GetEnvironmentVariable("TERTIUS_RESEARCH_HANDOFF_RESETS") == "1";

    /// <summary>
    /// Whether <paramref name="snapshot"/> cuts the camera since the last drawn frame: its count of camera cuts differs from
    /// that frame's. A continuous handoff of the camera's frame preserves the count. False before the first drawn frame.
    /// </summary>
    private bool CutsFrom(RenderSnapshot snapshot) => drawn is { } last && last.CameraCuts != snapshot.CameraCuts;

    /// <summary>
    /// The turn of the coordinates of <paramref name="snapshot"/>'s camera since the last drawn camera's, or null when they
    /// do not relate. They relate when the chain holds a frame of the last camera's chain: its own frame while the camera
    /// stays in it, or a frame above either camera's frame across a hand-off. The turn is that of the nearest such frame's
    /// axes since the last draw, the identity while the camera stays in its frame.
    /// </summary>
    private DQuaternion? TurnSinceTheLastFrame(RenderSnapshot snapshot)
    {
        if (drawn is not { } last)
            return null;
        foreach (RenderChainFrame frame in snapshot.Chain)
        {
            if (frame.FrameId == last.Camera.FrameId)
                return frame.Rotation;
            int index = IndexInDrawnParents(frame.FrameId);
            if (index >= 0)
                return frame.Rotation * drawnParents[index].Axes.Conjugate();
        }
        return snapshot.OriginFrameId == last.Camera.FrameId ? DQuaternion.Identity : null;
    }

    // Whether `turn` turns the axes by no more than MapTurnSine: the sine of half the turn is the length of its vector part.
    private static bool KeepsTheAxes(DQuaternion turn) =>
        turn.X * turn.X + turn.Y * turn.Y + turn.Z * turn.Z <= MapTurnSine * MapTurnSine;

    // The index of the frame of id `frameId` among the last drawn camera's parents, or -1.
    private int IndexInDrawnParents(long frameId)
    {
        for (int i = 0; i < drawnParents.Count; i++)
            if (drawnParents[i].FrameId == frameId)
                return i;
        return -1;
    }

    /// <summary>Whether a draw after a clock step of <paramref name="step"/> s is a still: the rule of decision 32.</summary>
    private bool IsStill(float step) => rule.Headless && (step == 0 || step >= MeteringStepSeconds);

    /// <summary>
    /// The exposure step of draw <paramref name="draw"/> of a still after <paramref name="step"/> s (section 10, "The still
    /// rule"): each warm-up draw adapts by its share of the step, or by an endless step after a step of 0 or an endless one,
    /// and the shown draw by none. A still without warm-up draws adapts by its step in its one draw.
    /// </summary>
    private float StillExposureStep(float step, int draw)
    {
        int warmUp = rule.WarmUpDraws;
        if (warmUp == 0)
            return step;
        if (draw == warmUp)
            return 0;
        return step == 0 || float.IsPositiveInfinity(step) ? float.PositiveInfinity : step / warmUp;
    }

    /// <summary>
    /// Commits <paramref name="frame"/>, the pending state of the last <see cref="Begin"/>, after its submission: its
    /// camera, render and output size, cut count and placements become the record, and the count of drawn frames grows by 1.
    /// </summary>
    public void Drew(PendingFrame frame)
    {
        Contract.Requires(armed && ReferenceEquals(frame, pending));
        DrawnCamera camera =
            pendingCamera ?? throw new InvalidOperationException("The batch wrote no camera into the pending frame.");
        long framesBefore = DrawnFrames;
        drawn = new(
            Camera: camera,
            RenderSize: derived.RenderSize,
            OutputSize: derived.OutputSize,
            CameraCuts: derived.CameraCuts
        );

        // The lists change places, so a draw copies no placement and allocates none.
        (drawnPlacements, pendingPlacements) = (pendingPlacements, drawnPlacements);
        pendingPlacements.Clear();
        (drawnParents, pendingParents) = (pendingParents, drawnParents);
        pendingParents.Clear();

        lastDrawIndex = derived.DrawIndex;
        DrawnFrames++;
        armed = false;
        Contract.Ensures(DrawnFrames == framesBefore + 1);
    }

    /// <summary>
    /// The turn from the last camera's frame's axes into <paramref name="current"/>'s, and the last eye relative to this
    /// draw's eye, through the nearest frame of this draw's chain that the last chain also holds. A camera's own frame lies
    /// in its own axes, with its origin at minus the eye's place in it.
    /// </summary>
    private (Quaternion Turn, Vector3 Eye) Through(in DrawnCamera current, in DrawnCamera last)
    {
        for (int i = -1; i < pendingParents.Count; i++)
        {
            DrawnChainFrame now = i < 0 ? OwnFrameOf(current) : pendingParents[i];
            if (FrameOfLastChain(now.FrameId, last) is not { } then)
                continue;
            // In doubles: both origins can lie millions of meters away, and their difference is the eye's step. A turn of a
            // float's precision, 6E-8 rad, would move the last eye 0.4 m at Earth's radius.
            DQuaternion turn = (now.Axes * then.Axes.Conjugate()).Normalized();
            Double3 eye = now.Origin - turn.Rotate(then.Origin);
            return (turn.ToQuaternion(), eye.ToVector3());
        }

        // Begin found a shared frame in the snapshot's chain, so a batch that wrote no such frame broke the pending state.
        Contract.Assert(false);
        return (Quaternion.Identity, Vector3.Zero);
    }

    /// <summary>A camera's own frame as a frame of its chain: in its own axes, with its origin at minus the eye's place in it.</summary>
    private static DrawnChainFrame OwnFrameOf(in DrawnCamera camera) =>
        new(FrameId: camera.FrameId, Axes: DQuaternion.Identity, Origin: -camera.EyeInFrame);

    /// <summary>The frame of id <paramref name="frameId"/> in the chain of <paramref name="last"/>, the last drawn camera, or null.</summary>
    private DrawnChainFrame? FrameOfLastChain(long frameId, in DrawnCamera last)
    {
        if (frameId == last.FrameId)
            return OwnFrameOf(last);
        int index = IndexInDrawnParents(frameId);
        return index >= 0 ? drawnParents[index] : null;
    }

    /// <summary>
    /// Turns the placement history into the axes of this draw's camera's frame by <paramref name="turn"/>: each model
    /// matrix, relative to the last eye, turns with its place. The identity leaves the history as it is.
    /// </summary>
    private void TurnPlacements(Quaternion turn)
    {
        placementsTurned = turn != Quaternion.Identity;
        if (!placementsTurned)
            return;
        Vector3 x = Vector3.Transform(Vector3.UnitX, turn),
            y = Vector3.Transform(Vector3.UnitY, turn),
            z = Vector3.Transform(Vector3.UnitZ, turn);
        turnedPlacements.Clear();
        foreach (KeptPlacement kept in DrawnPlacements)
            turnedPlacements.Add(
                kept with
                {
                    Row0 = x.X * kept.Row0 + y.X * kept.Row1 + z.X * kept.Row2,
                    Row1 = x.Y * kept.Row0 + y.Y * kept.Row1 + z.Y * kept.Row2,
                    Row2 = x.Z * kept.Row0 + y.Z * kept.Row1 + z.Z * kept.Row2,
                }
            );
    }

    /// <summary>Checks the invariants in the class comment. O(placements).</summary>
    internal void AssertInvariants()
    {
        Contract.Invariant(drawn.HasValue == DrawnFrames > 0);
        Contract.Invariant(DrawnFrames == 0 || lastDrawIndex < DrawnFrames);
        Contract.Invariant(KeysRise(DrawnPlacements));
        Contract.Invariant(KeysRise(CollectionsMarshal.AsSpan(pendingPlacements)));
    }

    private static bool KeysRise(ReadOnlySpan<KeptPlacement> placements)
    {
        for (int i = 1; i < placements.Length; i++)
            if (placements[i - 1].Key.Order >= placements[i].Key.Order)
                return false;
        return true;
    }

    /// <summary>What <see cref="Begin"/> derived for the pending draw.</summary>
    /// <param name="DrawnFrames">The frames drawn before the draw, which stays the draw's own after <see cref="Drew"/>.</param>
    /// <param name="Continued">The drawn frame that the draw continues, or null where it continues none.</param>
    /// <param name="PreviousRenderSize">
    /// The render size of the last drawn frame, whose images the draw reads, or the draw's own where no frame was drawn.
    /// </param>
    /// <param name="ExposureStep">The step in s by which the draw's adapt step moves the exposure.</param>
    /// <param name="RefreshesEveryFace">Whether the draw refreshes every face of every environment map.</param>
    /// <param name="CutsTheCamera">Whether the draw cuts the camera since the last drawn frame.</param>
    private readonly record struct Derivation(
        bool Reset,
        bool MetersNewView,
        long DrawIndex,
        float ExposureStep,
        float FsrFrameMilliseconds,
        bool RefreshesEveryFace,
        bool CutsTheCamera,
        long DrawnFrames,
        Extent2D RenderSize,
        Extent2D OutputSize,
        long CameraCuts,
        DrawnFrame? Continued,
        bool KeepsTheLastAxes,
        Extent2D PreviousRenderSize
    );

    /// <summary>
    /// One draw's pending state: a derived read of what <see cref="Begin"/> found, and the writes of the camera and the
    /// placements that <see cref="Drew"/> commits. It holds no state of its own: the history keeps it, so only Begin and
    /// Drew arm and commit it. The history has one, which each Begin arms again, so a draw allocates nothing.
    /// </summary>
    internal sealed class PendingFrame
    {
        private readonly FrameHistory history;

        internal PendingFrame(FrameHistory history)
        {
            this.history = history;
        }

        /// <summary>Whether the draw resets every history (https://github.com/alexispurslane/tertius/wiki/temporal-renderer, "Resets").</summary>
        public bool Reset => history.derived.Reset;

        /// <summary>Whether this draw is the first view or follows a camera discontinuity, requiring its own exposure before display.</summary>
        public bool MetersNewView => history.derived.MetersNewView;

        /// <summary>The draw's index among the drawn frames since the last reset: 0 for a draw that resets.</summary>
        public long DrawIndex => history.derived.DrawIndex;

        /// <summary>The draw's cost kind: a catch-up draw while its draw index is under <see cref="CatchUpDraws"/>.</summary>
        public DrawCost Cost => CostAt(DrawIndex);

        /// <summary>
        /// The index of the draw's random draws: <see cref="DrawIndex"/> plus the noise seed (RendererOptions.NoiseSeed),
        /// wrapping at 2^32. The ray samples, the blue noise, the dither and the jitter read it. The resets, the catch-up
        /// draws and the histories read <see cref="DrawIndex"/>, which the seed does not move.
        /// </summary>
        public uint NoiseIndex => unchecked((uint)DrawIndex + history.noiseSeed);

        /// <summary>The renderer's noise seed, which <see cref="NoiseIndex"/> adds and the probes add to their own frame index.</summary>
        public uint NoiseSeed => history.noiseSeed;

        /// <summary>
        /// The step in s by which the draw's adapt step moves the exposure: the clock step, or for a draw of a still its share
        /// of the still rule (https://github.com/alexispurslane/tertius/wiki/temporal-renderer, "The still rule").
        /// </summary>
        public float ExposureStep => history.derived.ExposureStep;

        /// <summary>
        /// Whether the draw refreshes every face of every environment map: the first draw of a still, or a cut that keeps
        /// the camera's frame (ARCHITECTURE.md, "The frame history").
        /// </summary>
        public bool RefreshesEveryFace => history.derived.RefreshesEveryFace;

        /// <summary>
        /// Whether the draw cuts the camera since the last drawn frame, so that what the maps captured there shows another
        /// place. A cut also refreshes every face (<see cref="RefreshesEveryFace"/>).
        /// </summary>
        public bool CutsTheCamera => history.derived.CutsTheCamera;

        /// <summary>
        /// The frames drawn before this draw: <see cref="FrameHistory.DrawnFrames"/> at its <see cref="Begin"/>, also after
        /// its <see cref="Drew"/>, so that a read of the draw's images after its commit finds the ones that it wrote.
        /// </summary>
        public long DrawnFrames => history.derived.DrawnFrames;

        /// <summary>Which of two alternating images this draw writes: the parity of <see cref="DrawnFrames"/>. It reads the other.</summary>
        public int Parity => (int)(DrawnFrames & 1);

        /// <summary>The draw's render size: how many samples the picture gets, never what the camera sees.</summary>
        public Extent2D RenderSize => history.derived.RenderSize;

        /// <summary>The draw's output size, whose width over height is the camera's aspect (ARCHITECTURE.md, "Temporal upscaling and render size").</summary>
        public Extent2D OutputSize => history.derived.OutputSize;

        public float FsrFrameMilliseconds => history.derived.FsrFrameMilliseconds;

        /// <summary>
        /// The jitter's offset of this draw, in render pixels, when the draw jitters: phase <see cref="NoiseIndex"/> of
        /// <see cref="JitterPhases"/>.
        /// </summary>
        public Vector2 Jitter => Fsr3Upscaler.JitterOffset((int)(NoiseIndex % (uint)JitterPhases), JitterPhases);

        /// <summary>
        /// The surface share's spread (ARCHITECTURE.md, "Surface share"): min(P, <see cref="DrawIndex"/> + 1), where P is
        /// <see cref="JitterPhases"/>. A pixel that shows a surface for the first time sends 1 / spread of its fresh light.
        /// It holds for a draw that jitters. A draw without jitter takes 1.
        /// </summary>
        public int SurfaceShareSpread => (int)Math.Min(JitterPhases, DrawIndex + 1);

        /// <summary>The phase count P of the jitter at this draw's render width and output width.</summary>
        private int JitterPhases => Fsr3Upscaler.JitterPhaseCount(RenderSize.Width, OutputSize.Width);

        /// <summary>
        /// The render size of the last drawn frame, whose images this draw reads, also after a change of the camera's frame;
        /// this draw's own where no frame was drawn.
        /// </summary>
        public Extent2D PreviousRenderSize => history.derived.PreviousRenderSize;

        /// <summary>
        /// Whether the draw continues the last drawn frame and keeps its axes: its chain holds a frame of the last camera's
        /// chain (<see cref="TurnSinceTheLastFrame"/>) whose axes turned by no more than <see cref="MapTurnSine"/>, so the
        /// last camera's axes are this camera's, also across a hand-off. The new camera's map can then take the old one's.
        /// </summary>
        public bool KeepsTheLastAxes => history.derived.KeepsTheLastAxes;

        /// <summary>
        /// The placement history that this draw joins: the last drawn frame's placed instances, keys rising, turned into
        /// this draw's axes across a hand-off, or none when the draw does not relate to the last frame or no frame was
        /// drawn.
        /// </summary>
        public ReadOnlySpan<KeptPlacement> PreviousPlacements
        {
            get
            {
                if (!history.derived.Continued.HasValue)
                    return [];
                if (history.placementsTurned)
                    return CollectionsMarshal.AsSpan(history.turnedPlacements);
                return history.DrawnPlacements;
            }
        }

        /// <summary>
        /// The last drawn frame's camera relative to <paramref name="current"/>, this draw's camera. Where this draw
        /// continues no frame, the last camera is this one, at this eye: a point then has no motion of the camera.
        /// </summary>
        /// <remarks>
        /// While the camera stays in its frame, the two eyes compare in that frame's coordinates. Across a hand-off they
        /// compare through the nearest frame of this draw's chain that the last chain also holds: a frame whose axes and
        /// origin each chain gives relative to its own eye. The last eye then lies at that frame's origin from this eye
        /// less the turned origin from the last eye, and the last camera, its root and its placements turn by the turn
        /// between the two cameras' frames (issue #237). Call it after <see cref="Write"/>, which gives this draw's chain.
        /// </remarks>
        public PreviousView PreviousViewOf(in DrawnCamera current)
        {
            DrawnCamera last = history.derived.Continued?.Camera ?? current;
            (Quaternion turn, Vector3 eye) =
                last.FrameId == current.FrameId
                    // In doubles, then narrowed: two positions far from the frame's origin differ exactly by the eye's step.
                    ? (Quaternion.Identity, (last.EyeInFrame - current.EyeInFrame).ToVector3())
                    : history.Through(current: current, last: last);
            history.TurnPlacements(turn);
            return new(
                Eye: eye,
                Rotation: turn * last.Rotation,
                TanHalfX: last.TanHalfX,
                TanHalfY: last.TanHalfY,
                RootRotation: turn * last.RootRotation,
                RenderSize: PreviousRenderSize,
                Turn: turn
            );
        }

        /// <summary>
        /// Writes the draw's camera, as the batch interpolated it, and the frames of its chain above the camera's frame,
        /// nearest first. Once per draw.
        /// </summary>
        public void Write(in DrawnCamera drawn, ReadOnlySpan<DrawnChainFrame> parents = default)
        {
            Contract.Requires(history.armed && history.pendingCamera is null);
            history.pendingCamera = drawn;
            history.pendingParents.AddRange(parents);
        }

        /// <summary>Appends one placed instance of the draw. The keys rise strictly, in the order of the snapshot's instances.</summary>
        public void Place(in KeptPlacement placement)
        {
            List<KeptPlacement> placements = history.pendingPlacements;
            Contract.Requires(
                history.armed && (placements.Count == 0 || placements[^1].Key.Order < placement.Key.Order)
            );
            placements.Add(placement);
        }
    }
}
