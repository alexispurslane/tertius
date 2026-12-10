using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The C# copy of the light volume's layout and sweep stencil, for tests that read the volume's buffers
/// (volume_layout.glsl and volume.glsl): the grids finest first, the cells of a grid x fastest, the field's index of a
/// cell and direction, the 32 sweep directions and the four taps of each direction.
/// </summary>
internal static class VolumeSweepLayout
{
    public const int Levels = 3;
    public const int Directions = 32;
    public const int CellCount = 14024;
    public const int HandOffSlot = 13;

    /// <summary>The cells per axis of <paramref name="level"/>'s grid.</summary>
    public static int SideOf(int level) => level == Levels - 1 ? 18 : 16;

    /// <summary>The global index of the first cell of <paramref name="level"/>.</summary>
    public static int FirstCellOf(int level) => level * 4096;

    /// <summary>The index of a cell within its level.</summary>
    public static int CellIndex(int level, (int X, int Y, int Z) c) =>
        c.X + SideOf(level) * (c.Y + SideOf(level) * c.Z);

    /// <summary>The index of the field and of the sweep's prepared words of one cell and direction.</summary>
    public static int FieldIndex(int level, int direction, int local) =>
        Directions * FirstCellOf(level) + direction * SideOf(level) * SideOf(level) * SideOf(level) + local;

    /// <summary>The tap slot of the tap vector <paramref name="v"/>, each component in {-1, 0, 1}.</summary>
    public static int TapSlot((int X, int Y, int Z) v) => v.X + 1 + 3 * (v.Y + 1) + 9 * (v.Z + 1);

    /// <summary>The step of sweep direction <paramref name="d"/>: the direction in which its light travels.</summary>
    public static (int X, int Y, int Z) DirectionStep(int d)
    {
        int octant = d / 4;
        int major = d % 4;
        int[] v = [1, 1, 1];
        if (major < 3)
            v[major] = 3;
        return (v[0] * (1 - 2 * (octant & 1)), v[1] * (1 - 2 * ((octant >> 1) & 1)), v[2] * (1 - 2 * (octant >> 2)));
    }

    /// <summary>
    /// Tap <paramref name="i"/> of the sweep in direction <paramref name="step"/>: its stencil weight, and the offset from
    /// a cell to the cell whose light it takes.
    /// </summary>
    public static (float Fraction, (int X, int Y, int Z) Offset) SweepTap((int X, int Y, int Z) step, int i)
    {
        int[] s = [step.X, step.Y, step.Z];
        int[] m = [Math.Abs(step.X), Math.Abs(step.Y), Math.Abs(step.Z)];
        int axis = 2;
        if (m[0] >= Math.Max(m[1], m[2]))
            axis = 0;
        else if (m[1] >= m[2])
            axis = 1;
        int u = (axis + 1) % 3,
            v = (axis + 2) % 3;
        float shiftU = (float)m[u] / m[axis],
            shiftV = (float)m[v] / m[axis];
        int cornerU = i % 2,
            cornerV = i / 2;
        float weight = (cornerU == 1 ? shiftU : 1 - shiftU) * (cornerV == 1 ? shiftV : 1 - shiftV);
        int[] offset = new int[3];
        offset[axis] = -Math.Sign(s[axis]);
        offset[u] = -cornerU * Math.Sign(s[u]);
        offset[v] = -cornerV * Math.Sign(s[v]);
        return (weight, (offset[0], offset[1], offset[2]));
    }

    /// <summary>
    /// The solid angle of direction <paramref name="d"/>'s cone, in sr (volume.glsl, THE CONES): the diagonal cone is the
    /// spherical triangle whose corners lie as near the diagonal source as two tilted ones, and each tilted cone takes a
    /// third of the rest of the octant's π/2 sr.
    /// </summary>
    public static double ConeSolidAngle(int d)
    {
        static Vector3 Unit((int X, int Y, int Z) s) => Vector3.Normalize(new(s.X, s.Y, s.Z));
        Vector3 diagonal = Unit(DirectionStep(3));
        var corners = new Vector3[3];
        for (int i = 0; i < 3; i++)
        {
            var corner = Vector3.Normalize(
                Vector3.Cross(diagonal - Unit(DirectionStep(i)), diagonal - Unit(DirectionStep((i + 1) % 3)))
            );
            corners[i] = Vector3.Dot(corner, diagonal) < 0 ? -corner : corner;
        }
        double triple = Math.Abs(Vector3.Dot(corners[0], Vector3.Cross(corners[1], corners[2])));
        double cosines =
            Vector3.Dot(corners[0], corners[1])
            + Vector3.Dot(corners[1], corners[2])
            + Vector3.Dot(corners[2], corners[0]);
        double diagonalCone = 2 * Math.Atan2(triple, 1 + cosines);
        return d % 4 == 3 ? diagonalCone : (Math.PI / 2 - diagonalCone) / 3;
    }

    /// <summary>
    /// The share of a cell (volume.glsl, cellShare): 1 inside a finer grid, falling to 0 toward its faces, and 1 in every
    /// cell of the outer grid, which has no fade.
    /// </summary>
    public static float CellShare(int level, Vector4 grid, (int X, int Y, int Z) c)
    {
        if (level == Levels - 1)
            return 1;
        var offset = Vector3.Abs(
            new Vector3(c.X + 0.5f, c.Y + 0.5f, c.Z + 0.5f) + new Vector3(grid.X, grid.Y, grid.Z) / grid.W
        );
        return Math.Clamp(0.5f * SideOf(level) - MathF.Max(offset.X, MathF.Max(offset.Y, offset.Z)), 0, 1);
    }
}
