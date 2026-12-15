using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Plane-aware contact occlusion and deterministic adaptive screen probes at 90-degree wall-ceiling and wall-floor
/// corners, thin pillars, and moving cameras (issue #411).
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class AdaptiveCornerProbeRenderTests(ITestOutputHelper output)
{
    private const int Width = 640;
    private const int Height = 360;
    private const float FloorTop = -1.5f;
    private const float CeilingBottom = 1.5f;
    private const float WallFace = 1.5f;
    private const int SettleFrames = 60;

    private static readonly Vector4 White = Vector4.One;
    private static readonly Vector4 Charcoal = new(new Vector3(0.04f), 1f);
    private static readonly Vector4 MidGray = new(new Vector3(0.45f), 1f);

    private static readonly Quaternion CeilingCreaseLook =
        Quaternion.CreateFromAxisAngle(Vector3.UnitY, -20 * MathF.PI / 180)
        * Quaternion.CreateFromAxisAngle(Vector3.UnitX, 12 * MathF.PI / 180);

    private static readonly Quaternion HallwayLook = Quaternion.CreateFromAxisAngle(
        Vector3.UnitY,
        -18 * MathF.PI / 180
    );

    private static VulkanRenderer Renderer(bool contactOcclusion) =>
        Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            upscaling: new NoUpscaling(),
            screenTrace: ScreenTrace.Default,
            screenProbes: true,
            contactOcclusion: contactOcclusion
        );

    private static RenderInstance Slab(MeshId box, MaterialId material, Vector3 min, Vector3 max, uint entity) =>
        Gpu.Instance(
            mesh: box,
            material: material,
            position: (min + max) / 2,
            scale: max - min,
            radius: (max - min).Length() / 2,
            chainDepth: TestChains.CamerasFrame,
            entity: entity
        );

    private static MaterialId Matte(VulkanRenderer renderer, Vector4 color) =>
        renderer.CreateMaterial(new(BaseColor: color, Roughness: 1, Reflectance: 0));

    private static MaterialId Glow(VulkanRenderer renderer, Vector3 radiance) =>
        renderer.CreateMaterial(new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: radiance));

    private static float Luminance(float[] rgba, int pixel) =>
        0.2126f * rgba[4 * pixel] + 0.7152f * rgba[4 * pixel + 1] + 0.0722f * rgba[4 * pixel + 2];

    private static void Step(VulkanRenderer renderer, RenderSnapshot scene)
    {
        scene.Time += FrameHistoryTesting.FilmStep;
        renderer.Render(scene, 1f);
    }

    /// <summary>
    /// A white ceiling meets a near-black wall at a 90-degree concave crease, lit indirectly by a floor emitter. On the
    /// wall side of the crease the blocker is the white ceiling, so wall probes have keptShare near 1; on the ceiling
    /// side the blocker is the dark wall, so ceiling probes have a low keptShare. Un-plane-weighted bilinear probesKept
    /// bleeds the wall probes' high keptShare across the crease onto the ceiling and over-darkens ceiling pixels right
    /// next to the wall. Plane-aware probesKept with adaptive corner probes must keep the ceiling crease near its
    /// contact-occlusion-off radiance (#411).
    /// </summary>
    [Fact]
    public void PlaneAwareContactOcclusionDoesNotBleedAcrossA90DegreeWallCeilingCrease()
    {
        float[] on = SettledCeilingCrease(contactOcclusion: true, filterPasses: 2);
        float[] off = SettledCeilingCrease(contactOcclusion: false, filterPasses: 2);
        var ratios = new List<float>();
        foreach ((int x, int y) in CeilingCreasePixels())
        {
            int pixel = y * Width + x;
            float lOff = Luminance(off, pixel);
            if (lOff > 1e-4f)
                ratios.Add(Luminance(on, pixel) / lOff);
        }
        float mean = ratios.Average();
        float min = ratios.Min();

        // At FilterPasses = 0 (unfiltered single-probe harmonics), probesKept directly reflects local plane isolation
        // without 5 x 5 ceiling-neighbor dilution, exposing any cross-crease wall-probe bleed cleanly.
        float[] onLocal = SettledCeilingCrease(contactOcclusion: true, filterPasses: 0);
        float[] offLocal = SettledCeilingCrease(contactOcclusion: false, filterPasses: 0);
        var localRatios = new List<float>();
        foreach ((int x, int y) in CeilingCreasePixels())
        {
            int pixel = y * Width + x;
            float lOff = Luminance(offLocal, pixel);
            if (lOff > 1e-4f)
                localRatios.Add(Luminance(onLocal, pixel) / lOff);
        }
        float localMean = localRatios.Average();
        output.WriteLine(
            $"white ceiling / dark wall crease kept share (on/off): default mean {mean:F4} min {min:F4}, local (reach 0) mean {localMean:F4}"
        );
        mean.Should()
            .BeGreaterThan(
                0.755f,
                "plane-aware probesKept must avoid wall-probe bleed across the 90-degree crease (main: 0.727)"
            );
        localMean
            .Should()
            .BeGreaterThan(
                0.84f,
                "without 5 x 5 neighbor dilution, wall probes whose blocker is the white ceiling must not bleed keptShare = 1 onto ceiling pixels"
            );
    }

    /// <summary>
    /// A bright matte side wall meets a dimmer ceiling at a 90-degree crease inside a room whose bright wall emitter
    /// shines upward through a narrow slot onto the wall alone while the ceiling sits in dim indirect light. Right next
    /// to the crease (2 pixels onto the ceiling), corner tiles whose single jittered base probe lands on the bright wall
    /// bleed bright light across the crease and hop from frame to frame on newly revealed frames. Adaptive corner probes
    /// must keep ceiling diffuse light right beside the crease even and free of cross-crease bleed (#411).
    /// </summary>
    [Fact]
    public void NinetyDegreeWallCeilingCreaseKeepsEvenDiffuseShadingWithoutCrossCreaseBleed()
    {
        (float peakRatio, float maxTileStep, float wallToCeilingRatio) = MeasureCornerBleedOnFreshFrames();
        output.WriteLine(
            $"fresh 90-deg crease: ceiling peak/interior {peakRatio:F3}, max adjacent step {maxTileStep:F3}, wall/ceiling {wallToCeilingRatio:F2}"
        );
        wallToCeilingRatio.Should().BeGreaterThan(1.5f, "the side wall must be noticeably brighter than the ceiling");
        peakRatio
            .Should()
            .BeLessThan(
                1.25f,
                "adaptive ceiling probes in corner tiles must stop bright wall probes from bleeding onto ceiling pixels near the crease"
            );
        maxTileStep
            .Should()
            .BeLessThan(
                0.20f,
                "adaptive corner probes must eliminate bright/dark tile hopping along the 90-degree crease"
            );
    }

    /// <summary>
    /// A narrow matte pillar (about 5 pixels wide, much narrower than a 16 x 16 probe tile) stands in front of a
    /// brightly lit background wall while the pillar's front face sees only a dim rear fill light. As the camera pans
    /// slowly across the pillar, base tiles frequently miss the 5-pixel strip and bleed bright background wall radiance
    /// onto the pillar or hop between frames. Adaptive probes spawned on the pillar must keep its diffuse light close
    /// to a wide reference wall on the exact same plane (#411).
    /// </summary>
    [Fact]
    public void ThinPillarInFrontOfABrightWallMatchesWideReferencePlaneWithoutFlicker()
    {
        (float wideMean, float _) = MeasurePanningPillarOrWidePlane(wide: true);
        (float pillarMean, float pillarPeakRatio) = MeasurePanningPillarOrWidePlane(wide: false);
        float relativeError = MathF.Abs(pillarMean - wideMean) / MathF.Max(wideMean, 1e-5f);
        output.WriteLine(
            $"panning thin pillar vs wide plane: wide {wideMean:F4}, pillar {pillarMean:F4}, "
                + $"relError {relativeError:F4}, peak/wide {pillarPeakRatio:F3}"
        );
        wideMean.Should().BeGreaterThan(0.02f, "the dim fill light lights the front plane");
        relativeError
            .Should()
            .BeLessThan(
                0.20f,
                "a thin pillar narrower than one probe tile must get adaptive probes on its own plane instead of background wall bleed"
            );
        pillarPeakRatio
            .Should()
            .BeLessThan(
                1.35f,
                "no panning frame may lose pillar probes and flash with bright background wall radiance"
            );
    }

    /// <summary>
    /// While the camera walks steadily along a hallway showing both a white-ceiling/dark-wall crease and a
    /// white-floor/dark-wall crease with contact occlusion on, plane-aware probesKept and adaptive corner probes must
    /// keep both creases free of cross-crease dark banding during motion (#411).
    /// </summary>
    [Fact]
    public void MovingCameraAlongA90DegreeCornerKeepsWallFloorAndWallCeilingCreasesCalm()
    {
        (float ceilMeanOnOff, float floorMeanOnOff, float ceilMinOnOff, float floorMinOnOff) =
            MeasureMovingHallwayCreaseKeptShares();
        output.WriteLine(
            $"moving hallway creases (on/off): ceiling mean {ceilMeanOnOff:F4} min {ceilMinOnOff:F4}, "
                + $"floor mean {floorMeanOnOff:F4} min {floorMinOnOff:F4}"
        );
        ceilMeanOnOff
            .Should()
            .BeGreaterThan(
                0.82f,
                "moving along a 90-degree wall-ceiling corner must not bleed wall keptShare across the crease onto the ceiling (main: 0.806)"
            );
        floorMeanOnOff
            .Should()
            .BeGreaterThan(
                0.82f,
                "moving along a 90-degree wall-floor corner must not bleed wall keptShare across the crease onto the floor (main: 0.815)"
            );
        MathF
            .Min(ceilMinOnOff, floorMinOnOff)
            .Should()
            .BeGreaterThan(
                0.755f,
                "neither crease may show patchy dark corner tiles during camera motion (main: 0.727)"
            );
    }

    /// <summary>
    /// Two narrow foreground vertical occluders (standing like a walking character's legs) frame a narrow strip of
    /// horizontal floor between them. Without adaptive probes and a normal-aware fallback, tiles straddling the legs
    /// place their single probe on the leg and floor pixels between the legs fall into a single-probe fallback that
    /// picks a leg probe or hops across 16 x 16 tile squares. Adaptive corner/silhouette probes and normal-aware
    /// fallback must keep the floor strip between the occluders smooth and matched to the unobstructed floor (#411).
    /// </summary>
    [Fact]
    public void FloorBetweenTwoForegroundOccludersStaysSmoothWithoutProbeTileBlocks()
    {
        (float gapMean, float openMean, float maxTileJump) = MeasureFloorBetweenForegroundOccluders();
        float relError = MathF.Abs(gapMean - openMean) / MathF.Max(openMean, 1e-5f);
        output.WriteLine(
            $"floor between foreground legs: gap {gapMean:F4}, open {openMean:F4}, relError {relError:F4}, max tile jump {maxTileJump:F4}"
        );
        openMean.Should().BeGreaterThan(0.05f, "the overhead light illuminates the floor");
        relError
            .Should()
            .BeLessThan(
                0.20f,
                "floor pixels framed between foreground occluders must get coplanar floor probes instead of leg probes"
            );
        maxTileJump
            .Should()
            .BeLessThan(
                0.15f,
                "floor pixels between foreground legs must not show razor-sharp 16 x 16 probe-tile squares"
            );
    }

    /// <summary>
    /// Rendering a scene with active adaptive corner and thin-pillar probes across camera motion twice in separate
    /// deterministic renderer runs must produce bit-identical HDR images (#411).
    /// </summary>
    [Fact]
    public void AdaptiveCornerProbesDrawBitIdenticalFramesTwice()
    {
        (float[] first, uint baseFirst, uint overflowFirst) = RenderDeterministicCornerAndPillarSequence();
        (float[] second, _, uint overflowSecond) = RenderDeterministicCornerAndPillarSequence();
        uint cap = (baseFirst + 3u) / 4u;
        output.WriteLine($"adaptive counts: {overflowFirst}/{cap} (base {baseFirst}, cap 25% of base grid)");
        overflowFirst.Should().BeGreaterThan(0u, "corners and thin pillar must spawn adaptive overflow probes");
        overflowFirst.Should().BeLessThanOrEqualTo(cap, "adaptive overflow count must respect the 25% cap");
        overflowSecond.Should().Be(overflowFirst, "adaptive overflow allocation must be deterministic");
        first
            .Should()
            .Equal(second, "adaptive probe classification, allocation, and unified shading must be bit-deterministic");
    }

    /// <summary>
    /// Adaptive corner probes must run cleanly with FilterPasses = 0 (unfiltered RawCells), FilterPasses = 1 (odd pass
    /// ping-pong), and history resets without NaN/Inf or stale overflow records (#411).
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void AdaptiveCornerProbesProduceFiniteOutputWithZeroOrOddFilterPassesAndHistoryReset(int filterPasses)
    {
        VulkanRenderer renderer = Renderer(contactOcclusion: true);
        try
        {
            renderer.ScreenProbeFilterPasses = filterPasses;
            RenderSnapshot scene = BuildBrightWallDarkCeilingScene(renderer);
            for (int frame = 0; frame < 6; frame++)
            {
                if (frame == 3)
                    scene.CameraCuts++;
                Step(renderer, scene);
            }
            (uint baseCount, uint overflowCount) = renderer.ReadScreenProbeAdaptiveCounts();
            uint cap = (baseCount + 3u) / 4u;
            baseCount.Should().BeGreaterThan(0u);
            overflowCount.Should().BeGreaterThan(0u);
            overflowCount.Should().BeLessThanOrEqualTo(cap);
            float[] hdr = renderer.ReadHdr();
            hdr.Should().OnlyContain(v => float.IsFinite(v) && v >= 0f);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static float[] SettledCeilingCrease(bool contactOcclusion, int filterPasses)
    {
        VulkanRenderer renderer = Renderer(contactOcclusion);
        try
        {
            renderer.ScreenProbeFilterPasses = filterPasses;
            RenderSnapshot scene = BuildCeilingCreaseScene(renderer, wallColor: Charcoal, ceilingColor: White);
            for (int frame = 0; frame < SettleFrames; frame++)
                Step(renderer, scene);
            return renderer.ReadHdr();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static RenderSnapshot BuildCeilingCreaseScene(
        VulkanRenderer renderer,
        Vector4 wallColor,
        Vector4 ceilingColor
    )
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MeshId plane = renderer.CreateMesh(Primitives.Plane(0.5f));
        RenderSnapshot scene = Gpu.DarkSnapshot();
        scene.Lights.Clear();
        scene.Instances.Add(
            Slab(
                box: box,
                material: Matte(renderer, ceilingColor),
                min: new(-10, CeilingBottom, -30),
                max: new(10, CeilingBottom + 0.2f, 4),
                entity: 1
            )
        );
        scene.Instances.Add(
            Slab(
                box: box,
                material: Matte(renderer, wallColor),
                min: new(WallFace, FloorTop, -30),
                max: new(WallFace + 0.2f, CeilingBottom, 4),
                entity: 2
            )
        );
        scene.Instances.Add(
            Gpu.Instance(
                mesh: plane,
                material: Glow(renderer, new(4, 4, 4)),
                position: new(-1.5f, CeilingBottom - 2.8f, -8),
                scale: new(6, 1, 12),
                chainDepth: TestChains.CamerasFrame,
                entity: 3
            )
        );
        scene.Camera.Rotation = CeilingCreaseLook;
        scene.Camera.PreviousRotation = CeilingCreaseLook;
        return scene;
    }

    private static IEnumerable<(int X, int Y)> CeilingCreasePixels()
    {
        for (float ahead = 1.8f; ahead <= 4.2f; ahead += 0.2f)
        {
            Vector2 edge = Gpu.Project(
                point: new(WallFace - 0.04f, CeilingBottom, -ahead),
                cameraRotation: CeilingCreaseLook,
                width: Width,
                height: Height
            );
            int x = Math.Clamp((int)MathF.Round(edge.X), 8, Width - 9);
            int y = Math.Clamp((int)MathF.Round(edge.Y), 8, Height - 9);
            yield return (x, y);
        }
    }

    private static RenderSnapshot BuildBrightWallDarkCeilingScene(VulkanRenderer renderer)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        RenderSnapshot scene = Gpu.DarkSnapshot();
        scene.Lights.Clear();
        // A white right wall lit brightly by a tall emitter on the far left shining ONLY onto the right wall, while an
        // opaque roof baffle shields the ceiling so the ceiling receives only dim indirect bounce.
        scene.Instances.Add(
            Slab(
                box: box,
                material: Matte(renderer, White),
                min: new(-6, CeilingBottom, -20),
                max: new(WallFace + 0.2f, CeilingBottom + 0.2f, 4),
                entity: 1
            )
        );
        scene.Instances.Add(
            Slab(
                box: box,
                material: Matte(renderer, Charcoal),
                min: new(-6, FloorTop - 0.2f, -20),
                max: new(WallFace + 0.2f, FloorTop, 4),
                entity: 2
            )
        );
        scene.Instances.Add(
            Slab(
                box: box,
                material: Matte(renderer, White),
                min: new(WallFace, FloorTop, -20),
                max: new(WallFace + 0.2f, CeilingBottom, 4),
                entity: 3
            )
        );
        // Bright emitter on the left facing +X directly onto the upper right wall (cos ~ 1.0), while the ceiling above
        // sees it only at a grazing angle (cos ~ 0.15) and stays much dimmer.
        scene.Instances.Add(
            Slab(
                box: box,
                material: Glow(renderer, new(24, 24, 24)),
                min: new(-2.5f, 0.2f, -18),
                max: new(-2.3f, 1.35f, 2),
                entity: 4
            )
        );
        scene.Camera.Rotation = CeilingCreaseLook;
        scene.Camera.PreviousRotation = CeilingCreaseLook;
        return scene;
    }

    private static (float PeakRatio, float MaxTileStep, float WallToCeilingRatio) MeasureCornerBleedOnFreshFrames()
    {
        VulkanRenderer renderer = Renderer(contactOcclusion: false);
        try
        {
            RenderSnapshot scene = BuildBrightWallDarkCeilingScene(renderer);
            // Measure fresh probe diffuse light on frame 1 (no 60-frame temporal smoothing hiding corner tile hops!).
            Step(renderer, scene);
            Step(renderer, scene);
            float[] diffuse = renderer.ReadScreenProbeDiffuse();

            var creaseLumas = new List<float>();
            var interiorLumas = new List<float>();
            var wallLumas = new List<float>();
            for (float ahead = 1.8f; ahead <= 4.4f; ahead += 0.08f)
            {
                Vector2 edge = Gpu.Project(
                    point: new(WallFace - 0.03f, CeilingBottom, -ahead),
                    cameraRotation: CeilingCreaseLook,
                    width: Width,
                    height: Height
                );
                int cx = Math.Clamp((int)MathF.Round(edge.X), 4, Width - 5);
                int cy = Math.Clamp((int)MathF.Round(edge.Y), 4, Height - 5);
                creaseLumas.Add(Luminance(diffuse, cy * Width + cx));

                Vector2 interior = Gpu.Project(
                    point: new(WallFace - 0.65f, CeilingBottom, -ahead),
                    cameraRotation: CeilingCreaseLook,
                    width: Width,
                    height: Height
                );
                int ix = Math.Clamp((int)MathF.Round(interior.X), 4, Width - 5);
                int iy = Math.Clamp((int)MathF.Round(interior.Y), 4, Height - 5);
                interiorLumas.Add(Luminance(diffuse, iy * Width + ix));

                Vector2 wall = Gpu.Project(
                    point: new(WallFace, CeilingBottom - 0.5f, -ahead),
                    cameraRotation: CeilingCreaseLook,
                    width: Width,
                    height: Height
                );
                int wx = Math.Clamp((int)MathF.Round(wall.X), 4, Width - 5);
                int wy = Math.Clamp((int)MathF.Round(wall.Y), 4, Height - 5);
                wallLumas.Add(Luminance(diffuse, wy * Width + wx));
            }
            float interiorMean = interiorLumas.Average();
            float peakRatio = creaseLumas.Max() / MathF.Max(interiorMean, 1e-5f);
            float maxStep = 0;
            for (int i = 1; i < creaseLumas.Count; i++)
                maxStep = MathF.Max(
                    maxStep,
                    MathF.Abs(creaseLumas[i] - creaseLumas[i - 1]) / MathF.Max(interiorMean, 1e-5f)
                );
            float wallRatio = wallLumas.Average() / MathF.Max(interiorMean, 1e-5f);
            return (peakRatio, maxStep, wallRatio);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static (float Mean, float PeakOverMean) MeasurePanningPillarOrWidePlane(bool wide)
    {
        VulkanRenderer renderer = Renderer(contactOcclusion: false);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Lights.Clear();
            // Bright background wall at z = -5.5 lit strongly by emitters behind the pillar.
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: Matte(renderer, White),
                    min: new(-8, -4, -5.7f),
                    max: new(8, 4, -5.5f),
                    entity: 1
                )
            );
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: Glow(renderer, new(24, 24, 24)),
                    min: new(-5, -3, -4.3f),
                    max: new(-1.2f, 3, -4.1f),
                    entity: 2
                )
            );
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: Glow(renderer, new(24, 24, 24)),
                    min: new(1.2f, -3, -4.3f),
                    max: new(5, 3, -4.1f),
                    entity: 3
                )
            );
            // Thin pillar (~5 px wide x ~14 px tall at z = -3.0) or wide reference wall at z = -3.0.
            float halfW = wide ? 3.0f : 0.024f;
            float halfH = wide ? 2.5f : 0.07f;
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: Matte(renderer, MidGray),
                    min: new(-halfW, -halfH, -3.2f),
                    max: new(halfW, halfH, -3.0f),
                    entity: 4
                )
            );
            // Dim fill behind camera lighting the front of the pillar / reference plane.
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: Glow(renderer, new(0.8f, 0.8f, 0.8f)),
                    min: new(-4, -3, 2.5f),
                    max: new(4, 3, 2.7f),
                    entity: 5
                )
            );

            // Pan horizontally across multiple 16 x 16 probe tiles so the thin pillar moves over tile boundaries.
            var frameMeans = new List<float>();
            for (int frame = 0; frame < 24; frame++)
            {
                float yaw = (frame - 12) * 0.004f;
                float prevYaw = frame == 0 ? yaw : (frame - 13) * 0.004f;
                scene.Camera.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
                scene.Camera.PreviousRotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, prevYaw);
                Step(renderer, scene);
                if (frame < 8)
                    continue;
                float[] hdr = renderer.ReadHdr();
                Vector2 center = Gpu.Project(
                    point: new(0, 0, -3.0f),
                    cameraRotation: scene.Camera.Rotation,
                    width: Width,
                    height: Height
                );
                int cx = (int)MathF.Round(center.X);
                int cy = (int)MathF.Round(center.Y);
                float sum = 0;
                int count = 0;
                for (int dy = -3; dy <= 3; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    sum += Luminance(hdr, (cy + dy) * Width + (cx + dx));
                    count++;
                }
                frameMeans.Add(sum / count);
            }
            float mean = frameMeans.Average();
            float peakRatio = frameMeans.Max() / MathF.Max(mean, 1e-5f);
            return (mean, peakRatio);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static (
        float CeilMean,
        float FloorMean,
        float CeilMin,
        float FloorMin
    ) MeasureMovingHallwayCreaseKeptShares()
    {
        (float[] onCeil, float[] onFloor) = RunMovingHallway(contactOcclusion: true);
        (float[] offCeil, float[] offFloor) = RunMovingHallway(contactOcclusion: false);
        var ceilRatios = onCeil.Zip(offCeil, (a, b) => b > 1e-4f ? a / b : 1f).ToList();
        var floorRatios = onFloor.Zip(offFloor, (a, b) => b > 1e-4f ? a / b : 1f).ToList();
        return (ceilRatios.Average(), floorRatios.Average(), ceilRatios.Min(), floorRatios.Min());
    }

    private static (float[] CeilCrease, float[] FloorCrease) RunMovingHallway(bool contactOcclusion)
    {
        VulkanRenderer renderer = Renderer(contactOcclusion);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Lights.Clear();
            // White ceiling & floor meeting a dark charcoal side wall at 90 degrees, lit by a neutral left emitter.
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: Matte(renderer, White),
                    min: new(-6, CeilingBottom, -30),
                    max: new(WallFace + 0.2f, CeilingBottom + 0.2f, 4),
                    entity: 1
                )
            );
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: Matte(renderer, White),
                    min: new(-6, FloorTop - 0.2f, -30),
                    max: new(WallFace + 0.2f, FloorTop, 4),
                    entity: 2
                )
            );
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: Matte(renderer, Charcoal),
                    min: new(WallFace, FloorTop, -30),
                    max: new(WallFace + 0.2f, CeilingBottom, 4),
                    entity: 3
                )
            );
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: Glow(renderer, new(3, 3, 3)),
                    min: new(-3.8f, -1.2f, -26),
                    max: new(-3.6f, 1.2f, 2),
                    entity: 4
                )
            );
            scene.Camera.Rotation = HallwayLook;
            scene.Camera.PreviousRotation = HallwayLook;

            const float walkStep = 0.03f;
            for (int frame = 0; frame < 48; frame++)
            {
                float z = -walkStep * frame;
                float prevZ = -walkStep * Math.Max(0, frame - 1);
                scene.Camera.Position = new(0, 0, z);
                scene.Camera.PreviousPosition = new(0, 0, prevZ);
                Step(renderer, scene);
            }
            float[] hdr = renderer.ReadHdr();
            var ceilSamples = new List<float>();
            var floorSamples = new List<float>();
            for (float ahead = 1.8f; ahead <= 4.6f; ahead += 0.2f)
            {
                Vector2 cp = Gpu.Project(
                    point: new(WallFace - 0.04f, CeilingBottom, -ahead),
                    cameraRotation: HallwayLook,
                    width: Width,
                    height: Height
                );
                int cx = Math.Clamp((int)MathF.Round(cp.X), 4, Width - 5);
                int cy = Math.Clamp((int)MathF.Round(cp.Y), 4, Height - 5);
                ceilSamples.Add(Luminance(hdr, cy * Width + cx));

                Vector2 fp = Gpu.Project(
                    point: new(WallFace - 0.04f, FloorTop, -ahead),
                    cameraRotation: HallwayLook,
                    width: Width,
                    height: Height
                );
                int fx = Math.Clamp((int)MathF.Round(fp.X), 4, Width - 5);
                int fy = Math.Clamp((int)MathF.Round(fp.Y), 4, Height - 5);
                floorSamples.Add(Luminance(hdr, fy * Width + fx));
            }
            return ([.. ceilSamples], [.. floorSamples]);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static (float GapMean, float OpenMean, float MaxTileJump) MeasureFloorBetweenForegroundOccluders()
    {
        VulkanRenderer renderer = Renderer(contactOcclusion: false);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Lights.Clear();
            // Evenly lit matte gray floor seen 20 deg down, lit from above by an overhead emitter.
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: Matte(renderer, MidGray),
                    min: new(-6, FloorTop - 0.2f, -15),
                    max: new(6, FloorTop, 4),
                    entity: 1
                )
            );
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: Glow(renderer, new(3, 3, 3)),
                    min: new(-4, 2.2f, -10),
                    max: new(4, 2.4f, 0),
                    entity: 2
                )
            );
            // Two dark vertical occluder posts ("legs") standing on the floor at z = -2.2, leaving a narrow ~12 px
            // floor gap between them so tiles straddling the legs frequently place their base probe on the dark legs.
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: Matte(renderer, Charcoal),
                    min: new(-0.22f, FloorTop, -2.35f),
                    max: new(-0.04f, 0.2f, -2.15f),
                    entity: 3
                )
            );
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: Matte(renderer, Charcoal),
                    min: new(0.04f, FloorTop, -2.35f),
                    max: new(0.22f, 0.2f, -2.15f),
                    entity: 4
                )
            );
            Quaternion look = Gpu.PitchDown(20 * MathF.PI / 180);
            scene.Camera.Rotation = look;
            scene.Camera.PreviousRotation = look;

            // Measure on fresh frame 2 (no 60-frame still history hiding tile squares).
            Step(renderer, scene);
            Step(renderer, scene);
            float[] diffuse = renderer.ReadScreenProbeDiffuse();

            // Sample vertical strip of floor between the two legs (x = Width / 2) and open floor well to the right.
            var gapLumas = new List<float>();
            var openLumas = new List<float>();
            for (float ahead = 2.6f; ahead <= 4.2f; ahead += 0.08f)
            {
                Vector2 gp = Gpu.Project(
                    point: new(0f, FloorTop, -ahead),
                    cameraRotation: look,
                    width: Width,
                    height: Height
                );
                int gy = Math.Clamp((int)MathF.Round(gp.Y), 4, Height - 5);
                gapLumas.Add(Luminance(diffuse, gy * Width + Width / 2));
                openLumas.Add(Luminance(diffuse, gy * Width + Width / 2 + 120));
            }
            float openMean = openLumas.Average();
            float gapMean = gapLumas.Average();
            float maxJump = 0;
            for (int i = 1; i < gapLumas.Count; i++)
                maxJump = MathF.Max(maxJump, MathF.Abs(gapLumas[i] - gapLumas[i - 1]) / MathF.Max(openMean, 1e-5f));
            return (gapMean, openMean, maxJump);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static (float[] Hdr, uint BaseCount, uint OverflowCount) RenderDeterministicCornerAndPillarSequence()
    {
        VulkanRenderer renderer = Renderer(contactOcclusion: true);
        try
        {
            RenderSnapshot scene = BuildBrightWallDarkCeilingScene(renderer);
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: Matte(renderer, MidGray),
                    min: new(0.75f, FloorTop, -3.1f),
                    max: new(0.84f, CeilingBottom, -3.0f),
                    entity: 10
                )
            );
            for (int frame = 0; frame < 16; frame++)
            {
                float z = -0.025f * frame;
                float prevZ = -0.025f * Math.Max(0, frame - 1);
                scene.Camera.Position = new(0, 0, z);
                scene.Camera.PreviousPosition = new(0, 0, prevZ);
                Step(renderer, scene);
            }
            (uint baseCount, uint overflowCount) = renderer.ReadScreenProbeAdaptiveCounts();
            return (renderer.ReadHdr(), baseCount, overflowCount);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
