using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// RESEARCH of #93, never for merge: the lattice test's floor and walk (LightVolumeLatticePlaneTests), lit by the test
/// star and with a white wall standing on the floor, so that the floor's cell shows in the picture. Per build it writes
/// the floor's upward area in the finest grid's row below and above y = -1 m, and the displayed picture (8-bit RGBA,
/// fixed exposure, no dither) to TERTIUS_FLIP_OUT.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class FlipPairResearch
{
    private const int Width = 512;
    private const int Height = 168;

    private sealed class Sink : ICaptureSink
    {
        public byte[] Pixels = [];

        public void Take(in CapturedImage image) => Pixels = image.Rgba.ToArray();
    }

    [Fact]
    public void WriteTheLitWalk()
    {
        if (Environment.GetEnvironmentVariable("TERTIUS_FLIP_OUT") is not { Length: > 0 } output)
            return;
        Directory.CreateDirectory(output);
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(-1f),
            screenTrace: ScreenTrace.Default,
            warmUpFrames: 0,
            lightVolume: true,
            outputDither: false
        );
        try
        {
            var probe = ScreenTraceProbe.On(renderer, "volume_face_probe.comp");
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            RenderSnapshot scene = Gpu.Snapshot(new Vector3(0.4f, 1f, 0.6f));
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: new(0, -1.03125f, -0.5f),
                    scale: new(6, 0.0625f, 6),
                    chainDepth: TestChains.CamerasFrame,
                    entity: 1
                )
            );
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: new(0, 0, -3),
                    scale: new(6, 2, 0.25f),
                    chainDepth: TestChains.CamerasFrame,
                    entity: 2
                )
            );
            var rows = new List<string>();
            for (int step = 0; step < 16; step++)
            {
                Vector3 camera = new(0.003f * step, 0.01f * MathF.Sin(0.7f * step), -0.0492f * step);
                scene.Camera.PreviousPosition = scene.Camera.Position;
                scene.Camera.Position = camera;
                scene.Time += 1.0 / 60;
                var sink = new Sink();
                renderer.CaptureNextFrame(sink);
                renderer.Render(scene, 1f);
                renderer.FinishCaptures();
                var faces = new VolumeFaces(probe.Read(), renderer.ReadVolumeGrids(), camera);
                rows.Add(
                    FormattableString.Invariant(
                        $"{step} {faces.UpwardArea(level: 0, y: -1.125f)} {faces.UpwardArea(level: 0, y: -0.875f)}"
                    )
                );
                File.WriteAllBytes(Path.Combine(output, $"step-{step:00}.rgba"), sink.Pixels);
            }
            File.WriteAllLines(Path.Combine(output, "rows.txt"), rows);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
