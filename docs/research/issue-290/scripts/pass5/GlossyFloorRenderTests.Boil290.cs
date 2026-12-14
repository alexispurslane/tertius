using System.Globalization;
using Tertius.Testing;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

// Research only (#290): dumps the luminance of the doorway walk's frames 30 to 56 and of 180 still frames at frame 56's
// pose, for the doorway foot's boil against each pixel's own mean over seed-distinct frames. Never merged.
public sealed partial class GlossyFloorRenderTests
{
    [Collection(GpuCollection.Name)]
    public sealed class Boil290
    {
        private const int FirstWalk = 30;
        private const int Pose = 56;
        private static readonly int StillFrames = int.Parse(Environment.GetEnvironmentVariable("P290_STILLS") ?? "180", CultureInfo.InvariantCulture);

        [Fact]
        public void Dump()
        {
            string? dir = Environment.GetEnvironmentVariable("P290_BOIL");
            if (dir is null)
                return;
            int seed = int.Parse(Environment.GetEnvironmentVariable("P290_SEED") ?? "0", CultureInfo.InvariantCulture);
            foreach (string r in (Environment.GetEnvironmentVariable("P290_ROUGH") ?? "51,64,77").Split(','))
            {
                int roughness255 = int.Parse(r, CultureInfo.InvariantCulture);
                string outDir = Path.Combine(dir, $"r{roughness255}", $"s{seed}");
                Directory.CreateDirectory(outDir);
                using (StreamWriter meta = new(Path.Combine(dir, $"r{roughness255}", "meta.txt")))
                    for (int frame = 0; frame <= Pose; frame++)
                        meta.WriteLine(
                            string.Create(
                                CultureInfo.InvariantCulture,
                                $"{frame} {DoorwayColumn(-1.2f, frame)} {DoorwayColumn(1.2f, frame)} {FloorRows(frame).Top}"
                            )
                        );
                VulkanRenderer renderer = Demo(seed);
                try
                {
                    RenderSnapshot scene = DoorwayOverAFloor(renderer, roughness255 / 255f);
                    var previous = EyeAt(0);
                    for (int frame = 0; frame <= Pose; frame++)
                    {
                        Place(scene, EyeAt(frame), previous);
                        previous = EyeAt(frame);
                        scene.Time += FrameHistoryTesting.FilmStep;
                        renderer.Render(scene, 1f);
                        if (frame >= FirstWalk)
                            Write(Path.Combine(outDir, $"w{frame:D4}.raw"), LuminanceOf(renderer.ReadHdr()));
                    }
                    for (int still = 0; still < StillFrames; still++)
                    {
                        Place(scene, EyeAt(Pose), EyeAt(Pose));
                        scene.Time += FrameHistoryTesting.FilmStep;
                        renderer.Render(scene, 1f);
                        Write(Path.Combine(outDir, $"s{still:D4}.raw"), LuminanceOf(renderer.ReadHdr()));
                    }
                }
                finally
                {
                    Gpu.DisposeAndAssertClean(renderer);
                }
            }
        }

        private static void Write(string path, float[,] values)
        {
            byte[] bytes = new byte[values.Length * 4];
            Buffer.BlockCopy(src: values, srcOffset: 0, dst: bytes, dstOffset: 0, count: bytes.Length);
            File.WriteAllBytes(path, bytes);
        }
    }
}
