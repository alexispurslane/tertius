namespace Tertius.Rendering;

/// <summary>
/// No screen tracer: the renderer records no leaving light pass, no rays and no resolve, and accumulates no indirect
/// signal. Every surface takes the environment's closed forms with every direction open
/// (https://github.com/alexispurslane/tertius/wiki/temporal-renderer, section 8, "The zero cases").
/// </summary>
public readonly record struct NoScreenTrace;

/// <summary>
/// Stochastic screen-space reflections from glossy surfaces.
/// </summary>
/// <param name="MaxRoughness">The perceptual roughness at which the reflection rays stop: above it the probes' read alone gives the reflection.</param>
/// <param name="ReflectionSteps">The most steps of a reflection ray's walk, 1 to <see cref="MaxStepsLimit"/>. A walk that takes them all misses.</param>
public readonly record struct ScreenTrace(float MaxRoughness, int ReflectionSteps)
{
    /// <summary>
    /// The width of the roughness band below <see cref="MaxRoughness"/> in which the rays' core correction of the
    /// reflection fades out, linearly by the roughness, so that no edge shows (reflection_core.glsl).
    /// </summary>
    public const float HandOverWidth = 0.1f;

    /// <summary>The most steps of a walk, far past the caps of the design: it bounds the worst frame.</summary>
    public const int MaxStepsLimit = 4096;

    /// <summary>The most block rays that a pixel takes from its core's footprint (screen_trace_resolve.comp).</summary>
    public const int MostFootprintRays = 32;

    /// <summary>
    /// How many block rays a pixel takes from its core's screen footprint, 0 to <see cref="MostFootprintRays"/> (#281,
    /// design D2, research): 32, or the research override TERTIUS_FOOTPRINT_RAYS of the process, which every ScreenTrace
    /// that names no count takes, so that the tests and the timed demo can set it. 0 takes none.
    /// </summary>
    public int FootprintRays { get; init; } = FootprintRaysOfProcess();

    private static int FootprintRaysOfProcess() =>
        int.TryParse(Environment.GetEnvironmentVariable("TERTIUS_FOOTPRINT_RAYS"), out int rays) ? rays : MostFootprintRays;

    /// <summary>
    /// The design's setting: a MaxRoughness of 0.5, and a limit of 96 steps per reflection ray. Below it the rays carry
    /// the lobe's core and correct the probes' read of the whole lobe by c = tan²θc / (α² + tan²θc) of the core's light
    /// (#281, reflection_core.glsl). Below 0.25 the core is the whole lobe, and c is 1. Above 0.25 the probes' cells alone
    /// blurred a reflected edge to about 90 px, against the path trace's 27 px at 0.25 and 55 px at 0.38. c fades to 0 at
    /// 0.5. The rays to 0.5 cost the deck 0.19 ms; to 0.6 they took it to about 8.63 ms, over its 8.6 ms
    /// (docs/research/issue-281).
    /// </summary>
    public static ScreenTrace Default => new(MaxRoughness: 0.5f, ReflectionSteps: 96);

    /// <summary>The roughness below which the rays' core takes its full weight c: the start of the hand-over band.</summary>
    internal float HandOverStart => MaxRoughness - HandOverWidth;
}

/// <summary>
/// Whether the screen tracer runs (https://github.com/alexispurslane/tertius/wiki/temporal-renderer, section 6): <see cref="NoScreenTrace"/> or
/// <see cref="ScreenTrace"/>. The default value is NoScreenTrace. It is a generated union (see
/// <see cref="GeneratedUnionAttribute"/>).
/// </summary>
[GeneratedUnion(typeof(NoScreenTrace), typeof(ScreenTrace), ZeroCase = typeof(NoScreenTrace))]
public readonly partial struct ScreenTraceSetting
{
    /// <summary>Why the renderer cannot use the setting, or null when it can.</summary>
    internal string? Problem =>
        this switch
        {
            NoScreenTrace => null,
            ScreenTrace trace => ProblemOf(trace),
        };

    private static string? ProblemOf(ScreenTrace trace)
    {
        // The band must lie inside the roughness range. The negated comparison also refuses NaN.
        if (trace.MaxRoughness is not (>= ScreenTrace.HandOverWidth and <= 1))
            return $"ScreenTrace.MaxRoughness must lie from {ScreenTrace.HandOverWidth} to 1, not {trace.MaxRoughness}.";
        if (trace.ReflectionSteps is < 1 or > ScreenTrace.MaxStepsLimit)
            return $"ScreenTrace.ReflectionSteps must be 1 to {ScreenTrace.MaxStepsLimit}, not {trace.ReflectionSteps}.";
        if (trace.FootprintRays is < 0 or > ScreenTrace.MostFootprintRays)
            return $"ScreenTrace.FootprintRays must be 0 to {ScreenTrace.MostFootprintRays}, not {trace.FootprintRays}.";
        return null;
    }
}
