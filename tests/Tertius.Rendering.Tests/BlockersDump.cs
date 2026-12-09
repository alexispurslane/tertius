using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

// RESEARCH (#185), never for merge: the C# walk's blockers of lines from the floor to the 1 m grid's corners.
[Collection(GpuCollection.Name)]
public sealed class BlockersDump
{
    [Fact]
    public void Dump()
    {
        const float Floor = -1.5f;
        VulkanRenderer renderer = Gpu.VolumeRenderer(screenTrace: true);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
            MaterialId glow = renderer.CreateMaterial(new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(8, 0, 0)));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            void Add(MaterialId m, Vector3 a, Vector3 b) => scene.Instances.Add(Gpu.Instance(mesh: box, material: m, position: (a + b) / 2, scale: b - a, chainDepth: TestChains.CamerasFrame, entity: (uint)scene.Instances.Count + 1));
            Add(white, new(-1.5f, -2.5f, Floor - 0.04f), new(7f, 2.5f, Floor));
            Add(white, new(4.2f, 0.35f, Floor), new(4.42f, 0.47f, Floor + 0.85f));
            Add(glow, new(4.3f, 0.6f, Floor), new(4.5f, 0.8f, Floor + 0.4f));
            renderer.Render(scene, 1f);
            uint[] planes = renderer.ReadVolumePlanes();
            Vector4[] grids = renderer.ReadVolumeGrids();
            Vector3[] points = renderer.ReadVolumeFieldPoints();
            var lines = new List<string>();
            lines.Add($"grids {string.Join(" ", grids.Take(3))}");
            Vector4 g2 = grids[2];
            foreach (float px in new[] { 4.42f, 4.47f, 4.49f, 4.51f, 4.53f, 4.58f })
            {
                Vector3 place = new(px, 0.125f, Floor);
                Vector3 p2 = (place - new Vector3(g2.X, g2.Y, g2.Z)) / g2.W;
                var b = (X: (int)MathF.Floor(p2.X - 0.5f), Y: (int)MathF.Floor(p2.Y - 0.5f), Z: (int)MathF.Floor(p2.Z - 0.5f));
                foreach (var d in new[] { (X: 1, Y: 1, Z: 0), (X: 0, Y: 1, Z: 0) })
                {
                    var c = (X: b.X + d.X, Y: b.Y + d.Y, Z: b.Z + d.Z);
                    if (px > 4.5f && d.X == 1) continue;
                    if (px < 4.5f && d.X == 0) continue;
                    Vector3 corner = new Vector3(c.X, c.Y, c.Z) + new Vector3(0.5f) + points[VolumePlanes.CellOf(2, c)];
                    Vector3 world = corner * g2.W + new Vector3(g2.X, g2.Y, g2.Z);
                    lines.Add($"place {place} corner {c} at {world}");
                    for (int level = 0; level < 3; level++)
                    {
                        Vector4 g = grids[level];
                        Vector3 a = (place - new Vector3(g.X, g.Y, g.Z)) / g.W;
                        Vector3 e = (world - new Vector3(g.X, g.Y, g.Z)) / g.W;
                        var trace = new List<string>();
                        VolumePlanes.Trace = trace.Add;
                        float pass = VolumePlanes.BundleTransmission(planes: planes, level: level, a: a, b: e, bundle: new(Corner: g2.W / g.W, From: 0, Span: 1), slab: VolumePlanes.Slab);
                        VolumePlanes.Trace = null;
                        lines.Add($" level {level}: pass {pass:F4}");
                        lines.AddRange(trace.Where(t => !t.Contains("block 0.000")));
                    }
                }
            }
            File.WriteAllLines(Environment.GetEnvironmentVariable("TERTIUS_VOLUME_REPORT") + ".blk", lines);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
