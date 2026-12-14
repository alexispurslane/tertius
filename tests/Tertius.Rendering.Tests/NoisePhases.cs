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
    /// The upper bound of a measure that compares with main (#314): <paramref name="locked"/>, or main c62b19407's worst
    /// over the five seeds plus one population standard deviation of those five values where that lies higher.
    /// <paramref name="mainAtSeeds"/> holds main's value at each of <see cref="Seeds"/>, so that no bound comes from one
    /// seed, and the deviation keeps the next window of draws from failing a change that moved nothing.
    /// </summary>
    public static float BoundFromMain(float locked, IReadOnlyList<float> mainAtSeeds) =>
        Math.Max(locked, WorstOf(mainAtSeeds, sign: 1));

    /// <summary>
    /// The lower bound of a measure that compares with main: the mirror of <see cref="BoundFromMain"/>.
    /// <paramref name="locked"/>, or main's best over the five seeds less one population standard deviation where that
    /// lies lower.
    /// </summary>
    public static float LowerBoundFromMain(float locked, IReadOnlyList<float> mainAtSeeds) =>
        Math.Min(locked, WorstOf(mainAtSeeds, sign: -1));

    /// <summary>
    /// The upper bound of a mean over the five seeds (<see cref="ReadMean"/>) that may be no worse than main's (#385):
    /// main's mean over the five seeds plus one standard error of that mean, the population standard deviation of main's
    /// five values over √5. A change that moved only the noise then passes about as often as main's own next window of
    /// draws would, and a change that shifts the typical frame by more than the mean's own scatter fails.
    /// <paramref name="mainAtSeeds"/> holds main's value at each of <see cref="Seeds"/>.
    /// </summary>
    public static float MeanBoundFromMain(IReadOnlyList<float> mainAtSeeds)
    {
        RequireEverySeed(mainAtSeeds);
        double mean = mainAtSeeds.Average(value => (double)value);
        double deviation = Math.Sqrt(mainAtSeeds.Average(value => (value - mean) * (value - mean)));
        return (float)(mean + deviation / Math.Sqrt(Seeds.Count));
    }

    /// <summary>
    /// Runs <paramref name="measure"/> at all five <see cref="Seeds"/>, whatever <see cref="Variable"/> chooses, and gives
    /// the readings and their mean: the gate of a measure whose bound speaks of the typical frame, not of the luckiest
    /// window of draws. A mean of fewer seeds would not be the mean that the bound holds, so every run reads all five.
    /// </summary>
    public static (IReadOnlyList<(int Seed, float Value)> Readings, float Mean) ReadMean(Func<int, float> measure)
    {
        IReadOnlyList<(int Seed, float Value)> readings = Read(measure, setting: "all");
        return (readings, readings.Average(reading => reading.Value));
    }

    /// <summary>Main's worst value in the direction of <paramref name="sign"/> (+1 the largest, −1 the smallest), one population standard deviation further.</summary>
    private static float WorstOf(IReadOnlyList<float> mainAtSeeds, int sign)
    {
        RequireEverySeed(mainAtSeeds);
        double mean = mainAtSeeds.Average(value => (double)value);
        double deviation = Math.Sqrt(mainAtSeeds.Average(value => (value - mean) * (value - mean)));
        double worst = sign > 0 ? mainAtSeeds.Max() : mainAtSeeds.Min();
        return (float)(worst + sign * deviation);
    }

    /// <summary>Refuses main's values unless they hold one value at each of the five seeds, so that no bound comes from one seed.</summary>
    private static void RequireEverySeed(IReadOnlyList<float> mainAtSeeds)
    {
        if (mainAtSeeds.Count != Seeds.Count)
            throw new ArgumentException(
                $"A bound needs main's value at each of the {Seeds.Count} seeds ({string.Join(", ", Seeds)}), not {mainAtSeeds.Count}.",
                nameof(mainAtSeeds)
            );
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
