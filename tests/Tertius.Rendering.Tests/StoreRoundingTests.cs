using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// How each path that stores a 32-bit float into a 16-bit float rounds on this driver (ticket t8-69v7, ARCHITECTURE.md,
/// "Portable Vulkan"). The Vulkan spec lets a conversion to a half float round toward zero or to the nearest. The probe
/// stores values that lie between two half floats through four paths: a compute shader's imageStore, a fragment
/// shader's write into a color attachment without a blend, an additive blend into one, and packHalf2x16. One test holds
/// every path to the spec: each value comes back as one of its two neighboring half floats. The other reports the
/// rounding of each path into the file that TERTIUS_STORE_ROUNDING_REPORT names, because the test runner shows no
/// output of a passing test. The report asserts nothing about the driver, so it is a measurement, not a test of the
/// engine: it skips unless the variable is set, as the GPU calibration does (ARCHITECTURE.md, "Portable Vulkan", holds
/// its table).
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class StoreRoundingTests
{
    private const int Width = 144,
        Height = 16;

    /// <summary>The number of cases in Shaders/store_rounding.glsl.</summary>
    private const int Cases = 36;

    // The table of Shaders/store_rounding.glsl: the bases, the half float spacing above each, and the shares of it.
    private static readonly float[] Bases = [1f, 1.0009765625f, 0.296875f, 100f, 100.0625f, 3000f];
    private static readonly float[] Spacings = [1f / 1024, 1f / 1024, 1f / 4096, 1f / 16, 1f / 16, 2f];
    private static readonly float[] Shares = [0.25f, 0.5f, 0.75f];

    /// <summary>The variable that names the report's file and turns the measurement on.</summary>
    private const string ReportVariable = "TERTIUS_STORE_ROUNDING_REPORT";

    [Fact]
    public void EachStorePathIntoAHalfFloatImageGivesOneOfTheTwoNeighboringHalfFloats()
    {
        // A path that gives a case's value unchanged stores into a 32-bit image and measures no rounding (issue #132).
        (string Path, float[] Image, int Channel)[] paths = Measure();

        foreach ((string path, float[] image, int channel) in paths)
            OutsideTheNeighbors(image, channel).Should().BeEmpty($"the {path} stores into a 16-bit float image");
    }

    [Fact]
    public void EachStorePathIntoAHalfFloatReportsItsRounding()
    {
        string? file = Environment.GetEnvironmentVariable(ReportVariable);
        Assert.SkipWhen(string.IsNullOrEmpty(file), $"Set {ReportVariable} to a file to measure the store paths.");
        ITestOutputHelper output = TestContext.Current.TestOutputHelper!;

        string report = string.Join(
            "\n",
            Measure().Select(path => $"{path.Path}: {Rounding(path.Image, path.Channel)}")
        );

        output.WriteLine(report);
        File.WriteAllText(file!, report + "\n");
    }

    /// <summary>
    /// Stores the cases through the four paths. Gives each path's image, RGBA per pixel with case c in pixel c of the
    /// first row, and the channel that holds the stored value.
    /// </summary>
    private static (string Path, float[] Image, int Channel)[] Measure()
    {
        float[] stored = ComputeStores();
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            screenTrace: ScreenTrace.Default,
            upscaling: new NoUpscaling()
        );
        try
        {
            var fragment = StoreRoundingProbe.On(renderer);
            renderer.Render(Gpu.Snapshot(Vector3.UnitY, starIrradiance: 0), 1f);

            (string Path, float[] Image, int Channel)[] paths =
            [
                ("compute imageStore", stored, 0),
                ("fragment write without a blend", fragment.ReadWritten(), 0),
                ("additive blend", fragment.ReadBlended(), 0),
                ("packHalf2x16", stored, 1),
            ];
            string.Join("\n", renderer.ValidationMessages).Should().BeEmpty();
            return paths;
        }
        finally
        {
            renderer.Dispose();
        }
    }

    /// <summary>
    /// The compute paths on a device of their own: the RGBA16F image that store_rounding_probe.comp writes, as floats,
    /// RGBA per texel. Case c is texel c.
    /// </summary>
    private static float[] ComputeStores()
    {
        using var bench = new CalibrationBench(validation: true);
        CalibrationProbe probe = bench.HalfImageStore("store_rounding_probe.comp", Cases);

        bench.Run(probe);

        string.Join("\n", bench.Device.Log.Snapshot()).Should().BeEmpty();
        return [.. probe.Results.AsSpan<Half>(4 * Cases).ToArray().Select(half => (float)half)];
    }

    /// <summary>
    /// The cases in channel <paramref name="channel"/> of <paramref name="image"/> that hold neither neighbor.
    /// </summary>
    private static List<string> OutsideTheNeighbors(float[] image, int channel)
    {
        List<string> outside = [];
        for (int c = 0; c < Cases; c++)
        {
            (float lower, float upper, float value) = Case(c);
            float actual = image[4 * c + channel];
            if (actual != lower && actual != upper)
                outside.Add($"{value:R} -> {actual:R}, not {lower:R} or {upper:R}");
        }
        return outside;
    }

    /// <summary>
    /// Case <paramref name="c"/> of Shaders/store_rounding.glsl: its two neighboring half floats and its value.
    /// </summary>
    private static (float Lower, float Upper, float Value) Case(int c)
    {
        float sign = c >= Cases / 2 ? -1 : 1;
        float spacing = Spacings[c % 6];
        float baseValue = Bases[c % 6];
        return (sign * baseValue, sign * (baseValue + spacing), sign * (baseValue + Shares[c / 6 % 3] * spacing));
    }

    /// <summary>
    /// The rounding that the cases in channel <paramref name="channel"/> of the first row of <paramref name="image"/> show:
    /// to the nearest with ties to even, to the nearest with ties away from zero, toward zero, or other, with the cases
    /// that fit none of them.
    /// </summary>
    private static string Rounding(float[] image, int channel)
    {
        bool nearestEven = true,
            nearestAway = true,
            towardZero = true;
        List<string> cases = [];
        for (int c = 0; c < Cases; c++)
        {
            (float lower, float upper, float value) = Case(c);
            float share = Shares[c / 6 % 3];
            float actual = image[4 * c + channel];
            float nearest = (float)(Half)value;
            nearestEven &= actual == nearest;
            nearestAway &= actual == (share < 0.5f ? lower : upper);
            towardZero &= actual == lower;
            cases.Add($"{value:R} -> {actual:R}");
        }
        if (nearestEven)
            return "to nearest, ties to even";
        if (nearestAway)
            return "to nearest, ties away from zero";
        if (towardZero)
            return "toward zero";
        return "other: " + string.Join(", ", cases);
    }
}
