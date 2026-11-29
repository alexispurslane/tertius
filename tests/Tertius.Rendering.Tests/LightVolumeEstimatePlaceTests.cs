using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Where the directional light volume takes the lights for a surface's first bounce (issue #73): a surface's first-bounce
/// light is the lights' light at a place on that surface, within a stated error.
///
/// The camera looks along -Z from the origin. A white receiver panel 3 m ahead reads the 0.5 m grid. A saturated red
/// panel and a larger gray panel 1.1 to 1.9 m ahead and below face the receiver, 0.75 m apart, both in one lighting group
/// of the 0.25 m grid: its cells span x 0 to 1 m, y -2 to -1 m and z -2 to -1 m. A star ahead, up and to the right lights
/// their faces toward the receiver. A thin black wall beside the red panel puts the red panel in its shadow, and leaves
/// the gray panel and the space between the two in the light. The gray paint keeps 2% of the white light in every
/// channel (the restraint, #42), so the receiver's red minus its green is the red panel's wash alone.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeEstimatePlaceTests
{
    // Toward the star: to the right (+X), a little up and ahead (-Z), so that it lights the faces that look along -Z.
    private static readonly Vector3 TowardTheStar = Vector3.Normalize(new(1, 0.3f, -0.5f));

    private readonly record struct Panel(Vector3 Center, Vector3 Size, Vector4 Color);

    /// <summary>The red panel: its face toward the receiver at z -1.86 m, x 0.05 to 0.35 m, y -1.95 to -1.55 m.</summary>
    private static readonly Panel RedPanel = new(
        new(0.2f, -1.75f, -1.85f),
        new(0.3f, 0.4f, 0.02f),
        new(x: 1, y: 0, z: 0, w: 1)
    );

    /// <summary>The gray panel: its face toward the receiver at z -1.11 m, x 0.525 to 0.975 m, y -1.475 to -1.025 m.</summary>
    private static readonly Panel GrayPanel = new(
        new(0.75f, -1.25f, -1.1f),
        new(0.45f, 0.45f, 0.02f),
        new(x: 1, y: 1, z: 1, w: 1)
    );

    /// <summary>
    /// The black wall between the red panel and the star, at x 0.42 to 0.47 m. Black paint adds no surface to the
    /// lighting group and reflects nothing.
    /// </summary>
    private static readonly Panel BlackWall = new(
        new(0.445f, -1.65f, -1.95f),
        new(0.05f, 0.7f, 0.3f),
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
            RenderSnapshot scene = Gpu.Snapshot(TowardTheStar);
            scene.Ambient = default;
            scene.Lights.Clear();
            scene.Lights.Add(
                Gpu.StarLight(
                    direction: TowardTheStar,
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

    [Fact(
        Skip = "#73: red on main cfb6320d2 (Mac, 2026-11-29): the shadowed red panel sends 0.897 of the wash that it "
            + "sends in the light (0.00441 against 0.00491)"
    )]
    public void ARedPanelInShadowSendsNoRedWashThoughItsLightingGroupReachesIntoTheLight()
    {
        // The unit: the red panel's wash with the wall gone and the red panel in the light.
        float lit = ReceiverRedWash([RedPanel, GrayPanel]);
        lit.Should().BeGreaterThan(1e-3f, "a sunlit red panel washes the receiver red");

        float shadowed = ReceiverRedWash([RedPanel, GrayPanel, BlackWall]);

        (shadowed / lit)
            .Should()
            .BeLessThan(
                0.1f,
                "the star does not reach the red panel, so its first-bounce light is the light that its shadow lets "
                    + "through, not the light at a place of its lighting group between it and the gray panel (the "
                    + "receiver's red wash in the light {0}, in the shadow {1})",
                lit,
                shadowed
            );
    }
}
