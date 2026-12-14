using System.Numerics;
using Tertius.Testing;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

// Research only (#290): dumps the doorway walk's HDR frames for crops and videos. Never merged.
public sealed partial class GlossyFloorRenderTests
{
    [Collection(GpuCollection.Name)]
    public sealed class Dump290
    {
        [Fact]
        public void Dump()
        {
            string? dir = Environment.GetEnvironmentVariable("P290_DUMP");
            if (dir is null)
                return;
            int seed = int.Parse(Environment.GetEnvironmentVariable("P290_SEED") ?? "0");
            int walkFrames = int.Parse(Environment.GetEnvironmentVariable("P290_WALK") ?? "180");
            bool everyFrame = Environment.GetEnvironmentVariable("P290_EVERY") == "1";
            foreach (string r in (Environment.GetEnvironmentVariable("P290_ROUGH") ?? "51,64").Split(','))
            {
                int roughness255 = int.Parse(r);
                string outDir = Path.Combine(dir, $"r{roughness255}");
                Directory.CreateDirectory(outDir);
                VulkanRenderer renderer = Demo(seed);
                try
                {
                    RenderSnapshot scene = DoorwayOverAFloor(renderer, roughness255 / 255f);
                    Vector3 previous = EyeAt(0);
                    for (int frame = 0; frame < walkFrames; frame++)
                    {
                        Place(scene, EyeAt(frame), previous);
                        previous = EyeAt(frame);
                        scene.Time += FrameHistoryTesting.FilmStep;
                        renderer.Render(scene, 1f);
                        if (everyFrame)
                            Write(Path.Combine(outDir, $"f{frame:D4}.raw"), renderer.ReadHdr());
                        if (frame == StreakFrame)
                        {
                            Write(Path.Combine(outDir, "walk.raw"), renderer.ReadHdr());
                            Write(Path.Combine(outDir, "walkslow.raw"), renderer.ReadImage(renderer.ScreenTraceImages.Specular.Slow(0)));
                            if (!everyFrame)
                                break;
                        }
                    }
                    if (!everyFrame)
                    {
                        for (int still = 0; still < StreakStillFrames; still++)
                        {
                            Place(scene, EyeAt(StreakFrame), EyeAt(StreakFrame));
                            scene.Time += FrameHistoryTesting.FilmStep;
                            renderer.Render(scene, 1f);
                        }
                        Write(Path.Combine(outDir, "still.raw"), renderer.ReadHdr());
                        Write(Path.Combine(outDir, "stillslow.raw"), renderer.ReadImage(renderer.ScreenTraceImages.Specular.Slow(0)));
                    }
                }
                finally
                {
                    Gpu.DisposeAndAssertClean(renderer);
                }
            }
        }

        private static void Write(string path, float[] values)
        {
            byte[] bytes = new byte[values.Length * 4];
            Buffer.BlockCopy(src: values, srcOffset: 0, dst: bytes, dstOffset: 0, count: bytes.Length);
            File.WriteAllBytes(path, bytes);
        }
    }
}
