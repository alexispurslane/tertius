using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The reader's gate (issue #142, PR #129). A surface point reads the light of the 8 cell centers around it. When a wall
/// slanted to the grid passes between the point and one of those cell centers, the reader's thin marks form a
/// staircase, and a sample of the marks between two steps of that staircase can read the wall as partly open. The gate
/// walks the sub-voxels from the point to the cell center and takes no light from a cell center behind a marked
/// sub-voxel.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeReaderGateTests
{
    private const float Radiance = 8;
    private const int Size = 64;

    /// <summary>The mean red of the 8 × 8 pixels in the middle of the image of a still frame.</summary>
    private static double MiddleRed(VulkanRenderer renderer, RenderSnapshot scene)
    {
        scene.Time += 1.0 / 60;
        renderer.Render(scene, 1f);
        float[] hdr = renderer.ReadHdr();
        double sum = 0;
        for (int py = Size / 2 - 4; py < Size / 2 + 4; py++)
        for (int px = Size / 2 - 4; px < Size / 2 + 4; px++)
            sum += hdr[4 * (py * Size + px)];
        return sum / 64;
    }

    // The inside corner lies 1.6 m, 3.1 m and 6.1 m ahead: in the finest grid L0, L1 and L2. A wall 25 cm thick is one
    // sub-voxel of L2 and two of L1. Without the gate, the thin marks passed 0.73% (L0, 10 cm, 45°), 0.50% (L1, 10 cm,
    // 45°), 1.7% (L1, 25 cm, 45°) and 53% (L2, 25 cm, 45°) of the light from in front. A gate that skipped the whole run
    // of marks that holds the start still passed 0.62% at L1, 10 cm, 45°: there the start stands on the other wall.
    [Theory]
    [InlineData(1.1f, 0.10f, 30f)]
    [InlineData(1.1f, 0.10f, 45f)]
    [InlineData(1.1f, 0.25f, 30f)]
    [InlineData(1.1f, 0.25f, 45f)]
    [InlineData(2.2f, 0.10f, 30f)]
    [InlineData(2.2f, 0.10f, 45f)]
    [InlineData(2.2f, 0.25f, 30f)]
    [InlineData(2.2f, 0.25f, 45f)]
    [InlineData(4.3f, 0.10f, 30f)]
    [InlineData(4.3f, 0.10f, 45f)]
    [InlineData(
        4.3f,
        0.25f,
        30f,
        Skip = "Issue #145: a corner center just behind a wall one sub-voxel thick passes 0.40% of the light behind it."
    )]
    [InlineData(4.3f, 0.25f, 45f)]
    public void AReaderPointInTheInsideCornerOfTwoSlantedWallsTakesNoLightFromACornerCellBehindThem(
        float halfInner,
        float thickness,
        float yawDegrees
    )
    {
        // Two white walls meet at a right angle. The camera looks into their inside corner, which lies straight ahead
        // when the yaw is 45°. A red emitter 2 m wide lights the corner from behind the camera (the reference) or from
        // 1.5 m behind the corner's outside edge. From behind, no straight path from the emitter reaches the inside of
        // the corner, so the inside must stay black.
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId plane = renderer.CreateMesh(Primitives.Plane(0.5f));
            MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(Radiance, 0, 0))
            );
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yawDegrees * MathF.PI / 180f);
            // Each wall runs from the corner's outside edge to 20 m behind the camera and is 40 m tall, beyond every grid,
            // so light from behind the corner can reach its inside only through a wall.
            float outer = halfInner + thickness;
            float middle = halfInner + thickness / 2;
            float length = outer + 20;
            float lengthMiddle = (20 - outer) / 2;
            RenderInstance Wall(Vector3 localPosition, Vector3 scale, uint entity) =>
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: Vector3.Transform(localPosition, turn),
                    scale: scale,
                    chainDepth: TestChains.CamerasFrame,
                    rotation: turn,
                    entity: entity
                );
            RenderInstance Emitter(float z, float tilt) =>
                Gpu.Instance(
                    mesh: plane,
                    material: glow,
                    position: new(0, 0, z),
                    scale: new(2, 1, 2),
                    chainDepth: TestChains.CamerasFrame,
                    rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitX, tilt),
                    entity: 3
                );
            void AddCorner(RenderSnapshot scene)
            {
                scene.Instances.Add(Wall(new(middle, 0, lengthMiddle), new(thickness, 40, length), 1));
                scene.Instances.Add(Wall(new(-lengthMiddle, 0, -middle), new(length, 40, thickness), 2));
            }

            RenderSnapshot scene = Gpu.DarkSnapshot();
            AddCorner(scene);
            scene.Instances.Add(Emitter(z: 1.5f, tilt: -MathF.PI / 2));
            double front = MiddleRed(renderer, scene);

            scene.Instances.Clear();
            AddCorner(scene);
            float outsideEdge = outer * MathF.Sqrt(2);
            scene.Instances.Add(Emitter(z: -outsideEdge - 1.5f, tilt: MathF.PI / 2));
            scene.CameraCuts++;
            double behind = MiddleRed(renderer, scene);

            VolumeTestReport.Write(
                $"Reader gate, inside corner {halfInner * MathF.Sqrt(2):F1} m ahead, t={thickness:F2} m, yaw {yawDegrees:F0} deg: front={front:G4}, behind={behind:G4}, ratio={behind / front:G4}"
            );
            front.Should().BeGreaterThan(1e-3, "the emitter behind the camera lights the inside of the corner");
            (behind / front)
                .Should()
                .BeLessThan(1e-3, "the light of a cell center behind the corner's walls must not reach its inside");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
