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
    /// under the eye moved by 0.13 mm for a move of 0.5 m and by 0.35 mm at a rebase. 0.5 mm at 10 m is a tenth of a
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
    /// each of <paramref name="eyes"/>, looking down, rendered one after the other in one world and one renderer.
    /// </summary>
    private static double[] GroundGaps(string site, MeshData ground, IReadOnlyList<Double3> eyes)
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
            }

            return gaps;
        }
        finally
        {
            renderer.Dispose();
            renderer.ValidationMessages.Should().BeEmpty();
        }
    }

    private static void SpawnGround(World world, VulkanRenderer renderer, FrameHandle root, MeshData ground) =>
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
                    Flags = RenderFlags.Visible,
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
        double[] gaps = GroundGaps(site, Ground(site, ground), [.. moves.Select(m => EyeAt(site, m.Move))]);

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
        );

        var line = new StringBuilder();
        for (int i = 0; i < rises.Length; i++)
            line.Append(CultureInfo.InvariantCulture, $"{rises[i]:F2} m: {(gaps[i] - gaps[0]) * 1000:F3} mm; ");
        gaps.Should().OnlyContain(gap => Math.Abs(gap - gaps[0]) <= MostShift, line.ToString());
    }

    /// <summary>
    /// The pop of a rebase: the ground's place at one eye, drawn with the anchor of an eye 2,000 m away (no rebase) and
    /// with the anchor below the eye itself (a rebase as the eye arrives from 2,100 m away).
    /// </summary>
    [Theory]
    [MemberData(nameof(SitesAndGrounds))]
    public void ARebaseMovesTheGroundByLessThanItsRounding(string site, string ground)
    {
        MeshData mesh = ground == "square" ? Square(site, 3000) : Primitives.Sphere((float)GroundTop, 256, 128);
        Double3 eye = EyeAt(site, Double3.Zero);
        double kept = GroundGaps(site, mesh, [EyeAt(site, Double3.UnitX * -2000), eye])[^1];
        Double3 far = EyeAt(site, Double3.UnitX * 2100);
        double rebased = GroundGaps(site, mesh, [far, far, far, far, eye])[^1];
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
        (Vector2[] planet, int[] planetRebases) = FlightMotions(site: site, ground: strip, shift: Double3.Zero);
        (Vector2[] Motions, int[] Rebases)[] controls =
        [
            .. new[] { middle, middle + ahead * 600 }.Select(origin =>
                FlightMotions(site: site, ground: Moved(strip, -origin), shift: origin)
            ),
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
    /// The motion target at <see cref="FlightPixels"/> in each frame after the first of the flight over <paramref name="ground"/>,
    /// with the camera's path moved by −<paramref name="shift"/>, and the frames in which the renderer rebased a mesh.
    /// </summary>
    private static (Vector2[] Motions, int[] RebaseFrames) FlightMotions(string site, MeshData ground, Double3 shift)
    {
        DQuaternion look = LookDown(site, pitch: 75 * Math.PI / 180);
        Double3 up = SiteTurn(site).Rotate(Double3.UnitY);
        Double3 ahead = look.Rotate(-Double3.UnitZ);
        ahead = (ahead - up * Double3.Dot(ahead, up)).Normalized();
        Double3 start = EyeAt(site, Double3.Zero) - shift;
        Double3 EyeOf(long tick) => start + ahead * (-1200 + FlightStep * tick);

        using World world = NewWorld();
        VulkanRenderer renderer = GpuTesting.Headless(Size, Size);
        try
        {
            FrameHandle root = world.CreateRootFrame(new(FrameBounds.Sphere(1e8f)));
            SpawnGround(world: world, renderer: renderer, root: root, ground: ground);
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
            int rebases = 0;
            for (int frame = 0; frame < FlightTicks; frame++)
            {
                world.Tick();
                world.PublishRenderSnapshot();
                renderer.Render(world.RenderSnapshots.AcquireLatest() ?? world.RenderSnapshots.ReadBuffer, alpha: 1);
                if (renderer.MeshRebases > rebases)
                    rebaseFrames.Add(frame);
                rebases = renderer.MeshRebases;
                if (frame == 0)
                    continue;
                float[] motion = renderer.ReadMotion();
                foreach ((int x, int y) in FlightPixels)
                {
                    int i = 4 * (y * Size + x);
                    motions.Add(new(motion[i], motion[i + 1]));
                }
            }

            return ([.. motions], [.. rebaseFrames]);
        }
        finally
        {
            renderer.Dispose();
            renderer.ValidationMessages.Should().BeEmpty();
        }
    }
}
