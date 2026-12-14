using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The sun's far cascades on alternate frames (#282) on the GPU: what a frame draws and what a held layer shows. Every
/// renderer here draws the cascades, with the ray shadows off (#325).
/// </summary>
public sealed partial class ShadowTests
{
    /// <summary>One frame of a game at 60 Hz, in s: the step of a draw that continues the one before.</summary>
    private const double FrameStep = 1.0 / 60;

    /// <summary>
    /// The far cascades that the renderer drew in each of <paramref name="cutsOfTick"/>'s ticks, from tick 1, by a camera
    /// that stands still while the game runs, with a caster in view.
    /// </summary>
    private static int[] CascadesDrawn(params long[] cutsOfTick)
    {
        VulkanRenderer renderer = Gpu.Headless(rayShadows: false, width: 320, height: 180);
        try
        {
            var kit = Kit.Create(renderer);
            int[] drawn = new int[cutsOfTick.Length];
            for (int tick = 1; tick <= drawn.Length; tick++)
            {
                RenderTick(
                    renderer: renderer,
                    kit: kit,
                    tick: tick,
                    frameId: 1,
                    eye: Double3.Zero,
                    previousEye: Double3.Zero,
                    rotation: Quaternion.Identity,
                    alpha: 1f,
                    casterInFrame: new(0, -2, -10),
                    time: tick * FrameStep,
                    cuts: cutsOfTick[tick - 1]
                );
                drawn[tick - 1] = renderer.LastFrameStats.ShadowCascades;
            }

            return drawn;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void AStandingCameraDrawsThreeOfTheSunsFourCascadesInEveryFrameAfterTheFirst() =>
        CascadesDrawn(0, 0, 0, 0, 0, 0)
            .Should()
            .Equal([4, 3, 3, 3, 3, 3], "after the first frame, each frame holds one far cascade");

    [Fact]
    public void AFrameKeepsTheMapsWhenItsOnlyCasterIsInAHeldCascade()
    {
        // The box is 1 km ahead, so only the fourth cascade takes it. The frame that holds that cascade draws no caster,
        // and its held layer still shadows with the box, so the maps stay and count it.
        VulkanRenderer renderer = Gpu.Headless(rayShadows: false, width: 320, height: 180);
        try
        {
            var kit = Kit.Create(renderer);
            var stats = new List<RenderStats>();
            for (int tick = 1; tick <= 3; tick++)
            {
                PreparedScene scene = RenderTick(
                    renderer: renderer,
                    kit: kit,
                    tick: tick,
                    frameId: 1,
                    eye: Double3.Zero,
                    previousEye: Double3.Zero,
                    rotation: Quaternion.Identity,
                    alpha: 1f,
                    casterInFrame: new(0, -2, -1_000),
                    time: tick * FrameStep
                );
                (ShadowPass.CascadeMask(scene, scene.PlacedSpan[0]) & 0xF)
                    .Should()
                    .Be(1 << 3, "only cascade 3 takes it");
                stats.Add(renderer.LastFrameStats);
            }

            stats.Select(s => s.ShadowCascades).Should().Equal([4, 3, 3]);
            stats.Select(s => s.ShadowCasters).Should().Equal([1, 1, 1], "every frame keeps the maps with the box");
            stats
                .Select(s => s.ShadowInstances)
                .Should()
                .Equal([1, 0, 1], "tick 2 holds cascade 3 and draws no caster, tick 3 draws it again");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void ACameraCutDrawsAllFourCascades() =>
        CascadesDrawn(0, 0, 1, 1)
            .Should()
            .Equal([4, 3, 4, 3], "a cut resets every history, and the frame after it continues the cut");

    [Fact]
    public void EveryDrawOfAHeadlessStillDrawsAllFourCascades()
    {
        // A still's first draw resets every history (FrameHistory.PendingFrame.Reset), so a test that draws one scene
        // after another at a fixed time sees each scene alone.
        VulkanRenderer renderer = Gpu.Headless(rayShadows: false, width: 320, height: 180);
        try
        {
            var kit = Kit.Create(renderer);
            for (int tick = 1; tick <= 3; tick++)
            {
                RenderTick(
                    renderer: renderer,
                    kit: kit,
                    tick: tick,
                    frameId: 1,
                    eye: Double3.Zero,
                    previousEye: Double3.Zero,
                    rotation: Quaternion.Identity,
                    alpha: 1f,
                    casterInFrame: new(0, -2, -10)
                );
                renderer.LastFrameStats.ShadowCascades.Should().Be(4, "tick {0} is a still", tick);
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void TheFrameAfterOneWithoutAShadowMapDrawsAllFourCascades()
    {
        VulkanRenderer renderer = Gpu.Headless(rayShadows: false, width: 320, height: 180);
        try
        {
            var kit = Kit.Create(renderer);
            RenderSnapshot snapshot = Gpu.Snapshot(new(0.4f, 0.8f, -0.3f));
            RenderInstance caster = Gpu.Instance(
                mesh: kit.Box,
                material: kit.White,
                position: new(0, -2, -10),
                scale: Vector3.One,
                flags: Caster,
                chainDepth: TestChains.CamerasFrame
            );
            void Render()
            {
                snapshot.Time += FrameStep;
                renderer.Render(snapshot, 1f);
            }

            snapshot.Instances.Add(caster);
            Render();
            Render();
            renderer.LastFrameStats.ShadowCascades.Should().Be(3);

            snapshot.Instances.Clear();
            Render();
            renderer.LastFrameStats.ShadowCascades.Should().Be(0, "nothing casts a shadow");

            snapshot.Instances.Add(caster);
            Render();
            renderer
                .LastFrameStats.ShadowCascades.Should()
                .Be(4, "the frame before drew no layer that this one could hold");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A box on the ground below a camera that looks straight down from <paramref name="height"/> meters, so that the
    /// ground lies in the second cascade (180 m) or the third (600 m). The box crosses the view by more than its shadow's
    /// width each frame, so the shadows of two frames do not overlap. The shadow on the ground must be where this frame
    /// or the frame before puts it, never where an older frame put it.
    /// </summary>
    [Theory]
    [InlineData(180f)]
    [InlineData(600f)]
    public void AFarMovingCastersShadowLagsItByAtMostOneFrame(float height)
    {
        const int width = 320,
            heightPixels = 180;
        VulkanRenderer renderer = Gpu.Headless(rayShadows: false, width: width, height: heightPixels);
        try
        {
            var kit = Kit.Create(renderer);
            // The sun stands 45° up toward +X, so a box's shadow falls toward −X, as long as the box is tall.
            var sun = Vector3.Normalize(new Vector3(1f, 1f, 0f));
            Quaternion down = Gpu.PitchDown(MathF.PI / 2);
            float ground = -height;
            float side = height / 18f;
            float step = 2.5f * side;
            Vector3 Box(int tick) => new(step * (tick - 4), ground + side / 2, 0f);
            Vector3 Shadow(int tick) =>
                ShadowOnGround(Box(tick) + new Vector3(0, side / 2, 0), sun, ground) - new Vector3(0.3f * side, 0, 0);
            Vector2 Pixel(Vector3 p) => Gpu.Project(point: p, cameraRotation: down, width: width, height: heightPixels);
            int lagging = 0;
            for (int tick = 1; tick <= 7; tick++)
            {
                RenderSnapshot snapshot = Gpu.Snapshot(sun);
                snapshot.Time = tick * FrameStep;
                snapshot.Camera.Rotation = down;
                snapshot.Camera.PreviousRotation = down;
                snapshot.Instances.Add(
                    Gpu.Instance(
                        mesh: kit.Plane,
                        material: kit.Ground,
                        position: new(0, ground, 0),
                        scale: new(4 * height, 1, 4 * height),
                        chainDepth: TestChains.CamerasFrame
                    )
                );
                snapshot.Instances.Add(
                    Gpu.Instance(
                        mesh: kit.Box,
                        material: kit.White,
                        position: Box(tick),
                        scale: new(side),
                        flags: Caster,
                        chainDepth: TestChains.CamerasFrame
                    )
                );
                Capture image = Gpu.RenderAndCapture(
                    renderer: renderer,
                    snapshot: snapshot,
                    name: $"held-lag-{height}-{tick}"
                );
                if (tick >= 2)
                    renderer
                        .LastFrameStats.ShadowCascades.Should()
                        .Be(3, "tick {0} continues the tick before, so it holds a far cascade", tick);
                if (tick < 3)
                    continue;
                float lit = image.MeanLuma(Pixel(new(Shadow(tick).X, ground, side * 3)), 1);
                float now = image.MeanLuma(Pixel(Shadow(tick)), 1);
                float before = image.MeanLuma(Pixel(Shadow(tick - 1)), 1);
                float older = image.MeanLuma(Pixel(Shadow(tick - 2)), 1);
                lit.Should().BeGreaterThan(0.2f, "tick {0}: the ground beside the shadows is in the sun", tick);
                MathF
                    .Min(now, before)
                    .Should()
                    .BeLessThan(
                        0.5f * lit,
                        "tick {0}: the shadow falls where this frame or the one before puts it",
                        tick
                    );
                older
                    .Should()
                    .BeGreaterThan(0.8f * lit, "tick {0}: no shadow stays where the frame before last put it", tick);
                if (now > 0.8f * lit)
                    lagging++;
            }

            lagging.Should().BeLessThanOrEqualTo(3, "a far cascade is held on every other frame at most");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
