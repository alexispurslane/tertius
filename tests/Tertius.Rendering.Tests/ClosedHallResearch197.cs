using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// RESEARCH #197 (never for merge): the sky that reaches the inside of a closed hall past the light volume's reach. The hall
/// has 10 cm gray walls and stands on a sunlit ground under a bright sky. The camera stands in its middle. The lit take has
/// one lamp and settles the exposure. The dark take has no lamp at that exposure, so all of its light came through the walls.
/// Derived from #189's closed room test (docs/research/issue-189/patches).
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ClosedHallResearch197
{
    private const int Width = 960;
    private const int Height = 540;

    private static readonly Vector3 HighSun = Vector3.Normalize(new(0.3f, 1, 0.4f));

    private static readonly PlanetMedium Day = new(
        Radius: 6_371_000,
        SurfaceDensity: 1.2f,
        ScaleHeight: 8500,
        Drag: 2,
        SkyRadiance: new(40, 60, 100)
    );

    [Theory]
    [InlineData("hall16", 0f, 8.3f, false)]
    [InlineData("hall30", 0f, 15f, false)]
    [InlineData("hall30turned", 30f, 15f, false)]
    [InlineData("hall40", 0f, 20f, false)]
    [InlineData("hall30open", 0f, 15f, true)]
    public void TheSkyInsideAClosedHall(string name, float yawDegrees, float half, bool openEnd)
    {
        var inner = new Vector3(half, 2f, half);
        (float stops, Capture lit) = Take(AutoExposure.Default, yawDegrees, (inner, openEnd, true));
        (_, Capture dark) = Take(new FixedExposure(stops), yawDegrees, (inner, openEnd, false));
        string folder = Environment.GetEnvironmentVariable("TERTIUS_RESEARCH_OUT") ?? Path.GetTempPath();
        Directory.CreateDirectory(folder);
        lit.Save(Path.Combine(folder, $"{name}-lit.png"));
        dark.Save(Path.Combine(folder, $"{name}-dark.png"));
        (double litMean, double litMost) = Luma(lit);
        (double darkMean, double darkMost) = Luma(dark);
        File.AppendAllLines(
            Path.Combine(folder, "halls.txt"),
            [
                $"{name} {stops:F3} stops: lit mean {litMean:F2} most {litMost:F1}, dark mean {darkMean:F3} most {darkMost:F1} levels",
            ]
        );
    }

    private static (double Mean, double Most) Luma(Capture frame)
    {
        double sum = 0,
            most = 0;
        for (int i = 0; i < frame.Rgba.Length; i += 4)
        {
            double luma = 0.2126 * frame.Rgba[i] + 0.7152 * frame.Rgba[i + 1] + 0.0722 * frame.Rgba[i + 2];
            sum += luma;
            most = Math.Max(most, luma);
        }
        return (4 * sum / frame.Rgba.Length, most);
    }

    private static (float Stops, Capture Frame) Take(
        ExposureSetting exposure,
        float yawDegrees,
        (Vector3 Inner, bool OpenEnd, bool Lamp) hall
    )
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: exposure,
            environmentMap: SceneEnvironmentMap.Default,
            lightVolume: true,
            outputDither: false,
            warmUpFrames: 0
        );
        try
        {
            RenderSnapshot snapshot = Hall(renderer, yawDegrees, hall);
            Capture? frame = null;
            for (int draw = 1; draw <= 120; draw++)
            {
                snapshot.Time = draw / 60.0;
                frame = Gpu.RenderAndCapture(renderer: renderer, snapshot: snapshot, name: $"draw {draw}");
            }
            Assert.NotNull(frame);
            return (renderer.LastFrameStats.Exposure?.Stops ?? 0f, frame);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static RenderSnapshot Hall(
        VulkanRenderer renderer,
        float yawDegrees,
        (Vector3 Inner, bool OpenEnd, bool Lamp) hall
    )
    {
        Vector3 inner = hall.Inner;
        const float Wall = 0.1f;
        RenderSnapshot snapshot = Gpu.Snapshot(HighSun, starIrradiance: 1361);
        snapshot.Ambient.Intensity = 0;
        var center = new Vector3(0, -(float)Day.Radius - inner.Y - Wall, 0);
        snapshot.Atmosphere = new(Center: center, PreviousCenter: center, Medium: Day, Sun: 0);
        TestChains.Of(snapshot, (1, Quaternion.Identity), (0, Quaternion.Identity));
        Quaternion yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yawDegrees * MathF.PI / 180f);
        snapshot.Camera = snapshot.Camera with { Rotation = yaw, PreviousRotation = yaw };
        if (hall.Lamp)
            snapshot.Lights.Add(
                Gpu.Lamp(
                    position: Vector3.Transform(new Vector3(0, 1.2f, -3f), yaw),
                    color: Vector3.One,
                    intensity: 20f / (4 * MathF.PI),
                    chainDepth: TestChains.CamerasFrame
                )
            );
        MeshId box = renderer.CreateMesh(Primitives.Box(new Vector3(0.5f)));
        MaterialId gray = renderer.CreateMaterial(MaterialDesc.Color(new(x: 0.5f, y: 0.5f, z: 0.5f, w: 1), roughness: 1));
        uint entity = 1;
        void Add(Vector3 place, Vector3 size) =>
            snapshot.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: gray,
                    position: Vector3.Transform(place, yaw),
                    scale: size,
                    chainDepth: TestChains.CamerasFrame,
                    rotation: yaw,
                    flags: RenderFlags.CastsShadow,
                    radius: 0.5f * size.Length(),
                    entity: entity++
                )
            );
        Vector3 outer = inner + new Vector3(Wall);
        // Each wall runs 0.5 m past the next one's outer face, so no edge lets a pixel see out.
        Vector3 past = outer + new Vector3(0.5f);
        Add(new(-inner.X - Wall / 2, 0, 0), new(Wall, 2 * outer.Y, 2 * past.Z));
        Add(new(inner.X + Wall / 2, 0, 0), new(Wall, 2 * outer.Y, 2 * past.Z));
        Add(new(0, -inner.Y - Wall / 2, 0), new(2 * past.X, Wall, 2 * past.Z));
        Add(new(0, inner.Y + Wall / 2, 0), new(2 * past.X, Wall, 2 * past.Z));
        Add(new(0, 0, inner.Z + Wall / 2), new(2 * past.X, 2 * outer.Y, Wall));
        if (!hall.OpenEnd)
            Add(new(0, 0, -inner.Z - Wall / 2), new(2 * past.X, 2 * outer.Y, Wall));
        Add(new(0, -outer.Y - 0.5f, 0), new(1000, 1, 1000));
        return snapshot;
    }
}
