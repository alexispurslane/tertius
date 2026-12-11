using System.Globalization;

namespace Tertius.Rendering;

/// <summary>
/// RESEARCH (issue #219, "Best case of guiding"): the switches of the experiment "perfect aim", read once from the
/// environment. TERTIUS_WINDOW_LIGHTS = "0" turns the window lights off: the panes leave the ray scene, so a ray through a
/// window reads what lies beyond it, as on main, and no pass gathers a window's light. The windows' table stays, as an
/// oracle of where the windows are. TERTIUS_AIM_PROBES = a percent aims that share of each probe's 64 rays at points on
/// the windows that the probe faces. TERTIUS_AIM_CACHE = a percent aims each cache ray at a window with that chance. Both
/// weight their samples by multiple importance sampling (balance heuristic), so the estimates stay fair.
/// </summary>
internal static class ResearchAim
{
    public static readonly bool WindowLightsOff = Environment.GetEnvironmentVariable("TERTIUS_WINDOW_LIGHTS") == "0";

    public static readonly uint ProbeShare = Percent("TERTIUS_AIM_PROBES");

    public static readonly uint CacheShare = Percent("TERTIUS_AIM_CACHE");

    /// <summary>The push word: bit 0 the window lights off, bits 8 to 15 the probes' aimed percent, bits 16 to 23 the cache's.</summary>
    public static uint Word => (WindowLightsOff ? 1u : 0u) | (ProbeShare << 8) | (CacheShare << 16);

    private static uint Percent(string name) =>
        uint.TryParse(
            s: Environment.GetEnvironmentVariable(name),
            style: NumberStyles.None,
            provider: CultureInfo.InvariantCulture,
            result: out uint p
        )
            ? Math.Min(p, 100u)
            : 0u;
}
