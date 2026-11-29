using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Reads of the directional light volume's buffer after a frame, for the tests of walls (issue #47): the shape of the
/// grids as volume_layout.glsl gives it, the surface buckets' plates, the cells' outgoing light and the filtered lobes.
/// </summary>
internal static class VolumeBufferReads
{
    private const int Directions = 32;
    private static readonly int[] Sides = [16, 16, 18];

    /// <summary>The reference point of every cell, in cell widths from its lowest corner (volume.glsl, CellReference).</summary>
    private const float Reference = 33f / 64;

    private static int FirstCellOf(int level) => level * 16 * 16 * 16;

    private static int CellIndex(int level, int x, int y, int z) => x + Sides[level] * (y + Sides[level] * z);

    private static float Float(uint[] words, uint byteOffset, int index) =>
        BitConverter.UInt32BitsToSingle(words[(int)(byteOffset / 4) + index]);

    /// <summary>
    /// The largest red of a filtered diffuse lobe that reads at a place outside the box from <paramref name="lo"/> to
    /// <paramref name="hi"/> (m), in the grid <paramref name="level"/> of the last frame, as a share of the largest red
    /// outgoing light of a cell whose reference point lies inside the box. A lobe of a cell face with surface reads at its
    /// plate's place (1/64 cell in front of the plate's mean point), and a lobe of a cell face without surface at the cell's
    /// reference point. So a lobe of the box's inner face reads inside the box, even when its cell's reference point lies
    /// outside. <paramref name="eye"/> is the camera's position (m), which the grids' corners are relative to. Where names
    /// the cell and the cell face of that largest read, and the world place (m) where it reads.
    /// </summary>
    internal static (double Share, string Where) LargestReadOutside(
        VulkanRenderer renderer,
        int level,
        Vector3 eye,
        Vector3 lo,
        Vector3 hi
    )
    {
        uint[] words = renderer.ReadVolumeWords();
        float[] filtered = renderer.ReadVolumeFiltered();
        Vector4 grid = new(
            x: Float(words, 0, 4 * level),
            y: Float(words, 0, 4 * level + 1),
            z: Float(words, 0, 4 * level + 2),
            w: Float(words, 0, 4 * level + 3)
        );
        Vector3 corner = eye + new Vector3(grid.X, grid.Y, grid.Z);
        bool Inside(Vector3 p) => p.X > lo.X && p.Y > lo.Y && p.Z > lo.Z && p.X < hi.X && p.Y < hi.Y && p.Z < hi.Z;
        int side = Sides[level];
        float inside = 0,
            outside = 0;
        string where = "nowhere";
        for (int z = 0; z < side; z++)
        for (int y = 0; y < side; y++)
        for (int x = 0; x < side; x++)
        {
            int cell = FirstCellOf(level) + CellIndex(level: level, x: x, y: y, z: z);
            Vector3 reference = corner + (new Vector3(x, y, z) + new Vector3(Reference)) * grid.W;
            if (Inside(reference))
            {
                for (int d = 0; d < Directions; d++)
                    inside = Math.Max(inside, Outgoing(words: words, level: level, cell: cell, direction: d));
                continue;
            }
            for (int face = 0; face < 6; face++)
            {
                Vector3 place = reference;
                if (PlaceOfPlate(words: words, bucket: cell * 6 + face, place: out Vector3 inCell))
                    place = corner + (new Vector3(x, y, z) + inCell) * grid.W;
                if (!Inside(place) && filtered[cell * 48 + 4 * face] > outside)
                {
                    outside = filtered[cell * 48 + 4 * face];
                    where = $"cell ({x}, {y}, {z}) face {face} reading at {place:F3} m";
                }
            }
        }
        return (outside / Math.Max(inside, 1e-9f), where);
    }

