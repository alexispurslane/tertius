using AwesomeAssertions;
using Tertius.TestRecord;

namespace Tertius.Slop.Tests;

/// <summary>
/// How the end of a full test run settles its test record (tools/README.md, "The test record"): a failed run deletes
/// the record, also where its folder does not exist yet (issue #31), and a passed run writes the code hash.
/// </summary>
public sealed class TestRecorderTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("tertius-test-record-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    /// <summary>The record file of a project in a worktree's git folder whose tertius-tested folder does not exist yet.</summary>
    private string RecordWithoutFolder => Path.Combine(
        path1: root,
        path2: "tertius-tested",
        path3: "Checked",
        path4: "Tertius.Rendering.Tests"
    );

    [Fact]
    public void AFailedRunWithNoRecordFolderEndsWithoutAnErrorAndRecordsNothing()
    {
        string record = RecordWithoutFolder;

        TestRecorder.Settle(record: record, tree: "tree", passed: 4075, failed: 9);

        File.Exists(record).Should().BeFalse("a failed run never records a pass");
    }

    [Fact]
    public void AFailedRunDeletesTheRecordOfAnEarlierPass()
    {
        string record = RecordWithoutFolder;
        Directory.CreateDirectory(Path.GetDirectoryName(record)!);
        File.WriteAllText(record, "old tree\n");

        TestRecorder.Settle(record: record, tree: "tree", passed: 4075, failed: 1);

        File.Exists(record).Should().BeFalse("a flaky failure must not hide behind an old pass");
    }

    [Fact]
    public void APassedRunWritesTheCodeHashIntoANewRecordFolder()
    {
        string record = RecordWithoutFolder;

        TestRecorder.Settle(record: record, tree: "tree", passed: 4075, failed: 0);

        File.ReadAllText(record).Should().Be("tree\n");
    }

    [Fact]
    public void ARunWithNoTestLeavesTheRecordAsItWas()
    {
        string record = RecordWithoutFolder;
        Directory.CreateDirectory(Path.GetDirectoryName(record)!);
        File.WriteAllText(record, "old tree\n");

        TestRecorder.Settle(record: record, tree: "tree", passed: 0, failed: 0);

        File.ReadAllText(record).Should().Be("old tree\n");
    }
}
