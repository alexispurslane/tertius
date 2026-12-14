using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// How the light of the screen probes' hash grid cache looks in the picture (issue #345). The cache keeps the later
/// bounces of every surface that a probe ray meets, in cells whose side grows with their distance from the eye. Its
/// update rays must reach the far cells often enough that the far end of a lamp-lit room does not drift, and the near
/// cells often enough that the near floor takes its light as soon as main's cache gave it. Every measure reads the HDR
/// image at a fixed exposure.
/// </summary>
public sealed class ProbeCacheLightRenderTests
{
    private const int Width = 640;
    private const int Height = 360;

    /// <summary>The frames before the drift's first reading, while the cache settles.</summary>
    private const int DriftSettling = 120;

    /// <summary>The frames of the drift: 10 s at 60 frames per second.</summary>
    private const int DriftFrames = 600;

    /// <summary>
    /// The frames of the smooth that the drift keeps: a Savitzky-Golay quadratic of 61 frames, about 1 s at 60 frames
    /// per second, takes out the noise from frame to frame and keeps the slow change that the eye sees as a drift.
    /// </summary>
    private const int SmoothFrames = 61;

    /// <summary>
    /// The bound of the nose wall's drift in the closed cabin, as a percentage of its light, on the mean of the five
    /// seeds of <see cref="NoisePhases"/>: 90% of main's mean. Main 742637d2c, with one update ray for each cell every
    /// other frame, drifted 0.358, 0.285, 0.290, 0.260 and 0.230 (mean 0.284), and main's drift of the orbit hallway's
    /// far walls was judged visible (issue #345).
    /// </summary>
    private const float ClosedDriftBound = 0.9f * 0.284f;

    /// <summary>
    /// The bound of the nose wall's drift when a window looks onto a far glowing wall, as
    /// <see cref="ClosedDriftBound"/>: 90% of main's mean. Main 742637d2c drifted 0.414, 0.515, 0.588, 0.888 and 0.756
    /// (mean 0.632).
    /// </summary>
    private const float WindowDriftBound = 0.9f * 0.632f;

    /// <summary>The frames before the walk, while the cache settles around the still eye.</summary>
    private const int WalkSettling = 60;

    /// <summary>The frames of the walk.</summary>
    private const int WalkFrames = 480;

    /// <summary>The eye's step per frame on the walk, in m: 3 m/s at 60 frames per second.</summary>
    private const float WalkStep = 0.05f;

    /// <summary>The frames from a switch of the lamps to the next one.</summary>
    private const int SwitchSpacing = 240;

    /// <summary>The fraction of a change of light that a switch's settle time waits for.</summary>
    private const float SettledShare = 0.9f;

    /// <summary>
    /// How much slower than main's a switch may settle: a tenth of main's 2 s, which the eye does not tell from main's
    /// in a light that fades over seconds.
    /// </summary>
    private const float SlowerThanMain = 1.1f;

    /// <summary>The entity of the first lamp panel. The walls' entities lie below it.</summary>
    private const uint FirstLamp = 100;

    /// <summary>The frames before the far switch, while the cache settles.</summary>
    private const int FarSwitchSettling = 120;

    /// <summary>The frames from the far switch to the next one.</summary>
    private const int FarSwitchSpacing = 360;

    /// <summary>How far from the eye the lamps that the far switch turns lie, at the least, in m.</summary>
    private const float FarLampDistance = 20;

    private static readonly Vector3 Luma = new(0.2126f, 0.7152f, 0.0722f);
    private static readonly Vector3 CabinHalf = new(9.5f, 3.5f, 29.5f);
    private static readonly Vector3 CabinEye = new(0, -1.85f, 28);

    /// <summary>
    /// The least mean luminance of the near floor on the walk (<see cref="NearLevelOnWalk"/>): main's least over the
    /// five seeds less one deviation. Main 742637d2c read 0.6562, 0.6597, 0.6439, 0.6501 and 0.6568.
    /// </summary>
    private static readonly float NearWalkLeast = NoisePhases.LowerBoundFromMain(
        locked: float.MaxValue,
        mainAtSeeds: [0.6562f, 0.6597f, 0.6439f, 0.6501f, 0.6568f]
    );

