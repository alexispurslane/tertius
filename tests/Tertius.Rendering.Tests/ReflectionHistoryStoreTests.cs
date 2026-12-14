using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The store of the screen probes' long reflection history (#378). The history blends each frame's light in at 1/48
/// and keeps the result in a shared-exponent word with a 9-bit mantissa. A store that rounds to the nearest word keeps
/// the old word whenever the blend moves the history by less than half a step, so a history that starts away from a
/// steady, quiet light stalls as far as 48 half steps off it: 4.7 % to 9.4 % of the largest channel. The probe
/// (long_history_store_probe.comp) runs the store of shared_exponent.glsl on the GPU over many frames, and the checks
/// compare the stored word's mean with the light's mean over the same frames.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ReflectionHistoryStoreTests
{
    /// <summary>The long history's cap, LongCap in screen_probe_temporal.comp: the blend takes 1/48 of each frame.</summary>
    private const float Cap = 48f;

    /// <summary>The frames before the measure: long enough to take a history 15 % away to its light without a stall.</summary>
    private const uint Warm = 600;

    /// <summary>The frames of the measure: over 300 times the history's memory, so its own noise averages out.</summary>
    private const uint Measured = 16000;

    /// <summary>
    /// The bound on the stored history's mean error in each channel, as a share of the light's largest channel, which
    /// sets the word's step: the 0.3 % of #378's acceptance.
    /// </summary>
    private const float Bound = 0.003f;

    /// <summary>
    /// The bound on the mean of many stores of one light, in each channel, as a share of the step of the largest
    /// channel's exponent: 0.05 of a step, about 6 times the spread of a mean of <see cref="Measured"/> random roundings.
    /// </summary>
    private const float StoreBound = 0.05f;

    [Fact]
    public void TheLongHistoryFollowsASteadyLightWithinTheIssuesBound()
    {
        // Seeded lights of every size that a pre-exposed history holds, from 2^−10 to 2^10, with hues whose least channel
        // is a twentieth of the largest or more, among them the blue of the render spec's sky, frame noise from none to
        // 3 %, and starts up to 15 % above or below the light in each channel.
        var random = new Random(378);
        var cases = new List<(Vector3 Light, float Noise, Vector3 Start)>();
        for (int i = 0; i < 256; i++)
        {
            float level = MathF.Pow(2f, -10f + 20f * random.NextSingle());
            Vector3 hue = i % 8 == 0 ? new(0.05f, 0.2f, 1) : new(Share(random), Share(random), Share(random));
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

        static float Share(Random random) => 0.05f + 0.95f * random.NextSingle();
        static float Ratio(Random random) => 0.85f + 0.3f * random.NextSingle();

        string? Wrong((Vector3 History, Vector3 Light)[] means)
        {
            var wrong = new List<string>();
            float worstOfAll = 0;
            for (int i = 0; i < means.Length; i++)
            {
                (Vector3 history, Vector3 light) = means[i];
                float largest = MathF.Max(light.X, MathF.Max(light.Y, light.Z));
                Vector3 error = (history - light) / largest;
                float worst = MathF.Max(MathF.Abs(error.X), MathF.Max(MathF.Abs(error.Y), MathF.Abs(error.Z)));
                worstOfAll = MathF.Max(worstOfAll, worst);
                if (!(worst <= Bound))
                    wrong.Add($"case {i}: light {light}, noise {cases[i].Noise:P1}, history off by {worst:P2}");
            }

            TestReport.Write($"long history store: worst mean error {worstOfAll:P3} of the largest channel");
            return wrong.Count == 0
                ? null
                : $"{wrong.Count} of {means.Length} cases:\n{string.Join("\n", wrong.Take(12))}";
        }
    }

    [Fact]
    public void TheStoresMeanIsTheLightInEveryChannel()
    {
        // Seeded lights from 2^−10 to 2^10 of every hue, with channels down to 0, among them the blue of the render
        // spec's sky. Half of them put the largest channel in the last step below the next power of two, where the
        // largest channel's rounding can carry the word to the next exponent. Each case stores its light alone, with a
        // cap of 1 and no noise, so that the stored word's mean over the frames is the mean over the rounding's random
        // bits.
        var random = new Random(3780);
        var cases = new List<(Vector3 Light, float Noise, Vector3 Start)>();
        for (int i = 0; i < 256; i++)
        {
            int exponent = random.Next(-10, 10);
            float steps = i % 2 == 0 ? 511 + random.NextSingle() : 256 + 256 * random.NextSingle();
            float largest = MathF.ScaleB(steps, exponent - 8);
            Vector3 hue = i % 8 == 1 ? new(0.05f, 0.2f, 1) : new(Share(random), Share(random), 1);
            Vector3 light = largest * Shuffled(hue, i % 3);
            cases.Add((light, 0, light));
        }

        using var bench = new CalibrationBench(validation: true);
        CalibrationProbe probe = bench.LongHistoryStore(
            cases: cases,
            warm: 0,
            measured: Measured,
            cap: 1,
            check: Wrong
        );

        bench.Run(probe);

        probe.Check().Should().BeNull();
        string.Join("\n", bench.Device.Log.Snapshot()).Should().BeEmpty();

        // A channel's share of the largest: 0 one time in 8, else uniform from 0 to 1.
        static float Share(Random random) => random.Next(8) == 0 ? 0 : random.NextSingle();

        static Vector3 Shuffled(Vector3 v, int turn) =>
            turn switch
            {
                0 => v,
                1 => new(v.Z, v.X, v.Y),
                _ => new(v.Y, v.Z, v.X),
            };

        static string? Wrong((Vector3 History, Vector3 Light)[] means)
        {
            var wrong = new List<string>();
            for (int i = 0; i < means.Length; i++)
            {
                (Vector3 history, Vector3 light) = means[i];
                float largest = MathF.Max(light.X, MathF.Max(light.Y, light.Z));
                float step = MathF.ScaleB(1, MathF.ILogB(largest) - 8);
                Vector3 error = (history - light) / step;
                float worst = MathF.Max(MathF.Abs(error.X), MathF.Max(MathF.Abs(error.Y), MathF.Abs(error.Z)));
                if (!(worst <= StoreBound))
                    wrong.Add($"case {i}: light {light}, the mean off by {worst:F3} steps");
            }

            return wrong.Count == 0
                ? null
                : $"{wrong.Count} of {means.Length} cases:\n{string.Join("\n", wrong.Take(12))}";
        }
    }
}
