namespace Tertius.Rendering.Tests;

/// <summary>The switch of the scene dump, TERTIUS_SCENE_DUMP (issue #291): which frames it names, and where it writes them.</summary>
public sealed class SceneDumpSwitchTests
{
    /// <summary>The switch names the shown frames before its first colon, and the folder after it, colons and all.</summary>
    [Fact]
    public void TheSwitchNamesTheFramesBeforeItsFirstColonAndTheFolderAfterIt()
    {
        SceneDump dump = SceneDump.Parse("100,356:/tmp/a:b")!;

        dump.Frames.Should().BeEquivalentTo([100, 356]);
        dump.Root.Should().Be("/tmp/a:b");
    }

    /// <summary>An absent or empty switch dumps nothing.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void AnAbsentOrEmptySwitchDumpsNothing(string? value) => SceneDump.Parse(value).Should().BeNull();

    /// <summary>A switch without frames, without a folder, or with a frame that is not a whole number from 0 names no dump, and says why.</summary>
    [Theory]
    [InlineData("/tmp/dump")]
    [InlineData("100:")]
    [InlineData(":/tmp/dump")]
    [InlineData("1,x:/tmp/dump")]
    [InlineData("-1:/tmp/dump")]
    public void AMalformedSwitchIsRefused(string value)
    {
        Action parse = () => SceneDump.Parse(value);

        parse.Should().Throw<ArgumentException>().WithMessage($"*{SceneDump.Variable}*");
    }

    /// <summary>Each renderer that dumps writes its frames into a folder of its own under the root, by the order in which the renderers first dump.</summary>
    [Fact]
    public void EachFrameOfEachRendererHasAFolderOfItsOwn() =>
        SceneDump.FolderOf(root: "/tmp/dump", renderer: 1, frame: 23).Should().Be("/tmp/dump/renderer-1/frame-23");
}
