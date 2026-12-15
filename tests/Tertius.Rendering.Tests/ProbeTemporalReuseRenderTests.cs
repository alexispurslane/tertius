using System.Numerics;
using Tertius.Testing;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Motion-reprojected probe ray steering and 64-cell octahedral temporal reuse across camera walks, camera turns,
/// sliding reflections, sudden light switches, and uniform skies (issue #410).
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ProbeTemporalReuseRenderTests(ITestOutputHelper output)
{
    private const int ProbeTile = 16;
    private const float WalkStep = 1.4f * FrameHistoryTesting.FilmStep;
    private const float RoughMetal = 0.6f;
    private const float GlossyMetal = 97 / 255f;
    private static readonly Vector3 DoorFoot = new(0, FloorHeight, -8);
    private static readonly Quaternion WalkerLook = Gpu.PitchDown(15 * MathF.PI / 180);

    private static VulkanRenderer Demo(int seed = 0) =>
        Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            upscaling: new NoUpscaling(),
            screenTrace: ScreenTrace.Default,
            screenProbes: true,
            noiseSeed: (uint)seed
        );

    /// <summary>
    /// A black floor sits only on the right half of the initial view while the left half is empty sky, and a glowing
    /// panel of radiance 1 lights that floor from the right. After settling, the camera pans right so the floor moves
    /// into the left half of the viewport, whose tiles held no probe on the previous frame. On the very first panned
    /// frame, motion-reprojected ray steering must read the previous probe from the right half and still split cells
    /// along the panel's edge in the left half of the viewport (#410).
    /// </summary>
    [Fact]
    public void MotionReprojectedRaySteeringSplitsCellsAfterFloorPansIntoPreviouslyEmptyTiles()
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            upscaling: new NoUpscaling(),
            environmentMap: new NoEnvironmentMap(),
            screenTrace: new NoScreenTrace(),
            screenProbes: true
        );
        try
        {
            renderer.ScreenProbeFilterPasses = 0;
            renderer.ScreenProbeCacheBounces = false;
            renderer.ScreenProbeGuiding = false;
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId black = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Model: new StandardShading(Metallic: 0))
            );
            MaterialId panel = Glow(renderer, Vector3.One);
            RenderSnapshot scene = Dark();
            scene.Instances.Add(
                Slab(box: box, material: black, min: new(0.2f, -1.2f, -30), max: new(30, -1, 10), entity: 1)
            );
            scene.Instances.Add(
                Slab(box: box, material: panel, min: new(3.5f, -1, -5), max: new(3.7f, 1.5f, -2), entity: 2)
            );
            Quaternion startLook = Gpu.PitchDown(15 * MathF.PI / 180);
            Quaternion pannedLook = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -25 * MathF.PI / 180) * startLook;

            scene.Camera.Rotation = startLook;
            scene.Camera.PreviousRotation = startLook;
            for (int frame = 0; frame < 6; frame++)
                Step(renderer, scene);

            scene.Camera.PreviousRotation = startLook;
            scene.Camera.Rotation = pannedLook;
            Step(renderer, scene);
            int pannedSplitCells = LeftHalfFloorSplitCells(renderer);

            scene.Camera.PreviousRotation = pannedLook;
            for (int frame = 0; frame < 8; frame++)
                Step(renderer, scene);
            int settledSplitCells = LeftHalfFloorSplitCells(renderer);

            output.WriteLine(
                $"left-half floor split cells: {pannedSplitCells} on first panned frame vs {settledSplitCells} settled"
            );
            settledSplitCells.Should().BeGreaterThan(20, "the panel edge crosses many left-half floor probe cells");
            pannedSplitCells
                .Should()
                .BeGreaterThan(
                    settledSplitCells / 3,
                    "probes panning into previously empty tiles must reproject to last frame's floor probes to steer rays"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// While the camera walks steadily toward a glowing doorway over a rough metal floor, 64-cell probe temporal reuse
    /// must calm the single-frame fresh probe reflection before the per-pixel temporal filter runs (#410).
    /// </summary>
    [Fact]
    public void ProbeCellTemporalReuseQuietsFreshProbeLightDuringACameraWalk()
    {
        float churn = MeasureFreshWalkChurn(turnPerFrame: 0);
        output.WriteLine($"walk fresh probe reflection churn: {churn:F4}");
        churn
            .Should()
            .BeLessThanOrEqualTo(
                0.065f,
                "reprojected 64-cell probe temporal blending must cut fresh single-frame probe churn well below main (0.103)"
            );
    }

    /// <summary>
    /// While the camera yaws smoothly across a rough metal floor lit by a doorway, 64-cell probe temporal reuse must
    /// reproject across tile shifts and keep fresh single-frame probe churn low (#410).
    /// </summary>
    [Fact]
    public void ProbeCellTemporalReuseQuietsFreshProbeLightAcrossACameraTurn()
    {
        float churn = MeasureFreshWalkChurn(turnPerFrame: 0.005f);
        output.WriteLine($"turn fresh probe reflection churn: {churn:F4}");
        churn
            .Should()
            .BeLessThanOrEqualTo(
                0.065f,
                "reprojected 64-cell probe temporal blending must cut fresh single-frame probe churn well below main (0.106)"
            );
    }

    /// <summary>
    /// A bright glowing block sliding rapidly across a glossy metal floor must reset moved probe cells immediately, so
    /// the fresh reflection behind the block's trailing edge stays dark rather than trailing for several frames (#410).
    /// </summary>
    [Fact]
    public void PerCellMotionResetLeavesNoTrailInFreshReflectionBehindASlidingGlowingBlock()
    {
        VulkanRenderer renderer = Demo();
        try
        {
            RenderSnapshot scene = Dark();
            scene.Instances.Add(Floor(renderer, Mirror(GlossyMetal)));
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            scene.Instances.Add(
                Block(
                    box: box,
                    material: Glow(renderer, new(20, 20, 20)),
                    center: new(-4, FloorHeight + 0.6f, -6),
                    size: new(1.0f, 1.2f, 0.5f)
                )
            );
            AssignEntityIds(scene);
            scene.Camera.Rotation = WalkerLook;
            scene.Camera.PreviousRotation = WalkerLook;

            const float speed = 0.25f;
            float[]? freshAtCenter = null;
            for (int frame = 0; frame < 36; frame++)
            {
                float x = -4f + speed * frame;
                float prevX = frame == 0 ? x : -4f + speed * (frame - 1);
                RenderInstance block = scene.Instances[1];
                block.Position = new(x, FloorHeight + 0.6f, -6);
                block.PositionInHome = block.Position;
                block.PreviousPosition = new(prevX, FloorHeight + 0.6f, -6);
                scene.Instances[1] = block;
                Step(renderer, scene);
                if (frame == 20)
                    freshAtCenter = FreshReflectionLuminance(renderer);
            }

            // At frame 20, block is at x = +1.0; two frames earlier (frame 18) it was at x = +0.5;
            // six frames earlier (frame 14) it was at x = -0.5. Compare the floor column under x = +1.0 (active)
            // against the trailing zone far behind at x = -1.5 (frame 10) and near trailing edge x = -0.5 (frame 14).
            float active = ColumnBandMean(freshAtCenter!, xCenter: ProjectFloorX(1.0f, -6f), halfWidth: 12);
            float trailing = ColumnBandMean(freshAtCenter!, xCenter: ProjectFloorX(-0.75f, -6f), halfWidth: 12);
            float ratio = trailing / MathF.Max(active, 1e-6f);
            output.WriteLine(
                $"sliding block fresh reflection: active {active:F4}, trailing {trailing:F4}, ratio {ratio:F4}"
            );
            active.Should().BeGreaterThan(0.2f, "the sliding bright block reflects clearly on the glossy floor");
            ratio
                .Should()
                .BeLessThanOrEqualTo(
                    0.15f,
                    "per-cell motion reset must clear probe cell history on the trailing edge of a sliding reflection"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// When the only glowing doorway lighting a settled floor switches off without moving geometry, the fresh probe
    /// light drops immediately rather than lagging for the full probe history window, and the final image settles
    /// within the existing 24-frame bound (#410).
    /// </summary>
    [Fact]
    public void SwitchingOffTheOnlyLightDropsFreshProbeLightImmediately()
    {
        VulkanRenderer renderer = Demo();
        try
        {
            RenderSnapshot scene = DoorwayFloorScene(renderer, Mirror(RoughMetal));
            for (int frame = 0; frame < 60; frame++)
                Step(renderer, scene);
            float litFresh = FloorBandMean(FreshReflectionLuminance(renderer));
            float litImage = FloorBandMean(HdrLuminance(renderer.ReadHdr()));

            RenderInstance doorway = scene.Instances[1];
            doorway.Material = Glow(renderer, Vector3.Zero);
            scene.Instances[1] = doorway;
            Step(renderer, scene);
            float firstDarkFresh = FloorBandMean(FreshReflectionLuminance(renderer));

            for (int frame = 1; frame < 24; frame++)
                Step(renderer, scene);
            float settledImage = FloorBandMean(HdrLuminance(renderer.ReadHdr()));

            float dropShare = firstDarkFresh / MathF.Max(litFresh, 1e-6f);
            float settledShare = settledImage / MathF.Max(litImage, 1e-6f);
            output.WriteLine(
                $"doorway switch-off: fresh lit {litFresh:F4}, next frame {firstDarkFresh:F4} ({dropShare:F4}); final image 24-frame share {settledShare:F4}"
            );
            litFresh.Should().BeGreaterThan(0.02f, "the lit doorway lights the floor");
            dropShare
                .Should()
                .BeLessThanOrEqualTo(
                    0.15f,
                    "a sharp probe-wide light drop must reset probe cell history on the first dark frame"
                );
            settledShare
                .Should()
                .BeLessThanOrEqualTo(
                    0.02f,
                    "the final image must settle under 2 % of its lit level within 24 frames after switch-off"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Walking over a white metal floor under a uniform sky of 1 must preserve exact reflected energy within 3 % across
    /// every floor band at both glossy and rough roughnesses (#410).
    /// </summary>
    [Theory]
    [InlineData(97)]
    [InlineData(153)]
    public void WalkingUnderAUniformSkyPreservesExactReflectedEnergy(int roughness255)
    {
        VulkanRenderer renderer = Demo();
        try
        {
            RenderSnapshot scene = Gray(1f);
            scene.Instances.Add(Floor(renderer, Mirror(roughness255 / 255f)));
            AssignEntityIds(scene);
            for (int frame = 0; frame < 64; frame++)
            {
                Vector3 pos = new(0, 0, -WalkStep * frame);
                Vector3 prev = new(0, 0, -WalkStep * Math.Max(0, frame - 1));
                scene.Camera.Position = pos;
                scene.Camera.PreviousPosition = prev;
                scene.Camera.Rotation = WalkerLook;
                scene.Camera.PreviousRotation = WalkerLook;
                Step(renderer, scene);
            }

            float[] hdr = renderer.ReadHdr();
            const int firstRow = 120;
            const int bandRows = 20;
            var shares = new List<float>();
            for (int top = firstRow; top + bandRows <= Height; top += bandRows)
            {
                double sum = 0;
                for (int y = top; y < top + bandRows; y++)
                for (int x = 0; x < Width; x++)
                    sum += At(hdr, (x, y)).Y;
                float share = (float)(sum / (bandRows * Width));
                shares.Add(share);
                output.WriteLine(
                    $"walk uniform sky, roughness {roughness255 / 255f:F2}, rows {top}-{top + bandRows - 1}: {share:F4}"
                );
            }

            shares
                .Should()
                .OnlyContain(
                    s => s >= 0.97f && s <= 1.03f,
                    "temporal blending of probe cells and coverage must preserve uniform sky energy during motion"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Walking over a floor with an odd number of spatial filter passes (<c>ScreenProbeFilterPasses = 1</c>) must keep
    /// steering cells disjoint from <c>radianceScratch</c>, producing deterministic identical HDR images on repeated
    /// runs (#410).
    /// </summary>
    [Fact]
    public void OddFilterPassesStayDeterministicWithoutBufferAliasing()
    {
        float[] first = WalkHdrWithFilterPasses(filterPasses: 1);
        float[] second = WalkHdrWithFilterPasses(filterPasses: 1);
        first
            .Should()
            .Equal(second, "odd FilterPasses must not alias trace's read and write buffers across workgroups");
    }

    private static float[] WalkHdrWithFilterPasses(int filterPasses)
    {
        VulkanRenderer renderer = Demo();
        try
        {
            renderer.ScreenProbeFilterPasses = filterPasses;
            RenderSnapshot scene = DoorwayFloorScene(renderer, Mirror(RoughMetal));
            for (int frame = 0; frame < 16; frame++)
            {
                scene.Camera.Position = new(0, 0, -WalkStep * frame);
                scene.Camera.PreviousPosition = new(0, 0, -WalkStep * Math.Max(0, frame - 1));
                Step(renderer, scene);
            }
            return renderer.ReadHdr();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static float[] HdrLuminance(float[] rgba)
    {
        float[] luma = new float[Width * Height];
        for (int i = 0; i < luma.Length; i++)
            luma[i] = 0.2126f * rgba[4 * i] + 0.7152f * rgba[4 * i + 1] + 0.0722f * rgba[4 * i + 2];
        return luma;
    }

    private static float MeasureFreshWalkChurn(float turnPerFrame)
    {
        VulkanRenderer renderer = Demo();
        try
        {
            RenderSnapshot scene = DoorwayFloorScene(renderer, Mirror(RoughMetal));
            const int settle = 40;
            const int measure = 32;
            var blocks = new List<float[]>();
            for (int frame = 0; frame < settle + measure; frame++)
            {
                float z = turnPerFrame == 0 ? -WalkStep * frame : 0;
                float prevZ = turnPerFrame == 0 ? -WalkStep * Math.Max(0, frame - 1) : 0;
                float yaw = turnPerFrame * (frame - settle);
                float prevYaw = frame == 0 ? yaw : turnPerFrame * (frame - 1 - settle);
                scene.Camera.Position = new(0, 0, z);
                scene.Camera.PreviousPosition = new(0, 0, prevZ);
                scene.Camera.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw) * WalkerLook;
                scene.Camera.PreviousRotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, prevYaw) * WalkerLook;
                Step(renderer, scene);
                if (frame >= settle)
                    blocks.Add(FloorBlockMeans(FreshReflectionLuminance(renderer)));
            }

            int count = blocks[0].Length;
            float meanLight = blocks.Sum(f => f.Sum()) / blocks.Count;
            float rmsSum = 0;
            for (int b = 0; b < count; b++)
            {
                double squares = 0;
                for (int t = 1; t + 1 < blocks.Count; t++)
                {
                    double d2 = blocks[t + 1][b] - 2.0 * blocks[t][b] + blocks[t - 1][b];
                    squares += d2 * d2;
                }
                rmsSum += (float)Math.Sqrt(squares / (blocks.Count - 2) / 6.0);
            }
            return rmsSum / MathF.Max(meanLight, 1e-6f);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static RenderSnapshot DoorwayFloorScene(VulkanRenderer renderer, MaterialDesc floor)
    {
        RenderSnapshot scene = Dark();
        scene.Instances.Add(Floor(renderer, floor));
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        scene.Instances.Add(
            Block(
                box: box,
                material: Glow(renderer, new(3, 2.8f, 2.4f)),
                center: DoorFoot + new Vector3(0, 1.25f, -0.1f),
                size: new(2.4f, 2.5f, 0.2f)
            )
        );
        AssignEntityIds(scene);
        scene.Camera.Rotation = WalkerLook;
        scene.Camera.PreviousRotation = WalkerLook;
        return scene;
    }

    private static void AssignEntityIds(RenderSnapshot scene)
    {
        for (int i = 0; i < scene.Instances.Count; i++)
        {
            RenderInstance instance = scene.Instances[i];
            instance.EntityIndex = (uint)(2 + i);
            instance.EntityGeneration = 1;
            scene.Instances[i] = instance;
        }
    }

    private static RenderInstance Slab(MeshId box, MaterialId material, Vector3 min, Vector3 max, uint entity) =>
        Gpu.Instance(
            mesh: box,
            material: material,
            position: (min + max) / 2,
            scale: max - min,
            radius: (max - min).Length() / 2,
            entity: entity,
            chainDepth: TestChains.CamerasFrame
        );

    private static void Step(VulkanRenderer renderer, RenderSnapshot scene)
    {
        scene.Time += FrameHistoryTesting.FilmStep;
        renderer.Render(scene, 1f);
    }

    private static int LeftHalfFloorSplitCells(VulkanRenderer renderer)
    {
        (float[] records, float[] cells) = renderer.ReadScreenProbes();
        int probesX = (Width + ProbeTile - 1) / ProbeTile;
        int split = 0;
        for (int probe = 0; probe < records.Length / 8; probe++)
        {
            bool onFloor = records[8 * probe + 3] > 0 && records[8 * probe + 5] > 0.99f;
            if (!onFloor)
                continue;
            int tx = (int)(BitConverter.SingleToUInt32Bits(records[8 * probe + 7]) & 0xFFFF) / ProbeTile;
            if (tx >= probesX / 2)
                continue;
            for (int cell = 0; cell < 64; cell++)
            {
                int at = 4 * (64 * probe + cell);
                float lum = 0.2126f * cells[at] + 0.7152f * cells[at + 1] + 0.0722f * cells[at + 2];
                if (lum is > 0.01f and < 0.9f)
                    split++;
            }
        }
        return split;
    }

    private static float[] FreshReflectionLuminance(VulkanRenderer renderer)
    {
        (uint[] freshWords, _) = renderer.ReadScreenProbeReflectionWords();
        float[] luma = new float[freshWords.Length];
        for (int i = 0; i < freshWords.Length; i++)
        {
            uint word = freshWords[i];
            float scale = MathF.Pow(2, (int)(word >> 27) - 15 - 9);
            luma[i] =
                scale * (0.2126f * (word & 0x1FF) + 0.7152f * ((word >> 9) & 0x1FF) + 0.0722f * ((word >> 18) & 0x1FF));
        }
        return luma;
    }

    private static float[] FloorBlockMeans(float[] luma)
    {
        const int top = 216;
        const int side = 16;
        int rows = (Height - top) / side;
        int cols = (Width - 64) / side;
        float[] means = new float[rows * cols];
        for (int by = 0; by < rows; by++)
        for (int bx = 0; bx < cols; bx++)
        {
            float sum = 0;
            for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
                sum += luma[(top + by * side + y) * Width + 32 + bx * side + x];
            means[by * cols + bx] = sum / (side * side);
        }
        return means;
    }

    private static float FloorBandMean(float[] luma)
    {
        double sum = 0;
        int count = 0;
        for (int y = 216; y < Height - 16; y++)
        for (int x = 64; x < Width - 64; x++)
        {
            sum += luma[y * Width + x];
            count++;
        }
        return (float)(sum / count);
    }

    private static int ProjectFloorX(float worldX, float worldZ) =>
        (int)
            MathF.Round(
                Gpu.Project(
                    point: new(worldX, FloorHeight, worldZ),
                    cameraRotation: WalkerLook,
                    width: Width,
                    height: Height
                ).X
            );

    private static float ColumnBandMean(float[] luma, int xCenter, int halfWidth)
    {
        int x0 = Math.Clamp(xCenter - halfWidth, 0, Width - 1);
        int x1 = Math.Clamp(xCenter + halfWidth, 0, Width - 1);
        double sum = 0;
        int count = 0;
        for (int y = 216; y < Height - 16; y++)
        for (int x = x0; x <= x1; x++)
        {
            sum += luma[y * Width + x];
            count++;
        }
        return (float)(sum / Math.Max(count, 1));
    }
}
