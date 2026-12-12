using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The static depth of a tile (#254): each layer keeps a second depth of only its still casters, the casters that did not
/// change since the frame that last drew the tile. A stale tile starts from that depth and draws only its moving casters
/// over it. The static depth is drawn again when the set of still casters changes, when one of them changes, or when the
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
    public void ADoorThatStopsJoinsTheStaticDepthAgain()
    {
        ShadowTiles tiles = SplitTile();
        Frame(tiles, [Spot(entity: 1)], [Room, OpenDoor, Walker(2)]);

        TileDraw draw = Frame(tiles, [Spot(entity: 1)], [Room, OpenDoor, Walker(3)]).Draws.Single();

        StaticOf(tiles, draw).Should().Equal(0, 1);
        RunOf(tiles, draw.Moving).Should().Equal(2);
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
    public void ANewCasterThatStaysJoinsTheStaticDepth()
    {
        ShadowTiles tiles = SplitTile();
        PreparedInstance crate = Caster(entity: 10, position: new(13, 0, 0));
        Frame(tiles, [Spot(entity: 1)], [Room, Door, Walker(2), crate]);

        TileDraw draw = Frame(tiles, [Spot(entity: 1)], [Room, Door, Walker(3), crate]).Draws.Single();

        StaticOf(tiles, draw).Should().Equal(0, 1, 3);
        RunOf(tiles, draw.Moving).Should().Equal(2);
    }

    [Fact]
    public void ALightThatMovesTakesTheCastersThatMovedRelativeToItOutOfTheStaticDepth()
    {
        ShadowTiles tiles = SplitTile();

        // The light and the walker go up together, so only the walker stays where it was relative to the light.
        TileDraw draw = Frame(tiles, [Spot(entity: 1, position: new(0, 0.5f, 0))], [Room, Door, Walker(2)])
            .Draws.Single();

        StaticOf(tiles, draw).Should().Equal(2);
        RunOf(tiles, draw.Moving).Should().Equal(0, 1);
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
    /// frame would hold. The model keeps, per layer, the casters, with their places relative to the light, that the static
    /// depth and the full depth hold, and applies each submitted frame's draws. The oracle is a new <see cref="ShadowTiles"/> that draws the
    /// same frame from nothing. The casters either stay bit for bit or move far more than a quarter of a texel, so the
    /// places compare exactly.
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
        const int layers = 7,
            frames = 60;
        var random = new Random(seed);
        var tiles = new ShadowTiles(layers: layers, tileSize: TileSize);
        var staticDepth = new HashSet<(Entity Entity, Vector3 Place)>[layers];
        var fullDepth = new HashSet<(Entity Entity, Vector3 Place)>[layers];
        Vector3[] places = [.. Enumerable.Range(0, 6).Select(i => new Vector3(10 + i, 0.2f * i, -0.3f * i))];
        bool[] present = [.. places.Select(_ => true)];
        Vector3 spot = Vector3.Zero;
        float cone = Narrow;
        for (int frame = 0; frame < frames; frame++)
        {
            for (int i = 0; i < places.Length; i++)
            {
                double roll = random.NextDouble();
                if (roll < 0.25)
                    places[i] += new Vector3(0, random.Next(2) == 0 ? 0.5f : -0.5f, 0);
                else if (roll < 0.35)
                    present[i] = !present[i];
            }

            if (random.NextDouble() < 0.1)
                spot += new Vector3(0, 0.5f, 0);
            if (random.NextDouble() < 0.05)
                cone = cone == Narrow ? Narrow + 0.01f : Narrow;
            // The point light stands among the casters, so its faces see some of them.
            PreparedLight[] lights =
            [
                Spot(entity: 1, position: spot, outerAngle: cone),
                Point(entity: 2, position: new(12, 3, 0)),
            ];
            PreparedInstance[] casters =
            [
                .. Enumerable
                    .Range(0, places.Length)
                    .Where(i => present[i])
                    .Select(i => Caster(entity: 20 + (uint)i, position: places[i], radius: 0.4f)),
            ];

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
            if (random.NextDouble() < 0.05)
                continue; // never submitted
            tiles.Drew();
            tiles.AssertInvariants();
            foreach (TileDraw draw in draws)
            {
                int layer = views[draw.View].Layer;
                if (draw.Static is { } run)
                    staticDepth[layer] =
                    [
                        .. Content(tiles: tiles, casters: casters, run: run, light: lights[views[draw.View].Light]),
                    ];
                fullDepth[layer] =
                [
                    .. staticDepth[layer],
                    .. Content(tiles: tiles, casters: casters, run: draw.Moving, light: lights[views[draw.View].Light]),
                ];
            }

            var fresh = new ShadowTiles(layers: layers, tileSize: TileSize);
            var freshViews = new List<TileView>();
            var freshDraws = new List<TileDraw>();
            fresh.Update(
                lights: lights,
                camera: Eye,
                placed: casters,
                deformed: FrameMeshes.Static.Deformed,
                views: freshViews,
                draws: freshDraws
            );
            views
                .Select(view => (view.Light, view.Aim))
                .Should()
                .Equal(freshViews.Select(view => (view.Light, view.Aim)));
            foreach (TileDraw draw in freshDraws)
            {
                HashSet<(Entity Entity, Vector3 Place)> expected =
                [
                    .. Content(
                        tiles: fresh,
                        casters: casters,
                        run: draw.Static ?? default,
                        light: lights[freshViews[draw.View].Light]
                    ),
                    .. Content(
                        tiles: fresh,
                        casters: casters,
                        run: draw.Moving,
                        light: lights[freshViews[draw.View].Light]
                    ),
                ];
                fullDepth[views[draw.View].Layer]
                    .Should()
                    .BeEquivalentTo(expected, "frame {0}, view {1} of seed {2}", frame, draw.View, seed);
            }
        }

        static IEnumerable<(Entity Entity, Vector3 Place)> Content(
            ShadowTiles tiles,
            PreparedInstance[] casters,
            CasterRun run,
            in PreparedLight light
        )
        {
            Vector3 lightPlace = light.Position;
            return RunOf(tiles, run).Select(index => (casters[index].Entity, casters[index].Position - lightPlace));
        }
    }
}