    /// <summary>
    /// The most frames that the near floor may take to settle after the lamps go off (<see cref="SwitchSettles"/>):
    /// <see cref="SlowerThanMain"/> times main's worst over the five seeds plus one deviation. Main 742637d2c read 123,
    /// 123, 123, 123 and 123.
    /// </summary>
    private static readonly float OffSettleMost =
        SlowerThanMain * NoisePhases.BoundFromMain(locked: 0, mainAtSeeds: [123, 123, 123, 123, 123]);

    /// <summary>The same bound after the lamps go on again. Main 742637d2c read 158, 155, 157, 156 and 157.</summary>
    private static readonly float OnSettleMost =
        SlowerThanMain * NoisePhases.BoundFromMain(locked: 0, mainAtSeeds: [158, 155, 157, 156, 157]);

    /// <summary>
    /// The most frames that the nose wall may take to settle after the far lamps go off
    /// (<see cref="FarSwitchSettles"/>): <see cref="SlowerThanMain"/> times main's worst over the five seeds plus one
    /// deviation. Main 742637d2c read 87, 89, 87, 90 and 87.
    /// </summary>
    private static readonly float FarOffSettleMost =
        SlowerThanMain * NoisePhases.BoundFromMain(locked: 0, mainAtSeeds: [87, 89, 87, 90, 87]);

    /// <summary>The same bound after the far lamps go on again. Main 742637d2c read 132, 134, 134, 135 and 134.</summary>
    private static readonly float FarOnSettleMost =
        SlowerThanMain * NoisePhases.BoundFromMain(locked: 0, mainAtSeeds: [132, 134, 134, 135, 134]);

    /// <summary>The nose wall's drift in a still closed cabin (tests/STYLE.md, "Long tests").</summary>
    [Collection(GpuCollection.Name)]
    public sealed class StillCabinDrift
    {
        /// <summary>
        /// Under a still eye in a closed cabin lit by five lamps, the nose wall 57.5 m away drifts by at most
        /// <see cref="ClosedDriftBound"/> of its light over 10 s, on the mean of the five seeds: the standard deviation
        /// of its mean luminance after a smooth of <see cref="SmoothFrames"/> frames, as a percentage of its mean.
        /// </summary>
        [Fact]
        public void TheFarEndOfAStillCabinDriftsLessThanOnMain()
        {
            (IReadOnlyList<(int Seed, float Value)> readings, float mean) = NoisePhases.ReadMean(seed =>
                CabinDrift(seed: seed, window: false)
            );

            mean.Should()
                .BeLessThanOrEqualTo(
                    ClosedDriftBound,
                    $"the far cells take enough rays to hold their light ({string.Join(", ", readings)})"
                );
        }
    }

    /// <summary>The nose wall's drift beside a window onto a far glowing wall (tests/STYLE.md, "Long tests").</summary>
    [Collection(GpuCollection.Name)]
    public sealed class WindowCabinDrift
    {
        /// <summary>
        /// The nose wall drifts by at most <see cref="WindowDriftBound"/> when a window near the eye looks onto a
        /// glowing wall 1 km away, whose cells are 32 m wide and more. By the area of their faces, the cells of the
        /// Earth in the orbit's windows took the rays of the ship's walls (issue #345).
        /// </summary>
        [Fact]
        public void TheFarEndDriftsLessThanOnMainWhenAWindowLooksOntoAFarGlowingWall()
        {
            (IReadOnlyList<(int Seed, float Value)> readings, float mean) = NoisePhases.ReadMean(seed =>
                CabinDrift(seed: seed, window: true)
            );

            mean.Should()
                .BeLessThanOrEqualTo(
                    WindowDriftBound,
                    $"the far glowing wall's cells do not take the cabin's rays ({string.Join(", ", readings)})"
                );
        }
    }

    /// <summary>The near floor's light on a walk along a lamp-lit hallway (tests/STYLE.md, "Long tests").</summary>
    [Collection(GpuCollection.Name)]
    public sealed class NearFloorWalk
    {
        /// <summary>
        /// On a walk along a lamp-lit hallway at 3 m/s, the floor 4 m to 6 m ahead of the eye keeps its light as on
        /// main. Its cells are new as the eye comes near, because a cell's side shrinks with its distance, so a cache
        /// that is slow to give a new cell its first update darkens the near floor.
        /// </summary>
        [Fact]
        public void TheNearFloorKeepsItsLightOnAWalk()
        {
            IReadOnlyList<(int Seed, float Value)> levels = NoisePhases.Read(NearLevelOnWalk);

            levels
                .Should()
                .AllSatisfy(l =>
                    l.Value.Should()
                        .BeGreaterThanOrEqualTo(
                            NearWalkLeast,
                            $"the near cells take their first light at once (seed {l.Seed})"
                        )
                );
        }
    }

