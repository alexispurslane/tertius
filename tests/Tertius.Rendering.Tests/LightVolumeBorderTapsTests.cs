using System.Globalization;
using System.Text.RegularExpressions;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The list of taps that volume_source_border.comp computes (<see cref="LightVolumePass.BorderTaps"/>): each one names a
/// cell and a tap slot, cell | slot &lt;&lt; 16. The shader runs one invocation per entry and keeps its own checks, so the
/// list must hold every tap that those checks let through, and it may hold more. No GPU needed.
/// </summary>
public sealed class LightVolumeBorderTapsTests
{
    private const int HandoffSlot = 13;
    private static readonly int[] Sides = [16, 16, 18];

    [Fact]
    public void TheListHoldsExactlyTheTapsWhoseSourceCellLiesOutsideItsGrid()
    {
        HashSet<(int Cell, int Slot)> listed = [.. Listed().Where(tap => tap.Slot != HandoffSlot)];

        var expected = new HashSet<(int Cell, int Slot)>();
        foreach ((int level, int cell, int x, int y, int z) in Cells())
            for (int slot = 0; slot < 27; slot++)
            {
                if (slot == HandoffSlot)
                    continue;
                (int vx, int vy, int vz) = (slot % 3 - 1, slot / 3 % 3 - 1, slot / 9 - 1);
                if (!Inside(side: Sides[level], x: x - vx, y: y - vy, z: z - vz))
                    expected.Add((cell, slot));
            }

        // Set differences, not BeEquivalentTo: that matches each of the 43,368 taps against every other one by reflection,
        // which takes hours.
        expected.Except(listed).Should().BeEmpty("the shader marches every tap whose source cell is outside");
        listed.Except(expected).Should().BeEmpty("the shader marches no tap whose source cell is inside");
    }

    // A grid's place moves with the camera by less than a cell, and the snap switch of #75 moves it by less than one
    // more, so a cell's share falls below 1 only within two cells of a face.
    [Fact]
    public void TheListHoldsTheHandoffTapOfEveryCellWhoseShareCanFallBelowOne()
    {
        HashSet<int> handoffs = [.. Listed().Where(tap => tap.Slot == HandoffSlot).Select(tap => tap.Cell)];
        var random = new Random(130);

        var missing = new List<string>();
        for (int trial = 0; trial < 400; trial++)
        {
            double anchor = (random.NextDouble() * 2 - 1) * 5000;
            double snap = random.NextDouble() * 0.999;
            foreach ((int level, int cell, int x, int y, int z) in Cells())
            {
                if (level == 2)
                    continue;
                int side = Sides[level];
                float width = 0.25f * (1 << level);
                // The share's offset is the grid's corner in cells (volume.glsl, shareAt); one axis is enough, because
                // every axis gets the same kind of offset.
                float corner =
                    LightVolumePass.GridOrigin(latticeOrigin: anchor, width: width, side: side, snap: snap) / width;
                float reach = MathF.Max(
                    MathF.Abs(x + 0.5f + corner),
                    MathF.Max(MathF.Abs(y + 0.5f + corner), MathF.Abs(z + 0.5f + corner))
                );
                float share = Math.Clamp(0.5f * side - reach, 0, 1);
                if (share < 1 && !handoffs.Contains(cell))
                    missing.Add($"level {level} cell ({x}, {y}, {z}) at anchor {anchor}, snap {snap}");
            }
        }

        missing.Should().BeEmpty("the shader hands off every cell whose share is below 1 to the coarser grid");
    }

    [Fact]
    public void TheOuterGridHasNoHandoffTapBecauseNoCoarserGridTakesIt()
    {
        int outerFirst = Sides[0] * Sides[0] * Sides[0] + Sides[1] * Sides[1] * Sides[1];

        Listed().Where(tap => tap.Slot == HandoffSlot && tap.Cell >= outerFirst).Should().BeEmpty();
    }

    // Each listed handoff tap costs an invocation, so the list leaves out the cells more than two cells inside every face,
    // whose share stays 1 wherever the grid lies.
    [Fact]
    public void TheListLeavesOutTheHandoffTapOfEveryCellDeeperThanTheFadingShell()
    {
        HashSet<int> handoffs = [.. Listed().Where(tap => tap.Slot == HandoffSlot).Select(tap => tap.Cell)];

        Cells()
            .Where(cell =>
                Inside(side: Sides[cell.Level] - 4, x: cell.X - 2, y: cell.Y - 2, z: cell.Z - 2)
                && handoffs.Contains(cell.Cell)
            )
            .Should()
            .BeEmpty("a cell whose share stays 1 hands nothing to the coarser grid");
    }

    // The invocations of one wave march alike rays when the entries go slot by slot.
    [Fact]
    public void TheEntriesGoSlotBySlotSoAWaveMarchesAlikeRays() =>
        Listed().Select(tap => tap.Slot).Should().BeInAscendingOrder();

    [Fact]
    public void EachTapAppearsOnce() =>
        LightVolumePass.BorderTaps().Should().OnlyHaveUniqueItems("an invocation per entry would compute a tap twice");

    // A mover can stand near every border tap, and the buffer's later parts start after the list's last entry.
    [Fact]
    public void TheListOfTheMoversBorderTapsHasRoomForEveryBorderTapInTheBufferAndInTheShader()
    {
        string layout = File.ReadAllText(
            Path.Combine(Gpu.RepositoryRoot, "src", "Tertius.Rendering", "Shaders", "volume_layout.glsl")
        );
        Match room = Regex.Match(layout, @"const\s+int\s+ListedBorderTaps\s*=\s*([0-9]+)");
        int taps = LightVolumePass.BorderTaps().Length;

        LightVolumePass.ListedBorderTaps.Should().Be(taps);
        room.Success.Should().BeTrue("volume_layout.glsl declares the room of volume.moverList's second list");
        int.Parse(room.Groups[1].Value, CultureInfo.InvariantCulture).Should().Be(taps);
    }

    private static IEnumerable<(int Cell, int Slot)> Listed() =>
        LightVolumePass.BorderTaps().Select(entry => ((int)(entry & 0xffff), (int)(entry >> 16)));

    private static IEnumerable<(int Level, int Cell, int X, int Y, int Z)> Cells()
    {
        int first = 0;
        for (int level = 0; level < Sides.Length; level++)
        {
            int side = Sides[level];
            for (int i = 0; i < side * side * side; i++)
                yield return (level, first + i, i % side, i / side % side, i / (side * side));
            first += side * side * side;
        }
    }

    private static bool Inside(int side, int x, int y, int z) =>
        x >= 0 && y >= 0 && z >= 0 && x < side && y < side && z < side;
}
