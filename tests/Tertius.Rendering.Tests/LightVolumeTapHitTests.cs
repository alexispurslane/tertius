using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// A tap's hit (volume_source.comp, THE TAPS; issue #184): when the line between a tap's two field points is closed by a
/// plane in a cell beside both ends, the tap takes the light of the plane that closed the line, the first plane that the
/// line meets from the tap's cell, when that plane faces the tap's cell. Otherwise the tap takes no plane's light.
/// Before #184 the tap took the met plane only when it held a quarter of its cell's largest plane's area, and otherwise
/// the visible plane of that cell that leaned most along the tap.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeTapHitTests
{
    // The code of "no hit" in a tap's second word (volume.glsl, packTap).
    private const uint NoHit = 255;

    // A line whose cosine to the closing plane lies within this of 0 meets it nearly edge on, where the GPU's float
    // walk and the C# copy can differ on which side the plane faces.
    private const float GrazingCosine = 0.05f;

    [Fact]
    public void ATapClosedByAPlaneBesideItsEndsTakesThePlaneThatClosedItsLineWhenThatPlaneFacesTheTapsCell()
    {
        (uint[] planes, uint[] taps, Vector3[] fieldPoints) = FrameOfBoxesAndPanels();

        int checkedHits = 0;
        var wrong = new List<string>();
        for (int z = 0; z < 16; z++)
        for (int y = 0; y < 16; y++)
        for (int x = 0; x < 16; x++)
        for (int slot = 0; slot < 27; slot++)
        {
            if (slot == 13)
                continue;
            (int X, int Y, int Z) v = (slot % 3 - 1, slot / 3 % 3 - 1, slot / 9 - 1);
            (int X, int Y, int Z) s = (x - v.X, y - v.Y, z - v.Z);
            if (s.X < 0 || s.Y < 0 || s.Z < 0 || s.X > 15 || s.Y > 15 || s.Z > 15)
                continue;
            int cell = VolumePlanes.CellOf(0, (x, y, z));
            Vector3 cPoint = new Vector3(x, y, z) + new Vector3(0.5f) + fieldPoints[cell];
            Vector3 sPoint = new Vector3(s.X, s.Y, s.Z) + new Vector3(0.5f) + fieldPoints[VolumePlanes.CellOf(0, s)];
            ((int X, int Y, int Z) Cell, int Slot, float Cosine)? hit = VolumePlanes.FirstHit(
                planes: planes,
                level: 0,
                a: cPoint,
                b: sPoint
            );
            if (hit is not { } h || h.Cell == (x, y, z) || h.Cell == s || MathF.Abs(h.Cosine) < GrazingCosine)
                continue;
            int index = h.Cell.X - x + 1 + 3 * (h.Cell.Y - y + 1) + 9 * (h.Cell.Z - z + 1);
            uint expected = h.Cosine < 0 ? (uint)(index * 6 + h.Slot) : NoHit;
            uint code = taps[2 * (slot * VolumeSweepLayout.CellCount + cell) + 1] & 0xff;
            checkedHits++;
            if (code != expected)
                wrong.Add($"cell ({x},{y},{z}) slot {slot}: code {code}, the closing plane gives {expected}");
        }

        VolumeTestReport.Write($"tap hits beside the line's ends: {checkedHits} checked, {wrong.Count} wrong");
        checkedHits.Should().BeGreaterThan(50, "the boxes and panels close many taps beside their ends");
        wrong.Should().BeEmpty("a closed tap takes the light of the plane that closed its line");
    }

    // One frame of seeded boxes and thin slanted panels around the camera, inside the finest grid: the planes, the
    // taps and the field points (each an offset from its cell's center, in cells).
    private static (uint[] Planes, uint[] Taps, Vector3[] FieldPoints) FrameOfBoxesAndPanels()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId matte = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            var random = new Random(184);
            float Range(float low, float high) => low + (high - low) * random.NextSingle();
            for (uint entity = 1; entity <= 24; entity++)
            {
                bool panel = entity % 2 == 0;
                Vector3 scale = panel
                    ? new(Range(0.3f, 1.2f), 0.02f, Range(0.3f, 1.2f))
                    : new(Range(0.1f, 0.9f), Range(0.1f, 0.9f), Range(0.1f, 0.9f));
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: matte,
                        position: new(Range(-1.5f, 1.5f), Range(-1.5f, 1.5f), Range(-1.5f, 1.5f)),
                        scale: scale,
                        chainDepth: TestChains.CamerasFrame,
                        rotation: Quaternion.CreateFromYawPitchRoll(Range(-3, 3), Range(-3, 3), Range(-3, 3)),
                        entity: entity
                    )
                );
            }
            renderer.Render(scene, 1f);
            return (renderer.ReadVolumePlanes(), renderer.ReadVolumeTaps(), renderer.ReadVolumeFieldPoints());
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
