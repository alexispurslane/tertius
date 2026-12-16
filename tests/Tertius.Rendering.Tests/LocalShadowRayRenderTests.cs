using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Local light hardware ray shadows (#15, #306): zero shadow-atlas allocation on ray-query devices, closed-box leak
/// freedom for point lights and spotlights, thin-slab/smooth-sphere/block-stair regression guards, deterministic soft
/// penumbra on top-16 sized lights with 128-bit hard overflow, 4×4 Latin-square visibility culling (narrow slits and
/// camera cuts), and clean operation with zero cascaded lights or zero soft/hard local lights.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LocalShadowRayRenderTests
{
    private const int Width = 640;
    private const int Height = 360;
    private const RenderFlags Caster = RenderFlags.Visible | RenderFlags.CastsShadow;

    private static readonly MaterialDesc White = new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0);

    private static VulkanRenderer Renderer(
        int width = Width,
        int height = Height,
        LocalShadowSetting? localShadows = null,
        int cascadedLights = 1,
        bool rayShadows = true,
        uint noiseSeed = 0
    ) =>
        Gpu.Headless(
            width: width,
            height: height,
            localShadows: localShadows ?? LocalShadowAtlas.Default,
            cascadedLights: cascadedLights,
            rayShadows: rayShadows,
            noiseSeed: noiseSeed,
            warmUpFrames: 0
        );

    private static RenderSnapshot Dark(Quaternion? camera = null)
    {
        RenderSnapshot snapshot = Gpu.Snapshot(Vector3.UnitY, starIrradiance: 0);
        snapshot.Ambient = default;
        snapshot.Camera.Rotation = camera ?? Quaternion.Identity;
        snapshot.Camera.PreviousRotation = snapshot.Camera.Rotation;
        return snapshot;
    }

    private static SpotRenderLight ShadowingSpot(
        Vector3 position,
        Vector3 direction,
        float intensity = 500f,
        float radius = 0f,
        uint entity = 100
    ) =>
        Gpu.Spot(
            position: position,
            direction: direction,
            color: Vector3.One,
            intensity: intensity,
            innerConeAngle: 0.48f,
            outerConeAngle: 0.6f,
            chainDepth: TestChains.CamerasFrame
        ) with
        {
            CastsShadow = true,
            Radius = radius,
            EntityIndex = entity,
        };

    private static PointRenderLight ShadowingPoint(
        Vector3 position,
        float intensity = 500f,
        float radius = 0f,
        uint entity = 100
    ) =>
        Gpu.Lamp(position: position, color: Vector3.One, intensity: intensity, chainDepth: TestChains.CamerasFrame) with
        {
            CastsShadow = true,
            Radius = radius,
            EntityIndex = entity,
        };

    private static RenderInstance Slab(MeshId box, MaterialId material, Vector3 min, Vector3 max, uint entity) =>
        Gpu.Instance(
            mesh: box,
            material: material,
            position: 0.5f * (min + max),
            scale: max - min,
            flags: Caster,
            chainDepth: TestChains.CamerasFrame,
            entity: entity
        );

    /// <summary>
    /// On a ray-query device under default RayShadows, local shadows allocate no ShadowAtlas and run the
    /// "local shadow rays" pass instead of "local shadows". With RayShadows off, ShadowAtlas stays as the fallback.
    /// With NoLocalShadows, neither runs.
    /// </summary>
    [Fact]
    public void RayShadowsAllocatesNoShadowAtlasAndFallsBackCleanlyWhenDisabled()
    {
        VulkanRenderer ray = Renderer(rayShadows: true);
        try
        {
            ray.HasShadowAtlas.Should().BeFalse("local ray shadows reclaim the local shadow atlas");
            ray.Graph.Passes.Select(p => p.Name).Should().Contain("local shadow rays");
            ray.Graph.Passes.Select(p => p.Name).Should().NotContain("local shadows");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(ray);
        }

        VulkanRenderer fallback = Renderer(rayShadows: false);
        try
        {
            fallback.HasShadowAtlas.Should().BeTrue("disabling RayShadows keeps the local shadow atlas fallback");
            fallback.Graph.Passes.Select(p => p.Name).Should().Contain("local shadows");
            fallback.Graph.Passes.Select(p => p.Name).Should().NotContain("local shadow rays");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(fallback);
        }

        VulkanRenderer none = Renderer(localShadows: new NoLocalShadows(), rayShadows: true);
        try
        {
            none.HasShadowAtlas.Should().BeFalse("NoLocalShadows allocates no shadow atlas");
            none.Graph.Passes.Select(p => p.Name).Should().NotContain("local shadows");
            none.Graph.Passes.Select(p => p.Name).Should().NotContain("local shadow rays");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(none);
        }
    }

    /// <summary>
    /// Issue #306: a point light or spotlight outside a thin closed box (1 to 4 shadow-texel walls) at grazing angles
    /// 30, 20 and 12 degrees lights zero interior pixels under default local ray shadows.
    /// </summary>
    [Theory]
    [InlineData(false, 0.032f, 30f)]
    [InlineData(false, 0.032f, 20f)]
    [InlineData(false, 0.032f, 12f)]
    [InlineData(false, 0.064f, 12f)]
    [InlineData(true, 0.022f, 30f)]
    [InlineData(true, 0.022f, 20f)]
    [InlineData(true, 0.022f, 12f)]
    [InlineData(true, 0.088f, 12f)]
    public void ALampOutsideAThinClosedBoxLightsZeroInteriorPixelsAtGrazingAngles(
        bool spot,
        float wallThickness,
        float grazingDegrees
    )
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            RenderSnapshot scene = Dark();
            // Closed room around the origin: interior [-2, 2] x [-1.5, 1.5] x [-3, 1].
            Vector3 lo = new(-2f, -1.5f, -3f);
            Vector3 hi = new(2f, 1.5f, 1f);
            float t = wallThickness;
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: white,
                    min: new(lo.X - t, lo.Y - t, lo.Z - t),
                    max: new(hi.X + t, lo.Y, hi.Z + t),
                    entity: 1
                )
            );
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: white,
                    min: new(lo.X - t, hi.Y, lo.Z - t),
                    max: new(hi.X + t, hi.Y + t, hi.Z + t),
                    entity: 2
                )
            );
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: white,
                    min: new(lo.X - t, lo.Y, lo.Z - t),
                    max: new(lo.X, hi.Y, hi.Z + t),
                    entity: 3
                )
            );
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: white,
                    min: new(hi.X, lo.Y, lo.Z - t),
                    max: new(hi.X + t, hi.Y, hi.Z + t),
                    entity: 4
                )
            );
            scene.Instances.Add(
                Slab(box: box, material: white, min: new(lo.X, lo.Y, lo.Z - t), max: new(hi.X, hi.Y, lo.Z), entity: 5)
            );
            scene.Instances.Add(
                Slab(box: box, material: white, min: new(lo.X, lo.Y, hi.Z), max: new(hi.X, hi.Y, hi.Z + t), entity: 6)
            );

            // Place the lamp outside the +X wall at the requested grazing angle to the wall plane (X = hi.X + t).
            float rad = grazingDegrees * MathF.PI / 180f;
            const float dist = 8f;
            Vector3 wallCenter = new(hi.X + t, 0f, -1.5f);
            Vector3 lightPos = wallCenter + new Vector3(dist * MathF.Sin(rad), 0.3f, -dist * MathF.Cos(rad));
            var lightDir = Vector3.Normalize(wallCenter - lightPos);
            scene.Lights.Add(
                spot
                    ? ShadowingSpot(position: lightPos, direction: lightDir, intensity: 500f)
                    : ShadowingPoint(position: lightPos, intensity: 500f)
            );

            renderer.Render(scene, 1f);
            float[] hdr = renderer.ReadHdr();
            int litPixels = 0;
            for (int i = 0; i < Width * Height; i++)
            {
                float luma = 0.2126f * hdr[4 * i] + 0.7152f * hdr[4 * i + 1] + 0.0722f * hdr[4 * i + 2];
                if (luma > 0f)
                    litPixels++;
            }

            litPixels
                .Should()
                .Be(
                    0,
                    "a {0} outside a {1:F3} m wall at {2} degrees must leak no light inside (#306)",
                    spot ? "spotlight" : "point light",
                    wallThickness,
                    grazingDegrees
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Issue #309 guard under local ray shadows: a 2 cm thin slab lit by a low local spotlight shows no self-shadowing
    /// acne on its top face.
    /// </summary>
    [Theory]
    [InlineData(8f)]
    [InlineData(15f)]
    public void AThinSlabUnderALowLocalSpotlightDoesNotShadowItsTop(float elevationDegrees)
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            float rad = elevationDegrees * MathF.PI / 180f;
            Vector3 target = new(0f, -1.98f, -10f);
            Vector3 lightPos = target + new Vector3(10f * MathF.Cos(rad), 10f * MathF.Sin(rad), 4f);
            var lightDir = Vector3.Normalize(target - lightPos);

            Capture Render(bool slabCasts)
            {
                RenderSnapshot scene = Dark();
                scene.Lights.Add(ShadowingSpot(position: lightPos, direction: lightDir, intensity: 600f));
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: white,
                        position: new(0f, -2.5f, -10f),
                        scale: new(12f, 1f, 12f),
                        flags: RenderFlags.Visible,
                        chainDepth: TestChains.CamerasFrame,
                        entity: 1
                    )
                );
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: white,
                        position: new(0f, -1.99f, -10f),
                        scale: new(12f, 0.02f, 12f),
                        flags: slabCasts ? Caster : RenderFlags.Visible,
                        chainDepth: TestChains.CamerasFrame,
                        entity: 2
                    )
                );
                return Gpu.RenderAndCapture(renderer: renderer, snapshot: scene, name: $"local-thin-slab-{slabCasts}");
            }

            AssertLitPixelsUnchanged(
                reference: Render(slabCasts: false),
                image: Render(slabCasts: true),
                least: 3_000,
                what: "the thin slab's top under local spotlight"
            );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Issue #309 guard under local ray shadows: a coarse smooth sphere (16 x 8) lit by a local spotlight shows no
    /// terminator self-shadowing acne.
    /// </summary>
    [Theory]
    [InlineData(10f)]
    [InlineData(25f)]
    public void ASmoothSphereUnderALocalSpotlightDoesNotShadowItsLitSide(float elevationDegrees)
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId sphere = renderer.CreateMesh(Primitives.Sphere(2f, segments: 16, rings: 8));
            MaterialId white = renderer.CreateMaterial(White);
            float rad = elevationDegrees * MathF.PI / 180f;
            Vector3 center = new(0f, 0f, -8f);
            Vector3 lightPos = center + new Vector3(7f * MathF.Cos(rad), 7f * MathF.Sin(rad), 6f);
            var lightDir = Vector3.Normalize(center - lightPos);

            Capture Render(bool sphereCasts)
            {
                RenderSnapshot scene = Dark();
                scene.Lights.Add(ShadowingSpot(position: lightPos, direction: lightDir, intensity: 600f));
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: sphere,
                        material: white,
                        position: center,
                        scale: Vector3.One,
                        flags: sphereCasts ? Caster : RenderFlags.Visible,
                        chainDepth: TestChains.CamerasFrame,
                        entity: 1
                    )
                );
                return Gpu.RenderAndCapture(renderer: renderer, snapshot: scene, name: $"local-sphere-{sphereCasts}");
            }

            AssertLitPixelsUnchanged(
                reference: Render(sphereCasts: false),
                image: Render(sphereCasts: true),
                least: 3_000,
                what: "the smooth sphere's lit side under local spotlight"
            );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Issue #319 guard under local ray shadows: convex block stairs lit from in front by a local spotlight show no
    /// stair-tooth self-shadowing artifacts.
    /// </summary>
    [Theory]
    [InlineData(20f, 25f)]
    [InlineData(35f, 60f)]
    public void ConvexBlockStairsUnderALocalSpotlightInFrontHaveNoStairToothAcne(
        float elevationDegrees,
        float azimuthDegrees
    )
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            Quaternion cam = Gpu.PitchDown(15f * MathF.PI / 180f);
            float el = elevationDegrees * MathF.PI / 180f;
            float az = azimuthDegrees * MathF.PI / 180f;
            Vector3 target = new(0f, -1.0f, -5.8f);
            Vector3 lightPos =
                target + 8f * new Vector3(MathF.Sin(az) * MathF.Cos(el), MathF.Sin(el), MathF.Cos(az) * MathF.Cos(el));
            var lightDir = Vector3.Normalize(target - lightPos);

            Capture Render(bool stepsCast)
            {
                RenderSnapshot scene = Dark(cam);
                scene.Lights.Add(ShadowingSpot(position: lightPos, direction: lightDir, intensity: 600f));
                // Floor is as wide as the stairs (1.6 m) and ends at the lowest riser (z = -5) so the steps cast no
                // real shadow onto the floor from a light in front of them (#319, ShadowTests.Creases.cs).
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: white,
                        position: new(0f, -1.6f, -3.0f),
                        scale: new(1.6f, 0.2f, 4f),
                        flags: Caster,
                        chainDepth: TestChains.CamerasFrame,
                        entity: 1
                    )
                );
                for (int i = 0; i < 4; i++)
                {
                    float rise = 0.322f;
                    float tread = 0.4f;
                    float h = (i + 1) * rise;
                    scene.Instances.Add(
                        Gpu.Instance(
                            mesh: box,
                            material: white,
                            position: new(0f, -1.5f + h * 0.5f, -5f - i * tread - tread * 0.5f),
                            scale: new(1.6f, h, tread),
                            flags: stepsCast ? Caster : RenderFlags.Visible,
                            chainDepth: TestChains.CamerasFrame,
                            entity: (uint)(i + 2)
                        )
                    );
                }

                return Gpu.RenderAndCapture(renderer: renderer, snapshot: scene, name: $"local-stairs-{stepsCast}");
            }

            AssertLitPixelsUnchanged(
                reference: Render(stepsCast: false),
                image: Render(stepsCast: true),
                least: 3_000,
                what: "the block stairs under local spotlight"
            );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// With CascadedLights == 0 and RayShadows == true, local ray shadows still run and shadow opaque, transparent
    /// glass, and lit puff surfaces cleanly.
    /// </summary>
    [Fact]
    public void LocalRayShadowsWorkWithZeroCascadedLightsAcrossOpaqueGlassAndPuffs()
    {
        VulkanRenderer renderer = Renderer(cascadedLights: 0, rayShadows: true);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            MaterialId glass = renderer.CreateMaterial(
                new(
                    BaseColor: new(x: 1, y: 1, z: 1, w: 0.5f),
                    Roughness: 0.4f,
                    Reflectance: 0.5f,
                    Alpha: new GlassAlpha()
                )
            );
            RenderSnapshot scene = Dark();
            scene.PuffLooks.Add(
                new(
                    Life: 1f,
                    StartRadius: 0.35f,
                    EndRadius: 0.35f,
                    TemperatureRatio: 0.5f,
                    Shading: PuffShading.Lit(Vector3.One)
                )
            );
            scene.Lights.Add(ShadowingSpot(position: new(0f, 3f, -6f), direction: -Vector3.UnitY, intensity: 120f));
            // Floor at y = -2.
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: new(0f, -2.5f, -6f),
                    scale: new(16f, 1f, 16f),
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 1
                )
            );
            // Blocker covering x in [-1.5, 0.0], z in [-7, -5], y in [0.5, 1.0].
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: new(-0.75f, 0.75f, -6f),
                    scale: new(1.5f, 0.5f, 2f),
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 2
                )
            );
            // Lit puff in shadow (-0.75, -0.5, -6) and one in light (+1.2, -0.5, -6).
            scene.Puffs.Add(
                new()
                {
                    Position = new(-0.75f, -0.5f, -6f),
                    PreviousPosition = new(-0.75f, -0.5f, -6f),
                    Age = 0f,
                    Look = 0,
                }
            );
            scene.Puffs.Add(
                new()
                {
                    Position = new(1.2f, -0.5f, -6f),
                    PreviousPosition = new(1.2f, -0.5f, -6f),
                    Age = 0f,
                    Look = 0,
                }
            );
            // Glass pane in shadow (-0.75, -1.2, -6.5) and one in light (+1.2, -1.2, -6.5), facing +Z toward the light.
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: glass,
                    position: new(-0.75f, -1.2f, -6.5f),
                    scale: new(0.5f, 0.5f, 0.05f),
                    flags: RenderFlags.Visible,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 3
                )
            );
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: glass,
                    position: new(1.2f, -1.2f, -6.5f),
                    scale: new(0.5f, 0.5f, 0.05f),
                    flags: RenderFlags.Visible,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 4
                )
            );

            renderer.Render(scene, 1f);
            float[] hdr = renderer.ReadHdr();

            float LumaAt(Vector3 world)
            {
                Vector2 p = Gpu.Project(point: world, width: Width, height: Height);
                int idx = ((int)p.Y * Width + (int)p.X) * 4;
                return 0.2126f * hdr[idx] + 0.7152f * hdr[idx + 1] + 0.0722f * hdr[idx + 2];
            }

            float litFloor = LumaAt(new(1.5f, -2f, -6f));
            float shadowedFloor = LumaAt(new(-0.75f, -2f, -6f));
            litFloor.Should().BeGreaterThan(0.1f);
            shadowedFloor.Should().BeLessThan(0.01f * litFloor, "opaque floor is shadowed with zero cascaded lights");

            float litPuff = LumaAt(new(1.2f, -0.5f, -6f));
            float shadowedPuff = LumaAt(new(-0.75f, -0.5f, -6f));
            litPuff.Should().BeGreaterThan(0.1f);
            shadowedPuff.Should().BeLessThan(0.05f * litPuff, "lit puff uses _rays variant with zero cascaded lights");

            float litGlass = LumaAt(new(1.2f, -1.2f, -6.5f));
            float shadowedGlass = LumaAt(new(-0.75f, -1.2f, -6.5f));
            litGlass.Should().BeGreaterThan(0.05f);
            shadowedGlass.Should().BeLessThan(0.05f * litGlass, "glass uses _rays variant with zero cascaded lights");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Zero local lights, hard-only lights (softCount == 0), and soft-only lights (hardCount == 0) all synchronize
    /// image layouts cleanly with zero Vulkan validation messages.
    /// </summary>
    [Fact]
    public void ZeroSoftOrZeroHardLocalLightsSynchronizeWithoutValidationErrors()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);

            RenderSnapshot BaseScene()
            {
                RenderSnapshot s = Dark();
                s.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: white,
                        position: new(0f, -2.5f, -6f),
                        scale: new(16f, 1f, 16f),
                        flags: Caster,
                        chainDepth: TestChains.CamerasFrame,
                        entity: 1
                    )
                );
                return s;
            }

            // Frame 0: zero local lights (soft == 0, hard == 0).
            renderer.Render(BaseScene(), 1f);

            // Frame 1: hard-only local light (radius == 0 -> soft == 0, hard == 1).
            RenderSnapshot hardOnly = BaseScene();
            hardOnly.Lights.Add(ShadowingPoint(position: new(0f, 2f, -6f), intensity: 60f, radius: 0f));
            renderer.Render(hardOnly, 1f);

            // Frame 2: soft-only local light (radius > 0 -> soft == 1, hard == 0).
            RenderSnapshot softOnly = BaseScene();
            softOnly.Lights.Add(ShadowingPoint(position: new(0f, 2f, -6f), intensity: 60f, radius: 0.25f));
            renderer.Render(softOnly, 1f);

            // Frame 3: back to zero local lights.
            renderer.Render(BaseScene(), 1f);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A sized local light casts a deterministic blocker-distance penumbra (sharp near the caster's foot, wider
    /// farther along the shadow) with zero temporal boil across distinct noise seeds.
    /// </summary>
    [Fact]
    public void ASizedLocalLightProducesADeterministicPenumbraWithZeroBoilAcrossSeeds()
    {
        RenderSnapshot BuildScene(VulkanRenderer renderer, float radius, bool withWall)
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            Quaternion cam = Gpu.PitchDown(22f * MathF.PI / 180f);
            RenderSnapshot scene = Dark(cam);
            scene.Lights.Add(
                ShadowingPoint(position: new(3.5f, 1.8f, -4.5f), intensity: 250f, radius: radius, entity: 100)
            );
            // Floor at y = -2.
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: new(0f, -2.5f, -5f),
                    scale: new(20f, 1f, 20f),
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 1
                )
            );
            if (withWall)
            {
                // Vertical wall casting a shadow across the floor toward -X.
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: white,
                        position: new(1.2f, -0.5f, -5.2f),
                        scale: new(0.15f, 3f, 1.6f),
                        flags: Caster,
                        chainDepth: TestChains.CamerasFrame,
                        entity: 2
                    )
                );
            }
            return scene;
        }

        float[] RenderScene(uint seed, float radius, bool withWall)
        {
            VulkanRenderer renderer = Renderer(noiseSeed: seed);
            try
            {
                renderer.Render(BuildScene(renderer, radius, withWall), 1f);
                return renderer.ReadHdr();
            }
            finally
            {
                Gpu.DisposeAndAssertClean(renderer);
            }
        }

        float[] unshadowed = RenderScene(seed: 1, radius: 0.25f, withWall: false);
        float[] hard = RenderScene(seed: 1, radius: 0f, withWall: true);
        float[] seed1 = RenderScene(seed: 1, radius: 0.25f, withWall: true);
        float[] seed99 = RenderScene(seed: 99, radius: 0.25f, withWall: true);
        seed1.Should().Equal(seed99, "the local penumbra filter is deterministic with zero temporal boil");

        // Compare per-pixel shadow share (shadowed / unshadowed) on lit floor pixels: a zero-radius light casts a
        // binary hard edge while a 25 cm sized light produces a wide smooth penumbra band.
        int hardPartial = 0;
        int softPartial = 0;
        for (int i = 0; i < Width * Height; i++)
        {
            float baseLuma =
                0.2126f * unshadowed[4 * i] + 0.7152f * unshadowed[4 * i + 1] + 0.0722f * unshadowed[4 * i + 2];
            if (baseLuma <= 0.1f)
                continue;
            float hardShare =
                (0.2126f * hard[4 * i] + 0.7152f * hard[4 * i + 1] + 0.0722f * hard[4 * i + 2]) / baseLuma;
            float softShare =
                (0.2126f * seed1[4 * i] + 0.7152f * seed1[4 * i + 1] + 0.0722f * seed1[4 * i + 2]) / baseLuma;
            if (hardShare is > 0.15f and < 0.85f)
                hardPartial++;
            if (softShare is > 0.15f and < 0.85f)
                softPartial++;
        }
        hardPartial.Should().BeLessThan(10, "a zero-radius local light casts a sharp binary shadow edge");
        softPartial
            .Should()
            .BeGreaterThan(
                hardPartial + 40,
                "a 25 cm sized local light produces a genuine soft penumbra band wider than a hard ray"
            );
    }

    /// <summary>
    /// When more than 16 sized local lights reach the main view, lights past the top-16 soft layers overflow into the
    /// 128-bit hard visibility mask and still cast sharp shadows.
    /// </summary>
    [Fact]
    public void SizedLocalLightsBeyondTheTopSixteenOverflowToTheHardMaskAndStillCastShadows()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            RenderSnapshot scene = Dark();
            // Floor at y = -2.
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: new(0f, -2.5f, -6f),
                    scale: new(30f, 1f, 30f),
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 1
                )
            );

            // 16 bright sized lights far off to the right (so they win the top-16 soft slots by rank, but their reach
            // or cone aims away from the test patch on the left).
            for (int i = 0; i < 16; i++)
            {
                scene.Lights.Add(
                    ShadowingSpot(
                        position: new(6f + i * 0.2f, 2f, -6f),
                        direction: Vector3.UnitX,
                        intensity: 5_000f,
                        radius: 0.2f,
                        entity: (uint)(100 + i)
                    )
                );
            }

            // 17th sized light (lower intensity -> overflows to hard mask) illuminating the test floor at x = -1.5.
            scene.Lights.Add(
                ShadowingSpot(
                    position: new(-1.5f, 2f, -6f),
                    direction: -Vector3.UnitY,
                    intensity: 80f,
                    radius: 0.15f,
                    entity: 200
                )
            );
            // Blocker under the 17th light.
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: new(-1.5f, -0.5f, -6f),
                    scale: new(0.8f, 0.4f, 0.8f),
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 2
                )
            );

            renderer.Render(scene, 1f);
            float[] hdr = renderer.ReadHdr();

            float LumaAt(Vector3 world)
            {
                Vector2 p = Gpu.Project(point: world, width: Width, height: Height);
                int idx = ((int)p.Y * Width + (int)p.X) * 4;
                return 0.2126f * hdr[idx] + 0.7152f * hdr[idx + 1] + 0.0722f * hdr[idx + 2];
            }

            float lit = LumaAt(new(-0.2f, -2f, -6f));
            float shadowed = LumaAt(new(-1.5f, -2f, -6f));
            lit.Should().BeGreaterThan(0.05f, "the 17th light illuminates the floor beside the blocker");
            shadowed
                .Should()
                .BeLessThan(0.02f * lit, "the 17th light overflows to the 128-bit hard mask and still casts a shadow");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Visibility culling edge case: a narrow vertical slit (5 mm, 1 cm, and 2 cm wide, centered and shifted off the
    /// 4-pixel block column grid) in a blocking wall lets light through cleanly without being chopped by the 4×4
    /// Latin-square coarse pre-trace.
    /// </summary>
    [Theory]
    [InlineData(0.005f, 0f)]
    [InlineData(0.01f, 0f)]
    [InlineData(0.02f, 0f)]
    [InlineData(0.02f, 0.066f)]
    public void ANarrowVerticalSlitPassesLightThroughWithoutBeingCulled(float slitWidthMeters, float slitCenterX)
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            RenderSnapshot scene = Dark();
            scene.Lights.Add(
                ShadowingPoint(position: new(slitCenterX, 0f, -4f), intensity: 200f, radius: 0f, entity: 100)
            );
            // Receiver wall at z = -7.
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: new(0f, 0f, -7.1f),
                    scale: new(12f, 8f, 0.2f),
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 1
                )
            );
            // Slotted wall at z = -5.5 with a narrow vertical gap around x = slitCenterX.
            float halfGap = slitWidthMeters * 0.5f;
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: white,
                    min: new(-6f, -4f, -5.6f),
                    max: new(slitCenterX - halfGap, 4f, -5.4f),
                    entity: 2
                )
            );
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: white,
                    min: new(slitCenterX + halfGap, -4f, -5.6f),
                    max: new(6f, 4f, -5.4f),
                    entity: 3
                )
            );

            renderer.Render(scene, 1f);
            float[] hdr = renderer.ReadHdr();

            Vector2 projected = Gpu.Project(point: new(slitCenterX, 0f, -7f), width: Width, height: Height);
            int centerX = (int)MathF.Round(projected.X);
            int litOnSlit = 0;
            for (int y = Height / 4; y < 3 * Height / 4; y++)
            {
                bool rowLit = false;
                for (int x = Math.Max(0, centerX - 4); x <= Math.Min(Width - 1, centerX + 4); x++)
                {
                    int idx = (y * Width + x) * 4;
                    float luma = 0.2126f * hdr[idx] + 0.7152f * hdr[idx + 1] + 0.0722f * hdr[idx + 2];
                    if (luma > 0.05f)
                    {
                        rowLit = true;
                        break;
                    }
                }
                if (rowLit)
                    litOnSlit++;
            }

            litOnSlit
                .Should()
                .BeGreaterThan(
                    Height / 4,
                    "a {0:F3} m slit at x={1:F3} must remain continuously lit vertically with zero coarse-cull chops",
                    slitWidthMeters,
                    slitCenterX
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A sub-4-pixel-wide vertical light stripe projected onto a shadowed wall off the 4-pixel block column grid
    /// (column mod 4 = 2, with the slotted occluder behind the camera so no lit occluder face appears in frame)
    /// must be caught by the 4×4 Latin-square coarse pre-trace rather than culled away.
    /// </summary>
    [Fact]
    public void ASubBlockVerticalLightStripeOffTheFourPixelGridIsCaughtByTheLatinSquareCoarseTrace()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            RenderSnapshot scene = Dark();
            // Receiver wall at z = -2.5 (pixel width = 2 * 2.5 * tan(30 deg) / 360 = 0.00802 m).
            // Place the light behind the camera at z = +2.0 and the slotted wall behind the camera at z = +1.0
            // so the camera sees only the shadowed receiver wall with one narrow ~1-pixel vertical stripe at x = 0.020 m
            // (pixel column 322, strictly between column 320 and column 324, so column % 4 == 2).
            const float stripeX = 0.020f;
            const float slitWidth = 0.002f;
            scene.Lights.Add(ShadowingPoint(position: new(stripeX, 0f, 2f), intensity: 400f, radius: 0f, entity: 100));
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: new(0f, 0f, -2.6f),
                    scale: new(12f, 8f, 0.2f),
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 1
                )
            );
            float halfGap = slitWidth * 0.5f;
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: white,
                    min: new(-6f, -4f, 0.95f),
                    max: new(stripeX - halfGap, 4f, 1.05f),
                    entity: 2
                )
            );
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: white,
                    min: new(stripeX + halfGap, -4f, 0.95f),
                    max: new(6f, 4f, 1.05f),
                    entity: 3
                )
            );

            renderer.Render(scene, 1f);
            float[] hdr = renderer.ReadHdr();

            Vector2 projected = Gpu.Project(point: new(stripeX, 0f, -2.5f), width: Width, height: Height);
            int centerX = (int)MathF.Round(projected.X);
            int litRows = 0;
            for (int y = Height / 4; y < 3 * Height / 4; y++)
            {
                bool rowLit = false;
                for (int x = centerX - 2; x <= centerX + 2; x++)
                {
                    int idx = (y * Width + x) * 4;
                    float luma = 0.2126f * hdr[idx] + 0.7152f * hdr[idx + 1] + 0.0722f * hdr[idx + 2];
                    if (luma > 0.05f)
                    {
                        rowLit = true;
                        break;
                    }
                }
                if (rowLit)
                    litRows++;
            }

            litRows
                .Should()
                .BeGreaterThan(
                    Height / 4,
                    "a 1-pixel vertical light stripe at column % 4 == 2 must stay lit under the 4x4 Latin-square coarse trace"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Visibility culling is stateless per frame: after a 180-degree camera cut onto a local lamp and blocker, frame 1
    /// matches a fresh single-frame render bit-for-bit with zero stale-frame lag.
    /// </summary>
    [Fact]
    public void A180DegreeCameraCutHasZeroLocalShadowLag()
    {
        static RenderSnapshot SceneLooking(MeshId box, MaterialId white, Quaternion rotation)
        {
            RenderSnapshot scene = Dark(rotation);
            scene.Lights.Add(ShadowingPoint(position: new(0f, 2f, -6f), intensity: 120f, radius: 0.2f, entity: 100));
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: new(0f, -2.5f, -6f),
                    scale: new(16f, 1f, 16f),
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 1
                )
            );
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: new(0f, -0.5f, -6f),
                    scale: new(1f, 1f, 1f),
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 2
                )
            );
            return scene;
        }

        float[] afterCut;
        VulkanRenderer cut = Renderer();
        try
        {
            MeshId box = cut.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = cut.CreateMaterial(White);
            var away = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI);
            cut.Render(SceneLooking(box, white, away), 1f);
            cut.Render(SceneLooking(box, white, Quaternion.Identity), 1f);
            afterCut = cut.ReadHdr();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(cut);
        }

        float[] fresh;
        VulkanRenderer direct = Renderer();
        try
        {
            MeshId box = direct.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = direct.CreateMaterial(White);
            direct.Render(SceneLooking(box, white, Quaternion.Identity), 1f);
            fresh = direct.ReadHdr();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(direct);
        }

        afterCut.Should().Equal(fresh, "stateless local ray shadows have zero lag across a 180-degree camera cut");
    }

    /// <summary>
    /// Screen probes (hitDirectDiffuse in ray_hit.glsl) evaluate shadowed local ray lights via 1-sample unbiased
    /// weighted reservoir sampling: two equal shadowed local lamps bouncing off a wall deliver roughly twice the
    /// indirect diffuse radiance of one lamp alone (kills dropping the totalW / bestW weight).
    /// </summary>
    [Fact]
    public void ScreenProbesIndirectBounceUnderTwoShadowedLocalLightsPreservesCombinedEnergy()
    {
        static float RenderIndirectFloor(int lampCount)
        {
            VulkanRenderer renderer = Gpu.Headless(
                width: 240,
                height: 135,
                localShadows: LocalShadowAtlas.Default,
                screenProbes: true,
                cascadedLights: 0,
                warmUpFrames: 0
            );
            try
            {
                MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
                MaterialId white = renderer.CreateMaterial(White);
                RenderSnapshot scene = Dark();
                // Floor at y = -1.5, visible to the camera.
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: white,
                        position: new(0f, -2f, -4f),
                        scale: new(10f, 1f, 10f),
                        flags: Caster,
                        chainDepth: TestChains.CamerasFrame,
                        entity: 1
                    )
                );
                // Bright bounce wall at z = -5.5 facing the camera (+Z).
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: white,
                        position: new(0f, 0.5f, -5.6f),
                        scale: new(10f, 5f, 0.2f),
                        flags: Caster,
                        chainDepth: TestChains.CamerasFrame,
                        entity: 2
                    )
                );
                // Ceiling baffle at y = -0.3 blocking direct lamp light from reaching the floor patch at (0, -1.5, -3.5)
                // while leaving the upper wall (y > 0) fully illuminated so the floor only receives bounced probe light.
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: white,
                        position: new(0f, -0.3f, -3.5f),
                        scale: new(4f, 0.1f, 2f),
                        flags: Caster,
                        chainDepth: TestChains.CamerasFrame,
                        entity: 3
                    )
                );
                scene.Lights.Add(ShadowingPoint(position: new(-0.8f, 1.2f, -3.5f), intensity: 200f, entity: 100));
                if (lampCount >= 2)
                    scene.Lights.Add(ShadowingPoint(position: new(0.8f, 1.2f, -3.5f), intensity: 200f, entity: 101));

                for (int f = 0; f < 30; f++)
                    renderer.Render(scene, 1f);
                float[] hdr = renderer.ReadHdr();
                Vector2 p = Gpu.Project(point: new(0f, -1.5f, -3.5f), width: 240, height: 135);
                float sum = 0f;
                int count = 0;
                for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                {
                    int x = Math.Clamp((int)p.X + dx, 0, 239);
                    int y = Math.Clamp((int)p.Y + dy, 0, 134);
                    int idx = (y * 240 + x) * 4;
                    sum += 0.2126f * hdr[idx] + 0.7152f * hdr[idx + 1] + 0.0722f * hdr[idx + 2];
                    count++;
                }
                return sum / count;
            }
            finally
            {
                Gpu.DisposeAndAssertClean(renderer);
            }
        }

        float oneLamp = RenderIndirectFloor(1);
        float twoLamps = RenderIndirectFloor(2);
        oneLamp.Should().BeGreaterThan(0.05f, "one lamp bounces diffuse indirect light onto the shaded floor");
        (twoLamps / oneLamp)
            .Should()
            .BeInRange(
                1.65f,
                2.35f,
                "unbiased 1-sample WRS with two equal local ray lights must preserve ~2x indirect bounce energy"
            );
    }

    /// <summary>
    /// A wide soft penumbra (> 8 render pixels across the shadow edge) must remain smooth across the 8-pixel tile
    /// boundary (tile 40 to tile 41) rather than snapping to hard 0 because coarse visibility dilated only 3x3 tiles.
    /// </summary>
    [Fact]
    public void AWideSoftPenumbraRemainsSmoothAcrossTheEightPixelTileBoundary()
    {
        RenderSnapshot BuildScene(VulkanRenderer renderer, bool withBlocker)
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            RenderSnapshot scene = Dark();
            // Light behind camera at z = +4 with large 0.25 m radius, blocker edge behind camera at x = 0, z = +1,
            // receiver wall at z = -2.5 (pixel width = 0.00802 m). Hard edge sits right on the x = 320 tile boundary
            // (tile 39 lit, tile 40 = 320..327 shadowed, tile 41 = 328..335 shadowed) while penumbra reaches ~12 px.
            scene.Lights.Add(ShadowingPoint(position: new(0f, 0f, 4f), intensity: 400f, radius: 0.25f, entity: 100));
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: new(0f, 0f, -2.6f),
                    scale: new(12f, 8f, 0.2f),
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 1
                )
            );
            if (withBlocker)
            {
                scene.Instances.Add(
                    Slab(box: box, material: white, min: new(0f, -4f, 0.95f), max: new(6f, 4f, 1.05f), entity: 2)
                );
            }
            return scene;
        }

        float[] Render(bool withBlocker)
        {
            VulkanRenderer renderer = Renderer();
            try
            {
                renderer.Render(BuildScene(renderer, withBlocker), 1f);
                return renderer.ReadHdr();
            }
            finally
            {
                Gpu.DisposeAndAssertClean(renderer);
            }
        }

        float[] unshadowed = Render(withBlocker: false);
        float[] shadowed = Render(withBlocker: true);

        int row = Height / 2;
        float ShareAt(int x)
        {
            int idx = (row * Width + x) * 4;
            float baseLuma = 0.2126f * unshadowed[idx] + 0.7152f * unshadowed[idx + 1] + 0.0722f * unshadowed[idx + 2];
            float litLuma = 0.2126f * shadowed[idx] + 0.7152f * shadowed[idx + 1] + 0.0722f * shadowed[idx + 2];
            return litLuma / baseLuma;
        }

        float at327 = ShareAt(327);
        float at328 = ShareAt(328);
        at327.Should().BeGreaterThan(0.06f, "the wide penumbra reaches the end of tile 40 (x = 327)");
        at328
            .Should()
            .BeGreaterThan(
                0.03f,
                "tile 41 (x = 328, 9 px into shadow) must stay inside the soft penumbra rather than snapping to 0"
            );
        MathF
            .Abs(at327 - at328)
            .Should()
            .BeLessThan(0.05f, "no 8-pixel tile-boundary cliff may appear between x = 327 and x = 328");
    }

    /// <summary>
    /// Under default local ray shadows, an alpha-cutout caster blocks local light through its opaque texels and lets
    /// light pass cleanly through its transparent cutout texels.
    /// </summary>
    [Fact]
    public void ACutoutCasterCastsAlphaTestedLocalRayShadows()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId quad = renderer.CreateMesh(Primitives.Plane(2f));
            MaterialId white = renderer.CreateMaterial(White);
            byte[] pixels = new byte[4 * 4 * 4];
            for (int y = 0; y < 4; y++)
            for (int x = 0; x < 4; x++)
            {
                int o = (y * 4 + x) * 4;
                pixels[o] = 255;
                pixels[o + 1] = 255;
                pixels[o + 2] = 255;
                pixels[o + 3] = x < 2 ? (byte)255 : (byte)0;
            }
            TextureId maskTex = renderer.CreateTexture(new TextureData(Width: 4, Height: 4, Texels: pixels));
            MaterialId cutout = renderer.CreateMaterial(
                new MaterialDesc(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0) with
                {
                    BaseColorMap = maskTex,
                    Alpha = new CutoutAlpha(0.5f),
                }
            );

            RenderSnapshot scene = Dark();
            scene.Lights.Add(ShadowingPoint(position: new(0f, 0f, -2f), intensity: 250f, radius: 0f, entity: 100));
            // Receiver wall at z = -6.
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: new(0f, 0f, -6.1f),
                    scale: new(12f, 8f, 0.2f),
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 1
                )
            );
            // Cutout quad at z = -4 facing +Z (shadow-only so camera sees the receiver wall behind it):
            // left half opaque (x < 0), right half transparent (x > 0).
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: quad,
                    material: cutout,
                    position: new(0f, 0f, -4f),
                    rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2f),
                    scale: Vector3.One,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 2
                ) with
                {
                    Flags = RenderFlags.CastsShadow,
                }
            );

            renderer.Render(scene, 1f);
            float[] hdr = renderer.ReadHdr();

            float LumaAt(Vector3 world)
            {
                Vector2 p = Gpu.Project(point: world, width: Width, height: Height);
                int idx = ((int)p.Y * Width + (int)p.X) * 4;
                return 0.2126f * hdr[idx] + 0.7152f * hdr[idx + 1] + 0.0722f * hdr[idx + 2];
            }

            float throughCutout = LumaAt(new(1.2f, 0f, -6f));
            float behindOpaque = LumaAt(new(-1.2f, 0f, -6f));
            throughCutout.Should().BeGreaterThan(0.1f, "local shadow rays pass through alpha-cutout holes");
            behindOpaque
                .Should()
                .BeLessThan(0.02f * throughCutout, "opaque texels of a cutout caster block local shadow rays");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static readonly Vector3 SubTilePinWallTarget = new(0.020f, 0.012f, -2.5f);

    private static RenderSnapshot MakeSubTilePinScene(
        MeshId box,
        MaterialId white,
        bool withPin,
        bool soft,
        Vector3 pinHalfway
    )
    {
        RenderSnapshot s = Dark();
        s.Lights.Add(ShadowingPoint(position: Vector3.Zero, intensity: 45f, radius: soft ? 0.002f : 0f, entity: 100));
        s.Instances.Add(Slab(box: box, material: white, min: new(-6f, -4f, -2.7f), max: new(6f, 4f, -2.5f), entity: 1));
        if (withPin)
        {
            s.Instances.Add(
                Slab(
                    box: box,
                    material: white,
                    min: pinHalfway - new Vector3(0.003f, 0.003f, 0.003f),
                    max: pinHalfway + new Vector3(0.003f, 0.003f, 0.003f),
                    entity: 2
                ) with
                {
                    Flags = RenderFlags.CastsShadow,
                }
            );
        }
        return s;
    }

    private static float PixelLuma(float[] hdr, int x, int y, int width = Width)
    {
        int idx = (y * width + x) * 4;
        return 0.2126f * hdr[idx] + 0.7152f * hdr[idx + 1] + 0.0722f * hdr[idx + 2];
    }

    private static float MinPinLuma(float[] hdr, int pinPxX, int pinPxY, int width = Width) =>
        MathF.Min(
            PixelLuma(hdr: hdr, x: pinPxX, y: pinPxY, width: width),
            MathF.Min(
                PixelLuma(hdr: hdr, x: pinPxX - 1, y: pinPxY, width: width),
                PixelLuma(hdr: hdr, x: pinPxX + 1, y: pinPxY, width: width)
            )
        );

    /// <summary>
    /// A sub-tile 6 mm × 6 mm pin blocker (missed by the 4×4 Latin-square coarse pre-trace) casts an unbroken shadow
    /// across 10 consecutive frames under a stationary hard light by retaining fullTileOcc history.
    /// </summary>
    [Fact]
    public void ASubTileHardPinBlockerOverACoplanarWallStaysShadowedAcrossRotatingPhases()
    {
        VulkanRenderer renderer = Renderer(cascadedLights: 0);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            Vector2 targetPx = Gpu.Project(point: SubTilePinWallTarget, width: Width, height: Height);
            int pinPxX = (int)targetPx.X;
            int pinPxY = (int)targetPx.Y;

            RenderSnapshot hardPin = MakeSubTilePinScene(
                box: box,
                white: white,
                withPin: true,
                soft: false,
                pinHalfway: SubTilePinWallTarget * 0.5f
            );
            for (int frame = 0; frame < 10; frame++)
            {
                hardPin.Time = frame / 60.0;
                renderer.Render(hardPin, 1f);
                float[] hdr = renderer.ReadHdr();
                float calmLit = PixelLuma(hdr: hdr, x: pinPxX - 24, y: pinPxY);
                calmLit.Should().BeGreaterThan(0.1f);
                MinPinLuma(hdr: hdr, pinPxX: pinPxX, pinPxY: pinPxY)
                    .Should()
                    .BeLessThan(
                        0.05f * calmLit,
                        $"frame {frame} sub-tile 6 mm hard-shadowed pin must never drop out across rotating phases"
                    );
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A newly appearing sub-coarse wire on row 179 of an already-certified calm wall fails the 8-Queens certification
    /// check and casts a visible soft shadow immediately.
    /// </summary>
    [Fact]
    public void ANewlyAppearingSubTileSoftBlockerRejectsCalmTileCertification()
    {
        VulkanRenderer renderer = Renderer(cascadedLights: 0);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            RenderSnapshot calmSoft = MakeSubTilePinScene(
                box: box,
                white: white,
                withPin: false,
                soft: true,
                pinHalfway: Vector3.Zero
            );
            for (int f = 0; f < 2; f++)
            {
                calmSoft.Time = f / 60.0;
                renderer.Render(calmSoft, 1f);
            }

            float halfH = 2.5f * MathF.Tan(MathF.PI / 6f);
            float row179Y = (1f - 179.5f / Height * 2f) * halfH;
            RenderSnapshot softNewWire = MakeSubTilePinScene(
                box: box,
                white: white,
                withPin: false,
                soft: true,
                pinHalfway: Vector3.Zero
            );
            softNewWire.Instances.Add(
                Slab(
                    box: box,
                    material: white,
                    min: new(0.0005f, row179Y * 0.5f - 0.003f, -1.253f),
                    max: new(0.032f, row179Y * 0.5f + 0.003f, -1.247f),
                    entity: 2
                ) with
                {
                    Flags = RenderFlags.CastsShadow,
                }
            );
            softNewWire.Time = 2.0 / 60.0;
            renderer.Render(softNewWire, 1f);
            float[] softWireHdr = renderer.ReadHdr();
            float softLitRef = PixelLuma(hdr: softWireHdr, x: 290, y: 179);
            float softRow179Min = Enumerable.Range(321, 6).Min(x => PixelLuma(hdr: softWireHdr, x: x, y: 179));
            softRow179Min
                .Should()
                .BeLessThan(
                    0.35f * softLitRef,
                    "8-Queens failSoft must reject certification when a new sub-coarse wire hits row 179"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// An outer 5×5 tile whose 32×32 shared-memory soft-filter halo is unanimously lit writes visibility share 1.0.
    /// </summary>
    [Fact]
    public void AnUnanimousLitSoftShadowHaloWindowWritesFullVisibilityShare()
    {
        VulkanRenderer renderer = Renderer(cascadedLights: 0);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            RenderSnapshot halfBlocker = Dark();
            halfBlocker.Lights.Add(ShadowingPoint(position: Vector3.Zero, intensity: 45f, radius: 0.08f, entity: 100));
            halfBlocker.Instances.Add(
                Slab(box: box, material: white, min: new(-6f, -4f, -2.7f), max: new(6f, 4f, -2.5f), entity: 1)
            );
            halfBlocker.Instances.Add(
                Slab(box: box, material: white, min: new(0.018f, -2f, -1.26f), max: new(3f, 2f, -1.24f), entity: 2) with
                {
                    Flags = RenderFlags.CastsShadow,
                }
            );
            renderer.Render(halfBlocker, 1f);
            float[] haloHdr = renderer.ReadHdr();
            float farLit = PixelLuma(hdr: haloHdr, x: 270, y: 180);
            float outerHaloTile = PixelLuma(hdr: haloHdr, x: 307, y: 180);
            outerHaloTile
                .Should()
                .BeGreaterThan(0.95f * farLit, "unanimous-lit 32x32 LDS halo window in tile 38 must write share 1.0");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Changing softCount when a soft light enters the view must not shift a stationary hard light's occlusion bit in
    /// prevFullOcc or drop its sub-tile 6 mm pin shadow.
    /// </summary>
    [Fact]
    public void AStationaryHardLightKeepsASubTilePinShadowedWhenASoftLightEntersTheView()
    {
        VulkanRenderer renderer = Renderer(cascadedLights: 0);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            Vector2 targetPx = Gpu.Project(point: SubTilePinWallTarget, width: Width, height: Height);
            int pinPxX = (int)targetPx.X;
            int pinPxY = (int)targetPx.Y;

            // Frames 0..2: only the stationary hard light (softCount = 0, hard bit = 0) casting the sub-tile pin shadow.
            RenderSnapshot scene = MakeSubTilePinScene(
                box: box,
                white: white,
                withPin: true,
                soft: false,
                pinHalfway: SubTilePinWallTarget * 0.5f
            );
            for (int f = 0; f < 3; f++)
            {
                scene.Time = f / 60.0;
                renderer.Render(scene, 1f);
            }

            // Frame 3 (queenFrame = 3, where Queen row 2 samples lx = 3, missing pin at lx = 2): a soft light enters
            // the view, changing softCount from 0 to 1 while hard bit 0 stays stationary. A softCount-shifted
            // prevFullOcc reads bit 1 instead of bit 0 and lets 8-Queens drop the hard pin shadow.
            scene.Lights.Add(ShadowingPoint(position: new(3.5f, 2f, -1.5f), intensity: 2f, radius: 0.05f, entity: 101));
            for (int f = 3; f < 7; f++)
            {
                scene.Time = f / 60.0;
                renderer.Render(scene, 1f);
                renderer.LastScene.SoftLocalRayLightCount.Should().Be(1, "the added soft light must enter softCount");
                float[] hdr = renderer.ReadHdr();
                float calmLit = PixelLuma(hdr: hdr, x: pinPxX - 24, y: pinPxY);
                calmLit.Should().BeGreaterThan(0.1f);
                MinPinLuma(hdr: hdr, pinPxX: pinPxX, pinPxY: pinPxY)
                    .Should()
                    .BeLessThan(
                        0.05f * calmLit,
                        $"frame {f}: a stationary hard light must keep its sub-tile pin shadowed when softCount changes"
                    );
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static VulkanRenderer DynamicScaleRenderer() =>
        Gpu.CreateOffscreen(
            options: new()
            {
                Width = Width,
                Height = Height,
                FramesInFlight = 2,
                Validation = true,
                Impostors = false,
                ScreenTrace = new NoScreenTrace(),
                EnvironmentMap = new NoEnvironmentMap(),
                LocalShadows = LocalShadowAtlas.Default,
                Subsurface = new NoSubsurface(),
                Exposure = new FixedExposure(0),
                Bloom = new NoBloom(),
                Upscaling = new Fsr3Upscaling(FrameTimeTarget.Default, 0),
                CascadedLights = 0,
                RayShadows = true,
                WarmUpFrames = 0,
            },
            createOutput: (device, allocator, extent) =>
                new HeadlessTarget(device: device, allocator: allocator, extent: extent, bgra: false),
            headless: false
        );

    private static void FeedOverBudgetTimings(VulkanRenderer renderer) =>
        renderer.ScaleController!.Measure(
            new(
                renderer.DrawnFrames - 1,
                new PassTiming[]
                {
                    new("G-buffer", 100) { Stage = FrameGraph.Stage.GBuffer },
                    new("exposure", 0) { Stage = FrameGraph.Stage.Exposure },
                    new("FSR 3.1", 1) { Stage = FrameGraph.Stage.Upscale },
                    new("bloom", 1) { Stage = FrameGraph.Stage.Bloom },
                    new("tone map", 100) { Stage = FrameGraph.Stage.ToneMap },
                },
                202
            )
        );

    /// <summary>
    /// When dynamic render scaling changes context.Extent without a history reset or output resize, LocalShadowRayPass
    /// disables previous-frame tile-indexed fullTileOcc reuse so the shader never reads wrong tile rows or uninitialized
    /// buffer memory.
    /// </summary>
    [Fact]
    public void ADynamicRenderScaleExtentChangeDisablesPreviousFullTileOcclusionHistory()
    {
        VulkanRenderer renderer = DynamicScaleRenderer();
        try
        {
            LocalShadowRayPass localPass = renderer.Graph.Passes.OfType<LocalShadowRayPass>().Single();
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            RenderSnapshot scene = MakeSubTilePinScene(
                box: box,
                white: white,
                withPin: true,
                soft: false,
                pinHalfway: SubTilePinWallTarget * 0.5f
            );

            for (int f = 0; f < FrameHistory.CatchUpDraws + 2; f++)
            {
                scene.Time = f / 60.0;
                renderer.Render(scene, 1f);
            }

            Vector4 startViewport = renderer.LastScene.Constants.Viewport;
            bool sawExtentChange = false;
            for (int f = 0; f < 20; f++)
            {
                FeedOverBudgetTimings(renderer);
                Vector4 before = renderer.LastScene.Constants.Viewport;
                scene.Time += 1.0 / 60.0;
                renderer.Render(scene, 1f);
                if (renderer.LastScene.Constants.Viewport != before)
                {
                    sawExtentChange = true;
                    localPass
                        .LastUsedPrevFullOcc.Should()
                        .BeFalse("prevFullOcc must be disabled on the frame render extent changes");
                    break;
                }
            }

            sawExtentChange.Should().BeTrue($"dynamic scale must step from {startViewport.X}x{startViewport.Y}");
            Gpu.AssertClean(renderer);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A frame that throws between LocalShadowRayPass.Record and submission must not commit pending light history, so
    /// the retried frame keeps the last submitted stationary-light history and shadows the sub-tile pin cleanly.
    /// </summary>
    [Fact]
    public void AThrownFrameBeforeSubmitDoesNotCommitLocalShadowOcclusionHistory()
    {
        VulkanRenderer renderer = Renderer(cascadedLights: 0);
        try
        {
            var thrower = new ThrowOncePass();
            renderer.Graph.Add(FrameGraph.Stage.Readback, thrower);
            LocalShadowRayPass localPass = renderer.Graph.Passes.OfType<LocalShadowRayPass>().Single();
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            Vector2 targetPx = Gpu.Project(point: SubTilePinWallTarget, width: Width, height: Height);
            int pinPxX = (int)targetPx.X;
            int pinPxY = (int)targetPx.Y;

            RenderSnapshot stationary = MakeSubTilePinScene(
                box: box,
                white: white,
                withPin: true,
                soft: false,
                pinHalfway: SubTilePinWallTarget * 0.5f
            );
            for (int f = 0; f < 2; f++)
            {
                stationary.Time = f / 60.0;
                renderer.Render(stationary, 1f);
            }
            localPass.LastUsedPrevFullOcc.Should().BeTrue("two submitted frames establish local shadow history");

            // Throw after LocalShadowRayPass.Record on a frame with no local lights (pendingRan == false).
            RenderSnapshot noLights = Dark();
            noLights.Time = 2.0 / 60.0;
            thrower.Armed = true;
            Action failedTry = () => renderer.Render(noLights, 1f);
            failedTry.Should().Throw<SimulatedRenderThrow>();
            Gpu.AssertClean(renderer);

            // Retrying the original stationary frame must still reuse the committed history and keep the pin shadowed.
            stationary.Time = 2.0 / 60.0;
            renderer.Render(stationary, 1f);
            localPass
                .LastUsedPrevFullOcc.Should()
                .BeTrue("a thrown unsubmitted frame must not clear committed local shadow history");
            float[] hdr = renderer.ReadHdr();
            float calmLit = PixelLuma(hdr: hdr, x: pinPxX - 24, y: pinPxY);
            MinPinLuma(hdr: hdr, pinPxX: pinPxX, pinPxY: pinPxY)
                .Should()
                .BeLessThan(0.05f * calmLit, "the sub-tile pin stays shadowed after retrying a thrown frame");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private sealed class ThrowOncePass : RenderPass
    {
        public bool Armed { get; set; }

        public override string Name => "throw once";

        public override void Record(FrameContext context)
        {
            if (!Armed)
                return;
            Armed = false;
            throw new SimulatedRenderThrow();
        }
    }

    private sealed class SimulatedRenderThrow() : Exception("Simulated throw before frame submit.");

    private static void AssertLitPixelsUnchanged(Capture reference, Capture image, int least, string what)
    {
        int lit = 0;
        int differing = 0;
        for (int y = 0; y < image.Height; y++)
        for (int x = 0; x < image.Width; x++)
        {
            float expected = reference.Luma(x, y);
            if (expected < 0.15f)
                continue;
            lit++;
            if (MathF.Abs(image.Luma(x, y) - expected) > 2.5f / 255f)
                differing++;
        }

        lit.Should().BeGreaterThan(least, "the local light illuminates {0}", what);
        differing.Should().BeLessThanOrEqualTo(lit / 1000, "casting must not change {0} ({1} lit pixels)", what, lit);
    }
}
