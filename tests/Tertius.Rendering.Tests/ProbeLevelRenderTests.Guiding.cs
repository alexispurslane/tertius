using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The guide of issue #243 in the room with one opening. Nothing in the scene marks the opening: it is a gap between four
/// pieces of a wall, and the glow outside is an emissive floor. So what the guide knows, it learned from the rays.
/// </summary>
public sealed partial class ProbeLevelRenderTests
{
    /// <summary>
    /// After the probes settle, the cache cells of the ceiling above the camera aim their guide at the opening: every
    /// lobe that holds a tenth of the cell's weight points within 15° of the opening's center, and its mean resultant
    /// length, which grows as the light comes from a narrower cone, is over a half. Only the cells that hold a probe
    /// learn: the probes stand about 0.4 m apart here, and the cells are 0.125 m wide.
    /// </summary>
    [Fact]
    public void UnderAnOpeningTheCeilingsGuideLearnsTheOpeningsDirectionFromTheRaysAlone()
    {
        (Vector3 Place, Vector3[] Aims)[] ceiling = CeilingAims(both: false);
        ceiling.Should().NotBeEmpty("the probes on the ceiling above the camera teach the guides of their cells");
        foreach ((Vector3 place, Vector3[] aims) in ceiling)
        foreach (Vector3 aim in aims)
            Degrees(aim, OpeningCenter - place)
                .Should()
                .BeLessThan(15, $"a lobe of the cell at {place} points at the opening");
    }

    /// <summary>
    /// With an opening in each of two opposite walls, the light comes to the ceiling from two opposite sides. One lobe
    /// would point between them, at the floor. The lobes of the quarters of the hemisphere point at both openings: every
    /// lobe that holds a tenth of the cell's weight points within 15° of one of them, and 9 cells in 10 have a lobe at
    /// each. The rest learned from a single frame: a probe moves to another pixel of its tile in each frame, so it may
    /// teach a cell once, and one frame's rays can find one opening alone.
    /// </summary>
    [Fact]
    public void UnderTwoOppositeOpeningsTheCeilingsGuideLearnsBothDirections()
    {
        Vector3 mirror = OpeningCenter with { X = -OpeningCenter.X };
        (Vector3 Place, Vector3[] Aims)[] ceiling = CeilingAims(both: true);
        ceiling.Should().NotBeEmpty("the probes on the ceiling above the camera teach the guides of their cells");
        int both = 0;
        foreach ((Vector3 place, Vector3[] aims) in ceiling)
        {
            float[] near = [.. aims.Select(a => Degrees(a, OpeningCenter - place))];
            float[] far = [.. aims.Select(a => Degrees(a, mirror - place))];
            near.Zip(far, Math.Min)
                .Should()
                .OnlyContain(d => d < 15, $"every lobe of the cell at {place} points at an opening");
            if (near.Min() < 15 && far.Min() < 15)
                both++;
        }
        both.Should()
            .BeGreaterThanOrEqualTo(
                (int)(0.9 * ceiling.Length),
                $"{both} of {ceiling.Length} cells aim at both openings"
            );
    }

    /// <summary>The two openings: guided rays quiet the ceiling's flicker as they do under one opening.</summary>
    [Fact]
    public void UnderTwoOppositeOpeningsGuidedRaysQuietTheFlickerOfTheCeiling()
    {
        double guided = CeilingFlicker(reach: 2, guiding: true, both: true);
        double plain = CeilingFlicker(reach: 2, guiding: false, both: true);
        guided
            .Should()
            .BeLessThan(
                0.7 * plain,
                $"the patch's light changes by {guided:P1} with guided rays and {plain:P1} with plain rays"
            );
    }

    /// <summary>
    /// The cells of the ceiling within 0.5 m of the point above the camera that have learned, after 60 frames: each
    /// cell's place in the room, and the mean directions of its lobes that hold a tenth of its weight or more, each with
    /// a mean resultant length over a half.
    /// </summary>
    private static (Vector3 Place, Vector3[] Aims)[] CeilingAims(bool both)
    {
        Vector3 eye = CeilingPoint with { Y = RoomLow.Y + 0.1f };
        (Vector3 Place, Vector4[] Lobes)[] guides = WithRenderer(renderer =>
        {
            renderer.ScreenProbeCacheBounces = false;
            RenderSnapshot scene = RoomWithAnOpening(renderer: renderer, both: both);
            LookUp(scene: scene, at: eye);
            PatchMeans(renderer: renderer, scene: scene, settle: 60, frames: 1);
            return renderer.ReadScreenProbeCacheCells().Select(c => (c.Place, c.Lobes)).ToArray();
        });
        List<(Vector3 Place, Vector3[] Aims)> ceiling = [];
        foreach ((Vector3 place, Vector4[] lobes) in guides)
        {
            Vector3 room = place + eye;
            float weight = lobes.Sum(l => l.W);
            if (
                weight <= 0
                || MathF.Abs(room.Y - RoomHigh.Y) > 0.05f
                || MathF.Abs(room.X - CeilingPoint.X) > 0.5f
                || MathF.Abs(room.Z - CeilingPoint.Z) > 0.5f
            )
                continue;
            Vector4[] held = [.. lobes.Where(l => l.W >= 0.1f * weight)];
            foreach (Vector4 lobe in held)
                (new Vector3(lobe.X, lobe.Y, lobe.Z).Length() / lobe.W)
                    .Should()
                    .BeGreaterThan(0.5f, $"a lobe of the cell at {room} has learned a narrow cone");
            ceiling.Add((Place: room, Aims: [.. held.Select(l => new Vector3(l.X, l.Y, l.Z))]));
        }
        return [.. ceiling];
    }

