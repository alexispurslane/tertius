namespace Tertius.Rendering.Tests;

/// <summary>
/// The noise phases of the cross-phase gate (#314). A noise phase is a seed (<see cref="RendererOptions.NoiseSeed"/>):
/// an offset that the renderer adds to the index of every random draw. It moves the rays, the blue noise, the jitter and
/// the probes' draws, and it leaves the resets, the catch-up draws and the histories as they are. The renderer is
/// deterministic on one machine, so a seed is how a test sees the spread of a measure from one run to the next.
/// </summary>
/// <remarks>
/// Seeds 0 to 4 would read one window of neighbouring draws, not five independent samples (#290's research, section 9,
/// on branch research-290-remeasure). The five seeds here lie far apart, so each reads its own window. Seed 0 draws as
/// the renderer did before the seed existed.
///
/// An earlier form of the gate rendered a preroll of still frames before the measure. A preroll also fills the
/// histories and the probes' cache, so it moved two things at once, and the gate dropped it for the seed (#314).
/// </remarks>
internal static class NoisePhases
{
    /// <summary>The variable that chooses the seeds of a run: unset for 0 alone, "all" for every one, or one seed.</summary>
    public const string Variable = "TERTIUS_NOISE_PHASES";

    /// <summary>The seeds of the gate's five phases, in draws.</summary>
    public static IReadOnlyList<int> Seeds { get; } = [0, 37, 101, 211, 503];

    /// <summary>Runs <paramref name="measure"/> at each seed that <see cref="Variable"/> chooses for this run.</summary>
    public static IReadOnlyList<(int Seed, T Value)> Read<T>(Func<int, T> measure) =>
        Read(measure, Environment.GetEnvironmentVariable(Variable));

    /// <summary>
    /// Runs <paramref name="measure"/> at each seed that <paramref name="setting"/> chooses, in the order of
    /// <see cref="Seeds"/>: 0 alone when it is unset or empty, every seed for "all", or the one seed it names.
    /// </summary>
    public static IReadOnlyList<(int Seed, T Value)> Read<T>(Func<int, T> measure, string? setting) =>
        [.. SeedsOf(setting).Select(seed => (Seed: seed, Value: measure(seed)))];

    /// <summary>
    /// The bound of a measure that may be no more than main's: main's worst over the five phases plus
    /// <paramref name="margin"/>. <paramref name="mainAtSeeds"/> holds main's value at each of <see cref="Seeds"/>,
    /// so that no bound comes from one phase.
    /// </summary>
    public static float BoundFromMain(IReadOnlyList<float> mainAtSeeds, float margin)
    {
        if (mainAtSeeds.Count != Seeds.Count)
            throw new ArgumentException(
                $"A bound needs main's value at each of the {Seeds.Count} phases ({string.Join(", ", Seeds)}), not {mainAtSeeds.Count}.",
                nameof(mainAtSeeds)
            );
        return mainAtSeeds.Max() + margin;
    }

    private static IReadOnlyList<int> SeedsOf(string? setting)
    {
        if (string.IsNullOrEmpty(setting))
            return [Seeds[0]];
        if (setting == "all")
            return Seeds;
        if (int.TryParse(setting, out int seed) && Seeds.Contains(seed))
            return [seed];
        throw new ArgumentException(
            $"{Variable} is \"{setting}\": it takes \"all\" or one of the seeds {string.Join(", ", Seeds)}.",
            nameof(setting)
        );
    }
}
