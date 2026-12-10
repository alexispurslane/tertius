using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE SNAP BLEND (#191, volume_snap_blend.comp): when the outer grid snaps, the lobes that the read takes from it move
/// from the last frame's lobes of each place to the new ones over <see cref="BlendFrames"/> frames, so the picture shows
/// no step at the snap. A cell that the last frame's box did not hold takes the new lobes at once.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeSnapBlendTests
{
    private const int BlendFrames = 8;
    private const int Outer = VolumeSweepLayout.Levels - 1;

    /// <summary>
    /// A lit room's lobes, with the eye held at z = 0.49 m and then at 0.51 m, across the outer grid's snap at 0.5 m (the
    /// finer grids snap at multiples of 0.125 m away from it). At the frame of the snap, each outer cell that the last
    /// frame's box held shows 7/8 of the last frame's lobes of its place and 1/8 of the new ones, which the eye's later
    /// frames show once the blend ends.
    /// </summary>
    [Fact]
    public void AtTheOuterGridsSnapEachCellShowsAnEighthOfItsNewLobesAndTheRestFromTheLastFrame()
    {
        (Vector4[] before, Vector4[] atSnap, Vector4[] after, int shift) = LobesAcrossTheSnap();

        float brightest = after.Max(l => l.X),
            largest = 0;
        string at = "";
        int side = VolumeSweepLayout.SideOf(Outer);
        for (int x = 0; x < side; x++)
        for (int y = 0; y < side; y++)
        for (int z = 0; z < side; z++)
        {
            if (z + shift < 0 || z + shift >= side)
                continue;
            for (int lobe = 0; lobe < 12; lobe++)
            {
                Vector4 last = before[LobeIndex(x: x, y: y, z: z + shift, lobe: lobe)];
                Vector4 now = after[LobeIndex(x: x, y: y, z: z, lobe: lobe)];
                Vector4 expected = last + (now - last) / BlendFrames;
                float error = MathF.Abs(atSnap[LobeIndex(x: x, y: y, z: z, lobe: lobe)].X - expected.X);
                if (error > largest)
                    (largest, at) = (error, $"cell ({x}, {y}, {z}) lobe {lobe}");
            }
        }
        VolumeTestReport.Write($"snap blend: brightest lobe {brightest:G4}, largest error {largest:G4} at {at}");

        brightest.Should().BeGreaterThan(0.01f, "the lamp lights the room");
        largest.Should().BeLessThanOrEqualTo(1e-4f * brightest, $"the snap's frame blends the two lobes ({at})");
    }

    /// <summary>
    /// At the frame of the snap, the outer cells of the slab that enters the box have no lobes from the last frame, so
    /// they show their new lobes whole.
    /// </summary>
    [Fact]
    public void AtTheOuterGridsSnapTheCellsThatEnterTheBoxShowTheirNewLobes()
    {
        (_, Vector4[] atSnap, Vector4[] after, int shift) = LobesAcrossTheSnap();

        int side = VolumeSweepLayout.SideOf(Outer),
            entering = shift > 0 ? side - 1 : 0;
        float largest = 0;
        for (int x = 0; x < side; x++)
        for (int y = 0; y < side; y++)
        for (int lobe = 0; lobe < 12; lobe++)
        {
            int i = LobeIndex(x: x, y: y, z: entering, lobe: lobe);
            largest = MathF.Max(largest, Vector4.Distance(atSnap[i], after[i]));
        }

        largest.Should().BeLessThanOrEqualTo(1e-6f, "a cell without history takes the new lobes");
    }

    /// <summary>
    /// The blend ends after <see cref="BlendFrames"/> frames: the frame after the last blended one shows the same lobes as
    /// a frame long after the snap.
    /// </summary>
    [Fact]
    public void TheBlendEndsAfterEightFrames()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            RenderSnapshot scene = LitRoom(renderer);
            Render(renderer: renderer, scene: scene, eyeZ: 0.49f, frames: 8);
            Render(renderer: renderer, scene: scene, eyeZ: 0.51f, frames: BlendFrames);
            Vector4[] ended = renderer.ReadVolumeFiltered();
            Render(renderer: renderer, scene: scene, eyeZ: 0.51f, frames: 4);
            Vector4[] later = renderer.ReadVolumeFiltered();

            float largest = ended.Zip(later, Vector4.Distance).Max();
            largest.Should().BeLessThanOrEqualTo(1e-6f, "the eighth frame after the snap shows the new lobes whole");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // The outer grid's filtered lobes after 8 frames at z = 0.49 m, at the first frame at 0.51 m, and after 16 frames at
    // 0.51 m, and the outer grid's move along z between the first and the second placement, in cells.
    private static (Vector4[] Before, Vector4[] AtSnap, Vector4[] After, int Shift) LobesAcrossTheSnap()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            RenderSnapshot scene = LitRoom(renderer);
            Render(renderer: renderer, scene: scene, eyeZ: 0.49f, frames: 8);
            Vector4[] before = renderer.ReadVolumeFiltered();
            Vector4 gridBefore = renderer.ReadVolumeGrids()[Outer];
            Render(renderer: renderer, scene: scene, eyeZ: 0.51f, frames: 1);
            Vector4[] atSnap = renderer.ReadVolumeFiltered();
            Vector4 gridAfter = renderer.ReadVolumeGrids()[Outer];
            Render(renderer: renderer, scene: scene, eyeZ: 0.51f, frames: 2 * BlendFrames);
            Vector4[] after = renderer.ReadVolumeFiltered();
            // The grids' corners are relative to the eye, which moved by 0.02 m.
            int shift = (int)MathF.Round((gridAfter.Z + 0.51f - gridBefore.Z - 0.49f) / gridBefore.W);
            shift.Should().Be(1, "the eye crosses the outer grid's snap at 0.5 m");
            return (before, atSnap, after, shift);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // A gray room 6 m wide, 4 m high and 14 m long along z around the eye, lit by a red glowing panel at its -z end and a
    // white one at its +z end, so that the outer grid's lobes vary along z.
    private static RenderSnapshot LitRoom(VulkanRenderer renderer)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId gray = renderer.CreateMaterial(MaterialDesc.Color(new(x: 0.5f, y: 0.5f, z: 0.5f, w: 1), 1));
        MaterialId red = renderer.CreateMaterial(
            new(BaseColor: Vector4.Zero with { W = 1 }, Roughness: 1, Emissive: new(8, 0.5f, 0.5f))
        );
        MaterialId white = renderer.CreateMaterial(
            new(BaseColor: Vector4.Zero with { W = 1 }, Roughness: 1, Emissive: new(3, 3, 3))
        );
        RenderSnapshot scene = Gpu.DarkSnapshot();
        uint entity = 1;
        void Add(MaterialId material, Vector3 center, Vector3 size) =>
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: material,
                    position: center,
                    scale: size,
                    chainDepth: TestChains.CamerasFrame,
                    entity: entity++
                )
            );
        Add(material: gray, center: new(0, -1.5f, 0), size: new(6, 0.08f, 14));
        Add(material: gray, center: new(0, 2.5f, 0), size: new(6, 0.08f, 14));
        Add(material: gray, center: new(-3, 0.5f, 0), size: new(0.08f, 4, 14));
        Add(material: gray, center: new(3, 0.5f, 0), size: new(0.08f, 4, 14));
        Add(material: red, center: new(0, 0.5f, -7), size: new(6, 4, 0.08f));
        Add(material: white, center: new(0, 0.5f, 7), size: new(6, 4, 0.08f));
        return scene;
    }

    private static void Render(VulkanRenderer renderer, RenderSnapshot scene, float eyeZ, int frames)
    {
        scene.Camera.Position = new(0, 0, eyeZ);
        scene.Camera.PreviousPosition = scene.Camera.Position;
        for (int frame = 0; frame < frames; frame++)
            renderer.Render(scene, 1f);
    }

    // The index of a lobe of the outer grid's cell (x, y, z) in the filtered lobes (volume.glsl, volume.filtered).
    private static int LobeIndex(int x, int y, int z, int lobe) =>
        (VolumeSweepLayout.FirstCellOf(Outer) + VolumeSweepLayout.CellIndex(Outer, (x, y, z))) * 12 + lobe;
}
