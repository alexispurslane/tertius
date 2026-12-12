using System.Numerics;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The shared reflection rays on the GPU (#255): a glossy floor's reflection of a glowing panel, whose pixels take the
/// rays of their nearest blocks. The camera of <see cref="Gpu.Snapshot"/> stands still, and each frame steps one tick.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ReflectionShareRenderTests
{
    private const int Width = 160,
        Height = 90;

    /// <summary>The blocks across the render size.</summary>
    private const int BlocksWide = (Width + 1) / 2;

    /// <summary>The step of each frame after the first: one tick, which continues the last frame.</summary>
    private const double Tick = 1.0 / 60.0;

    /// <summary>The glow of the panel.</summary>
    private const float PanelGlow = 40;

    /// <summary>The roughness of the glossy floor.</summary>
    private const float Glossy = 0.4f;

    /// <summary>The center of the glowing panel, 0.6 m over the floor, which stands 1 cm out of the wall.</summary>
    private static readonly Vector3 PanelCenter = new(0.8f, FloorHeight + 0.6f, -6.99f);

    /// <summary>
    /// A glossy floor pixel's specular sample takes the mean of every reflection ray that fits it, not one ray alone (#255).
    /// The floor's lobes below the glowing panel meet the panel with some rays and the dark wall with the others, so one
    /// ray's light jumps between the two from frame to frame. The rays of the pixel's nearest blocks fit it on the flat
    /// floor, so its sample varies at most half as much as the light of its block's ray. A sample of one ray varies about
    /// as much as that ray's light: 0.78 of it before #255.
    /// </summary>
    [Fact]
    public void AGlossyFloorsSampleTakesTheRaysThatFitItAndVariesAtMostHalfAsMuchAsOneRay()
    {
        const int frames = 48,
            skipped = 16;
        bool[] floor = FloorBelowPanel();
        (VulkanRenderer renderer, RenderSnapshot scene) = PanelOverFloor(Glossy);
        try
        {
            var samples = new Moments(floor.Length);
            var rays = new Moments(floor.Length);
            for (int frame = 0; frame < frames; frame++)
            {
                scene.Time += Tick;
                renderer.Render(scene, 1f);
                if (frame < skipped)
                    continue;
                float[] sample = renderer.ReadImage(renderer.ScreenTraceImages.Specular.Sample(0));
                float[] light = renderer.ReadImage(renderer.ScreenTraceImages.BlockLight);
                float[] ray = renderer.ReadImage(renderer.ScreenTraceImages.BlockRay);
                for (int pixel = 0; pixel < floor.Length; pixel++)
                {
                    if (!floor[pixel])
                        continue;
                    samples.Add(pixel, Luminance(new(sample[4 * pixel], sample[4 * pixel + 1], sample[4 * pixel + 2])));
                    int block = pixel / Width / 2 * BlocksWide + pixel % Width / 2;
                    bool traced = ((uint)ray[4 * block + 3] & 1u) != 0;
                    rays.Add(
                        pixel,
                        traced ? Luminance(new(light[4 * block], light[4 * block + 1], light[4 * block + 2])) : 0
                    );
                }
            }
            double sampleSpread = samples.RelativeVariance(floor),
                raySpread = rays.RelativeVariance(floor);
            raySpread.Should().BeGreaterThan(0.1, "one ray meets the panel in some frames and the dark wall in others");
            sampleSpread
                .Should()
                .BeLessThan(
                    0.5 * raySpread,
                    $"each pixel takes the rays of its nearest blocks, which fit it ({raySpread})"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>Each pixel's sums of a value and of its square over the frames.</summary>
    private sealed class Moments(int pixels)
    {
        private readonly double[] sums = new double[pixels];
        private readonly double[] squares = new double[pixels];
        private readonly int[] counts = new int[pixels];

        public void Add(int pixel, double value)
        {
            sums[pixel] += value;
            squares[pixel] += value * value;
            counts[pixel]++;
        }

        /// <summary>
        /// The sum over the pixels of <paramref name="mask"/> of each pixel's variance over the frames, divided by the sum
        /// of the squares of their means: the variance as a share of the light, pooled so that a dark pixel weighs little.
        /// </summary>
        public double RelativeVariance(bool[] mask)
        {
            double variance = 0,
                light = 0;
            for (int pixel = 0; pixel < mask.Length; pixel++)
            {
                if (!mask[pixel])
                    continue;
                double mean = sums[pixel] / counts[pixel];
                variance += squares[pixel] / counts[pixel] - mean * mean;
                light += mean * mean;
            }
            return variance / light;
        }
    }

    /// <summary>
    /// No sun and no ambient light, a white wall 7 m ahead with a glowing panel on it, 0.6 m wide and 0.4 m high, and a
    /// white metal floor of <paramref name="roughness"/> 1.5 m below the eye.
    /// </summary>
    private static (VulkanRenderer Renderer, RenderSnapshot Scene) PanelOverFloor(float roughness)
    {
        VulkanRenderer renderer = Gpu.Headless(width: Width, height: Height, screenTrace: RaysToHalf, warmUpFrames: 0);
        RenderSnapshot scene = Dark();
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        scene.Instances.Add(Floor(renderer, Mirror(roughness)));
        scene.Instances.Add(
            Block(
                box: box,
                material: renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, roughness: 1f)),
                center: new(0, 2, -7.5f),
                size: new(30, 7, 1)
            )
        );
        scene.Instances.Add(
            Block(box: box, material: Glow(renderer, new(PanelGlow)), center: PanelCenter, size: new(0.6f, 0.4f, 0.02f))
        );
        return (renderer, scene);
    }

    /// <summary>The floor pixels within 24 px of the panel's mirror image on the screen, row by row from the top.</summary>
    private static bool[] FloorBelowPanel()
    {
        (int x, int y) = MirrorPixel(PanelCenter, Width, Height);
        bool[] floor = new bool[Width * Height];
        for (int row = Height / 2 + 2; row < Height; row++)
        for (int column = 0; column < Width; column++)
            floor[row * Width + column] = Math.Abs(column - x) < 24 && Math.Abs(row - y) < 24;
        floor.Count(pixel => pixel).Should().BeGreaterThan(500);
        return floor;
    }

    private static float Luminance(Vector3 light) => Vector3.Dot(light, new(0.2126f, 0.7152f, 0.0722f));
}
