using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// PROTOTYPE of #47, research code: the diagnosis of the closed box's leak onto a floor. It runs only when
/// TERTIUS_WALL_DIAGNOSIS is set. It reads the volume's buffer after the frame of
/// <see cref="VolumeWallTests.ClosedBoxOnAFloor"/> and repeats on the CPU the link of every tap into each cell whose
/// reference point lies outside the box (volume.glsl, plateOf, stopped, linkTo). So it can say whether the red light of
/// such a cell came through a tap's pass share from a cell inside the box or a wall, or as the shown light of a plate.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class VolumeWallDiagnosis
{
    private const int Directions = 32;
    private static readonly int[] Sides = [16, 16, 18];
    private const float Reference = 17f / 32;

    private static void Report(string line) => TestContext.Current.TestOutputHelper?.WriteLine(line);

    private static int FirstCellOf(int level) => level * 16 * 16 * 16;

    private static int CellIndex(int level, Int3 c) => c.X + Sides[level] * (c.Y + Sides[level] * c.Z);

    private static bool WithinGrid(int level, Int3 c) =>
        c.X >= 0 && c.Y >= 0 && c.Z >= 0 && c.X < Sides[level] && c.Y < Sides[level] && c.Z < Sides[level];

    private readonly record struct Int3(int X, int Y, int Z)
    {
        public static Int3 operator +(Int3 a, Int3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

        public int this[int i] =>
            i switch
            {
                0 => X,
                1 => Y,
                _ => Z,
            };

        public Vector3 AsVector => new(X, Y, Z);

        public override string ToString() => $"({X},{Y},{Z})";
    }

    private static Int3 With(Int3 v, int axis, int value) =>
        axis switch
        {
            0 => v with { X = value },
            1 => v with { Y = value },
            _ => v with { Z = value },
        };

    private static float Get(Vector3 v, int axis) =>
        axis switch
        {
            0 => v.X,
            1 => v.Y,
            _ => v.Z,
        };

    private static int LargestAxis(float x, float y, float z)
    {
        if (x >= Math.Max(y, z))
            return 0;
        return y >= z ? 1 : 2;
    }

    private static Int3 DirectionStep(int d)
    {
        int octant = d / 4,
            major = d % 4;
        Int3 v = new(1, 1, 1);
        if (major < 3)
            v = With(v, major, 3);
        return new(v.X * (1 - 2 * (octant & 1)), v.Y * (1 - 2 * ((octant >> 1) & 1)), v.Z * (1 - 2 * (octant >> 2)));
    }

    private static int MajorAxis(Int3 s) => LargestAxis(Math.Abs(s.X), Math.Abs(s.Y), Math.Abs(s.Z));

    private static float SweepTap(Int3 step, int i, out Int3 offset)
    {
        int axis = MajorAxis(step);
        int u = (axis + 1) % 3,
            v = (axis + 2) % 3;
        float su = Math.Abs(step[u]) / (float)Math.Abs(step[axis]),
            sv = Math.Abs(step[v]) / (float)Math.Abs(step[axis]);
        int cx = i % 2,
            cy = i / 2;
        float wx = cx == 0 ? 1 - su : su,
            wy = cy == 0 ? 1 - sv : sv;
        offset = new(0, 0, 0);
        offset = With(offset, axis, -Math.Sign(step[axis]));
        offset = With(offset, u, -cx * Math.Sign(step[u]));
        offset = With(offset, v, -cy * Math.Sign(step[v]));
        return wx * wy;
    }

    private readonly record struct Plate(Vector3 Normal, Vector3 Point, Vector3 Area);

    private sealed class Volume(uint[] words)
    {
        public Vector4 Grid(int level) =>
            new(
                x: BitConverter.UInt32BitsToSingle(words[4 * level]),
                y: BitConverter.UInt32BitsToSingle(words[4 * level + 1]),
                z: BitConverter.UInt32BitsToSingle(words[4 * level + 2]),
                w: BitConverter.UInt32BitsToSingle(words[4 * level + 3])
            );

        public int Bucket(int level, Int3 c, int side) => (FirstCellOf(level) + CellIndex(level, c)) * 6 + side;

        private int Word(int k, int i) => (int)words[(int)(LightVolumePass.SurfacesOffset / 4) + k * 16 + i];

        public bool PlateOf(int k, out Plate plate)
        {
            plate = default;
            Vector3 oriented = new(Word(k, 0), Word(k, 1), Word(k, 2));
            int area = Word(k, 3);
            if (area <= 0 || oriented == Vector3.Zero)
                return false;
            plate = new(
                Vector3.Normalize(oriented),
                new Vector3(Word(k, 12), Word(k, 13), Word(k, 14)) / (256f * area),
                oriented / 4096f
            );
            return true;
        }

        public Vector3 Bounce(int k)
        {
            int at = (int)(LightVolumePass.BounceOffset / 4) + k * 4;
            return new(
                BitConverter.UInt32BitsToSingle(words[at]),
                BitConverter.UInt32BitsToSingle(words[at + 1]),
                BitConverter.UInt32BitsToSingle(words[at + 2])
            );
        }

        /// <summary>outgoingLight of volume.glsl for a scene with no lamp, in the second bounce.</summary>
        public Vector3 OutgoingLight(int k)
        {
            float area = Word(k, 3);
            Vector3 color = new((uint)Word(k, 4), (uint)Word(k, 5), (uint)Word(k, 6));
            Vector3 emission = new((uint)Word(k, 8), (uint)Word(k, 9), (uint)Word(k, 10));
            Vector3 diffuse = color * Bounce(k) / area;
            float peak = Math.Max(diffuse.X, Math.Max(diffuse.Y, diffuse.Z)),
                valley = Math.Min(diffuse.X, Math.Min(diffuse.Y, diffuse.Z));
            float x = Math.Clamp(((peak - valley) / Math.Max(peak, 1e-12f) - 0.58f) / 0.2f, 0, 1);
            float chroma = x * x * (3 - 2 * x);
            return emission * (4f / area) + diffuse * (0.02f + 0.98f * chroma);
        }

        /// <summary>The outgoing radiance of a cell along a direction, as the sweep left it.</summary>
        public Vector3 Outgoing(int level, Int3 c, int d)
        {
            int side = Sides[level];
            int index = Directions * FirstCellOf(level) + d * side * side * side + CellIndex(level, c);
            int at = (int)(LightVolumePass.FieldOffset / 4) + index * 4;
            static float High(uint word) => (float)BitConverter.UInt16BitsToHalf((ushort)(word >> 16));
            return new(High(words[at]), High(words[at + 1]), High(words[at + 2]));
        }
    }

    private static float Stopped(Plate plate, Vector3 a, Vector3 b)
    {
        float sa = Vector3.Dot(a - plate.Point, plate.Normal),
            sb = Vector3.Dot(b - plate.Point, plate.Normal);
        if (sa >= 0 == sb >= 0)
            return 0;
        var hit = Vector3.Lerp(a, b, sa / (sa - sb));
        var magnitude = Vector3.Abs(plate.Area);
        int axis = LargestAxis(magnitude.X, magnitude.Y, magnitude.Z);
        int u = (axis + 1) % 3,
            v = (axis + 2) % 3;
        Vector2 center = new(Get(plate.Point, u), Get(plate.Point, v));
        var reach = Vector2.Clamp(Vector2.Min(center, Vector2.One - center), Vector2.Zero, new(0.5f));
        Vector2 h = new(Get(hit, u), Get(hit, v));
        if (Math.Abs(h.X - center.X) > reach.X || Math.Abs(h.Y - center.Y) > reach.Y)
            return 0;
        return Math.Min(1, Get(magnitude, axis) / Math.Max(4 * reach.X * reach.Y, 1e-6f));
    }

    private static float HitParameter(Plate plate, Vector3 a, Vector3 b)
    {
        float sa = Vector3.Dot(a - plate.Point, plate.Normal),
            sb = Vector3.Dot(b - plate.Point, plate.Normal);
        return sa / (sa - sb);
    }

    private readonly record struct PlateHit(
        Int3 Cell,
        int Side,
        Plate Plate,
        float Share,
        bool Toward,
        bool Shows,
        float Red
    );

    private static (Vector3 Shown, float Passing, List<PlateHit> Hits) LinkTo(
        Volume volume,
        int level,
        Int3 c,
        Vector3 at,
        Int3 offset,
        int direction
    )
    {
        Vector3 from = offset.AsVector + new Vector3(Reference);
        Vector3 step = DirectionStep(direction).AsVector;
        float toward = 0,
            away = 0,
            showing = 0;
        Vector3 shown = Vector3.Zero;
        var hits = new List<PlateHit>();
        var crossings = new List<(float At, float Share)>();
        for (int x = Math.Min(offset.X, 0); x <= Math.Max(offset.X, 0); ++x)
        for (int y = Math.Min(offset.Y, 0); y <= Math.Max(offset.Y, 0); ++y)
        for (int z = Math.Min(offset.Z, 0); z <= Math.Max(offset.Z, 0); ++z)
        {
            Int3 q = new(x, y, z);
            if (!WithinGrid(level, c + q))
                continue;
            for (int side = 0; side < 6; ++side)
            {
                if (!volume.PlateOf(volume.Bucket(level, c + q, side), out Plate plate))
                    continue;
                float share = Stopped(plate, from - q.AsVector, at - q.AsVector);
                if (share > 0)
                    crossings.Add((HitParameter(plate, from - q.AsVector, at - q.AsVector), share));
            }
        }
        for (int x = Math.Min(offset.X, 0); x <= Math.Max(offset.X, 0); ++x)
        for (int y = Math.Min(offset.Y, 0); y <= Math.Max(offset.Y, 0); ++y)
        for (int z = Math.Min(offset.Z, 0); z <= Math.Max(offset.Z, 0); ++z)
        {
            Int3 q = new(x, y, z);
            if (!WithinGrid(level, c + q))
                continue;
            for (int side = 0; side < 6; ++side)
            {
                int k = volume.Bucket(level, c + q, side);
                if (!volume.PlateOf(k, out Plate plate))
                    continue;
                Vector3 b = at - q.AsVector;
                float share = Stopped(plate, from - q.AsVector, b);
                if (share == 0)
                    continue;
                bool isToward = Vector3.Dot(b - plate.Point, plate.Normal) >= 0;
                bool shows = isToward && Vector3.Dot(plate.Normal, step) > 0;
                float shownAt = HitParameter(plate, from - q.AsVector, b);
                float visible = crossings.Where(h => h.At > shownAt).Aggregate(1f, (v, h) => v * (1 - h.Share));
                float red = shows ? visible * volume.OutgoingLight(k).X : 0;
                hits.Add(
                    new(Cell: q, Side: side, Plate: plate, Share: share, Toward: isToward, Shows: shows, Red: red)
                );
                if (!isToward)
                {
                    away += share;
                    continue;
                }
                toward += share;
                if (shows)
                {
                    showing += share * visible;
                    shown += share * visible * volume.OutgoingLight(k);
                }
            }
        }
        float scale = 1 / Math.Max(1, showing);
        return (shown * scale, 1 - Math.Min(1, Math.Max(toward, away)), hits);
    }

    private enum Place
    {
        Inside,
        Wall,
        Outside,
    }

    [Theory]
    [InlineData(0.5f, 1.6f, 0)]
    [InlineData(0.5f, 1.6f, 1)]
    public void WhereTheClosedBoxsLightLeavesIt(float cell, float floorGap, int coarser)
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("TERTIUS_WALL_DIAGNOSIS") is not null,
            "no diagnosis asked"
        );
        int level = (int)Math.Round(Math.Log2(cell / 0.25f)) + coarser;
        VolumeWallTests.ClosedBoxOnAFloor(
            cell: cell,
            floorGap: floorGap,
            lightVolume: true,
            inspect: (renderer, eye, lo, hi) =>
            {
                string? folder = Environment.GetEnvironmentVariable("TERTIUS_WALL_DIAGNOSIS");
                if (coarser == 0 && Directory.Exists(folder))
                    File.WriteAllLines(
                        Path.Combine(folder, "closed-box-floor-red.txt"),
                        renderer.ReadHdr().Where((_, i) => i % 4 == 0).Select(v => v.ToString("G6"))
                    );
                Diagnose(
                    volume: new Volume(renderer.ReadVolumeWords()),
                    level: level,
                    eye: eye,
                    lo: lo,
                    hi: hi,
                    cell: cell
                );
                Lobes(
                    filtered: renderer.ReadVolumeFiltered(),
                    volume: new Volume(renderer.ReadVolumeWords()),
                    level: level,
                    eye: eye,
                    lo: lo,
                    hi: hi,
                    cell: cell
                );
            }
        );
    }

    [Theory]
    [InlineData(0.5f, 1.6f, 5f, 4f)]
    [InlineData(0.5f, 1.6f, 5f, 2f)]
    [InlineData(0.5f, 1.6f, 2f, 2f)]
    public void TheFloorsRedByTheEyesPlace(float cell, float floorGap, float eyeX, float eyeY)
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("TERTIUS_WALL_DIAGNOSIS") is not null,
            "no diagnosis asked"
        );
        (double largest, double mean) = VolumeWallTests.ClosedBoxOnAFloor(
            cell: cell,
            floorGap: floorGap,
            lightVolume: true,
            eyeInCells: new(eyeX, eyeY, 1)
        );
        Report($"eye ({eyeX}, {eyeY}, 1) cells: largest {largest:G4}, mean {mean:G4}");
    }

    /// <summary>
    /// The largest red of a filtered diffuse lobe that reads at a place outside the box from <paramref name="lo"/> to
    /// <paramref name="hi"/> (m), in the grid <paramref name="level"/> of the last frame, as a share of the largest red
    /// outgoing light of a cell inside the box. A lobe reads at the place of its cell face's plate (1/64 cell in front of
    /// the plate's mean point), or at the cell's reference point when the face has no surface. So a lobe of an inner face
    /// of the box reads inside it, even when its cell's reference point lies outside.
    /// </summary>
    internal static double LargestReadOutside(VulkanRenderer renderer, int level, Vector3 eye, Vector3 lo, Vector3 hi)
    {
        var volume = new Volume(renderer.ReadVolumeWords());
        Vector4 grid = volume.Grid(level);
        float inside = 0;
        int side = Sides[level];
        for (int x = 0; x < side; x++)
        for (int y = 0; y < side; y++)
        for (int z = 0; z < side; z++)
        {
            Int3 c = new(x, y, z);
            Vector3 p = eye + new Vector3(grid.X, grid.Y, grid.Z) + (c.AsVector + new Vector3(Reference)) * grid.W;
            if (p.X > lo.X && p.Y > lo.Y && p.Z > lo.Z && p.X < hi.X && p.Y < hi.Y && p.Z < hi.Z)
                for (int d = 0; d < Directions; d++)
                    inside = Math.Max(inside, volume.Outgoing(level, c, d).X);
        }
        float outside = Lobes(
            filtered: renderer.ReadVolumeFiltered(),
            volume: volume,
            level: level,
            eye: eye,
            lo: lo,
            hi: hi,
            cell: grid.W,
            report: false
        );
        return outside / Math.Max(inside, 1e-9f);
    }

    /// <summary>The red of the filtered diffuse lobes of the cells outside the box: the largest 16.</summary>
    private static float Lobes(
        float[] filtered,
        Volume volume,
        int level,
        Vector3 eye,
        Vector3 lo,
        Vector3 hi,
        float cell,
        bool report = true
    )
    {
        Vector4 grid = volume.Grid(level);
        string[] names = ["+x", "-x", "+y", "-y", "+z", "-z"];
        var rows = new List<(float Red, string Line)>();
        float largestOutsideRead = 0;
        int side = Sides[level];
        for (int x = 0; x < side; x++)
        for (int y = 0; y < side; y++)
        for (int z = 0; z < side; z++)
        {
            Int3 c = new(x, y, z);
            Vector3 p = eye + new Vector3(grid.X, grid.Y, grid.Z) + (c.AsVector + new Vector3(Reference)) * grid.W;
            bool outside = p.X < lo.X || p.Y < lo.Y || p.Z < lo.Z || p.X > hi.X || p.Y > hi.Y || p.Z > hi.Z;
            if (!outside)
                continue;
            int first = (FirstCellOf(level) + CellIndex(level, c)) * 48;
            for (int j = 0; j < 6; j++)
            {
                float red = filtered[first + 4 * j];
                bool reader = volume.PlateOf(volume.Bucket(level, c, j), out Plate plate);
                Vector3 at =
                    eye + new Vector3(grid.X, grid.Y, grid.Z) + (c.AsVector + plate.Point + plate.Normal / 64) * grid.W;
                bool readsInside =
                    reader && at.X > lo.X && at.Y > lo.Y && at.Z > lo.Z && at.X < hi.X && at.Y < hi.Y && at.Z < hi.Z;
                if (!readsInside)
                    largestOutsideRead = Math.Max(largestOutsideRead, red);
                if (red > 1e-4f)
                    rows.Add(
                        (
                            red,
                            $"cell {c} ref {(p - lo) / cell:F2} cells from the box's low corner, lobe {names[j]}: red {red:G4}, {(reader ? $"reader plate at {plate.Point:F3} normal {plate.Normal:F2}" : "no reader")}"
                        )
                    );
            }
        }
        if (!report)
            return largestOutsideRead;
        Report(
            $"grid {level}: the largest red lobe of an outside cell that reads outside the box (no reader, or a reader whose place is outside): {largestOutsideRead:G4}"
        );
        Report($"grid {level}: {rows.Count} lobes of outside cells hold red over 1e-4. The largest 16:");
        foreach ((float Red, string Line) row in rows.OrderByDescending(r => r.Red).Take(16))
            Report(row.Line);
        return largestOutsideRead;
    }

    private static void Diagnose(Volume volume, int level, Vector3 eye, Vector3 lo, Vector3 hi, float cell)
    {
        Vector4 grid = volume.Grid(level);
        float t = 0.16f * cell;
        Vector3 World(Int3 c) =>
            eye + new Vector3(grid.X, grid.Y, grid.Z) + (c.AsVector + new Vector3(Reference)) * grid.W;
        Place PlaceOf(Int3 c)
        {
            Vector3 p = World(c);
            bool InBox(Vector3 a, Vector3 b) =>
                p.X > a.X && p.Y > a.Y && p.Z > a.Z && p.X < b.X && p.Y < b.Y && p.Z < b.Z;
            if (InBox(lo + new Vector3(t), hi - new Vector3(t)))
                return Place.Inside;
            return InBox(lo, hi) ? Place.Wall : Place.Outside;
        }
        // In cells of the grid, relative to the box's lowest corner, for the report.
        string Where(Int3 c) => $"{c} ref {(World(c) - lo) / cell:F2} cells from the box's low corner";

        int side = Sides[level];
        float inside = 0;
        for (int x = 0; x < side; x++)
        for (int y = 0; y < side; y++)
        for (int z = 0; z < side; z++)
        {
            Int3 c = new(x, y, z);
            if (PlaceOf(c) != Place.Inside)
                continue;
            for (int d = 0; d < Directions; d++)
                inside = Math.Max(inside, volume.Outgoing(level, c, d).X);
        }
        Report(
            $"grid {level}: corner {new Vector3(grid.X, grid.Y, grid.Z)} m from the camera, width {grid.W}; box {lo}..{hi}"
        );
        Report($"largest red outgoing of a cell inside the box: {inside:G4}");

        var rows = new List<(double Created, string Line, List<string> Detail)>();
        double passedIn = 0,
            passedWall = 0,
            shownSum = 0,
            outsideRed = 0,
            mismatch = 0;
        for (int x = 0; x < side; x++)
        for (int y = 0; y < side; y++)
        for (int z = 0; z < side; z++)
        {
            Int3 c = new(x, y, z);
            if (PlaceOf(c) != Place.Outside)
                continue;
            for (int d = 0; d < Directions; d++)
            {
                float red = volume.Outgoing(level, c, d).X;
                outsideRed += red;
                Int3 step = DirectionStep(d);
                double fromIn = 0,
                    fromWall = 0,
                    fromOut = 0,
                    shown = 0;
                bool parent = false;
                var detail = new List<string>();
                for (int i = 0; i < 4; i++)
                {
                    float fraction = SweepTap(step, i, out Int3 offset);
                    if (fraction == 0)
                        continue;
                    Int3 up = c + offset;
                    (Vector3 Shown, float Passing, List<PlateHit> Hits) link = LinkTo(
                        volume: volume,
                        level: level,
                        c: c,
                        at: new Vector3(Reference),
                        offset: offset,
                        direction: d
                    );
                    float upRed = 0;
                    Place upPlace = Place.Outside;
                    if (WithinGrid(level, up))
                    {
                        upRed = volume.Outgoing(level, up, d).X;
                        upPlace = PlaceOf(up);
                    }
                    else
                        parent = true;
                    double passed = fraction * link.Passing * upRed;
                    if (upPlace == Place.Inside)
                        fromIn += passed;
                    else if (upPlace == Place.Wall)
                        fromWall += passed;
                    else
                        fromOut += passed;
                    shown += fraction * link.Shown.X;
                    detail.Add(
                        $"    tap {offset} fraction {fraction:F3} from {upPlace} {Where(up)}: red {upRed:G4}, passing {link.Passing:F3}, shown red {link.Shown.X:G4}"
                    );
                    foreach (PlateHit h in link.Hits)
                        detail.Add(
                            $"      plate of cell {c + h.Cell} side {h.Side}: point {h.Plate.Point:F3} normal {h.Plate.Normal:F2} area {h.Plate.Area:F3}, share {h.Share:F3}, {(h.Toward ? "toward" : "away")}{(h.Shows ? $", shows red {h.Red:G4}" : "")}"
                        );
                }
                double predicted = fromIn + fromWall + fromOut + shown;
                if (!parent)
                    mismatch = Math.Max(mismatch, Math.Abs(predicted - red) / Math.Max(inside, 1e-9f));
                passedIn += fromIn;
                passedWall += fromWall;
                shownSum += shown;
                double created = fromIn + fromWall + shown;
                if (created > 1e-4 * inside)
                    rows.Add(
                        (
                            created,
                            $"cell {Where(c)} direction {d} step {step}: red {red:G4} (CPU {predicted:G4}{(parent ? ", a tap reads the parent" : "")}); from inside {fromIn:G4}, from a wall cell {fromWall:G4}, shown {shown:G4}, from outside {fromOut:G4}",
                            detail
                        )
                    );
            }
        }
        Report(
            $"over every outside cell and direction: red {outsideRed:G4}; created by pass from inside {passedIn:G4}, by pass from a wall cell {passedWall:G4}, shown {shownSum:G4}; largest CPU mismatch {mismatch:G3} of the inside's largest"
        );
        Report($"{rows.Count} cell-directions create red over 1e-4 of the inside's largest. The largest 12:");
        foreach (
            (double Created, string Line, List<string> Detail) row in rows.OrderByDescending(r => r.Created).Take(12)
        )
        {
            Report(row.Line);
            foreach (string line in row.Detail)
                Report(line);
        }
    }
}
