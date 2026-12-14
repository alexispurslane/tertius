using System.Numerics;
using Tertius.Testing;
using CacheCell = (int Cell, System.Numerics.Vector3 Place, float Side, uint Rays, System.Numerics.Vector3 Light);

namespace Tertius.Rendering.Tests;

/// <summary>
/// How the hash grid cache spreads its update rays over its cells (issue #345, THE RAYS BY AREA in
/// screen_probe_cache.comp). A cell's side grows with its distance from the eye, so a far cell stands for more surface.
/// Each frame the cache traces as many update rays as main's rule of one ray per cell every other frame, and each cell
/// takes a share of them in proportion to the area of its face. The camera stands at one end of a long closed hallway
/// of glowing walls and looks along it, so the cells of the walls span the sides from 1/8 m near the eye to 4 m at its
/// far end.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ProbeCacheRaysRenderTests
{
    private const int Width = 320;
    private const int Height = 180;

    /// <summary>The frames before the first count, while the probes' rays make the cells of the hallway.</summary>
    private const int Warm = 40;

    /// <summary>The frames of the count.</summary>
    private const int Counted = 64;

    /// <summary>The most update rays that a cell traces in a frame (screen_probe_cache.comp's CacheMaxRays).</summary>
    private const uint MostRaysOfACell = 64;

    /// <summary>The frames before the wander's first reading, while the cache settles.</summary>
    private const int WanderSettling = 60;

    /// <summary>
    /// The frames between two readings of the wander: a cell's running mean of 8 updates, one every other frame, takes
    /// in new updates over 16 frames.
    /// </summary>
    private const int WanderSpacing = 16;

    /// <summary>The readings of the wander.</summary>
    private const int WanderReadings = 20;

    /// <summary>
    /// The side of the far cells, in m, whose light the wander follows: 2 m and more, 32 m and more from the eye.
    /// </summary>
    private const float FarSide = 2;

    /// <summary>
    /// The bound of the far cells' wander. At the five seeds of <see cref="NoisePhases"/>, main's rule of one ray per
    /// cell gave 0.39 to 0.42, and the rays by area gave 0.08 to 0.09.
    /// </summary>
    private const float FarWanderBound = 0.2f;

    /// <summary>
    /// Over <see cref="Counted"/> frames, the cache traces as many update rays as one ray for each listed cell every
    /// other frame, within 3%: the rays move between the cells, and their number stays.
    /// </summary>
    [Fact]
    public void TheCacheTracesOneUpdateRayPerCellEveryOtherFrameInAll()
    {
        (Dictionary<(int Cell, Vector3 Place), (float Side, uint Rays)> lived, long rays, long listed) = CountedRays();
        double planned = listed / 2.0;

        lived.Count.Should().BeGreaterThan(200, "the probes' rays meet the hallway's walls from end to end");
        ((double)rays / planned).Should().BeApproximately(1.0, 0.03, "the spread moves rays between cells only");
    }

    /// <summary>
    /// The cells of each side trace rays at the same rate per square metre of their face, within 25% of the rate of all
    /// of them, from the smallest cells near the eye to the large cells at the hallway's far end.
    /// </summary>
    [Fact]
    public void ACacheCellTracesUpdateRaysInProportionToTheAreaOfItsFace()
    {
        Dictionary<(int Cell, Vector3 Place), (float Side, uint Rays)> counted = CountedRays().Lived;
        double rate = counted.Values.Sum(c => (double)c.Rays) / counted.Values.Sum(c => (double)c.Side * c.Side);
        (float Side, double Rate)[] sides =
        [
            .. counted
                .Values.GroupBy(c => c.Side)
                .Where(g => g.Count() >= 20)
                .Select(g => (Side: g.Key, Rate: g.Sum(c => (double)c.Rays) / (g.Count() * (double)g.Key * g.Key)))
                .OrderBy(s => s.Side),
        ];

        sides.Length.Should().BeGreaterThanOrEqualTo(4, "the hallway's cells span at least four sides");
        sides
            .Should()
            .AllSatisfy(s =>
                (s.Rate / rate).Should().BeInRange(0.75, 1.25, $"cells of side {s.Side} m trace rays by their area")
            );
    }

    /// <summary>
    /// A cell beyond the cache's reach, more than 128 m from the eye, traces at most twice the rays of a cell of
    /// 1/8 m, though its face is larger by 4^8 or more: the hallway opens at its far end onto a glowing wall 1 km away,
    /// in cells of 32 m and more. By the area of their faces, the cells of the Earth in the orbit's windows took the
    /// rays of the ship's walls (issue #345).
    /// </summary>
    [Fact]
    public void ACellBeyondTheCachesReachTracesNoMoreRaysThanTheSmallestCell()
    {
        Dictionary<(int Cell, Vector3 Place), (float Side, uint Rays)> counted = CountedRays(open: true).Lived;
        (float Side, uint Rays)[] beyond = [.. counted.Values.Where(c => c.Side > 4)];
        (float Side, uint Rays)[] smallest = [.. counted.Values.Where(c => c.Side == 0.125f)];

        beyond.Length.Should().BeGreaterThanOrEqualTo(10, "the probes' rays meet the far wall through the opening");
        smallest.Length.Should().BeGreaterThanOrEqualTo(20, "the probes' rays meet the walls near the eye");
        beyond
            .Average(c => (double)c.Rays)
            .Should()
            .BeLessThanOrEqualTo(
                2 * Math.Max(smallest.Average(c => (double)c.Rays), 1.0 / Counted),
                "a cell beyond the reach weighs as the smallest cell"
            );
    }

    /// <summary>
    /// The same frames give every cell the same count of update rays twice. A cell is known by its anchor and its side,
    /// because its index in the table depends on the order in which the GPU ran the inserts.
    /// </summary>
    [Fact]
    public void TheSameFramesGiveEveryCellTheSameUpdateRaysTwice()
    {
        (Vector3 Place, float Side, uint Rays)[] first = ByPlace(CountedRays().Lived);
        (Vector3 Place, float Side, uint Rays)[] second = ByPlace(CountedRays().Lived);

        second.Should().Equal(first, "the spread of the rays depends on no order of the GPU's invocations");
    }

    /// <summary>
    /// Under a still eye, the light of the cache's cells at the hallway's far end, 2 m and 4 m wide, wanders by at most
    /// <see cref="FarWanderBound"/> of its mean. Lamps in the ceiling light the hallway, so an update ray of a cell
    /// finds a lamp or misses it, and one ray per far cell every other frame made the far walls drift (issue #345).
    /// </summary>
    [Fact]
    public void TheFarEndOfAStillHallwayLitByLampsWandersLittle()
    {
        IReadOnlyList<(int Seed, float Value)> wanders = NoisePhases.Read(FarWander);

        wanders
            .Should()
            .AllSatisfy(w =>
                w.Value.Should()
                    .BeLessThanOrEqualTo(FarWanderBound, $"the far cells take rays by their area (seed {w.Seed})")
            );
    }

    /// <summary>
    /// Films the hallway for <see cref="Warm"/> frames, then counts the update rays over the next <see cref="Counted"/>
    /// frames, with the cells read after every frame. Lived holds the rays of each cell that lived through all of them,
    /// with its side, by its index in the table and its anchor. A cell that was freed and made again at its index has
    /// another anchor, or a count that fell or grew by more than <see cref="MostRaysOfACell"/>. Rays holds the rays of
    /// every cell, and Listed the cells that held an anchor after each frame, summed over the frames. With
    /// <paramref name="open"/>, the hallway opens at its far end (<see cref="Hallway"/>).
    /// </summary>
    private static (
        Dictionary<(int Cell, Vector3 Place), (float Side, uint Rays)> Lived,
        long Rays,
        long Listed
    ) CountedRays(bool open = false)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenProbes: true
        );
        try
        {
            RenderSnapshot scene = Hallway(renderer, open: open);
            Film(renderer: renderer, scene: scene, frames: Warm);
            Dictionary<(int Cell, Vector3 Place), CacheCell> last = ByCell(renderer.ReadScreenProbeCacheRays());
            var lived = last.ToDictionary(c => c.Key, c => (c.Value.Side, Rays: 0u));
            long rays = 0,
                listed = 0;
            for (int frame = 0; frame < Counted; frame++)
            {
                Film(renderer: renderer, scene: scene, frames: 1);
                Dictionary<(int Cell, Vector3 Place), CacheCell> now = ByCell(renderer.ReadScreenProbeCacheRays());
                var traced = now.ToDictionary(
                    c => c.Key,
                    c =>
                        last.TryGetValue(c.Key, out CacheCell before)
                        && ((c.Value.Rays - before.Rays) & 0xffffffu) is uint more
                        && more <= MostRaysOfACell
                            ? more
                            : c.Value.Rays
                );
                rays += traced.Values.Sum(r => (long)r);
                listed += now.Count;
                foreach ((int Cell, Vector3 Place) cell in lived.Keys.ToArray())
                {
                    if (
                        now.TryGetValue(cell, out CacheCell read)
                        && ((read.Rays - last[cell].Rays) & 0xffffffu) is uint more
                        && more <= MostRaysOfACell
                    )
                        lived[cell] = (lived[cell].Side, lived[cell].Rays + more);
                    else
                        lived.Remove(cell);
                }
                last = now;
            }
            return (Lived: lived, Rays: rays, Listed: listed);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>The counts of <paramref name="counted"/> in the order of their anchors and sides.</summary>
    private static (Vector3 Place, float Side, uint Rays)[] ByPlace(
        Dictionary<(int Cell, Vector3 Place), (float Side, uint Rays)> counted
    ) =>
        [
            .. counted
                .Select(c => (c.Key.Place, c.Value.Side, c.Value.Rays))
                .OrderBy(c => c.Place.X)
                .ThenBy(c => c.Place.Y)
                .ThenBy(c => c.Place.Z)
                .ThenBy(c => c.Side)
                .ThenBy(c => c.Rays),
        ];

    /// <summary>The cells of <paramref name="cells"/> by their index in the table and their anchor.</summary>
    private static Dictionary<(int Cell, Vector3 Place), CacheCell> ByCell(CacheCell[] cells) =>
        cells.ToDictionary(c => (c.Cell, c.Place));

    /// <summary>
    /// The wander of the far cells' light under a still eye at noise seed <paramref name="seed"/>: after
    /// <see cref="WanderSettling"/> frames, the luminance of each cell of side <see cref="FarSide"/> or more at
    /// <see cref="WanderReadings"/> readings <see cref="WanderSpacing"/> frames apart, and the spread of a cell's
    /// readings as a share of their mean, averaged over the cells that lived through all of them.
    /// </summary>
    private static float FarWander(int seed)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenProbes: true,
            noiseSeed: (uint)seed
        );
        try
        {
            RenderSnapshot scene = Hallway(renderer, lamps: true);
            Film(renderer: renderer, scene: scene, frames: WanderSettling);
            Dictionary<(int Cell, Vector3 Place), List<float>> readings = [];
            for (int reading = 0; reading < WanderReadings; reading++)
            {
                Film(renderer: renderer, scene: scene, frames: WanderSpacing);
                foreach (CacheCell cell in renderer.ReadScreenProbeCacheRays().Where(c => c.Side >= FarSide))
                {
                    float luminance = Vector3.Dot(cell.Light, new(0.2126f, 0.7152f, 0.0722f));
                    if (reading == 0)
                        readings[(cell.Cell, cell.Place)] = [luminance];
                    else if (readings.TryGetValue((cell.Cell, cell.Place), out List<float>? light))
                        light.Add(luminance);
                }
            }
            List<float>[] lived = [.. readings.Values.Where(r => r.Count == WanderReadings)];
            lived.Length.Should().BeGreaterThan(20, "the probes' rays keep the far walls' cells alive");
            return lived.Average(r =>
            {
                float mean = r.Average();
                return MathF.Sqrt(r.Average(l => (l - mean) * (l - mean))) / mean;
            });
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>Films <paramref name="frames"/> frames, one tick of the clock each, so that none is a still.</summary>
    private static void Film(VulkanRenderer renderer, RenderSnapshot scene, int frames)
    {
        for (int frame = 0; frame < frames; frame++)
        {
            scene.Time += FrameHistoryTesting.FilmStep;
            renderer.Render(scene, 1f);
        }
    }

    /// <summary>
    /// A closed hallway 6 m wide, 4 m high and 81 m long, of walls 10 cm thick, with the camera at its near end 1 m
    /// from the end wall, looking along it. The walls glow, or with <paramref name="lamps"/> they do not, and a lamp
    /// 1 m square hangs under the ceiling every 8 m. With <paramref name="open"/>, the far end is open, and a glowing
    /// wall 20 km square stands 1 km from the eye across it.
    /// </summary>
    private static RenderSnapshot Hallway(VulkanRenderer renderer, bool lamps = false, bool open = false)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId glow = renderer.CreateMaterial(
            new(
                BaseColor: new(x: 0.8f, y: 0.8f, z: 0.8f, w: 1),
                Roughness: 1,
                Reflectance: 0,
                Emissive: new(lamps ? 0 : 0.5f)
            )
        );
        MaterialId lamp = renderer.CreateMaterial(
            new(BaseColor: new(x: 0, y: 0, z: 0, w: 1), Roughness: 1, Reflectance: 0, Emissive: new(20f))
        );
        RenderSnapshot scene = Gpu.DarkSnapshot();
        Vector3 inner0 = new(-3, -2, -80),
            inner1 = new(3, 2, 1);
        Vector3 outer0 = inner0 - new Vector3(0.1f),
            outer1 = inner1 + new Vector3(0.1f);
        uint entity = 10;
        void Slab(Vector3 min, Vector3 max, MaterialId? material = null) =>
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: material ?? glow,
                    position: (min + max) / 2,
                    scale: max - min,
                    chainDepth: TestChains.CamerasFrame,
                    flags: RenderFlags.CastsShadow,
                    entity: entity++
                )
            );
        Slab(outer0, outer1 with { X = inner0.X });
        Slab(outer0 with { X = inner1.X }, outer1);
        Slab(outer0, outer1 with { Y = inner0.Y });
        Slab(outer0 with { Y = inner1.Y }, outer1);
        if (open)
            Slab(new(-10000, -10000, -1001), new(10000, 10000, -1000));
        else
            Slab(outer0, outer1 with { Z = inner0.Z });
        Slab(outer0 with { Z = inner1.Z }, outer1);
        for (float z = -4; lamps && z > inner0.Z; z -= 8)
            Slab(new(-0.5f, inner1.Y - 0.05f, z - 0.5f), new(0.5f, inner1.Y, z + 0.5f), lamp);
        scene.Camera.Position = Vector3.Zero;
        scene.Camera.PreviousPosition = Vector3.Zero;
        scene.Camera.Rotation = Quaternion.Identity;
        scene.Camera.PreviousRotation = Quaternion.Identity;
        return scene;
    }
}
