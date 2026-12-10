using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Where the light volume's planes stand (issues #155 and #156; volume.glsl, THE PLANES and THE MASK'S COVER): a plane
/// blocks the reader's line only near the surface that it stands for. These tests capture real meshes on the GPU and
/// walk the reader's soft test (<see cref="VolumePlanes.SegmentTransmission"/>) through the planes. A line counts as
/// blocked when less than half of it passes. The tolerance is 1/8 cell: a line that passes more than 1/8 cell from every
/// surface counts as open, and a line that crosses a surface more than 1/8 cell inside its edges counts as blocked.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeOpenAirTests
{
    private const float Eighth = 0.125f;

    /// <summary>A solid with a signed distance: negative inside, in meters.</summary>
    private interface ISolid
    {
        float Distance(Vector3 p);
    }

    /// <summary>A box of half extents <c>Half</c>, turned by <c>Turn</c> about its center.</summary>
    private sealed record Box(Vector3 Center, Vector3 Half, Quaternion Turn) : ISolid
    {
        public float Distance(Vector3 p)
        {
            Vector3 local = Vector3.Abs(Vector3.Transform(p - Center, Quaternion.Inverse(Turn))) - Half;
            float outside = Vector3.Max(local, Vector3.Zero).Length();
            return outside + MathF.Min(MathF.Max(local.X, MathF.Max(local.Y, local.Z)), 0);
        }

        public VolumePlanes.Placed Placed() =>
            new(Mesh: Primitives.Box(Vector3.One), Position: Center, Rotation: Turn, Scale: Half);
    }

    /// <summary>A capsule: the points within <c>Radius</c> of the segment from <c>A</c> to <c>B</c>.</summary>
    private sealed record Capsule(Vector3 A, Vector3 B, float Radius) : ISolid
    {
        public float Distance(Vector3 p)
        {
            Vector3 ab = B - A;
            float t = Math.Clamp(Vector3.Dot(p - A, ab) / ab.LengthSquared(), 0, 1);
            return Vector3.Distance(p, A + t * ab) - Radius;
        }

        // A UV sphere cut at its equator, the halves moved apart along the axis: a capsule of 48 segments.
        public VolumePlanes.Placed Placed()
        {
            MeshData sphere = Primitives.Sphere(Radius, segments: 48, rings: 24);
            float half = 0.5f * Vector3.Distance(A, B);
            Vertex[] vertices =
            [
                .. sphere.Vertices.Select(v =>
                    v with
                    {
                        Position = v.Position + new Vector3(0, v.Position.Y > -1e-5f * Radius ? half : -half, 0),
                    }
                ),
            ];
            var axis = Vector3.Normalize(B - A);
            float angle = MathF.Acos(Math.Clamp(axis.Y, -1, 1));
            var about = Vector3.Cross(Vector3.UnitY, axis);
            Quaternion turn =
                about.LengthSquared() > 1e-12f
                    ? Quaternion.CreateFromAxisAngle(Vector3.Normalize(about), angle)
                    : Quaternion.Identity;
            return new(
                Mesh: sphere with
                {
                    Vertices = vertices,
                },
                Position: 0.5f * (A + B),
                Rotation: turn,
                Scale: Vector3.One
            );
        }
    }

    // The least distance from the segment to the solids (negative when it enters one), sampled every millimeter.
    private static float Clearance(Vector3 a, Vector3 b, IReadOnlyList<ISolid> solids)
    {
        int steps = Math.Max(2, (int)(Vector3.Distance(a, b) / 0.001f));
        float least = float.MaxValue;
        for (int i = 0; i <= steps; i++)
        {
            var p = Vector3.Lerp(a, b, i / (float)steps);
            foreach (ISolid s in solids)
                least = MathF.Min(least, s.Distance(p));
        }
        return least;
    }

    // Whether the segment, and each copy of it moved sideways by `shift` in any of 12 directions, enters a solid.
    private static bool CrossesDeep(Vector3 a, Vector3 b, IReadOnlyList<ISolid> solids, float shift)
    {
        var d = Vector3.Normalize(b - a);
        var e1 = Vector3.Normalize(Vector3.Cross(d, MathF.Abs(d.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY));
        var e2 = Vector3.Cross(d, e1);
        if (Clearance(a, b, solids) >= 0)
            return false;
        for (int k = 0; k < 12; k++)
        {
            Vector3 s = shift * (MathF.Cos(k * MathF.PI / 6) * e1 + MathF.Sin(k * MathF.PI / 6) * e2);
            if (Clearance(a + s, b + s, solids) >= 0)
                return false;
        }
        return true;
    }

    private static Vector3 ToCells(Vector3 world, Vector4 grid) =>
        (world - new Vector3(grid.X, grid.Y, grid.Z)) / grid.W;

    // Whether the reader's soft test through the planes of `level` lets less than half of the segment pass.
    private static bool CountsBlocked(uint[] planes, int level, Vector4 grid, Vector3 a, Vector3 b) =>
        VolumePlanes.SegmentTransmission(planes: planes, level: level, a: ToCells(a, grid), b: ToCells(b, grid)) < 0.5f;

    // A random point in the box from `low` to `high` that lies outside every solid.
    private static Vector3 OpenPoint(Random random, Vector3 low, Vector3 high, IReadOnlyList<ISolid> solids)
    {
        while (true)
        {
            Vector3 p = low + new Vector3(random.NextSingle(), random.NextSingle(), random.NextSingle()) * (high - low);
            if (solids.All(s => s.Distance(p) > 0))
                return p;
        }
    }

    /// <summary>
    /// A capsule, round like a neck or an arm, beside a wall, both inside one cell, as the seated person stands before
    /// the seat back (#155). The cell's low corner is (<paramref name="cellX"/>, <paramref name="cellY"/>, <paramref name="cellZ"/>) in cells of the level.
    /// </summary>
    [Theory]
    [InlineData(0, -2, 0, -4, 0f, 1)]
    [InlineData(0, -2, 0, -4, 0.5f, 2)]
    [InlineData(1, -2, 0, -6, 0.3f, 3)]
    [InlineData(1, -2, 0, -2, 0.3f, 4)]
    [InlineData(2, -2, 0, -6, 0.2f, 5)]
    public void ACapsuleBesideAWallBlocksNoLineThatPassesMoreThanAnEighthCellFromBoth(
        int level,
        int cellX,
        int cellY,
        int cellZ,
        float tilt,
        int seed
    )
    {
        float s = 0.25f * (1 << level);
        Vector3 low = new Vector3(cellX, cellY, cellZ) * s;
        // The wall's face lies 0.1 cell into the cell; the capsule, of radius 0.24 cell, stands 0.12 cell in front of it.
        float face = low.Z + 0.1f * s;
        var wall = new Box(
            Center: new(low.X + 0.5f * s, low.Y + 0.5f * s, face - 0.2f * s),
            Half: new(1.5f * s, 1.5f * s, 0.2f * s),
            Turn: Quaternion.Identity
        );
        float radius = 0.24f * s;
        Vector3 axisCenter = new(low.X + 0.45f * s, low.Y + 0.5f * s, face + 0.12f * s + radius);
        var axis = Vector3.Transform(Vector3.UnitY, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, tilt));
        var capsule = new Capsule(A: axisCenter - 0.2f * s * axis, B: axisCenter + 0.2f * s * axis, Radius: radius);
        ISolid[] solids = [wall, capsule];
        (uint[] planes, _, Vector4[] grids) = LightVolumePlanesTests.Capture([wall.Placed(), capsule.Placed()]);
        Vector4 grid = grids[level];
        ToCells(low, grid).Should().Match<Vector3>(c => c.X >= 1 && c.Z >= 1, "the cell lies inside the level's grid");

        var random = new Random(seed);
        int open = 0,
            blocked = 0;
        string first = "";
        for (int i = 0; i < 6000; i++)
        {
            Vector3 a = OpenPoint(
                random: random,
                low: low - new Vector3(0.5f * s, 0.5f * s, 0),
                high: low + new Vector3(1.5f * s),
                solids: solids
            );
            Vector3 b = OpenPoint(
                random: random,
                low: low - new Vector3(0.5f * s, 0.5f * s, 0),
                high: low + new Vector3(1.5f * s),
                solids: solids
            );
            if (Clearance(a, b, solids) <= Eighth * s)
                continue;
            open++;
            if (CountsBlocked(planes: planes, level: level, grid: grid, a: a, b: b) && blocked++ == 0)
                first = $"{a} to {b}";
        }

        VolumeTestReport.Write(
            $"Open air, capsule beside a wall L{level} seed {seed}: blocked={blocked} of {open} {first}"
        );
        open.Should().BeGreaterThan(1000, "the box holds many lines in open air");
        // Measured with one mask per plane, whose touch bits block a whole column (#146): 255 to 415 of about 3,800. With
        // two masks per plane (volume.glsl, THE TWO MASKS) and the read's cover edge of 15/32: 0 in four cases and 2 at
        // L1 seed 4. With curved planes passing in the read (volume.glsl, THE READ'S BLOCK, #155): 0 in all five.
        blocked.Should().Be(0, $"a plane blocks only within 1/8 cell of its surface (first blocked line {first})");
    }

    // A roof frame like the cabin's, on one level: a ceiling panel, an I-beam under it (two flanges and a web) and a
    // thin rail below the beam, turned by `yaw` about the vertical, its middle at `middle`.
    private static Box[] RoofFrame(Vector3 middle, float s, float yaw)
    {
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
        Vector3 At(Vector3 local) => middle + Vector3.Transform(local, turn);
        return
        [
            new(At(new(0, 0.62f * s, 0)), new(2.5f * s, 0.03f * s, 2.5f * s), turn),
            new(At(new(0, 0.55f * s, 0)), new(2.5f * s, 0.02f * s, 0.15f * s), turn),
            new(At(new(0, 0.36f * s, 0)), new(2.5f * s, 0.17f * s, 0.02f * s), turn),
            new(At(new(0, 0.17f * s, 0)), new(2.5f * s, 0.02f * s, 0.15f * s), turn),
            new(At(new(0, -0.2f * s, 0.55f * s)), new(2.5f * s, 0.015f * s, 0.015f * s), turn),
        ];
    }

    [Theory]
    [InlineData(2, 0.13f, 0.31f, 0f, 11)]
    [InlineData(2, 0.41f, 0.07f, 0.52f, 12)]
    [InlineData(1, 0.27f, 0.66f, 0.3f, 13)]
    public void ARoofFrameBlocksTodaysPinnedFewLinesThatPassMoreThanAnEighthCellFromIt(
        int level,
        float offsetY,
        float offsetZ,
        float yaw,
        int seed
    )
    {
        float s = 0.25f * (1 << level);
        Vector3 middle = new Vector3(-0.5f, 4 + offsetY, -6 + offsetZ) * s;
        Box[] frame = RoofFrame(middle, s, yaw);
        (uint[] planes, _, Vector4[] grids) = LightVolumePlanesTests.Capture([.. frame.Select(b => b.Placed())]);
        Vector4 grid = grids[level];

        var random = new Random(seed);
        int open = 0,
            blocked = 0;
        string first = "";
        Vector3 reach = new(1.5f * s);
        for (int i = 0; i < 6000; i++)
        {
            Vector3 a = OpenPoint(random: random, low: middle - reach, high: middle + reach, solids: frame);
            Vector3 b = OpenPoint(random: random, low: middle - reach, high: middle + reach, solids: frame);
            if (Clearance(a, b, frame) <= Eighth * s)
                continue;
            open++;
            if (CountsBlocked(planes: planes, level: level, grid: grid, a: a, b: b) && blocked++ == 0)
                first = $"{a} to {b}";
        }

        VolumeTestReport.Write($"Open air, roof frame L{level} seed {seed}: blocked={blocked} of {open} {first}");
        open.Should().BeGreaterThan(1000, "the box holds many lines in open air");
        // Measured with one mask per plane (#146): 89, 97 and 92 of about 2,450 for seeds 11, 12 and 13. With two masks
        // per plane (volume.glsl, THE TWO MASKS) and the read's cover edge of 15/32: 31, 43 and 21. With the read's slab
        // (THE SLAB, #177), a line that starts in the slab behind a plane that its fit moved off the frame blocks in part:
        // 31, 52 and 22. With the block that each plane takes from its sheet (THE READ'S BLOCK, #201), the frame's bars are
        // slender and block a fifth: 2, 28 and 15. Right: 0.
        blocked
            .Should()
            .BeLessThanOrEqualTo(
                35,
                $"a plane blocks almost only within 1/8 cell of its surface (first blocked line {first})"
            );
    }

    [Theory]
    [InlineData(2, 0.13f, 0.31f, 0f, 21)]
    [InlineData(2, 0.41f, 0.07f, 0.52f, 22)]
    [InlineData(1, 0.27f, 0.66f, 0.3f, 23)]
    public void ARoofFrameBlocksAllButTodaysPinnedFewLinesThatCrossItMoreThanAnEighthCellInsideItsEdges(
        int level,
        float offsetY,
        float offsetZ,
        float yaw,
        int seed
    )
    {
        float s = 0.25f * (1 << level);
        Vector3 middle = new Vector3(-0.5f, 4 + offsetY, -6 + offsetZ) * s;
        Box[] frame = RoofFrame(middle, s, yaw);
        (uint[] planes, _, Vector4[] grids) = LightVolumePlanesTests.Capture([.. frame.Select(b => b.Placed())]);
        Vector4 grid = grids[level];

        var random = new Random(seed);
        int crossing = 0,
            leaks = 0;
        string first = "";
        Vector3 reach = new(1.5f * s);
        for (int i = 0; i < 6000; i++)
        {
            Vector3 a = OpenPoint(random: random, low: middle - reach, high: middle + reach, solids: frame);
            Vector3 b = OpenPoint(random: random, low: middle - reach, high: middle + reach, solids: frame);
            if (!CrossesDeep(a: a, b: b, solids: frame, shift: Eighth * s))
                continue;
            crossing++;
            if (!CountsBlocked(planes: planes, level: level, grid: grid, a: a, b: b) && leaks++ == 0)
                first = $"{a} to {b}";
        }

        VolumeTestReport.Write($"Through a roof frame L{level} seed {seed}: open={leaks} of {crossing} {first}");
        crossing.Should().BeGreaterThan(500, "the box holds many lines through the frame");
        // Measured with one mask per plane (#146): 0 for seeds 21, 22 and 23. With two masks per plane (volume.glsl, THE
        // TWO MASKS) and the read's cover edge of 15/32: 0, 0 and 8 of 2,416, where the read mask drops touch bits beside
        // the frame's center bits. Right: 0.
        leaks
            .Should()
            .BeLessThanOrEqualTo(10, $"a line through the frame's solid counts as blocked (first open line {first})");
    }
}
