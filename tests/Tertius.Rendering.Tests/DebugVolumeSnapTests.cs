using System.Numerics;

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

    [Fact]
    public void AValueForEachOfTheThreeGridsMovesEachGridsSnap()
    {
        float[] moves = WithSwitch("0.1;0.2;0.3", DebugVolumeSnap.Selected);

        moves.Should().Equal(0.1f, 0.2f, 0.3f);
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
        float before = LightVolumePass.GridOrigin(latticeOrigin: 0.124, width: 0.25f, side: 16, snap: 0);
        float after = LightVolumePass.GridOrigin(latticeOrigin: 0.126, width: 0.25f, side: 16, snap: 0);

        before.Should().BeApproximately((float)Math.IEEERemainder(0.124, 0.25) - 2, 1e-6f);
        (before - after).Should().BeApproximately(0.25f - 0.002f, 1e-6f, "the grid moves by one cell at the snap");
    }

    [Fact]
    public void AMovedSnapKeepsTheOldPlacementForThatFractionOfACell()
    {
        // The move of 0.05 cells puts the snap 0.0125 m later, at 0.1375 m.
        float before = LightVolumePass.GridOrigin(latticeOrigin: 0.124, width: 0.25f, side: 16, snap: 0.05);
        float kept = LightVolumePass.GridOrigin(latticeOrigin: 0.130, width: 0.25f, side: 16, snap: 0.05);
        float after = LightVolumePass.GridOrigin(latticeOrigin: 0.140, width: 0.25f, side: 16, snap: 0.05);

        (kept - before).Should().BeApproximately(0.006f, 1e-6f, "the grid keeps its place in the camera's lattice");
        (kept - after).Should().BeApproximately(0.25f - 0.010f, 1e-6f, "the grid moves by one cell at the moved snap");
    }

    [Fact]
    public void AMovedSnapLeavesAPlacementAwayFromTheSnapAsItWas()
    {
        // The anchor lies a fifth of a cell from the lattice point 0 of a 0.25 m grid, far from the snaps at ±0.125 m.
        float moved = LightVolumePass.GridOrigin(latticeOrigin: 0.05, width: 0.25f, side: 16, snap: 0.05);
        float kept = LightVolumePass.GridOrigin(latticeOrigin: 0.05, width: 0.25f, side: 16, snap: 0);

        moved.Should().BeApproximately(kept, 1e-6f);
    }

    /// <summary>
    /// The camera stands at z = -0.30 m in its frame: 0.1 cells past the 0.5 m grid's snap at -0.25 m, and away from the
    /// snaps of the 0.25 m grid (-0.125 and -0.375 m) and of the 1 m grid (-0.5 m). A move of 0.4 cells for the 0.5 m
    /// grid alone keeps that grid where it stood before its snap, one cell along z, and leaves the other grids alone.
    /// </summary>
    [Fact]
    public void EachGridTakesTheMoveOfItsOwnValue()
    {
        Vector4[] plain = WithSwitch(value: null, GridsAtTheCamerasPlace);
        Vector4[] moved = WithSwitch(value: "0;0.4", GridsAtTheCamerasPlace);

        moved[0].Should().Be(plain[0], "the 0.25 m grid has no move");
        moved[2].Should().Be(plain[2], "the 1 m grid has no move");
        (moved[1].X, moved[1].Y, moved[1].W).Should().Be((plain[1].X, plain[1].Y, plain[1].W));
        MathF.Abs(moved[1].Z - plain[1].Z).Should().BeApproximately(0.5f, 1e-4f, "the 0.5 m grid keeps its old place");
    }

    private static Vector4[] GridsAtTheCamerasPlace()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Camera.Position = new(0, 0, -0.30f);
            scene.Camera.PreviousPosition = scene.Camera.Position;
            renderer.Render(scene, 1f);
            return renderer.ReadVolumeGrids();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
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
