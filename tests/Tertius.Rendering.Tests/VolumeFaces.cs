using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The light volume's cell faces as a probe wrote them (one pixel per face at its bucket index, row after row, as
/// volume_face_probe.comp does), with each face's cell placed in the camera's frame. The cell order copies
/// volume_layout.glsl: the grids finest first, each with its cells x fastest, then y, then z, and six faces per cell
/// in the order +x, -x, +y, -y, +z, -z. A grid's low corner is camera-relative, and the camera stands at
/// <paramref name="camera"/> in its frame, so a cell's place in the frame is its camera-relative place plus the camera's.
/// </summary>
internal sealed class VolumeFaces(float[] pixels, Vector4[] grids, Vector3 camera)
{
    private static readonly int[] Sides = [16, 16, 18];

    /// <summary>The probe's four values of the face on <paramref name="side"/> of the cell that holds the frame point.</summary>
    public Vector4 At(int level, Vector3 framePoint, int side)
    {
        int k = IndexOf(level, CellOf(level, framePoint), side);
        return new(x: pixels[4 * k], y: pixels[4 * k + 1], z: pixels[4 * k + 2], w: pixels[4 * k + 3]);
    }

    /// <summary>The cell width of <paramref name="level"/>'s grid, in m.</summary>
    public float WidthOf(int level) => grids[level].W;

    /// <summary>
    /// The frame place on <paramref name="axis"/> of the level's low or high border plane, on the grid's lattice, where
    /// authored content would put a wall: the camera-relative corner rounds near it, not on it.
    /// </summary>
    public float BorderOf(int level, int axis, bool high)
    {
        Vector4 grid = grids[level];
        float border = OnAxis(camera, axis) + OnAxis(Corner(grid), axis) + (high ? Sides[level] * grid.W : 0);
        return MathF.Round(border / grid.W) * grid.W;
    }

    /// <summary>
    /// The captured area, in the probe's units (4096 per cell face), of a plane square across <paramref name="axis"/>
    /// that the frame's axis line crosses at its middle, <paramref name="halfSpan"/> m to each side, inside the level's
    /// grid on the two other axes.
    /// </summary>
    public float AreaWithin(int level, int axis, float halfSpan)
    {
        Vector4 grid = grids[level];
        float area = 4096 / (grid.W * grid.W);
        for (int across = 0; across < 3; across++)
        {
            if (across == axis)
                continue;
            float low = OnAxis(camera, across) + OnAxis(Corner(grid), across);
            float high = low + Sides[level] * grid.W;
            area *= MathF.Max(0, MathF.Min(high, halfSpan) - MathF.Max(low, -halfSpan));
        }
        return area;
    }

    /// <summary>The grid cell of <paramref name="level"/> that holds the frame point.</summary>
    public (int X, int Y, int Z) CellOf(int level, Vector3 framePoint)
    {
        Vector4 grid = grids[level];
        Vector3 c = (framePoint - camera - new Vector3(grid.X, grid.Y, grid.Z)) / grid.W;
        return ((int)MathF.Floor(c.X), (int)MathF.Floor(c.Y), (int)MathF.Floor(c.Z));
    }

    /// <summary>
    /// The probe's first value (volume_face_probe.comp: the captured area) summed over the faces on
    /// <paramref name="side"/> (0 to 5: +x, -x, +y, -y, +z, -z) of the level's cells whose centers lie at
    /// <paramref name="onAxis"/> in the frame on <paramref name="axis"/> (0 to 2: x, y, z).
    /// </summary>
    public float LayerArea(int level, int axis, float onAxis, int side)
    {
        Vector4 grid = grids[level];
        int n = Sides[level];
        float corner = OnAxis(Corner(grid), axis);
        float cameraOnAxis = OnAxis(camera, axis);
        int layer = (int)MathF.Floor((onAxis - cameraOnAxis - corner) / grid.W);
        if (layer < 0 || layer >= n)
            throw new ArgumentOutOfRangeException(nameof(onAxis), onAxis, $"no layer of grid {level} lies there");
        float area = 0;
        for (int b = 0; b < n; b++)
        {
            for (int a = 0; a < n; a++)
            {
                (int X, int Y, int Z) cell = axis switch
                {
                    0 => (layer, a, b),
                    1 => (a, layer, b),
                    _ => (a, b, layer),
                };
                area += pixels[4 * IndexOf(level, cell, side)];
            }
        }
        return area;
    }

    /// <summary>
    /// The probe's first value (the captured area, 4096 per cell face) summed over the faces on <paramref name="side"/>
    /// of every cell of the level's grid.
    /// </summary>
    public float SideArea(int level, int side)
    {
        int n = Sides[level];
        float area = 0;
        for (int z = 0; z < n; z++)
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
            area += pixels[4 * IndexOf(level, (x, y, z), side)];
        return area;
    }

    /// <summary>The component of <paramref name="v"/> on <paramref name="axis"/> (0 to 2: x, y, z).</summary>
    public static float OnAxis(Vector3 v, int axis) =>
        axis switch
        {
            0 => v.X,
            1 => v.Y,
            _ => v.Z,
        };

    // A grid's low corner, camera-relative.
    private static Vector3 Corner(Vector4 grid) => new(grid.X, grid.Y, grid.Z);

    private static int IndexOf(int level, (int X, int Y, int Z) cell, int side)
    {
        int first = 0;
        for (int finer = 0; finer < level; finer++)
            first += Sides[finer] * Sides[finer] * Sides[finer];
        int n = Sides[level];
        return (first + cell.X + n * (cell.Y + n * cell.Z)) * 6 + side;
    }
}