    /// <summary>The angle between two directions, in degrees.</summary>
    private static float Degrees(Vector3 a, Vector3 b) =>
        MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1, 1)) * 180 / MathF.PI;

    /// <summary>
    /// The same ceiling under the opening, read in each frame. Half of the rays aim where the guide learned the light,
    /// so more of them pass the opening, and the patch's light changes less from frame to frame than with plain rays.
    /// </summary>
    [Fact]
    public void UnderAnOpeningGuidedRaysQuietTheFlickerOfTheCeiling()
    {
        double guided = CeilingFlicker(reach: 2, guiding: true);
        double plain = CeilingFlicker(reach: 2, guiding: false);
        guided
            .Should()
            .BeLessThan(
                0.7 * plain,
                $"the patch's light changes by {guided:P1} with guided rays and {plain:P1} with plain rays"
            );
    }

    /// <summary>
    /// Guided and plain rays bring the ceiling one level: the balance heuristic weighs every ray by the density of both
    /// kinds, so the mean does not depend on where the guide aims.
    /// </summary>
    [Fact]
    public void UnderAnOpeningGuidedRaysGiveTheCeilingTheLevelOfPlainRays()
    {
        double guided = CeilingUnderTheOpening(steering: true, guiding: true);
        double plain = CeilingUnderTheOpening(steering: false, guiding: false);
        (guided / plain).Should().BeApproximately(1, 0.02, $"guided rays read {guided:F4} and plain rays {plain:F4}");
    }

    /// <summary>
    /// With the cache's bounces on, the cache cells of the ceiling learn the opening's direction from the probes that
    /// stand in them, and their own update rays aim there too. The balance heuristic over the cosine rays and the aimed
    /// rays keeps their irradiance at the level of plain cosine rays, so the guide changes only the noise of the cache.
    /// </summary>
    [Fact]
    public void UnderAnOpeningTheCeilingsCacheCellsTakeTheLevelOfPlainRaysWithTheGuide()
    {
        double guided = CeilingCacheLight(guiding: true);
        double plain = CeilingCacheLight(guiding: false);
        (guided / plain)
            .Should()
            .BeApproximately(1, 0.03, $"guided cache rays read {guided:F4} and plain rays {plain:F4}");
    }

    /// <summary>
    /// The mean luminance of the irradiance of the ceiling's cache cells within 0.5 m of the point above the camera, over
    /// <see cref="CacheReads"/> reads 10 frames apart after 40 frames, with the cache's bounces on.
    /// </summary>
    private static double CeilingCacheLight(bool guiding)
    {
        Vector3 eye = CeilingPoint with { Y = RoomLow.Y + 0.1f };
        return WithRenderer(renderer =>
        {
            renderer.ScreenProbeGuiding = guiding;
            RenderSnapshot scene = RoomWithAnOpening(renderer);
            LookUp(scene: scene, at: eye);
            PatchMeans(renderer: renderer, scene: scene, settle: 30, frames: 1);
            List<double> lights = [];
            for (int read = 0; read < CacheReads; read++)
            {
                PatchMeans(renderer: renderer, scene: scene, settle: 9, frames: 1);
                foreach ((Vector3 place, _, Vector3 light) in renderer.ReadScreenProbeCacheCells())
                {
                    Vector3 room = place + eye;
                    if (
                        MathF.Abs(room.Y - RoomHigh.Y) <= 0.05f
                        && MathF.Abs(room.X - CeilingPoint.X) <= 0.5f
                        && MathF.Abs(room.Z - CeilingPoint.Z) <= 0.5f
                    )
                        lights.Add(Vector3.Dot(light, new(0.2126f, 0.7152f, 0.0722f)));
                }
            }
            lights.Should().NotBeEmpty("the probes on the ceiling make its cache cells");
            return lights.Average();
        });
    }

    /// <summary>The reads of the cache's cells that <see cref="CeilingCacheLight"/> averages.</summary>
    private const int CacheReads = 8;

    /// <summary>
    /// The opening closes after the guide has learned it. With no other light in the room, the ceiling must go dark: its
    /// light falls under 2% of the open level within <see cref="FramesToDarken"/> frames and stays there. A guide that
    /// still aims at the closed opening wastes rays, but the weights keep the mean right, so no light lasts.
    /// </summary>
    [Fact]
    public void WhenTheOpeningClosesTheCeilingDarkensWithinAFewFramesAndStaysDark()
    {
        double[] after = WithRenderer<double[]>(renderer =>
        {
            renderer.ScreenProbeCacheBounces = false;
            RenderSnapshot scene = RoomWithAnOpening(renderer);
            LookUp(scene: scene, at: CeilingPoint with { Y = RoomLow.Y + 0.1f });
            double open = PatchMeans(renderer: renderer, scene: scene, settle: 60, frames: 20).Average();
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: white,
                    min: new(RoomHigh.X, OpeningCenter.Y - OpeningHalfY, OpeningCenter.Z - OpeningHalfZ),
                    max: new(RoomHigh.X + Wall, OpeningCenter.Y + OpeningHalfY, OpeningCenter.Z + OpeningHalfZ),
                    entity: 100
                )
            );
            return [.. PatchMeans(renderer: renderer, scene: scene, settle: 0, frames: 60).Select(m => m / open)];
        });
        int dark = Array.FindIndex(after, share => share < 0.02);
        dark.Should()
            .BeInRange(0, FramesToDarken, $"the ceiling fell to {after.Min():P2} of its open level at the least");
        after.AsSpan(dark).ToArray().Max().Should().BeLessThan(0.02, "no light of the closed opening lasts");
    }

    /// <summary>The most frames that the ceiling may take to go dark after the opening closes.</summary>
    private const int FramesToDarken = 20;
}
