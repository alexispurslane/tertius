using System.Numerics;
using Tertius.Testing;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The glossy floor of the boarding scene (#258) under the demo's renderer: the screen tracer's default hand-over, the
/// screen probes and a fixed exposure of 0 stops. A white metal floor shows only its reflection, so its HDR light is the
/// reflection. The tests read the demo's usual roughness of 0.38, where the probes' reflection alone gives the light (#253's
/// hand-over leaves the ray band below 0.25, which docs/research/issue-258 leaves to a later issue). The bound of the
/// grain and the mottle is the same scene's measure at roughness 0.6, which the probes' reflection gives smooth (#253),
/// and the lag also reads 0.6.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class GlossyFloorRenderTests(ITestOutputHelper output)
{
    /// <summary>The roughness of the bound: the probes' reflection gives it without grain, mottle or trail.</summary>
    private const float SmoothRoughness = 153 / 255f;

    private static VulkanRenderer Demo(bool upscaling = false) =>
        Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: true,
            upscaling: upscaling ? new Fsr3Upscaling(new FixedRenderScale(1), 0) : new NoUpscaling()
        );

    private static float Luminance(float[] rgba, int x, int y)
    {
        int at = 4 * (y * Width + x);
        return 0.2126f * rgba[at] + 0.7152f * rgba[at + 1] + 0.0722f * rgba[at + 2];
    }

    private static float[,] LuminanceOf(float[] rgba)
    {
        float[,] luminance = new float[Height, Width];
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
            luminance[y, x] = Luminance(rgba, x, y);
        return luminance;
    }

    /// <summary>The mean of <paramref name="image"/> over the square of side 2 <paramref name="radius"/> + 1 around (x, y), cut at the image's border.</summary>
    private static float BoxMean(float[,] image, int x, int y, int radius)
    {
        float sum = 0;
        int count = 0;
        for (int v = Math.Max(0, y - radius); v <= Math.Min(Height - 1, y + radius); v++)
        for (int u = Math.Max(0, x - radius); u <= Math.Min(Width - 1, x + radius); u++)
        {
            sum += image[v, u];
            count++;
        }
        return sum / count;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Grain and mottle while the eye walks toward a glowing doorway.
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>The middle of the doorway's foot, on the floor, in m from the eye's start.</summary>
    private static readonly Vector3 DoorFoot = new(0, FloorHeight, -8);

    /// <summary>The eye's walk toward −z, in m per frame: 1.4 m/s at the film's 60 frames per second.</summary>
    private const float WalkStep = 1.4f * FrameHistoryTesting.FilmStep;

    /// <summary>The frames of the walk whose pose the measures read: 4 frames apart, after the history runs under motion.</summary>
    private static readonly int[] MeasuredFrames = [48, 52, 56];

    /// <summary>How many still frames give the settled reference of one pose.</summary>
    private const int SettlingFrames = 64;

    /// <summary>The eye pitched 15° down, as a walker looks at the floor ahead.</summary>
    private static readonly Quaternion WalkerLook = Gpu.PitchDown(15 * MathF.PI / 180);

    /// <summary>
    /// A dark scene: the metal floor of <paramref name="roughness"/>, a glowing doorway 2.4 m wide and 2.5 m tall that
    /// stands on the floor 8 m ahead, as the sunlit ground does through the boarding door, and two small bright lamps of
    /// 15 cm on the floor beside it, which give a few rays far more light than their neighbors: the sparkles.
    /// </summary>
    private static RenderSnapshot DoorwayOverAFloor(VulkanRenderer renderer, float roughness)
    {
        RenderSnapshot scene = Dark();
        scene.Instances.Add(Floor(renderer, Mirror(roughness)));
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        scene.Instances.Add(
            Block(
                box: box,
                material: Glow(renderer, new(3, 2.8f, 2.4f)),
                center: DoorFoot + new Vector3(0, 1.25f, -0.1f),
                size: new(2.4f, 2.5f, 0.2f)
            )
        );
        MaterialId lamp = Glow(renderer, new(40, 40, 40));
        foreach (float x in new[] { -2.5f, 2.2f })
            scene.Instances.Add(
                Block(box: box, material: lamp, center: DoorFoot + new Vector3(x, 0.075f, 0), size: new(0.15f))
            );
        return scene;
    }

    /// <summary>Places the eye at <paramref name="position"/>, coming from <paramref name="previous"/>.</summary>
    private static void Place(RenderSnapshot scene, Vector3 position, Vector3 previous)
    {
        scene.Camera.Position = position;
        scene.Camera.PreviousPosition = previous;
        scene.Camera.Rotation = WalkerLook;
        scene.Camera.PreviousRotation = WalkerLook;
    }

    private static Vector3 EyeAt(int frame) => new(0, 0, -WalkStep * frame);

    /// <summary>The floor's rows nearer than the doorway's foot: floor alone, the reflection that the measures read.</summary>
    private static (int Top, int Bottom) FloorRows()
    {
        // The eye moves less than 1.2 m, so the row of the doorway's foot at the last measured frame bounds them all.
        Vector2 foot = Gpu.Project(
            point: DoorFoot - EyeAt(MeasuredFrames[^1]),
            cameraRotation: WalkerLook,
            width: Width,
            height: Height
        );
        return ((int)MathF.Ceiling(foot.Y) + 3, Height - 1);
    }

    /// <summary>The grain and the mottle of the walk over the floor of <paramref name="roughness"/>, as shares of its mean light.</summary>
    private static (float Grain, float Mottle) WalkNoise(float roughness)
    {
        VulkanRenderer renderer = Demo();
        try
        {
            RenderSnapshot scene = DoorwayOverAFloor(renderer, roughness);
            var walked = new Dictionary<int, float[,]>();
            Vector3 previous = EyeAt(0);
            for (int frame = 0; frame <= MeasuredFrames[^1]; frame++)
            {
                Place(scene, EyeAt(frame), previous);
                previous = EyeAt(frame);
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                if (MeasuredFrames.Contains(frame))
                    walked[frame] = LuminanceOf(renderer.ReadHdr());
            }
            var settled = new Dictionary<int, float[,]>();
            foreach (int frame in MeasuredFrames)
            {
                for (int still = 0; still < SettlingFrames; still++)
                {
                    Place(scene, EyeAt(frame), EyeAt(frame));
                    scene.Time += FrameHistoryTesting.FilmStep;
                    renderer.Render(scene, 1f);
                }
                settled[frame] = LuminanceOf(renderer.ReadHdr());
            }
            return NoiseOf(walked, settled);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The grain and the mottle of the frames in <paramref name="walked"/> against the settled light of their poses.
    /// A frame's error is its light less the settled light of its pose, so the true detail of the reflection drops out.
    /// The grain is the mean departure of each pixel's error from the error's mean over its 5 × 5 pixels: the fine noise
    /// that #257's measure reads. The mottle is the mean change, over 4 frames, of the error's mean over 15 × 15 pixels:
    /// the slow boil of #219, which the 5 × 5 measure misses. Both divide by the settled floor's mean light.
    /// </summary>
    private static (float Grain, float Mottle) NoiseOf(
        Dictionary<int, float[,]> walked,
        Dictionary<int, float[,]> settled
    )
    {
        (int top, int bottom) = FloorRows();
        var errors = new Dictionary<int, float[,]>();
        float light = 0;
        foreach (int frame in MeasuredFrames)
        {
            float[,] error = new float[Height, Width];
            for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                error[y, x] = walked[frame][y, x] - settled[frame][y, x];
            errors[frame] = error;
            for (int y = top; y <= bottom; y++)
            for (int x = 0; x < Width; x++)
                light += settled[frame][y, x];
        }
        int pixels = (bottom - top + 1) * Width;
        light /= pixels * MeasuredFrames.Length;
        float grain = 0;
        foreach (int frame in MeasuredFrames)
            for (int y = top; y <= bottom; y++)
            for (int x = 0; x < Width; x++)
                grain += MathF.Abs(errors[frame][y, x] - BoxMean(image: errors[frame], x: x, y: y, radius: 2));
        grain /= pixels * MeasuredFrames.Length;
        float mottle = 0;
        for (int step = 1; step < MeasuredFrames.Length; step++)
        for (int y = top; y <= bottom; y++)
        for (int x = 0; x < Width; x++)
            mottle += MathF.Abs(
                BoxMean(image: errors[MeasuredFrames[step]], x: x, y: y, radius: 7)
                    - BoxMean(image: errors[MeasuredFrames[step - 1]], x: x, y: y, radius: 7)
            );
        mottle /= pixels * (MeasuredFrames.Length - 1);
        return (grain / light, mottle / light);
    }

    /// <summary>
    /// The eye walks at 1.4 m/s toward a glowing doorway over a glossy metal floor, and the floor's reflection shows no
    /// more grain than the probes' smooth reflection of roughness 0.6 shows on the same walk (#258, criterion 1).
    /// </summary>
    [Theory]
    [InlineData(97)]
    public void AGlossyFloorUnderAWalkingEyeShowsNoMoreGrainThanARoughOne(int roughness255)
    {
        (float grain, _) = WalkNoise(roughness255 / 255f);
        (float smooth, _) = WalkNoise(SmoothRoughness);
        output.WriteLine($"grain {grain:F4} at roughness {roughness255 / 255f:F2}, {smooth:F4} at 0.6");
        grain.Should().BeLessThanOrEqualTo(smooth, $"the grain at roughness 0.6 is {smooth:F4} of the mean light");
    }

    /// <summary>
    /// The walk of <see cref="AGlossyFloorUnderAWalkingEyeShowsNoMoreGrainThanARoughOne"/>: the floor's reflection boils
    /// at the scale of 15 pixels no more than the smooth reflection of roughness 0.6 does (#258, criterion 1).
    /// </summary>
    [Theory]
    [InlineData(97)]
    public void AGlossyFloorUnderAWalkingEyeMottlesNoMoreThanARoughOne(int roughness255)
    {
        (_, float mottle) = WalkNoise(roughness255 / 255f);
        (_, float smooth) = WalkNoise(SmoothRoughness);
        output.WriteLine($"mottle {mottle:F4} at roughness {roughness255 / 255f:F2}, {smooth:F4} at 0.6");
        mottle.Should().BeLessThanOrEqualTo(smooth, $"the mottle at roughness 0.6 is {smooth:F4} of the mean light");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The trail of a moving object's reflection.
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>The glowing block's path: 6 m ahead, its foot 30 cm above the floor, from 2 m left of the eye.</summary>
    private static readonly Vector3 MoverStart = new(-2, FloorHeight + 0.55f, -6);

    /// <summary>The block's size: 1 m wide, 50 cm tall and 20 cm deep.</summary>
    private static readonly Vector3 MoverSize = new(1, 0.5f, 0.2f);

    /// <summary>The block's entity: the floor's is 0.</summary>
    private const uint MoverEntity = 2;

    /// <summary>The block's speed toward +x, in m per frame: 2 m/s at 60 frames per second, the speed of a walker's boot.</summary>
    private const float MoverStep = 2 * FrameHistoryTesting.FilmStep;

    /// <summary>The frames whose lag the trail averages: after the block's reflection has run for a second.</summary>
    private const int FirstMeasuredFrame = 60,
        LastMeasuredFrame = 100;

    /// <summary>
    /// A glowing block slides at 2 m/s across a glossy metal floor, 6 m ahead of a still eye. The middle of its reflection
    /// on the floor, weighted by light, lags the middle of the block itself on the screen by no more than 2 frames of its
    /// motion, so the reflection reaches the block's new place within 2 frames and leaves no ghost behind it (#258,
    /// criterion 2). A ghost of the old places would pull the reflection's middle back along the path. The eye stands
    /// level, so the block and its mirror image lie at the same depth and share their column on the screen.
    /// </summary>
    [Theory]
    [InlineData(97, false)]
    [InlineData(SmoothRoughness255, false)]
    [InlineData(97, true)]
    public void TheReflectionOfAMovingBlockOnAGlossyFloorLagsItByAtMostTwoFrames(int roughness255, bool upscaling)
    {
        float lag = ReflectionLag(roughness255 / 255f, upscaling);
        output.WriteLine($"lag {lag:F2} frames at roughness {roughness255 / 255f:F2}");
        lag.Should().BeLessThanOrEqualTo(2, "the reflection follows the block within 2 frames");
    }

    private const int SmoothRoughness255 = 153;

    /// <summary>
    /// A light follows its fresh light by the largest weight of its last 4 frames (THE HOLD in
    /// screen_probe_temporal.comp, #270). So where the sliding block's reflection has left, the floor lets go of it in 3
    /// frames, as fast as the reflection reaches the block's new places, and the reflection's light-weighted middle stays
    /// close to the block's. At roughness 0.38 it lags the block by 0.46 frames. When every pixel forgets its hold, the
    /// trailing edge falls back to its long history and the lag reads 0.74 frames.
    /// </summary>
    [Fact]
    public void AHeldReflectionLetsGoOfTheMovingBlocksOldPlacesWithinItsHold()
    {
        float lag = ReflectionLag(roughness: 97 / 255f, upscaling: false);
        output.WriteLine($"lag {lag:F2} frames at roughness 0.38 with the hold");
        lag.Should()
            .BeLessThanOrEqualTo(HeldLagBound, "the hold lets the trailing edge follow as fast as the leading one");
    }

    /// <summary>The most lag, in frames, of the sliding block's reflection at roughness 0.38 with the hold.</summary>
    private const float HeldLagBound = 0.6f;

    /// <summary>The mean lag, in frames, of the light-weighted middle of the block's reflection behind the block's own middle.</summary>
    private static float ReflectionLag(float roughness, bool upscaling)
    {
        VulkanRenderer renderer = Demo(upscaling);
        try
        {
            RenderSnapshot scene = Dark();
            scene.Instances.Add(Floor(renderer, Mirror(roughness)));
            // The block's own entity gives it an identity apart from the floor's, so the frame history follows its motion.
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                    material: Glow(renderer, new(4, 4, 4)),
                    position: MoverStart,
                    scale: MoverSize,
                    radius: MoverSize.Length() / 2,
                    entity: MoverEntity,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            (int top, int bottom) blockRows = RowsBetween(
                MoverStart.Y + MoverSize.Y / 2,
                MoverStart.Y - MoverSize.Y / 2
            );
            (int top, int bottom) mirrorRows = (RowsBetween(FloorHeight, FloorHeight).top + 2, Height - 1);
            float behind = 0;
            float? lastMiddle = null;
            float travelled = 0;
            for (int frame = 0; frame <= LastMeasuredFrame; frame++)
            {
                Move(scene, MoverStart + new Vector3(MoverStep * frame, 0, 0));
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                if (frame < FirstMeasuredFrame - 1)
                    continue;
                float[] hdr = renderer.ReadHdr();
                float middle = MiddleColumn(hdr, blockRows);
                if (lastMiddle is { } last)
                {
                    travelled += middle - last;
                    behind += middle - MiddleColumn(hdr, mirrorRows);
                }
                lastMiddle = middle;
            }
            // The control: the block stands still at the middle of the measured path until its reflection settles. Its
            // offset is the part of the moving offset that the floor's lobe and the perspective give, not the history.
            Move(scene, MoverStart + new Vector3(MoverStep * (FirstMeasuredFrame + LastMeasuredFrame) / 2, 0, 0));
            for (int frame = 0; frame < SettlingFrames; frame++)
            {
                Move(scene, scene.Instances[1].Position);
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
            }
            float[] still = renderer.ReadHdr();
            float stillOffset = MiddleColumn(still, blockRows) - MiddleColumn(still, mirrorRows);
            int measured = LastMeasuredFrame - FirstMeasuredFrame + 1;
            return (behind / measured - stillOffset) / (travelled / measured);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A glowing block appears 6 m ahead of a still eye over a glossy metal floor, and on the third frame of its life its
    /// reflection holds at least <see cref="AppearedShare"/> of the light that it settles to (#258, criterion 2). A new
    /// instance carries a moved mark (RayScenePass), so the probes' cells that see it hold their histories short at once.
    /// The block does not move, so only that mark tells the history that its light is new.
    /// </summary>
    [Theory]
    [InlineData(97)]
    public void TheReflectionOfABlockThatAppearsOverAGlossyFloorComesWithinTwoFrames(int roughness255)
    {
        float[] shares = AppearedReflectionShares(roughness255 / 255f);
        output.WriteLine(
            $"the first frames hold {string.Join(", ", shares.Select(s => s.ToString("F3")))} of the settled reflection at roughness {roughness255 / 255f:F2}"
        );
        shares[2].Should().BeGreaterThanOrEqualTo(AppearedShare, "a new instance's light is new to the probes");
    }

    /// <summary>
    /// The least share of the settled reflection on the third frame. With the mark, the third frame held 0.72: the history
    /// of 2 frames gives 1 − 1/2³ of the fresh light, and the probes' rays find the new block over their first frames.
    /// Without it, the box alone, which raises the short history at most to twice its level and 0.02 per frame, gave 0.20.
    /// </summary>
    private const float AppearedShare = 0.5f;

    /// <summary>
    /// The shares of the settled light of the floor's reflection on the first 6 frames after the glowing block appears,
    /// above the dark floor's light before it.
    /// </summary>
    private static float[] AppearedReflectionShares(float roughness)
    {
        VulkanRenderer renderer = Demo();
        try
        {
            RenderSnapshot scene = Dark();
            scene.Instances.Add(Floor(renderer, Mirror(roughness)));
            (int top, int bottom) mirrorRows = (RowsBetween(FloorHeight, FloorHeight).top + 2, Height - 1);
            float FloorLight()
            {
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                float[] hdr = renderer.ReadHdr();
                float sum = 0;
                for (int y = mirrorRows.top; y <= mirrorRows.bottom; y++)
                for (int x = 0; x < Width; x++)
                    sum += Luminance(hdr, x, y);
                return sum;
            }
            for (int frame = 0; frame < SettlingFrames; frame++)
                FloorLight();
            float dark = FloorLight();
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                    material: Glow(renderer, new(4, 4, 4)),
                    position: MoverStart with
                    {
                        X = 0,
                    },
                    scale: MoverSize,
                    radius: MoverSize.Length() / 2,
                    entity: MoverEntity,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            float[] first = new float[6];
            for (int frame = 0; frame < first.Length; frame++)
                first[frame] = FloorLight();
            float settled = 0;
            for (int frame = 0; frame < SettlingFrames; frame++)
                settled = FloorLight();
            return [.. first.Select(light => (light - dark) / (settled - dark))];
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>Moves the glowing block, the scene's second instance, to <paramref name="position"/> from where it stood.</summary>
    private static void Move(RenderSnapshot scene, Vector3 position)
    {
        RenderInstance block = scene.Instances[1];
        block.PreviousPosition = block.Position;
        block.Position = position;
        block.PositionInHome = position;
        scene.Instances[1] = block;
    }

    /// <summary>The rows from height <paramref name="upper"/> to height <paramref name="lower"/> at the block's depth, for the level eye at the origin.</summary>
    private static (int top, int bottom) RowsBetween(float upper, float lower) =>
        (
            (int)MathF.Ceiling(Gpu.Project(point: new(0, upper, MoverStart.Z), width: Width, height: Height).Y),
            (int)MathF.Floor(Gpu.Project(point: new(0, lower, MoverStart.Z), width: Width, height: Height).Y)
        );

    /// <summary>The light-weighted mean column of <paramref name="rows"/>.</summary>
    private static float MiddleColumn(float[] hdr, (int top, int bottom) rows)
    {
        float weighted = 0,
            light = 0;
        for (int y = rows.top; y <= rows.bottom; y++)
        for (int x = 0; x < Width; x++)
        {
            float l = Luminance(hdr, x, y);
            weighted += l * x;
            light += l;
        }
        return weighted / light;
    }
}
