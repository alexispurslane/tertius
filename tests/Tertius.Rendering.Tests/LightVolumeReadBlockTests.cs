using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE READ'S BLOCK (#201, #206, volume.glsl): the share of a line that a plane blocks in the per-pixel read follows the
/// sheet that the plane belongs to. A slender part, narrower than the columns of the plane's masks, blocks a small share,
/// so a post casts no dark lobe with a firm edge on the floor at its base. A sheet that closes its cell blocks whole,
/// however it folds in the cell, so no light of the cells outside a hull reaches a surface at the hull's foot.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeReadBlockTests
{
    // The floor's top face (m), as both probes read it.
    private const float Floor = -0.935f;

    private static float[] Probe(string name, Action<VulkanRenderer, RenderSnapshot> addScene)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer(screenTrace: true);
        try
        {
            var probe = ScreenTraceProbe.On(renderer, name);
            RenderSnapshot scene = Gpu.DarkSnapshot();
            addScene(renderer, scene);
            renderer.Render(scene, 1f);
            renderer
                .ReadVolumeGrids()[0]
                .Should()
                .Be(new Vector4(x: -2, y: -2, z: -2, w: 0.25f), "the scene is given on this grid");
            return probe.Read();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static void Add(VulkanRenderer renderer, RenderSnapshot scene, MeshData mesh, Vector3 center, Vector3 size)
    {
        MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
        scene.Instances.Add(
            Gpu.Instance(
                mesh: renderer.CreateMesh(mesh),
                material: white,
                position: center,
                scale: size,
                chainDepth: TestChains.CamerasFrame,
                entity: (uint)scene.Instances.Count + 1
            )
        );
    }

    private static void AddBox(VulkanRenderer renderer, RenderSnapshot scene, Vector3 min, Vector3 max) =>
        Add(
            renderer: renderer,
            scene: scene,
            mesh: Primitives.Box(new(0.5f)),
            center: (min + max) / 2,
            size: max - min
        );

    /// <summary>
    /// The post stands at several places against the 1 m grid, whose mask columns are 25 cm wide: in the middle of a column,
    /// across the border of two columns, beside it, and across the border of two cells, in halves and by 1 and 4 cm.
    /// </summary>
    [Theory]
    [InlineData(0.12f, 0.28f)]
    [InlineData(0.25f, 0.2f)]
    [InlineData(0.0f, 0.2f)]
    [InlineData(0.015f, 0.2f)]
    [InlineData(0.1f, 0.06f)]
    [InlineData(0.37f, 0.0f)]
    public void AFloorAtTheBaseOfAPostThinnerThanAMaskColumnSeesMostOfEachLevelsCorners(float x, float y)
    {
        // A post 5 cm square and 1 m high, as a railing's post, beside the probe's 200 places, 4 mm apart.
        float[] image = Probe(
            "volume_line_shares_probe.comp",
            (renderer, scene) =>
            {
                AddBox(
                    renderer: renderer,
                    scene: scene,
                    min: new(-1, -0.75f, Floor - 0.04f),
                    max: new(1, 0.75f, Floor)
                );
                AddBox(
                    renderer: renderer,
                    scene: scene,
                    min: new(x - 0.025f, y - 0.025f, Floor),
                    max: new(x + 0.025f, y + 0.025f, Floor + 1)
                );
            }
        );
        // The 0.5 m and 1 m levels, whose columns, 12.5 and 25 cm wide, are wider than the post.
        (float Place, float Seen)[][] levels =
        [
            .. new[] { 1, 2 }.Select(level =>
                Enumerable
                    .Range(0, 200)
                    .Select(place => (image[16 * place], image[4 * (4 * place + 1 + level)]))
                    .ToArray()
            ),
        ];
        (float Place, float Seen)[] least = [.. levels.Select(line => line.MinBy(s => s.Seen))];
        float[] steps = [.. levels.Select(line => line.Zip(line.Skip(1), (a, b) => MathF.Abs(a.Seen - b.Seen)).Max())];

        VolumeTestReport.Write(
            $"Read's block, a post at ({x}, {y}): least seen part {least[0].Seen:G3} of the 0.5 m level at x = "
                + $"{least[0].Place:G3} m, {least[1].Seen:G3} of the 1 m level at x = {least[1].Place:G3} m; largest "
                + $"steps {steps[0]:G3}, {steps[1]:G3}"
        );
        least.Should().OnlyContain(s => s.Seen > 0.5f, "the post hides a small part of the light of a level's cells");
        steps.Should().OnlyContain(s => s < 0.1f, "the post's shadow has no hard edge");
    }

    // How the hull's two sides lean, as the directions up the sheet below and above the fold (x, z).
    private static readonly Vector2 Below = Vector2.Normalize(new(0.57f, 0.82f));
    private static readonly Vector2 Above = Vector2.Normalize(new(-0.25f, 0.97f));

    /// <summary>
    /// A hull past the floor's end, as the Blue Danube's (#206). Below <paramref name="fold"/> (x, z) it leans out by 35°,
    /// and above it leans in by 14°.
    /// </summary>
    private static MeshData FoldedHull(Vector2 fold) => Sheet(fold - 1.2f * Below, fold, fold + 2.6f * Above);

    /// <summary>
    /// A sheet without thickness whose two sides are both drawn, 5 m long along y, with a fold. The three places (x, z) are
    /// its lower edge, its fold and its upper edge.
    /// </summary>
    private static MeshData Sheet(Vector2 low, Vector2 fold, Vector2 high)
    {
        Vector2[] up = [low, fold, fold, high];
        Vertex[] vertices =
        [
            .. from i in Enumerable.Range(0, 8)
            let along = Vector2.Normalize(i < 4 ? fold - low : high - fold)
            select new Vertex
            {
                Position = new(x: up[i / 2].X, y: i % 2 == 0 ? -2.6f : 2.4f, z: up[i / 2].Y),
                Normal = new(x: along.Y, y: 0, z: -along.X),
            },
        ];
        uint[] side = [0, 1, 3, 0, 3, 2, 4, 5, 7, 4, 7, 6];
        return new(vertices, [.. side, .. Enumerable.Reverse(side)]) { Lods = [] };
    }

    /// <summary>
    /// The fold's place (x, z) at several offsets against the 1 m grid, whose cell here spans x from 0 to 1 m and z from
    /// -1 to 0 m. At each of them, at least 17% of the 1 m level's weight at some place lies outside the hull.
    /// </summary>
    public static TheoryData<float, float> Folds
    {
        get
        {
            var folds = new TheoryData<float, float>();
            foreach (float x in new[] { 0.1f, 0.2f, 0.3f, 0.4f })
            foreach (float z in new[] { -0.8f, -0.65f, -0.5f, -0.35f })
                folds.Add(x, z);
            return folds;
        }
    }

    [Theory]
    [MemberData(nameof(Folds))]
    public void AFloorAtTheFootOfAClosedHullTakesNoLightFromTheCellsOutsideWhereverTheHullFolds(
        float foldX,
        float foldZ
    )
    {
        Vector2 fold = new(foldX, foldZ);
        float end = foldX - Below.X / Below.Y * (foldZ - Floor) - 0.01f;
        float[] image = Probe(
            "volume_corner_probe.comp",
            (renderer, scene) =>
            {
                AddBox(
                    renderer: renderer,
                    scene: scene,
                    min: new(-1, -0.75f, Floor - 0.04f),
                    max: new(end, 0.75f, Floor)
                );
                Add(renderer: renderer, scene: scene, mesh: FoldedHull(fold), center: default, size: Vector3.One);
            }
        );
        bool Outside(Vector3 p)
        {
            Vector2 from = new Vector2(p.X, p.Z) - fold;
            return from.X * Below.Y - from.Y * Below.X > 0.02f || from.X * Above.Y - from.Y * Above.X > 0.02f;
        }
        // For each place on the floor and each level, the weight of the corners outside the hull, and the part of it that
        // the level's own lines and its handed-down lines pass.
        (int Level, float Weight, float Passed)[] reads =
        [
            .. from place in Enumerable.Range(0, 80)
            where image[4 * 49 * place] < end
            from level in Enumerable.Range(0, 3)
            let outside = Enumerable
                .Range(8 * level, 8)
                .Select(k => 4 * 49 * place + 4 + 8 * k)
                .Where(at => image[at + 3] > 0.5f && Outside(new(image[at], image[at + 1], image[at + 2])))
                .ToArray()
            select (
                level,
                outside.Sum(at => image[at + 6]),
                MathF.Max(
                    outside.Sum(at => image[at + 6] * image[at + 4]),
                    outside.Sum(at => image[at + 6] * image[at + 5])
                )
            ),
        ];
        float[] passed = [.. Enumerable.Range(0, 3).Select(l => reads.Where(r => r.Level == l).Max(r => r.Passed))];

        VolumeTestReport.Write(
            $"Read's block, the foot of a hull with a fold at ({foldX}, {foldZ}): the most weight outside the hull on the "
                + $"1 m level {reads.Where(r => r.Level == 2).Max(r => r.Weight):G3}; the most that passes, by level "
                + string.Join(" ", passed.Select(p => $"{p:G3}"))
        );
        reads.Should().Contain(r => r.Level == 2 && r.Weight > 0.15f, "the 1 m level's corners reach through the hull");
        passed.Should().OnlyContain(p => p < 0.01f, "the hull stands between the floor and the cells outside");
    }

    private static VolumePlanes.Placed Box(Vector3 min, Vector3 max, Quaternion? rotation = null) =>
        new(
            Mesh: Primitives.Box(new(0.5f)),
            Position: (min + max) / 2,
            Rotation: rotation ?? Quaternion.Identity,
            Scale: max - min
        );

    /// <summary>
    /// The planes that face along z, either way, in the 1 m cell that spans x from 5 to 6 m, y from 0 to 1 m and z from -6
    /// to -5 m, outside the finer grids' boxes.
    /// </summary>
    private static VolumePlanes.Plane[] PlanesAlongZ(params VolumePlanes.Placed[] placed) =>
        PlanesAlongZ((X: 14, Y: 9, Z: 3), placed);

    private static VolumePlanes.Plane[] PlanesAlongZ((int X, int Y, int Z) cell, VolumePlanes.Placed[] placed)
    {
        (uint[] planes, _, Vector4[] grids) = LightVolumePlanesTests.Capture(placed);
        grids[2].Should().Be(new Vector4(x: -9, y: -9, z: -9, w: 1), "the cell is given on this grid");
        return [.. VolumePlanes.PlanesOf(planes, VolumePlanes.CellOf(level: 2, c: cell)).Where(p => p.Facing / 2 == 2)];
    }

    private static readonly VolumePlanes.Placed Post = Box(new(5.6f, -0.5f, -5.3f), new(5.65f, 1.5f, -5.25f));

    [Fact]
    public void APostThinnerThanAColumnBlocksAFifthOfALineAtEachOfItsFaces()
    {
        VolumePlanes.Plane[] faces = PlanesAlongZ(Post);

        faces.Should().HaveCount(2).And.OnlyContain(p => p.Block == 0.2f);
    }

    [Fact]
    public void APostStaysSlenderInFrontOfAWall()
    {
        // The wall's face lies 20 cm behind the post, in the next third of the cell.
        VolumePlanes.Placed wall = Box(new(3, -2, -5.7f), new(8, 3, -5.5f));
        VolumePlanes.Plane[] faces = PlanesAlongZ(Post, wall);

        faces.Where(p => p.Mask != 0xffff).Should().HaveCount(2).And.OnlyContain(p => p.Block == 0.2f);
        faces.Where(p => p.Mask == 0xffff).Should().NotBeEmpty().And.OnlyContain(p => p.Block == 1);
    }

    [Fact]
    public void TheStripOfAWallThatACellsFaceCutsOffBlocksWhole()
    {
        // The wall ends 20 cm inside the cell, so it fills one column there. Its other 2 m lie in the next cells.
        VolumePlanes.Plane[] strip = PlanesAlongZ(Box(new(3, -2, -5.42f), new(5.2f, 3, -5.37f)));

        strip.Should().HaveCount(2).And.OnlyContain(p => p.Mask == 0x1111 && p.Block == 1);
    }

    [Theory]
    [InlineData(0.02f)]
    [InlineData(0.05f)]
    [InlineData(0.08f)]
    public void TheLipOfAHullPastASharpFoldBlocksWholeWhenTheHullGoesOnInTheNextCell(float foldAbove)
    {
        // The hull comes down through the cell above and folds by 80° just above the cell's top face. Only its lip, which
        // ends 12 cm below the fold, reaches into the cell. It touches one row of columns and covers no center. The plane of
        // the lip, carried on past the fold, soon leaves the hull. The mesh's x, y and z axes turn to the world's z, x and y axes.
        Vector2 fold = new(0.55f, 1 + foldAbove);
        var hull = new VolumePlanes.Placed(
            Mesh: Sheet(fold + new Vector2(-0.1f, -0.12f), fold, fold + new Vector2(-1.72f, 2)),
            Position: new(x: 5.5f, y: 0, z: -6),
            Rotation: Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.One), -2 * MathF.PI / 3),
            Scale: Vector3.One
        );
        VolumePlanes.Plane[] lip = PlanesAlongZ(hull);

        lip.Should().HaveCount(2).And.OnlyContain(p => p.Mask == 0xf000);
        lip.Should().OnlyContain(p => p.Block == 1, "the lip and the hull are one sheet");
    }

    [Fact]
    public void AStripWiderThanAColumnBlocksWholeWhereItCoversTheCentersOfOneRowOnly()
    {
        // 30 cm wide, from 5.3 to 5.6 m: it covers the centers of the second row of columns and reaches into the third.
        VolumePlanes.Plane[] strip = PlanesAlongZ(Box(new(5.3f, -2, -5.42f), new(5.6f, 3, -5.37f)));

        strip.Should().HaveCount(2).And.OnlyContain(p => p.Mask == 0x6666 && p.Block == 1);
    }

    [Theory]
    [InlineData(0.55f)]
    [InlineData(0.6f)]
    public void ACurvedBodyThatTouchesEveryColumnButLeavesCentersOpenBlocksByItsFlatness(float radius)
    {
        // A ball's cap in the middle of the cell, as a person's shoulder in a 0.25 m cell. It reaches into the columns at the
        // cell's corners and ends before their centers, so lines pass it there. Its plane stands in the open air past it.
        var ball = new VolumePlanes.Placed(
            Mesh: Primitives.Sphere(radius, segments: 48, rings: 24),
            Position: new(x: 5.5f, y: 0.5f, z: -5.9f),
            Rotation: Quaternion.Identity,
            Scale: Vector3.One
        );
        VolumePlanes.Plane[] cap = [.. PlanesAlongZ(ball).Where(p => p.Facing == 4)];

        cap.Aggregate(0u, (all, p) => all | p.Mask).Should().Be(0xffffu, "the cap touches every column");
        cap.Aggregate(0u, (all, p) => all | p.Centers).Should().NotBe(0xffffu, "the cap leaves centers open");
        cap.Should().OnlyContain(p => p.Block < 0.9f, "the cap does not close the cell");
    }

    [Fact]
    public void AStripAtOneBorderOfAGridStaysSlenderBesideAPlateAtTheOppositeBorder()
    {
        // The strip stands in the first cell of a row of the 1 m grid, at x from -9 m. The plate fills the last cell of the
        // row before, at x up to 9 m, at the same height. Only the cells' numbers are neighbors.
        VolumePlanes.Plane[] planes = PlanesAlongZ(
            (X: 0, Y: 11, Z: 12),
            [
                Box(new(-8.99f, 1.9f, 3.49f), new(-8.94f, 3.1f, 3.51f)),
                Box(new(8.01f, 1.01f, 3.49f), new(8.99f, 1.99f, 3.51f)),
            ]
        );

        planes.Should().HaveCount(2).And.OnlyContain(p => p.Block == 0.2f);
    }

    [Theory]
    [InlineData(0.6f)]
    [InlineData(0.7f)]
    [InlineData(-0.75f)]
    public void ATiltedWallBlocksWholeInEveryThirdOfEveryCellThatItCrosses(float tilt)
    {
        // At a tilt near 45°, a third of a cell holds a strip of the wall little more than one column wide.
        Vector3 middle = new(5.3f, 0.4f, -5.6f);
        Vector3 half = new(3.5f, 3.5f, 0.01f);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, tilt);
        (uint[] planes, _, _) = LightVolumePlanesTests.Capture([Box(middle - half, middle + half, turn)]);
        // The cells whose centers lie at least a cell's diagonal inside the wall's edges.
        VolumePlanes.Plane[] inside =
        [
            .. from cell in Enumerable.Range(VolumePlanes.FirstCellOf(2), 18 * 18 * 18)
            let i = cell - VolumePlanes.FirstCellOf(2)
            let center = new Vector3(x: i % 18 - 8.5f, y: i / 18 % 18 - 8.5f, z: i / 324 - 8.5f)
            let local = Vector3.Abs(Vector3.Transform(center - middle, Quaternion.Inverse(turn)))
            where local.X < 1.7f && local.Y < 1.7f
            from plane in VolumePlanes.PlanesOf(planes, cell)
            select plane,
        ];

        inside.Should().HaveCountGreaterThan(8).And.OnlyContain(p => p.Block == 1);
    }

    // 160 posts, plates, balls and folded hulls at seeded places around the camera, half of them turned.
    private static VolumePlanes.Placed[] RoomOfPostsPlatesFoldsAndBalls()
    {
        var random = new Random(201);
        Vector3 Anywhere() =>
            new(x: random.NextSingle() * 14 - 7, y: random.NextSingle() * 14 - 7, z: random.NextSingle() * 14 - 7);
        Quaternion Turned() =>
            Quaternion.CreateFromYawPitchRoll(random.NextSingle(), random.NextSingle(), random.NextSingle());
        return
        [
            .. Enumerable
                .Range(0, 160)
                .Select(i =>
                {
                    Vector3 at = Anywhere();
                    Vector3 half = (i % 4) switch
                    {
                        0 => new(0.03f, 0.9f, 0.03f),
                        1 => new(1.1f, 1.4f, 0.02f),
                        _ => new(0.3f),
                    };
                    return (i % 4) switch
                    {
                        2 => new(
                            Mesh: Primitives.Sphere(0.35f, segments: 24, rings: 12),
                            Position: at,
                            Rotation: Turned(),
                            Scale: Vector3.One
                        ),
                        3 => new(Mesh: FoldedHull(default), Position: at, Rotation: Turned(), Scale: new(0.6f)),
                        _ => Box(at - half, at + half, i % 8 < 4 ? null : Turned()),
                    };
                }),
        ];
    }

    [Fact]
    public void TheReducePassGivesEachPlaneTheCSharpCopysBlockInARoomOfPostsPlatesFoldsAndBalls()
    {
        (uint[] gpu, uint[] bins, _) = LightVolumePlanesTests.Capture(
            RoomOfPostsPlatesFoldsAndBalls(),
            keepBins: true
        );
        uint[] reference = VolumePlanes.Reduce(bins);
        (float Gpu, float Reference)[] blocks =
        [
            .. Enumerable
                .Range(0, 14024)
                .SelectMany(cell =>
                    VolumePlanes
                        .PlanesOf(gpu, cell)
                        .Zip(VolumePlanes.PlanesOf(reference, cell), (a, b) => (a.Block, b.Block))
                ),
        ];
        int differing = blocks.Count(b => MathF.Abs(b.Gpu - b.Reference) > 1.01f / VolumePlanes.BlockSteps);

        VolumeTestReport.Write(
            $"Read's block, the reduce pass against the copy: {blocks.Length} planes, {differing} differ, "
                + $"{blocks.Count(b => b.Reference == 1)} whole, {blocks.Count(b => b.Reference <= 0.2f)} at most a fifth"
        );
        blocks.Count(b => b.Reference == 1).Should().BeGreaterThan(1000, "the plates and the folds are walls");
        blocks.Count(b => b.Reference == 0.2f).Should().BeGreaterThan(1000, "the posts are slender");
        blocks.Count(b => b.Reference is > 0.2f and < 1).Should().BeGreaterThan(100, "the balls are bodies");
        differing.Should().Be(0, "the shader follows the copy's sheet");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void ABodyThatMovesBlocksTheReadAsItDoesAtRest(int everyMoving)
    {
        // The capture keeps the masks of moving surfaces apart from those at rest. A sheet joins both. With every third body
        // moving, many sheets hold surfaces of both kinds.
        VolumePlanes.Placed[] placed = RoomOfPostsPlatesFoldsAndBalls();
        (uint[] atRest, _, _) = LightVolumePlanesTests.Capture(placed);
        (uint[] moving, _, _) = LightVolumePlanesTests.Capture(
            [.. placed.Select((p, i) => p with { Moves = i % everyMoving == 0 })]
        );
        (VolumePlanes.Plane AtRest, VolumePlanes.Plane Moving)[] planes =
        [
            .. Enumerable
                .Range(0, 14024)
                .SelectMany(cell => VolumePlanes.PlanesOf(atRest, cell).Zip(VolumePlanes.PlanesOf(moving, cell))),
        ];

        planes.Should().HaveCountGreaterThan(8000);
        planes.Count(p => p.AtRest.Block != p.Moving.Block).Should().Be(0, "a body's shape decides, not its motion");
    }
}
