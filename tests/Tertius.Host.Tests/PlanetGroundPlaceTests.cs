using System.Globalization;
using System.Numerics;
using System.Text;
using Tertius.Rendering;
using Tertius.Simulation;
using static Tertius.Host.Tests.HostTesting;

namespace Tertius.Host.Tests;

/// <summary>
/// The ground of a body of Earth's size keeps its world place when the camera moves a little near it (#97). The ground is
/// a mesh whose vertices lie about 6,371 km from its origin, as the demo's globe's do: a flat square at the body's surface,
/// or the demo's globe itself, a sphere of 256 segments and 128 rings, both drawn by an entity at the root frame's origin.
/// A camera looks down from 10 m above the surface, at the pole of the body or at a site off the axes, where all three
/// components of the ground's place are millions of meters. Each render reads the distance target at the middle pixel and
/// compares the ground's place there with the point where the pixel's ray meets the mesh's triangles, in doubles. The
/// ground keeps its place when that gap stays the same, to 0.1 mm, whatever the move of the camera.
/// </summary>
public sealed class PlanetGroundPlaceTests
{
    private const double R = 6.371e6;

    /// <summary>The ground's top in the mesh: R − 1 m, as the demo's globe's.</summary>
    private const double GroundTop = R - 1;

    /// <summary>The camera's height above <see cref="GroundTop"/>, in m.</summary>
    private const double Height = 10;

    private const int Size = 64;

    /// <summary>The most that the ground's place may move when the camera moves, in m: 0.1 mm (#97, "Expected").</summary>
    private const double MostShift = 1e-4;

    /// <summary>
    /// The most that <paramref name="ground"/> at <paramref name="site"/> may move, in m: <see cref="MostShift"/>, but
    /// 0.5 mm for the globe off the axes. The globe's triangles are 156 km wide, and off the axes the eye lies inside one,
    /// with its corners about 100 km away. The vertex stage adds a corner's place, rounded to float at 100 km (half a step
    /// is 3.9 mm), to the translation, so a corner's place relative to the eye rounds anew as the eye moves. The ground
    /// under the eye moved by 0.13 mm for a move of 0.5 m and by 0.35 mm between the anchors of two eyes 4.1 km apart. 0.5 mm at 10 m is a tenth of a
    /// pixel of a 1920-pixel image with a field of view of 60 degrees. Only a finer mesh near the eye removes it.
    /// </summary>
    private static double MostShiftOf(string site, string ground) =>
        site != "pole" && ground == "globe" ? 5e-4 : MostShift;

    /// <summary>The site's up: the pole of the body, or a direction off the axes.</summary>
    public static TheoryData<string> Sites => ["pole", "off the axes"];

    /// <summary>The ground meshes.</summary>
    public static TheoryData<string, string> SitesAndGrounds =>
        new()
        {
            { "pole", "square" },
            { "off the axes", "square" },
            { "pole", "globe" },
            { "off the axes", "globe" },
        };

    /// <summary>
    /// The turn that takes the body's +Y to the site's up: the identity at the pole, and a turn to the unit vector
    /// (2, 3, 6) / 7 off the axes.
    /// </summary>
    private static DQuaternion SiteTurn(string site) =>
        site switch
        {
            "pole" => DQuaternion.Identity,
            _ => FromTo(Double3.UnitY, new Double3(2, 3, 6) / 7),
        };

    private static DQuaternion FromTo(Double3 from, Double3 to)
    {
        var axis = Double3.Cross(from, to);
        return DQuaternion.FromAxisAngle(axis.Normalized(), Math.Acos(Double3.Dot(from, to)));
    }

    /// <summary>
    /// A flat square <paramref name="halfSize"/> m from its middle to each side, tangent to the body at the site, its top at
    /// <see cref="GroundTop"/>: <see cref="Primitives.Plane"/> turned to the site and moved out, in doubles, then cast.
    /// </summary>
    private static MeshData Square(string site, float halfSize)
    {
        DQuaternion turn = SiteTurn(site);
        Double3 middle = turn.Rotate(Double3.UnitY) * GroundTop;
        MeshData plane = Primitives.Plane(halfSize);
        foreach (ref Vertex vertex in plane.Vertices.AsSpan())
        {
            vertex.Position = (middle + turn.Rotate((Double3)vertex.Position)).ToVector3();
            vertex.Normal = turn.Rotate(vertex.Normal);
        }
        return plane;
    }

    private static MeshData Ground(string site, string ground) =>
        ground == "square" ? Square(site, 100) : Primitives.Sphere((float)GroundTop, 256, 128);

    /// <summary>The camera's place at the site, <see cref="Height"/> above the ground's top, moved by <paramref name="move"/> in the site's axes.</summary>
    private static Double3 EyeAt(string site, Double3 move)
    {
        DQuaternion turn = SiteTurn(site);
        return turn.Rotate(Double3.UnitY * (GroundTop + Height) + move);
    }

    /// <summary>A camera that looks along the site's down, with the site's −Z up in the picture, tilted by <paramref name="pitch"/> toward the horizon.</summary>
    private static DQuaternion LookDown(string site, double pitch = 0) =>
        SiteTurn(site) * DQuaternion.FromAxisAngle(Double3.UnitX, -Math.PI / 2 + pitch);

