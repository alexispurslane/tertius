namespace Tertius.Core.Tests;

/// <summary>
/// <see cref="FrameHandle.Id"/>, the frame's id in a render snapshot: the renderer keeps its environment maps by these
/// ids, so two live frames never share one, and a frame that reuses a row is a new frame to the maps.
/// </summary>
public sealed class FrameHandleIdTests
{
    [Fact]
    public void AFrameThatReusesARowGetsANewId()
    {
        var first = new FrameHandle(Entity: new(Index: 7, Generation: 1), Index: 3, Generation: 1);
        var reused = new FrameHandle(Entity: new(Index: 9, Generation: 1), Index: 3, Generation: 2);

        Assert.NotEqual(first.Id, reused.Id);
    }

    [Fact]
    public void FramesInTwoRowsOfOneGenerationHaveTwoIds()
    {
        var a = new FrameHandle(Entity: new(Index: 7, Generation: 1), Index: 3, Generation: 1);
        var b = new FrameHandle(Entity: new(Index: 7, Generation: 1), Index: 4, Generation: 1);

        Assert.NotEqual(a.Id, b.Id);
    }

    [Fact]
    public void TheIdDependsOnlyOnTheRow()
    {
        // The entity that owns the frame is not part of the id: the row and its generation name the frame.
        var owned = new FrameHandle(Entity: new(Index: 7, Generation: 1), Index: 3, Generation: 2);
        var sameRow = new FrameHandle(Entity: new(Index: 8, Generation: 5), Index: 3, Generation: 2);

        Assert.Equal(owned.Id, sameRow.Id);
    }
}
