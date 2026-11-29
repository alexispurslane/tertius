using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Where the directional light volume evaluates the lights for a surface's first bounce (issue #73): once per cell face
/// with paint, at the area-weighted place of the face's surface along the face's axis, at the cell's center along the
/// other two axes, a tenth of a cell off the surface. These tests pin what that one place gives a face that holds two
/// surfaces.
///
/// The camera looks along -Z from the origin. A white receiver panel 3 m ahead reads the 0.5 m grid. The 0.5 m cell at
/// x 0 to 0.5 m, y -1 to -0.5 m and z -2.5 to -2 m, just beyond the 0.25 m grid, holds two thin panels that face the
/// receiver: a red one whose face lies at z -2.48 m, near the cell's far side, and a gray one at z -2.04 m, near its
/// near side. A star below and ahead lights faces that look along -Z or -Y; the panels are 5 mm thick, so their faces
/// that look down hold little area. The gray paint keeps 2% of the white light in every channel (the restraint, #42), so
/// the receiver's red minus its green is the red panel's wash alone.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeEstimatePlaceTests
{
    // Toward the star: steeply below and ahead, so that the light to a face crosses a plane 0.3 m lower 0.15 m further
    // along -Z, and the light to the panels passes below the receiver.
    private static readonly Vector3 BelowAndAhead = Vector3.Normalize(new(0, -1, -0.5f));

    private readonly record struct Panel(Vector3 Center, Vector3 Size, Vector4 Color);

    /// <summary>The red panel: its face toward the receiver at z -2.48 m, x 0.05 to 0.2 m, y -0.95 to -0.55 m.</summary>
    private static readonly Panel RedPanel = new(
        new(0.125f, -0.75f, -2.4775f),
        new(0.15f, 0.4f, 0.005f),
        new(x: 1, y: 0, z: 0, w: 1)
    );

    /// <summary>The gray panel: its face toward the receiver at z -2.04 m, x 0.25 to 0.45 m, y -0.95 to -0.55 m.</summary>
    private static readonly Panel GrayPanel = new(
        new(0.35f, -0.75f, -2.0375f),
        new(0.2f, 0.4f, 0.005f),
        new(x: 1, y: 1, z: 1, w: 1)
    );

    /// <summary>
    /// A black plate at y -1.05 m, below the cell and off the light's path to the receiver, at x -0.1 to 0.6 m and z
    /// -2.95 to -2.554 m. The light to a place at the cell's center height (-0.75 m) crosses the plate's height 0.15 m
    /// further along -Z:
    /// <list type="bullet">
    /// <item>the red face's own place, 0.05 m off its surface at z -2.53 m, crosses at -2.68 m, 12.6 cm inside the plate;</item>
    /// <item>the two panels' mean place, about z -2.279 m, crosses at -2.429 m, 12.5 cm beside it.</item>
    /// </list>
    /// Black paint has no paint sums, so the volume takes no estimate for the plate, and it reflects nothing.
    /// </summary>
    private static readonly Panel Plate = new(
        new(0.25f, -1.05f, -2.752f),
        new(0.7f, 0.02f, 0.396f),
        new(x: 0, y: 0, z: 0, w: 1)
    );

    private static VulkanRenderer CreateRenderer() =>
        VulkanRenderer.CreateHeadless(
            new RendererOptions
            {
                Width = 64,
                Height = 64,
                WarmUpFrames = 0,
                Validation = true,
                Upscaling = new NoUpscaling(),
                Exposure = new FixedExposure(0),
                EnvironmentMap = new NoEnvironmentMap(),
                ScreenTrace = new NoScreenTrace(),
                LightVolume = true,
                Impostors = false,
            }
        );

    /// <summary>The receiver's red minus its green at its center pixel, with the receiver and <paramref name="panels"/>.</summary>
    private static float ReceiverRedWash(IEnumerable<Panel> panels)
    {
        VulkanRenderer renderer = CreateRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            RenderSnapshot scene = Gpu.Snapshot(BelowAndAhead);
            scene.Ambient = default;
            scene.Lights.Clear();
            scene.Lights.Add(
                Gpu.StarLight(
                    direction: BelowAndAhead,
                    irradiance: 20,
                    angularRadius: Gpu.StarAngularRadius,
                    color: Vector3.One,
                    chainDepth: TestChains.Root
                )
            );
            Panel receiver = new(new(0, 0, -3), new(3, 3, 0.08f), Vector4.One);
            uint entity = 1;
            foreach (Panel panel in panels.Prepend(receiver))
            {
                MaterialId material = renderer.CreateMaterial(new(BaseColor: panel.Color, Roughness: 1));
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: material,
                        position: panel.Center,
                        scale: panel.Size,
                        chainDepth: TestChains.CamerasFrame,
                        flags: RenderFlags.CastsShadow,
                        radius: 0.5f * panel.Size.Length(),
                        entity: entity++
                    )
                );
            }

            scene.Time += 1.0 / 60;
            renderer.Render(scene, 1f);
            float[] hdr = renderer.ReadHdr();
            Vector2 pixel = Gpu.Project(
                point: new(0, 0, receiver.Center.Z + receiver.Size.Z / 2),
                width: 64,
                height: 64
            );
            int i = 4 * ((int)pixel.Y * 64 + (int)pixel.X);
            return hdr[i] - hdr[i + 1];
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A PIN of the known limit, not a wish: the right value is near 0. Alone in its cell, the shadowed red panel's face
    /// takes its light at its own place, in the plate's shadow. With the gray panel in the same cell and on the same side,
    /// the face's one place is the two surfaces' mean, beside the plate's shadow, so the red panel sends most of its
    /// lit wash. A change that gives each surface its own light fails here; then this test becomes the statement that
    /// the shadowed red panel sends no wash beside the gray panel either.
    /// </summary>
    [Fact]
    public void TwoSurfacesOfOneSideInOneCellShareTheLightAtTheirMeanPlace()
    {
        float lit = ReceiverRedWash([RedPanel, GrayPanel]);
        lit.Should().BeGreaterThan(1e-3f, "a sunlit red panel washes the receiver red");

        float alone = ReceiverRedWash([RedPanel, Plate]);
        float beside = ReceiverRedWash([RedPanel, GrayPanel, Plate]);

        (alone / lit).Should().BeLessThan(0.2f, "alone in its cell, the red panel takes the light of its own place");
        // Measured 0.57 on the Mac (#73): less than the whole lit wash, because the mean place's light is partly in the
        // plate's filtered shadow, but well above the red panel's own light.
        (beside / lit)
            .Should()
            .BeGreaterThan(0.4f, "beside the gray panel, the red panel takes the light of the two panels' mean place");
    }


}