    /// <summary>
    /// How far along the unit ray from <paramref name="eye"/> the ray first meets a triangle of <paramref name="ground"/>,
    /// in doubles from the mesh's float vertices, or null when it meets none.
    /// </summary>
    private static double? MeetsGround(MeshData ground, Double3 eye, Double3 ray)
    {
        double? nearest = null;
        uint[] indices = ground.Indices;
        for (int i = 0; i < indices.Length; i += 3)
        {
            Double3 a = ground.Vertices[indices[i]].Position;
            Double3 b = ground.Vertices[indices[i + 1]].Position;
            Double3 c = ground.Vertices[indices[i + 2]].Position;
            // Möller and Trumbore, both sides.
            Double3 ab = b - a,
                ac = c - a;
            var p = Double3.Cross(ray, ac);
            double det = Double3.Dot(ab, p);
            if (Math.Abs(det) < 1e-30)
                continue;
            Double3 s = eye - a;
            double u = Double3.Dot(s, p) / det;
            if (u is < 0 or > 1)
                continue;
            var q = Double3.Cross(s, ab);
            double v = Double3.Dot(ray, q) / det;
            if (v < 0 || u + v > 1)
                continue;
            double t = Double3.Dot(ac, q) / det;
            if (t > 0 && (nearest is not { } n || t < n))
                nearest = t;
        }
        return nearest;
    }

    /// <summary>One drawn frame's reading at a pixel: the ray through it, in world axes, and the distance target there.</summary>
    private readonly record struct Reading(Double3 Ray, double Distance);

    /// <summary>The ray through pixel (x, y) of the last drawn frame, unit length, in the axes of the camera's frame.</summary>
    private static Double3 RayThrough(VulkanRenderer renderer, int x, int y)
    {
        Vector3 ray = renderer.LastScene.Camera.ViewRayThrough(new(x + 0.5f, y + 0.5f));
        return ((Double3)ray).Normalized();
    }

    /// <summary>
    /// How far the drawn ground at the middle pixel lies beyond the ground that the mesh's triangles give, for a camera at
    /// each of <paramref name="eyes"/>, looking down, rendered one after the other in one world and one renderer, and how
    /// many rebases the renderer had made after each render.
    /// </summary>
    private static (double[] Gaps, int[] Rebases) GroundGaps(string site, MeshData ground, IReadOnlyList<Double3> eyes)
    {
        using World world = NewWorld();
        VulkanRenderer renderer = GpuTesting.Headless(Size, Size);
        try
        {
            FrameHandle root = world.CreateRootFrame(new(FrameBounds.Sphere(1e8f)));
            SpawnGround(world: world, renderer: renderer, root: root, ground: ground);
            Entity[] cameras =
            [
                .. eyes.Select(eye =>
                    world.Spawn(
                        new()
                        {
                            Frame = root,
                            Pose = new(eye, LookDown(site)),
                            Render = new RenderData(),
                        }
                    )
                ),
            ];
            world.Camera = cameras[0];
            world.Tick();
            double[] gaps = new double[eyes.Count];
            int[] rebases = new int[eyes.Count];
            for (int i = 0; i < eyes.Count; i++)
            {
                world.Camera = cameras[i];
                world.PublishRenderSnapshot();
                renderer.Render(world.RenderSnapshots.AcquireLatest() ?? world.RenderSnapshots.ReadBuffer, alpha: 1);
                float[] distance = renderer.ReadDistance();
                int x = Size / 2,
                    y = Size / 2;
                Double3 ray = RayThrough(renderer, x, y);
                double meets =
                    MeetsGround(ground, eyes[i], ray)
                    ?? throw new InvalidOperationException("The ray misses the ground.");
                gaps[i] = distance[y * Size + x] - meets;
                rebases[i] = renderer.MeshRebases;
            }

            return (gaps, rebases);
        }
        finally
        {
            renderer.Dispose();
            renderer.ValidationMessages.Should().BeEmpty();
        }
    }

