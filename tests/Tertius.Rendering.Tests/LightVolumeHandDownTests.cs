using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE HAND-DOWN (#146): a level of the light volume keeps the part of its weight at a place that its corners see, and
/// hands the rest to the next coarser level. A share that no level sees stays dark: it never goes to the environment's
/// light. THE LINES' OCCLUDERS (#146): a line of handed-down weight starts at the stand-off of the finest grid that holds
/// the place, and each point of it meets the planes of the finest grid that holds that point, so that a coarser level
/// never gives that weight light through a wall that a finer grid's planes hold. A probe (volume_hand_down_probe.comp) reads the volume at a surface as
/// the per-pixel read does (applyLightVolume), at places of three scenes with the camera at the origin, where the
/// 0.25 m grid's low corner lies at −2 m on each axis.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeHandDownTests
{
    private const float Radiance = 8;

    // The receiver's face in the pocket scene: 4.32 cells of the 0.25 m grid ahead of the camera, inside a cell.
    private const float Face = -1.08f;

    // A plate 0.242 m by 0.22 m that hovers 0.16 m over the receiver, like a helmet over a seat (m). Since #196 the plane
    // nearest a field point moves it first. With the plate's −x edge at −0.1 m, the +y edge's face, 5 mm from the 0.25 m
    // grid's centers at y = 0.125 m, moved the field point at (−0.125, 0.125, −0.875) m out past that edge, and that
    // corner's lines from the pocket passed beside the plate: no pocket formed. With the −x edge at −0.122 m, 3 mm from
    // the centers at x = −0.125 m, the −x face is the nearer, so it moves that field point, and the pocket forms as it did
    // before. At −0.12 m the two faces tied at 5 mm with equal areas in the cell, and the planes' slot order chose. A +y
    // edge past 0.125 m closes the 0.5 m grid's lines too, because the plate's mask covers whole columns of 6.25 cm.
    private static readonly (Vector3 Min, Vector3 Max) SmallPlate = (
        new(-0.122f, -0.1f, Face + 0.1585f),
        new(0.12f, 0.12f, Face + 0.1685f)
    );

    /// <summary>
    /// A place of the probe in m, the volume's light on a white surface there, the share of the environment's light that
    /// the volume lets through there on a matte surface, the part of its weight that the 0.25 m grid's corners see, and
    /// the share of the environment's specular light that the volume lets through there on a glossy surface, and the
    /// environment's share in the 0.5 m grid's read of handed-down weight there.
    /// </summary>
    private readonly record struct Place(
        Vector3 Position,
        float Light,
        float Open,
        float FinestSeen,
        float GlossyOpen,
        float HandedSky
    );

    /// <summary>The scene of one test, its box mesh and its two materials.</summary>
    private sealed class Kit(
        RenderSnapshot scene,
        MeshId box,
        MeshId sheet,
        MeshId ball,
        MaterialId white,
        MaterialId glow
    )
    {
        public RenderSnapshot Scene => scene;

        /// <summary>Adds a white box from <paramref name="min"/> to <paramref name="max"/> (m).</summary>
        public void White(Vector3 min, Vector3 max) => Add(material: white, min: min, max: max);

        /// <summary>
        /// Adds a white box of <paramref name="size"/> (m) around <paramref name="center"/>, turned by <paramref name="rotation"/>.
        /// </summary>
        public void WhiteTurned(Vector3 center, Vector3 size, Quaternion rotation) =>
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: center,
                    scale: size,
                    chainDepth: TestChains.CamerasFrame,
                    rotation: rotation,
                    entity: (uint)scene.Instances.Count + 1
                )
            );

        /// <summary>
        /// Adds a white two-sided square sheet of <paramref name="size"/> (m) around <paramref name="center"/>, turned by
        /// <paramref name="rotation"/>. The sheet lies in its local xz plane, and its front faces its local +y.
        /// </summary>
        public void WhiteSheet(Vector3 center, Vector3 size, Quaternion rotation) =>
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: sheet,
                    material: white,
                    position: center,
                    scale: size,
                    chainDepth: TestChains.CamerasFrame,
                    rotation: rotation,
                    entity: (uint)scene.Instances.Count + 1
                )
            );

        /// <summary>Adds a white ball of <paramref name="radius"/> (m) around <paramref name="center"/>.</summary>
        public void WhiteBall(Vector3 center, float radius) =>
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: ball,
                    material: white,
                    position: center,
                    scale: new(2 * radius),
                    chainDepth: TestChains.CamerasFrame,
                    entity: (uint)scene.Instances.Count + 1
                )
            );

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

    /// <summary>
    /// Renders <paramref name="build"/>'s scene and returns the probe's places of the image's first half (the line under
    /// the receiver) or second half (the closed pocket's far wall).
    /// </summary>
    private static Place[] Probe(Action<Kit> build, bool firstHalf)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer(screenTrace: true);
        try
        {
            var probe = ScreenTraceProbe.On(renderer, "volume_hand_down_probe.comp");
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId sheet = renderer.CreateMesh(TwoSided(Primitives.Plane(0.5f)));
            MeshId ball = renderer.CreateMesh(Primitives.Sphere(0.5f, segments: 48, rings: 24));
            MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(Radiance, 0, 0))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            build(new Kit(scene: scene, box: box, sheet: sheet, ball: ball, white: white, glow: glow));
            renderer.Render(scene, 1f);
            renderer
                .ReadVolumeGrids()[0]
                .Should()
                .Be(new Vector4(x: -2, y: -2, z: -2, w: 0.25f), "the probe's places are given for this grid");
            float[] image = probe.Read();
            int pixels = image.Length / 4;
            int from = firstHalf ? 0 : pixels / 2;
            var places = new Place[pixels / 4];
            for (int i = 0; i < places.Length; i++)
            {
                int even = 4 * (from + 2 * i);
                places[i] = new(
                    Position: new(image[even], image[even + 1], image[even + 2]),
                    Light: image[even + 3],
                    Open: image[even + 4],
                    FinestSeen: image[even + 5],
                    GlossyOpen: image[even + 6],
                    HandedSky: image[even + 7]
                );
            }
            return places;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// <paramref name="mesh"/> with a reversed copy of each triangle on the same place, as the glTF reader makes a mesh
    /// whose material is double-sided.
    /// </summary>
    private static MeshData TwoSided(MeshData mesh)
    {
        Vertex[] vertices =
        [
            .. mesh.Vertices,
            .. mesh.Vertices.Select(v => v with { Normal = -v.Normal, Tangent = v.Tangent with { W = -v.Tangent.W } }),
        ];
        uint back = (uint)mesh.Vertices.Length;
        uint[] indices =
        [
            .. mesh.Indices,
            .. mesh.Indices.Chunk(3).SelectMany(t => new[] { t[0] + back, t[2] + back, t[1] + back }),
        ];
        return new(vertices, indices);
    }

    /// <summary>
    /// A white receiver whose face at z = <see cref="Face"/> faces +z, a red emitter slab 2.5 fine cells above it, and
    /// <paramref name="occluder"/>, a white box from its first corner to its second (m).
    /// </summary>
    private static Place[] UnderAnOccluder((Vector3 Min, Vector3 Max) occluder) =>
        Probe(
            kit =>
            {
                kit.White(new(-1, -0.75f, Face - 0.04f), new(1, 0.75f, Face));
                kit.White(occluder.Min, occluder.Max);
                kit.Glow(new(-1, -0.75f, Face + 0.625f), new(1, 0.75f, Face + 0.64f));
            },
            firstHalf: true
        );

    /// <summary>
    /// A pocket closed on all six sides, from x = −0.49 to −0.385 m, y = 0.51 to 0.615 m and z = −1.37 to −1.005 m, between
    /// thick white slabs whose outer faces lie outside the 1 m grid's cell that holds the pocket, so that every grid's cell
    /// there holds the pocket's six inner faces and no other. No grid has a cell center inside the pocket, so every line
    /// of every level from its far wall crosses a wall. Outside, a red emitter lights the slabs, and a green environment
    /// lights everything that it reaches.
    /// </summary>
    private static Place[] ClosedPocket() =>
        Probe(
            kit =>
            {
                kit.Scene.Ambient = new()
                {
                    SkyColor = new(0, 1, 0),
                    GroundColor = new(0, 1, 0),
                    Intensity = 1,
                };
                Vector3 lo = new(-1.2f, -0.2f, -2.2f),
                    hi = new(0.2f, 1.2f, -0.8f),
                    innerLo = new(-0.49f, 0.51f, -1.37f),
                    innerHi = new(-0.385f, 0.615f, -1.005f);
                kit.White(lo, hi with { X = innerLo.X });
                kit.White(lo with { X = innerHi.X }, hi);
                kit.White(lo, hi with { Y = innerLo.Y });
                kit.White(lo with { Y = innerHi.Y }, hi);
                kit.White(lo, hi with { Z = innerLo.Z });
                kit.White(lo with { Z = innerHi.Z }, hi);
                kit.Glow(new(-1.2f, 1.4f, -2.2f), new(0.2f, 1.45f, -0.8f));
            },
            firstHalf: false
        );

    private static double MeanLight(Place[] places, float x0, float x1) =>
        places.Where(p => p.Position.X >= x0 && p.Position.X <= x1).Average(p => (double)p.Light);

    [Fact]
    public void APocketThatNoCornerOfTheFinestLevelSeesReadsTheNextLevelsLightAroundASmallOccluder()
    {
        // A plate 0.24 m wide hovers 0.16 m over the receiver, like a helmet over a seat. Near x = y = 0.1 m every line of
        // the 0.25 m grid crosses it. The 0.5 m grid's corner at (0.25, 0.25) m lies farther out, so its line from the
        // fine stand-off passes beside the plate's edge, about 1.5 cm clear, to the emitter's light.
        Place[] places = UnderAnOccluder(SmallPlate);
        double open = MeanLight(places, -0.4f, -0.3f);
        Place[] pocket = [.. places.Where(p => p.FinestSeen == 0)];

        VolumeTestReport.Write(
            $"Hand-down, pocket beside a small plate: open light {open:G4}, {pocket.Length} places that the finest level "
                + $"does not see, from x = {pocket.FirstOrDefault().Position.X} to {pocket.LastOrDefault().Position.X} m, "
                + $"darkest {(pocket.Length > 0 ? pocket.Min(p => p.Light) : -1):G4}"
        );
        open.Should().BeGreaterThan(0.01, "the emitter lights the open receiver");
        pocket.Length.Should().BeGreaterThan(5, "the plate closes every line of the 0.25 m grid near x = 0.1 m");
        pocket
            .Min(p => (double)p.Light)
            .Should()
            .BeGreaterThan(0.25 * open, "the 0.5 m grid's line passes around the plate");
    }

    [Fact]
    public void ABallsCurvedPlanesBlockTheReadsLinesInPart()
    {
        // A ball 0.4 m across hovers 0.1 m over the receiver, over the probe's line. A flat plate there would block every
        // line of the 0.25 m grid near x = 0.06 m. In a cell of that grid, the ball's surface curves by tens of degrees, so
        // each of its planes stands centimeters off it, and the read blocks a line at such a plane in part, by its bin's
        // flatness (volume.glsl, THE CURVED PLANES): the ball's shadow in the read has no hard edge.
        Place[] places = Probe(
            kit =>
            {
                kit.White(new(-1, -0.75f, Face - 0.04f), new(1, 0.75f, Face));
                kit.WhiteBall(new(0.06f, 0.1f, Face + 0.3f), 0.2f);
                kit.Glow(new(-1, -0.75f, Face + 0.625f), new(1, 0.75f, Face + 0.64f));
            },
            firstHalf: true
        );
        Place[] under = [.. places.Where(p => p.Position.X is > -0.04f and < 0.15f)];
        Place darkest = under.MinBy(p => p.FinestSeen);

        VolumeTestReport.Write(
            $"Hand-down, under a ball: {under.Length} places, darkest at x = {darkest.Position.X:G4} sees "
                + $"{darkest.FinestSeen:G4} of the 0.25 m grid's weight, brightest {under.Max(p => p.FinestSeen):G4}"
        );
        under.Length.Should().BeGreaterThan(20);
        darkest.FinestSeen.Should().BeGreaterThan(0.05f, "the ball's curved planes block the read's lines in part");
    }

    [Fact]
    public void APocketThatNoCornerOfTheFinestLevelSeesTakesTheEnvironmentThatTheNextLevelSees()
    {
        // The plate of the pocket test over the receiver, under an open white sky and no emitter. The 0.25 m grid hands
        // the whole weight of the pocket to the 0.5 m grid, whose lines pass around the plate to cells that see the sky.
        Place[] places = Probe(
            kit =>
            {
                kit.Scene.Ambient = new()
                {
                    SkyColor = new(1),
                    GroundColor = new(1),
                    Intensity = 1,
                };
                kit.White(new(-1, -0.75f, Face - 0.04f), new(1, 0.75f, Face));
                kit.White(SmallPlate.Min, SmallPlate.Max);
            },
            firstHalf: true
        );
        double open = places.Where(p => p.Position.X <= -0.3f).Average(p => (double)p.Open);
        Place[] pocket = [.. places.Where(p => p.FinestSeen == 0)];

        VolumeTestReport.Write(
            $"Hand-down, pocket beside a small plate under the sky: open share {open:G4}, {pocket.Length} places that the "
                + $"finest level does not see, least open share there {(pocket.Length > 0 ? pocket.Min(p => p.Open) : -1):G4}"
        );
        open.Should().BeGreaterThan(0.2, "the sky lights the open receiver");
        pocket.Length.Should().BeGreaterThan(5, "the plate closes every line of the 0.25 m grid near x = 0.1 m");
        pocket
            .Min(p => (double)p.Open)
            .Should()
            .BeGreaterThan(0.25 * open, "the 0.5 m grid sees the sky around the plate for the weight handed to it");
    }

    [Fact]
    public void TheLightStaysUpAcrossThePocketsEdgeWhereTheFinestLevelSeesInPart()
    {
        // Where the plate closes only some lines of the 0.25 m grid, that grid keeps the part that it sees and hands the
        // rest down. A seen part that jumped to 1 at the first open corner would keep the whole weight with the light of
        // a few corners, and draw a dark ring around the pocket.
        Place[] places = UnderAnOccluder(SmallPlate);
        double open = MeanLight(places, -0.4f, -0.3f);
        Place[] edge = [.. places.Where(p => p.FinestSeen is > 0 and < 1)];
        double darkest = places.Min(p => (double)p.Light);

        VolumeTestReport.Write(
            $"Hand-down, the small plate's pocket edge: open light {open:G4}, {edge.Length} places that the finest level "
                + $"sees in part, darkest place on the line {darkest:G4}"
        );
        edge.Length.Should().BeGreaterThan(3, "the plate's edge closes some lines of the 0.25 m grid");
        darkest
            .Should()
            .BeGreaterThan(0.5 * open, "the part that the finest level does not see goes to the next level");
    }

    [Fact]
    public void WhereTheNextLevelSeesTheHandedDownWeightInPartTheLevelAfterItGivesTheRestItsSky()
    {
        // A plate 0.26 m wide over the receiver, under an open white sky. It closes every line of the 0.25 m grid near its
        // middle, and the 0.5 m grid's lines from there pass its edge only in part. The 0.5 m grid keeps the part that it
        // sees with its sky, and hands the rest on to the 1 m grid, whose lines pass the plate to the open sky. The read
        // is a sum of each level's kept weight times the sky of its seen corners, so no place's open share falls below
        // the 0.5 m grid's read of the weight handed to it either.
        const float width = 0.26f;
        Place[] places = Probe(
            kit =>
            {
                kit.Scene.Ambient = new()
                {
                    SkyColor = new(1),
                    GroundColor = new(1),
                    Intensity = 1,
                };
                kit.White(new(-1, -0.75f, Face - 0.04f), new(1, 0.75f, Face));
                kit.White(
                    new(0.01f - width / 2, 0.11f - width / 2, Face + 0.1585f),
                    new(0.01f + width / 2, 0.11f + width / 2, Face + 0.1685f)
                );
            },
            firstHalf: true
        );
        Place[] pocket = [.. places.Where(p => p.FinestSeen == 0)];
        Place[] inPart = [.. pocket.Where(p => p.HandedSky is > 0.05f and < 0.95f)];
        double shortfall = pocket.Max(p => (double)p.HandedSky - p.Open);

        VolumeTestReport.Write(
            $"Hand-down, pocket under a plate {width} m wide under the sky: {pocket.Length} places that the finest level "
                + $"does not see, {inPart.Length} where the 0.5 m grid sees the sky in part, largest shortfall of the open "
                + $"share under that grid's read {shortfall:G4}"
        );
        // The mask's cover makes the plate's edge soft over a few millimeters: 4 places on aleph's RX 9060 XT.
        inPart.Length.Should().BeGreaterThanOrEqualTo(2, "the 0.5 m grid's lines pass the plate's edge in part");
        inPart
            .Min(p => p.Open)
            .Should()
            .BeGreaterThan(0.95f, "the 1 m grid gives the open sky to the part that the 0.5 m grid does not see");
        shortfall.Should().BeLessThan(1e-4, "each level's kept weight adds its own sky");
    }

    [Fact]
    public void ACoarserLevelDoesNotSeeThroughALidThatTheFinestPlanesHold()
    {
        // A lid from x = -0.2 m covers the receiver between 0.075 and 0.11 m over it: above the 0.25 m grid's stand-off
        // (0.0635 m) and below the 0.5 m grid's own stand-off (0.126 m). Lines that started at the 0.5 m grid's own
        // stand-off would begin above the lid and read the emitter's light under it.
        Place[] places = UnderAnOccluder((new(-0.2f, -0.75f, Face + 0.075f), new(1, 0.75f, Face + 0.11f)));
        double open = MeanLight(places, -0.4f, -0.32f);
        Place[] covered = [.. places.Where(p => p.Position.X >= 0)];
        double brightest = covered.Max(p => (double)p.Light);

        VolumeTestReport.Write(
            $"Hand-down, under a wide lid: open light {open:G4}, brightest under the lid {brightest:G4}, finest level sees "
                + $"at most {covered.Max(p => p.FinestSeen):G4}"
        );
        covered.Max(p => p.FinestSeen).Should().Be(0f, "every line of the 0.25 m grid crosses the lid");
        brightest.Should().BeLessThan(0.02 * open, "the 0.25 m grid's planes hold the lid for every level's lines");
    }

    [Fact]
    public void APlaceThatNoLevelSeesStaysDarkAndTakesNoEnvironmentLight()
    {
        Place[] places = ClosedPocket();
        float light = places.Max(p => p.Light);
        float open = places.Max(p => p.Open);
        float glossyOpen = places.Max(p => p.GlossyOpen);

        VolumeTestReport.Write(
            $"Hand-down, closed pocket: largest light {light:G4}, largest open share {open:G4}, on a glossy surface {glossyOpen:G4}"
        );
        light.Should().BeLessThan(1e-4f, "no level sees out of the closed pocket");
        open.Should().BeLessThan(1e-4f, "a share that no level sees never goes to the environment (#100)");
        glossyOpen.Should().BeLessThan(1e-4f, "nor to the environment's specular light");
    }

    /// <summary>
    /// A plate 1 cm thick, 0.6 m long, that leans 60° over the receiver: its lower edge lies <paramref name="height"/> over
    /// the receiver at x = <see cref="WedgeEdge"/>, and its underside rises toward +x. Between the edge and the place where
    /// the underside lies one stand-off of the 0.25 m grid over the receiver, the gap is narrower than the stand-off.
    /// </summary>
    private static Place[] UnderALeaningPlate(float height) =>
        Probe(
            kit =>
            {
                Vector3 edge = new(WedgeEdge, 0.1f, Face + height);
                Vector3 along = new(MathF.Cos(WedgeLean), 0, MathF.Sin(WedgeLean));
                Vector3 up = new(-MathF.Sin(WedgeLean), 0, MathF.Cos(WedgeLean));
                kit.White(new(-1, -0.75f, Face - 0.04f), new(1, 0.75f, Face));
                kit.WhiteTurned(
                    center: edge + 0.3f * along + 0.005f * up,
                    size: new(0.6f, 1.5f, 0.01f),
                    rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitY, -WedgeLean)
                );
                kit.Glow(new(-1, -0.75f, Face + 0.625f), new(1, 0.75f, Face + 0.64f));
            },
            firstHalf: true
        );

    private const float WedgeEdge = -0.1f;

    private const float WedgeLean = MathF.PI / 3;

    // The 0.25 m grid's stand-off: a quarter cell and the capture's inset (m).
    private const float FineStandOff = 0.0635f;

    [Theory]
    [InlineData(0f)]
    [InlineData(0.01f)]
    public void APlaceInAGapNarrowerThanTheStandOffSeesTheCornersOnItsSideOfTheOccluder(float height)
    {
        Place[] places = UnderALeaningPlate(height);
        float narrowEnd = WedgeEdge + (FineStandOff - height) / MathF.Tan(WedgeLean);
        Place[] narrow = [.. places.Where(p => p.Position.X > WedgeEdge + 0.002f && p.Position.X < narrowEnd - 0.002f)];
        Place darkest = narrow.MinBy(p => p.FinestSeen);

        VolumeTestReport.Write(
            $"Gap start, under a plate leaning 60° from {height} m: {narrow.Length} places in the narrow gap, darkest at "
                + $"x = {darkest.Position.X:G4} sees {darkest.FinestSeen:G4} of the 0.25 m grid's weight, light {darkest.Light:G4}"
        );
        narrow.Length.Should().BeGreaterThan(4);
        // Near the plate's edge only the corner under the plate lies on the place's side, at a trilinear weight of about
        // 0.1, so the place sees about 0.1 / 0.25 of the grid's weight (THE READER, the regularization): 0.477 at 0.01 m.
        darkest
            .FinestSeen.Should()
            .BeGreaterThan(
                0f,
                "a line's start lies in the gap on the place's side of the plate, so the corners under the plate stay seen"
            );
    }

    [Theory]
    [InlineData(0.0015f)]
    [InlineData(0.002f)]
    public void APlaceJustBehindItsOwnTwoSidedSheetKeepsTheCornersInFrontOfIt(float depth)
    {
        // A sheet with no thickness and triangles on both sides, as the glTF reader makes a double-sided mesh, faces the
        // emitter. Its back side's plane lies on its front side's plane. The places lie `depth` (m) behind the sheet, as a
        // traced position lies 0.2 to 0.6 mm behind the cabin's two-sided roof panels, so the back side's plane stands
        // over them and faces them. A gap search that took it for a surface across a gap would start their lines under
        // it and black them.
        Place[] places = Probe(
            kit =>
            {
                kit.WhiteSheet(
                    center: new(0, 0, Face + depth),
                    size: new(2, 1, 1.5f),
                    rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2)
                );
                kit.Glow(new(-1, -0.75f, Face + 0.625f), new(1, 0.75f, Face + 0.64f));
            },
            firstHalf: true
        );
        Place darkest = places.MinBy(p => p.FinestSeen);
        int blind = places.Count(p => p.FinestSeen < 0.5f);

        VolumeTestReport.Write(
            $"Gap start, {depth} m behind a two-sided sheet: {places.Length} places, {blind} see less than half, darkest "
                + $"at x = {darkest.Position.X:G4} sees {darkest.FinestSeen:G4} of the 0.25 m grid's weight"
        );
        darkest.FinestSeen.Should().BeGreaterThan(0.5f, "nothing but the emitter stands in front of the sheet");
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.01f)]
    public void APlaceBesideTheFootOfALeaningPlateKeepsTheCornersOnItsOpenSide(float height)
    {
        // Left of the plate's lower edge, the air above the receiver is open up to the emitter. A gap search that took a
        // plane of the plate's thin end face for a surface over these places would start their lines low and black them.
        Place[] places = UnderALeaningPlate(height);
        Place[] open = [.. places.Where(p => p.Position.X < WedgeEdge - 0.002f)];
        Place darkest = open.MinBy(p => p.FinestSeen);
        Place[] blind = [.. open.Where(p => p.FinestSeen < 0.5f)];

        VolumeTestReport.Write(
            $"Gap start, beside a plate leaning 60° from {height} m: {open.Length} places on the open side, darkest at "
                + $"x = {darkest.Position.X:G4} sees {darkest.FinestSeen:G4} of the 0.25 m grid's weight, light {darkest.Light:G4}"
                + (
                    blind.Length == 0
                        ? ""
                        : $"; {blind.Length} see less than half, x from {blind.Min(p => p.Position.X):G4} to {blind.Max(p => p.Position.X):G4}"
                )
        );
        open.Length.Should().BeGreaterThan(4);
        darkest.FinestSeen.Should().BeGreaterThan(0.5f, "the plate stands on the other side of these places");
    }
}
