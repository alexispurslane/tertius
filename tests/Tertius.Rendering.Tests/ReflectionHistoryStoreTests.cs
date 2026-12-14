using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The store of the screen probes' long reflection history (#378). The history blends each frame's light in at 1/48
/// and keeps the result in a shared-exponent word with a 9-bit mantissa. A store that rounds to the nearest word keeps
/// the old word whenever the blend moves the history by less than half a step, so a history that starts away from a
/// steady, quiet light stalls up to about 7 % off it. The probe (long_history_store_probe.comp) runs the store of
/// shared_exponent.glsl on the GPU over many frames, and the check compares the stored history's mean with the light's
/// mean over the same frames.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ReflectionHistoryStoreTests
{
    /// <summary>The long history's cap, LongCap in screen_probe_temporal.comp: the blend takes 1/48 of each frame.</summary>
    private const float Cap = 48f;

    /// <summary>The frames before the measure: long enough to take a history 15 % away to its light without a stall.</summary>
    private const uint Warm = 600;

    /// <summary>The frames of the measure: about 80 times the history's memory, so its own noise averages out.</summary>
    private const uint Measured = 4000;

    /// <summary>The bound on the stored history's mean error, as a share of the light's largest channel.</summary>
    private const float Bound = 0.005f;

    [Fact]
    public void TheLongHistoryFollowsASteadyLightWithinHalfAPercent()
    {
        // Seeded lights of every size that a pre-exposed history holds, from 2^−10 to 2^10, with hues whose least channel
        // is a quarter of the largest or more, frame noise from none to 3 %, and starts up to 15 % above or below the light
        // in each channel.
        var random = new Random(378);
        var cases = new List<(Vector3 Light, float Noise, Vector3 Start)>();
        for (int i = 0; i < 256; i++)
        {
            float level = MathF.Pow(2f, -10f + 20f * random.NextSingle());
            Vector3 hue = new(Share(random), Share(random), Share(random));
            Vector3 light = level * hue / MathF.Max(hue.X, MathF.Max(hue.Y, hue.Z));
            float noise = 0.03f * random.NextSingle();
            Vector3 start = light * new Vector3(Ratio(random), Ratio(random), Ratio(random));
            cases.Add((light, noise, start));
        }

        using var bench = new CalibrationBench(validation: true);
        CalibrationProbe probe = bench.LongHistoryStore(
            cases: cases,
            warm: Warm,
            measured: Measured,
            cap: Cap,
            check: Wrong
        );

        bench.Run(probe);

        probe.Check().Should().BeNull();
        string.Join("\n", bench.Device.Log.Snapshot()).Should().BeEmpty();

        static float Share(Random random) => 0.25f + 0.75f * random.NextSingle();
        static float Ratio(Random random) => 0.85f + 0.3f * random.NextSingle();

        string? Wrong((Vector3 History, Vector3 Light)[] means)
        {
            var wrong = new List<string>();
            for (int i = 0; i < means.Length; i++)
            {
                (Vector3 history, Vector3 light) = means[i];
                float largest = MathF.Max(light.X, MathF.Max(light.Y, light.Z));
                Vector3 error = (history - light) / largest;
                float worst = MathF.Max(MathF.Abs(error.X), MathF.Max(MathF.Abs(error.Y), MathF.Abs(error.Z)));
                if (!(worst <= Bound))
                    wrong.Add($"case {i}: light {light}, noise {cases[i].Noise:P1}, history off by {worst:P2}");
            }

            return wrong.Count == 0
                ? null
                : $"{wrong.Count} of {means.Length} cases:\n{string.Join("\n", wrong.Take(12))}";
        }
    }
}
