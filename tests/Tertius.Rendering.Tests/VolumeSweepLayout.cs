using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The C# copy of the light volume's layout and sweep stencil, for tests that read the volume's buffers
/// (volume_layout.glsl and volume.glsl): the grids finest first, the cells of a grid x fastest, the field's index of a
/// cell and direction, the 32 sweep directions, the four taps of each direction and a sub-voxel DDA.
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
    public static int CellIndex(int level, (int X, int Y, int Z) c) => c.X + SideOf(level) * (c.Y + SideOf(level) * c.Z);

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
        return (
            v[0] * (1 - 2 * (octant & 1)),
            v[1] * (1 - 2 * ((octant >> 1) & 1)),
            v[2] * (1 - 2 * (octant >> 2))
        );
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

    /// <summary>The share of a cell (volume.glsl, cellShare): 1 inside, falling to 0 toward the grid's faces.</summary>
    public static float CellShare(int level, Vector4 grid, (int X, int Y, int Z) c)
    {
        Vector3 offset = Vector3.Abs(new Vector3(c.X + 0.5f, c.Y + 0.5f, c.Z + 0.5f) + new Vector3(grid.X, grid.Y, grid.Z) / grid.W);
        return Math.Clamp(0.5f * SideOf(level) - MathF.Max(offset.X, MathF.Max(offset.Y, offset.Z)), 0, 1);
    }

    /// <summary>Whether the sub-voxel <paramref name="voxel"/> of the level is marked.</summary>
    public static bool Marked(uint[] occupancy, int level, (int X, int Y, int Z) voxel)
    {
        (int vx, int vy, int vz) = voxel;
        int maxVox = SideOf(level) * 4;
        if (vx < 0 || vy < 0 || vz < 0 || vx >= maxVox || vy >= maxVox || vz >= maxVox)
            return false;
        int cell = FirstCellOf(level) + CellIndex(level, (vx >> 2, vy >> 2, vz >> 2));
        int bit = (vx & 3) + 4 * (vy & 3) + 16 * (vz & 3);
        return (occupancy[cell * 2 + (bit >> 5)] & (1u << (bit & 31))) != 0;
    }

    /// <summary>
    /// Whether the segment <paramref name="segment"/>, from A to B in sub-voxels of the level, crosses no
    /// marked sub-voxel: an Amanatides-Woo walk that steps from each sub-voxel to one that shares a face with it.
    /// </summary>
    public static bool SegmentClear(uint[] occupancy, int level, (Vector3 A, Vector3 B) segment)
    {
        (Vector3 a, Vector3 b) = segment;
        Vector3 w = b - a;
        int[] v = [(int)MathF.Floor(a.X), (int)MathF.Floor(a.Y), (int)MathF.Floor(a.Z)];
        int[] end = [(int)MathF.Floor(b.X), (int)MathF.Floor(b.Y), (int)MathF.Floor(b.Z)];
        float[] wk = [w.X, w.Y, w.Z];
        float[] ak = [a.X, a.Y, a.Z];
        int[] step = new int[3];
        float[] tMax = new float[3];
        float[] tDelta = new float[3];
        for (int k = 0; k < 3; k++)
        {
            step[k] = wk[k] > 0 ? 1 : -1;
            if (MathF.Abs(wk[k]) > 1e-9f)
            {
                tDelta[k] = MathF.Abs(1 / wk[k]);
                tMax[k] = (v[k] + (wk[k] > 0 ? 1 : 0) - ak[k]) / wk[k];
            }
            else
            {
                tDelta[k] = float.MaxValue;
                tMax[k] = float.MaxValue;
            }
        }
        while (true)
        {
            if (Marked(occupancy, level, (v[0], v[1], v[2])))
                return false;
            if (v[0] == end[0] && v[1] == end[1] && v[2] == end[2])
                return true;
            int k = 2;
            if (tMax[0] <= tMax[1] && tMax[0] <= tMax[2])
                k = 0;
            else if (tMax[1] <= tMax[2])
                k = 1;
            if (tMax[k] > 1)
                return true;
            v[k] += step[k];
            tMax[k] += tDelta[k];
        }
    }
}
