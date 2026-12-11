namespace Tertius.Rendering;

/// <summary>
/// Owns the window's measured render scale, one per cost kind of a draw (<see cref="DrawCost"/>). The renderer asks for
/// the scale of the next draw's kind, which the frame history derives, and draws at the largest exact-ratio size at or
/// below it, or at the smallest inside the limits when none is. Drew records the scale that the draw realized and its
/// kind under its frame number. Measure consumes that finished frame's timings: it fits the cost model of the frame's own
/// kind, so that the model describes the area that was drawn, not the request, and it moves only that kind's request.
/// So the dear catch-up draws after a reset never move the ordinary request, and the draw after them returns to it at
/// once (ter-bcwr). A kind without a fitted model asks for the scale of the kind before it: a catch-up draw asks for the
/// ordinary scale, as at the first reset of a run, and an ordinary draw for the target's largest scale. Missing timings
/// leave the scales unchanged (https://github.com/alexispurslane/tertius/wiki/temporal-renderer, section 4).
///
/// A measurement is the cost of the scene at the drawn area with the GPU at its working speed. The first draw that Drew
/// recorded in the controller's life is no such measurement, so Measure fits no model from it and moves no request, in
/// either kind: the GPU begins the run's first draw from rest, at its idle clock. On the RTX 2000 Ada that draw cost
/// 229 ms against 29 ms in a warm run, every pass 8 to 30 times dearer, and as the catch-up kind's first model it held
/// the catch-up draws of the next three cuts at 0.54 to 0.65 against 0.77 to 0.81 (t0-ygp1). Left out on purpose: a
/// draw from rest later in a run, after a hidden window or a pause. No take shows that case. If one does, the same rule
/// extends to it.
///
/// Nor is a draw that resets every history, for the same reason: it does work once that the draws after it do not
/// repeat. It warms the screen probes' cache with 32 frames of the cache, and after a camera cut it also refreshes every
/// face of the maps. On aleph the frame of a cut took 18.2 ms with the warm-up, against 7.1 ms without it. As a catch-up
/// measurement, the controller fitted that one-off work as cost per render area and lowered the scale of the catch-up
/// draws after each cut (issue #234). The reset draw still asks for the catch-up scale.
/// </summary>
/// <remarks>
/// Invariants, checked on demand by AssertInvariants: each kind's request stays in the target's range, and its fitted
/// costs are finite and nonnegative, with positive cost per render area. Each recorded frame occupies its frame-number
/// slot, with a scale in the target's range and a defined cost kind. The last accepted measurement is -1 before any
/// measurement, then a nonnegative frame number. The first recorded draw is -1 before any draw, then a nonnegative frame
/// number, and a kind has a fitted model only after a measurement of a later draw than it.
/// </remarks>
internal sealed class RenderScaleController
{
    private readonly FrameTimeTarget target;
    private readonly DrawnFrame?[] drawn = new DrawnFrame?[8];

    // Each cost kind's fitted model and request, at the kind's index; none before the kind's first measurement.
    private readonly Fit?[] fits = new Fit?[Enum.GetValues<DrawCost>().Length];
    private long measured = -1;

    // The frame number of the first draw that Drew recorded, whose timings are no measurement; -1 before it.
    private long firstDrawn = -1;

    /// <summary>
    /// The parts of a frame that the controller weighs: the fixed work before and after the render size, the work at the
    /// render size, and the output, which it leaves out because it holds the wait for the window's image.
    /// </summary>
    internal enum CostGroup
    {
        BeforeRenderSize,
        AtRenderSize,
        AfterRenderSize,
        Output,
    }

    public RenderScaleController(FrameTimeTarget target)
    {
        if (RenderScaleSetting.ProblemOf(target) is { } problem)
            throw new ArgumentOutOfRangeException(nameof(target), problem);
        this.target = target;
    }

    /// <summary>
    /// The scale that a draw of the cost kind <paramref name="next"/> asks for, from the target's smallest to its largest
    /// scale: the kind's request, or the scale of the kind before it while the kind has no fitted model.
    /// </summary>
    public float RequestedScaleFor(DrawCost next)
    {
        if (fits[(int)next] is { } fit)
            return fit.Request;
        return next == DrawCost.CatchUp ? RequestedScaleFor(DrawCost.Ordinary) : target.MaxScale;
    }

