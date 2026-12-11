using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The light that the coarse grids of the directional light volume inherit from surfaces in a finer grid: each surface's
/// direct light is evaluated and restrained once, in the finest grid that holds it, and a coarse receiver sees it with
/// its own color. The camera looks along -Z from the origin. The receiver is a white panel 3 m ahead, past the end of
/// the 0.25 m grid's share (1.625 m from the camera, #75), so it reads the 0.5 m grid at the share 0.5 and the 1 m grid
/// for the rest.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeInheritanceTests
{
    /// <summary>A star up and ahead of the camera: it lights faces that look along -Z and +Y.</summary>
    private static readonly Vector3 StarAheadAndAbove = Vector3.Normalize(new(0, 1, -0.5f));

    private static readonly Vector4 Red = new(x: 1, y: 0, z: 0, w: 1);

    /// <summary>The receiver's center: 3 m ahead, past the 0.25 m grid's share.</summary>
    private const float ReceiverZ = -3;

    private readonly record struct Panel(Vector3 Center, Vector3 Size, Vector4 Color)
    {
        public Vector3 Emission { get; init; }
    }

    /// <summary>
    /// The receiver's red minus green at the center pixel, a measure of red light alone: neutral light adds the same to
    /// both. The panels are boxes of the given sizes, opaque and fully rough. Without the star, only emission lights the
    /// scene.
    /// </summary>
    private static float CenterRedTint(IEnumerable<Panel> panels, bool star = true) =>
        RedTints(panels: panels, camera: default, receiverX: 0, readX: [0], star: star)[0];

    /// <summary>
    /// As <see cref="CenterRedTint"/>, with the camera at <paramref name="camera"/> and the receiver centered at x
    /// <paramref name="receiverX"/> m: its red tint at the pixels that show the points of its front face at each x of
    /// <paramref name="readX"/> (m), at the camera's height.
    /// </summary>
    private static float[] RedTints(
        IEnumerable<Panel> panels,
        Vector3 camera,
        float receiverX,
        float[] readX,
        bool star = true
    )
    {
        VulkanRenderer renderer = Gpu.CreateHeadless(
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
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            RenderSnapshot scene = Gpu.Snapshot(StarAheadAndAbove, starIrradiance: 20);
            scene.Ambient = default;
            if (!star)
                scene.Lights.Clear();
            scene.Camera.Position = camera;
            scene.Camera.PreviousPosition = camera;
            uint entity = 1;
            Panel receiver = new(new(receiverX, camera.Y, ReceiverZ), new(3, 3, 0.08f), Vector4.One);
            foreach (Panel panel in panels.Prepend(receiver))
            {
                MaterialId material = renderer.CreateMaterial(
                    new(BaseColor: panel.Color, Roughness: 1, Emissive: panel.Emission)
                );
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
            return
            [
                .. readX.Select(x =>
                {
                    Vector3 front = new(x, camera.Y, receiver.Center.Z + receiver.Size.Z / 2);
                    Vector2 pixel = Gpu.Project(point: front - camera, width: 64, height: 64);
                    int i = 4 * ((int)pixel.Y * 64 + (int)pixel.X);
                    return hdr[i] - hdr[i + 1];
                }),
            ];
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Three strips 0.23 m wide and 1 m tall, 1.1 m ahead and below the view's center, each in its own 0.25 m column
    /// starting at <paramref name="firstLeft"/>, every 0.5 m: one strip in each 0.5 m cell of a row.
    /// </summary>
    private static IEnumerable<Panel> Strips(float firstLeft, Vector4 color) =>
        Enumerable
            .Range(0, 3)
            .Select(i => new Panel(new(firstLeft + 0.125f + 0.5f * i, -1, -1.1f), new(0.23f, 0.98f, 0.02f), color));

    [Fact]
    public void ANeutralNeighbourInTheSameCoarseCellKeepsAColoredReflectorsTintOnACoarseReceiver()
    {
        float alone = CenterRedTint(Strips(firstLeft: 0.5f, Red));
        float withNeighbours = CenterRedTint(
            Strips(firstLeft: 0.5f, Red).Concat(Strips(firstLeft: 0.75f, Vector4.One))
        );

        alone.Should().BeGreaterThan(1e-4f, "sunlit red strips light the receiver beyond the fine grid");
        withNeighbours
            .Should()
            .BeGreaterThan(
                alone * 0.8f,
                "each strip is restrained in its own 0.25 m cell, not after it mixes with white in the 0.5 m cell"
            );
    }

    [Fact]
    public void AShadowedNeighbourInTheSameCoarseTileDoesNotDarkenASunlitReflectorForACoarseReceiver()
    {
        Panel[] red = [new(new(0.75f, -1, -1.1f), new(0.48f, 0.98f, 0.02f), Red)];
        // A white panel 0.5 m to the side, in the next 1 m tile of the fine grid but the same 2 m tile of the coarse grid,
        // under a horizontal sheet that keeps the star off it.
        Panel[] shadowed =
        [
            new(new(1.5f, -1, -1.1f), new(0.8f, 0.98f, 0.02f), Vector4.One),
            new(new(1.5f, -0.3f, -1.52f), new(0.9f, 0.02f, 0.75f), Vector4.One),
        ];

        float alone = CenterRedTint(red);
        float beside = CenterRedTint(red.Concat(shadowed));

        alone.Should().BeGreaterThan(1e-4f, "a sunlit red panel lights the receiver beyond the fine grid");
        beside
            .Should()
            .BeGreaterThan(alone * 0.8f, "the red panel's direct light comes from its own 1 m tile of the fine grid");
    }

    [Fact(
        Skip = "Issue #147: the reflector's edge plane closes a share of its face's visibility lines that depends on the face's place."
    )]
    public void AReflectorThatCrossesTheFineGridsFaceAsTheCameraMovesKeepsItsLightOnACoarseReceiver()
    {
        // The grids snap to whole cells of the world: the 0.25 m grid spans the camera's x, rounded to 0.25 m, ± 2 m, and the
        // 0.5 m grid the camera's x, rounded to 0.5 m, ± 4 m. Between these camera positions the 0.5 m grid stays put and
        // the 0.25 m grid's +X face moves from 2 m to 2.25 m: the reflector at x 2 to 2.5 lies outside the fine grid, then
        // across its face. Across the face, one 0.5 m cell holds inherited fine surfaces and the coarse grid's own.
        // The receiver and its read point stay fixed in the world, and only the camera moves, to place the grids. The read
        // of #42 moved with the camera, so the two scenes read points 0.15 m apart, across which the red changes. The test
        // asserts at x 0.125, midway between the two cameras, and reports the ratio at both cameras' x too.
        Panel[] red = [new(new(2.25f, -1, -1.1f), new(0.48f, 0.98f, 0.02f), Red)];
        float[] readX = [0.05f, 0.125f, 0.2f];
        float[] outsides = RedTints(panels: red, camera: new(0.05f, 0, 0), receiverX: 0.125f, readX: readX);
        float[] acrosses = RedTints(panels: red, camera: new(0.2f, 0, 0), receiverX: 0.125f, readX: readX);
        for (int i = 0; i < readX.Length; i++)
            VolumeTestReport.Write(
                $"reflector across the fine grid's face / outside, read at x {readX[i]} m: {acrosses[i] / outsides[i]:G4}"
            );
        float outside = outsides[1];
        float across = acrosses[1];

        outside.Should().BeGreaterThan(1e-4f);
        across
            .Should()
            .BeInRange(outside * 0.75f, outside * 1.25f, "each surface counts once, whichever grid holds it");
    }

    /// <summary>
    /// A PIN of the plane model's known limit, not a wish (#171): a parent plane at the fine grid's edge takes its light at
    /// the mean place of all its surfaces, its children's too, because the bins weigh every sample by 1 on every level
    /// (volume.glsl, THE PLANES' LOOK). So its light does not depend on where the camera puts the fine grid's edge. The
    /// camera stands at x 0.26 m. The 0.25 m grid's share (#75) is 1 at the center of its cell x 1.5 to 1.75 m and 0.04
    /// at that of its cell x 1.75 to 2 m. So the red reflector at x 1.51 to 1.99 m lies half in the fine grid, and the
    /// 0.5 m cell x 1.5 to 2 m holds all of it. A sheet above it keeps the star off the fine half alone, at x 1.75 m and
    /// less. The parent plane's place, the mean of both halves at x 1.75 m, lies in the sheet's shadow, which reaches
    /// about 4.5 cm past its edge (#73's stand-off probe), and the reflector sends almost nothing: the sunlit half's light
    /// is lost. The faces before #171 took the parent's light at its own captured half, x 1.87 m, in the sun, and kept
    /// more than 0.25 of the light. A change that lights the parent's surfaces apart fails here.
    /// </summary>
    [Fact]
    public void AParentPlaneAtTheFineGridsEdgeTakesItsLightAtTheMeanPlaceOfAllItsSurfaces()
    {
        Panel[] red = [new(new(1.75f, -1, -1.1f), new(0.48f, 0.98f, 0.02f), Red)];
        Panel sheetOverTheFineHalf = new(new(1.575f, -0.3f, -1.52f), new(0.35f, 0.02f, 0.75f), Vector4.One);
        Vector3 camera = new(0.26f, 0, 0);

        float lit = RedTints(panels: red, camera: camera, receiverX: 0.125f, readX: [0.125f])[0];
        float fineHalfShaded = RedTints(
            panels: red.Append(sheetOverTheFineHalf),
            camera: camera,
            receiverX: 0.125f,
            readX: [0.125f]
        )[0];
        VolumeTestReport.Write(
            $"reflector across the fine grid's face, fine half shaded / lit: {fineHalfShaded / lit:G4}"
        );

        lit.Should().BeGreaterThan(1e-4f);
        (fineHalfShaded / lit)
            .Should()
            .BeLessThan(0.1f, "the parent plane takes the light of its surfaces' mean place, in the sheet's shadow");
    }

    /// <remarks>
    /// THE LEAK BELONGS TO #77, and this bound is no target. The receiver at 3 m lies in the 0.5 m grid's read ramp, where
    /// a screen pixel's share falls from 1 at 2.75 m to 0 at 3.25 m (#75), so it reads part of its light from the 1 m
    /// grid. In the 1 m grid the sheet (z = -1.9) and the red strips (z = -1.1) share the same cell (z in [-2, -1]), so
    /// their -Z surfaces mix into one bucket (#77). Their planes stay apart: the sheet lies in the cell's first third
    /// along z and the strips in its last, so they fill two bins (volume.glsl, THE BINS). Measured with the planes
    /// (#146): the sheet lets 0.0212 of the open tint through (0.001998 against 0.09426), far below the bound of 0.85.
    /// </remarks>
    [Fact]
    public void AnOpaqueSheetInsideTheFineGridStillBlocksAReflectorFromACoarseReceiver()
    {
        // A sheet faces the camera between the strips and the receiver, wholly inside the fine grid, so only the surfaces
        // that the coarse grid inherits can block the light there. It clears the camera's view of the receiver's center and
        // the strips' sunlit faces.
        Panel[] red = [.. Strips(firstLeft: 0.5f, Red)];
        Panel sheet = new(new(1.1f, -1.05f, -1.9f), new(1.7f, 1.9f, 0.02f), Vector4.One);

        float open = CenterRedTint(red);
        float blocked = CenterRedTint(red.Append(sheet));

        VolumeTestReport.Write(
            $"Sheet before the strips: open={open:G4}, blocked={blocked:G4}, ratio={blocked / open:G4}"
        );
        open.Should().BeGreaterThan(1e-4f);
        blocked.Should().BeLessThan(open * 0.85f, "the coarse grid keeps the fine surfaces' area for occlusion (#77)");
    }

    [Fact]
    public void AnInheritedEmitterLightsACoarseReceiverWithoutDirectLights()
    {
        Panel emitter = new(new(0.75f, -1, -1.1f), new(0.48f, 0.98f, 0.02f), Vector4.UnitW) { Emission = new(8, 0, 0) };

        float tint = CenterRedTint([emitter], star: false);

        tint.Should()
            .BeGreaterThan(1e-4f, "the emitter lies inside the fine grid and the receiver samples the coarse grid");
    }

    [Fact]
    public void AnInheritedEmitterLightsACoarseReceiverWithTheRadianceThatItsSizeAndDistanceGive()
    {
        // The emitter's face toward the receiver is a 0.48 × 0.98 m rectangle of red radiance 8 at z = -1.11. The receiver's
        // center, at z = -2.96 and the white panel's albedo 1, takes irradiance L A cos θ cos θ' / d² from it and reflects
        // E / π. The capture, the shading, the transfer and the transport keep that radiance within a factor of two.
        Panel emitter = new(new(0.75f, -1, -1.1f), new(0.48f, 0.98f, 0.02f), Vector4.UnitW) { Emission = new(8, 0, 0) };
        Vector3 toEmitter = new Vector3(0.75f, -1, -1.11f) - new Vector3(0, 0, -2.96f);
        float cosine = toEmitter.Z / toEmitter.Length();
        float expected = 8 * 0.48f * 0.98f * cosine * cosine / toEmitter.LengthSquared() / MathF.PI;

        float tint = CenterRedTint([emitter], star: false);

        tint.Should()
            .BeInRange(
                expected * 0.5f,
                expected * 2,
                "emission keeps its physical scale through the raster, the shading and the transfer to the 0.5 m grid"
            );
    }

    [Fact]
    public void AReflectorLitOnlyByBouncedLightStillTintsACoarseReceiver()
    {
        // No star: a yellow emitter lies flat below and ahead of the red strips. Red light reaches the receiver only when
        // the strips reflect the emitter's light, in the second sweep.
        Panel yellow = new(new(1.25f, -1.6f, -1.52f), new(1.5f, 0.02f, 0.75f), Vector4.UnitW)
        {
            Emission = new(8, 8, 0),
        };
        Panel[] red = [.. Strips(firstLeft: 0.5f, Red)];

        float without = CenterRedTint([yellow], star: false);
        float with = CenterRedTint(red.Prepend(yellow), star: false);

        with.Should().BeGreaterThan(without + 1e-5f, "the second bounce carries the red strips' color");
    }
}
