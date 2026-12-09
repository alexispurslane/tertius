using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Where the directional light volume evaluates the lights for a surface's first bounce (issue #73): once per cell face
/// with paint, at the area-weighted place of the face's surface in its cell, 5 cm off the surface. These
/// tests pin what that one place gives a face that holds two surfaces.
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

    private readonly record struct Panel(Vector3 Center, Vector3 Size, Vector4 Color)
    {
        public Quaternion? Rotation { get; init; }
    }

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
        Gpu.CreateHeadless(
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

    /// <summary>
    /// The receiver's red minus its green at the pixel 0.25 m above the red panel's middle, at x 0.125 m and y −0.5 m, with
    /// the receiver at <paramref name="receiverZ"/> and <paramref name="panels"/>. The receiver's points there read the
    /// cells in front of them whose rays (±1, ±1, 3) meet the red panel (THE TRACE, volume_trace.glsl), and the camera sees
    /// them past the panel. The receiver's center, 0.76 m from the panel, reads cells whose rays all pass it.
    /// </summary>
    private static float ReceiverRedWash(IEnumerable<Panel> panels, float receiverZ = -3)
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
            Panel receiver = new(new(0, 0, receiverZ), new(3, 3, 0.08f), Vector4.One);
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
                        rotation: panel.Rotation,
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
                point: new(RedPanel.Center.X, -0.5f, receiver.Center.Z + receiver.Size.Z / 2),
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
    /// the shadowed red panel sends no wash beside the gray panel either. Issue #80 tracks this limit.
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

    /// <summary>
    /// A black plate below the cell like <see cref="Plate"/>, but only at x -0.1 to 0.14 m. The light has no x component,
    /// so the plate's edge at x 0.14 m lies between the red panel's own place, at x 0.125 m, and the cell's center across
    /// the face, at x 0.25 m. On the Mac (#73), a plate's shadow reached about 4.5 cm past its edge, here to x 0.185 m:
    /// the panel's place lies 6 cm inside the shadow, and the cell's center 6.5 cm outside it.
    /// </summary>
    private static readonly Panel PlateLeftOfTheCellsCenter = new(
        new(0.02f, -1.05f, -2.752f),
        new(0.24f, 0.02f, 0.396f),
        new(x: 0, y: 0, z: 0, w: 1)
    );

    /// <summary>
    /// The face's place holds all three axes, not only the one along its normal (#73's three words): the red panel alone
    /// in its cell, with a shadow edge that runs across the face between the panel and the cell's center, takes the light
    /// of its own place in the shadow. A place along the normal alone, with the cell's center across the face, as the
    /// one-word place of c54fa78d4 had, would stand outside the shadow and send most of the lit wash.
    /// </summary>
    [Fact]
    public void AFaceTakesItsLightAtItsSurfacesPlaceAcrossTheFaceNotAtTheCellsCenter()
    {
        float lit = ReceiverRedWash([RedPanel]);
        lit.Should().BeGreaterThan(1e-3f, "a sunlit red panel washes the receiver red");

        float shadowedAcross = ReceiverRedWash([RedPanel, PlateLeftOfTheCellsCenter]);

        (shadowedAcross / lit)
            .Should()
            .BeLessThan(
                0.2f,
                "the red panel's place across the face lies in the shadow of the plate left of the cell's center"
            );
    }

    /// <summary>
    /// The stand-off is one length, 5 cm, in every grid (#73), so in the 1 m grid it is not a tenth of the cell. The red
    /// panel stands 2.5 m further away than in the tests above, alone in the 1 m cell at x 0 to 1 m, y -1 to 0 m and z
    /// -5 to -4 m, with the receiver at z -5.75 m so the 1 m cell center at z -5.5 m lies in front of the receiver's face
    /// (z -5.71 m) and in front of the red panel (z -4.98 m). The light to its place crosses the plates' height, y -1.05 m, 0.15 m
    /// further along -Z: at z -5.18 m from a place 5 cm off the panel, at -5.13 m from a place on the panel, and at
    /// -5.23 m from a place a tenth of the cell (10 cm) off it. On the Mac (#73), a black plate's shadow reached about
    /// 4.5 cm past its edge at that height: a plate beyond z -5.22 m shadowed the 5 cm place and one beyond -5.23 m did
    /// not; a plate nearer than -5.13 m shadowed it and one nearer than -5.12 m did not.
    /// The panel reaches from x 0.05 to 0.55 m, so that the rays (±1, ±1, 3) of the 1 m grid's cells meet it (THE TRACE,
    /// volume_trace.glsl). The 0.15 m panel of the tests above lay between them.
    /// </summary>
    [Fact]
    public void TheEstimateStandsFiveCentimetresOffItsSurfaceAlsoInTheMetreGrid()
    {
        const float receiverZ = -5.75f;
        Panel red = RedPanel with
        {
            Center = RedPanel.Center + new Vector3(0.175f, 0, -2.5f),
            Size = RedPanel.Size with { X = 0.5f },
        };
        static Panel PlateAlongZ(float from, float to) =>
            new(new(0.25f, -1.05f, (from + to) / 2), new(0.7f, 0.02f, to - from), new(x: 0, y: 0, z: 0, w: 1));

        float lit = ReceiverRedWash([red], receiverZ);
        lit.Should().BeGreaterThan(1e-4f, "a sunlit red panel in the 1 m grid washes the receiver red");

        // With 1-texel cascade normal offset and the 5/8 lit-side shadow rule, the 5 cm stand-off clears -5.32 m
        // (1.00 of lit) while a 10 cm stand-off still falls in that plate's blur (~0.63 of lit).
        float beyondTheTenth = ReceiverRedWash([red, PlateAlongZ(-5.6f, -5.32f)], receiverZ);
        float beforeTheSurface = ReceiverRedWash([red, PlateAlongZ(-5.105f, -4.9f)], receiverZ);
        float overThePlace = ReceiverRedWash([red, PlateAlongZ(-5.6f, -5.2f)], receiverZ);

        (overThePlace / lit).Should().BeLessThan(0.2f, "a plate whose shadow covers the 5 cm place darkens the wash");
        (beyondTheTenth / lit)
            .Should()
            .BeGreaterThan(
                0.8f,
                "the place stands 5 cm off, short of the plate that shadows a place a tenth of a cell off"
            );
        (beforeTheSurface / lit)
            .Should()
            .BeGreaterThan(0.8f, "the place stands 5 cm off, beyond the plate that shadows a place on the surface");
    }

    /// <summary>
    /// A face takes its light on the summed normal of its captured surface, not on its cell face's axis (#73): the
    /// shading's diffuse cosine reads that normal. A red panel 0.2 m tall, alone in its cell, faces the receiver
    /// upright and then tilted 30° toward the star, about x. Upright, its normal (0, 0, -1) meets the light at a cosine
    /// of 0.447. Tilted, its normal (0, -0.5, -0.866) meets it at 0.834, while its cell face's axis stays -Z. On the Mac
    /// (#73), the tilted panel's wash was 0.93 of the upright one's with the summed normal, and 0.50 when the shading took
    /// the cell face's axis, so the bound lies between the two.
    /// </summary>
    [Fact(
        Skip = "Issue #147: the panel's edge planes close every visibility line of its lit face but the one straight ahead."
    )]
    public void ATiltedFaceTakesItsLightOnItsSurfacesNormalNotOnItsCellFacesAxis()
    {
        Panel upright = new(new(0.125f, -0.75f, -2.4f), new(0.15f, 0.2f, 0.005f), new(x: 1, y: 0, z: 0, w: 1));
        Panel tilted = upright with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 6) };

        float flat = ReceiverRedWash([upright]);
        float turned = ReceiverRedWash([tilted]);
        VolumeTestReport.Write($"tilted face / upright face: {turned / flat:G4}");

        flat.Should().BeGreaterThan(1e-4f, "a sunlit red panel washes the receiver red");
        (turned / flat)
            .Should()
            .BeGreaterThan(
                0.75f,
                "the tilted panel takes its light on its own normal, which faces the star more than its axis"
            );
    }
}
