using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// RESEARCH #74 (never for merge): the light volume's diffuse environment transmission d.a on the walls of a room that no
/// light can leave, against the same room with one end open. It reads d.a through the trial switch's readout
/// (TERTIUS_FAR_DIFFUSE=T, the composite shows d.a as gray of one scene unit at d.a = 1) at exposure 0 stops, with the
/// ACES fitted curve and the sRGB curve inverted per pixel. Run it alone: it sets the process's environment variable.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ClosedHullTransmissionResearch
{
    private const int Width = 320;
    private const int Height = 180;

    /// <summary>The room's inner half sizes, in m: 2.4 m wide, 2.2 m high and 8 m long, about the shuttle's corridor.</summary>
    private static readonly Vector3 Inner = new(1.2f, 1.1f, 4f);

    /// <summary>The closed room and the room with its far end open, with the research switches that the process's
    /// environment sets (TERTIUS_VOLUME_LEVEL, TERTIUS_READ_STANDOFF, TERTIUS_WALL_ACROSS).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheTransmissionOnTheWallsOfAClosedRoomAgainstAnOpenOne(bool openEnd) =>
        Measure(openEnd: openEnd, thickness: 0.1f, yawDegrees: 0, shift: 0, overrun: 0);

    /// <summary>
    /// The closed room with one change of its geometry each (#74's diagnosis): the walls' thickness, the room turned
    /// 45 degrees about the vertical against the volume's lattice (the camera turns with it, so the picture stays), the
    /// room shifted by half a 0.25 m cell on every axis, and the side walls, floor and ceiling run past the end walls.
    /// </summary>
    [Theory]
    [InlineData(0.25f, 0f, 0f, 0f)]
    [InlineData(0.5f, 0f, 0f, 0f)]
    [InlineData(0.1f, 45f, 0f, 0f)]
    [InlineData(0.1f, 0f, 0.125f, 0f)]
    [InlineData(0.1f, 0f, 0f, 1f)]
    [InlineData(0.1f, 0f, 0f, 3f)]
    public void TheTransmissionOnTheWallsOfAClosedRoomByGeometry(float thickness, float yawDegrees, float shift, float overrun) =>
        Measure(openEnd: false, thickness: thickness, yawDegrees: yawDegrees, shift: shift, overrun: overrun);

    private static void Measure(bool openEnd, float thickness, float yawDegrees, float shift, float overrun)
    {
        Environment.SetEnvironmentVariable("TERTIUS_FAR_DIFFUSE", "T");
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            environmentMap: SceneEnvironmentMap.Default,
            lightVolume: true,
            outputDither: false,
            warmUpFrames: 0
        );
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new Vector3(0.5f)));
            MaterialId wall = EnvironmentScenes.Matte(renderer);
            RenderSnapshot snapshot = EnvironmentScenes.Dark();
            TestChains.Of(snapshot, (1, Quaternion.Identity), (0, Quaternion.Identity));
            Quaternion yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yawDegrees * MathF.PI / 180f);
            snapshot.Camera = snapshot.Camera with { Rotation = yaw, PreviousRotation = yaw };
            Vector3 offset = new(shift);
            void Add(Vector3 center, Vector3 size) =>
                snapshot.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: wall,
                        position: Vector3.Transform(center + offset, yaw),
                        scale: size,
                        chainDepth: TestChains.CamerasFrame,
                        rotation: yaw
                    )
                );
            float t = thickness;
            Vector3 outer = Inner + new Vector3(t);
            float length = 2 * outer.Z + 2 * overrun;
            // Two side walls, the floor and the ceiling, each as long as the room with its end walls and the overrun.
            Add(new Vector3(-Inner.X - t / 2, 0, 0), new Vector3(t, 2 * outer.Y, length));
            Add(new Vector3(Inner.X + t / 2, 0, 0), new Vector3(t, 2 * outer.Y, length));
            Add(new Vector3(0, -Inner.Y - t / 2, 0), new Vector3(2 * Inner.X, t, length));
            Add(new Vector3(0, Inner.Y + t / 2, 0), new Vector3(2 * Inner.X, t, length));
            // The end walls; the far one (-Z, ahead of the camera) is left out when the end is open.
            Add(new Vector3(0, 0, Inner.Z + t / 2), new Vector3(2 * Inner.X, 2 * Inner.Y, t));
            if (!openEnd)
                Add(new Vector3(0, 0, -Inner.Z - t / 2), new Vector3(2 * Inner.X, 2 * Inner.Y, t));

            Capture frame = default!;
            for (int draw = 1; draw <= 8; draw++)
            {
                snapshot.Time = draw / 60.0;
                frame = Gpu.RenderAndCapture(renderer: renderer, snapshot: snapshot, name: $"draw {draw}");
            }

            string switches = string.Join(
                " ",
                new[] { "TERTIUS_VOLUME_LEVEL", "TERTIUS_READ_STANDOFF", "TERTIUS_WALL_ACROSS" }
                    .Where(n => Environment.GetEnvironmentVariable(n) is not null)
                    .Select(n => $"{n}={Environment.GetEnvironmentVariable(n)}")
            );
            string geometry = $"thickness {thickness:F2} m, yaw {yawDegrees:F0}, shift {shift:F3} m, overrun {overrun:F1} m";
            // The left wall, x from 0 to a fifth of the width; the right wall, the last fifth; both over the middle
            // quarter of the height, where the perspective of a 2.4 m wide room shows only those walls.
            var lines = new List<string>();
            foreach (
                (string name, int x0, int x1) in new[]
                {
                    ("left wall", 0, Width / 5),
                    ("right wall", Width * 4 / 5, Width),
                }
            )
            {
                var values = new List<float>();
                for (int y = Height * 3 / 8; y < Height * 5 / 8; y++)
                for (int x = x0; x < x1; x++)
                    values.Add(TransmissionOf(frame.Rgba[4 * (y * Width + x)]));
                values.Sort();
                lines.Add(
                    $"{(openEnd ? "open end" : "closed")}, {geometry}, [{switches}], {name}: d.a mean {values.Average():F4}, "
                        + $"10th {values[values.Count / 10]:F4}, 90th {values[values.Count * 9 / 10]:F4}"
                );
            }

            foreach (string line in lines)
                TestContext.Current.TestOutputHelper!.WriteLine(line);
            File.AppendAllLines(Path.Combine(Path.GetTempPath(), "tertius-closed-hull-da.txt"), lines);
        }
        finally
        {
            Environment.SetEnvironmentVariable("TERTIUS_FAR_DIFFUSE", null);
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>d.a from an 8-bit code of the readout: the inverse of the sRGB curve, then of the ACES fitted curve on gray.</summary>
    private static float TransmissionOf(byte code)
    {
        double c = code / 255.0;
        double y = c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        double lo = 0,
            hi = 4;
        for (int i = 0; i < 60; i++)
        {
            double v = (lo + hi) / 2;
            double fit = (v * (v + 0.0245786) - 0.000090537) / (v * (0.983729 * v + 0.4329510) + 0.238081);
            if (fit < y)
                lo = v;
            else
                hi = v;
        }

        return (float)lo;
    }
}
