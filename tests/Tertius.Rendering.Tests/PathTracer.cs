using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The CPU path tracer of tools/pathtrace (tools/README.md, "Path-trace a frame"), built once per test process by its
/// build script into a folder of its own, and run on a dumped frame.
/// </summary>
internal static class PathTracer
{
    private static readonly Lazy<string> Program = new(Build);

    /// <summary>
    /// Runs <c>pt</c> on the dumped frame in <paramref name="dump"/> in <paramref name="mode"/>, with
    /// <paramref name="input"/> as its input of doubles (none for the mode <c>cam</c>, which takes
    /// <paramref name="window"/>), and <paramref name="samples"/> paths per point or pixel. Returns the output file's
    /// bytes. <paramref name="environment"/> sets the tracer's switches, such as <c>CONE</c>.
    /// </summary>
    public static byte[] Run(
        string dump,
        string mode,
        double[]? input,
        int samples,
        string window = "-",
        IReadOnlyDictionary<string, string>? environment = null
    )
    {
        string work = Directory.CreateTempSubdirectory("tertius-pt-").FullName;
        try
        {
            string inputPath = Path.Combine(work, "in.f64"),
                outputPath = Path.Combine(work, "out.bin");
            if (input != null)
                File.WriteAllBytes(inputPath, MemoryMarshal.AsBytes(input.AsSpan()).ToArray());
            string[] arguments =
            [
                dump,
                mode,
                input != null ? inputPath : window,
                outputPath,
                samples.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ];
            Execute(Program.Value, arguments, environment);
            return File.ReadAllBytes(outputPath);
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    /// <summary>The doubles that <see cref="Run"/> gives.</summary>
    public static double[] RunDoubles(
        string dump,
        string mode,
        double[] input,
        int samples,
        IReadOnlyDictionary<string, string>? environment = null
    ) =>
        MemoryMarshal
            .Cast<byte, double>(Run(dump: dump, mode: mode, input: input, samples: samples, environment: environment))
            .ToArray();

    /// <summary>The image of the mode <c>cam</c>: RGBA floats per pixel, row by row from the top.</summary>
    public static float[] RunCamera(string dump, int samples, string window = "-") =>
        MemoryMarshal
            .Cast<byte, float>(Run(dump: dump, mode: "cam", input: null, samples: samples, window: window))
            .ToArray();

    private static string Build()
    {
        string folder = Directory.CreateTempSubdirectory("tertius-pt-build-").FullName;
        Execute(
            "bash",
            [Path.Combine(path1: Gpu.RepositoryRoot, path2: "tools", path3: "pathtrace", path4: "build.sh"), folder]
        );
        return Path.Combine(folder, "pt");
    }

    private static void Execute(
        string program,
        string[] arguments,
        IReadOnlyDictionary<string, string>? environment = null
    )
    {
        var start = new ProcessStartInfo(program)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        foreach ((string name, string value) in environment ?? new Dictionary<string, string>())
            start.Environment[name] = value;
        using Process process =
            Process.Start(start) ?? throw new InvalidOperationException($"{program} did not start.");
        Task<string> error = process.StandardError.ReadToEndAsync();
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new InvalidOperationException(
                $"{program} {string.Join(' ', arguments)} failed with {process.ExitCode}: {error.Result}{output.Result}"
            );
    }
}
