using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Where the directional light volume evaluates the lights for a surface's first bounce (issues #73, #80 and #171): once
/// per group with paint of each kept plane, at the area-weighted place of the group's surfaces in its cell, 5 cm off the
/// surface. These tests pin what that place gives two surfaces in one cell.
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

        /// <summary>Whether the panel moves: it stood 1 cm further along -x a tick ago, so it is not at rest.</summary>
        public bool Moves { get; init; }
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
                ScreenProbes = false,
                Impostors = false,
            }
        );

    /// <summary>
    /// The receiver's red minus its green at its center pixel, with the receiver at <paramref name="receiverZ"/> and
    /// <paramref name="panels"/>.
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
                RenderInstance instance = Gpu.Instance(
                    mesh: box,
                    material: material,
                    position: panel.Center,
                    scale: panel.Size,
                    rotation: panel.Rotation,
                    chainDepth: TestChains.CamerasFrame,
                    flags: RenderFlags.CastsShadow,
                    radius: 0.5f * panel.Size.Length(),
                    entity: entity++
                );
                if (panel.Moves)
                    instance.PreviousPosition -= new Vector3(0.01f, 0, 0);
                scene.Instances.Add(instance);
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
    /// Issue #80: the red panel near the cell's far side and the gray panel near its near side face the same way in one
    /// cell, but they lie in different thirds of the cell along their facing's axis, so each has its own plane, lit at
    /// its own place (volume.glsl, THE PLANE'S SURFACE). In the plate's shadow, the red panel sends little of its lit wash
    /// beside the gray panel, as it does alone. The faces before #171 lit both panels at their mean place, beside the
    /// shadow: 0.57 of the lit wash on the Mac (#73).
    /// </summary>
    [Fact]
    public void TwoSurfacesOfOneSideInOneCellKeepTheirOwnLight()
    {
        float lit = ReceiverRedWash([RedPanel, GrayPanel]);
        lit.Should().BeGreaterThan(1e-3f, "a sunlit red panel washes the receiver red");

        float alone = ReceiverRedWash([RedPanel, Plate]);
        float beside = ReceiverRedWash([RedPanel, GrayPanel, Plate]);

        (alone / lit).Should().BeLessThan(0.2f, "alone in its cell, the red panel takes the light of its own place");
        (beside / lit)
            .Should()
            .BeLessThan(0.2f, "beside the gray panel, the red panel keeps the light of its own place");
    }

    /// <summary>
    /// The gray panel moved beside the red panel: its face toward the receiver at z -2.48 m, in the red panel's third of
    /// the cell, at x 0.25 to 0.45 m, so the two panels share one bin and one plane.
    /// </summary>
    private static readonly Panel GrayPanelInTheRedPanelsBin = GrayPanel with { Center = new(0.35f, -0.75f, -2.4775f) };

    /// <summary>
    /// Issue #93 within one plane: a moving red panel and a gray wall at rest share one bin, and so one plane, but each
    /// group of the plane takes the light at its own place (volume.glsl, THE TWO GROUPS). The plate's shadow covers the red
    /// panel's place and not the gray panel's, so the moving red panel sends little of its lit wash. Both at rest, the two
    /// panels share one group and its light at their mean place, beside the shadow: a PIN of the bin's known limit, not a
    /// wish; a change that gives each surface of one bin its own light fails here.
    /// </summary>
    [Fact]
    public void AMoverBesideALitWallInOnePlaneKeepsItsOwnLight()
    {
        Panel moving = RedPanel with { Moves = true };
        float lit = ReceiverRedWash([moving, GrayPanelInTheRedPanelsBin]);
        lit.Should().BeGreaterThan(1e-3f, "a sunlit moving red panel washes the receiver red");

        float mover = ReceiverRedWash([moving, GrayPanelInTheRedPanelsBin, PlateLeftOfTheCellsCenter]);
        float atRest = ReceiverRedWash([RedPanel, GrayPanelInTheRedPanelsBin, PlateLeftOfTheCellsCenter]);

        (mover / lit).Should().BeLessThan(0.2f, "the moving red panel takes the light of its own place in the shadow");
        (atRest / lit)
            .Should()
            .BeGreaterThan(
                0.4f,
                "at rest, the red panel takes the light of the two panels' mean place, beside the shadow"
            );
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
    /// The plane's place holds all three axes, not only the one along its normal (#73's three words): the red panel alone
    /// in its cell, with a shadow edge that runs across the face between the panel and the cell's center, takes the light
    /// of its own place in the shadow. A place along the normal alone, with the cell's center across the face, as the
    /// one-word place of c54fa78d4 had, would stand outside the shadow and send most of the lit wash.
    /// </summary>
    [Fact]
    public void APlaneTakesItsLightAtItsSurfacesPlaceAcrossTheCellNotAtTheCellsCenter()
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
    /// </summary>
    [Fact]
    public void TheEstimateStandsFiveCentimetresOffItsSurfaceAlsoInTheMetreGrid()
    {
        const float receiverZ = -5.75f;
        Panel red = RedPanel with { Center = RedPanel.Center + new Vector3(0, 0, -2.5f) };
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
    /// A plane takes its light on the summed normal of its captured surface, not on its facing's axis (#73): the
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