    /// <summary>The near floor's settle time after a hallway lamp switch (tests/STYLE.md, "Long tests").</summary>
    [Collection(GpuCollection.Name)]
    public sealed class NearLampSwitch
    {
        /// <summary>
        /// When the lamps of a hallway go off and on again, the near floor's light reaches 90% of each change within a
        /// tenth of main's settle time.
        /// </summary>
        [Fact]
        public void TheNearFloorFollowsALampSwitchAboutAsFastAsOnMain()
        {
            IReadOnlyList<(int Seed, (int Off, int On) Value)> settles = NoisePhases.Read(SwitchSettles);

            settles
                .Should()
                .AllSatisfy(s =>
                {
                    ((float)s.Value.Off)
                        .Should()
                        .BeLessThanOrEqualTo(OffSettleMost, $"the near cells keep their updates (seed {s.Seed}, off)");
                    ((float)s.Value.On)
                        .Should()
                        .BeLessThanOrEqualTo(OnSettleMost, $"the near cells keep their updates (seed {s.Seed}, on)");
                });
        }
    }

    /// <summary>The nose wall's settle time after a far lamp switch in a cabin (tests/STYLE.md, "Long tests").</summary>
    [Collection(GpuCollection.Name)]
    public sealed class FarLampSwitch
    {
        /// <summary>
        /// When the lamps of a closed cabin 20 m and more from a still eye go off and on again, the nose wall's light
        /// reaches 90% of each change within a tenth of main's settle time.
        /// </summary>
        [Fact]
        public void TheFarEndFollowsAFarLampSwitchAboutAsFastAsOnMain()
        {
            IReadOnlyList<(int Seed, (int Off, int On) Value)> settles = NoisePhases.Read(FarSwitchSettles);

            settles
                .Should()
                .AllSatisfy(s =>
                {
                    ((float)s.Value.Off)
                        .Should()
                        .BeLessThanOrEqualTo(FarOffSettleMost, $"the far cells follow the change (seed {s.Seed}, off)");
                    ((float)s.Value.On)
                        .Should()
                        .BeLessThanOrEqualTo(FarOnSettleMost, $"the far cells follow the change (seed {s.Seed}, on)");
                });
        }
    }

