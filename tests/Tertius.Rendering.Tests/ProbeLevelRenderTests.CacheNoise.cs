using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The hash grid cache's own noise and its speed under a change of the light (issue #307), in the room with one opening
/// and gray walls of albedo 0.5, with the cache's bounces on. In the orbit cabin, the cells at a wall's foot near the
/// windows boiled, and the floor showed bright patches that rose and faded over about 2 s. An update ray of a cell that
/// passes the opening brings many times the cell's mean, so a mean of 8 updates of one ray swings. A cell near the eye
/// takes more rays in each update, and the cells must still follow a closing or an opening of the opening as fast as
/// before.
/// </summary>
public sealed partial class ProbeLevelRenderTests
{
    /// <summary>
    /// The gray of the walls, floor and ceiling in these tests: an albedo of 0.5, so the bounces die out.
    /// </summary>
    private static readonly MaterialDesc Gray = new(
        BaseColor: new(value: 0.5f) { W = 1 },
        Roughness: 1,
        Reflectance: 0
    );

    /// <summary>
    /// With the light steady, the ceiling's cells change little from update to update: the spread of each cell's light
    /// over <see cref="SteadyReads"/> reads 2 frames apart in time, as a share of its mean, is at most
    /// <see cref="SteadySpread"/> in the median cell. The median, because a few cells take a ray that meets the glow
    /// through the opening so rarely that their light jumps to up to 12 times its mean, and those cells rule the mean of
    /// the spreads whatever the rays. On main, the median cell spread by 37.5%, with 2 rays per update by 24.8%.
    /// </summary>
    [Fact]
    public void UnderASteadyLightTheCeilingsCacheCellsHoldTheirLightSteady()
    {
        double spread = WithRenderer(renderer =>
        {
            RenderSnapshot scene = RoomWithAnOpening(renderer: renderer, walls: Gray);
            LookUp(scene: scene, at: CeilingPoint with { Y = RoomLow.Y + 0.1f });
            Advance(renderer: renderer, scene: scene, frames: 120);
            Dictionary<Vector3, List<double>> lights = [];
            for (int read = 0; read < SteadyReads; read++)
            {
                Advance(renderer: renderer, scene: scene, frames: 2);
                foreach ((Vector3 place, double light) in CeilingCells(renderer))
                    (lights.TryGetValue(place, out List<double>? seen) ? seen : lights[place] = []).Add(light);
            }
            double[] spreads =
            [
                .. lights.Values.Where(l => l.Count == SteadyReads && l.Average() > 0).Select(SpreadShare).Order(),
            ];
            spreads.Should().NotBeEmpty("the probes on the ceiling keep its cache cells alive");
            return spreads[spreads.Length / 2];
        });
        spread.Should().BeLessThan(SteadySpread, $"the median ceiling cell's light spreads by {spread:P1} of its mean");
    }

    /// <summary>The reads of <see cref="UnderASteadyLightTheCeilingsCacheCellsHoldTheirLightSteady"/>.</summary>
    private const int SteadyReads = 300;

    /// <summary>The most spread of the median ceiling cell's steady light, as a share of its mean.</summary>
    private const double SteadySpread = 0.31;

    /// <summary>The standard deviation of <paramref name="lights"/> as a share of their mean.</summary>
    private static double SpreadShare(List<double> lights)
    {
        double mean = lights.Average();
        return Math.Sqrt(lights.Average(x => (x - mean) * (x - mean))) / mean;
    }

    /// <summary>
    /// The opening closes. With no other light in the room, the ceiling's cells must go dark: their mean light falls
    /// under 2% of the open level within <see cref="CellFramesToDarken"/> frames.
    /// </summary>
    [Fact]
    public void WhenTheOpeningClosesTheCeilingsCacheCellsDarkenWithinAFewFrames()
    {
        double[] after = WithRenderer<double[]>(renderer =>
        {
            RenderSnapshot scene = RoomWithAnOpening(renderer: renderer, walls: Gray);
            LookUp(scene: scene, at: CeilingPoint with { Y = RoomLow.Y + 0.1f });
            Advance(renderer: renderer, scene: scene, frames: 120);
            double open = CeilingCellLight(renderer: renderer, scene: scene, frames: 20).Average();
            scene.Instances.Add(ClosingSlab(renderer));
            return [.. CeilingCellLight(renderer: renderer, scene: scene, frames: 160).Select(m => m / open)];
        });
        int dark = Array.FindIndex(after, share => share < 0.02);
        dark.Should()
            .BeInRange(
                0,
                CellFramesToDarken,
                $"the ceiling's cells fell to {after.Min():P2} of their open level at the least"
            );
    }

