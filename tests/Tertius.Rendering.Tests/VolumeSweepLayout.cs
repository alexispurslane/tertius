using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The C# copy of the light volume's layout, for tests that read the volume's buffers (volume_layout.glsl and
/// volume.glsl): the grids finest first, the cells of a grid x fastest, the field's index of a cell and direction, and
/// the 32 directions.
/// </summary>
internal static class VolumeSweepLayout
{
    public const int Levels = 3;
    public const int Directions = 32;
    public const int CellCount = 14024;

    /// <summary>
    /// Whether the trace's hit word <paramref name="word"/> takes a plane's light (volume_trace.glsl): not the sky's
    /// 0xffffffff, and without the blocked bit 17.
    /// </summary>
    public static bool TakesLight(uint word) => word != 0xffffffffu && (word & (1u << 17)) == 0;

    /// <summary>The cells per axis of <paramref name="level"/>'s grid.</summary>
    public static int SideOf(int level) => level == Levels - 1 ? 18 : 16;

    /// <summary>The global index of the first cell of <paramref name="level"/>.</summary>
    public static int FirstCellOf(int level) => level * 4096;

    /// <summary>The index of a cell within its level.</summary>
    public static int CellIndex(int level, (int X, int Y, int Z) c) =>
        c.X + SideOf(level) * (c.Y + SideOf(level) * c.Z);

    /// <summary>The index of the field and of the trace's hit word of one cell and direction.</summary>
    public static int FieldIndex(int level, int direction, int local) =>
        Directions * FirstCellOf(level) + direction * SideOf(level) * SideOf(level) * SideOf(level) + local;

    /// <summary>
    /// The step of direction <paramref name="d"/>: the direction in which its light travels. Its ray runs the other way.
    /// </summary>
    public static (int X, int Y, int Z) DirectionStep(int d)
    {
        int octant = d / 4;
        int major = d % 4;
        int[] v = [1, 1, 1];
        if (major < 3)
            v[major] = 3;
        return (v[0] * (1 - 2 * (octant & 1)), v[1] * (1 - 2 * ((octant >> 1) & 1)), v[2] * (1 - 2 * (octant >> 2)));
    }

    /// <summary>The share of a cell (volume.glsl, cellShare): 1 inside, falling to 0 toward the grid's faces.</summary>
    public static float CellShare(int level, Vector4 grid, (int X, int Y, int Z) c)
    {
        var offset = Vector3.Abs(
            new Vector3(c.X + 0.5f, c.Y + 0.5f, c.Z + 0.5f) + new Vector3(grid.X, grid.Y, grid.Z) / grid.W
        );
        return Math.Clamp(0.5f * SideOf(level) - MathF.Max(offset.X, MathF.Max(offset.Y, offset.Z)), 0, 1);
    }
}
