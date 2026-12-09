using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

// RESEARCH (#185), never for merge.
[Collection(GpuCollection.Name)]
public sealed class SharesDump
{
    [Fact]
    public void Dump()
    {
        const float Floor = -1.5f;
        VulkanRenderer renderer = Gpu.VolumeRenderer(screenTrace: true);
        try
        {
            var probe = ScreenTraceProbe.On(renderer, "volume_shares_dump.comp");
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
            MaterialId glow = renderer.CreateMaterial(new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(8, 0, 0)));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            void Add(MaterialId m, Vector3 a, Vector3 b) => scene.Instances.Add(Gpu.Instance(mesh: box, material: m, position: (a + b) / 2, scale: b - a, chainDepth: TestChains.CamerasFrame, entity: (uint)scene.Instances.Count + 1));
            Add(white, new(-1.5f, -2.5f, Floor - 0.04f), new(7f, 2.5f, Floor));
            Add(white, new(4.2f, 0.35f, Floor), new(4.42f, 0.47f, Floor + 0.85f));
            Add(glow, new(4.3f, 0.6f, Floor), new(4.5f, 0.8f, Floor + 0.4f));
            renderer.Render(scene, 1f);
            float[] im = probe.Read();
            var lines = new List<string>();
            for (int place = 0; place < 40; place++)
            {
                int b = 4 * 12 * place;
                string s = $"x {im[b]:F4} light {im[b + 3]:G4} f {im[b + 4]:F2},{im[b + 5]:F2},{im[b + 6]:F2} by {im[b + 7]} lobe011 {im[b + 44]:G3} |";
                for (int c = 0; c < 8; c++)
                {
                    int o = b + 4 * (2 + c);
                    s += $" c{c} w{im[o]:F2} L{im[o + 1]:G3} o{im[o + 2]:F2} hd{im[o + 3]:F2}";
                }
                lines.Add(s);
            }
            File.WriteAllLines(Environment.GetEnvironmentVariable("TERTIUS_VOLUME_REPORT") + ".dump", lines);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
