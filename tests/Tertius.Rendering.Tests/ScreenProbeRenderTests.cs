using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The screen probes of issue #223 (<see cref="RendererOptions.ScreenProbes"/>): probes on the visible surfaces gather the
/// light of hardware rays, and each hit is lit as the direct pass lights a pixel. The camera stands at the origin.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ScreenProbeRenderTests
{
    private const int Width = 320;
    private const int Height = 180;

    private static readonly MaterialDesc White = new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0);
    private static readonly MaterialDesc Black = new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0);

    private static VulkanRenderer Renderer(bool screenProbes) =>
        Gpu.Headless(width: Width, height: Height, exposure: new FixedExposure(0), screenProbes: screenProbes);

    private static RenderInstance Slab(MeshId box, MaterialId material, Vector3 min, Vector3 max, uint entity) =>
        Gpu.Instance(
            mesh: box,
            material: material,
            position: (min + max) / 2,
            scale: max - min,
            chainDepth: TestChains.CamerasFrame,
            flags: RenderFlags.CastsShadow,
            entity: entity
        );

    private static float Luminance(float[] rgba, int at) =>
        0.2126f * rgba[at] + 0.7152f * rgba[at + 1] + 0.0722f * rgba[at + 2];

    /// <summary>
    /// The camera stands inside a closed box of walls 10 cm thick on a white floor, under the star and the ambient sky.
    /// No light reaches the inside: the probes' rays meet only the box's dark inner faces, so the inside stays dark where
    /// the closed forms of the environment light it.
    /// </summary>
    [Fact]
    public void TheInsideOfAClosedBoxOnALitFloorStaysDark()
    {
        float lit = MeanLuminanceInsideTheBox(screenProbes: false);
        float probed = MeanLuminanceInsideTheBox(screenProbes: true);
        lit.Should().BeGreaterThan(0.05f, "the ambient light of the closed forms reaches the box's inner faces");
        probed.Should().BeLessThan(0.01f * lit, "no ray from inside the closed box reaches a lit surface or the sky");
    }

    private static float MeanLuminanceInsideTheBox(bool screenProbes)
    {
        VulkanRenderer renderer = Renderer(screenProbes);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            RenderSnapshot scene = Gpu.Snapshot(Vector3.Normalize(new(0.3f, 1, 0.2f)));
            Vector3 inner0 = new(-1, -1, -2),
                inner1 = new(1, 1, 0.5f);
            const float Wall = 0.1f;
            Vector3 outer0 = inner0 - new Vector3(Wall),
                outer1 = inner1 + new Vector3(Wall);
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: white,
                    min: new(-20, outer0.Y - 0.2f, -20),
                    max: new(20, outer0.Y, 20),
                    entity: 1
                )
            );
            scene.Instances.Add(
                Slab(box: box, material: white, min: outer0, max: outer1 with { X = inner0.X }, entity: 2)
            );
            scene.Instances.Add(
                Slab(box: box, material: white, min: outer0 with { X = inner1.X }, max: outer1, entity: 3)
            );
            scene.Instances.Add(
                Slab(box: box, material: white, min: outer0, max: outer1 with { Y = inner0.Y }, entity: 4)
            );
            scene.Instances.Add(
                Slab(box: box, material: white, min: outer0 with { Y = inner1.Y }, max: outer1, entity: 5)
            );
            scene.Instances.Add(
                Slab(box: box, material: white, min: outer0, max: outer1 with { Z = inner0.Z }, entity: 6)
            );
            scene.Instances.Add(
                Slab(box: box, material: white, min: outer0 with { Z = inner1.Z }, max: outer1, entity: 7)
            );
            for (int frame = 0; frame < 3; frame++)
                renderer.Render(scene, 1f);
            float[] hdr = renderer.ReadHdr();
            double sum = 0;
            for (int at = 0; at < hdr.Length; at += 4)
                sum += Luminance(hdr, at);
            return (float)(sum / (hdr.Length / 4));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A white wall 4 m ahead faces the camera and the star behind it, over a black floor. The rays of the floor's probes
    /// that meet the wall carry the light that the direct pass gives the wall's pixels: the hit is lit as a pixel is.
    /// </summary>
    [Fact]
    public void ARayThatHitsALitWallCarriesTheLightThatTheDirectPassGivesTheWall()
    {
        VulkanRenderer renderer = Renderer(screenProbes: true);
        try
        {
            renderer.ScreenProbeFilterPasses = 0;
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            MaterialId black = renderer.CreateMaterial(Black);
            RenderSnapshot scene = Gpu.Snapshot(Vector3.Normalize(new(0, 0.3f, 1)));
            scene.Ambient = default;
            Quaternion camera = Gpu.PitchDown(15 * MathF.PI / 180);
            scene.Camera.Rotation = camera;
            scene.Camera.PreviousRotation = camera;
            scene.Instances.Add(
                Slab(box: box, material: black, min: new(-200, -1.2f, -4), max: new(200, -1, 1), entity: 1)
            );
            scene.Instances.Add(
                Slab(box: box, material: white, min: new(-200, -1.2f, -4.2f), max: new(200, 200, -4), entity: 2)
            );
            for (int frame = 0; frame < 3; frame++)
                renderer.Render(scene, 1f);

            float[] direct = renderer.ReadDirectDiffuse();
            Vector2 pixel = Gpu.Project(point: new(0, 0.5f, -4), cameraRotation: camera, width: Width, height: Height);
            int wallAt = 4 * ((int)pixel.Y * Width + (int)pixel.X);
            float wall = Luminance(direct, wallAt);
            wall.Should().BeGreaterThan(0.05f, "the star lights the wall's pixel");

            (float[] records, float[] cells) = renderer.ReadScreenProbes();
            var hits = new List<float>();
            for (int probe = 0; probe < records.Length / 8; probe++)
            {
                bool onTheFloor = records[8 * probe + 3] > 0 && records[8 * probe + 5] > 0.99f;
                if (!onTheFloor)
                    continue;
                for (int cell = 0; cell < 64; cell++)
                {
                    float light = Luminance(cells, 4 * (64 * probe + cell));
                    if (light > 0.05f * wall)
                        hits.Add(light / wall);
                }
            }
            hits.Count.Should().BeGreaterThan(200, "many of the floor probes' rays meet the wall");
            hits.Should().AllSatisfy(ratio => ratio.Should().BeApproximately(1, 0.02f, "a hit is lit as a pixel is"));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
