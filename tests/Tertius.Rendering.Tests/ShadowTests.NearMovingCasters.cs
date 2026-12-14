using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

// A thin caster near the camera, as the pilot's legs over the boarding stair in the Blue Danube's pad cut (#7).
public sealed partial class ShadowTests
{
    /// <summary>
    /// A rod 3 cm thick hangs 0.3 m over the ground, about 2.7 m from the camera, at 30 degrees to the world's axes, and
    /// moves sideways in steps of 1 cm, as a walking leg moves over a stair. Only its shadow is in view. At every step its
    /// shadow is one dark line of even depth: the sun's penumbra 0.3 m from the caster is under 3 mm, a third of a pixel.
    /// On main 24ac4fbe9 the first cascade's texel of 5.85 cm, twice the rod's width, broke the shadow into facets about
    /// 20 output pixels wide that changed from step to step (#7).
    /// </summary>
    [Fact]
    public void AThinCastersShadowNearTheCameraIsAnEvenDarkLineAtEveryStepOfItsMove()
    {
        const int width = 640,
            height = 360;
        VulkanRenderer renderer = Gpu.Headless(width: width, height: height);
        try
        {
            var kit = Kit.Create(renderer);
            float elevation = 50f * MathF.PI / 180f;
            // The sun is up and to the right, so the rod's shadow falls to its left, beside the rod and out of its way.
            var sun = new Vector3(MathF.Cos(elevation), MathF.Sin(elevation), 0f);
            const float ground = -1.5f,
                hang = 0.3f;
            var target = new Vector3(0f, ground, -2.25f);
            Quaternion camera = Gpu.PitchDown(MathF.Atan2(-ground, -target.Z));
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 30f * MathF.PI / 180f);
            // The rod's long axis on the ground, from its shadow's center.
            var along = Vector3.Transform(Vector3.UnitZ, turn);

            for (int step = 0; step < 4; step++)
            {
                Vector3 shadowCenter = target + new Vector3(0.01f * step, 0f, 0f);
                Vector3 rod = shadowCenter + sun * (hang / sun.Y);
                RenderSnapshot snapshot = Gpu.Snapshot(sun);
                snapshot.Camera.Rotation = camera;
                snapshot.Camera.PreviousRotation = camera;
                snapshot.Instances.Add(
                    Gpu.Instance(
                        mesh: kit.Box,
                        material: kit.White,
                        position: new(0f, ground - 0.5f, -4f),
                        scale: new(8f, 1f, 8f),
                        flags: Caster,
                        chainDepth: TestChains.CamerasFrame
                    )
                );
                // Cast only, not seen, so that the image holds the shadow alone.
                snapshot.Instances.Add(
                    RenderInstance.Create(
                        mesh: kit.Box,
                        material: kit.White,
                        position: rod,
                        rotation: turn,
                        scale: new(0.03f, 0.03f, 1.2f),
                        boundingRadius: 0,
                        hemisphere: HemisphereUp.Even,
                        chainDepth: TestChains.CamerasFrame,
                        flags: Caster,
                        entityIndex: 0,
                        part: 0
                    )
                );
                Capture image = Gpu.RenderAndCapture(
                    renderer: renderer,
                    snapshot: snapshot,
                    name: $"near-rod-shadow-{step}"
                );

                // The rows of the middle 60% of the shadow's 1.2 m, each searched 40 pixels to either side of the line.
                Vector2 Pixel(Vector3 p) => Gpu.Project(point: p, cameraRotation: camera, width: width, height: height);
                Vector2 near = Pixel(shadowCenter - 0.36f * along),
                    far = Pixel(shadowCenter + 0.36f * along);
                int first = (int)MathF.Ceiling(MathF.Min(near.Y, far.Y)),
                    last = (int)MathF.Floor(MathF.Max(near.Y, far.Y));
                last.Should().BeGreaterThan(first + 20, "the shadow crosses many rows");
                var depths = new List<float>();
                for (int y = first; y <= last; y++)
                {
                    float t = (y - near.Y) / (far.Y - near.Y);
                    int x = (int)MathF.Round(near.X + t * (far.X - near.X));
                    float darkest = float.MaxValue,
                        lit = 0f;
                    for (int dx = -40; dx <= 40; dx++)
                    {
                        float luma = image.Luma(x + dx, y);
                        darkest = MathF.Min(darkest, luma);
                        lit = MathF.Max(lit, luma);
                    }
                    depths.Add(1f - darkest / lit);
                }

                string seen = string.Join(' ', depths.Select(depth => depth.ToString("F2")));
                depths
                    .Min()
                    .Should()
                    .BeGreaterThan(0.6f, "the rod hides the whole sun over its line at step {0} ({1})", step, seen);
                (depths.Max() - depths.Min())
                    .Should()
                    .BeLessThan(0.1f, "the line is even along its length at step {0} ({1})", step, seen);
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
