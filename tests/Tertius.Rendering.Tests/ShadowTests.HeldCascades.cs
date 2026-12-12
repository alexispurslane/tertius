using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>The sun's far cascades on alternate frames (#282) on the GPU: what a frame draws and what a held layer shows.</summary>
public sealed partial class ShadowTests
{
    [Fact]
    public void AStillViewDrawsThreeOfTheSunsFourCascadesInEveryFrameAfterTheFirst()
    {
        VulkanRenderer renderer = Gpu.Headless(width: 320, height: 180);
        try
        {
            var kit = Kit.Create(renderer);
            int[] drawn = new int[6];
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
                    casterInFrame: new(0, -2, -10)
                );
                drawn[tick - 1] = renderer.LastFrameStats.ShadowCascades;
            }

            drawn.Should().Equal([4, 3, 3, 3, 3, 3], "after the first frame, each frame holds one far cascade");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void TheFrameAfterOneWithoutAShadowMapDrawsAllFourCascades()
    {
        VulkanRenderer renderer = Gpu.Headless(width: 320, height: 180);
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
            snapshot.Instances.Add(caster);
            renderer.Render(snapshot, 1f);
            renderer.Render(snapshot, 1f);
            renderer.LastFrameStats.ShadowCascades.Should().Be(3);

            snapshot.Instances.Clear();
            renderer.Render(snapshot, 1f);
            renderer.LastFrameStats.ShadowCascades.Should().Be(0, "nothing casts a shadow");

            snapshot.Instances.Add(caster);
            renderer.Render(snapshot, 1f);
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
        VulkanRenderer renderer = Gpu.Headless(width: width, height: heightPixels);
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
