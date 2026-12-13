namespace Tertius.Rendering.Tests;

/// <summary>
/// The noise phases of the cross-phase gate (#314). A noise phase is a preroll: the number of frames that a test renders
/// at its first pose before its motion or its count of still frames starts. The renderer is deterministic on one
/// machine, so a preroll is the only way to see the spread of a measure from one run to the next.
/// </summary>
/// <remarks>
/// Prerolls of 0 to 4 frames shift the blue-noise draw index by one frame each, so they read one window of neighbouring
/// draws, not five independent samples (#290's research, section 9, on branch research-290-remeasure). The five
/// prerolls here lie far apart, so each reads its own window.
/// </remarks>
internal static class NoisePhases
{
    /// <summary>The variable that chooses the prerolls of a run: unset for 0 alone, "all" for every one, or one preroll.</summary>
    public const string Variable = "TERTIUS_NOISE_PHASES";

    /// <summary>The prerolls of the gate's five phases, in frames.</summary>
    public static IReadOnlyList<int> Prerolls { get; } = [0, 37, 101, 211, 503];

    /// <summary>Runs <paramref name="measure"/> at each preroll that <see cref="Variable"/> chooses for this run.</summary>
    public static IReadOnlyList<PhaseReading<T>> Read<T>(Func<int, T> measure) =>
        Read(measure, Environment.GetEnvironmentVariable(Variable));

    /// <summary>
    /// Runs <paramref name="measure"/> at each preroll that <paramref name="setting"/> chooses, in the order of
    /// <see cref="Prerolls"/>: 0 alone when it is unset or empty, every preroll for "all", or the one preroll it names.
    /// </summary>
    public static IReadOnlyList<PhaseReading<T>> Read<T>(Func<int, T> measure, string? setting) =>
        [.. PrerollsOf(setting).Select(preroll => new PhaseReading<T>(preroll, measure(preroll)))];

    /// <summary>
    /// The bound of a measure that may be no more than main's: main's worst over the five phases plus
    /// <paramref name="margin"/>. <paramref name="mainAtPrerolls"/> holds main's value at each of <see cref="Prerolls"/>,
    /// so that no bound comes from one phase.
    /// </summary>
    public static float BoundFromMain(IReadOnlyList<float> mainAtPrerolls, float margin)
    {
        if (mainAtPrerolls.Count != Prerolls.Count)
            throw new ArgumentException(
                $"A bound needs main's value at each of the {Prerolls.Count} phases ({string.Join(", ", Prerolls)}), not {mainAtPrerolls.Count}.",
                nameof(mainAtPrerolls)
            );
        return mainAtPrerolls.Max() + margin;
    }

    private static IReadOnlyList<int> PrerollsOf(string? setting)
    {
        if (string.IsNullOrEmpty(setting))
            return [Prerolls[0]];
        if (setting == "all")
            return Prerolls;
        if (int.TryParse(setting, out int preroll) && Prerolls.Contains(preroll))
            return [preroll];
        throw new ArgumentException(
            $"{Variable} is \"{setting}\": it takes \"all\" or one of the prerolls {string.Join(", ", Prerolls)}.",
            nameof(setting)
        );
    }
}

/// <summary>A measure's value at one noise phase, the preroll of <see cref="NoisePhases.Prerolls"/>.</summary>
internal readonly record struct PhaseReading<T>(int Preroll, T Value);