    /// <summary>
    /// Records that draw <paramref name="frame"/>, of the cost kind <paramref name="cost"/>, realized
    /// <paramref name="realizedScale"/>: its render width over its output width, which the exact-ratio size can put below
    /// <see cref="RequestedScaleFor"/>. <paramref name="resets"/> is true when the draw reset every history.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The frame is negative, or the scale is not a number inside the target's limits.
    /// </exception>
    public void Drew(long frame, float realizedScale, DrawCost cost, bool resets)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frame);
        if (!(realizedScale >= target.MinScale && realizedScale <= target.MaxScale))
            throw new ArgumentOutOfRangeException(
                nameof(realizedScale),
                $"A draw realized the scale {realizedScale}, outside {target.MinScale} to {target.MaxScale}."
            );
        drawn[frame % drawn.Length] = new(Frame: frame, Scale: realizedScale, Cost: cost, Resets: resets);
        if (firstDrawn < 0)
            firstDrawn = frame;
    }

    /// <summary>
    /// Consumes the timings of a finished frame: fits the cost model of the frame's kind, and moves that kind's request
    /// toward the scale that fits the budget under the model. A frame that was not recorded, was measured before, has
    /// timings without a valid span, is the first recorded draw, which the GPU began from rest, or reset every history,
    /// changes nothing.
    /// </summary>
    public void Measure(GpuTimings timings)
    {
        if (timings.Frame <= measured || timings.Frame < 0)
            return;
        if (drawn[timings.Frame % drawn.Length] is not { } frame || frame.Frame != timings.Frame)
            return;
        if (timings.Frame == firstDrawn || frame.Resets)
            return;
        if (Costs(timings.Passes.Span) is not { } costs)
            return;
        double perArea = costs.Scaling / (frame.Scale * frame.Scale);
        (double fixedTime, double renderTime) = fits[(int)frame.Cost] is { } previous
            ? (
                previous.Fixed + 0.2 * (costs.Fixed - previous.Fixed),
                previous.PerArea + 0.2 * (perArea - previous.PerArea)
            )
            : (costs.Fixed, perArea);
        float request = RequestedScaleFor(frame.Cost);
        measured = timings.Frame;
        fits[(int)frame.Cost] = new(
            Fixed: fixedTime,
            PerArea: renderTime,
            Request: Moved(request: request, fixedTime: fixedTime, renderTime: renderTime)
        );
    }

    /// <summary>
    /// <paramref name="request"/> moved toward the scale whose cost under the model of <paramref name="fixedTime"/> ms and
    /// <paramref name="renderTime"/> ms per unit of render area fits 90 % of the target: a quarter of the way down, a
    /// twentieth up, and not at all while its own cost lies within 3 % of the budget.
    /// </summary>
    private float Moved(float request, double fixedTime, double renderTime)
    {
        double budget = target.Milliseconds * 0.9;
        double current = fixedTime + renderTime * request * request;
        if (Math.Abs(current - budget) < budget * 0.03)
            return request;
        double wanted = Math.Sqrt(Math.Max(0, (budget - fixedTime) / renderTime));
        wanted = Math.Clamp(wanted, target.MinScale, target.MaxScale);
        double weight = wanted < request ? 0.25 : 0.05;
        float moved = (float)Math.Clamp(request + weight * (wanted - request), target.MinScale, target.MaxScale);
        Contract.Ensures(moved >= target.MinScale && moved <= target.MaxScale);
        return moved;
    }

    /// <summary>
    /// The cost group of a pass of <paramref name="stage"/>: the passes from the G-buffer to the exposure draw at the
    /// render size, and the tone map starts the output.
    /// </summary>
    internal static CostGroup CostGroupOf(FrameGraph.Stage stage)
    {
        if (stage < FrameGraph.Stage.GBuffer)
            return CostGroup.BeforeRenderSize;
        if (stage <= FrameGraph.Stage.Exposure)
            return CostGroup.AtRenderSize;
        if (stage < FrameGraph.Stage.ToneMap)
            return CostGroup.AfterRenderSize;
        return CostGroup.Output;
    }

    /// <summary>The name of the timing of <paramref name="group"/> in a frame without pass timestamps.</summary>
    internal static string NameOf(CostGroup group) =>
        group switch
        {
            CostGroup.BeforeRenderSize => "before the render size",
            CostGroup.AtRenderSize => "at the render size",
            CostGroup.AfterRenderSize => "after the render size",
            CostGroup.Output => "output",
        };

    private static (double Fixed, double Scaling)? Costs(ReadOnlySpan<PassTiming> passes)
    {
        double span = 0,
            scaling = 0;
        bool reachedOutput = false;
        foreach (PassTiming pass in passes)
        {
            CostGroup group = CostGroupOf(pass.Stage);
            if (group == CostGroup.Output)
            {
                reachedOutput = true;
                break;
            }
            if (!double.IsFinite(pass.Milliseconds) || pass.Milliseconds < 0)
                return null;
            span += pass.Milliseconds;
            if (group == CostGroup.AtRenderSize)
                scaling += pass.Milliseconds;
        }
        if (!reachedOutput || scaling <= 0)
            return null;
        return (Fixed: span - scaling, Scaling: scaling);
    }

    internal void AssertInvariants()
    {
        Contract.Invariant(measured >= -1);
        Contract.Invariant(firstDrawn >= -1);
        foreach (Fit? kind in fits)
            if (kind is { } fit)
                AssertFitInvariants(fit);
        for (int slot = 0; slot < drawn.Length; slot++)
            if (drawn[slot] is { } frame)
                AssertDrawnInvariants(slot, frame);
    }

    // A fitted kind: measured after the first recorded draw, with its request in range and a finite, positive model.
    private void AssertFitInvariants(Fit fit)
    {
        Contract.Invariant(firstDrawn >= 0 && measured > firstDrawn);
        Contract.Invariant(fit.Request >= target.MinScale && fit.Request <= target.MaxScale);
        Contract.Invariant(double.IsFinite(fit.Fixed) && fit.Fixed >= 0);
        Contract.Invariant(double.IsFinite(fit.PerArea) && fit.PerArea > 0);
    }

    // A recorded draw: in its frame number's slot, with a scale in range and a defined kind.
    private void AssertDrawnInvariants(int slot, DrawnFrame frame)
    {
        Contract.Invariant(frame.Frame >= 0 && frame.Frame % drawn.Length == slot);
        Contract.Invariant(frame.Scale >= target.MinScale && frame.Scale <= target.MaxScale);
        Contract.Invariant(Enum.IsDefined(frame.Cost));
    }

    /// <summary>
    /// A cost kind's fitted model, <paramref name="Fixed"/> ms of work that does not grow with the render area and
    /// <paramref name="PerArea"/> ms per unit of render area, and the scale that the kind's next draw asks for.
    /// </summary>
    private readonly record struct Fit(double Fixed, double PerArea, float Request);

    /// <summary>
    /// A recorded draw: its frame number, the scale that it realized, its cost kind, and whether it reset every history.
    /// </summary>
    private readonly record struct DrawnFrame(long Frame, float Scale, DrawCost Cost, bool Resets);
}
