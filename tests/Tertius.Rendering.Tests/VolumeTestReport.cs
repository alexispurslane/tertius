namespace Tertius.Rendering.Tests;

/// <summary>
/// The measurements that the light volume's tests report (issues #42 and #47): each line goes to the test's output and,
/// if TERTIUS_VOLUME_REPORT names a file, to the end of that file, because the test runner shows no output of a test
/// that passes.
/// </summary>
internal static class VolumeTestReport
{
    private const string ReportVariable = "TERTIUS_VOLUME_REPORT";

    private static readonly Lock FileLock = new();

    /// <summary>Reports <paramref name="line"/>.</summary>
    public static void Write(string line)
    {
        TestContext.Current.TestOutputHelper?.WriteLine(line);
        if (Environment.GetEnvironmentVariable(ReportVariable) is not { Length: > 0 } file)
            return;
        lock (FileLock)
            File.AppendAllText(file, line + Environment.NewLine);
    }
}
