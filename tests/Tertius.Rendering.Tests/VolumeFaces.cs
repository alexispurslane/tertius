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

    /// <summary>
    /// The probe's first value (volume_face_probe.comp: the captured area) summed over the upward (+y) faces of the
    /// level's cells whose centers lie at <paramref name="y"/> in the frame.
    /// </summary>
    public float UpwardArea(int level, float y)
    {
        Vector4 grid = grids[level];
        int side = Sides[level];
        int row = (int)MathF.Floor((y - camera.Y - grid.Y) / grid.W);
        float area = 0;
        if (row < 0 || row >= side)
            return area;
        for (int z = 0; z < side; z++)
        {
            for (int x = 0; x < side; x++)
                area += pixels[4 * IndexOf(level, (x, row, z), side: 2)];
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

    /// <summary>The frame place of the low corner of a grid cell of <paramref name="level"/>.</summary>
    public Vector3 CornerOf(int level, (int X, int Y, int Z) cell)
    {
        Vector4 grid = grids[level];
        return new Vector3(grid.X, grid.Y, grid.Z) + grid.W * new Vector3(cell.X, cell.Y, cell.Z) + camera;
    }

    private static int IndexOf(int level, (int X, int Y, int Z) cell, int side)
    {
        int first = 0;
        for (int finer = 0; finer < level; finer++)
            first += Sides[finer] * Sides[finer] * Sides[finer];
        int n = Sides[level];
        return (first + cell.X + n * (cell.Y + n * cell.Z)) * 6 + side;
    }
}
