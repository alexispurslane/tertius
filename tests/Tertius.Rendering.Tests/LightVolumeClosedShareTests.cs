using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE CLOSED SHARE (#191, volume_prep.comp). Walls close the whole cone of a separated tap, but the tap's cell sees only
/// some of their planes. The cover of every plane that the open space around the cell sees fills the closed share. A
/// plane that the cell itself does not see gives at most the mean light of the planes that it sees. So a small bright
/// plane keeps its own area beside a large dark one, and a hidden plane never adds light that the cell does not see.
/// The scenes are squares in one 0.25 m cell. A large wall faces -x, a small square faces -y, and a chip of 1/11 cell
/// stands on the line from the wall's mean place to the field point that reads the cell, and hides the wall from it.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeClosedShareTests
{
    // The red radiance of the glowing square.
    private const float Radiance = 8;

    // The projected area of the small square along the diagonal, in cell faces: a square of a quarter cell a side.
    private const float SmallArea = 0.0625f;

    // The plane slots of a cell (volume.glsl).
    private const int PlanesPerCell = 6;

    // The gap between a room's walls and the shell outside them, in m. It is more than a third of a 1 m cell, so a cell
    // that holds both sorts them into two bins (volume.glsl, THE BINS) and keeps them as two planes.
    private const float ShellGap = 0.4f;

    // The sweep direction whose light travels along (-1, -1, -1), with one tap of weight 1.
    private const int Diagonal = 31;

    // The slot of the tap whose light travels along that direction.
    private static readonly int Diagonally = VolumeSweepLayout.TapSlot((-1, -1, -1));

    // The cell that holds the squares.
    private static readonly (int X, int Y, int Z) Held = (10, 10, 10);

    /// <summary>
    /// The places of the three squares, from 0 at the low corner of the cell that holds them to 1 at its high corner.
    /// </summary>
    private readonly record struct Places(Vector3 Wall, Vector3 Small, Vector3 Chip)
    {
        /// <summary>The three squares: either the wall or the small one glows, and the rest is black.</summary>
        public Square[] Squares(bool wallGlows) =>
            [
                new(Place: Wall, Normal: -Vector3.UnitX, Width: 7, Depth: 7, Glows: wallGlows),
                new(Place: Small, Normal: -Vector3.UnitY, Width: 0.25f, Depth: 0.25f, Glows: !wallGlows),
                new(Place: Chip, Normal: -Vector3.UnitX, Width: 0.09f, Depth: 0.09f, Glows: false),
            ];
    }

    /// <summary>
    /// A one-sided rectangle in the units of a 0.25 m cell: its center from the cell's low corner, the axis that it
    /// faces along, and its size. For a rectangle that faces along y, the width runs along x and the depth along z.
    /// </summary>
    private readonly record struct Square(Vector3 Place, Vector3 Normal, float Width, float Depth, bool Glows);

    // The wall crosses the cell in front of its center, so the cell's field point lies behind the wall, and the wall
    // separates the tap that the next cell along the diagonal takes from it.
    private static readonly Places UpstreamOfTheTap = new(
        Wall: new(0.35f, 0.5f, 0.5f),
        Small: new(0.125f, 0.15f, 0.625f),
        Chip: new(0.2f, 0.325f, 0.325f)
    );

    // The wall crosses the cell behind its center, so it closes the cell's own tap along the diagonal.
    private static readonly Places InTheTapsOwnCell = new(
        Wall: new(0.8f, 0.5f, 0.5f),
        Small: new(0.125f, 0.8f, 0.125f),
        Chip: new(0.65f, 0.55f, 0.55f)
    );

    [Fact]
    public void ASmallBrightPlaneBesideALargeDarkOneThatAChipHidesGivesATapItsOwnAreaOnly()
    {
        float light = LightOfTheNextCell(UpstreamOfTheTap, wallGlows: false);

        light
            .Should()
            .BeInRange(0.95f * SmallArea, 1.05f * SmallArea, "the dark wall covers the rest of the tap's closed share");
    }

    [Fact]
    public void ALargeBrightPlaneThatAChipHidesGivesNoLightToATapThatSeesOnlyADarkOne()
    {
        float light = LightOfTheNextCell(UpstreamOfTheTap, wallGlows: true);

        light.Should().Be(0, "a hidden plane gives at most the light of the planes that the tap sees");
    }

    [Fact]
    public void ASmallBrightPlaneOfACellBesideItsLargeDarkOneThatAChipHidesGivesTheCellItsOwnAreaOnly()
    {
        float light = LightOfTheCellItself(InTheTapsOwnCell, wallGlows: false);

        light
            .Should()
            .BeInRange(
                0.95f * SmallArea,
                1.05f * SmallArea,
                "the cell's dark wall covers the rest of the closed share"
            );
    }

    /// <summary>
    /// The same cell in the 0.25 m grid's last layer, whose share is 0.04: it hands 0.96 of its light over to the 0.5 m
    /// grid, and its own wall closes the hand-over's line (THE HAND-OVER'S FILL). The light travels along (-1, -1, 1),
    /// because a plane in the grid's last layer sends nothing along a direction that leaves the grid (planeRates).
    /// </summary>
    [Fact]
    public void ASmallBrightPlaneOfACellInTheFadingLayerGivesTheClosedHandOverItsOwnAreaOnly()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            (int X, int Y, int Z) cell = (Held.X, Held.Y, 0);
            // 0.46 of a 0.25 m cell along +z from a lattice point.
            Vector3 eye = new(0, 0, 0.115f);
            Render(renderer: renderer, cell: cell, eye: eye, squares: InTheTapsOwnCell.Squares(wallGlows: false));
            VolumeSweepLayout
                .CellShare(0, renderer.ReadVolumeGrids()[0], cell)
                .Should()
                .BeInRange(0.01f, 0.1f, "the cell hands most of its light over");
            uint[] taps = renderer.ReadVolumeTaps();
            (taps[TapIndex(VolumeSweepLayout.HandOffSlot, cell)] & 0xffff).Should().Be(0, "the wall closes the line");
            ShouldSeeTheSmallSquareButNotTheWall(renderer, cell, VolumeSweepLayout.HandOffSlot);

            Emission(renderer, cell, direction: 15)
                .Should()
                .BeInRange(0.95f * SmallArea, 1.05f * SmallArea, "the dark wall covers the rest of the closed share");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A small glowing square in the cell H between a tap's two cells closes the tap's line (its hit), in front of a wall
    /// that faces away. A dark shelf of a quarter cell face stands beside the square in H. The two cover 5/16 of the
    /// closed share, and the rest takes their mean light, a fifth of the glow. With <paramref name="chip"/>, a chip under
    /// the shelf hides it from the tap's cell, and only the open space around that cell sees it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADarkPlaneBesideASmallBrightHitTakesItsPartOfTheTapsClosedShare(bool chip)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            (int X, int Y, int Z) reader = (Held.X - 1, Held.Y - 1, Held.Z - 1);
            // The places count from the low corner of the reader, so H is the cell from (1, 0, 0) to (2, 1, 1). The
            // plate in the reader's center moves its field point toward H, so the line to the cell Held crosses H.
            Square[] squares =
            [
                new(Place: new(0.5f, 0.5f, 0.5f), Normal: Vector3.UnitX, Width: 0.5f, Depth: 0.5f, Glows: false),
                new(Place: new(1.05f, 0.875f, 0.875f), Normal: -Vector3.UnitX, Width: 0.25f, Depth: 0.25f, Glows: true),
                new(Place: new(1.225f, 0.7f, 0.5f), Normal: -Vector3.UnitY, Width: 0.25f, Depth: 1, Glows: false),
                new(Place: new(1.35f, 1.5f, 1.5f), Normal: Vector3.UnitX, Width: 7, Depth: 7, Glows: false),
            ];
            if (chip)
                squares =
                [
                    .. squares,
                    new(
                        Place: new(1.045f, 0.64f, 0.55f),
                        Normal: -Vector3.UnitY,
                        Width: 0.09f,
                        Depth: 0.09f,
                        Glows: false
                    ),
                ];
            Render(renderer: renderer, cell: reader, eye: Vector3.Zero, squares: squares);
            uint[] taps = renderer.ReadVolumeTaps();
            int tap = TapIndex(Diagonally, reader);
            (taps[tap] & 0xffff).Should().Be(0, "the glowing square and the wall close the tap");
            ((taps[tap + 1] >> 8) & 1).Should().Be(1, "no way around the wall joins the two cells");
            ((taps[tap + 1] & 0xff) / 6).Should().Be((uint)VolumeSweepLayout.TapSlot((1, 0, 0)), "the hit lies in H");
            SeesTheShelf(renderer, (reader.X + 1, reader.Y, reader.Z))
                .Should()
                .Be(!chip, "only the chip hides the shelf");

            Emission(renderer, reader, Diagonal)
                .Should()
                .BeInRange(0.18f, 0.22f, "the shelf covers four times the square's area");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void ALargeBrightPlaneOfACellThatAChipHidesGivesNoLightWhereTheCellSeesOnlyADarkOne()
    {
        float light = LightOfTheCellItself(InTheTapsOwnCell, wallGlows: true);

        light.Should().Be(0, "a hidden plane gives at most the light of the planes that the cell sees");
    }

    /// <summary>
    /// A closed room of glowing walls stands in a black shell, so some of the room's corner cells hold the shell's planes
    /// behind the walls' small patches. No cell in the room sees the shell, so the shell takes no part of the closed
    /// share, and every cell inside the room still takes the walls' radiance. The sizes keep the walls off the border of
    /// the 0.5 m grid, where a cell between the wall and the shell gives the border taps its light.
    /// </summary>
    [Theory]
    [InlineData(2f)]
    [InlineData(5f)]
    [InlineData(7f)]
    public void ABlackShellBehindTheWallsOfAGlowingRoomTakesNoLightFromTheRoom(float size)
    {
        (float lowest, float highest) = LightInARoomInAShell(size, walls: LightVolumeFurnaceTests.Glow, shell: default);

        lowest.Should().BeGreaterThanOrEqualTo(0.95f, "every line from a cell inside the room ends on a glowing wall");
        highest.Should().BeLessThanOrEqualTo(1.05f, "nothing glows brighter than the walls");
    }

    /// <summary>
    /// A closed room of black walls stands in a glowing shell, as a dark room stands in a sunlit hull. The taps into the
    /// room's corner cells see only the walls, so no light of the shell enters the room.
    /// </summary>
    [Theory]
    [InlineData(2f)]
    [InlineData(5f)]
    [InlineData(7f)]
    public void AGlowingShellBehindTheWallsOfABlackRoomGivesNoLightToTheRoom(float size)
    {
        (_, float highest) = LightInARoomInAShell(size, walls: default, shell: LightVolumeFurnaceTests.Glow);

        highest.Should().Be(0, "every line from a cell inside the room ends on a black wall");
    }

    /// <summary>
    /// The lowest and highest light over <see cref="LightVolumeFurnaceTests.Glow"/>, of every direction of every cell
    /// that lies wholly inside a room of <paramref name="size"/> m a side whose walls emit <paramref name="walls"/>, in a
    /// shell outside them that faces the room and emits <paramref name="shell"/>.
    /// </summary>
    private static (float Lowest, float Highest) LightInARoomInAShell(float size, Vector3 walls, Vector3 shell)
    {
        VulkanRenderer renderer = LightVolumeFurnaceTests.Renderer();
        try
        {
            LightVolumeFurnaceTests.RenderRooms(renderer, (size, walls), (size + 2 * ShellGap, shell));
            Vector4[] field = renderer.ReadVolumeField();
            Vector4[] grids = renderer.ReadVolumeGrids();
            float lowest = float.MaxValue,
                highest = 0;
            for (int level = 0; level < VolumeSweepLayout.Levels; level++)
            {
                Vector4 grid = grids[level];
                int side = VolumeSweepLayout.SideOf(level);
                for (int cell = 0; cell < side * side * side; cell++)
                {
                    var at = new Vector3(cell % side, cell / side % side, cell / side / side);
                    Vector3 place = new Vector3(grid.X, grid.Y, grid.Z) + (at + new Vector3(0.5f)) * grid.W;
                    var offset = Vector3.Abs(place - LightVolumeFurnaceTests.Center);
                    if (MathF.Max(offset.X, MathF.Max(offset.Y, offset.Z)) > size / 2 - grid.W)
                        continue;
                    for (int d = 0; d < VolumeSweepLayout.Directions; d++)
                    {
                        float light =
                            field[VolumeSweepLayout.FieldIndex(level, d, cell)].X / LightVolumeFurnaceTests.Glow.X;
                        lowest = MathF.Min(lowest, light);
                        highest = MathF.Max(highest, light);
                    }
                }
            }
            VolumeTestReport.Write(
                $"a {size} m room of {walls.X} in a shell of {shell.X}: light from {lowest:F4} to {highest:F4} of the glow"
            );
            return (lowest, highest);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The light that the cell after <see cref="Held"/> along the diagonal takes through its tap, over the glow.
    /// </summary>
    private static float LightOfTheNextCell(Places places, bool wallGlows) =>
        LightAlongTheDiagonal(
            places: places,
            wallGlows: wallGlows,
            reader: (Held.X - 1, Held.Y - 1, Held.Z - 1),
            readerSlot: Diagonally
        );

    /// <summary>The light that the planes of <see cref="Held"/> give its own field along the diagonal, over the glow.</summary>
    private static float LightOfTheCellItself(Places places, bool wallGlows) =>
        LightAlongTheDiagonal(
            places: places,
            wallGlows: wallGlows,
            reader: Held,
            readerSlot: VolumeSweepLayout.HandOffSlot
        );

    /// <summary>
    /// The light that the cell <paramref name="reader"/> takes along the diagonal from the squares in
    /// <see cref="Held"/>, over the glow. <paramref name="readerSlot"/> is the tap slot of the vector from
    /// <see cref="Held"/> to the reader. Checks that the reader's one tap is closed and separated.
    /// </summary>
    private static float LightAlongTheDiagonal(
        Places places,
        bool wallGlows,
        (int X, int Y, int Z) reader,
        int readerSlot
    )
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            Render(renderer: renderer, cell: Held, eye: Vector3.Zero, squares: places.Squares(wallGlows));
            uint[] taps = renderer.ReadVolumeTaps();
            int tap = TapIndex(Diagonally, reader);
            (taps[tap] & 0xffff).Should().Be(0, "the wall closes the tap");
            ((taps[tap + 1] >> 8) & 1).Should().Be(1, "no way around the wall joins the two cells");
            ShouldSeeTheSmallSquareButNotTheWall(renderer, Held, readerSlot);
            return Emission(renderer, reader, Diagonal);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // Renders `squares`, placed from the low corner of the cell `cell` of the 0.25 m grid, in the dark from `eye`. The
    // first render only gives the grid's place, relative to the eye.
    private static void Render(VulkanRenderer renderer, (int X, int Y, int Z) cell, Vector3 eye, Square[] squares)
    {
        MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
        MaterialId glow = EnvironmentScenes.Emissive(renderer, new(Radiance, 0, 0));
        MaterialId black = EnvironmentScenes.Emissive(renderer, Vector3.Zero);
        RenderSnapshot scene = Gpu.DarkSnapshot();
        scene.Camera.Position = scene.Camera.PreviousPosition = eye;
        renderer.Render(scene, 1f);
        Vector4 grid = renderer.ReadVolumeGrids()[0];
        Vector3 low = eye + new Vector3(grid.X, grid.Y, grid.Z) + new Vector3(cell.X, cell.Y, cell.Z) * grid.W;
        foreach (Square square in squares)
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: plane,
                    material: square.Glows ? glow : black,
                    position: low + square.Place * grid.W,
                    scale: new(square.Width / 2 * grid.W, 1, square.Depth / 2 * grid.W),
                    rotation: EnvironmentScenes.FrontToward(square.Normal),
                    chainDepth: TestChains.CamerasFrame
                )
            );
        renderer.Render(scene, 1f);
    }

    // Checks the scene's premise: of the planes of `cell`, the cell at the tap slot `readerSlot` from it sees the small
    // square and not the wall.
    private static void ShouldSeeTheSmallSquareButNotTheWall(
        VulkanRenderer renderer,
        (int X, int Y, int Z) cell,
        int readerSlot
    )
    {
        (Vector4[] areas, _, int[] facings, uint[] masks) = renderer.ReadVolumePlaneVisibility();
        int global = Global(cell);
        bool seesSmall = false,
            seesWall = false,
            holdsWall = false;
        string planes = "";
        for (int slot = 0; slot < PlanesPerCell; slot++)
        {
            int k = global * PlanesPerCell + slot;
            uint mask = masks[slot * VolumeSweepLayout.CellCount + global];
            bool sees = ((mask >> readerSlot) & 1) != 0;
            planes += $" [facing {facings[k]} area {areas[k].W / 4096:F4} mask {mask:x7}]";
            bool wall = facings[k] == 1 && areas[k].W > 0.5f * 4096;
            holdsWall |= wall;
            seesWall |= wall && sees;
            seesSmall |= facings[k] == 3 && sees;
        }
        VolumeTestReport.Write($"closed share: the planes of the cell:{planes}");
        seesSmall.Should().BeTrue($"nothing stands before the small square ({planes})");
        holdsWall.Should().BeTrue($"the wall crosses the cell ({planes})");
        seesWall.Should().BeFalse($"the chip hides the wall ({planes})");
    }

    // Whether the cell before `cell` along x sees the one large plane of `cell` that faces -y.
    private static bool SeesTheShelf(VulkanRenderer renderer, (int X, int Y, int Z) cell)
    {
        (Vector4[] areas, _, int[] facings, uint[] masks) = renderer.ReadVolumePlaneVisibility();
        int shelf = Enumerable
            .Range(0, PlanesPerCell)
            .Single(slot =>
                facings[Global(cell) * PlanesPerCell + slot] == 3
                && areas[Global(cell) * PlanesPerCell + slot].W > 0.2f * 4096
            );
        uint mask = masks[shelf * VolumeSweepLayout.CellCount + Global(cell)];
        return ((mask >> VolumeSweepLayout.TapSlot((-1, 0, 0))) & 1) != 0;
    }

    // The first word of the tap `slot` of `cell` in the words of ReadVolumeTaps.
    private static int TapIndex(int slot, (int X, int Y, int Z) cell) =>
        2 * (slot * VolumeSweepLayout.CellCount + Global(cell));

    private static int Global((int X, int Y, int Z) cell) => VolumeSweepLayout.CellIndex(0, cell);

    // The red emission of the sweep preparation of `cell` along the sweep direction `direction`, over the glow.
    private static float Emission(VulkanRenderer renderer, (int X, int Y, int Z) cell, int direction)
    {
        uint word = renderer.ReadVolumeSweepPrep()[4 * VolumeSweepLayout.FieldIndex(0, direction, Global(cell))];
        float light = (float)BitConverter.UInt16BitsToHalf((ushort)(word & 0xffff)) / Radiance;
        VolumeTestReport.Write($"closed share: light {light:F4} of the glow");
        return light;
    }
}