    /// <summary>
    /// The most frames that the ceiling's cells may take to go dark after the opening closes. Main took 96 frames, as
    /// the mean of 8 updates every other frame gives. A longer mean or a box on the cell's light left the cells above
    /// 2%.
    /// </summary>
    private const int CellFramesToDarken = 100;

    /// <summary>
    /// The opening opens in a dark room. The ceiling's cells must take the light: their mean light reaches 90% of the
    /// level that they hold 120 to 160 frames later within <see cref="CellFramesToBrighten"/> frames.
    /// </summary>
    [Fact]
    public void WhenTheOpeningOpensTheCeilingsCacheCellsBrightenWithinAFewFrames()
    {
        double[] after = WithRenderer(renderer =>
        {
            RenderSnapshot scene = RoomWithAnOpening(renderer: renderer, walls: Gray);
            RenderInstance slab = ClosingSlab(renderer);
            scene.Instances.Add(slab);
            LookUp(scene: scene, at: CeilingPoint with { Y = RoomLow.Y + 0.1f });
            Advance(renderer: renderer, scene: scene, frames: 120);
            scene.Instances.Remove(slab);
            return CeilingCellLight(renderer: renderer, scene: scene, frames: 160);
        });
        double open = after[120..].Average();
        int bright = Array.FindIndex(after, light => light >= 0.9 * open);
        bright
            .Should()
            .BeInRange(
                0,
                CellFramesToBrighten,
                $"the ceiling's cells reached {after.Max() / open:P1} of their open level at the most"
            );
    }

    /// <summary>
    /// The most frames that the ceiling's cells may take to reach 90% of their light after the opening opens. Main took
    /// 46 frames, and 2 rays per update 51, because the noise of the cells' light moves the frame where it first
    /// crosses 90%. A box on the cell's light took 81.
    /// </summary>
    private const int CellFramesToBrighten = 60;

    /// <summary>
    /// Draws <paramref name="frames"/> frames of <paramref name="scene"/>, each 1/60 s after the last, so that the
    /// renderer continues its histories and its cache from frame to frame. A draw at the same time would be a new
    /// still.
    /// </summary>
    private static void Advance(VulkanRenderer renderer, RenderSnapshot scene, int frames)
    {
        for (int frame = 0; frame < frames; frame++)
        {
            scene.Time += FrameHistoryTesting.FilmStep;
            renderer.Render(scene, 1f);
        }
    }

    /// <summary>A slab of the wall's gray that fills the opening.</summary>
    private static RenderInstance ClosingSlab(VulkanRenderer renderer) =>
        Slab(
            box: renderer.CreateMesh(Primitives.Box(new(0.5f))),
            material: renderer.CreateMaterial(Gray),
            min: new(RoomHigh.X, OpeningCenter.Y - OpeningHalfY, OpeningCenter.Z - OpeningHalfZ),
            max: new(RoomHigh.X + Wall, OpeningCenter.Y + OpeningHalfY, OpeningCenter.Z + OpeningHalfZ),
            entity: 100
        );

    /// <summary>The mean light of the ceiling's cache cells after each of <paramref name="frames"/> frames.</summary>
    private static double[] CeilingCellLight(VulkanRenderer renderer, RenderSnapshot scene, int frames)
    {
        double[] means = new double[frames];
        for (int frame = 0; frame < frames; frame++)
        {
            Advance(renderer: renderer, scene: scene, frames: 1);
            double[] cells = [.. CeilingCells(renderer).Select(c => c.Light)];
            means[frame] = cells.Length > 0 ? cells.Average() : 0;
        }
        return means;
    }

    /// <summary>
    /// The ceiling's cache cells within 0.5 m of the point above the camera: each cell's place in the room, rounded to
    /// the mm, and the luminance of its light.
    /// </summary>
    private static IEnumerable<(Vector3 Place, double Light)> CeilingCells(VulkanRenderer renderer)
    {
        Vector3 eye = CeilingPoint with { Y = RoomLow.Y + 0.1f };
        foreach ((Vector3 place, _, Vector3 light) in renderer.ReadScreenProbeCacheCells())
        {
            Vector3 room = place + eye;
            if (
                MathF.Abs(room.Y - RoomHigh.Y) <= 0.05f
                && MathF.Abs(room.X - CeilingPoint.X) <= 0.5f
                && MathF.Abs(room.Z - CeilingPoint.Z) <= 0.5f
            )
                yield return (Vector3.Round(room * 1000) / 1000, Vector3.Dot(light, new(0.2126f, 0.7152f, 0.0722f)));
        }
    }
}