    private static void SpawnGround(
        World world,
        VulkanRenderer renderer,
        FrameHandle root,
        MeshData ground,
        RenderFlags flags = RenderFlags.Visible
    ) =>
        world.Spawn(
            new()
            {
                Frame = root,
                Pose = DPose.Identity,
                Render = new RenderData
                {
                    Mesh = renderer.CreateMesh(ground),
                    Material = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 0.38f, Reflectance: 0)),
                    BoundingRadius = (float)R,
                    Flags = flags,
                },
            }
        );

    [Theory]
    [MemberData(nameof(SitesAndGrounds))]
    public void TheGroundKeepsItsWorldPlaceWhenTheCameraMovesALittle(string site, string ground)
    {
        (string Name, Double3 Move)[] moves =
        [
            ("none", Double3.Zero),
            .. new[]
            {
                (Name: "east", Axis: Double3.UnitX),
                (Name: "up", Axis: Double3.UnitY),
                (Name: "south", Axis: Double3.UnitZ),
            }.SelectMany(axis =>
                new[] { 0.001, 0.01, 0.5 }.Select(step =>
                    (Name: $"{axis.Name} {step * 1000} mm", Move: axis.Axis * step)
                )
            ),
        ];
        double[] gaps = GroundGaps(site, Ground(site, ground), [.. moves.Select(m => EyeAt(site, m.Move))]).Gaps;

        string[] shifted =
        [
            .. moves
                .Select((m, i) => (m.Name, Shift: gaps[i] - gaps[0]))
                .Where(s => !(Math.Abs(s.Shift) <= MostShiftOf(site, ground)))
                .Select(s => string.Create(CultureInfo.InvariantCulture, $"{s.Name}: {s.Shift * 1000:F3} mm")),
        ];
        shifted
            .Should()
            .BeEmpty($"the {ground} at the {site} keeps its place to {MostShiftOf(site, ground) * 1000} mm");
    }

    [Theory]
    [MemberData(nameof(Sites))]
    public void ASlowRiseOfTheCameraKeepsTheGroundWhereItIs(string site)
    {
        double[] rises = [.. Enumerable.Range(0, 21).Select(i => i * 0.05)];
        double[] gaps = GroundGaps(
            site,
            Square(site, 100),
            [.. rises.Select(rise => EyeAt(site, Double3.UnitY * rise))]
        ).Gaps;

        var line = new StringBuilder();
        for (int i = 0; i < rises.Length; i++)
            line.Append(CultureInfo.InvariantCulture, $"{rises[i]:F2} m: {(gaps[i] - gaps[0]) * 1000:F3} mm; ");
        gaps.Should().OnlyContain(gap => Math.Abs(gap - gaps[0]) <= MostShift, line.ToString());
    }

    /// <summary>
    /// The pop of a rebase: the ground's place at one eye, drawn with the anchor of an eye 2,000 m away (no rebase) and
    /// with the anchor below the eye itself (a rebase as the eye arrives from 2,100 m away). The globe off the axes keeps
    /// the anchor of the eye 2,100 m away instead (<see cref="ArrivalRebases"/>), so there the test compares the anchors of
    /// two eyes 4.1 km apart.
    /// </summary>
    [Theory]
    [MemberData(nameof(SitesAndGrounds))]
    public void ARebaseMovesTheGroundByLessThanItsRounding(string site, string ground)
    {
        MeshData mesh = ground == "square" ? Square(site, 3000) : Primitives.Sphere((float)GroundTop, 256, 128);
        Double3 eye = EyeAt(site, Double3.Zero);
        (double[] keptGaps, int[] keptRebases) = GroundGaps(site, mesh, [EyeAt(site, Double3.UnitX * -2000), eye]);
        Double3 far = EyeAt(site, Double3.UnitX * 2100);
        (double[] rebasedGaps, int[] rebasedRebases) = GroundGaps(site, mesh, [far, far, far, far, eye]);

        keptRebases.Should().Equal([1, 1], "the first frame anchors the mesh, and the eye stays within reach of it");
        rebasedRebases
            .Should()
            .Equal(
                [1, 1, 1, 1, ArrivalRebases(site, ground) ? 2 : 1],
                "the first frame anchors the mesh, and the eye's arrival from 2,100 m rebases it where the eye is near the mesh"
            );
        double kept = keptGaps[^1];
        double rebased = rebasedGaps[^1];
        double pop = rebased - kept;
        Math.Abs(pop)
            .Should()
            .BeLessThanOrEqualTo(
                MostShiftOf(site, ground),
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"pop {pop * 1000:F3} mm (kept gap {kept * 1000:F3} mm, rebased gap {rebased * 1000:F3} mm)"
                )
            );
    }

    /// <summary>
    /// Whether the eye's arrival from 2,100 m rebases <paramref name="ground"/> at <paramref name="site"/>. It does where
    /// the eye lies 10 m above the mesh. Off the axes, the eye lies above the middle of one of the globe's triangles, 156 km
    /// wide, whose plane lies 246 m below the eye, so the reach there is 50 km (<see cref="GeometryStore.RebaseReach"/>).
    /// </summary>
    private static bool ArrivalRebases(string site, string ground) => site == "pole" || ground == "square";

    /// <summary>Runs <paramref name="act"/> on its entity in every tick.</summary>
    private sealed class EachTick(Action<Self> act) : IComponent
    {
        public int Priority => 0;

        public EventMask Wants => EventMask.Of<Tick>();

        public void Handle(Self self, scoped ref EventList events, scoped ref Outbox outbox) => act(self);
    }

    /// <summary>How far the camera flies along the ground in each tick of the flight, in m.</summary>
    private const double FlightStep = 40;

    /// <summary>How many ticks the flight takes: 2.4 km in all, past the 2,048 m at which the ground's mesh is rebased.</summary>
    private const int FlightTicks = 60;

    /// <summary>
    /// How far the ground's motion may differ from a control's, in image widths: a tenth of a pixel. The motion target
    /// holds half floats, whose step is 0.016 px at a motion of 16 to 32 px and 0.031 px past it. The 0.5 m steps of the
    /// ground's place on main move the motion by 0.27 px, and a lost history or a wrong anchor by whole pixels.
    /// </summary>
    private const double MotionTolerance = 0.1 / Size;

    /// <summary>The pixels whose motion the flight reads: three rows of the middle column, from the horizon toward the eye.</summary>
    private static readonly (int X, int Y)[] FlightPixels =
    [
        (Size / 2, Size / 2),
        (Size / 2, 3 * Size / 4),
        (Size / 2, Size - 4),
    ];

    /// <summary>
    /// The ground's motion through a rebase of its mesh. The camera flies 2.4 km along the ground at the site off the axes,
    /// 10 m up and 15 degrees below the horizon, past the distance at which the ground's mesh rebases. The ground is one
    /// long triangle under the flight (<see cref="Strip"/>), whose vertices lie about 6,371 km from its origin, so its mesh
    /// has an anchor. Each control flies the same path above the same triangle, both moved by a point of the site: the
    /// control's vertices are the triangle's float vertices less that point, in doubles. They lie within 2 km of the
    /// control's origin, so its mesh has no anchor. The runs draw the same frames with the same jitter, so their motion
    /// targets agree wherever the planet's ground keeps its place and its motion. In 2 of the 59 frames, a control moved by
    /// the site's middle left the motion of its neighboring frames by up to 0.16 px, while the planet's did not. In frame
    /// 56, four frames after the rebase, both controls moved that way, by 0.16 px and 0.06 px, with no anchor in either.
    /// So there are two controls, one moved by the middle and one by a point 600 m ahead of it, and each frame must match
    /// one of them.
    /// </summary>
    [Fact]
    public void TheGroundsMotionStaysTrueThroughARebaseOfItsMesh()
    {
        const string site = "off the axes";
        Double3 middle = SiteTurn(site).Rotate(Double3.UnitY) * GroundTop;
        Double3 ahead = SiteTurn(site).Rotate(-Double3.UnitZ);
        MeshData strip = Strip(site);
        Flight flight = Fly(site: site, ground: strip, shift: Double3.Zero, rays: false);
        (Vector2[] planet, int[] planetRebases) = (flight.Motions, flight.RebaseFrames);
        (Vector2[] Motions, int[] Rebases)[] controls =
        [
            .. new[] { middle, middle + ahead * 600 }.Select(origin =>
            {
                Flight control = Fly(site: site, ground: Moved(strip, -origin), shift: origin, rays: false);
                return (control.Motions, control.RebaseFrames);
            }),
        ];

        controls
            .Should()
            .OnlyContain(c => c.Rebases.Length == 0, "a control's triangle lies near its origin and has no anchor");
        planetRebases
            .Length.Should()
            .BeGreaterThan(1, "the flight passes the distance at which the ground's mesh is rebased");
        string[] wrong =
        [
            .. planet
                .Select((drawn, i) => (drawn, i))
                .Where(m => !controls.Any(c => Vector2.Distance(m.drawn, c.Motions[m.i]) <= MotionTolerance))
                .Select(m =>
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"frame {m.i / FlightPixels.Length + 1} pixel {FlightPixels[m.i % FlightPixels.Length]}: {m.drawn * Size} px, controls {string.Join(" and ", controls.Select(c => c.Motions[m.i] * Size))} px"
                    )
                ),
        ];
        string.Join("; ", wrong)
            .Should()
            .BeEmpty(
                $"the ground's motion matches a control's to a tenth of a pixel in every frame (rebases in frames {string.Join(", ", planetRebases)})"
            );
    }

    /// <summary>
    /// One long triangle at the site, its top at <see cref="GroundTop"/>, under the flight of
    /// <see cref="TheGroundsMotionStaysTrueThroughARebaseOfItsMesh"/>: 600 m wide at 1,350 m behind the site's middle and
    /// pointed 1,800 m ahead of it, in the site's axes, moved out in doubles and then cast. One triangle is flat whatever
    /// the rounding of its corners, where the two triangles of a square that are cast at 6,371 km meet at a crease.
    /// </summary>
    private static MeshData Strip(string site)
    {
        DQuaternion turn = SiteTurn(site);
        Double3 middle = turn.Rotate(Double3.UnitY) * GroundTop;
        Vertex Corner(double x, double z) =>
            new()
            {
                Position = (middle + turn.Rotate(new Double3(x, 0, z))).ToVector3(),
                Normal = turn.Rotate(Vector3.UnitY),
                Tangent = new(turn.Rotate(Vector3.UnitX), 1),
            };
        return new([Corner(x: -300, z: 1350), Corner(x: 300, z: 1350), Corner(x: 0, z: -1800)], [0, 1, 2]);
    }

    /// <summary>A copy of <paramref name="mesh"/> whose vertices are moved by <paramref name="move"/>, in doubles, then cast.</summary>
    private static MeshData Moved(MeshData mesh, Double3 move)
    {
        MeshData moved = mesh with { Vertices = [.. mesh.Vertices] };
        foreach (ref Vertex vertex in moved.Vertices.AsSpan())
            vertex.Position = ((Double3)vertex.Position + move).ToVector3();
        return moved;
    }

    /// <summary>
    /// What a flight read in each frame after its first.
    /// </summary>
    /// <param name="Motions">The motion target at each of <see cref="FlightPixels"/>, frame by frame.</param>
    /// <param name="RebaseFrames">The frames, counted from 0, in which the renderer rebased a mesh.</param>
    /// <param name="Hits">
    /// For a flight with rays, the hit distance of each cell of each screen probe, in m, frame by frame: NaN for a probe
    /// that no surface holds. Empty for a flight without rays.
    /// </param>
    /// <param name="Direct">
    /// For a flight with rays, the direct pass's diffuse light of each pixel, the mean of its RGB, frame by frame. Empty
    /// for a flight without rays.
    /// </param>
    /// <param name="LevelBuilds">How many bottom levels of static meshes the ray scene built in the flight.</param>
    /// <param name="LevelUpdates">How many times the ray scene updated a rebased mesh's bottom level in place.</param>
    private sealed record Flight(
        Vector2[] Motions,
        int[] RebaseFrames,
        float[][] Hits,
        float[][] Direct,
        int LevelBuilds,
        int LevelUpdates
    );

    /// <summary>What a flight changes in the renderer, beyond its ground and its path.</summary>
    /// <param name="RebuildLevels">The ray scene builds a new bottom level of a rebased mesh (<see cref="VulkanRenderer.RebuildRebasedRayLevels"/>).</param>
    /// <param name="Path">The eye's place in each tick, or null for the flight's path at the site.</param>
    private sealed record FlightSetup(bool RebuildLevels = false, Func<long, Double3>? Path = null);

    /// <summary>
    /// The direction toward the star of a flight with rays, in the site's axes: from the side of the flight's +X, 37 degrees
    /// above the horizon, so that the wall of <see cref="StripAndWall"/> shades the ground under the flight.
    /// </summary>
    private static readonly Double3 StarInSite = new(0.8, 0.6, 0);

    /// <summary>
    /// The flight over <paramref name="ground"/>, with the camera's path moved by −<paramref name="shift"/>, 2.4 km along
    /// the ground at <paramref name="site"/>, 10 m up and 15 degrees below the horizon. With <paramref name="rays"/>, the
    /// renderer runs the screen probes, and with them the ray scene, with their raw rays, and a star at
    /// <see cref="StarInSite"/> lights the ground and casts its shadows. <paramref name="setup"/> changes the renderer and
    /// the path.
    /// </summary>
    private static Flight Fly(string site, MeshData ground, Double3 shift, bool rays, FlightSetup? setup = null)
    {
        setup ??= new();
        DQuaternion look = LookDown(site, pitch: 75 * Math.PI / 180);
        Double3 start = EyeAt(site, Double3.Zero) - shift;
        Double3 ahead = FlightAhead(site);
        Func<long, Double3> EyeOf = setup.Path ?? (tick => start + ahead * (-1200 + FlightStep * tick));
        var star = (SiteTurn(site).Rotate(StarInSite).Normalized() * 1.5e11).ToVector3();

        using World world = NewWorld();
        VulkanRenderer renderer = rays
            ? GpuTesting.HeadlessWithScreenProbes(Size, Size)
            : GpuTesting.Headless(Size, Size);
        try
        {
            if (rays)
            {
                renderer.ScreenProbeFilterPasses = 0;
                renderer.ScreenProbeSteering = false;
                renderer.ScreenProbeGuiding = false;
                renderer.RebuildRebasedRayLevels = setup.RebuildLevels;
            }
            FrameHandle root = world.CreateRootFrame(new(FrameBounds.Sphere(1e8f)));
            SpawnGround(
                world: world,
                renderer: renderer,
                root: root,
                ground: ground,
                flags: rays ? RenderFlags.Visible | RenderFlags.CastsShadow : RenderFlags.Visible
            );
            world.Camera = world.Spawn(
                new()
                {
                    Frame = root,
                    Pose = new(EyeOf(0), look),
                    Render = new RenderData(),
                    Components = [new EachTick(self => self.SetTransform(new(EyeOf(self.Tick), look)))],
                }
            );
            var motions = new List<Vector2>();
            var rebaseFrames = new List<int>();
            var hits = new List<float[]>();
            var direct = new List<float[]>();
            int rebases = 0;
            for (int frame = 0; frame < FlightTicks; frame++)
            {
                world.Tick();
                world.PublishRenderSnapshot();
                RenderSnapshot snapshot = world.RenderSnapshots.AcquireLatest() ?? world.RenderSnapshots.ReadBuffer;
                if (rays)
                    snapshot.Lights.Add(Star(star));
                renderer.Render(snapshot, alpha: 1);
                if (renderer.MeshRebases > rebases)
                    rebaseFrames.Add(frame);
                rebases = renderer.MeshRebases;
                if (frame == 0)
                    continue;
                motions.AddRange(FlightMotions(renderer));
                if (!rays)
                    continue;
                hits.Add(ProbeHits(renderer));
                direct.Add(DirectLight(renderer));
            }

            return new(
                Motions: [.. motions],
                RebaseFrames: [.. rebaseFrames],
                Hits: [.. hits],
                Direct: [.. direct],
                LevelBuilds: renderer.RayLevelBuilds,
                LevelUpdates: renderer.RayLevelUpdates
            );
        }
        finally
        {
            renderer.Dispose();
            renderer.ValidationMessages.Should().BeEmpty();
        }
    }

    /// <summary>The direction of the flight at <paramref name="site"/>: the camera's forward, level with the site.</summary>
    private static Double3 FlightAhead(string site)
    {
        Double3 up = SiteTurn(site).Rotate(Double3.UnitY);
        Double3 ahead = LookDown(site, pitch: 75 * Math.PI / 180).Rotate(-Double3.UnitZ);
        return (ahead - up * Double3.Dot(ahead, up)).Normalized();
    }

    /// <summary>The motion target at <see cref="FlightPixels"/> in the last frame.</summary>
    private static IEnumerable<Vector2> FlightMotions(VulkanRenderer renderer)
    {
        float[] motion = renderer.ReadMotion();
        return FlightPixels.Select(p => 4 * (p.Y * Size + p.X)).Select(i => new Vector2(motion[i], motion[i + 1]));
    }

    /// <summary>The direct pass's diffuse light of each pixel of the last frame, the mean of its RGB.</summary>
    private static float[] DirectLight(VulkanRenderer renderer)
    {
        float[] light = renderer.ReadDirectDiffuse();
        return
        [
            .. Enumerable.Range(0, Size * Size).Select(p => (light[4 * p] + light[4 * p + 1] + light[4 * p + 2]) / 3),
        ];
    }

    /// <summary>
    /// A star in the direction of <paramref name="place"/> from the eye, which casts shadows and gives an irradiance of
    /// 3 W/m² at the eye, as the renderer tests' star does.
    /// </summary>
    private static PointRenderLight Star(Vector3 place)
    {
        double distance = place.Length();
        return new(
            EntityIndex: 1_000_000,
            EntityGeneration: 0,
            Position: place,
            PreviousPosition: place,
            Color: Vector3.One,
            Power: (float)(4 * Math.PI * distance * distance * 3),
            Radius: (float)(distance * Math.Sin(0.00467)),
            CastsShadow: true,
            ChainDepth: 0
        );
    }

    /// <summary>The hit distance of each cell of each screen probe of the last frame: NaN for a probe that no surface holds.</summary>
    private static float[] ProbeHits(VulkanRenderer renderer)
    {
        (float[] records, float[] cells) = renderer.ReadScreenProbes();
        float[] hits = new float[cells.Length / 4];
        for (int cell = 0; cell < hits.Length; cell++)
            hits[cell] = records[8 * (cell / 64) + 3] > 0 ? cells[4 * cell + 3] : float.NaN;
        return hits;
    }

    /// <summary>
    /// <see cref="Strip"/> with a wall beside the flight, 6 m to the flight's +X, along the whole strip, whose front faces
    /// the flight. It is 8 m high at the strip's wide end and 30 m at its point, so a ray scene that drew it moved along
    /// the flight, as from a bottom level built before a rebase, would show a wall of another height. Its corners are moved
    /// out in doubles and then cast, as the strip's are.
    /// </summary>
    private static MeshData StripAndWall(string site)
    {
        DQuaternion turn = SiteTurn(site);
        Double3 middle = turn.Rotate(Double3.UnitY) * GroundTop;
        MeshData strip = Strip(site);
        Vertex Corner(double y, double z) =>
            new()
            {
                Position = (middle + turn.Rotate(new Double3(6, y, z))).ToVector3(),
                Normal = turn.Rotate(-Vector3.UnitX),
                Tangent = new(turn.Rotate(Vector3.UnitZ), 1),
            };
        return new(
            [
                .. strip.Vertices,
                Corner(y: 0, z: 1350),
                Corner(y: 0, z: -1800),
                Corner(y: 30, z: -1800),
                Corner(y: 8, z: 1350),
            ],
            // Both sides, so that the star, on the far side, sees it in the shadow cascades whatever faces they cull.
            [.. strip.Indices, 3, 5, 4, 3, 6, 5, 3, 4, 5, 3, 5, 6]
        );
    }

    /// <summary>
    /// The probe rays of a frame that hit within 100 m, as a flight with rays sees the strip and the wall: how many, and
    /// their mean hit distance in m.
    /// </summary>
    private readonly record struct NearHits(int Count, double Mean)
    {
        public static NearHits Of(float[] hits)
        {
            float[] near = [.. hits.Where(hit => hit is > 0 and < 100)];
            return new(Count: near.Length, Mean: near.Length > 0 ? near.Average() : 0);
        }

        /// <summary>
        /// Whether these hits match <paramref name="control"/>'s: within 2 rays in count and 0.1 m in mean. Two controls
        /// of one flight matched each other so in 57 of its 59 frames, and so did the planet and a control in 56.
        /// </summary>
        public bool Matches(NearHits control) =>
            Math.Abs(Count - control.Count) <= 2 && Math.Abs(Mean - control.Mean) <= 0.1;

        public override string ToString() =>
            string.Create(CultureInfo.InvariantCulture, $"{Count} hits at {Mean:F2} m");
    }

    /// <summary>
    /// The ray scene and the star's shadows see the anchored ground where the view draws it, through a rebase (#97). The
    /// camera flies as in <see cref="TheGroundsMotionStaysTrueThroughARebaseOfItsMesh"/>, over the strip and a wall beside
    /// it (<see cref="StripAndWall"/>), and a star shades the ground under the flight behind the wall. Each frame is
    /// compared with the controls' frame: the same flight above the same mesh moved near the origin, where the mesh has no
    /// anchor. A ray scene or a cascade that drew the anchored mesh from its origin, or from the anchor of a bottom level
    /// built before the rebase, would lose the wall and its shadow.
    /// <para>
    /// The shadow cascades: the direct pass's diffuse light of at most 1% of the pixels may differ from a control's by
    /// more than 5% of the frame's brightest pixel. The planet stayed within 0.3%.
    /// </para>
    /// <para>
    /// The ray scene: the screen probes' rays that hit within 100 m, about 110 of the 1,024 rays of a frame. The rays of
    /// two runs do not pair up one by one: in one flight, the two controls gave different hit distances, over 1 cm apart,
    /// for up to half of the rays that hit. Their count and their mean hit distance agree (<see cref="NearHits.Matches"/>),
    /// except where a probe falls on the wall in one run and on the floor in the other. So in every frame the planet keeps
    /// at least 80% of a control's hits, and in at least 90% of the frames its hits match a control's. A lost wall or floor
    /// takes most of the hits away.
    /// </para>
    /// </summary>
    [Fact]
    public void TheRaySceneAndTheShadowsSeeTheGroundWhereTheViewDrawsItThroughARebase()
    {
        const string site = "off the axes";
        Flight planet = Fly(site: site, ground: StripAndWall(site), shift: Double3.Zero, rays: true);
        SeesTheGroundAsTheControlsDo(planet, WallControls(site));
    }

    /// <summary>
    /// A rebase updates the ground's bottom level in place instead of building a new one (#374), so a frame that rebases
    /// costs about as much as one that does not. Through the flight of
    /// <see cref="TheRaySceneAndTheShadowsSeeTheGroundWhereTheViewDrawsItThroughARebase"/>, the ray scene builds the
    /// ground's level once, in the first frame, after the arrival's rebase, and updates it once for each later rebase.
    /// </summary>
    [Fact]
    public void ARebaseUpdatesTheGroundsLevelInsteadOfBuildingANewOne()
    {
        const string site = "off the axes";
        Flight planet = Fly(site: site, ground: StripAndWall(site), shift: Double3.Zero, rays: true);
        int later = planet.RebaseFrames.Count(frame => frame > 0);

        later.Should().BeGreaterThan(0, "the flight passes the distance at which the ground's mesh is rebased");
        planet.LevelBuilds.Should().Be(1, "the ray scene builds the ground's level once");
        planet
            .LevelUpdates.Should()
            .Be(
                later,
                $"each rebase after the first frame updates the level (rebases in frames {string.Join(", ", planet.RebaseFrames)})"
            );
    }

    /// <summary>
    /// An updated level of the globe traces as a new level does, and it follows the anchor (#374). The camera flies over
    /// the globe's pole, where 256 triangles 156 km long meet, always 10 m above the triangle under it
    /// (<see cref="PoleFlightPath"/>). The first frame anchors the globe 2.2 km from the pole on one side. From the second
    /// frame on, the camera flies away from the pole on the other side, so the globe rebases in the second frame, to a point
    /// of another triangle, whose plane lies about 50 m from the old anchor. A level that kept the old anchor would draw
    /// that triangle about 50 m away. The globe rebases once more near the flight's end. One flight updates the level at
    /// each rebase. The control builds a new level at each rebase, as the ray scene did before. The screen probes' rays that
    /// hit the globe within 100 m must match the control's as
    /// <see cref="TheRaySceneAndTheShadowsSeeTheGroundWhereTheViewDrawsItThroughARebase"/>'s match its controls': in every
    /// frame the update keeps at least 80% of the control's hits, and in at least 90% of the frames its hits match.
    /// </summary>
    [Fact]
    public void AnUpdatedGlobeLevelTracesAsANewLevelDoes()
    {
        const string site = "pole";
        MeshData globe = Primitives.Sphere((float)GroundTop, 256, 128);
        Func<long, Double3> path = PoleFlightPath(globe);
        Flight updated = Fly(site: site, ground: globe, shift: Double3.Zero, rays: true, setup: new(Path: path));
        Flight rebuilt = Fly(
            site: site,
            ground: globe,
            shift: Double3.Zero,
            rays: true,
            setup: new(RebuildLevels: true, Path: path)
        );

        updated
            .RebaseFrames.Should()
            .Contain(
                1,
                "the camera's leap from one side of the pole to the other rebases the globe in the second frame"
            );
        updated
            .LevelUpdates.Should()
            .Be(
                updated.RebaseFrames.Length - 1,
                "the ray scene updates the globe's level at each rebase after the first frame"
            );
        rebuilt.LevelUpdates.Should().Be(0, "the control builds a new level at each rebase");
        HitsMatchTheControls(updated, [rebuilt], "the globe");
    }

    /// <summary>
    /// The eye's place in each tick of a flight over the pole of <paramref name="globe"/>, 10 m above the triangle under
    /// the eye, along a direction a quarter of a triangle's angle from the flight's direction at the pole, so that the path
    /// stays inside one triangle on each side of the pole. Tick 0 lies 2.2 km behind the pole, and tick t from 1 on lies
    /// 40 (t − 1) m ahead of it.
    /// </summary>
    private static Func<long, Double3> PoleFlightPath(MeshData globe)
    {
        Double3 up = Double3.UnitY;
        Double3 ahead = DQuaternion.FromAxisAngle(up, Math.PI / 256 / 2).Rotate(FlightAhead("pole"));
        Double3 EyeAbove(double along)
        {
            Double3 high = up * (GroundTop + 100) + ahead * along;
            double down =
                MeetsGround(globe, high, -up) ?? throw new InvalidOperationException("No ground under the eye.");
            return high - up * (down - Height);
        }
        Double3 start = EyeAbove(-2200);
        Double3[] eyes = [.. Enumerable.Range(1, FlightTicks + 1).Select(tick => EyeAbove(FlightStep * (tick - 1)))];
        return tick => tick == 0 ? start : eyes[Math.Min(tick, FlightTicks + 1) - 1];
    }

    /// <summary>
    /// The two controls of the flight over <see cref="StripAndWall"/> at <paramref name="site"/>: the same flight above the
    /// same mesh moved near the origin by the site's middle and by a point 600 m ahead of it, where the mesh has no anchor.
    /// </summary>
    private static Flight[] WallControls(string site)
    {
        Double3 middle = SiteTurn(site).Rotate(Double3.UnitY) * GroundTop;
        Double3 ahead = SiteTurn(site).Rotate(-Double3.UnitZ);
        MeshData ground = StripAndWall(site);
        return
        [
            .. new[] { middle, middle + ahead * 600 }.Select(origin =>
                Fly(site: site, ground: Moved(ground, -origin), shift: origin, rays: true)
            ),
        ];
    }

    /// <summary>
    /// The checks of <see cref="TheRaySceneAndTheShadowsSeeTheGroundWhereTheViewDrawsItThroughARebase"/>: the flight
    /// rebases, the wall shades the ground, and the direct light and the probes' hits of <paramref name="planet"/> match
    /// those of <paramref name="controls"/>.
    /// </summary>
    private static void SeesTheGroundAsTheControlsDo(Flight planet, Flight[] controls)
    {
        string rebases = $"rebases in frames {string.Join(", ", planet.RebaseFrames)}";

        planet
            .RebaseFrames.Length.Should()
            .BeGreaterThan(1, "the flight passes the distance at which the ground's mesh is rebased");
        planet
            .Direct.Should()
            .OnlyContain(
                frame => frame.Count(light => light < 0.05f * frame.Max()) > Size * Size / 10,
                "the wall shades a part of the ground in every frame"
            );

        string.Join("; ", ShadowFaults(planet, controls))
            .Should()
            .BeEmpty($"the direct light differs from a control's in at most 1% of the pixels ({rebases})");
        HitsMatchTheControls(planet, controls, "the wall and the floor");
    }

    /// <summary>
    /// The probes' hits of <paramref name="planet"/> match <paramref name="controls"/>': in every frame they keep at least
    /// 80% of a control's hits, and in at least 90% of the frames they match a control's (<see cref="NearHits.Matches"/>).
    /// </summary>
    private static void HitsMatchTheControls(Flight planet, Flight[] controls, string ground)
    {
        string rebases = $"rebases in frames {string.Join(", ", planet.RebaseFrames)}";
        (int Frame, NearHits Planet, NearHits[] Controls)[] hits = FrameHits(planet, controls);
        static string Line((int Frame, NearHits Planet, NearHits[] Controls) f) =>
            $"frame {f.Frame}: {f.Planet}, controls {string.Join(" and ", f.Controls)}";
        hits.Should()
            .OnlyContain(
                f => f.Controls.Any(c => f.Planet.Count >= 0.8 * c.Count),
                $"the ray scene keeps {ground} in every frame ({rebases}): {string.Join("; ", hits.Select(Line))}"
            );
        string[] unmatched = [.. hits.Where(f => !f.Controls.Any(f.Planet.Matches)).Select(Line)];
        unmatched
            .Length.Should()
            .BeLessThanOrEqualTo(
                hits.Length / 10,
                $"the ray scene's hits match a control's in at least 90% of the frames ({rebases}): {string.Join("; ", unmatched)}"
            );
    }

    /// <summary>The frames of <paramref name="planet"/> whose direct light differs from every control's in more than 1% of the pixels.</summary>
    private static string[] ShadowFaults(Flight planet, Flight[] controls) =>
        [
            .. Enumerable
                .Range(0, planet.Direct.Length)
                .Select(i => (Frame: i + 1, Share: controls.Min(c => DifferentLight(planet.Direct[i], c.Direct[i]))))
                .Where(f => f.Share > 0.01)
                .Select(f => string.Create(CultureInfo.InvariantCulture, $"frame {f.Frame}: {f.Share:P1}")),
        ];

    /// <summary>The near hits of the probe rays of <paramref name="planet"/> and of each control, frame by frame from 1.</summary>
    private static (int Frame, NearHits Planet, NearHits[] Controls)[] FrameHits(Flight planet, Flight[] controls) =>
        [
            .. Enumerable
                .Range(0, planet.Hits.Length)
                .Select(i =>
                    (
                        Frame: i + 1,
                        Planet: NearHits.Of(planet.Hits[i]),
                        Controls: controls.Select(c => NearHits.Of(c.Hits[i])).ToArray()
                    )
                ),
        ];

    /// <summary>
    /// The share of the pixels whose light in <paramref name="planet"/> differs from <paramref name="control"/>'s by more
    /// than 5% of the brightest pixel of <paramref name="planet"/>.
    /// </summary>
    private static double DifferentLight(float[] planet, float[] control)
    {
        float most = 0.05f * Math.Max(planet.Max(), 1e-6f);
        return planet.Zip(control).Count(p => Math.Abs(p.First - p.Second) > most) / (double)planet.Length;
    }
}
