using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

// RESEARCH (#185), never for merge: dumps volume_open_floor_diag.comp for scene D.
[Collection(GpuCollection.Name)]
public sealed class OpenFloorDiag
{
    [Fact]
    public void Dump()
    {
        const float Floor = -1.5f;
        VulkanRenderer renderer = Gpu.VolumeRenderer(screenTrace: true);
        try
        {
            var probe = ScreenTraceProbe.On(renderer, "volume_open_floor_diag.comp");
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
            MaterialId glow = renderer.CreateMaterial(new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(8, 0, 0)));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            void Add(MaterialId m, Vector3 a, Vector3 b) => scene.Instances.Add(Gpu.Instance(mesh: box, material: m, position: (a + b) / 2, scale: b - a, chainDepth: TestChains.CamerasFrame, entity: (uint)scene.Instances.Count + 1));
            Add(white, new(-1.5f, -2.5f, Floor - 0.04f), new(7f, 2.5f, Floor));
            Add(white, new(4.2f, 0.35f, Floor), new(4.42f, 0.47f, Floor + 0.85f));
            Add(glow, new(3.8f, 0.9f, Floor), new(4.8f, 1.0f, Floor + 0.6f));
            renderer.Render(scene, 1f);
            float[] im = probe.Read();
            var lines = new List<string>();
            for (int place = 0; place < 40; place++)
            {
                int b = 4 * 12 * place;
                string s = $"y {im[b + 1]:F4} light {im[b + 3]:G4} shares {im[b + 4]:F2},{im[b + 5]:F2},{im[b + 6]:F2} f {im[b + 8]:F2},{im[b + 9]:F2},{im[b + 10]:F2} by {im[b + 11]} blk {im[b + 44]:F2} t {im[b + 45]:F2} cov {im[b + 46]:F2} box {im[b + 47]:F2} |";
                for (int c = 0; c < 8; c++)
                {
                    int o = b + 4 * (3 + c);
                    if (im[o] > 0.005f)
                        s += $" c{c} w{im[o]:F2} h{im[o + 1]:F2} o{im[o + 2]:F2} hd{im[o + 3]:F2}";
                }
                lines.Add(s);
            }
            File.WriteAllLines(Environment.GetEnvironmentVariable("TERTIUS_VOLUME_REPORT") + ".diag", lines);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