    /// <summary>
    /// The nose wall's drift in <see cref="Cabin"/> at noise seed <paramref name="seed"/>: its mean luminance in each
    /// of <see cref="DriftFrames"/> frames after <see cref="DriftSettling"/>, smoothed, and the standard deviation of
    /// the smooth as a percentage of its mean.
    /// </summary>
    private static float CabinDrift(int seed, bool window)
    {
        VulkanRenderer renderer = Headless(seed);
        try
        {
            RenderSnapshot scene = Cabin(renderer: renderer, window: window);
            Film(renderer: renderer, scene: scene, frames: DriftSettling);
            Vector2 low = Gpu.Project(point: CabinNose(-1, -1) - CabinEye, width: Width, height: Height);
            Vector2 high = Gpu.Project(point: CabinNose(1, 1) - CabinEye, width: Width, height: Height);
            (int From, int To) rows = ((int)high.Y + 3, (int)low.Y - 3);
            (int From, int To) columns = ((int)low.X + 3, (int)high.X - 3);
            float[] means = new float[DriftFrames];
            for (int frame = 0; frame < means.Length; frame++)
            {
                Film(renderer: renderer, scene: scene, frames: 1);
                means[frame] = Patch(renderer.ReadHdr(), rows: rows, columns: [columns]);
            }
            float[] smooth = Smooth(means);
            float mean = smooth.Average();
            return 100 * MathF.Sqrt(smooth.Average(s => (s - mean) * (s - mean))) / mean;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The near floor's mean luminance on the walk at noise seed <paramref name="seed"/>, over every fourth frame of
    /// the walk after its first second.
    /// </summary>
    private static float NearLevelOnWalk(int seed)
    {
        VulkanRenderer renderer = Headless(seed);
        try
        {
            RenderSnapshot scene = Hallway(renderer);
            Film(renderer: renderer, scene: scene, frames: WalkSettling);
            List<float> levels = [];
            for (int frame = 0; frame < WalkFrames; frame++)
            {
                scene.Camera.PreviousPosition = scene.Camera.Position;
                scene.Camera.Position -= new Vector3(0, 0, WalkStep);
                Film(renderer: renderer, scene: scene, frames: 1);
                if (frame >= 60 && frame % 4 == 0)
                    levels.Add(NearFloor(renderer.ReadHdr()));
            }
            return levels.Average();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The frames that the near floor's light takes to reach <see cref="SettledShare"/> of its change after the lamps
    /// go off, and after they go on again, at noise seed <paramref name="seed"/>. A change runs from the mean of the 16
    /// frames before the switch to the mean of the last 32 frames before the next one.
    /// </summary>
    private static (int Off, int On) SwitchSettles(int seed)
    {
        VulkanRenderer renderer = Headless(seed);
        try
        {
            RenderSnapshot scene = Hallway(renderer);
            RenderInstance[] lit = [.. scene.Instances];
            MaterialId off = renderer.CreateMaterial(
                new(BaseColor: new(x: 0, y: 0, z: 0, w: 1), Roughness: 1, Reflectance: 0, Emissive: Vector3.Zero)
            );
            RenderInstance[] dark = [.. lit.Select(i => i.EntityIndex >= FirstLamp ? i with { Material = off } : i)];
            float[] series = new float[3 * SwitchSpacing];
            for (int frame = 0; frame < series.Length; frame++)
            {
                scene.Instances.Clear();
                scene.Instances.AddRange(frame / SwitchSpacing == 1 ? dark : lit);
                Film(renderer: renderer, scene: scene, frames: 1);
                series[frame] = NearFloor(renderer.ReadHdr());
            }
            return (Off: Settle(series, SwitchSpacing), On: Settle(series, 2 * SwitchSpacing));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The frames that the nose wall's light in <see cref="Cabin"/> takes to reach <see cref="SettledShare"/> of its
    /// change after the lamps <see cref="FarLampDistance"/> m and more from the eye go off, and after they go on again,
    /// at noise seed <paramref name="seed"/>. The switch off runs to the settled dark level; the switch on runs back to
    /// the lit level before the switch off.
    /// </summary>
    private static (int Off, int On) FarSwitchSettles(int seed)
    {
        float darkLevel = FarSwitchDarkLevel(seed);
        VulkanRenderer renderer = Headless(seed);
        try
        {
            FarSwitch cabin = FarSwitchCabin(renderer);
            Film(renderer: renderer, scene: cabin.Scene, frames: FarSwitchSettling);
            float[] series = new float[3 * FarSwitchSpacing];
            for (int frame = 0; frame < series.Length; frame++)
            {
                cabin.Turn(on: frame / FarSwitchSpacing != 1);
                Film(renderer: renderer, scene: cabin.Scene, frames: 1);
                series[frame] = NoseWall(renderer.ReadHdr());
            }
            float litLevel = series[(FarSwitchSpacing - 16)..FarSwitchSpacing].Average();
            float lastDark = series[(2 * FarSwitchSpacing - 16)..(2 * FarSwitchSpacing)].Average();
            return (
                Off: SettleTo(series: series, at: FarSwitchSpacing, before: litLevel, after: darkLevel),
                On: SettleTo(series: series, at: 2 * FarSwitchSpacing, before: lastDark, after: litLevel)
            );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The nose wall's settled light in <see cref="Cabin"/> with the far lamps off from the first frame, at noise seed
    /// <paramref name="seed"/>: the mean of the last 32 of <see cref="FarSwitchSettling"/> frames.
    /// </summary>
    private static float FarSwitchDarkLevel(int seed)
    {
        VulkanRenderer renderer = Headless(seed);
        try
        {
            FarSwitch cabin = FarSwitchCabin(renderer);
            cabin.Turn(on: false);
            Film(renderer: renderer, scene: cabin.Scene, frames: FarSwitchSettling - 32);
            float sum = 0;
            for (int frame = 0; frame < 32; frame++)
            {
                Film(renderer: renderer, scene: cabin.Scene, frames: 1);
                sum += NoseWall(renderer.ReadHdr());
            }
            return sum / 32;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The closed <see cref="Cabin"/> and the switch of its lamps <see cref="FarLampDistance"/> m and more from the eye:
    /// off, a lamp shines with power 0 and its panel is black.
    /// </summary>
    private sealed class FarSwitch(
        RenderSnapshot scene,
        RenderLight[] lit,
        RenderLight[] dark,
        RenderInstance[] litPanels,
        RenderInstance[] darkPanels
    )
    {
        public RenderSnapshot Scene { get; } = scene;

        /// <summary>Turns the far lamps on or off for the next frames.</summary>
        public void Turn(bool on)
        {
            Scene.Instances.Clear();
            Scene.Instances.AddRange(on ? litPanels : darkPanels);
            Scene.Lights.Clear();
            Scene.Lights.AddRange(on ? lit : dark);
        }
    }

    private static FarSwitch FarSwitchCabin(VulkanRenderer renderer)
    {
        RenderSnapshot scene = Cabin(renderer: renderer, window: false);
        RectRenderLight[] lamps = [.. scene.Lights.Select(Lamp)];
        HashSet<uint> far =
        [
            .. lamps.Where(l => CabinEye.Z - l.Position.Z >= FarLampDistance).Select(l => l.EntityIndex),
        ];
        MaterialId black = renderer.CreateMaterial(
            new(BaseColor: new(x: 0, y: 0, z: 0, w: 1), Roughness: 1, Reflectance: 0, Emissive: Vector3.Zero)
        );
        return new FarSwitch(
            scene: scene,
            lit: [.. lamps.Select(l => (RenderLight)l)],
            dark: [.. lamps.Select(l => (RenderLight)(far.Contains(l.EntityIndex) ? l with { Power = 0 } : l))],
            litPanels: [.. scene.Instances],
            darkPanels: [.. scene.Instances.Select(i => far.Contains(i.EntityIndex) ? i with { Material = black } : i)]
        );
    }

    /// <summary>The mean luminance of the nose wall of <see cref="Cabin"/>, 3 pixels in from its edges.</summary>
    private static float NoseWall(float[] hdr)
    {
        Vector2 low = Gpu.Project(point: CabinNose(-1, -1) - CabinEye, width: Width, height: Height);
        Vector2 high = Gpu.Project(point: CabinNose(1, 1) - CabinEye, width: Width, height: Height);
        return Patch(hdr, rows: ((int)high.Y + 3, (int)low.Y - 3), columns: [((int)low.X + 3, (int)high.X - 3)]);
    }

    /// <summary>
    /// The frames from the switch at <paramref name="at"/> to the first that lies within 10% of the change from
    /// <paramref name="before"/> to <paramref name="after"/>, or <see cref="FarSwitchSpacing"/> if none does before the
    /// next switch.
    /// </summary>
    private static int SettleTo(float[] series, int at, float before, float after)
    {
        for (int frame = at; frame < at + FarSwitchSpacing; frame++)
            if (MathF.Abs(series[frame] - after) <= (1 - SettledShare) * MathF.Abs(after - before))
                return frame - at;
        return FarSwitchSpacing;
    }

    /// <summary>A light of <see cref="Cabin"/>, all of which are rectangle lights.</summary>
    private static RectRenderLight Lamp(RenderLight light) =>
        light.TryGetValue(out RectRenderLight lamp) ? lamp : throw new InvalidOperationException("not a lamp");

    /// <summary>
    /// The frames from the switch at <paramref name="at"/> to the first that lies within 10% of the change of its
    /// end, or <see cref="SwitchSpacing"/> if none does.
    /// </summary>
    private static int Settle(float[] series, int at)
    {
        float before = series[(at - 16)..at].Average();
        float after = series[(at + SwitchSpacing - 32)..(at + SwitchSpacing)].Average();
        for (int frame = at; frame < at + SwitchSpacing; frame++)
            if (MathF.Abs(series[frame] - after) <= (1 - SettledShare) * MathF.Abs(after - before))
                return frame - at;
        return SwitchSpacing;
    }

    private static VulkanRenderer Headless(int seed) =>
        Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenProbes: true,
            noiseSeed: (uint)seed
        );

    /// <summary>
    /// The mean luminance of the floor 4.2 m to 5.7 m ahead of the eye in <see cref="Hallway"/>: rows 110 to 150 below
    /// the centre, ±100 columns.
    /// </summary>
    private static float NearFloor(float[] hdr) =>
        Patch(hdr, rows: (Height / 2 + 110, Height / 2 + 150), columns: [(Width / 2 - 100, Width / 2 + 100)]);

    /// <summary>
    /// The mean luminance of the pixels of <paramref name="rows"/> and <paramref name="columns"/> in
    /// <paramref name="hdr"/>.
    /// </summary>
    private static float Patch(float[] hdr, (int From, int To) rows, (int From, int To)[] columns)
    {
        double sum = 0;
        int count = 0;
        for (int y = rows.From; y < rows.To; y++)
            foreach ((int from, int to) in columns)
                for (int x = from; x < to; x++)
                {
                    int at = (y * Width + x) * 4;
                    sum += Vector3.Dot(new(hdr[at], hdr[at + 1], hdr[at + 2]), Luma);
                    count++;
                }
        return (float)(sum / count);
    }

    /// <summary>
    /// The Savitzky-Golay quadratic smooth of <see cref="SmoothFrames"/> frames, at the frames whose whole window lies
    /// in <paramref name="series"/>.
    /// </summary>
    private static float[] Smooth(float[] series)
    {
        const int half = SmoothFrames / 2;
        double m = half;
        double[] weights =
        [
            .. Enumerable
                .Range(-half, SmoothFrames)
                .Select(k => 3 * (3 * m * m + 3 * m - 1 - 5.0 * k * k) / ((4 * m * m - 1) * (2 * m + 3))),
        ];
        return
        [
            .. Enumerable
                .Range(half, series.Length - 2 * half)
                .Select(t => (float)weights.Select((w, i) => w * series[t - half + i]).Sum()),
        ];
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

    /// <summary>A corner of the nose wall's inner face in <see cref="Cabin"/>: x and y at −1 or 1.</summary>
    private static Vector3 CabinNose(int x, int y) => new(x * CabinHalf.X, y * CabinHalf.Y, -CabinHalf.Z);

    /// <summary>
    /// A closed cabin modeled on the orbit's: 19 m wide, 7 m high and 59 m long inside, with walls of albedo 0.7, five
    /// downward rectangle lights of 10 W and 1.2 m square under the roof 12 m apart, and the eye 1.65 m above the floor
    /// and 1.5 m from the aft wall, looking at the nose. With <paramref name="window"/>, the starboard wall has an
    /// opening 15 m long and 3.5 m high near the eye, and a glowing wall 20 km square stands 1 km beyond it.
    /// </summary>
    private static RenderSnapshot Cabin(VulkanRenderer renderer, bool window)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId wall = renderer.CreateMaterial(
            new(BaseColor: new(x: 0.7f, y: 0.7f, z: 0.7f, w: 1), Roughness: 1, Reflectance: 0, Emissive: Vector3.Zero)
        );
        MaterialId far = renderer.CreateMaterial(
            new(BaseColor: new(x: 0.8f, y: 0.8f, z: 0.8f, w: 1), Roughness: 1, Reflectance: 0, Emissive: new(0.5f))
        );
        const float lampSide = 1.2f,
            lampPower = 10;
        float glow = (float)(LightUnits.RectIntensity(lampPower) / (lampSide * lampSide));
        MaterialId lamp = renderer.CreateMaterial(
            new(BaseColor: new(x: 0, y: 0, z: 0, w: 1), Roughness: 1, Reflectance: 0, Emissive: new(glow))
        );
        RenderSnapshot scene = Gpu.DarkSnapshot();
        Vector3 inner0 = -CabinHalf,
            inner1 = CabinHalf;
        Vector3 outer0 = inner0 - new Vector3(0.2f),
            outer1 = inner1 + new Vector3(0.2f);
        uint entity = 10;
        void Slab(Vector3 min, Vector3 max, MaterialId material) =>
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: material,
                    position: (min + max) / 2,
                    scale: max - min,
                    chainDepth: TestChains.CamerasFrame,
                    flags: RenderFlags.CastsShadow,
                    entity: entity++
                )
            );
        Slab(outer0, outer1 with { X = inner0.X }, wall);
        if (window)
        {
            Vector3 low = new(inner1.X, -1, 10),
                high = new(outer1.X, 2.5f, 25);
            Slab(outer0 with { X = inner1.X }, outer1 with { Y = low.Y }, wall);
            Slab(outer0 with { X = inner1.X, Y = high.Y }, outer1, wall);
            Slab(new(inner1.X, low.Y, outer0.Z), new(outer1.X, high.Y, low.Z), wall);
            Slab(new(inner1.X, low.Y, high.Z), new(outer1.X, high.Y, outer1.Z), wall);
            Slab(new(1000, -10000, -10000), new(1001, 10000, 10000), far);
        }
        else
            Slab(outer0 with { X = inner1.X }, outer1, wall);
        Slab(outer0, outer1 with { Y = inner0.Y }, wall);
        Slab(outer0 with { Y = inner1.Y }, outer1, wall);
        Slab(outer0, outer1 with { Z = inner0.Z }, wall);
        Slab(outer0 with { Z = inner1.Z }, outer1, wall);
        var down = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2);
        for (int i = -2; i <= 2; i++)
        {
            Vector3 at = new(0, inner1.Y - 0.1f, 12 * i);
            Slab(
                at - new Vector3(lampSide / 2, 0, lampSide / 2),
                at + new Vector3(lampSide / 2, 0.1f, lampSide / 2),
                lamp
            );
            scene.Lights.Add(
                new RectRenderLight(
                    EntityIndex: entity - 1,
                    EntityGeneration: 0,
                    Position: at,
                    PreviousPosition: at,
                    Rotation: down,
                    PreviousRotation: down,
                    Color: Vector3.One,
                    Power: lampPower,
                    Width: lampSide,
                    Height: lampSide,
                    CastsShadow: false,
                    ChainDepth: TestChains.CamerasFrame
                )
            );
        }
        scene.Camera.Position = CabinEye;
        scene.Camera.PreviousPosition = CabinEye;
        scene.Camera.Rotation = Quaternion.Identity;
        scene.Camera.PreviousRotation = Quaternion.Identity;
        return scene;
    }

    /// <summary>
    /// A closed hallway 6 m wide, 4 m high and 81 m long, of walls 10 cm thick and albedo 0.8, with the camera at its
    /// near end 1 m from the end wall, looking along it. A glowing lamp panel 1 m square hangs under the ceiling every
    /// 8 m. The panels light the hallway through the probes and the cache alone, so the later bounces that the cache
    /// carries are a large share of the floor's light.
    /// </summary>
    private static RenderSnapshot Hallway(VulkanRenderer renderer)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId wall = renderer.CreateMaterial(
            new(BaseColor: new(x: 0.8f, y: 0.8f, z: 0.8f, w: 1), Roughness: 1, Reflectance: 0, Emissive: Vector3.Zero)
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
        void Slab(Vector3 min, Vector3 max, MaterialId material) =>
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: material,
                    position: (min + max) / 2,
                    scale: max - min,
                    chainDepth: TestChains.CamerasFrame,
                    flags: RenderFlags.CastsShadow,
                    entity: entity++
                )
            );
        Slab(outer0, outer1 with { X = inner0.X }, wall);
        Slab(outer0 with { X = inner1.X }, outer1, wall);
        Slab(outer0, outer1 with { Y = inner0.Y }, wall);
        Slab(outer0 with { Y = inner1.Y }, outer1, wall);
        Slab(outer0, outer1 with { Z = inner0.Z }, wall);
        Slab(outer0 with { Z = inner1.Z }, outer1, wall);
        entity = FirstLamp;
        for (float z = -4; z > inner0.Z; z -= 8)
            Slab(new(-0.5f, inner1.Y - 0.05f, z - 0.5f), new(0.5f, inner1.Y, z + 0.5f), lamp);
        scene.Camera.Position = Vector3.Zero;
        scene.Camera.PreviousPosition = Vector3.Zero;
        scene.Camera.Rotation = Quaternion.Identity;
        scene.Camera.PreviousRotation = Quaternion.Identity;
        return scene;
    }
}
