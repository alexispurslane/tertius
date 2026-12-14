using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>The real frame's temporal upscale, active rectangle, reset and native zero case, under Vulkan validation.</summary>
[Collection(GpuCollection.Name)]
public sealed class UpscalingRenderTests
{
    [Fact]
    public void DelayedGpuFeedbackCountsTheScaleThatWasDrawn()
    {
        // 96 × 80 has 16 steps of 6 × 5, so the request of 0.9 draws 14 of them: 84 × 70, a scale of 0.875.
        VulkanRenderer renderer = WindowRenderer(width: 96, height: 80, target: new(16, 0.5f, 0.9f));
        try
        {
            // The run's first draw is no measurement (t0-ygp1), so the measured draw is the second.
            RenderSnapshot scene = BoxScene(renderer);
            renderer.Render(scene, 1);
            renderer.Render(scene, 1);
            renderer.LastScene.Camera.Width.Should().Be(84);
            renderer.LastScene.Camera.Height.Should().Be(70);

            renderer.ScaleController!.Measure(
                new(
                    1,
                    new PassTiming[]
                    {
                        new("G-buffer", 20) { Stage = FrameGraph.Stage.GBuffer },
                        new("tone map", 0) { Stage = FrameGraph.Stage.ToneMap },
                    },
                    20
                )
            );

            // 20 ms at 0.875 is 20 / 0.875² ms per unit area, so the budget of 14.4 ms wants 0.875 * sqrt(14.4 / 20),
            // and a shrink moves a quarter of the way there. Frame 1 is the second draw after the reset of frame 0, so it
            // was a catch-up draw.
            float wanted = 0.875f * MathF.Sqrt(14.4f / 20);
            renderer
                .ScaleController.RequestedScaleFor(DrawCost.CatchUp)
                .Should()
                .BeApproximately(0.9f + 0.25f * (wanted - 0.9f), 1e-6f);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [InlineData(1919, 1079)]
    [InlineData(7, 5)]
    [InlineData(0, 0)]
    public void AWindowWhoseSurfaceStartsAtASizeItCannotDrawStartsAndDrawsOnceItHasOne(int width, int height)
    {
        // The surface of a window that a window manager sizes, or a minimized one at 0 × 0: a swapchain without images.
        VulkanRenderer renderer = WindowRenderer(
            createOutput: (device, allocator, _) =>
                width == 0
                    ? new TestOutput(device: device, allocator: allocator, extent: new(160, 96), bgra: false)
                    {
                        Minimized = true,
                    }
                    : new TestOutput(
                        device: device,
                        allocator: allocator,
                        extent: new((uint)width, (uint)height),
                        bgra: false
                    )
                    {
                        FramesToSkip = 1,
                    }
        );
        try
        {
            RenderSnapshot scene = BoxScene(renderer);
            renderer.Render(scene, 1);
            renderer.LastFrameStats.Rendered.Should().BeFalse();

            renderer.Resize(160, 96);
            scene.Time += 1.0 / 60;
            Capture image = Gpu.RenderAndCapture(renderer: renderer, snapshot: scene, name: "window after its fit");

            (image.Width, image.Height).Should().Be((160, 96));
            (renderer.LastScene.Camera.Width, renderer.LastScene.Camera.Height).Should().Be((160, 96));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void AHeadlessOutputWithNoActiveSizeInsideTheScaleLimitsIsRefused()
    {
        // 1919 × 1079 has no common factor, so its only exact-ratio size is native, above the fixed 2/3.
        Action create = () =>
            VulkanRenderer
                .CreateHeadless(
                    new()
                    {
                        Width = 1919,
                        Height = 1079,
                        Validation = true,
                        WarmUpFrames = 0,
                    }
                )
                .Dispose();

        create.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*1919 × 1079*");
    }

    [Fact]
    public void AHeadlessResizeToAnOutputWithNoActiveSizeInsideTheScaleLimitsIsRefused()
    {
        using VulkanRenderer renderer = Gpu.CreateHeadless(
            new()
            {
                Width = 64,
                Height = 64,
                Validation = true,
                WarmUpFrames = 0,
            }
        );

        Action resize = () => renderer.Resize(7, 5);

        resize.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*7 × 5*");
    }

    [Theory]
    [InlineData(64, 64, 42, 42)]
    [InlineData(6, 4, 3, 2)]
    [InlineData(2, 2, 1, 1)]
    public void ASmallHeadlessOutputDrawsTheLargestExactRatioSizeAtOrBelowTheDefaultScale(
        int width,
        int height,
        int renderWidth,
        int renderHeight
    )
    {
        VulkanRenderer renderer = Gpu.CreateHeadless(
            new()
            {
                Width = width,
                Height = height,
                Validation = true,
                WarmUpFrames = 0,
            }
        );
        try
        {
            Capture image = Gpu.RenderAndCapture(
                renderer: renderer,
                snapshot: BoxScene(renderer),
                name: "small default FSR output"
            );
            image.Width.Should().Be(width);
            image.Height.Should().Be(height);
            renderer.LastScene.Camera.Width.Should().Be(renderWidth);
            renderer.LastScene.Camera.Height.Should().Be(renderHeight);
            float.IsFinite(renderer.LastScene.Constants.RenderParams.X).Should().BeTrue();
            float.IsFinite(renderer.LastScene.Constants.RenderParams.Y).Should().BeTrue();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [InlineData(40, 32)]
    [InlineData(7, 5)]
    [InlineData(1, 1)]
    [InlineData(160, 48)]
    [InlineData(80, 96)]
    public void AWindowCanShrinkBelowFsrsAllocationMinimumAndRestore(int width, int height)
    {
        VulkanRenderer renderer = WindowRenderer(target: new(1000f / 60, 1, 1));
        try
        {
            RenderSnapshot scene = BoxScene(renderer);
            Gpu.RenderAndCapture(renderer: renderer, snapshot: scene, name: "initial FSR window");
            // The first frame's static scratch lives until its slot records again, the next frame under one frame in
            // flight (RayScenePass), so the count starts after it.
            renderer.Render(scene, 1);
            int allocations = renderer.Allocator.LiveAllocations;
            renderer.Resize(width, height);
            scene.Time += 1.0 / 60;
            Capture small = Gpu.RenderAndCapture(renderer: renderer, snapshot: scene, name: "small FSR window");
            small.Width.Should().Be(width);
            small.Height.Should().Be(height);
            renderer.LastScene.Camera.Width.Should().Be(width, "a native-only window draws every output pixel");
            renderer.LastScene.Camera.Height.Should().Be(height);
            renderer.ReadSurfaceTest().Should().OnlyContain(bits => bits == 0);
            renderer.Resize(160, 96);
            scene.Time += 1.0 / 60;
            Capture restored = Gpu.RenderAndCapture(renderer: renderer, snapshot: scene, name: "restored FSR window");
            restored.Width.Should().Be(160);
            restored.Height.Should().Be(96);
            renderer.ReadSurfaceTest().Should().OnlyContain(bits => bits == 0);
            renderer.Allocator.LiveAllocations.Should().Be(allocations);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void FullyOpaqueCutoutPixelsUseTheSameMainViewMipBiasAsSolidPixels()
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: 160,
            height: 96,
            upscaling: new Fsr3Upscaling(new FixedRenderScale(2f / 3), 0),
            warmUpFrames: 0
        );
        try
        {
            RenderSnapshot scene = BoxScene(renderer);
            byte[] pixels = new byte[256 * 256 * 4];
            for (int row = 0; row < 256; row++)
            for (int column = 0; column < 256; column++)
            {
                int offset = 4 * (row * 256 + column);
                byte color = ((row / 4 + column / 4) & 1) == 0 ? (byte)0 : (byte)255;
                pixels[offset] = pixels[offset + 1] = pixels[offset + 2] = color;
                pixels[offset + 3] = 255;
            }
            MaterialDesc material = MaterialDesc.Color(Vector4.One, roughness: 1) with
            {
                BaseColorMap = renderer.CreateTexture(new(Width: 256, Height: 256, Texels: pixels)),
            };
            RenderInstance box = scene.Instances[0];
            box.Material = renderer.CreateMaterial(material);
            scene.Instances[0] = box;
            renderer.Render(scene, 1);
            float[] solid = renderer.ReadHdr();

            box.Material = renderer.CreateMaterial(material with { Alpha = new CutoutAlpha(0.5f) });
            scene.Instances[0] = box;
            renderer.Render(scene, 1);

            renderer.ReadHdr().Should().Equal(solid);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void NativeRenderingKeepsOddOutputDimensionsAndNoJitter()
    {
        VulkanRenderer renderer = Gpu.Headless(width: 159, height: 91, warmUpFrames: 0);
        try
        {
            renderer.Render(BoxScene(renderer), 1);
            renderer.LastScene.Camera.Width.Should().Be(159);
            renderer.LastScene.Camera.Height.Should().Be(91);
            renderer
                .LastScene.Constants.RenderParams.Should()
                .Be(
                    new Vector4(x: 0, y: 0, z: 0, w: 1),
                    "no mip bias and no jitter, and a draw without jitter has a spread of 1"
                );
            renderer.LastScene.Constants.PreviousJitter.Should().Be(Vector4.Zero);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void NativeRenderingRejectsReadsOfFsrOnlyImagesAndConstants()
    {
        VulkanRenderer renderer = Gpu.Headless(width: 64, height: 64, warmUpFrames: 0);
        try
        {
            renderer.Render(BoxScene(renderer), 1);
            Action exposure = () => renderer.ReadFsrExposureRatio();
            Action reactive = () => renderer.ReadReactiveMask();

            exposure.Should().Throw<InvalidOperationException>();
            reactive.Should().Throw<InvalidOperationException>();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void FsrReadsThisFramesExposureRatioBeforeAdaptationWritesTheNextFramesExposure()
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: 160,
            height: 96,
            exposure: AutoExposure.Default with
            {
                IntoDarkSeconds = 0,
                IntoLightSeconds = 0,
            },
            upscaling: new Fsr3Upscaling(new FixedRenderScale(2f / 3), 0),
            warmUpFrames: 0
        );
        try
        {
            RenderSnapshot scene = BoxScene(renderer);
            renderer.Render(scene, 1);
            (float stops, float previousStops) = renderer.ReadExposureStops();
            Gpu.Star(snapshot: scene, irradiance: Gpu.StarIrradiance(scene) * 0.25f);
            scene.Time += 1.0 / 60;

            renderer.Render(scene, 1);

            renderer.ReadFsrExposureRatio().Should().BeApproximately(MathF.Pow(2, stops - previousStops), 0.0001f);
            renderer
                .ReadExposureStops()
                .Stops.Should()
                .NotBeApproximately(
                    stops,
                    0.01f,
                    "adaptation must also run, but only after the upscale reads the old stops"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void StaticGlassOverAStaticBackgroundLeavesTheReactiveMaskZero()
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: 160,
            height: 96,
            upscaling: new Fsr3Upscaling(new FixedRenderScale(2f / 3), 0),
            warmUpFrames: 0
        );
        try
        {
            RenderSnapshot scene = BoxScene(renderer);
            RenderInstance box = scene.Instances[0];
            box.Material = renderer.CreateMaterial(
                new(BaseColor: Vector4.One, Roughness: 0.2f, Emissive: new Vector3(4), Alpha: new GlassAlpha())
            );
            scene.Instances[0] = box;
            // Frame 0 has no prior motion history; frame 1 has matching zero motion on glass and sky.
            renderer.Render(scene, 1);
            scene.Time += 1.0 / 60;

            renderer.Render(scene, 1);

            renderer
                .ReadReactiveMask()
                .Should()
                .OnlyContain(value => value == 0, "still glass matches the still sky's motion (#401)");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [InlineData(2f / 3f)]
    [InlineData(1f)]
    public void ABrightBlendedPanelBehindThinDarkOpaqueBarsAtRestDoesNotShimmerInFsrsJitterCycle(float renderScale)
    {
        (float opaqueP99, float opaqueMax, _) = MeasureBarStability(renderScale: renderScale, blended: false);
        (float blendedP99, float blendedMax, byte maxReactive) = MeasureBarStability(
            renderScale: renderScale,
            blended: true
        );

        maxReactive.Should().Be(0, "static blended panes over a static background are not reactive (#401)");
        blendedP99
            .Should()
            .BeLessThanOrEqualTo(
                opaqueP99 + 1.5f,
                $"a static blended panel behind thin dark bars must converge like an opaque panel at render scale {renderScale} (opaque p99={opaqueP99:F2}, blended p99={blendedP99:F2})"
            );
        blendedMax
            .Should()
            .BeLessThanOrEqualTo(
                opaqueMax + 3f,
                $"no border pixel may swing above the opaque FSR baseline at render scale {renderScale} (opaque max={opaqueMax:F2}, blended max={blendedMax:F2})"
            );
    }

    private static (float P99, float Max, byte MaxReactive) MeasureBarStability(float renderScale, bool blended)
    {
        const int width = 192,
            height = 108;
        VulkanRenderer renderer = Gpu.CreateHeadless(
            new()
            {
                Width = width,
                Height = height,
                Validation = true,
                Impostors = false,
                ScreenTrace = new NoScreenTrace(),
                EnvironmentMap = new NoEnvironmentMap(),
                LocalShadows = new NoLocalShadows(),
                Subsurface = new NoSubsurface(),
                CascadedLights = 0,
                Exposure = new FixedExposure(0),
                Bloom = new NoBloom(),
                Upscaling = new Fsr3Upscaling(new FixedRenderScale(renderScale), 0),
                WarmUpFrames = 0,
                OutputDither = false,
            }
        );
        try
        {
            RenderSnapshot scene = BrightPanelBehindDarkBarsScene(renderer, blended);
            // Settle past FSR's initial convergence before sampling two full jitter cycles.
            for (int frame = 0; frame < 40; frame++)
            {
                scene.Time = frame / 60.0;
                renderer.Render(scene, 1);
            }
            int phases = Fsr3Upscaler.JitterPhaseCount(
                renderWidth: (uint)renderer.LastScene.Camera.Width,
                outputWidth: width
            );
            byte[][] lumaFrames = CaptureSettledLuminance(
                renderer: renderer,
                scene: scene,
                startFrame: 40,
                count: 2 * phases
            );
            (float p99, float max) = DeviationPercentiles(lumaFrames);
            return (P99: p99, Max: max, MaxReactive: renderer.ReadReactiveMask().Max());
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void MovingGlassOverAStaticBackgroundMarksTheReactiveMaskAndAvoidsGhosting()
    {
        VulkanRenderer renderer = ReactiveMotionRenderer();
        try
        {
            RenderSnapshot scene = DarkWallWithPanelScene(
                renderer: renderer,
                material: new(
                    BaseColor: new(x: 1, y: 1, z: 1, w: 0.5f),
                    Roughness: 0.2f,
                    Emissive: new Vector3(6),
                    Alpha: new GlassAlpha()
                ),
                panelX: -0.6f
            );
            for (int frame = 0; frame < 8; frame++)
            {
                scene.Time = frame / 60.0;
                renderer.Render(scene, 1);
            }
            // Slide the glass panel right across the static dark wall.
            Capture? shown = null;
            for (int step = 0; step < 3; step++)
            {
                RenderInstance panel = scene.Instances[1];
                panel.PreviousPosition = panel.Position;
                panel.Position += new Vector3(0.6f, 0, 0);
                panel.PositionInHome = panel.Position;
                scene.Instances[1] = panel;
                scene.Time += 1.0 / 60;
                shown = Gpu.RenderAndCapture(renderer: renderer, snapshot: scene, name: "moving glass over dark wall");
            }
            byte[] mask = renderer.ReadReactiveMask();
            CameraView camera = renderer.LastScene.Camera;
            RenderInstance moved = scene.Instances[1];
            int panelColumn = ProjectedColumn(camera, moved.Position);
            int panelPixel = camera.Height / 2 * camera.Width + panelColumn;
            int cornerPixel = 0;

            mask[panelPixel].Should().BeGreaterThan(180, "moving glass mismatches the static wall's motion");
            mask[cornerPixel].Should().Be(0, "the static opaque wall outside the glass is not reactive");
            LuminanceAt(capture: shown!, x: shown!.Width / 2, y: shown.Height / 2)
                .Should()
                .BeLessThan(40f, "the vacated center of the dark wall must not hold a bright glass ghost");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void AMovingGlowPuffMarksTheReactiveMaskAndAvoidsGhosting()
    {
        VulkanRenderer renderer = ReactiveMotionRenderer();
        try
        {
            RenderSnapshot scene = DarkWallScene(renderer);
            scene.PuffLooks.Add(
                new(Life: 2, StartRadius: 0.5f, EndRadius: 0.5f, TemperatureRatio: 1, Shading: PuffShading.Glow(new(8)))
            );
            scene.Puffs.Add(
                new()
                {
                    Position = new(-0.8f, 0, -4),
                    PreviousPosition = new(-0.8f, 0, -4),
                    Age = 0.5f,
                    Look = 0,
                }
            );
            for (int frame = 0; frame < 8; frame++)
            {
                scene.Time = frame / 60.0;
                renderer.Render(scene, 1);
            }
            Capture? shown = null;
            for (int step = 0; step < 3; step++)
            {
                RenderPuff puff = scene.Puffs[0];
                puff.PreviousPosition = puff.Position;
                puff.Position += new Vector3(0.8f, 0, 0);
                scene.Puffs[0] = puff;
                scene.Time += 1.0 / 60;
                shown = Gpu.RenderAndCapture(renderer: renderer, snapshot: scene, name: "moving puff over dark wall");
            }
            byte[] mask = renderer.ReadReactiveMask();
            CameraView camera = renderer.LastScene.Camera;
            int puffColumn = ProjectedColumn(camera, scene.Puffs[0].Position);
            int puffPixel = camera.Height / 2 * camera.Width + puffColumn;

            mask[puffPixel].Should().BeGreaterThan(180, "a bright puff marks reactive from its exposed radiance");
            mask[0].Should().Be(0, "pixels outside the puff circle stay non-reactive");
            LuminanceAt(capture: shown!, x: shown!.Width / 2, y: shown.Height / 2)
                .Should()
                .BeLessThan(40f, "the vacated trail behind the puff must not ghost");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void AFringedMaterialMarksReactiveWhenMovingAndNotWhenStill()
    {
        VulkanRenderer renderer = ReactiveMotionRenderer();
        try
        {
            RenderSnapshot scene = DarkWallWithPanelScene(
                renderer: renderer,
                material: new(
                    BaseColor: new(x: 1, y: 1, z: 1, w: 0.4f),
                    Roughness: 0.4f,
                    Emissive: new Vector3(4),
                    Alpha: new FringedAlpha(0.5f)
                ),
                panelX: 0f
            );
            renderer.Render(scene, 1);
            scene.Time += 1.0 / 60;
            renderer.Render(scene, 1);
            renderer
                .ReadReactiveMask()
                .Should()
                .OnlyContain(value => value == 0, "a still fringe matches the still wall's motion");

            RenderInstance panel = scene.Instances[1];
            panel.PreviousPosition = panel.Position;
            panel.Position += new Vector3(0.4f, 0, 0);
            panel.PositionInHome = panel.Position;
            scene.Instances[1] = panel;
            scene.Time += 1.0 / 60;
            renderer.Render(scene, 1);

            byte[] mask = renderer.ReadReactiveMask();
            CameraView camera = renderer.LastScene.Camera;
            int center = camera.Height / 2 * camera.Width + camera.Width / 2;
            mask[center].Should().BeGreaterThan(180, "a moving fringe mismatches the static wall's motion");
            mask[0].Should().Be(0);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void HazeOverStaticGeometryLeavesTheReactiveMaskZero()
    {
        VulkanRenderer renderer = ReactiveMotionRenderer();
        try
        {
            RenderSnapshot scene = DarkWallScene(renderer, Vector3.Normalize(new(0, 1, 0.5f)));
            var medium = new PlanetMedium(
                Radius: 3_389_500,
                SurfaceDensity: 0.02f,
                ScaleHeight: 11_100,
                Drag: 2,
                SkyRadiance: new(0.6f, 0.4f, 0.25f),
                Haze: new(new(2f, 1.5f, 1f), Distance: 5)
            );
            var center = new Vector3(0, -(float)medium.Radius, 0);
            scene.Atmosphere = new(Center: center, PreviousCenter: center, Medium: medium, Sun: 0);

            renderer.Render(scene, 1);
            Capture capture = Gpu.RenderAndCapture(renderer: renderer, snapshot: scene, name: "haze reactive");
            LuminanceAt(capture, capture.Width / 2, capture.Height / 2)
                .Should()
                .BeGreaterThan(80, "the atmosphere haze must visibly illuminate the dark wall in this test");

            renderer
                .ReadReactiveMask()
                .Should()
                .OnlyContain(
                    value => value == 0,
                    "haze writes 0 alpha so BlendOp.Max never marks opaque geometry reactive"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void StaticFrontGlassOverAMovingBackGlassPreservesTheBackLayersReactiveMark()
    {
        VulkanRenderer renderer = ReactiveMotionRenderer();
        try
        {
            var glass = new MaterialDesc(
                BaseColor: new(x: 0.9f, y: 0.95f, z: 1, w: 0.6f),
                Roughness: 0.1f,
                Emissive: new Vector3(3),
                Alpha: new GlassAlpha()
            );
            RenderSnapshot scene = DarkWallWithPanelScene(renderer: renderer, material: glass, panelX: -0.3f);
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                    material: renderer.CreateMaterial(glass),
                    position: new(0, 0, -2.5f),
                    scale: new(6, 4, 0.05f),
                    radius: 4f,
                    entity: 3,
                    chainDepth: TestChains.CamerasFrame
                )
            );

            renderer.Render(scene, 1);

            RenderInstance movingBack = scene.Instances[1];
            movingBack.PreviousPosition = movingBack.Position;
            movingBack.Position = new(0, 0, -4);
            movingBack.PositionInHome = movingBack.Position;
            scene.Instances[1] = movingBack;
            scene.Time = 1.0 / 60.0;
            renderer.Render(scene, 1);

            byte[] mask = renderer.ReadReactiveMask();
            CameraView camera = renderer.LastScene.Camera;
            int center = camera.Height / 2 * camera.Width + camera.Width / 2;
            mask[center]
                .Should()
                .BeGreaterThan(
                    180,
                    "BlendOp.Max preserves the moving back glass's reactive mark when static front glass draws over it"
                );
            mask[0]
                .Should()
                .Be(0, "where only the static front glass covers the static wall, the reactive mask stays zero");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static VulkanRenderer ReactiveMotionRenderer() =>
        Gpu.CreateHeadless(
            new()
            {
                Width = 192,
                Height = 108,
                Validation = true,
                Impostors = false,
                ScreenTrace = new NoScreenTrace(),
                EnvironmentMap = new NoEnvironmentMap(),
                LocalShadows = new NoLocalShadows(),
                Subsurface = new NoSubsurface(),
                CascadedLights = 0,
                Exposure = new FixedExposure(0),
                Bloom = new NoBloom(),
                Upscaling = new Fsr3Upscaling(new FixedRenderScale(2f / 3f), 0),
                WarmUpFrames = 0,
                OutputDither = false,
            }
        );

    private static RenderSnapshot BrightPanelBehindDarkBarsScene(VulkanRenderer renderer, bool blended)
    {
        RenderSnapshot scene = Gpu.Snapshot(Vector3.UnitZ);
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        // Opaque backing behind the pane and softly lit dark bars flush in front of it, matching the deck's
        // curved windows (~65 display levels on the dark frame, ~225 on the glowing pane).
        MaterialId backing = renderer.CreateMaterial(
            new(BaseColor: new(x: 0.05f, y: 0.05f, z: 0.05f, w: 1), Roughness: 0.9f, Emissive: new Vector3(0.06f))
        );
        MaterialId pane = renderer.CreateMaterial(
            new(
                BaseColor: new(x: 1, y: 1, z: 1, w: 0.9f),
                Roughness: 0.2f,
                Emissive: new Vector3(4),
                Alpha: blended ? new GlassAlpha() : new OpaqueAlpha()
            )
        );
        MaterialId bar = renderer.CreateMaterial(
            new(BaseColor: new(x: 0.05f, y: 0.05f, z: 0.05f, w: 1), Roughness: 0.8f, Emissive: new Vector3(0.06f))
        );
        scene.Instances.Add(
            Gpu.Instance(
                mesh: box,
                material: backing,
                position: new(0, 0, -6.04f),
                scale: new(12, 8, 0.04f),
                radius: 8f,
                entity: 1,
                chainDepth: TestChains.CamerasFrame
            )
        );
        scene.Instances.Add(
            Gpu.Instance(
                mesh: box,
                material: pane,
                position: new(0, 0, -6.0f),
                scale: new(6, 3.5f, 0.02f),
                radius: 4f,
                entity: 2,
                chainDepth: TestChains.CamerasFrame
            )
        );
        for (int i = -3; i <= 3; i++)
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: bar,
                    position: new(i * 0.6f, 0, -5.97f),
                    scale: new(0.14f, 3.5f, 0.02f),
                    radius: 2f,
                    entity: (uint)(10 + i + 3),
                    chainDepth: TestChains.CamerasFrame
                )
            );
        return scene;
    }

    private static RenderSnapshot DarkWallScene(VulkanRenderer renderer, Vector3? starDirection = null)
    {
        RenderSnapshot scene = Gpu.Snapshot(starDirection ?? Vector3.UnitZ);
        scene.Instances.Add(
            Gpu.Instance(
                mesh: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                material: renderer.CreateMaterial(
                    MaterialDesc.Color(new(x: 0.02f, y: 0.02f, z: 0.02f, w: 1), roughness: 0.9f)
                ),
                position: new(0, 0, -6),
                scale: new(10, 6, 0.1f),
                radius: 6f,
                entity: 1,
                chainDepth: TestChains.CamerasFrame
            )
        );
        return scene;
    }

    private static RenderSnapshot DarkWallWithPanelScene(VulkanRenderer renderer, MaterialDesc material, float panelX)
    {
        RenderSnapshot scene = DarkWallScene(renderer);
        scene.Instances.Add(
            Gpu.Instance(
                mesh: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                material: renderer.CreateMaterial(material),
                position: new(panelX, 0, -4),
                scale: new(0.9f, 1.4f, 0.1f),
                radius: 1f,
                entity: 2,
                chainDepth: TestChains.CamerasFrame
            )
        );
        return scene;
    }

    private static byte[][] CaptureSettledLuminance(
        VulkanRenderer renderer,
        RenderSnapshot scene,
        int startFrame,
        int count
    )
    {
        byte[][] frames = new byte[count][];
        for (int i = 0; i < count; i++)
        {
            scene.Time = (startFrame + i) / 60.0;
            Capture capture = Gpu.RenderAndCapture(
                renderer: renderer,
                snapshot: scene,
                name: $"window bar stability {i}"
            );
            byte[] luma = new byte[capture.Width * capture.Height];
            for (int pixel = 0; pixel < luma.Length; pixel++)
            {
                int offset = 4 * pixel;
                luma[pixel] = (byte)
                    Math.Round(
                        0.2126 * capture.Rgba[offset]
                            + 0.7152 * capture.Rgba[offset + 1]
                            + 0.0722 * capture.Rgba[offset + 2]
                    );
            }
            frames[i] = luma;
        }
        return frames;
    }

    private static (float P99, float Max) DeviationPercentiles(byte[][] frames)
    {
        int pixels = frames[0].Length;
        float[] mads = new float[pixels];
        float worst = 0;
        for (int pixel = 0; pixel < pixels; pixel++)
        {
            float mean = 0;
            for (int f = 0; f < frames.Length; f++)
                mean += frames[f][pixel];
            mean /= frames.Length;
            float mad = 0;
            for (int f = 0; f < frames.Length; f++)
                mad += MathF.Abs(frames[f][pixel] - mean);
            mad /= frames.Length;
            mads[pixel] = mad;
            worst = MathF.Max(worst, mad);
        }
        Array.Sort(mads);
        return (P99: mads[(int)(pixels * 0.99f)], Max: worst);
    }

    private static int ProjectedColumn(CameraView camera, Vector3 world) =>
        Math.Clamp(
            (int)MathF.Round((0.5f + 0.5f * world.X / (-world.Z * camera.TanHalfX)) * camera.Width),
            0,
            camera.Width - 1
        );

    private static float LuminanceAt(Capture capture, int x, int y)
    {
        int offset = 4 * (y * capture.Width + x);
        return 0.2126f * capture.Rgba[offset] + 0.7152f * capture.Rgba[offset + 1] + 0.0722f * capture.Rgba[offset + 2];
    }

    /// <summary>
    /// The window's render size in the catch-up draws after a reset and in the draw after them (ter-bcwr): a class of
    /// its own, so that a mutant run can take it alone.
    /// </summary>
    [Collection(GpuCollection.Name)]
    public sealed class CatchUpDraws
    {
        [Fact]
        public void AWindowDrawsTheCatchUpDrawsAtTheCatchUpScaleAndTheDrawAfterThemAtTheOrdinaryScale()
        {
            VulkanRenderer renderer = WindowRenderer();
            try
            {
                RenderSnapshot scene = BoxScene(renderer);
                renderer.Render(scene, 1);
                var widths = new List<int>();

                // Each draw after the start reports a G-buffer far over the budget for the draw before it, a catch-up
                // draw.
                for (int draw = 1; draw <= FrameHistory.CatchUpDraws; draw++)
                {
                    DriveScale(
                        renderer: renderer,
                        scene: scene,
                        frames: 1,
                        renderMilliseconds: 100,
                        fixedMilliseconds: 1
                    );
                    widths.Add(renderer.LastScene.Camera.Width);
                }

                widths[0].Should().Be(160, "the run's first draw is no measurement, so draw 1 has no fitted model");
                widths[1..^1]
                    .Should()
                    .OnlyContain(
                        width => width < 160,
                        "draws 2 to 7 are catch-up draws, drawn at the catch-up scale that draw 1's timings lowered"
                    );
                widths[^1].Should().Be(160, "draw 8 is an ordinary draw, and no ordinary draw was measured");
            }
            finally
            {
                Gpu.DisposeAndAssertClean(renderer);
            }
        }
    }

    [Fact]
    public void WindowResolutionChangesKeepTheImagesAndHistoryWhileClearingInactiveDepth()
    {
        VulkanRenderer renderer = WindowRenderer();
        try
        {
            RenderSnapshot scene = BoxScene(renderer);
            renderer.Render(scene, 1);
            // The first frame's static scratch lives until its slot records again, the next frame under one frame in
            // flight (RayScenePass), so the count starts after it.
            renderer.Render(scene, 1);
            int allocations = renderer.Allocator.LiveAllocations;
            // The first draws after the start are catch-up draws, whose timings move only the catch-up request, so 12
            // timings of ordinary draws follow them.
            DriveScale(
                renderer: renderer,
                scene: scene,
                frames: FrameHistory.CatchUpDraws + 12,
                renderMilliseconds: 100,
                fixedMilliseconds: 1
            );
            CameraView camera = renderer.LastScene.Camera;
            camera.Width.Should().Be(80);
            camera.Height.Should().Be(48);
            InactivePixelsHoldNoSlab(renderer, camera);
            renderer
                .ReadSurfaceTest()
                .Should()
                .Contain(bits => bits != 0, "a scale change continues the previous surface history");
            DriveScale(renderer: renderer, scene: scene, frames: 64, renderMilliseconds: 0.01, fixedMilliseconds: 0.01);
            renderer.LastScene.Camera.Width.Should().BeGreaterThan(144);
            renderer.Allocator.LiveAllocations.Should().Be(allocations, "scale changes do not allocate new images");
            renderer.ScaleController!.AssertInvariants();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReflectedMotionFindsThePanelWhileTheActiveSizeChanges(bool grows)
    {
        VulkanRenderer renderer = WindowRenderer(width: 640, height: 360);
        try
        {
            RenderSnapshot scene = GlowingPanelOverAMirror(renderer);
            renderer.Render(scene, 1);
            DriveScale(
                renderer: renderer,
                scene: scene,
                frames: 40,
                renderMilliseconds: grows ? 100 : 0.01,
                fixedMilliseconds: 0.01
            );
            int beforeWidth = renderer.LastScene.Camera.Width;
            scene.Camera.PreviousPosition = scene.Camera.Position;
            scene.Camera.Position += new Vector3(0.3f, 0, 0);
            RenderInstance panel = scene.Instances[1];
            panel.PreviousPosition = panel.Position;
            panel.Position += new Vector3(4, 0, 0);
            panel.PositionInHome = panel.Position;
            scene.Instances[1] = panel;

            // 20 draws: the model needs about 9 to forget the slow frames, and a step of 640 × 360 is 16 × 9 px.
            DriveScale(
                renderer: renderer,
                scene: scene,
                frames: 20,
                renderMilliseconds: grows ? 0.01 : 100,
                fixedMilliseconds: 0.01
            );

            CameraView camera = renderer.LastScene.Camera;
            if (grows)
                camera.Width.Should().BeGreaterThan(beforeWidth);
            else
                camera.Width.Should().BeLessThan(beforeWidth);
            renderer.LastDraw.Reset.Should().BeFalse();
            float[] history = renderer.ReadImage(renderer.ScreenTraceImages.Specular.Slow(0));
            (int X, int Y) shown = ReflectionTesting.MirrorPixel(
                panel.Position - scene.Camera.Position,
                camera.Width,
                camera.Height
            );
            (int X, int Y) old = ReflectionTesting.MirrorPixel(
                new Vector3(0, -0.5f, -12) - scene.Camera.Position,
                camera.Width,
                camera.Height
            );
            ReflectionTesting.At(history, shown).X.Should().BeGreaterThan(3.2f);
            ReflectionTesting.At(history, old).X.Should().BeLessThan(0.4f);
            history[4 * (shown.Y * 640 + shown.X) + 3]
                .Should()
                .BeGreaterThan(1, "the reflected location continues history across an active-size change");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>A glowing panel 12 m ahead, over a mirror floor, in the dark: instance 1 is the panel.</summary>
    private static RenderSnapshot GlowingPanelOverAMirror(VulkanRenderer renderer)
    {
        RenderSnapshot scene = ReflectionTesting.Dark();
        scene.Instances.Add(ReflectionTesting.Floor(renderer, ReflectionTesting.Mirror()));
        scene.Instances.Add(
            Gpu.Instance(
                mesh: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                material: ReflectionTesting.Glow(renderer, new(4f)),
                position: new(0, -0.5f, -12),
                scale: new(3, 2, 0.2f),
                radius: 1.8f,
                chainDepth: TestChains.CamerasFrame
            )
        );
        return scene;
    }

    private static VulkanRenderer WindowRenderer(
        int width = 160,
        int height = 96,
        FrameTimeTarget? target = null,
        Func<VulkanDevice, DeviceAllocator, Silk.NET.Vulkan.Extent2D, IOutputTarget>? createOutput = null
    ) =>
        Gpu.CreateOffscreen(
            options: new()
            {
                Width = width,
                Height = height,
                FramesInFlight = 1,
                Validation = true,
                Impostors = false,
                ScreenTrace = ScreenTrace.Default,
                EnvironmentMap = new NoEnvironmentMap(),
                LocalShadows = new NoLocalShadows(),
                Subsurface = new NoSubsurface(),
                CascadedLights = 0,
                Exposure = new FixedExposure(0),
                Bloom = new NoBloom(),
                Upscaling = new Fsr3Upscaling(target ?? FrameTimeTarget.Default, 0),
                WarmUpFrames = 0,
            },
            createOutput: createOutput
                ?? (
                    (device, allocator, extent) =>
                        new HeadlessTarget(device: device, allocator: allocator, extent: extent, bgra: false)
                ),
            headless: false
        );

    /// <summary>Asserts that no pixel beyond the draw of <paramref name="camera"/> holds a slab in the pixel slabs of a
    /// 160 × 96 window.</summary>
    private static void InactivePixelsHoldNoSlab(VulkanRenderer renderer, CameraView camera)
    {
        Slab[] slabs = renderer.ReadPixelSlabs();
        for (int row = 0; row < 96; row++)
        for (int column = 0; column < 160; column++)
            if (column >= camera.Width || row >= camera.Height)
                slabs[row * 160 + column]
                    .Should()
                    .Be(new Slab(Near: 0, Back: 0), "inactive pixels must not hold a slab");
    }

    private static void DriveScale(
        VulkanRenderer renderer,
        RenderSnapshot scene,
        int frames,
        double renderMilliseconds,
        double fixedMilliseconds
    )
    {
        for (int frame = 0; frame < frames; frame++)
        {
            long number = renderer.DrawnFrames - 1;
            renderer.ScaleController!.Measure(
                new(
                    number,
                    new PassTiming[]
                    {
                        new("G-buffer", renderMilliseconds) { Stage = FrameGraph.Stage.GBuffer },
                        new("exposure", 0) { Stage = FrameGraph.Stage.Exposure },
                        new("FSR 3.1", fixedMilliseconds) { Stage = FrameGraph.Stage.Upscale },
                        new("bloom", fixedMilliseconds) { Stage = FrameGraph.Stage.Bloom },
                        new("tone map", 100) { Stage = FrameGraph.Stage.ToneMap },
                    },
                    100 + renderMilliseconds + 2 * fixedMilliseconds
                )
            );
            scene.Time += 1.0 / 60;
            renderer.Render(scene, 1);
        }
    }

    [Fact]
    public void RepeatingAStillRestartsTheJitterWithoutStartingAController()
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: 160,
            height: 96,
            upscaling: new Fsr3Upscaling(new FixedRenderScale(2f / 3), 0)
        );
        try
        {
            RenderSnapshot scene = BoxScene(renderer);
            Capture first = Gpu.RenderAndCapture(renderer: renderer, snapshot: scene, name: "FSR first still");
            renderer.DrawnFrames.Should().Be(RendererOptions.DefaultWarmUpFrames + 1);
            Gpu.RenderAndCapture(renderer: renderer, snapshot: scene, name: "FSR repeated still");
            renderer.DrawnFrames.Should().Be(2 * (RendererOptions.DefaultWarmUpFrames + 1));
            renderer.LastDraw.Should().Be((RendererOptions.DefaultWarmUpFrames, false));
            renderer.ScaleController.Should().BeNull();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void IndependentHeadlessRunsWithTheSameDrawHistoryProduceTheSameOutput()
    {
        Capture? first = null;
        for (int run = 0; run < 2; run++)
        {
            VulkanRenderer renderer = Gpu.Headless(
                width: 160,
                height: 96,
                upscaling: new Fsr3Upscaling(new FixedRenderScale(2f / 3), 0)
            );
            try
            {
                Capture shown = Gpu.RenderAndCapture(
                    renderer: renderer,
                    snapshot: BoxScene(renderer),
                    name: "FSR deterministic still"
                );
                if (first is { } reference)
                    shown.Rgba.Should().Equal(reference.Rgba);
                first = shown;
            }
            finally
            {
                Gpu.DisposeAndAssertClean(renderer);
            }
        }
    }

    [Fact]
    public void TheUpscaledHdrImageHoldsTheOutputSizeUnderFsr()
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: 160,
            height: 96,
            upscaling: new Fsr3Upscaling(new FixedRenderScale(2f / 3), 0),
            warmUpFrames: 0
        );
        try
        {
            renderer.Render(BoxScene(renderer), 1);

            float[] upscaled = renderer.ReadPostHdr();

            upscaled.Length.Should().Be(4 * 160 * 96, "FSR writes the output size, before bloom and tone mapping");
            upscaled.Should().Contain(value => value > 0);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void JitterDoesNotAppearInTheMotionOfAStillBox()
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: 160,
            height: 96,
            upscaling: new Fsr3Upscaling(new FixedRenderScale(2f / 3), 0),
            warmUpFrames: 0
        );
        try
        {
            RenderSnapshot scene = BoxScene(renderer);
            renderer.Render(scene, 1);
            scene.Time += 1.0 / 60;
            renderer.Render(scene, 1);
            int width = renderer.LastScene.Camera.Width;
            int height = renderer.LastScene.Camera.Height;
            float[] motion = renderer.ReadMotion();
            int center = 4 * (height / 2 * width + width / 2);
            motion[center].Should().Be(0);
            motion[center + 1].Should().Be(0);
            // The depth ratio divides the point's last w by its w now, and the Vulkan spec lets a division be off by 2.5
            // ULP. The motion target holds half floats, and the spec lets the store round toward zero, as RADV does
            // (issue #131). So a ratio a few float ULPs below 1 stores as 1 - 2^-11, the half float below 1.
            motion[center + 2].Should().BeApproximately(1, 1f / 2048);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void AMovingBoxKeepsTheAnalyticMotionSignAndUnitsUnderFsr()
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: 160,
            height: 96,
            upscaling: new Fsr3Upscaling(new FixedRenderScale(2f / 3), 0),
            warmUpFrames: 0
        );
        try
        {
            RenderSnapshot scene = BoxScene(renderer);
            renderer.Render(scene, 1);
            RenderInstance box = scene.Instances[0];
            box.PreviousPosition = box.Position;
            box.Position += new Vector3(0.2f, 0, 0);
            box.PositionInHome = box.Position;
            scene.Instances[0] = box;
            scene.Time += 1.0 / 60;
            renderer.Render(scene, 1);
            CameraView camera = renderer.LastScene.Camera;
            int center = camera.Height / 2 * camera.Width + camera.Width / 2;
            Vector4 constants = renderer.LastScene.Constants.RenderParams;
            Vector3 ray = camera.ViewRayThrough(
                new(camera.Width / 2 + 0.5f + constants.Y, camera.Height / 2 + 0.5f + constants.Z)
            );
            float depth = renderer.ReadDistance()[center] / ray.Length();
            float expected = -0.2f / (2 * depth * camera.TanHalfX);
            renderer.ReadMotion()[4 * center].Should().BeApproximately(expected, 0.001f);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void AnOutputResizeRecreatesTheRenderImagesAndResetsTheHistory()
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: 160,
            height: 96,
            upscaling: new Fsr3Upscaling(new FixedRenderScale(2f / 3), 0),
            warmUpFrames: 0
        );
        try
        {
            RenderSnapshot scene = BoxScene(renderer);
            renderer.Render(scene, 1);
            renderer.Resize(192, 112);
            scene.Time += 1.0 / 60;
            Capture image = Gpu.RenderAndCapture(renderer: renderer, snapshot: scene, name: "resized FSR output");
            image.Width.Should().Be(192);
            image.Height.Should().Be(112);
            renderer.LastScene.Camera.Width.Should().Be(120, "2/3 of 192 × 112 rounds down to 10 steps of 12 × 7");
            renderer.LastScene.Camera.Height.Should().Be(70);
            renderer.ReadSurfaceTest().Should().OnlyContain(bits => bits == 0);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [InlineData(160, 48, 100, 30)]
    [InlineData(80, 96, 50, 60)]
    public void AnAcquiredImageChangingOnlyOneAxisRecreatesTargetsAndResetsHistory(
        int width,
        int height,
        int renderWidth,
        int renderHeight
    )
    {
        HeadlessTarget? output = null;
        VulkanDevice? outputDevice = null;
        VulkanRenderer renderer = Gpu.CreateOffscreen(
            options: new()
            {
                Width = 160,
                Height = 96,
                FramesInFlight = 1,
                Validation = true,
                Impostors = false,
                ScreenTrace = new NoScreenTrace(),
                EnvironmentMap = new NoEnvironmentMap(),
                LocalShadows = new NoLocalShadows(),
                CascadedLights = 0,
                Exposure = new FixedExposure(0),
                Bloom = new NoBloom(),
                Upscaling = new Fsr3Upscaling(new FixedRenderScale(2f / 3), 0),
                WarmUpFrames = 0,
            },
            createOutput: (device, allocator, extent) =>
            {
                outputDevice = device;
                return output = new(device: device, allocator: allocator, extent: extent, bgra: false);
            },
            headless: false
        );
        try
        {
            RenderSnapshot scene = BoxScene(renderer);
            Gpu.RenderAndCapture(renderer: renderer, snapshot: scene, name: "before acquired-image resize");
            outputDevice!.WaitIdle();
            output!.Resize(new((uint)width, (uint)height));
            scene.Time += 1.0 / 60;

            Capture image = Gpu.RenderAndCapture(renderer: renderer, snapshot: scene, name: "acquired-image resize");

            image.Width.Should().Be(width);
            image.Height.Should().Be(height);
            renderer.LastScene.Camera.Width.Should().Be(renderWidth);
            renderer.LastScene.Camera.Height.Should().Be(renderHeight);
            renderer.ReadSurfaceTest().Should().OnlyContain(bits => bits == 0);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void TheFirstFixedExposureInitializesBothStopsBeforeFsrReadsThem()
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: 160,
            height: 96,
            exposure: new FixedExposure(3),
            upscaling: new Fsr3Upscaling(new FixedRenderScale(2f / 3), 0),
            warmUpFrames: 0
        );
        try
        {
            renderer.Render(BoxScene(renderer), 1);
            renderer.ReadExposureStops().Should().Be((3f, 3f));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    [InlineData(0.49f)]
    [InlineData(1.01f)]
    public void AHeadlessRendererRefusesAnInvalidFixedScale(float scale)
    {
        Action create = () =>
        {
            using VulkanRenderer renderer = Gpu.CreateHeadless(
                new()
                {
                    Width = 64,
                    Height = 64,
                    Upscaling = new Fsr3Upscaling(new FixedRenderScale(scale), 0),
                }
            );
        };

        create.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    [InlineData(-0.01f)]
    [InlineData(1.5f)]
    public void AHeadlessRendererRefusesUnsupportedSharpening(float sharpness)
    {
        Action create = () =>
        {
            using VulkanRenderer renderer = Gpu.CreateHeadless(
                new()
                {
                    Width = 64,
                    Height = 64,
                    Upscaling = new Fsr3Upscaling(new FixedRenderScale(2f / 3), sharpness),
                }
            );
        };

        create.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void FsrWithoutAScaleSourceIsRefusedBeforeCreatingARenderer()
    {
        Action create = () =>
        {
            using VulkanRenderer renderer = Gpu.CreateHeadless(
                new()
                {
                    Width = 64,
                    Height = 64,
                    Upscaling = new Fsr3Upscaling(default, 0),
                }
            );
        };

        create.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void MainViewMipBiasPreservesTextureDetailAtHalfResolution()
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: 128,
            height: 128,
            upscaling: new Fsr3Upscaling(new FixedRenderScale(0.5f), 0),
            screenTrace: ScreenTrace.Default,
            warmUpFrames: 0
        );
        try
        {
            RenderSnapshot scene = CheckerScene(renderer);
            var probe = ScreenTraceProbe.On(renderer, "upscale_sampling_probe.comp");

            renderer.Render(scene, 1);

            float[] samples = probe.Read();
            float[] interior =
            [
                .. Enumerable
                    .Range(20, 24)
                    .SelectMany(row => Enumerable.Range(20, 24).Select(column => samples[4 * (row * 64 + column)])),
            ];
            (interior.Max() - interior.Min())
                .Should()
                .BeGreaterThan(
                    2f / 255,
                    "the main view must retain checker variation beyond 8-bit rounding instead of reading uniform coarser mips"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The penumbra of a slab's edge that runs across the image, so each of its columns holds the same shadow
    /// (https://github.com/alexispurslane/tertius/wiki/temporal-renderer, decision 34).
    /// </summary>
    [Fact]
    public void ASoftSunShadowEdgeShowsNoStripeThreeOutputColumnsWideUnderFsr()
    {
        const int width = 480,
            height = 270;
        VulkanRenderer renderer = Gpu.Headless(
            width: width,
            height: height,
            upscaling: new Fsr3Upscaling(new FixedRenderScale(2f / 3), 0),
            screenTrace: new NoScreenTrace(),
            exposure: new FixedExposure(0),
            warmUpFrames: RendererOptions.DefaultWarmUpFrames
        );
        try
        {
            Capture image = Gpu.RenderAndCapture(
                renderer: renderer,
                snapshot: SlabShadowScene(renderer),
                name: "slab shadow under FSR"
            );
            (int first, int last) = PenumbraRows(image);
            (last - first).Should().BeGreaterThan(4, "the penumbra spans several rows of the view straight down");
            StripeLevels(image: image, firstRow: first, lastRow: last)
                .Should()
                .BeLessThan(0.5f, "a stripe three output columns wide is FSR seeing the taps change with the jitter");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A camera that looks straight down at a ground 0.6 m below it, under a slab above it whose edge runs along x, lit by
    /// a sun almost overhead. The slab's shadow covers the far part of the ground, the top of the image. The sun's disc is
    /// 0.02 rad in radius, so that the ray shadows (#325) give the edge a penumbra about 6 cm wide on the ground 1.55 m below
    /// the slab. The cascades' filter gives it its own.
    /// </summary>
    private static RenderSnapshot SlabShadowScene(VulkanRenderer renderer)
    {
        RenderSnapshot scene = Gpu.Snapshot(new(0.2f, 1f, -0.3f));
        Gpu.Star(snapshot: scene, angularRadius: 0.02f);
        Quaternion down = Gpu.PitchDown(MathF.PI / 2);
        scene.Camera.Rotation = down;
        scene.Camera.PreviousRotation = down;
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId gray = renderer.CreateMaterial(
            MaterialDesc.Color(new(x: 0.6f, y: 0.6f, z: 0.6f, w: 1f), roughness: 0.8f)
        );
        scene.Instances.Add(
            Gpu.Instance(
                mesh: box,
                material: gray,
                position: new(0, -0.7f, 0),
                scale: new(8f, 0.2f, 8f),
                flags: RenderFlags.CastsShadow,
                chainDepth: TestChains.CamerasFrame
            )
        );
        scene.Instances.Add(
            Gpu.Instance(
                mesh: box,
                material: gray,
                position: new(0, 1f, -5.46f),
                scale: new(10f, 0.1f, 10f),
                flags: RenderFlags.CastsShadow,
                chainDepth: TestChains.CamerasFrame
            )
        );
        return scene;
    }

    /// <summary>
    /// The first and the last row of the capture whose mean luma lies between a fifth and four fifths of the way from the
    /// darkest row's to the brightest row's.
    /// </summary>
    private static (int First, int Last) PenumbraRows(Capture image)
    {
        float[] rows = new float[image.Height];
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
                rows[y] += image.Luma(x, y) / image.Width;
        }
        float dark = rows.Min(),
            lit = rows.Max();
        int[] inside =
        [
            .. Enumerable
                .Range(0, image.Height)
                .Where(y => rows[y] > dark + 0.2f * (lit - dark) && rows[y] < dark + 0.8f * (lit - dark)),
        ];
        inside.Should().NotBeEmpty("the slab's shadow edge crosses the view");
        return (inside.Min(), inside.Max());
    }

    /// <summary>
    /// The amplitude, in 8-bit levels, of the part of a period of three columns in the mean luma of each column over the
    /// rows from <paramref name="firstRow"/> to <paramref name="lastRow"/>, after the linear trend of the columns is
    /// removed. The columns are the middle 3 × 120 of the capture.
    /// </summary>
    private static float StripeLevels(Capture image, int firstRow, int lastRow)
    {
        const int count = 360;
        int start = (image.Width - count) / 2;
        double[] columns = new double[count];
        for (int i = 0; i < count; i++)
        {
            for (int y = firstRow; y <= lastRow; y++)
                columns[i] += 255.0 * image.Luma(start + i, y) / (lastRow - firstRow + 1);
        }
        double meanIndex = (count - 1) / 2.0,
            mean = columns.Average();
        double slope =
            Enumerable.Range(0, count).Sum(i => (i - meanIndex) * (columns[i] - mean))
            / Enumerable.Range(0, count).Sum(i => (i - meanIndex) * (i - meanIndex));
        double real = 0,
            imaginary = 0;
        for (int i = 0; i < count; i++)
        {
            double value = columns[i] - mean - slope * (i - meanIndex);
            real += value * Math.Cos(2 * Math.PI * i / 3);
            imaginary += value * Math.Sin(2 * Math.PI * i / 3);
        }
        return (float)(2 * Math.Sqrt(real * real + imaginary * imaginary) / count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SurfaceHistoryFindsTheSameWorldPointWhileTheActiveSizeChanges(bool grows)
    {
        VulkanRenderer renderer = WindowRenderer();
        try
        {
            RenderSnapshot scene = BoxScene(renderer);
            var probe = ScreenTraceProbe.On(renderer, "upscale_reprojection_probe.comp");
            renderer.Render(scene, 1);
            if (grows)
                DriveScale(renderer: renderer, scene: scene, frames: 12, renderMilliseconds: 100, fixedMilliseconds: 1);
            for (int draw = 0; draw < 8; draw++)
            {
                CameraView previous = renderer.LastScene.Camera;
                Vector4 previousParameters = renderer.LastScene.Constants.RenderParams;
                DriveScale(
                    renderer: renderer,
                    scene: scene,
                    frames: 1,
                    renderMilliseconds: grows ? 0.01 : 100,
                    fixedMilliseconds: 0.01
                );
                CameraView camera = renderer.LastScene.Camera;
                Vector4 parameters = renderer.LastScene.Constants.RenderParams;
                int column = camera.Width / 2,
                    row = camera.Height / 2;
                Vector3 ray = camera.ViewRayThrough(new(column + 0.5f + parameters.Y, row + 0.5f + parameters.Z));
                Vector3 point = Vector3.Normalize(ray) * renderer.ReadDistance()[row * 160 + column];
                Vector2 expected =
                    (previous.PixelOf(point) - new Vector2(previousParameters.Y, previousParameters.Z))
                        / new Vector2(previous.Width, previous.Height)
                    - new Vector2(0.5f);
                float[] places = probe.Read();
                places[4 * (row * 160 + column)].Should().BeApproximately(expected.X, 0.00002f);
                places[4 * (row * 160 + column) + 1].Should().BeApproximately(expected.Y, 0.00002f);
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void FullscreenShadingUsesTheViewRayThroughTheJitteredSurfacePixel()
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: 160,
            height: 96,
            upscaling: new Fsr3Upscaling(new FixedRenderScale(2f / 3), 0),
            warmUpFrames: 0
        );
        try
        {
            RenderSnapshot scene = BoxScene(renderer);
            var probe = DirectLightProbe.ViewRaysOn(renderer);
            for (int draw = 0; draw < 4; draw++)
            {
                scene.Time = draw / 60.0;
                renderer.Render(scene, 1);
                CameraView camera = renderer.LastScene.Camera;
                Vector4 parameters = renderer.LastScene.Constants.RenderParams;
                int column = camera.Width / 2,
                    row = camera.Height / 2;
                Vector3 expected = camera.ViewRayThrough(new(column + 0.5f + parameters.Y, row + 0.5f + parameters.Z));
                float[] rays = probe.Read();

                rays[4 * (row * camera.Width + column)].Should().BeApproximately(expected.X, 0.0002f);
                rays[4 * (row * camera.Width + column) + 1].Should().BeApproximately(expected.Y, 0.0002f);
                rays[4 * (row * camera.Width + column) + 2].Should().BeApproximately(expected.Z, 0.0002f);
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void OutputToneMappingReadsTheFsrReconstructionAtEveryOutputPixel()
    {
        VulkanRenderer renderer = Gpu.CreateHeadless(
            new()
            {
                Width = 128,
                Height = 128,
                Validation = true,
                Impostors = false,
                ScreenTrace = new NoScreenTrace(),
                EnvironmentMap = new NoEnvironmentMap(),
                Bloom = new NoBloom(),
                LocalShadows = new NoLocalShadows(),
                Exposure = new FixedExposure(0),
                ToneCurve = ToneCurve.Hable,
                Upscaling = new Fsr3Upscaling(new FixedRenderScale(0.5f), 0),
                WarmUpFrames = 0,
                // The test compares each output pixel's code with the reconstruction's to within 1.5 codes, and the
                // dither moves a code by one.
                OutputDither = false,
            }
        );
        try
        {
            RenderSnapshot scene = CheckerScene(renderer);
            var probe = new UpscaleOutputProbe();
            renderer.Graph.Add(FrameGraph.Stage.Upscale, probe);

            Capture shown = Gpu.RenderAndCapture(renderer: renderer, snapshot: scene, name: "FSR output composition");

            float[] reconstructed = renderer.ReadImage(probe.Image!);
            for (int pixel = 0; pixel < 128 * 128; pixel++)
            for (int channel = 0; channel < 3; channel++)
            {
                double linear = HableCurve.Shown(Math.Max(0, reconstructed[4 * pixel + channel]));
                double encoded = linear <= 0.0031308 ? 12.92 * linear : 1.055 * Math.Pow(linear, 1 / 2.4) - 0.055;
                (shown.Rgba[4 * pixel + channel] / 255.0).Should().BeApproximately(encoded, 1.5 / 255);
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void ContinuingTheSameJitterPhaseUsesEarlierSubpixelSamples()
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: 128,
            height: 128,
            cascadedLights: 0,
            upscaling: new Fsr3Upscaling(new FixedRenderScale(0.5f), 0),
            warmUpFrames: 0
        );
        try
        {
            RenderSnapshot scene = CheckerScene(renderer);
            var probe = new UpscaleOutputProbe();
            renderer.Graph.Add(FrameGraph.Stage.Upscale, probe);
            renderer.Render(scene, 1);
            scene.Time = 1.0 / 60;
            renderer.Render(scene, 1);
            float[] initialInput = renderer.ReadHdr();
            float[] initialOutput = renderer.ReadImage(probe.Image!);
            int phases = Fsr3Upscaler.JitterPhaseCount(renderWidth: 64, outputWidth: 128);

            for (int draw = 0; draw < phases; draw++)
            {
                scene.Time += 1.0 / 60;
                renderer.Render(scene, 1);
            }

            renderer.ReadHdr().Should().Equal(initialInput, "the jitter phase and the static shaded surface repeated");
            renderer
                .ReadImage(probe.Image!)
                .Should()
                .NotEqual(
                    initialOutput,
                    "the reconstruction must also use the intervening subpixel samples, not restart each draw"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>Observes the actual reconstructed image without changing its inputs or recording GPU work.</summary>
    private sealed class UpscaleOutputProbe : RenderPass
    {
        public GpuImage? Image { get; private set; }

        public override string Name => "test FSR output";

        public override void Record(FrameContext context) => Image = context.Targets.Upscale!.Output;
    }

    private static RenderSnapshot CheckerScene(VulkanRenderer renderer)
    {
        byte[] pixels = new byte[512 * 512 * 4];
        for (int row = 0; row < 512; row++)
        for (int column = 0; column < 512; column++)
        {
            int offset = 4 * (row * 512 + column);
            byte color = ((row / 4 + column / 4) & 1) == 0 ? (byte)0 : (byte)255;
            pixels[offset] = pixels[offset + 1] = pixels[offset + 2] = color;
            pixels[offset + 3] = 255;
        }
        RenderSnapshot scene = Gpu.Snapshot(Vector3.UnitZ);
        scene.Instances.Add(
            Gpu.Instance(
                mesh: renderer.CreateMesh(Primitives.Plane(1)),
                material: renderer.CreateMaterial(
                    MaterialDesc.Color(Vector4.One, roughness: 1) with
                    {
                        BaseColorMap = renderer.CreateTexture(
                            new(Width: 512, Height: 512, Texels: pixels, Format: TextureFormat.Rgba8Unorm)
                        ),
                    }
                ),
                position: new(0, 0, -3),
                rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2),
                scale: Vector3.One,
                radius: 1.5f,
                chainDepth: TestChains.CamerasFrame
            )
        );
        return scene;
    }

    private static RenderSnapshot BoxScene(VulkanRenderer renderer)
    {
        RenderSnapshot scene = Gpu.Snapshot(Vector3.UnitZ);
        scene.Instances.Add(
            Gpu.Instance(
                mesh: renderer.CreateMesh(Primitives.Box(new(1f))),
                material: renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, roughness: 0.5f)),
                position: new(0, 0, -4),
                scale: Vector3.One,
                entity: 5,
                chainDepth: TestChains.CamerasFrame
            )
        );
        return scene;
    }

    [Fact]
    public void TheHeadlessDefaultUpscalesTheActiveRectangleBeforeTheOutputPasses()
    {
        using VulkanRenderer renderer = Gpu.CreateHeadless(
            new()
            {
                Width = 160,
                Height = 90,
                Validation = true,
                Impostors = false,
                ScreenTrace = new NoScreenTrace(),
                EnvironmentMap = new NoEnvironmentMap(),
                LocalShadows = new NoLocalShadows(),
                Subsurface = new NoSubsurface(),
                CascadedLights = 0,
                Exposure = new FixedExposure(0),
                WarmUpFrames = 2,
            }
        );
        renderer.Render(Gpu.Snapshot(Vector3.UnitZ), 0);
        renderer.LastScene.Camera.Width.Should().Be(96, "2/3 of 160 × 90 is 6 steps of 16 × 9");
        renderer.LastScene.Camera.Height.Should().Be(54);
        renderer.Graph.Passes.Select(pass => pass.Name).Should().Contain("FSR 3.1");
        renderer
            .Graph.Passes.Select(pass => pass.Name)
            .Should()
            .NotContain(name => name.Contains("SMAA", StringComparison.OrdinalIgnoreCase));
        renderer.ValidationMessages.Should().BeEmpty();
    }
}
