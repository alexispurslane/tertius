using System.Numerics;
using Tertius.Testing;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The glossy floor of the boarding scene (#258) under the demo's renderer: the screen tracer's default hand-over, the
/// screen probes and a fixed exposure of 0 stops. A white metal floor shows only its reflection, so its HDR light is the
/// reflection. Three roughness values stand for the three bands of the hand-over: 0.1 traces rays alone, 0.2 blends rays
/// with the probes' reflection, and 0.38, the demo's usual roughness, reads the probes alone. The bound of each measure is
/// the same scene's measure at roughness 0.6, which the probes' reflection gives smooth (#253).
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class GlossyFloorRenderTests(ITestOutputHelper output)
{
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

    // ---------------------------------------------------------------------------------------------------------------
    // The trail of a moving object's reflection.
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>The glowing block's path: 6 m ahead, its foot 30 cm above the floor, from 2 m left of the eye.</summary>
    private static readonly Vector3 MoverStart = new(-2, FloorHeight + 0.55f, -6);

    /// <summary>The block's size: 1 m wide, 50 cm tall and 20 cm deep.</summary>
    private static readonly Vector3 MoverSize = new(1, 0.5f, 0.2f);

    /// <summary>The block's entity: the floor's is 0.</summary>
    private const uint MoverEntity = 2;

    /// <summary>How many still frames settle the reflection of the still block of the control.</summary>
    private const int SettlingFrames = 64;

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