    /// <summary>
    /// The plate of the cell face <paramref name="side"/> of the cell of grid <paramref name="level"/> that holds the point
    /// <paramref name="world"/> (m), in the last frame: its estimated rectangle (volume.glsl, bucketPlate) and the one that
    /// the plate pass decided (volume_plates.comp), each as low u, low v, high u, high v in cell widths, and the number of
    /// edges that moved. <paramref name="eye"/> is the camera's position (m).
    /// </summary>
    internal static (Vector4 Estimate, Vector4 Decided, uint Moved) ExtentAt(
        VulkanRenderer renderer,
        int level,
        Vector3 eye,
        Vector3 world,
        int side
    )
    {
        uint[] words = renderer.ReadVolumeWords();
        Vector4 grid = new(
            x: Float(words, 0, 4 * level),
            y: Float(words, 0, 4 * level + 1),
            z: Float(words, 0, 4 * level + 2),
            w: Float(words, 0, 4 * level + 3)
        );
        Vector3 local = (world - eye - new Vector3(grid.X, grid.Y, grid.Z)) / grid.W;
        int x = (int)MathF.Floor(local.X),
            y = (int)MathF.Floor(local.Y),
            z = (int)MathF.Floor(local.Z);
        int bucket = (FirstCellOf(level) + CellIndex(level: level, x: x, y: y, z: z)) * 6 + side;
        int at = (int)(LightVolumePass.SurfacesOffset / 4) + bucket * 16;
        int area = (int)words[at + 3];
        Vector3 oriented = new((int)words[at], (int)words[at + 1], (int)words[at + 2]);
        Vector3 point = new Vector3((int)words[at + 12], (int)words[at + 13], (int)words[at + 14]) / (256f * area);
        var magnitude = Vector3.Abs(oriented);
        int axis = (magnitude.X >= MathF.Max(magnitude.Y, magnitude.Z), magnitude.Y >= magnitude.Z) switch
        {
            (true, _) => 0,
            (_, true) => 1,
            _ => 2,
        };
        Vector2 center = new(point[(axis + 1) % 3], point[(axis + 2) % 3]);
        var reach = Vector2.Clamp(Vector2.Min(center, Vector2.One - center), Vector2.Zero, new(0.5f));
        Vector4 estimate = new(center - reach, (center + reach).X, (center + reach).Y);
        int extent = (int)(LightVolumePass.PlateExtentsOffset / 4) + bucket * 4;
        static Vector2 Unpack(uint word) => new((word & 65535) / 65535f, (word >> 16) / 65535f);
        Vector2 low = Unpack(words[extent]),
            high = Unpack(words[extent + 1]);
        return (estimate, new(low, high.X, high.Y), words[extent + 3]);
    }

    // The place where a cell face's plate reads, in cell widths from its cell's lowest corner: the plate's mean point
    // moved 1/64 cell along its mean normal (volume_filter.comp, incidentAtReader). False if the cell face has no plate.
    private static bool PlaceOfPlate(uint[] words, int bucket, out Vector3 place)
    {
        place = default;
        int at = (int)(LightVolumePass.SurfacesOffset / 4) + bucket * 16;
        int area = (int)words[at + 3];
        Vector3 oriented = new((int)words[at], (int)words[at + 1], (int)words[at + 2]);
        if (area <= 0 || oriented == Vector3.Zero)
            return false;
        Vector3 moment = new((int)words[at + 12], (int)words[at + 13], (int)words[at + 14]);
        place = moment / (256f * area) + Vector3.Normalize(oriented) / 64;
        return true;
    }

    // The red outgoing radiance of a cell along a direction, as the sweep left it: the high half float of the field's
    // first word.
    private static float Outgoing(uint[] words, int level, int cell, int direction)
    {
        int side = Sides[level];
        int local = cell - FirstCellOf(level);
        int index = Directions * FirstCellOf(level) + direction * side * side * side + local;
        uint word = words[(int)(LightVolumePass.FieldOffset / 4) + index * 4];
        return (float)BitConverter.UInt16BitsToHalf((ushort)(word >> 16));
    }

    /// <summary>
    /// The stored link (volume.glsl, packLink) from the neighbor at <paramref name="offset"/> to the cell
    /// <paramref name="cell"/> of <paramref name="level"/>, in the buffer's <paramref name="words"/>: its pass share and the
    /// sent shares of its sending plates, the largest first.
    /// </summary>
    public static (float Passing, float[] Sent) StoredLink(
        uint[] words,
        int level,
        (int X, int Y, int Z) cell,
        (int X, int Y, int Z) offset
    )
    {
        int slot = (offset.X + 1) + 3 * (offset.Y + 1) + 9 * (offset.Z + 1);
        int index = (FirstCellOf(level) + CellIndex(level: level, x: cell.X, y: cell.Y, z: cell.Z)) * 27 + slot;
        int at = (int)(LightVolumePass.LinksOffset / 4) + 4 * index;
        uint head = words[at];
        int senders = (int)(head >> 16 & 3u);
        return (
            (head & 65535u) / 65535f,
            [.. Enumerable.Range(1, senders).Select(i => (words[at + i] >> 17) / 32767f)]
        );
    }
}
