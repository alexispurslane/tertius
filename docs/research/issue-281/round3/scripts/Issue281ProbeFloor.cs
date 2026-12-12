using System.Numerics;
using System.Runtime.InteropServices;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// RESEARCH DUMP of #281 (not a test of behavior), under R281_EV: the floor of
/// <see cref="AFloorAtTheDemosUsualRoughnessReflectsWithoutGrain"/> after 16 frames and after 256 frames, as RGBA float32
/// images probefloor/f16.raw and probefloor/f256.raw.
/// </summary>
public sealed partial class ScreenProbeRenderTests
{
    [Fact]
    public void Probe281ProbeFloor()
    {
        if (Environment.GetEnvironmentVariable("R281_EV") is not { Length: > 0 } root)
            return;
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: true
        );
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(5, 5, 5))
            );
            MaterialId metal = renderer.CreateMaterial(
                new(BaseColor: Vector4.One, Roughness: 0.38f, Model: new StandardShading(Metallic: 1))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                Slab(box: box, material: metal, min: new(-20, -3.1f, -30), max: new(20, -3, 10), entity: 10)
            );
            scene.Instances.Add(
                Slab(box: box, material: glow, min: new(-1, -2.1f, -7), max: new(1, -2, -5), entity: 11)
            );
            Look(scene, Vector3.Zero, yaw: 0);
            string dir = Path.Combine(root, "probefloor");
            Directory.CreateDirectory(dir);
            for (int frame = 1; frame <= 256; frame++)
            {
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                if (frame is 16 or 256)
                    File.WriteAllBytes(
                        Path.Combine(dir, $"f{frame}.raw"),
                        MemoryMarshal.AsBytes(renderer.ReadHdr().AsSpan()).ToArray()
                    );
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
