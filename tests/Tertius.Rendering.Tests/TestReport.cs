namespace Tertius.Rendering.Tests;

/// <summary>
/// The measurements that a test reports: each line goes to the test's output and, if TERTIUS_TEST_REPORT names a file, to
/// the end of that file, because the test runner shows no output of a test that passes.
/// </summary>
internal static class TestReport
{
    private const string ReportVariable = "TERTIUS_TEST_REPORT";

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
