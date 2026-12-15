using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// A thin grazing window sill illuminated by the Sun under FSR's subpixel camera jitter (issue #413, the orbit
/// hallway far window). The sill spans a fraction of one render pixel vertically, so Halton jitter hits its
/// upward-facing surface on only some phases and misses it on others. Because the Sun sits just above the horizon
/// ahead of the window, the sill catches a grazing specular reflection that must remain temporally smooth instead of
/// flashing bright white dots or bloom flares on hit phases.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class GrazingSillUnderJitterTests(ITestOutputHelper output)
{
    private const int Width = 960,
        Height = 540;

    /// <summary>Draws before measurement: two full 18-phase jitter cycles so temporal histories settle.</summary>
    private const int WarmUpDraws = 36;

    /// <summary>Measured draws: two full 18-phase jitter cycles at render scale 2/3.</summary>
    private const int MeasuredDraws = 36;

    /// <summary>Solar irradiance at 1 AU, in W/m², matching the orbit scene.</summary>
    private const float SunIrradiance = 1361f;

    /// <summary>Fixed exposure of the orbit hallway take, in stops.</summary>
    private const float ExposureStops = -3.64f;

    /// <summary>Distance from the eye to the front wall holding the far window opening, in m.</summary>
    private const float WallDistance = 30f;

    /// <summary>Thickness of the wall along Z, matching the orbit hull's 0.5 m wall.</summary>
    private const float WallThickness = 0.5f;

    /// <summary>Vertical drop from the eye to the top of the bottom sill, in m.</summary>
    private const float SillDrop = 1.0f;

    /// <summary>
    /// Largest 5 × 5 box-smoothed RMS step between consecutive frames allowed in the halo around the sill, in levels
    /// of 255. On main before the fix, the grazing sill flashes by 50 to 70 levels every 9 frames.
    /// </summary>
    private const double MaxBloomHaloStep = 6.0;

    /// <summary>
    /// Largest 5 × 5 box-smoothed RMS step between consecutive frames allowed right over the sill core, in levels of
    /// 255, with or without bloom.
    /// </summary>
    private const double MaxSillCoreStep = 5.0;

    /// <summary>
    /// Largest single-pixel frame-to-frame jump allowed along the sill strip when bloom is off, in levels of 255. On
    /// main before the fix, FSR pops a white bar by ~180 levels every 9 frames.
    /// </summary>
    private const double MaxNoBloomPixelJump = 45.0;

    /// <summary>Native no-jitter control bound, in levels of 255 (dither alone stays under 1.4 levels).</summary>
    private const double NativeVisibleStep = 1.4;

    [Fact]
    public void AThinGrazingSunlitSillStaysTemporallySmoothUnderSubpixelJitter() =>
        NoisePhases.Read(
            seed =>
            {
                SillMetrics metrics = MeasureSill(temporal: true, bloom: true, seed: seed);
                output.WriteLine(
                    $"bloom+fsr seed {seed}: halo5x5={metrics.HaloStep:F2} core5x5={metrics.CoreStep:F2} "
                        + $"maxJump={metrics.MaxPixelJump:F1} maxPxRms={metrics.MaxPixelRms:F2}"
                );
                metrics
                    .HaloStep.Should()
                    .BeLessThan(
                        MaxBloomHaloStep,
                        "a grazing sunlit sill under subpixel jitter must not flash a bloom halo every jitter cycle"
                    );
                metrics
                    .CoreStep.Should()
                    .BeLessThan(
                        MaxSillCoreStep,
                        "the bottom inner sill core must stay temporally smooth under subpixel jitter"
                    );
                return metrics.HaloStep;
            },
            setting: "all"
        );

    [Fact]
    public void AThinGrazingSunlitSillDoesNotPopBrightDotsWithoutBloomUnderSubpixelJitter() =>
        NoisePhases.Read(
            seed =>
            {
                SillMetrics metrics = MeasureSill(temporal: true, bloom: false, seed: seed);
                output.WriteLine(
                    $"no-bloom+fsr seed {seed}: halo5x5={metrics.HaloStep:F2} core5x5={metrics.CoreStep:F2} "
                        + $"maxJump={metrics.MaxPixelJump:F1} maxPxRms={metrics.MaxPixelRms:F2}"
                );
                metrics
                    .CoreStep.Should()
                    .BeLessThan(
                        MaxSillCoreStep,
                        "the sill must not pulse in 5 × 5 luminance under subpixel jitter when bloom is off"
                    );
                metrics
                    .MaxPixelJump.Should()
                    .BeLessThan(
                        MaxNoBloomPixelJump,
                        "the sill must not pop sharp white dots on hit jitter phases when bloom is off"
                    );
                return metrics.MaxPixelJump;
            },
            setting: "all"
        );

    [Fact]
    public void AThinGrazingSunlitSillIsStillWithoutSubpixelJitter()
    {
        SillMetrics metrics = MeasureSill(temporal: false, bloom: true, seed: 0);
        output.WriteLine(
            $"native+bloom: halo5x5={metrics.HaloStep:F2} core5x5={metrics.CoreStep:F2} "
                + $"maxJump={metrics.MaxPixelJump:F1}"
        );
        metrics
            .HaloStep.Should()
            .BeLessThan(NativeVisibleStep, "without subpixel jitter a still sill stays still on screen");
        metrics
            .CoreStep.Should()
            .BeLessThan(NativeVisibleStep, "without subpixel jitter the sill core stays still on screen");
    }

    [Fact]
    public void AWideGrazingSunlitFloorKeepsItsDirectSpecularHighlight()
    {
        VulkanRenderer renderer = Headless(temporal: true, bloom: false, seed: 0);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f, 0.5f, 0.5f)));
            MaterialId hull = renderer.CreateMaterial(
                new(BaseColor: new(x: 0.8f, y: 0.8f, z: 0.82f, w: 1), Roughness: 0.38f, Reflectance: 0.5f)
            );
            int sillY = SillRow();
            Capture firstImage = default!;
            Capture image = default!;
            // Render an empty frame first so draw 1 is a normal 1/60 s step (not a still warm-up) where the wide
            // grazing floor appears fresh with surface age 1, directly exercising point-to-plane continuity.
            for (int draw = 0; draw <= WarmUpDraws; draw++)
            {
                RenderSnapshot snapshot = SunSnapshot(draw: draw, irradiance: 40f);
                snapshot.Ambient.Intensity = 0;
                if (draw >= 1)
                    snapshot.Instances.Add(
                        Gpu.Instance(
                            mesh: box,
                            material: hull,
                            position: new(0, -SillDrop - 0.5f, -WallDistance),
                            scale: new(40, 1, 40),
                            chainDepth: TestChains.CamerasFrame,
                            radius: 30,
                            entity: 1
                        )
                    );
                image = Gpu.RenderAndCapture(renderer: renderer, snapshot: snapshot, name: "wide-grazing-floor");
                if (draw == 1)
                    firstImage = image;
            }
            double firstLuma = 255.0 * firstImage.Luma(Width / 2, sillY);
            double floorLuma = 255.0 * image.Luma(Width / 2, sillY);
            output.WriteLine(
                $"Wide grazing sunlit floor luma under FSR at ({Width / 2}, {sillY}): draw1={firstLuma:F1}, steady={floorLuma:F1}"
            );
            firstLuma
                .Should()
                .BeGreaterThan(
                    240.0,
                    "a newly visible wide grazing sunlit floor must keep its direct specular highlight on its first draw"
                );
            floorLuma
                .Should()
                .BeGreaterThan(240.0, "a wide grazing sunlit floor must keep its full direct specular highlight");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void AOnePointTwoPixelGrazingSillStaysSmoothUnderSubpixelJitter()
    {
        VulkanRenderer renderer = Headless(temporal: true, bloom: true, seed: 0);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f, 0.5f, 0.5f)));
            MaterialId hull = renderer.CreateMaterial(
                new(BaseColor: new(x: 0.8f, y: 0.8f, z: 0.82f, w: 1), Roughness: 0.38f, Reflectance: 0.5f)
            );
            const float nearWall = 11.5f;
            var frames = new List<Capture>(MeasuredDraws);
            for (int draw = 0; draw < WarmUpDraws + MeasuredDraws; draw++)
            {
                Capture image = Gpu.RenderAndCapture(
                    renderer: renderer,
                    snapshot: SillSnapshot(box: box, hull: hull, draw: draw, wallDistance: nearWall),
                    name: "near-sill"
                );
                if (draw >= WarmUpDraws)
                    frames.Add(image);
            }
            int row = SillRow(nearWall);
            SillMetrics metrics = Analyze(frames: frames, centerX: Width / 2, centerY: row);
            output.WriteLine(
                $"1.2px sill (d={nearWall}m, row={row}): halo5x5={metrics.HaloStep:F2} core5x5={metrics.CoreStep:F2} "
                    + $"maxJump={metrics.MaxPixelJump:F1} maxPxRms={metrics.MaxPixelRms:F2}"
            );
            metrics.HaloStep.Should().BeLessThan(MaxBloomHaloStep);
            metrics.CoreStep.Should().BeLessThan(MaxSillCoreStep);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void AFreshlyVisibleOnePointTwoPixelGrazingSillRampsSmoothlyWithoutTwoRowPops() =>
        NoisePhases.Read(
            seed =>
            {
                VulkanRenderer renderer = Headless(temporal: true, bloom: false, seed: seed);
                try
                {
                    MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f, 0.5f, 0.5f)));
                    MaterialId hull = renderer.CreateMaterial(
                        new(BaseColor: new(x: 0.8f, y: 0.8f, z: 0.82f, w: 1), Roughness: 0.38f, Reflectance: 0.5f)
                    );
                    const float nearWall = 11.5f;
                    // Draw 0 is empty so draws 1..7 exercise the freshly visible ramp (surface age 1..7) where jitter
                    // alternates between 1-row and 2-row hits on a 1.2-px sill. Moderate irradiance (40 W/m²) with no
                    // ambient keeps roughness 1.0 dim while un-widened roughness 0.38 saturates to 255.
                    RenderSnapshot empty = SunSnapshot(draw: 0, wallDistance: nearWall, irradiance: 40f);
                    empty.Ambient.Intensity = 0;
                    _ = Gpu.RenderAndCapture(renderer: renderer, snapshot: empty, name: "cut");
                    int row = SillRow(nearWall);
                    double[] lumas = new double[7];
                    double draw1Peak = 0;
                    for (int draw = 1; draw <= 7; draw++)
                    {
                        RenderSnapshot snap = SillSnapshot(
                            box: box,
                            hull: hull,
                            draw: draw,
                            wallDistance: nearWall,
                            irradiance: 40f
                        );
                        snap.Ambient.Intensity = 0;
                        Capture frame = Gpu.RenderAndCapture(
                            renderer: renderer,
                            snapshot: snap,
                            name: "fresh-near-sill"
                        );
                        lumas[draw - 1] = 255.0 * BoxLuma(frame: frame, x: Width / 2, y: row);
                        if (draw == 1)
                            for (int dy = -2; dy <= 2; dy++)
                                draw1Peak = Math.Max(draw1Peak, 255.0 * frame.Luma(Width / 2, row + dy));
                    }

                    double maxDrop = 0;
                    for (int i = 2; i < lumas.Length; i++)
                        maxDrop = Math.Max(maxDrop, lumas[i - 1] - lumas[i]);
                    output.WriteLine(
                        $"fresh 1.2px sill seed {seed}: draw1Peak={draw1Peak:F1} box=[{string.Join(", ", lumas.Select(v => v.ToString("F1")))}] maxDrop2to7={maxDrop:F2}"
                    );
                    draw1Peak
                        .Should()
                        .BeLessThan(
                            200.0,
                            "a freshly visible 1.2-px sill must stay roughness-widened on draw 1 even when jitter hits two rows"
                        );
                    maxDrop
                        .Should()
                        .BeLessThan(
                            10.0,
                            "a freshly visible 1.2-px sill must ramp smoothly across draws 2..7 without 2-row specular pops"
                        );
                    return draw1Peak;
                }
                finally
                {
                    Gpu.DisposeAndAssertClean(renderer);
                }
            },
            setting: "all"
        );

    [Fact]
    public void ASlidingGlintOnAWideGrazingFloorLeavesNoBloomTrail()
    {
        // A wide grazing floor (N dot V = 0.033 at the far horizon) must be classified as a wide surface in bloom's
        // source history via 3D point-to-plane continuity, so a specular glint sliding across it leaves no bloom trail.
        VulkanRenderer renderer = Headless(temporal: true, bloom: true, seed: 0);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f, 0.5f, 0.5f)));
            MaterialId floor = renderer.CreateMaterial(
                new(BaseColor: new(x: 0.8f, y: 0.8f, z: 0.82f, w: 1), Roughness: 0.15f, Reflectance: 0.5f)
            );
            const int totalDraws = 30;
            Capture last = default!;
            for (int draw = 0; draw < totalDraws; draw++)
            {
                // Sweep the Sun horizontally across the grazing floor from left to right.
                float azimuth = -0.35f + draw * 0.015f;
                Vector3 sunDir = Vector3.Normalize(
                    new(MathF.Sin(azimuth), SillDrop / WallDistance, -MathF.Cos(azimuth))
                );
                RenderSnapshot snapshot = Gpu.Snapshot(starDirection: sunDir, starIrradiance: SunIrradiance);
                snapshot.Ambient = new()
                {
                    SkyColor = Vector3.Zero,
                    GroundColor = Vector3.Zero,
                    Intensity = 0,
                };
                snapshot.Time = draw / 60d;
                snapshot.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: floor,
                        position: new(0, -SillDrop - 0.5f, -WallDistance),
                        scale: new(60, 1, 60),
                        chainDepth: TestChains.CamerasFrame,
                        radius: 45,
                        entity: 1
                    )
                );
                last = Gpu.RenderAndCapture(renderer: renderer, snapshot: snapshot, name: "grazing-glint");
            }

            // Locate the brightest pixel of the glint along the grazing floor row and compare bloom 48 px behind vs ahead.
            int row = SillRow();
            int peakX = Width / 2;
            double peakLuma = -1;
            for (int x = 100; x < Width - 100; x++)
            {
                double v = last.Luma(x, row);
                if (v > peakLuma)
                {
                    peakLuma = v;
                    peakX = x;
                }
            }
            double behind = 255.0 * BoxLuma(frame: last, x: peakX - 48, y: row);
            double ahead = 255.0 * BoxLuma(frame: last, x: peakX + 48, y: row);
            output.WriteLine(
                $"Grazing floor sliding glint at ({peakX}, {row}): peak={255.0 * peakLuma:F1}, behind48={behind:F2}, ahead48={ahead:F2}"
            );
            (255.0 * peakLuma)
                .Should()
                .BeGreaterThan(240.0, "the sliding glint must be bright on the wide grazing floor");
            (behind - ahead)
                .Should()
                .BeLessThan(
                    4.0,
                    "a wide grazing floor must stay out of bloom source history so a sliding glint leaves no bloom trail"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void AThinGrazingSunlitSillStaysSmoothUnderKeyAndFillAndSubpixelJitter()
    {
        SillMetrics metrics = MeasureSill(temporal: true, bloom: true, seed: 0, lightPairs: KeyAndFill.Default);
        output.WriteLine(
            $"key-and-fill bloom+fsr: halo5x5={metrics.HaloStep:F2} core5x5={metrics.CoreStep:F2} "
                + $"maxJump={metrics.MaxPixelJump:F1} maxPxRms={metrics.MaxPixelRms:F2}"
        );
        metrics
            .HaloStep.Should()
            .BeLessThan(MaxBloomHaloStep, "key-and-fill direct shading must not flash a bloom halo on a grazing sill");
        metrics
            .CoreStep.Should()
            .BeLessThan(MaxSillCoreStep, "key-and-fill direct shading must filter subpixel grazing sill spikes too");
    }

    private SillMetrics MeasureSill(bool temporal, bool bloom, int seed, LightPairSetting? lightPairs = null)
    {
        VulkanRenderer renderer = Headless(temporal: temporal, bloom: bloom, seed: seed, lightPairs: lightPairs);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f, 0.5f, 0.5f)));
            MaterialId hull = renderer.CreateMaterial(
                new(BaseColor: new(x: 0.8f, y: 0.8f, z: 0.82f, w: 1), Roughness: 0.38f, Reflectance: 0.5f)
            );
            var frames = new List<Capture>(MeasuredDraws);
            for (int draw = 0; draw < WarmUpDraws + MeasuredDraws; draw++)
            {
                Capture image = Gpu.RenderAndCapture(
                    renderer: renderer,
                    snapshot: SillSnapshot(box: box, hull: hull, draw: draw),
                    name: "grazing-sill"
                );
                if (draw >= WarmUpDraws)
                    frames.Add(image);
            }

            return Analyze(frames: frames, centerX: Width / 2, centerY: SillRow());
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static VulkanRenderer Headless(bool temporal, bool bloom, int seed, LightPairSetting? lightPairs = null) =>
        Gpu.CreateHeadless(
            new()
            {
                NoiseSeed = (uint)seed,
                Validation = true,
                Width = Width,
                Height = Height,
                Impostors = false,
                Bloom = bloom ? new Bloom(Threshold: 1, Knee: 0.5f, Strength: 0.25f, Levels: 6) : new NoBloom(),
                Exposure = new FixedExposure(ExposureStops),
                Upscaling = temporal ? new Fsr3Upscaling(new FixedRenderScale(2 / 3f), 0) : new NoUpscaling(),
                LightPairs = lightPairs ?? new LightPairSetting(new EveryLightPair()),
            }
        );

    private static RenderSnapshot SunSnapshot(
        int draw,
        float wallDistance = WallDistance,
        float irradiance = SunIrradiance
    )
    {
        var sunDirection = Vector3.Normalize(new(0, SillDrop / wallDistance, -1));
        RenderSnapshot snapshot = Gpu.Snapshot(starDirection: sunDirection, starIrradiance: irradiance);
        snapshot.Ambient = new()
        {
            SkyColor = new(16),
            GroundColor = new(16),
            Intensity = 1,
        };
        snapshot.Time = draw / 60d;
        return snapshot;
    }

    /// <summary>
    /// A shadowed front wall with a 6 m × 2 m opening at <paramref name="wallDistance"/> m whose 0.5 m-deep bottom sill
    /// lies <see cref="SillDrop"/> m below the eye and catches the grazing Sun directly ahead.
    /// </summary>
    private static RenderSnapshot SillSnapshot(
        MeshId box,
        MaterialId hull,
        int draw,
        float wallDistance = WallDistance,
        float irradiance = SunIrradiance
    )
    {
        RenderSnapshot snapshot = SunSnapshot(draw: draw, wallDistance: wallDistance, irradiance: irradiance);
        float wallZ = -wallDistance - WallThickness * 0.5f;
        AddBox(
            snapshot: snapshot,
            box: box,
            material: hull,
            center: new(0, -SillDrop - 1.5f, wallZ),
            size: new(20, 3, WallThickness),
            entity: 1
        );
        AddBox(
            snapshot: snapshot,
            box: box,
            material: hull,
            center: new(0, -SillDrop + 3.5f, wallZ),
            size: new(20, 3, WallThickness),
            entity: 2
        );
        AddBox(
            snapshot: snapshot,
            box: box,
            material: hull,
            center: new(-6.5f, -SillDrop + 1f, wallZ),
            size: new(7, 2, WallThickness),
            entity: 3
        );
        AddBox(
            snapshot: snapshot,
            box: box,
            material: hull,
            center: new(6.5f, -SillDrop + 1f, wallZ),
            size: new(7, 2, WallThickness),
            entity: 4
        );
        return snapshot;
    }

    private static void AddBox(
        RenderSnapshot snapshot,
        MeshId box,
        MaterialId material,
        Vector3 center,
        Vector3 size,
        uint entity
    ) =>
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: box,
                material: material,
                position: center,
                scale: size,
                chainDepth: TestChains.CamerasFrame,
                radius: size.Length() * 0.5f,
                entity: entity
            )
        );

    private static int SillRow(float wallDistance = WallDistance)
    {
        float ndcY = -(SillDrop / wallDistance) / MathF.Tan(Gpu.Fov * 0.5f);
        return (int)MathF.Round(Height * (0.5f - ndcY * 0.5f));
    }

    private static SillMetrics Analyze(List<Capture> frames, int centerX, int centerY)
    {
        const int ringInner = 5,
            ringOuter = 30;
        double haloStep = 0,
            coreStep = 0;
        for (int dy = -ringOuter; dy <= ringOuter; dy++)
        for (int dx = -ringOuter; dx <= ringOuter; dx++)
        {
            int d2 = dx * dx + dy * dy;
            if (d2 > ringOuter * ringOuter)
                continue;
            double rms = BoxStepRms(frames: frames, x: centerX + dx, y: centerY + dy);
            if (d2 < ringInner * ringInner)
                coreStep = Math.Max(coreStep, rms);
            else
                haloStep = Math.Max(haloStep, rms);
        }

        double maxJump = 0,
            maxPxRms = 0;
        for (int dy = -3; dy <= 3; dy++)
        for (int dx = -24; dx <= 24; dx++)
        {
            (double jump, double rms) = PixelMotion(frames: frames, x: centerX + dx, y: centerY + dy);
            maxJump = Math.Max(maxJump, jump);
            maxPxRms = Math.Max(maxPxRms, rms);
        }

        return new(HaloStep: haloStep, CoreStep: coreStep, MaxPixelJump: maxJump, MaxPixelRms: maxPxRms);
    }

    private static double BoxStepRms(List<Capture> frames, int x, int y)
    {
        double sum = 0;
        for (int i = 1; i < frames.Count; i++)
        {
            double step = 255.0 * (BoxLuma(frames[i], x, y) - BoxLuma(frames[i - 1], x, y));
            sum += step * step;
        }

        return Math.Sqrt(sum / (frames.Count - 1));
    }

    private static (double MaxJump, double Rms) PixelMotion(List<Capture> frames, int x, int y)
    {
        double mean = 0;
        for (int i = 0; i < frames.Count; i++)
            mean += 255.0 * frames[i].Luma(x, y);
        mean /= frames.Count;

        double maxJump = 0,
            variance = 0;
        double previous = 255.0 * frames[0].Luma(x, y);
        for (int i = 0; i < frames.Count; i++)
        {
            double value = 255.0 * frames[i].Luma(x, y);
            double diff = value - mean;
            variance += diff * diff;
            if (i > 0)
                maxJump = Math.Max(maxJump, Math.Abs(value - previous));
            previous = value;
        }

        return (MaxJump: maxJump, Rms: Math.Sqrt(variance / frames.Count));
    }

    private static double BoxLuma(Capture frame, int x, int y)
    {
        double sum = 0;
        for (int dy = -2; dy <= 2; dy++)
        for (int dx = -2; dx <= 2; dx++)
            sum += frame.Luma(x + dx, y + dy);
        return sum / 25;
    }

    private readonly record struct SillMetrics(
        double HaloStep,
        double CoreStep,
        double MaxPixelJump,
        double MaxPixelRms
    );
}
