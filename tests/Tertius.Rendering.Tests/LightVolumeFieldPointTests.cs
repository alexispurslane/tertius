using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE FIELD POINT (#157): each cell's light lives at a field point in the cell's open space. A cell whose center lies on
/// one of its planes, within 1/8 cell, moves its field point off that plane to the side that the plane faces, and every
/// line that reads or carries a cell's light ends at its field point: the reader's lines, the taps and the face
/// visibility. The lattice of each grid is fixed in the camera's frame, so a floor at a round height can hold a whole row
/// of a coarse grid's centers, as the cockpit's floor holds the 1 m grid's: the lines to them ended on the floor, and
/// their taps from above started on it. A probe (volume_field_point_probe.comp) reads the volume with the camera at the
/// origin, where the 1 m grid's cell centers lie at half meters on each axis, and the field points read back whole.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeFieldPointTests
{
    private const float Radiance = 8;

    // The first cell of the 1 m grid, after the 16³ cells of each finer grid, and its cells per side.
    private const int OuterFirst = 2 * 16 * 16 * 16;
    private const int OuterSide = 18;

    /// <summary>
    /// A place on the wall beside the floor, in m: the part of the 1 m grid's weight that its own lines see there and
    /// the part that its handed-down lines see, and the share of the environment's diffuse light that the volume lets
    /// through there.
    /// </summary>
    private readonly record struct WallPlace(Vector3 Position, float OwnSeen, float HandedSeen, float Open);

    /// <summary>
    /// The place in front of the thin wall of one level, in m: the largest share of the level's own lines and of its
    /// handed-down lines to the corners behind the wall, and how many such corners the place reads.
    /// </summary>
    private readonly record struct GuardPlace(Vector3 Position, float OwnShare, float HandedShare, int Corners);

    /// <summary>What one render gives: the probe's image, each cell's field point and the planes.</summary>
    private readonly record struct Frame(float[] Image, Vector3[] FieldPoints, uint[] Planes);

    private sealed class Kit(RenderSnapshot scene, MeshId box, MaterialId white, MaterialId glow)
    {
        public RenderSnapshot Scene => scene;

        /// <summary>Adds a white box from <paramref name="min"/> to <paramref name="max"/> (m).</summary>
        public void White(Vector3 min, Vector3 max) => Add(material: white, min: min, max: max);

        /// <summary>Adds a box of the red emitter from <paramref name="min"/> to <paramref name="max"/> (m).</summary>
        public void Glow(Vector3 min, Vector3 max) => Add(material: glow, min: min, max: max);

        private void Add(MaterialId material, Vector3 min, Vector3 max) =>
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: material,
                    position: (min + max) / 2,
                    scale: max - min,
                    chainDepth: TestChains.CamerasFrame,
                    entity: (uint)scene.Instances.Count + 1
                )
            );
    }

    /// <summary>Renders <paramref name="build"/>'s scene, under an open white sky when <paramref name="sky"/> is set.</summary>
    private static Frame Render(Action<Kit> build, bool sky)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer(screenTrace: true);
        try
        {
            var probe = ScreenTraceProbe.On(renderer, "volume_field_point_probe.comp");
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(Radiance, 0, 0))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            if (sky)
                scene.Ambient = new()
                {
                    SkyColor = new(1),
                    GroundColor = new(1),
                    Intensity = 1,
                };
            build(new Kit(scene: scene, box: box, white: white, glow: glow));
            renderer.Render(scene, 1f);
            Vector4[] grids = renderer.ReadVolumeGrids();
            grids[0]
                .Should()
                .Be(new Vector4(x: -2, y: -2, z: -2, w: 0.25f), "the probe's places are given for this grid");
            grids[1]
                .Should()
                .Be(new Vector4(x: -4, y: -4, z: -4, w: 0.5f), "the probe's places are given for this grid");
            grids[2].Should().Be(new Vector4(x: -9, y: -9, z: -9, w: 1), "the probe's places are given for this grid");
            return new(probe.Read(), renderer.ReadVolumeFieldPoints(), renderer.ReadVolumePlanes());
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>The field point of the 1 m grid's cell whose center lies at <paramref name="center"/> (m), in m.</summary>
    private static Vector3 OuterFieldPoint(Frame frame, Vector3 center)
    {
        int x = (int)(center.X + 8.5f),
            y = (int)(center.Y + 8.5f),
            z = (int)(center.Z + 8.5f);
        return center + frame.FieldPoints[OuterFirst + x + OuterSide * (y + OuterSide * z)];
    }

    /// <summary>
    /// A wall whose face at z = −3.75 m faces +z, and a floor whose top lies 0.01 + 0.2 <paramref name="row"/> m over
    /// the 1 m grid's row of cell centers at y = −0.5 m. The probe's row <paramref name="row"/> of places lies 5 cm over
    /// the floor on the wall, 3.75 m from the camera, where only the 1 m grid reads.
    /// </summary>
    private static (WallPlace[] Places, Frame Frame) WallBesideAFloor(int row)
    {
        float top = -0.49f + 0.2f * row;
        Frame frame = Render(
            kit =>
            {
                kit.White(new(-8, top - 0.1f, -4), new(8, top, 8));
                kit.White(new(-8, top, -4), new(8, 1.5f, -3.75f));
            },
            sky: true
        );
        int places = frame.Image.Length / 4 / 4;
        int rowPlaces = places / 3;
        var result = new WallPlace[rowPlaces];
        for (int i = 0; i < rowPlaces; i++)
        {
            int even = 8 * (row * rowPlaces + i);
            result[i] = new(
                Position: new(frame.Image[even], frame.Image[even + 1], frame.Image[even + 2]),
                OwnSeen: frame.Image[even + 3],
                HandedSeen: frame.Image[even + 4],
                Open: frame.Image[even + 5]
            );
        }
        return (result, frame);
    }

    /// <summary>The center of the cell of <paramref name="level"/> behind its thin wall (m), as the probe's wallCenter.</summary>
    private static Vector3 WallCenter(int level) =>
        level switch
        {
            0 => new(0.125f, 0.125f, -0.875f),
            1 => new(0.25f, 0.25f, -0.75f),
            _ => new(0.5f, 0.5f, -1.5f),
        };

    /// <summary>
    /// A white wall 2 cm thick whose far face lies a quarter of <paramref name="level"/>'s cell width in front of the
    /// center c of one of its cells (WallCenter), across two cells around c.
    /// </summary>
    private static Frame ThinWall(int level)
    {
        float width = 0.25f * (1 << level);
        Vector3 c = WallCenter(level);
        float back = c.Z + 0.25f * width;
        return Render(
            kit =>
                kit.White(
                    new(c.X - 2 * width, c.Y - 2 * width, back),
                    new(c.X + 2 * width, c.Y + 2 * width, back + 0.02f)
                ),
            sky: true
        );
    }

    private static GuardPlace GuardOf(Frame frame, int level)
    {
        int at = frame.Image.Length / 2 + 8 * level;
        return new(
            Position: new(frame.Image[at], frame.Image[at + 1], frame.Image[at + 2]),
            OwnShare: frame.Image[at + 3],
            HandedShare: frame.Image[at + 4],
            Corners: (int)frame.Image[at + 5]
        );
    }

    /// <summary>
    /// A white slab 2 cm thick whose middle holds a row of <paramref name="level"/>'s centers, at y = 0.125 × 2^level
    /// m, and a red emitter slab 0.6 m and one cell from it on one side, past the lit side's next row of centers, both
    /// 16 m across. The probe's places 0.3 cell from the slab on either side give the volume's light there (red): the
    /// dark side's on a surface that faces the slab, and the lit side's on one that faces away from it.
    /// </summary>
    private static (float Dark, float Lit, Frame Frame) SlabThroughCenters(int level, bool emitterAbove)
    {
        float middle = 0.125f * (1 << level);
        Frame frame = Render(
            kit =>
            {
                kit.White(new(-8, middle - 0.01f, -8), new(8, middle + 0.01f, 8));
                float width = 0.25f * (1 << level);
                float glow = emitterAbove ? middle + 0.6f + width : middle - 0.62f - width;
                kit.Glow(new(-8, glow, -8), new(8, glow + 0.02f, 8));
            },
            sky: false
        );
        int below = frame.Image.Length / 2 + 8 * (3 + 2 * level),
            above = below + 8;
        // The dark side's light on a surface that faces the slab, and the lit side's on one that faces away from it.
        return emitterAbove
            ? (frame.Image[below + 3], frame.Image[above + 4], frame)
            : (frame.Image[above + 3], frame.Image[below + 4], frame);
    }

    [Fact]
    public void AWallBesideAFloorThatLiesOnARowOfCornerCentersSeesThoseCorners()
    {
        // The floor's top lies 1 cm over the 1 m grid's centers at y = −0.5 m, as the cockpit's floor lies on them. The
        // wall's places 5 cm over the floor read those corners with 94% of their weight. The corners' field points lie
        // an eighth of a cell over the floor, so the floor blocks no line to them.
        WallPlace[] places = WallBesideAFloor(row: 0).Places;

        VolumeTestReport.Write(
            "Field point, wall beside a floor on the 1 m grid's centers: least seen part of the own lines "
                + $"{places.Min(p => p.OwnSeen):G4}, of the handed-down lines {places.Min(p => p.HandedSeen):G4}, open "
                + $"share {places.Min(p => p.Open):G4} to {places.Max(p => p.Open):G4}"
        );
        places
            .Min(p => p.OwnSeen)
            .Should()
            .BeGreaterThan(0.99f, "the field points of the centers on the floor lie off it, and no line crosses it");
    }

    [Fact]
    public void TheHandedDownLinesToCornersOnAFloorPassTheFinerGridsFloorPlanes()
    {
        // The same lines of the 1 m grid, handed down: they meet the 0.5 m grid's planes of the floor, which the field
        // points lie over too.
        WallPlace[] places = WallBesideAFloor(row: 0).Places;

        places
            .Min(p => p.HandedSeen)
            .Should()
            .BeGreaterThan(0.99f, "the field points lie over the finer grid's floor planes as well");
    }

    [Fact]
    public void AWallBesideAFloorKeepsItsLightWhereverTheFloorLiesAgainstTheLattice()
    {
        // The floor 0.01, 0.21 and 0.41 m over the 1 m grid's row of centers, and the wall's places 5 cm over it. On the
        // first, the corners of that row carry the read. On the others, they lie under the floor and the row above them
        // carries it. A corner whose light was evaluated on the floor read dark, and so did the wall beside it.
        double[] open =
        [
            .. Enumerable.Range(0, 3).Select(row => WallBesideAFloor(row).Places.Average(p => (double)p.Open)),
        ];

        VolumeTestReport.Write(
            $"Field point, wall beside a floor at three heights against the lattice: open share {string.Join(", ", open.Select(o => o.ToString("G4")))}"
        );
        (open.Min() / open.Max())
            .Should()
            .BeGreaterThan(
                0.75,
                "a wall beside a floor gives the same light wherever the floor lies against the lattice"
            );
    }

    [Fact]
    public void AFloorThatLiesOnARowOfCentersMovesTheirFieldPointsAnEighthCellAboveIt()
    {
        Frame frame = WallBesideAFloor(row: 0).Frame;
        Vector3 center = new(0.5f, -0.5f, -2.5f);
        Vector3 point = OuterFieldPoint(frame, center);

        VolumeTestReport.Write($"Field point, a center 1 cm under a floor's top at y = -0.49 m: field point {point}");
        point.Y.Should().BeApproximately(-0.49f + 0.125f, 0.004f, "the field point moves to 1/8 cell over the floor");
        point.X.Should().BeApproximately(center.X, 0.002f, "the floor moves it along its normal only");
        point.Z.Should().BeApproximately(center.Z, 0.002f, "the floor moves it along its normal only");
    }

    [Fact]
    public void ACenterAQuarterCellFromAPlaneKeepsItsFieldPoint()
    {
        Vector3 center = WallCenter(2);
        Vector3 point = OuterFieldPoint(ThinWall(2), center);

        point.Should().Be(center, "only a center within 1/8 cell of a plane moves");
    }

    [Fact]
    public void APlateBesideACenterAtItsHeightLeavesTheFieldPoint()
    {
        // A plate 0.15 m wide at the height of the center (0.5, 0.5, -2.5) m, in the column of its cell at the cell's low
        // x. Its plane runs through the center, but its surface does not reach the center's column.
        Vector3 center = new(0.5f, 0.5f, -2.5f);
        Frame frame = Render(kit => kit.White(new(0, 0.495f, -3), new(0.15f, 0.505f, -2)), sky: true);

        OuterFieldPoint(frame, center)
            .Should()
            .Be(center, "a plane moves the field point only where its mask covers it");
    }

    [Fact]
    public void APlateThatTouchesOneOfTheFourColumnsAroundACenterMovesItsFieldPoint()
    {
        // A plate at the height of the center (0.5, 0.5, -2.5) m that covers the quarter of its cell at low x and low z,
        // to 5 cm short of the center on each axis. Of the four columns around the center, its touch mask holds one, so
        // its cover at the center is 1/4. The field point moves by the touch mask's cover of 1/4 (THE FIELD POINT, THE
        // TWO MASKS): a surface that reaches a corner of the center's columns stands that close to it. By the read's
        // edge of 15/32, it would stay on the plate's plane.
        Vector3 center = new(0.5f, 0.5f, -2.5f);
        Frame frame = Render(kit => kit.White(new(0, 0.495f, -3), new(0.45f, 0.505f, -2.55f)), sky: true);
        Vector3 point = OuterFieldPoint(frame, center);

        VolumeTestReport.Write($"Field point, a plate that touches one of the four columns around a center: {point}");
        MathF
            .Abs(point.Y - center.Y)
            .Should()
            .BeGreaterThan(0.1f, "the plate's face moves the field point 1/8 cell off it");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void AThinWallThroughACenterMovesItsFieldPointPastOneFaceOnly(int level)
    {
        // The slab's two faces lie 1 cm from the center, on either side. The nearer face, or the larger at a tie, moves the
        // field point past itself, and the other face then lies an eighth of a cell and the slab's thickness from it
        // and moves nothing.
        float width = 0.25f * (1 << level);
        float middle = 0.125f * (1 << level);
        Frame frame = SlabThroughCenters(level, emitterAbove: true).Frame;
        int side = level == 2 ? 18 : 16;
        int first = level * 16 * 16 * 16;
        float origin = level switch
        {
            0 => -2,
            1 => -4,
            _ => -9,
        };
        int y = (int)((middle - origin) / width);
        int x = (int)((0.1f - origin) / width);
        int z = (int)((-1f - origin) / width);
        float offset = frame.FieldPoints[first + x + side * (y + side * z)].Y * width;

        VolumeTestReport.Write($"Field point, a center inside a slab 2 cm thick at level {level}: moved {offset:G4} m");
        Math.Abs(offset)
            .Should()
            .BeApproximately(0.01f + 0.125f * width, 0.004f * width, "it moves 1/8 cell past one face only");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ACornerCenterAQuarterCellBehindAThinWallStaysBlockedFromTheOtherSide(int level)
    {
        // A wall 2 cm thick whose far face lies a quarter cell in front of a corner's center, twice the distance that
        // moves a field point: both of the wall's faces block the lines from its near side (#100, #68).
        GuardPlace guard = GuardOf(ThinWall(level), level);

        VolumeTestReport.Write(
            $"Field point, thin wall a quarter cell in front of a center of level {level}: {guard.Corners} corners behind "
                + $"it, largest share of the own lines {guard.OwnShare:G4}, of the handed-down lines {guard.HandedShare:G4}"
        );
        guard.Corners.Should().BeGreaterThan(0, "the place reads corners behind the wall");
        guard.OwnShare.Should().Be(0f, "the wall blocks the level's own lines to the centers behind it");
        guard.HandedShare.Should().Be(0f, "the wall blocks the level's handed-down lines to the centers behind it");
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(2, false)]
    public void ASlabThroughARowOfCentersLetsNoLightThrough(int level, bool emitterAbove)
    {
        // The slab's cells move their field points past its upper face, to the emitter's side or away from it. Either
        // way, every line from the other side to them crosses the slab, and so does every tap.
        (float dark, float lit, _) = SlabThroughCenters(level, emitterAbove);

        VolumeTestReport.Write(
            $"Field point, slab through the centers of level {level}, emitter {(emitterAbove ? "above" : "below")}: lit "
                + $"side {lit:G4}, dark side {dark:G4}"
        );
        lit.Should().BeGreaterThan(0.01f, "the emitter lights its side of the slab");
        dark.Should().BeLessThan(0.02f * lit, "no light passes the slab");
    }

    /// <summary>
    /// Renders a white floor whose top face lies at <paramref name="top"/> m, 1 m thick and 24 m across, without a sky,
    /// and gives the taps, the field and the grids.
    /// </summary>
    private static (uint[] Taps, Vector4[] Field, Vector4[] Grids) VolumeOverAFloor(float top)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MaterialId matte = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                    material: matte,
                    position: new(0, top - 0.5f, 0),
                    scale: new(24, 1, 24),
                    chainDepth: TestChains.CamerasFrame,
                    entity: 1
                )
            );
            renderer.Render(scene, 1f);
            return (renderer.ReadVolumeTaps(), renderer.ReadVolumeField(), renderer.ReadVolumeGrids());
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void AHandOverTapOfACellWhoseCenterLiesOnAFloorTakesTheCoarserLightAboveIt()
    {
        // The 0.25 m grid's centers at y = -0.375 m lie on the floor's top. The cells of the grid's -x face (x = 0, share
        // 0.5) take the rest of their light from the 0.5 m cell that holds their field point, whose center lies 0.125 m
        // up, by a hand-over tap (slot 13, volume_source_border.comp). Its line starts at the field point above the
        // floor, so it meets no plane.
        (uint[] taps, _, _) = VolumeOverAFloor(top: -0.375f);

        var passes = new List<uint>();
        for (int z = 4; z < 12; z++)
            passes.Add(taps[2 * (13 * 14024 + 16 * (6 + 16 * z))] & 0xffff);

        VolumeTestReport.Write($"Field point, hand-over taps of the cells on a floor: {string.Join(", ", passes)}");
        passes
            .Should()
            .OnlyContain(pass => pass == 0xffff, "the line from the field point above the floor passes whole");
    }

    [Fact]
    public void TheOuterGridsBottomLayerOnAFloorKeepsTheSkyAboveIt()
    {
        // The 1 m grid's bottom layer of centers, at y = -8.5 m, lies on the floor's top. Those cells take the light
        // beyond the grid (share 0.5) along a direction whose straight ray from the field point leaves the grid's box
        // without crossing a plane (volume_prep.comp, THE EDGE BY RAYS). Every ray up from above the floor leaves through
        // the open top face.
        (_, Vector4[] field, Vector4[] grids) = VolumeOverAFloor(top: -8.5f);
        Vector4 grid = grids[2];

        var fromAbove = new List<float>();
        for (int d = 0; d < VolumeSweepLayout.Directions; d++)
        {
            if (VolumeSweepLayout.DirectionStep(d).Y >= 0)
                continue;
            for (int z = 5; z < 13; z++)
            for (int x = 5; x < 13; x++)
                fromAbove.Add(field[VolumeSweepLayout.FieldIndex(2, d, VolumeSweepLayout.CellIndex(2, (x, 0, z)))].W);
        }

        VolumeTestReport.Write(
            $"Field point, outer grid's bottom layer on a floor, light from above: least transmission {fromAbove.Min():G4}"
        );
        VolumeSweepLayout.CellShare(2, grid, (9, 0, 9)).Should().BeLessThan(1, "the bottom layer fades out");
        fromAbove
            .Should()
            .OnlyContain(w => w > 0.95f, "every ray up from the field points leaves through the open sky");
    }

    /// <summary>
    /// The planes of a slab across y in a cell, each whole over the cell: its top face <paramref name="top"/> cells over
    /// the cell's center, facing +y, and its bottom face <paramref name="bottom"/> cells over it, facing −y.
    /// <paramref name="bottomFirst"/> puts the bottom face in the first slot, as when its area is the larger.
    /// </summary>
    private static VolumePlanes.Plane[] Slab(float top, float bottom, bool bottomFirst)
    {
        VolumePlanes.Plane up = new(Normal: Vector3.UnitY, Offset: top, Facing: 2, Mask: 0xffff);
        VolumePlanes.Plane down = new(Normal: -Vector3.UnitY, Offset: -bottom, Facing: 3, Mask: 0xffff);
        return bottomFirst ? [down, up] : [up, down];
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACenterOnASlabsTopFaceMovesItsFieldPointOverTheSlabWhicheverFaceIsTheLargerPlane(bool bottomFirst)
    {
        // The top face's plane lies 0.004 cell over the center, as a floor's plane lies 1 mm in front of it at the 0.25 m
        // grid, and the bottom face 0.1 cell under it. The center lies on the top face, so the slab's top is the nearer
        // surface. Before #196, the larger plane moved the point first: where the bottom face was the larger, it moved
        // the point through the slab to 0.225 cell under the center.
        Vector3 point = VolumePlanes.FieldPointOffset(Slab(top: 0.004f, bottom: -0.1f, bottomFirst: bottomFirst));

        point
            .Y.Should()
            .BeApproximately(
                0.004f + VolumePlanes.FieldPointClearance,
                1e-5f,
                "the point moves 1/8 cell over the top face"
            );
        point.X.Should().Be(0, "the faces move it along their normals only");
        point.Z.Should().Be(0, "the faces move it along their normals only");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACenterJustInsideASlabsBottomFaceMovesItsFieldPointUnderTheSlabWhicheverFaceIsTheLargerPlane(
        bool bottomFirst
    )
    {
        // The center lies 0.01 cell over the bottom face and 0.1 cell under the top face: the bottom face is the nearer
        // surface.
        Vector3 point = VolumePlanes.FieldPointOffset(Slab(top: 0.1f, bottom: -0.01f, bottomFirst: bottomFirst));

        point
            .Y.Should()
            .BeApproximately(
                -0.01f - VolumePlanes.FieldPointClearance,
                1e-5f,
                "the point moves 1/8 cell under the bottom face"
            );
    }

    [Theory]
    [InlineData(-0.07f, 0.03f, false)]
    [InlineData(-0.07f, 0.03f, true)]
    [InlineData(-0.24f, -0.12f, false)]
    [InlineData(-0.24f, -0.12f, true)]
    public void ACenterNearAGapNarrowerThanTwoClearancesMovesItsFieldPointToTheMiddleOfTheGap(
        float floor,
        float ceiling,
        bool ceilingFirst
    )
    {
        // A floor's top face `floor` cells over the center, facing +y, and a ceiling's bottom face `ceiling` cells over it,
        // facing −y: a gap 0.1 or 0.12 cell high, narrower than two clearances (1/4 cell). The point cannot stand 1/8 cell
        // in front of both faces, so it stands in the middle. In the second case the center lies behind the ceiling's
        // face, as under #196's hanging plate. Before, the second face moved the point back behind the first.
        VolumePlanes.Plane up = new(Normal: Vector3.UnitY, Offset: floor, Facing: 2, Mask: 0xffff);
        VolumePlanes.Plane down = new(Normal: -Vector3.UnitY, Offset: -ceiling, Facing: 3, Mask: 0xffff);

        Vector3 point = VolumePlanes.FieldPointOffset(ceilingFirst ? [down, up] : [up, down]);

        point.Y.Should().BeApproximately((floor + ceiling) / 2, 1e-5f, "the point stands in the middle of the gap");
    }

    [Fact]
    public void AFieldPointUnderAHangingPlateANarrowGapOverAFloorStandsInTheMiddleOfTheGap()
    {
        // LightVolumePlaneSlabTests' hanging plate: a plate 1 cm thick across x at x = 0.07 m, from 3 cm to 60 cm over a
        // floor whose top lies at z = -0.935 m. In the 0.25 m cell centered at (0.125, 0.125, -0.875) m, the floor's top
        // plane lies 0.236 cell under the center and the plate's bottom plane 0.125 cell under it, and the plate's bottom
        // face covers the center at the edge of its mask. The plate's bottom face, the nearer, moves the point under the
        // floor's top, and the floor's top moves it back up: before, to 0.005 cell behind the plate's bottom face. The
        // point stands in the middle of the gap, 0.18 cell under the center.
        Vector3 center = new(0.125f, 0.125f, -0.875f);
        const float floor = -0.935f;
        Frame frame = Render(
            kit =>
            {
                kit.White(new(-1, -0.75f, floor - 0.04f), new(1, 0.75f, floor));
                kit.White(new(0.065f, -0.3f, floor + 0.03f), new(0.075f, 0.55f, floor + 0.6f));
            },
            sky: false
        );
        int cell = GlobalCellOf(0, center);
        Vector3 point = center + frame.FieldPoints[cell] * 0.25f;

        VolumeTestReport.Write($"Field point, under the hanging plate: {point}");
        point.Z.Should().BeApproximately(-0.92f, 0.0025f, "the field point stands in the middle of the gap");
        Enumerable
            .Range(0, frame.FieldPoints.Length)
            .Where(c =>
                Vector3.Distance(frame.FieldPoints[c], VolumePlanes.FieldPointOffset(frame.Planes, c)) > 2f / 1024
            )
            .Should()
            .BeEmpty("the C# copy of the rule places every field point where the GPU does");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void AFloorWhoseTopFaceHoldsACenterMovesItsFieldPointOverTheFloorWhenItsBottomFaceIsTheLargerPlane(int level)
    {
        // A floor 0.1 cell thick whose top face lies on a row of the level's centers, and a block in the low corner of one
        // of those cells that covers 0.3 by 0.3 cell of the floor's top. The block makes the floor's bottom face the
        // cell's largest plane, as the lamp and the leg did in #196's lamp cell (13, 9, 7) of the 1 m grid. The cell's
        // field point moves 1/8 cell over the floor's top, where the floor reads it. Before #196, the bottom face moved
        // it under the floor.
        float width = 0.25f * (1 << level);
        Vector3 center = WallCenter(level) with { Z = WallCenter(level).Y };
        Vector3 low = center - new Vector3(width / 2);
        Frame frame = Render(
            kit =>
            {
                kit.White(new(-8, center.Y - 0.1f * width, -8), new(8, center.Y, 8));
                kit.White(
                    new(low.X, center.Y, low.Z),
                    new(low.X + 0.3f * width, center.Y + 0.3f * width, low.Z + 0.3f * width)
                );
            },
            sky: false
        );
        int cell = GlobalCellOf(level, center);
        Vector3 point = center + frame.FieldPoints[cell] * width;
        VolumePlanes.Plane first = VolumePlanes.PlanesOf(frame.Planes, cell)[0];

        VolumeTestReport.Write(
            $"Field point, a floor's top face on a center of level {level} under a block: first plane {first.Normal}, field point {point}"
        );
        first.Normal.Y.Should().BeLessThan(-0.99f, "the block makes the floor's bottom face the largest plane");
        point
            .Y.Should()
            .BeApproximately(center.Y + 0.125f * width, 0.01f * width, "the field point moves 1/8 cell over the floor");
        Enumerable
            .Range(0, frame.FieldPoints.Length)
            .Where(c =>
                Vector3.Distance(frame.FieldPoints[c], VolumePlanes.FieldPointOffset(frame.Planes, c)) > 2f / 1024
            )
            .Should()
            .BeEmpty("the C# copy of the rule places every field point where the GPU does");
    }

    /// <summary>The global cell of <paramref name="level"/> that holds <paramref name="place"/> (m), with the camera at the origin.</summary>
    private static int GlobalCellOf(int level, Vector3 place)
    {
        float width = 0.25f * (1 << level);
        float origin = level switch
        {
            0 => -2,
            1 => -4,
            _ => -9,
        };
        int Of(float x) => (int)MathF.Floor((x - origin) / width);
        return VolumePlanes.CellOf(level, (Of(place.X), Of(place.Y), Of(place.Z)));
    }
}
