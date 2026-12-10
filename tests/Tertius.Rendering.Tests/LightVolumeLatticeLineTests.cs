using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE LATTICE LINES (#191): the lines that the light volume's own passes draw between cell centers and field points. A
/// 1 m cell's center lies exactly on a border between the cells of both finer grids. So where a 1 m cell dropped
/// surfaces, its lines run along the finer cells' borders. These tests pin two rules. A line lands at the same place in
/// every grid wherever the eye stands inside one placement of the grids. And a line along a finer border closes only
/// where the lines a hair to each side of it all close: a surface across the line fills every side, and a thin part
/// beside the line fills one.
/// <para>
/// The scene lies in one 1 m cell C, in coordinates from 0 to 1 along each axis. Four blocks 0.23 m wide in its
/// corners give the cell ten surface bins, and their six largest are its planes, so the cell drops the smaller parts near
/// its center line. That line runs from C's center to the
/// center of the next cell S along the third axis, or along the diagonal of the second and the third.
/// </para>
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeLatticeLineTests
{
    private const int CellCount = 14024;

    /// <summary>A part of the scene: its box in C's coordinates and its turn around the first axis, in degrees.</summary>
    public sealed record Part(Vector3 Low, Vector3 High, float Tilt = 0)
    {
        /// <summary>The part moved along the second axis.</summary>
        public Part Raised(float by) =>
            this with
            {
                Low = Low + new Vector3(0, by, 0),
                High = High + new Vector3(0, by, 0),
            };
    }

    private static readonly Part[] Blocks =
    [
        new(new(0.01f, 0.01f, 0.01f), new(0.24f, 0.24f, 0.24f)),
        new(new(0.76f, 0.01f, 0.01f), new(0.99f, 0.24f, 0.24f)),
        new(new(0.01f, 0.76f, 0.01f), new(0.24f, 0.99f, 0.24f)),
        new(new(0.76f, 0.76f, 0.01f), new(0.99f, 0.99f, 0.24f)),
    ];

    // A post 5 cm wide, 5.5 cm beside the line, which it passes between the centers of C and S.
    private static readonly Part Post = new(new(0.555f, 0.05f, 0.56f), new(0.605f, 0.8f, 0.61f));

    /// <summary>
    /// Where the scene stands: C's low corner (m), the line's axis, and whether the first and the second axis run
    /// backward.
    /// </summary>
    public sealed record Stand(Vector3 Corner, int Axis, bool MirrorFirst, bool MirrorSecond)
    {
        /// <summary>A direction of the scene in the world, before the mirrors: the third axis becomes the line's axis.</summary>
        public Vector3 Turn(Vector3 v) =>
            Axis switch
            {
                0 => new(v.Z, v.X, v.Y),
                1 => new(v.Y, v.Z, v.X),
                _ => v,
            };

        /// <summary>A place of the scene in the world (m).</summary>
        public Vector3 Place(Vector3 p) =>
            Corner + Turn(new(MirrorFirst ? 1 - p.X : p.X, MirrorSecond ? 1 - p.Y : p.Y, p.Z));

        /// <summary>The way from C to S in cells, along the line's axis or along the diagonal with the second axis.</summary>
        public Vector3 ToSource(bool diagonal)
        {
            float second = MirrorSecond ? -1 : 1;
            return Turn(new(0, diagonal ? second : 0, 1));
        }
    }

    private static readonly Vector3 InsideTheFinestGrid = new(0, 0, -2);
    private static readonly Vector3 OutsideTheFinestGrid = new(2, 1, 2);

    private static IEnumerable<Stand> Stands() =>
        from corner in (Vector3[])[InsideTheFinestGrid, OutsideTheFinestGrid]
        from axis in (int[])[0, 1, 2]
        from first in (bool[])[false, true]
        from second in (bool[])[false, true]
        select new Stand(Corner: corner, Axis: axis, MirrorFirst: first, MirrorSecond: second);

    private static void Add(VulkanRenderer renderer, RenderSnapshot scene, Stand stand, params Part[] parts)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
        foreach (Part part in parts)
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: stand.Place((part.Low + part.High) / 2),
                    scale: stand.Turn(part.High - part.Low),
                    chainDepth: TestChains.CamerasFrame,
                    rotation: Quaternion.CreateFromAxisAngle(stand.Turn(Vector3.UnitX), part.Tilt * MathF.PI / 180),
                    entity: (uint)scene.Instances.Count + 1
                )
            );
    }

    /// <summary>The 1 m grid's cell whose low corner lies at <paramref name="corner"/> (m), with the eye at <paramref name="eye"/>.</summary>
    private static (int X, int Y, int Z) OuterCellAt(Vector4[] grids, Vector3 eye, Vector3 corner) =>
        (
            (int)MathF.Round(corner.X - eye.X - grids[2].X),
            (int)MathF.Round(corner.Y - eye.Y - grids[2].Y),
            (int)MathF.Round(corner.Z - eye.Z - grids[2].Z)
        );

    private static float PassShare(uint[] taps, (int X, int Y, int Z) cell, Vector3 toSource)
    {
        // The tap of the cell C at the slot of v takes the light of the cell C − v (volume_layout.glsl, tapVector).
        int slot = (int)(1 - toSource.X + 3 * (1 - toSource.Y) + 9 * (1 - toSource.Z));
        return (taps[2 * (slot * CellCount + VolumePlanes.CellOf(2, cell))] & 0xffff) / 65535f;
    }

    /// <summary>
    /// Renders <paramref name="parts"/> beside the blocks at <paramref name="stand"/> and returns the pass shares of the
    /// line's two taps, C's from S and S's from C. It checks the scene first: C dropped surfaces, the centers of C and S
    /// are their field points, and the 1 m planes let the line pass, so the finer planes alone decide the line.
    /// </summary>
    private static (float Forward, float Backward) Line(Stand stand, bool diagonal, Vector3 eye, params Part[] parts)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            RenderSnapshot scene = Gpu.DarkSnapshot();
            Add(renderer: renderer, scene: scene, stand: stand, parts: [.. Blocks, .. parts]);
            scene.Camera.Position = scene.Camera.PreviousPosition = eye;
            renderer.Render(scene, 1f);

            Vector3 toSource = stand.ToSource(diagonal);
            Vector4[] grids = renderer.ReadVolumeGrids();
            (int X, int Y, int Z) c = OuterCellAt(grids: grids, eye: eye, corner: stand.Corner);
            (int X, int Y, int Z) s = (c.X + (int)toSource.X, c.Y + (int)toSource.Y, c.Z + (int)toSource.Z);
            uint[] planes = renderer.ReadVolumePlanes();
            Vector3[] fieldPoints = renderer.ReadVolumeFieldPoints();
            Vector3 center = new Vector3(c.X, c.Y, c.Z) + new Vector3(0.5f);
            VolumePlanes.DroppedBins(planes, VolumePlanes.CellOf(2, c)).Should().BeTrue("C dropped the parts");
            fieldPoints[VolumePlanes.CellOf(2, c)].Should().Be(Vector3.Zero, "the line starts at C's center");
            fieldPoints[VolumePlanes.CellOf(2, s)].Should().Be(Vector3.Zero, "the line ends at S's center");
            VolumePlanes
                .Blocked(planes: planes, level: 2, a: center, b: center + toSource)
                .Should()
                .BeFalse("the 1 m planes let the line pass");

            uint[] taps = renderer.ReadVolumeTaps();
            return (PassShare(taps, c, toSource), PassShare(taps, s, -toSource));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // An eye that no lattice point holds, inside the placement of the grids around the origin.
    private static readonly Vector3 Eye = new(0.031f, -0.047f, 0.083f);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AThinPostBesideALatticeLineLeavesItOpenOnEitherSide(bool diagonal)
    {
        var closed = new List<string>();
        foreach (Stand stand in Stands())
            if (Line(stand: stand, diagonal: diagonal, eye: Eye, parts: Post) != (1, 1))
                closed.Add(stand.ToString());

        closed.Should().BeEmpty("the line misses the post by 5.5 cm, whichever side of the line the post stands on");
    }

    /// <summary>The walls across the line: each is at most 0.2 m wide, so that the 1 m cell drops it.</summary>
    public static TheoryData<string, Part[]> Walls() =>
        new()
        {
            { "thin", [new(new(0.4f, 0.4f, 0.58f), new(0.6f, 0.6f, 0.582f))] },
            { "off every border", [new(new(0.4f, 0.4f, 0.58f), new(0.6f, 0.6f, 0.6f))] },
            { "around a border", [new(new(0.4f, 0.4f, 0.74f), new(0.6f, 0.6f, 0.76f))] },
            { "with a face on a border", [new(new(0.4f, 0.4f, 0.75f), new(0.6f, 0.6f, 0.77f))] },
            { "tilted", [new(new(0.4f, 0.4f, 0.59f), new(0.6f, 0.6f, 0.61f), Tilt: 30)] },
            { "tilted the other way", [new(new(0.4f, 0.4f, 0.59f), new(0.6f, 0.6f, 0.61f), Tilt: -30)] },
            { "ending 1 cm past the line", [new(new(0.49f, 0.4f, 0.58f), new(0.69f, 0.6f, 0.6f))] },
            { "with its corner 1 cm past the line", [new(new(0.49f, 0.49f, 0.58f), new(0.69f, 0.69f, 0.6f))] },
        };

    [Theory]
    [MemberData(nameof(Walls))]
    public void AWallAcrossALatticeLineClosesIt(string wall, Part[] parts)
    {
        // Past 2/3 of the cell, a wall on the diagonal has its edges in the bins of the blocks' sides, so the 1 m cell keeps
        // them and closes the line itself. Only the straight line then tests the finer planes.
        bool[] lines = parts[0].High.Z < 2f / 3 ? [false, true] : [false];
        var open = new List<string>();
        foreach (Stand stand in Stands())
        foreach (bool diagonal in lines)
        {
            // The diagonal line rises along the second axis as it goes, so the wall moves up with it.
            Part[] across = [.. parts.Select(p => diagonal ? p.Raised((p.Low.Z + p.High.Z) / 2 - 0.5f) : p)];
            if (Line(stand: stand, diagonal: diagonal, eye: Eye, parts: across) != (0, 0))
                open.Add($"{stand}, diagonal {diagonal}");
        }

        open.Should().BeEmpty($"the wall {wall} crosses the line");
    }

    // The decision on two walls that each fill one side: no line beside the lattice line passes, on either side, so
    // the lattice line closes too. A rule that asked one surface to fill both sides would leak here, and at every edge
    // of a closed box where two of its walls meet near a line.
    [Fact]
    public void TwoWallsThatFillOneSideEachAtDifferentPlacesAlongALatticeLineCloseIt()
    {
        Part left = new(new(0.4f, 0.4f, 0.54f), new(0.499f, 0.6f, 0.55f));
        Part right = new(new(0.501f, 0.4f, 0.64f), new(0.6f, 0.6f, 0.65f));
        var open = new List<string>();
        foreach (Stand stand in Stands())
            if (Line(stand: stand, diagonal: false, eye: Eye, parts: [left, right]) != (0, 0))
                open.Add(stand.ToString());

        open.Should().BeEmpty("the first wall closes one side of the line and the second wall the other side");
    }

    // The decision on a line along the face of the finer grids' box: only the side inside the box has finer planes, so
    // that side decides. The side outside it has no record of what the 1 m cell dropped, and reading it as open would
    // let the light through every wall there. With the eye at 0.5 m, the 0.5 m grid's box reaches from -3.5 to 4.5 m, and
    // the centers of the 1 m cells from 4 to 5 m and from -4 to -3 m lie on its faces.
    [Theory]
    [InlineData(4)]
    [InlineData(-4)]
    public void AWallAcrossALatticeLineOnTheFaceOfTheFinerGridsBoxClosesIt(float corner)
    {
        Part wall = new(new(0.4f, 0.4f, 0.58f), new(0.6f, 0.6f, 0.6f));
        foreach (float offset in (float[])[-0.083f, -0.031f, 0.017f, 0.047f, 0.101f])
            Line(
                    stand: new(Corner: new(corner, 0, 1), Axis: 2, MirrorFirst: false, MirrorSecond: false),
                    diagonal: false,
                    eye: new(0.5f + offset, 0.031f, 0.083f),
                    parts: wall
                )
                .Should()
                .Be((0f, 0f), $"the wall crosses the line, with the eye {offset} m from the middle of the box");
    }

    /// <summary>
    /// The pass shares of eight hand-over taps of the grid with cells <paramref name="width"/> m wide, two opposite faces
    /// of its box and four corners on each. A hand-over line runs from its cell's center to the center of the coarser
    /// cell, which is a corner of eight cells of its own grid. A wall stands square across each line,
    /// <paramref name="before"/> cells before that corner, or past it when negative. The wall cuts only the tip of the
    /// tap's cell. A block in the cell's far corner has six larger faces, so the cell drops the wall, and the
    /// cells beside the corner keep it. With <paramref name="beside"/>, the block is gone and the wall is a strip in
    /// the same plane that stops short of the tap's cell, so that cell is empty.
    /// </summary>
    private static List<float> HandOversToACornerBehindAWall(float width, float before, bool beside = false)
    {
        int level = width == 0.25f ? 0 : 1;
        var passes = new List<float>();
        foreach (int x in (int[])[-1, 1])
        foreach (int y in (int[])[-1, 1])
        foreach (int z in (int[])[-1, 1])
        {
            VulkanRenderer renderer = Gpu.VolumeRenderer();
            try
            {
                // The line's way along each axis. The tap's cell lies in the outer layer of the box's x face.
                var way = new Vector3(x, y, z);
                Vector3 end = new Vector3(-7 * x, 1, 1) * width;
                Vector3 center = end - way * width / 2;
                var across = Vector3.Normalize(way);
                RenderSnapshot scene = Gpu.DarkSnapshot();
                MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
                MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
                // In the wall's plane, from the line toward the cell beside the tap's cell along x.
                var toBeside = Vector3.Normalize(new(2 * x, -y, -z));
                if (!beside)
                    scene.Instances.Add(
                        Gpu.Instance(
                            mesh: box,
                            material: white,
                            position: center - way * width * 0.3f,
                            scale: new(0.32f * width),
                            chainDepth: TestChains.CamerasFrame,
                            entity: 1
                        )
                    );
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: white,
                        position: end - (across * before - (beside ? 0.35f : 0) * toBeside) * width,
                        scale: new Vector3(beside ? 0.4f : 1.4f, beside ? 0.4f : 1.4f, 0.02f) * width,
                        chainDepth: TestChains.CamerasFrame,
                        rotation: Quaternion.CreateFromRotationMatrix(Basis(toBeside, across)),
                        entity: 2
                    )
                );
                scene.Camera.Position = scene.Camera.PreviousPosition = Eye * width;
                renderer.Render(scene, 1f);

                Vector4 grid = renderer.ReadVolumeGrids()[level];
                Vector3 place = (center - Eye * width - new Vector3(grid.X, grid.Y, grid.Z)) / width;
                int cell = VolumePlanes.CellOf(level, ((int)place.X, (int)place.Y, (int)place.Z));
                uint[] planes = renderer.ReadVolumePlanes();
                VolumePlanes
                    .DroppedBins(planes, cell)
                    .Should()
                    .Be(before > 0 && !beside, "the cell drops the wall that cuts its tip");
                (VolumePlanes.PlanesOf(planes, cell).Length == 0)
                    .Should()
                    .Be(beside, "the strip stops short of the cell");
                renderer
                    .ReadVolumeFieldPoints()[cell]
                    .Should()
                    .Be(Vector3.Zero, "the line starts at the cell's center");
                passes.Add((renderer.ReadVolumeTaps()[2 * (13 * CellCount + cell)] & 0xffff) / 65535f);
            }
            finally
            {
                Gpu.DisposeAndAssertClean(renderer);
            }
        }
        return passes;
    }

    // The turn that takes the x axis to `x` and the z axis to `z`.
    private static Matrix4x4 Basis(Vector3 x, Vector3 z) =>
        new()
        {
            X = new(x, 0),
            Y = new(Vector3.Cross(z, x), 0),
            Z = new(z, 0),
            W = Vector4.UnitW,
        };

    // Until this rule, the walk stopped at the corner and never asked the cells beside it. On #189's walk, two hand-over lines of
    // the 0.5 m grid passed a ceiling that way and lit the wall under it by 50 levels of 255 at the grid's snap.
    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    public void AWallJustBeforeTheCornerWhereAHandOverLineEndsClosesIt(float width) =>
        HandOversToACornerBehindAWall(width: width, before: 0.06f).Should().AllBeEquivalentTo(0f);

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    public void AWallJustPastTheCornerWhereAHandOverLineEndsLeavesItOpen(float width) =>
        HandOversToACornerBehindAWall(width: width, before: -0.06f).Should().AllBeEquivalentTo(1f);

    // The planes of a cell block up to 1/8 cell past its borders, so the strip's plane reaches the line. The line's
    // last cell holds no surface at all, so nothing can stand on the line there.
    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    public void AWallBesideTheEmptyCellWhereAHandOverLineEndsLeavesItOpen(float width) =>
        HandOversToACornerBehindAWall(width: width, before: 0.06f, beside: true).Should().AllBeEquivalentTo(1f);

    /// <summary>
    /// The eye moves by up to 0.12 m around a lattice point, so no grid snaps, and nothing in the scene moves. Every tap
    /// keeps its words: the taps inside the grids, the taps across their borders, and the hand-over taps of the cells
    /// that fade at both eye places. The eye's lattice points lie from 0 to 15.5 m from the anchor, which steps past 16 m.
    /// </summary>
    [Theory]
    [InlineData(0f)]
    [InlineData(7f)]
    [InlineData(15f)]
    [InlineData(40f)]
    public void EveryTapStaysTheSameWhileTheEyeMovesInsideOnePlacementOfTheGrids(float distance)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            RenderSnapshot scene = Gpu.DarkSnapshot();
            foreach (Stand stand in Stands().Where(s => s.MirrorFirst == s.MirrorSecond))
                Add(
                    renderer: renderer,
                    scene: scene,
                    stand: stand with
                    {
                        Corner = stand.Corner + new Vector3(0, stand.Axis - 1, 0),
                    },
                    parts: [.. Blocks, Post]
                );
            AddClutter(renderer, scene);
            Vector3[] places = [.. scene.Instances.Select(i => i.Position)];
            // The first frame puts the anchor at the home's origin.
            Render(renderer: renderer, scene: scene, places: places, middle: Double3.Zero, off: Double3.Zero);

            var random = new Random(191);
            double Step() => random.NextDouble() * 0.24 - 0.12;
            uint[]? first = null;
            int closedTaps = 0;
            Vector4[] firstGrids = [];
            var changed = new HashSet<(int Cell, int Slot)>();
            for (int i = 0; i < 24; i++)
            {
                Render(
                    renderer: renderer,
                    scene: scene,
                    places: places,
                    middle: new(distance, -distance, distance),
                    off: new(Step(), Step(), Step())
                );
                uint[] taps = renderer.ReadVolumeTaps();
                Vector4[] grids = renderer.ReadVolumeGrids();
                first ??= taps;
                if (i == 0)
                    closedTaps = Enumerable.Range(0, taps.Length / 2).Count(t => (taps[2 * t] & 0xffff) == 0);
                firstGrids = firstGrids.Length == 0 ? grids : firstGrids;
                for (int slot = 0; slot < 27; slot++)
                for (int cell = 0; cell < CellCount; cell++)
                {
                    int at = 2 * (slot * CellCount + cell);
                    if (slot == 13 && Fades(grids, cell) != Fades(firstGrids, cell))
                        continue;
                    if (taps[at] != first[at] || taps[at + 1] != first[at + 1])
                        changed.Add((cell, slot));
                }
            }

            VolumeTestReport.Write(
                $"lattice lines, {distance} m from the anchor: {changed.Count} taps change of {closedTaps} closed ones, by level "
                    + string.Join(", ", changed.CountBy(t => VolumePlanes.LevelOfCell(t.Cell)))
            );
            closedTaps.Should().BeGreaterThan(1000, "the scene's surfaces close lines on every level");
            changed.Should().BeEmpty("no surface moved and no grid snapped");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // Renders the scene, whose instances stand at `places` from its middle, with the middle at `middle` in the camera's home
    // and the eye `off` from it. The eye is the render origin, in doubles, as the game builds it: an eye in floats far
    // from the home's origin has so few bits left below a cell that the grids' corners would come out exact.
    private static void Render(
        VulkanRenderer renderer,
        RenderSnapshot scene,
        Vector3[] places,
        Double3 middle,
        Double3 off
    )
    {
        scene.Home = new() { Id = 1, Origin = middle + off };
        for (int i = 0; i < places.Length; i++)
        {
            RenderInstance instance = scene.Instances[i];
            instance.PositionInHome = middle + places[i];
            instance.Position = instance.PreviousPosition = ((Double3)places[i] - off).ToVector3();
            scene.Instances[i] = instance;
        }
        renderer.Render(scene, 1f);
    }

    // Whether the share of a cell is below 1, so that its hand-over tap reads the coarser grid (volume.glsl, shareAt).
    private static bool Fades(Vector4[] grids, int cell)
    {
        int level = VolumePlanes.LevelOfCell(cell);
        if (level == 2)
            return false;
        int local = cell - VolumePlanes.FirstCellOf(level);
        Vector4 grid = grids[level];
        var offset = Vector3.Abs(
            new Vector3(local % 16, local / 16 % 16, local / 256)
                + new Vector3(0.5f)
                + new Vector3(grid.X, grid.Y, grid.Z) / grid.W
        );
        return 8 - MathF.Max(offset.X, MathF.Max(offset.Y, offset.Z)) < 1;
    }

    // Boxes of 5 cm to 0.8 m through the three grids, each with its faces on multiples of 1/16 m, so that their edges lie
    // on the borders of the masks' columns, and a floor and posts across the two finer grids' borders.
    private static void AddClutter(VulkanRenderer renderer, RenderSnapshot scene)
    {
        var random = new Random(189);
        var world = new Stand(Corner: Vector3.Zero, Axis: 2, MirrorFirst: false, MirrorSecond: false);
        for (int i = 0; i < 160; i++)
        {
            Vector3 low = new Vector3(random.Next(-96, 96), random.Next(-48, 48), random.Next(-96, 96)) / 16;
            Vector3 size = new Vector3(random.Next(1, 12), random.Next(1, 12), random.Next(1, 12)) / 16;
            Add(renderer: renderer, scene: scene, stand: world, parts: new Part(low, low + size));
        }
        Add(renderer: renderer, scene: scene, stand: world, parts: new Part(new(-9, -2.1f, -9), new(9, -2, 9)));
    }
}
