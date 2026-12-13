using System.Globalization;
using System.Numerics;
using System.Text;
using Tertius.Rendering;
using Tertius.Simulation;
using static Tertius.Host.Tests.HostTesting;

namespace Tertius.Host.Tests;

/// <summary>
/// Research for #97: whether the ground of a body of Earth's size keeps its world place when the camera moves a little
/// near its surface. The ground is a mesh whose vertices are relative to the body's center, as the demo's globe is: a
/// flat square 200 m across at y = R − 1 m of the mesh, and the demo's globe itself, a sphere of radius R − 1 m of 256
/// segments and 128 rings, both drawn by an entity at the root frame's origin. A camera looks straight down from 10 m
/// above the ground's top. Each render reads the distance target at the middle pixel and gives the ground's world height
/// there: the camera's height in doubles plus the camera-relative height of the hit.
/// </summary>
public sealed class PlanetGroundPlaceTests
{
    private const double R = 6.371e6;

    /// <summary>The ground's top in the mesh: exact in float, an integer below 2^24.</summary>
    private const double GroundTop = R - 1;

    private const int Size = 64;

    private static readonly DQuaternion Down = DQuaternion.FromAxisAngle(Double3.UnitX, -Math.PI / 2);

    /// <summary>The flat square: <see cref="Primitives.Plane"/> moved up by <see cref="GroundTop"/> in the mesh.</summary>
    private static MeshData Patch()
    {
        MeshData plane = Primitives.Plane(100);
        foreach (ref Vertex vertex in plane.Vertices.AsSpan())
            vertex.Position += new Vector3(0, (float)GroundTop, 0);
        return plane;
    }

    /// <summary>The ground's world height under the camera at each eye, rendered one eye after the other.</summary>
    private static double[] GroundHeights(MeshData ground, IReadOnlyList<Double3> eyes)
    {
        using World world = NewWorld();
        VulkanRenderer renderer = GpuTesting.Headless(Size, Size);
        try
        {
            FrameHandle root = world.CreateRootFrame(new(FrameBounds.Sphere(1e8f)));
            world.Spawn(
                new()
                {
                    Frame = root,
                    Pose = DPose.Identity,
                    Render = new RenderData
                    {
                        Mesh = renderer.CreateMesh(ground),
                        Material = renderer.CreateMaterial(
                            new(BaseColor: Vector4.One, Roughness: 0.38f, Reflectance: 0)
                        ),
                        BoundingRadius = (float)R,
                        Flags = RenderFlags.Visible,
                    },
                }
            );
            Entity[] cameras =
            [
                .. eyes.Select(eye =>
                    world.Spawn(
                        new()
                        {
                            Frame = root,
                            Pose = new(eye, Down),
                            Render = new RenderData(),
                        }
                    )
                ),
            ];
            world.Camera = cameras[0];
            world.Tick();
            var heights = new double[eyes.Count];
            for (int i = 0; i < eyes.Count; i++)
            {
                world.Camera = cameras[i];
                world.PublishRenderSnapshot();
                renderer.Render(world.RenderSnapshots.AcquireLatest() ?? world.RenderSnapshots.ReadBuffer, alpha: 1);
                float[] distance = renderer.ReadDistance();
                var camera = renderer.LastScene.Camera;
                int x = camera.Width / 2,
                    y = camera.Height / 2;
                Vector3 ray = camera.ViewRayThrough(new(x + 0.5f, y + 0.5f));
                float toGround = distance[y * camera.Width + x];
                double drop = toGround * ray.Y / ray.Length();
                heights[i] = eyes[i].Y + drop;
            }

            return heights;
        }
        finally
        {
            renderer.Dispose();
            renderer.ValidationMessages.Should().BeEmpty();
        }
    }

    [Fact]
    public void TheGroundKeepsItsWorldPlaceWhenTheCameraMovesALittle()
    {
        var baseEye = new Double3(0, GroundTop + 10, 0);
        (string Name, Double3 Move)[] moves =
        [
            ("none", Double3.Zero),
            .. new[] { (Name: "x", Axis: Double3.UnitX), (Name: "y", Axis: Double3.UnitY), (Name: "z", Axis: Double3.UnitZ) }
                .SelectMany(axis =>
                    new[] { 0.001, 0.01, 0.5 }.Select(step => (Name: $"{axis.Name} {step * 1000} mm", Move: axis.Axis * step))
                ),
        ];
        double[] patch = GroundHeights(Patch(), [.. moves.Select(m => baseEye + m.Move)]);
        (string Name, Double3 Move)[] vertical = [.. moves.Where(m => m.Move.X == 0 && m.Move.Z == 0)];
        double[] globe = GroundHeights(
            Primitives.Sphere((float)GroundTop, 256, 128),
            [.. vertical.Select(m => baseEye + m.Move)]
        );
        double[] sweepSteps = [.. Enumerable.Range(0, 21).Select(i => i * 0.05)];
        double[] sweep = GroundHeights(Patch(), [.. sweepSteps.Select(d => baseEye + Double3.UnitY * d)]);

        var report = new StringBuilder();
        report.AppendLine("| Ground | Camera move | Ground height − (R − 1 m), mm | Shift against no move, mm |");
        report.AppendLine("|---|---|---|---|");
        void Row(string ground, string move, double height, double first) =>
            report.AppendLine(
                CultureInfo.InvariantCulture,
                $"| {ground} | {move} | {(height - GroundTop) * 1000:F3} | {(height - first) * 1000:F3} |"
            );
        for (int i = 0; i < moves.Length; i++)
            Row(ground: "square", move: moves[i].Name, height: patch[i], first: patch[0]);
        for (int i = 0; i < vertical.Length; i++)
            Row(ground: "globe", move: vertical[i].Name, height: globe[i], first: globe[0]);
        report.AppendLine();
        report.AppendLine("| Camera rise, m | Ground height − (R − 1 m), mm |");
        report.AppendLine("|---|---|");
        for (int i = 0; i < sweep.Length; i++)
            report.AppendLine(
                CultureInfo.InvariantCulture,
                $"| {sweepSteps[i]:F2} | {(sweep[i] - GroundTop) * 1000:F3} |"
            );
        if (Environment.GetEnvironmentVariable("TERTIUS_GROUND_PLACE_REPORT") is { Length: > 0 } path)
            File.WriteAllText(path, report.ToString());

        string[] shifted =
        [
            .. moves
                .Select((m, i) => (Name: m.Name, Shift: patch[i] - patch[0]))
                .Concat(vertical.Select((m, i) => (Name: $"globe {m.Name}", Shift: globe[i] - globe[0])))
                .Where(s => Math.Abs(s.Shift) > 1e-4)
                .Select(s => $"{s.Name}: {s.Shift * 1000:F3} mm"),
        ];
        shifted.Should().BeEmpty(report.ToString());
    }
}
