namespace Tertius.Rendering.Tests;

/// <summary>
/// The debug switch TERTIUS_DEBUG_VOLUME_SNAP (#75, <see cref="DebugVolumeSnap"/>): it moves the camera's place at which
/// each grid of the light volume snaps by a fraction of a cell toward the camera frame's negative axes, so a camera that
/// walks toward -z keeps a grid's old placement that much longer. Two placements of a grid are both legal while the camera stands at a snap, so a walk with the switch against a walk without
/// it shows what the grid's placement alone changes in the picture.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class DebugVolumeSnapTests
{
    private const string Switch = "TERTIUS_DEBUG_VOLUME_SNAP";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void UnsetAndEmptyMoveNoGridsSnap(string? value)
    {
        float[] moves = WithSwitch(value, DebugVolumeSnap.Selected);

        moves.Should().Equal(0f, 0f, 0f);
    }

    [Fact]
    public void EachValueMovesItsGridsSnapFinestFirst()
    {
        float[] moves = WithSwitch("0;0.05", DebugVolumeSnap.Selected);

        moves.Should().Equal(0f, 0.05f, 0f);
    }

    [Theory]
    [InlineData("half")]
    [InlineData("0;0;0;0.1")]
    [InlineData("-0.05")]
    [InlineData("1")]
    [InlineData("NaN")]
    public void AValueThatIsNotAFractionOfACellPerGridIsRefused(string value)
    {
        Action select = () => WithSwitch(value, DebugVolumeSnap.Selected);

        select.Should().Throw<ArgumentException>().WithMessage("*TERTIUS_DEBUG_VOLUME_SNAP*");
    }

    [Fact]
    public void WithNoMoveAGridSnapsWhereTheCameraCrossesTheMiddleBetweenTwoCellCorners()
    {
        // A 0.25 m grid of 16 cells: the anchor's coordinate crosses 0.125 m, half a cell, at the snap.
        float before = LightVolumePass.GridOrigin(anchor: 0.124, width: 0.25f, side: 16, snap: 0);
        float after = LightVolumePass.GridOrigin(anchor: 0.126, width: 0.25f, side: 16, snap: 0);

        before.Should().BeApproximately((float)Math.IEEERemainder(0.124, 0.25) - 2, 1e-6f);
        (before - after).Should().BeApproximately(0.25f - 0.002f, 1e-6f, "the grid moves by one cell at the snap");
    }

    [Fact]
    public void AMovedSnapKeepsTheOldPlacementForThatFractionOfACell()
    {
        // The move of 0.05 cells puts the snap 0.0125 m later, at 0.1375 m.
        float before = LightVolumePass.GridOrigin(anchor: 0.124, width: 0.25f, side: 16, snap: 0.05);
        float kept = LightVolumePass.GridOrigin(anchor: 0.130, width: 0.25f, side: 16, snap: 0.05);
        float after = LightVolumePass.GridOrigin(anchor: 0.140, width: 0.25f, side: 16, snap: 0.05);

        (kept - before).Should().BeApproximately(0.006f, 1e-6f, "the grid keeps its place in the camera's lattice");
        (kept - after).Should().BeApproximately(0.25f - 0.010f, 1e-6f, "the grid moves by one cell at the moved snap");
    }

    private static T WithSwitch<T>(string? value, Func<T> action)
    {
        string? previous = Environment.GetEnvironmentVariable(Switch);
        Environment.SetEnvironmentVariable(Switch, value);
        try
        {
            return action();
        }
        finally
        {
            Environment.SetEnvironmentVariable(Switch, previous);
        }
    }
}
