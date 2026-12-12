using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The static depth of a tile (#254): each layer keeps a second depth of only its still casters, the casters that stayed
/// unchanged through the last <see cref="ShadowTiles.JoinFrames"/> frames that drew the tile. A stale tile starts from
/// that depth and draws only its moving casters over it. The static depth is drawn again when the set of still casters changes, when one of them changes, or when the
/// tile's lens changes. The draws name both runs: <see cref="TileDraw.Static"/> when the static depth is drawn again, and
/// <see cref="TileDraw.Moving"/>. The casters of these tests lie on the spot light's axis, inside its cone, in the order
/// room, door, walker.
/// </summary>
public sealed partial class ShadowTilesTests
{
    private static readonly PreparedInstance Room = Caster(entity: 7, position: new(10, 0, 0));
    private static readonly PreparedInstance Door = Caster(entity: 8, position: new(11, 0, 0));

    /// <summary>The walker after <paramref name="steps"/> steps of 0.5 m along +Y, far more than a quarter of a texel.</summary>
    private static PreparedInstance Walker(int steps) => Caster(entity: 9, position: new(12, 0.5f * steps, 0));

    /// <summary>The door turned by 0.3 rad about +Y, as it opens.</summary>
    private static PreparedInstance OpenDoor =>
        Door with
        {
            Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.3f),
        };

    private static int Drawn(TileDraw draw) => (draw.Static?.Count ?? 0) + draw.Moving.Count;

    private static int[] RunOf(ShadowTiles tiles, CasterRun run) =>
        [.. Enumerable.Range(run.First, run.Count).Select(index => tiles.CasterIndices[index])];

    private static int[]? StaticOf(ShadowTiles tiles, TileDraw draw) =>
        draw.Static is { } run ? RunOf(tiles, run) : null;

    /// <summary>
    /// A tile of the test spot light after two frames: the first draws room, door and walker into the static depth, and
    /// the second, in which the walker took a step, leaves the walker out of it.
    /// </summary>
    private static ShadowTiles SplitTile()
    {
        var tiles = new ShadowTiles(layers: 2, tileSize: TileSize);
        Frame(tiles, [Spot(entity: 1)], [Room, Door, Walker(0)]);
        Frame(tiles, [Spot(entity: 1)], [Room, Door, Walker(1)]);
        return tiles;
    }

    [Fact]
    public void ANewTileDrawsEveryCasterIntoItsStaticDepth()
    {
        var tiles = new ShadowTiles(layers: 1, tileSize: TileSize);

        TileDraw draw = Frame(tiles, [Spot(entity: 1)], [Room, Door, Walker(0)]).Draws.Single();

        StaticOf(tiles, draw).Should().Equal(0, 1, 2);
        RunOf(tiles, draw.Moving).Should().BeEmpty();
    }

    [Fact]
    public void ACasterThatStartsToMoveLeavesTheStaticDepth()
    {
        var tiles = new ShadowTiles(layers: 1, tileSize: TileSize);
        Frame(tiles, [Spot(entity: 1)], [Room, Door, Walker(0)]);

        TileDraw draw = Frame(tiles, [Spot(entity: 1)], [Room, Door, Walker(1)]).Draws.Single();

        StaticOf(tiles, draw).Should().Equal([0, 1], "the room and the door stayed");
        RunOf(tiles, draw.Moving).Should().Equal([2], "the walker moved");
    }

    [Fact]
    public void WhileOnlyMovingCastersMoveTheStaticDepthIsKept()
    {
        ShadowTiles tiles = SplitTile();

        TileDraw draw = Frame(tiles, [Spot(entity: 1)], [Room, Door, Walker(2)]).Draws.Single();

        draw.Static.Should().BeNull("the room and the door are still the static depth's casters");
        RunOf(tiles, draw.Moving).Should().Equal(2);
    }

    [Fact]
    public void ADoorThatOpensLeavesTheStaticDepth()
    {
        ShadowTiles tiles = SplitTile();

        TileDraw draw = Frame(tiles, [Spot(entity: 1)], [Room, OpenDoor, Walker(2)]).Draws.Single();

        StaticOf(tiles, draw).Should().Equal(0);
        RunOf(tiles, draw.Moving).Should().Equal(1, 2);
    }

    [Fact]
    public void ADoorThatStopsJoinsTheStaticDepthOnceItStaysThroughJoinFramesDrawnFrames()
    {
        ShadowTiles tiles = SplitTile();
        Frame(tiles, [Spot(entity: 1)], [Room, OpenDoor, Walker(2)]);

        List<int[]?> statics =
        [
            .. Enumerable
                .Range(1, ShadowTiles.JoinFrames)
                .Select(step =>
                    StaticOf(tiles, Frame(tiles, [Spot(entity: 1)], [Room, OpenDoor, Walker(2 + step)]).Draws.Single())
                ),
        ];

        statics.SkipLast(1).Should().AllSatisfy(still => still.Should().BeNull("the door has not stayed long enough"));
        statics[^1].Should().Equal(0, 1);
    }

    [Fact]
    public void ACasterThatMovesEveryOtherFrameNeverDrawsTheStaticDepthAgain()
    {
        // A runner takes a step in every frame, so the tile is drawn in every frame, and the walker takes a step in every
        // other frame, as a caster that follows a slower clock than the frames.
        var tiles = new ShadowTiles(layers: 1, tileSize: TileSize);
        static PreparedInstance Runner(int steps) => Caster(entity: 11, position: new(12.5f, 0, 0.5f * steps));
        Frame(tiles, [Spot(entity: 1)], [Room, Door, Walker(0), Runner(0)]);
        Frame(tiles, [Spot(entity: 1)], [Room, Door, Walker(1), Runner(1)]);

        List<TileDraw> draws =
        [
            .. Enumerable
                .Range(0, 4 * ShadowTiles.JoinFrames)
                .Select(frame =>
                    Frame(tiles, [Spot(entity: 1)], [Room, Door, Walker(2 + frame / 2), Runner(2 + frame)]).Draws
                )
                .SelectMany(frameDraws => frameDraws),
        ];

        draws.Should().AllSatisfy(draw => draw.Static.Should().BeNull());
    }

    /// <summary>The room moved by <paramref name="quarters"/> quarters of a texel along +Y.</summary>
    private static PreparedInstance RoomMovedBy(float quarters) =>
        Room with
        {
            Position = Room.Position + new Vector3(0, quarters * QuarterTexelAtTheCaster, 0),
        };

    [Fact]
    public void ACasterThatCreepsByLessThanAQuarterTexelAFrameLeavesTheStaticDepthOnceAndStaysOut()
    {
        // The walker steps back and forth, so the tile is drawn in every frame. Each frame the room creeps 0.6 of a
        // quarter texel: unchanged against the frame before, but a quarter texel away from where the static depth drew
        // it after two frames, and never still for JoinFrames frames in a row.
        ShadowTiles tiles = SplitTile();

        List<TileDraw> draws =
        [
            .. Enumerable
                .Range(1, 4 * ShadowTiles.JoinFrames)
                .Select(frame =>
                    Frame(tiles, [Spot(entity: 1)], [RoomMovedBy(0.6f * frame), Door, Walker((frame + 1) % 2)])
                        .Draws.Single()
                ),
        ];

        draws.Where(draw => draw.Static is not null).Should().ContainSingle("the room leaves the static depth once");
        RunOf(tiles, draws[^1].Moving).Should().Equal([0, 2], "the room still creeps");
    }

    [Fact]
    public void ACasterThatShakesByLessThanAQuarterTexelKeepsTheStaticDepth()
    {
        ShadowTiles tiles = SplitTile();

        List<TileDraw> draws =
        [
            .. Enumerable
                .Range(1, 4 * ShadowTiles.JoinFrames)
                .Select(frame =>
                    Frame(tiles, [Spot(entity: 1)], [RoomMovedBy(0.6f * (frame % 2)), Door, Walker((frame + 1) % 2)])
                        .Draws.Single()
                ),
        ];

        draws
            .Should()
            .AllSatisfy(draw => draw.Static.Should().BeNull("the room stays within a quarter texel of its place"));
    }

    [Fact]
    public void ACachedTileMeasuresAStillCasterFromWhereItsStaticDepthHoldsIt()
    {
        // The room creeps 0.9 of a quarter texel in a frame that keeps the static depth, so the layer still holds the
        // room where the static depth drew it. Then the walker stops, and the room creeps 0.9 more: 1.8 from there.
        ShadowTiles tiles = SplitTile();
        Frame(tiles, [Spot(entity: 1)], [RoomMovedBy(0.9f), Door, Walker(0)]).Draws.Single().Static.Should().BeNull();

        List<TileDraw> draws = Frame(tiles, [Spot(entity: 1)], [RoomMovedBy(1.8f), Door, Walker(0)]).Draws;

        draws.Should().ContainSingle("the layer holds the room 1.8 quarters of a texel from where it is");
    }

    [Fact]
    public void ACachedTileMeasuresTheAimFromTheLensOfItsStaticDepth()
    {
        // The light turns 0.9 of a quarter of a rim texel's angle in a frame that keeps the static depth, then the
        // walker stops and the light turns 0.9 more: 1.8 from the lens that drew the static depth.
        ShadowTiles tiles = SplitTile();
        float tangent = ShadowTiles.TexelPerMeter(Spot(entity: 1), new ConeAim(), TileSize) * TileSize / 2;
        float quarter = 0.5f * tangent / TileSize / (1 + tangent * tangent);
        PreparedLight Turned(float quarters) =>
            Spot(
                entity: 1,
                axis: Vector3.Transform(
                    Vector3.UnitX,
                    Quaternion.CreateFromAxisAngle(Vector3.UnitY, quarters * quarter)
                )
            );
        Frame(tiles, [Turned(0.9f)], [Room, Door, Walker(0)]).Draws.Single().Static.Should().BeNull();

        List<TileDraw> draws = Frame(tiles, [Turned(1.8f)], [Room, Door, Walker(0)]).Draws;

        draws.Should().ContainSingle("the static depth was drawn 1.8 quarters of a rim texel's angle away");
    }

    [Fact]
    public void AStillCasterThatIsRemovedDrawsTheStaticDepthAgainWithoutIt()
    {
        ShadowTiles tiles = SplitTile();

        TileDraw draw = Frame(tiles, [Spot(entity: 1)], [Room, Walker(2)]).Draws.Single();

        StaticOf(tiles, draw).Should().Equal(0);
        RunOf(tiles, draw.Moving).Should().Equal(1);
    }

    [Fact]
    public void ANewCasterDrawsAsMovingOverTheKeptStaticDepth()
    {
        ShadowTiles tiles = SplitTile();
        PreparedInstance crate = Caster(entity: 10, position: new(13, 0, 0));

        TileDraw draw = Frame(tiles, [Spot(entity: 1)], [Room, Door, Walker(2), crate]).Draws.Single();

        draw.Static.Should().BeNull();
        RunOf(tiles, draw.Moving).Should().Equal(2, 3);
    }

    [Fact]
    public void ANewCasterThatStaysJoinsTheStaticDepthOnceItStaysThroughJoinFramesDrawnFrames()
    {
        ShadowTiles tiles = SplitTile();
        PreparedInstance crate = Caster(entity: 10, position: new(13, 0, 0));
        Frame(tiles, [Spot(entity: 1)], [Room, Door, Walker(2), crate]);
        for (int step = 1; step < ShadowTiles.JoinFrames; step++)
            Frame(tiles, [Spot(entity: 1)], [Room, Door, Walker(2 + step), crate]);

        TileDraw draw = Frame(tiles, [Spot(entity: 1)], [Room, Door, Walker(2 + ShadowTiles.JoinFrames), crate])
            .Draws.Single();

        StaticOf(tiles, draw).Should().Equal(0, 1, 3);
        RunOf(tiles, draw.Moving).Should().Equal(2);
    }

    [Fact]
    public void ALightThatMovesTakesTheCastersThatMovedRelativeToItOutOfTheStaticDepth()
    {
        ShadowTiles tiles = SplitTile();

        // The light and the walker go up together, so only the walker stays where it was relative to the light, and it
        // has not stayed long enough to join.
        TileDraw draw = Frame(tiles, [Spot(entity: 1, position: new(0, 0.5f, 0))], [Room, Door, Walker(2)])
            .Draws.Single();

        StaticOf(tiles, draw).Should().BeEmpty();
        RunOf(tiles, draw.Moving).Should().Equal(0, 1, 2);
    }

    [Fact]
    public void AConeThatWidensDrawsTheStaticDepthAgain()
    {
        ShadowTiles tiles = SplitTile();

        TileDraw draw = Frame(tiles, [Spot(entity: 1, outerAngle: Narrow + 1e-3f)], [Room, Door, Walker(1)])
            .Draws.Single();

        StaticOf(tiles, draw).Should().Equal(0, 1, 2);
    }

    [Fact]
    public void AConeThatWidensOverOnlyStillCastersDrawsTheStaticDepthAgain()
    {
        // The same casters are still before and after, so only the lens tells the old static depth from the new one.
        var tiles = new ShadowTiles(layers: 1, tileSize: TileSize);
        Frame(tiles, [Spot(entity: 1)], [Room, Door]);

        TileDraw draw = Frame(tiles, [Spot(entity: 1, outerAngle: Narrow + 1e-3f)], [Room, Door]).Draws.Single();

        StaticOf(tiles, draw).Should().Equal(0, 1);
    }

    [Fact]
    public void ALayerThatPassesToAnotherLightDrawsItsStaticDepthAgain()
    {
        ShadowTiles tiles = SplitTile();

        TileDraw draw = Frame(tiles, [Spot(entity: 2)], [Room, Door, Walker(2)]).Draws.Single();

        StaticOf(tiles, draw).Should().Equal(0, 1, 2);
    }

    [Fact]
    public void ALightThatComesBackOnAnotherLayerDrawsItsStaticDepthThere()
    {
        ShadowTiles tiles = SplitTile();
        // The second light takes the first light's layer while the first one is away.
        Frame(tiles, [Spot(entity: 2)], [Room, Door, Walker(1)]);

        (List<TileView> views, List<TileDraw> draws) = Frame(
            tiles,
            [Spot(entity: 2), Spot(entity: 1)],
            [Room, Door, Walker(1)]
        );

        TileDraw draw = draws.Single(draw => views[draw.View].Light == 1);
        views[draw.View].Layer.Should().Be(1);
        StaticOf(tiles, draw).Should().Equal(0, 1, 2);
    }

    [Fact]
    public void AHandOffThatKeepsTheCastersPlacesFromTheLightKeepsTheStaticDepth()
    {
        ShadowTiles tiles = SplitTile();
        Vector3 shift = new(-3.5f, 1.25f, 12f);
        PreparedInstance Shifted(PreparedInstance caster) => caster with { Position = caster.Position + shift };

        TileDraw draw = Frame(
            tiles,
            [Spot(entity: 1, position: shift)],
            [Shifted(Room), Shifted(Door), Shifted(Walker(2))]
        )
            .Draws.Single();

        draw.Static.Should().BeNull("nothing but the walker moved relative to the light");
        RunOf(tiles, draw.Moving).Should().Equal(2);
    }

    [Fact]
    public void AHandOffIntoTurnedAxesDrawsTheStaticDepthAgain()
    {
        ShadowTiles tiles = SplitTile();
        var quarter = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);
        PreparedInstance Turned(PreparedInstance caster) =>
            caster with
            {
                Position = Vector3.Transform(caster.Position, quarter),
                Rotation = quarter * caster.Rotation,
            };

        TileDraw draw = Frame(
            tiles,
            [Spot(entity: 1, axis: Vector3.Transform(Vector3.UnitX, quarter))],
            [Turned(Room), Turned(Door), Turned(Walker(1))]
        )
            .Draws.Single();

        StaticOf(tiles, draw).Should().Equal(0, 1, 2);
    }

    [Fact]
    public void AFrameThatWasNeverSubmittedLeavesTheStaticDepthItWouldHaveDrawnUndrawn()
    {
        var tiles = new ShadowTiles(layers: 1, tileSize: TileSize);
        Frame(tiles, [Spot(entity: 1)], [Room, Door, Walker(0)]);
        // This frame would draw the static depth without the walker, then throws before its submission.
        tiles.Update(
            lights: [Spot(entity: 1)],
            camera: Eye,
            placed: [Room, Door, Walker(1)],
            deformed: FrameMeshes.Static.Deformed,
            views: [],
            draws: []
        );

        TileDraw draw = Frame(tiles, [Spot(entity: 1)], [Room, Door, Walker(2)]).Draws.Single();

        StaticOf(tiles, draw).Should().Equal(0, 1);
        RunOf(tiles, draw.Moving).Should().Equal(2);
    }

    /// <summary>
    /// A model of the layers' contents: whatever the frames do, each layer holds what a tile drawn from nothing in that
    /// frame would hold. The model keeps, per layer, the casters that the static depth and the full depth hold, each with
    /// the lens that drew it and its place relative to the light, and applies each submitted frame's draws. The oracle
    /// draws each lit light alone from nothing in a new <see cref="ShadowTiles"/>, so that the holders' margin of the
    /// ranking does not change which layers it fills, and matches views by light and aim. Lights come and go, and 7 layers
    /// serve up to 13 tiles, so layers pass between lights. The casters either stay bit for bit or move far more than a
    /// quarter of a texel, so the places compare exactly.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void EverySequenceOfFramesLeavesEachLayerHoldingWhatADrawFromNothingHolds(int seed)
    {
        const int layers = 7;
        var random = new Random(seed);
        var tiles = new ShadowTiles(layers: layers, tileSize: TileSize);
        var world = new RandomWorld(random);
        var model = new LayerModel(layers);
        for (int frame = 0; frame < 200; frame++)
        {
            (PreparedLight[] lights, PreparedInstance[] casters) = world.Step();
            var views = new List<TileView>();
            var draws = new List<TileDraw>();
            tiles.Update(
                lights: lights,
                camera: Eye,
                placed: casters,
                deformed: FrameMeshes.Static.Deformed,
                views: views,
                draws: draws
            );
            // Some frames throw before their submission.
            if (random.NextDouble() < 0.05)
                continue;
            tiles.Drew();
            tiles.AssertInvariants();
            model.Apply(tiles: tiles, views: views, draws: draws, lights: lights, casters: casters);

            foreach (TileView view in views)
                model
                    .Full[view.Layer]
                    .Should()
                    .BeEquivalentTo(
                        DrawnFromNothing(layers: layers, light: lights[view.Light], aim: view.Aim, casters: casters),
                        "frame {0}, layer {1} of seed {2}",
                        frame,
                        view.Layer,
                        seed
                    );
        }
    }

    /// <summary>
    /// The casters, each with its lens and its place relative to the light, that a new <see cref="ShadowTiles"/> with
    /// only <paramref name="light"/> draws into its view along <paramref name="aim"/>.
    /// </summary>
    private static HashSet<LensCaster> DrawnFromNothing(
        int layers,
        PreparedLight light,
        TileAim aim,
        PreparedInstance[] casters
    )
    {
        var fresh = new ShadowTiles(layers: layers, tileSize: TileSize);
        var views = new List<TileView>();
        var draws = new List<TileDraw>();
        fresh.Update(
            lights: [light],
            camera: Eye,
            placed: casters,
            deformed: FrameMeshes.Static.Deformed,
            views: views,
            draws: draws
        );
        // A new tile is drawn in every view.
        draws.Should().HaveCount(views.Count);
        TileDraw draw = draws.Single(draw => views[draw.View].Aim == aim);
        return
        [
            .. ContentOf(tiles: fresh, casters: casters, run: draw.Static ?? default, light: light, aim: aim),
            .. ContentOf(tiles: fresh, casters: casters, run: draw.Moving, light: light, aim: aim),
        ];
    }

    /// <summary>
    /// A caster as a layer holds it: the light, its spread and the aim of the tile that drew it, the caster's entity, and
    /// its place relative to the light.
    /// </summary>
    private readonly record struct LensCaster(
        Entity Light,
        LightSpread Spread,
        TileAim Aim,
        Entity Caster,
        Vector3 Place
    );

    /// <summary>The casters of <paramref name="run"/>, drawn by <paramref name="light"/> along <paramref name="aim"/>.</summary>
    private static IEnumerable<LensCaster> ContentOf(
        ShadowTiles tiles,
        PreparedInstance[] casters,
        CasterRun run,
        PreparedLight light,
        TileAim aim
    ) =>
        RunOf(tiles, run)
            .Select(index => new LensCaster(
                Light: light.Entity,
                Spread: light.Spread,
                Aim: aim,
                Caster: casters[index].Entity,
                Place: casters[index].Position - light.Position
            ));

    /// <summary>
    /// Six casters before two spot lights at the origin and around a point light among them. In each frame, each of the
    /// first three casters takes a step of 0.5 m up or down with odds 1 in 4, or else comes or goes with odds 1 in 10, and
    /// each of the other three, which stay still long enough to join the static depths, with odds 1 in 30 and 1 in 60.
    /// The first spot light
    /// rises 0.5 m with odds 1 in 10, and with odds 1 in 20 its cone turns to the next of three: narrow, a little wider,
    /// and wider than <see cref="ShadowTiles.WidestCone"/>, which takes six tiles. The second spot light and the point
    /// light each come or go with odds 1 in 10.
    /// </summary>
    private sealed class RandomWorld(Random random)
    {
        private static readonly float[] Cones = [Narrow, Narrow + 0.01f, ShadowTiles.WidestCone + 0.1f];

        private readonly Vector3[] places =
        [
            .. Enumerable.Range(0, 6).Select(i => new Vector3(10 + i, 0.2f * i, -0.3f * i)),
        ];
        private readonly bool[] present = [.. Enumerable.Repeat(true, 6)];
        private Vector3 spot = Vector3.Zero;
        private int cone;
        private bool secondSpot = true;
        private bool point = true;

        public (PreparedLight[] Lights, PreparedInstance[] Casters) Step()
        {
            for (int i = 0; i < places.Length; i++)
            {
                double roll = random.NextDouble();
                (double step, double comeOrGo) = i < 3 ? (0.25, 0.1) : (1 / 30.0, 1 / 60.0);
                if (roll < step)
                    places[i] += new Vector3(0, random.Next(2) == 0 ? 0.5f : -0.5f, 0);
                else if (roll < step + comeOrGo)
                    present[i] = !present[i];
            }

            if (random.NextDouble() < 0.1)
                spot += new Vector3(0, 0.5f, 0);
            if (random.NextDouble() < 0.05)
                cone = (cone + 1) % Cones.Length;
            if (random.NextDouble() < 0.1)
                secondSpot = !secondSpot;
            if (random.NextDouble() < 0.1)
                point = !point;
            List<PreparedLight> lights = [Spot(entity: 1, position: spot, outerAngle: Cones[cone])];
            if (secondSpot)
                lights.Add(Spot(entity: 3, position: new(0, 1, 0)));
            if (point)
                lights.Add(Point(entity: 2, position: new(12, 3, 0)));
            return (
                [.. lights],
                [
                    .. Enumerable
                        .Range(0, places.Length)
                        .Where(i => present[i])
                        .Select(i => Caster(entity: 20 + (uint)i, position: places[i], radius: 0.4f)),
                ]
            );
        }
    }

    /// <summary>
    /// What each layer's static depth and full depth hold, as the casters with their lenses and places relative to the
    /// light, after the draws of every submitted frame.
    /// </summary>
    private sealed class LayerModel(int layers)
    {
        private readonly HashSet<LensCaster>[] staticDepth = new HashSet<LensCaster>[layers];

        public HashSet<LensCaster>[] Full { get; } = new HashSet<LensCaster>[layers];

        /// <summary>Draws the static depth that a draw names, then copies it into the layer and adds the moving casters.</summary>
        public void Apply(
            ShadowTiles tiles,
            List<TileView> views,
            List<TileDraw> draws,
            PreparedLight[] lights,
            PreparedInstance[] casters
        )
        {
            foreach (TileDraw draw in draws)
            {
                TileView view = views[draw.View];
                PreparedLight light = lights[view.Light];
                if (draw.Static is { } run)
                    staticDepth[view.Layer] =
                    [
                        .. ContentOf(tiles: tiles, casters: casters, run: run, light: light, aim: view.Aim),
                    ];
                Full[view.Layer] =
                [
                    .. staticDepth[view.Layer],
                    .. ContentOf(tiles: tiles, casters: casters, run: draw.Moving, light: light, aim: view.Aim),
                ];
            }
        }
    }
}
