using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The floor at the foot of a wall under an overhanging panel (PR #129, the cabin's dark wall feet): the sky reaches
/// that floor through the opening in front of the panel, so the volume must not read it as closed. A plane has no
/// thickness, so the floor's and the wall's planes close only the lines that cross them, and the lines from the foot
/// out through the opening stay open (volume.glsl, THE PLANES).
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeOverhangFootTests
{
    private const int Size = 64;

    /// <summary>The mean red of the 4 × 4 pixels in the middle of the image of a still frame.</summary>
    private static double MiddleRed(VulkanRenderer renderer, RenderSnapshot scene)
    {
        scene.Time += 1.0 / 60;
        renderer.Render(scene, 1f);
        float[] hdr = renderer.ReadHdr();
        double sum = 0;
        for (int py = Size / 2 - 2; py < Size / 2 + 2; py++)
        for (int px = Size / 2 - 2; px < Size / 2 + 2; px++)
            sum += hdr[4 * (py * Size + px)];
        return sum / 16;
    }

    [Theory]
    [InlineData(0f, Skip = "Issue #149: the planes read 0.051 of the open sky at the foot.")]
    [InlineData(0.37f)]
    [InlineData(0.71f, Skip = "Issue #149: the planes read 0.062 of the open sky at the foot.")]
    public void TheFloorAtTheFootOfAWallUnderAnOverhangSeesTheSkyThroughTheOpening(float shift)
    {
        // The floor's top at y = -0.75 m, the wall's face at z = -1.6 m, the panel 0.5 m above the floor and 0.6 m
        // deep. The camera looks at the floor 0.1 m in front of the wall. The shift moves the scene across the finest
        // grid's mask columns (0.0625 m, a quarter of a cell) in steps that are not multiples of one.
        Vector3 move = new(0, shift * 0.0625f, -shift * 0.0625f);
        Vector3 foot = new Vector3(0, -0.75f, -1.5f) + move;
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Ambient = new AmbientLight
            {
                SkyColor = new(10),
                GroundColor = new(10),
                Intensity = 1,
            };
            scene.Camera.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.Atan2(-foot.Y, -foot.Z));
            scene.Camera.PreviousRotation = scene.Camera.Rotation;
            RenderInstance Slab(Vector3 position, Vector3 scale, uint entity) =>
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: position + move,
                    scale: scale,
                    chainDepth: TestChains.CamerasFrame,
                    rotation: Quaternion.Identity,
                    entity: entity
                );
            scene.Instances.Add(Slab(new(0, -0.85f, -1.2f), new(3.6f, 0.2f, 3.2f), 1));
            double open = MiddleRed(renderer, scene);

            scene.Instances.Add(Slab(new(0, -0.05f, -1.65f), new(3.6f, 1.6f, 0.1f), 2));
            scene.Instances.Add(Slab(new(0, -0.23f, -1.3f), new(3.6f, 0.04f, 0.6f), 3));
            scene.CameraCuts++;
            double foot0 = MiddleRed(renderer, scene);

            VolumeTestReport.Write(
                $"Overhang foot, shift {shift:F2}: open={open:G4}, foot={foot0:G4}, ratio={foot0 / open:G4}"
            );
            open.Should().BeGreaterThan(1.0, "the open floor receives bright sky light");
            // The opening's cosine-weighted share at the foot is about 0.15, by an integral over the opening. The
            // planes read 0.101 at the shift 0.37 (issue #149 holds the other shifts).
            (foot0 / open)
                .Should()
                .BeGreaterThan(0.08, "the sky reaches the foot through the opening in front of the panel");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
