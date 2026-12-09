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

    [Fact]
    public void ACellWhoseTapMeetsAGlowingFaceHoldsItsFullRadianceAndPassesItUndimmedDownALineOfEmptyCells()
    {
        // The third box of the seeded frame, alone and glowing, ahead of a line of five cells of the finest grid along
        // the direction that steps (−1, −1, −1): each cell's tap goes straight to the next cell up the line, the first
        // cell's tap meets a face of the box, and every cell sees that face along the line. The field must hold the
        // face's radiance in each of them. Measured on 2026-12-09: 1.0 in each; 0.5 when every hit's cover counts half
        // (mutant S13 of #187, `0.5 * frac * rate` in accumulateTapHit, volume_prep.comp).
        const float radiance = 8;
        Body glowing = BoxesAndPanels().ElementAt(4);
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(radiance, 0, 0))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: glow,
                    position: glowing.Position,
                    scale: glowing.Scale,
                    chainDepth: TestChains.CamerasFrame,
                    rotation: glowing.Rotation,
                    entity: 1
                )
            );
            renderer.Render(scene, 1f);
            Vector4[] field = renderer.ReadVolumeField();
            Vector3[] fieldPoints = renderer.ReadVolumeFieldPoints();
            Vector4 grid = renderer.ReadVolumeGrids()[0];

            int down = Enumerable
                .Range(0, VolumeSweepLayout.Directions)
                .Single(d => VolumeSweepLayout.DirectionStep(d) == (-1, -1, -1));
            var up = Vector3.Normalize(Vector3.One);
            var held = new List<float>();
            for (int k = 0; k < 5; k++)
            {
                (int X, int Y, int Z) c = (11 - k, 10 - k, 5 - k);
                Vector3 point =
                    new Vector3(grid.X, grid.Y, grid.Z)
                    + (new Vector3(c.X, c.Y, c.Z) + new Vector3(0.5f) + fieldPoints[VolumePlanes.CellOf(0, c)])
                        * grid.W;
                RayToBody(from: point, dir: up, body: glowing)
                    .Should()
                    .BePositive($"cell {c} sees the box up the line, so its light is the box's radiance");
                held.Add(field[VolumeSweepLayout.FieldIndex(0, down, VolumeSweepLayout.CellIndex(0, c))].X / radiance);
            }

            VolumeTestReport.Write(
                $"a glowing box's light down a line of cells: {string.Join(", ", held.Select(h => h.ToString("G3")))}"
            );
            held.Should()
                .AllSatisfy(h =>
                    h.Should()
                        .BeInRange(0.9f, 1.1f, "a hit gives its cell the face's light, and empty cells pass it on")
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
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
            uint entity = 1;
            foreach (Body body in BoxesAndPanels())
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: matte,
                        position: body.Position,
                        scale: body.Scale,
                        chainDepth: TestChains.CamerasFrame,
                        rotation: body.Rotation,
                        entity: entity++
                    )
                );
            renderer.Render(scene, 1f);
            return (renderer.ReadVolumePlanes(), renderer.ReadVolumeTaps(), renderer.ReadVolumeFieldPoints());
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // A body of the seeded frame, in meters: the unit cube scaled by Scale, turned by Rotation and moved to Position.
    private readonly record struct Body(Vector3 Position, Vector3 Scale, Quaternion Rotation);

    // The 24 seeded bodies around the camera, inside the finest grid: boxes 0.1 to 0.9 m on a side first and at every
    // second place after it, and panels 0.02 m thick between them.
    private static IEnumerable<Body> BoxesAndPanels()
    {
        var random = new Random(184);
        float Range(float low, float high) => low + (high - low) * random.NextSingle();
        for (int entity = 1; entity <= 24; entity++)
        {
            bool panel = entity % 2 == 0;
            Vector3 scale = panel
                ? new(Range(0.3f, 1.2f), 0.02f, Range(0.3f, 1.2f))
                : new(Range(0.1f, 0.9f), Range(0.1f, 0.9f), Range(0.1f, 0.9f));
            Vector3 position = new(Range(-1.5f, 1.5f), Range(-1.5f, 1.5f), Range(-1.5f, 1.5f));
            var rotation = Quaternion.CreateFromYawPitchRoll(Range(-3, 3), Range(-3, 3), Range(-3, 3));
            yield return new(Position: position, Scale: scale, Rotation: rotation);
        }
    }

    // The distance in meters along the unit direction `dir` from `from` to `body`, or −1 when the ray misses it.
    private static float RayToBody(Vector3 from, Vector3 dir, Body body)
    {
        var inverse = Quaternion.Inverse(body.Rotation);
        Vector3 o = Vector3.Transform(from - body.Position, inverse) / body.Scale;
        Vector3 d = Vector3.Transform(dir, inverse) / body.Scale;
        float near = float.NegativeInfinity,
            far = float.PositiveInfinity;
        for (int axis = 0; axis < 3; axis++)
        {
            if (MathF.Abs(d[axis]) < 1e-9f)
            {
                if (MathF.Abs(o[axis]) > 0.5f)
                    return -1;
                continue;
            }
            float t1 = (-0.5f - o[axis]) / d[axis],
                t2 = (0.5f - o[axis]) / d[axis];
            near = MathF.Max(near, MathF.Min(t1, t2));
            far = MathF.Min(far, MathF.Max(t1, t2));
        }
        return near <= far && near > 0 ? near : -1;
    }
}
