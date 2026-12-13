using System.Numerics;
using Tertius.Testing;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>The tracer's GPU record encoding and the walk's receiver-card exclusion.</summary>
[Collection(GpuCollection.Name)]
public sealed class ScreenTraceRecordTests
{
    [Fact]
    public void DensityCodesPreserveTheirDensityAndDecodeAZeroDensityAsExactlyZero()
    {
        VulkanRenderer renderer = Gpu.Headless(width: 160, height: 90, screenTrace: RaysToHalf, warmUpFrames: 0);
        try
        {
            var probe = ScreenTraceProbe.On(renderer, "screen_trace_density_probe.comp");
            renderer.Render(Dark(), 1f);

            float[] values = probe.Read();
            for (int index = 0; index < 8; index++)
            {
                if (index < 2)
                {
                    values[4 * index + 2].Should().Be(0, "zero and densities below 2^-100 decode to exactly zero");
                    values[4 * index + 3].Should().Be(1);
                    continue;
                }
                values[4 * index + 2]
                    .Should()
                    .BeApproximately(1, 0.024f, "a half-float logarithm near -100 rounds by at most 1/32 stop");
                int code = (int)values[4 * index] | (int)values[4 * index + 1] << 8;
                double density = new double[] { 0, 1e-35, 1e-30, 0.001, 0.1, 1, 4, 100000 }[index];
                Math.Pow(2, (double)BitConverter.UInt16BitsToHalf((ushort)code))
                    .Should()
                    .BeApproximately(density, 0.024 * density);
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The density, per sr, of the core draw (reflection_core.glsl, #281) toward <paramref name="direction"/>: the visible
    /// normals' density for the draw's view w, over the core's share s of them. w is the view, turned toward the normal
    /// to <see cref="CoreViewCosine"/> where it lies flatter. In GGX's stretched space the core is a cap of
    /// sin²θ' = tan²θc / (α² + tan²θc) about the pole, and s = 2 w'z sin²θ' / (1 + w'z), w' the stretched w.
    /// </summary>
    private static double CoreDensity(GgxLobe lobe, Vector3 normal, Vector3 view, Vector3 direction)
    {
        double alphaSquared = lobe.Alpha * lobe.Alpha;
        double viewCosine = Vector3.Dot(normal, view);
        Vector3 drawView =
            viewCosine >= CoreViewCosine
                ? view
                : (float)Math.Sqrt(1 - CoreViewCosine * CoreViewCosine)
                    * Vector3.Normalize(view - (float)viewCosine * normal)
                    + (float)CoreViewCosine * normal;
        double cosine = Math.Max(Vector3.Dot(normal, drawView), 1e-4);
        var half = Vector3.Normalize(view + direction);
        double stretchedCosine = cosine / Math.Sqrt(alphaSquared * (1 - cosine * cosine) + cosine * cosine);
        double capSine = CoreTanSquared / (alphaSquared + CoreTanSquared);
        double share = 2 * stretchedCosine * capSine / (1 + stretchedCosine);
        return lobe.Distribution(Vector3.Dot(normal, half))
            * Math.Max(Vector3.Dot(drawView, half), 0)
            / (
                2
                * (cosine + Math.Sqrt(alphaSquared + (1 - alphaSquared) * cosine * cosine))
                * share
                * Vector3.Dot(view, half)
            );
    }

    /// <summary>The core's tan²θc (θc = 7.2°) and the least view cosine that the core's draw takes, as reflection_core.glsl has them.</summary>
    private const double CoreTanSquared = 0.0159593,
        CoreViewCosine = 0.1305;

    [Fact]
    public void ABlocksRecordedDensityMatchesItsRecordedDirection()
    {
        const float roughness = 77 / 255f;
        VulkanRenderer renderer = Gpu.Headless(width: Width, height: Height, screenTrace: RaysToHalf, warmUpFrames: 0);
        try
        {
            RenderSnapshot scene = Dark();
            scene.Instances.Add(Floor(renderer, Mirror(roughness)));
            renderer.Render(scene, 1f);

            float[] plan = renderer.ReadImage(renderer.ScreenTraceImages.Plan);
            float[] records = renderer.ReadImage(renderer.ScreenTraceImages.BlockRay);
            float[] normals = renderer.ReadNormals();
            CameraView camera = renderer.LastScene.Camera;
            var lobe = new GgxLobe(roughness);
            int compared = 0;
            for (int y = 260; y < 300; y += 2)
            for (int x = 200; x < 440; x += 2)
            {
                int chosen = Enumerable
                    .Range(0, 4)
                    .First(corner => ((int)plan[(y + corner / 2) * Width + x + corner % 2] & 1) == 0);
                int pixel = (y + chosen / 2) * Width + x + chosen % 2;
                int record = 4 * (y / 2 * ((Width + 1) / 2) + x / 2);
                Vector3 normal = OctahedralNormal.Decode(new(normals[4 * pixel], normals[4 * pixel + 1]));
                Vector3 direction = OctahedralNormal.Decode(
                    new(records[record] * (2 / 65535f) - 1, records[record + 1] * (2 / 65535f) - 1)
                );
                Vector3 view = -Vector3.Normalize(
                    camera.ViewRayThrough(new(x + chosen % 2 + 0.5f, y + chosen / 2 + 0.5f))
                );
                double expected = CoreDensity(lobe: lobe, normal: normal, view: view, direction: direction);
                int code = (int)records[record + 2];
                double decoded = Math.Pow(2, (double)BitConverter.UInt16BitsToHalf((ushort)code));
                decoded.Should().BeApproximately(expected, Math.Max(expected * 0.012, 1e-6));
                compared++;
            }
            compared.Should().Be(2400);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
