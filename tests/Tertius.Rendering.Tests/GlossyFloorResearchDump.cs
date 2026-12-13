using System.Numerics;
using Tertius.Testing;
using static Tertius.Rendering.Tests.ReflectionTesting;
using System.Runtime.InteropServices;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Research dump for #268/#281 (not a test of behavior): the doorway walk of <see cref="DoorwayOverAFloor"/> at chosen
/// roughnesses and poses, with the scene dump that the CPU path tracer (pt268/pt.cpp) reads. Environment:
/// P268_DUMP (output root, required), P268_ROUGHNESS255 (comma list of roughness × 255, default "26,51"),
/// P268_FRAME (the walk frame whose pose is dumped, default 100), P268_SETTLE (still frames, default 256),
/// P268_SCENE (1 to write the path tracer's scene dump, default 1).
/// Per roughness r it writes, under P268_DUMP/r{r}: walk.raw (HDR of the walked frame), walkslow.raw (the specular slow
/// history then), still.raw (HDR after the still frames), stillslow.raw, raymean.raw (the plain mean of
/// ScreenTraceImages.Specular.Sample(0) over the still frames from 4 on), hdrmean.raw (the plain mean of the HDR over the
/// same frames), sizes.txt, and the pt dump in scene/.
/// All images are RGBA float32, rows from the top.
/// </summary>
public sealed partial class GlossyFloorRenderTests
{
    [Fact]
    public void Probe268PathTraceDump()
    {
        string? root = Environment.GetEnvironmentVariable("P268_DUMP");
        if (root is null)
            return;
        int[] roughnesses = (Environment.GetEnvironmentVariable("P268_ROUGHNESS255") ?? "26,51").Split(',').Select(int.Parse).ToArray();
        int poseFrame = int.Parse(Environment.GetEnvironmentVariable("P268_FRAME") ?? "100");
        int settle = int.Parse(Environment.GetEnvironmentVariable("P268_SETTLE") ?? "256");
        bool sceneDump = (Environment.GetEnvironmentVariable("P268_SCENE") ?? "1") == "1";
        // P284: P268_FRAMES=lo,hi writes the HDR of every walk frame in [lo, hi] as f<frame>.raw; P268_SCENEFRAMES=lo,hi,step
        // writes the scene dump of those walk frames into scene/.
        int[] frames = (Environment.GetEnvironmentVariable("P268_FRAMES") ?? "-1,-2").Split(',').Select(int.Parse).ToArray();
        int[] sceneFrames = (Environment.GetEnvironmentVariable("P268_SCENEFRAMES") ?? "-1,-2,1").Split(',').Select(int.Parse).ToArray();
        foreach (int r255 in roughnesses)
        {
            string dir = Path.Combine(root, $"r{r255}");
            Directory.CreateDirectory(dir);
            void Write(string name, float[] data) =>
                File.WriteAllBytes(Path.Combine(dir, name), MemoryMarshal.AsBytes(data.AsSpan()).ToArray());
            var sizes = new List<string>();
            VulkanRenderer renderer = Demo();
            try
            {
                RenderSnapshot scene = DoorwayOverAFloor(renderer, r255 / 255f);
                Vector3 previous = EyeAt(0);
                int preroll = int.Parse(Environment.GetEnvironmentVariable("P268_PREROLL") ?? "0");
                for (int i = 0; i < preroll; i++)
                {
                    Place(scene, EyeAt(0), EyeAt(0));
                    scene.Time += FrameHistoryTesting.FilmStep;
                    renderer.Render(scene, 1f);
                }
                for (int frame = 0; frame <= poseFrame; frame++)
                {
                    Place(scene, EyeAt(frame), previous);
                    previous = EyeAt(frame);
                    scene.Time += FrameHistoryTesting.FilmStep;
                    renderer.Render(scene, 1f);
                    if (frame >= frames[0] && frame <= frames[1])
                        Write($"f{frame:D3}.raw", renderer.ReadHdr());
                    if (frame >= sceneFrames[0] && frame <= sceneFrames[1] && (frame - sceneFrames[0]) % sceneFrames[2] == 0)
                    {
                        string framesDir = Path.Combine(dir, "scene");
                        Directory.CreateDirectory(framesDir);
                        renderer.DumpResearch(framesDir, frame, scene: true);
                    }
                }
                float[] walk = renderer.ReadHdr();
                Write("walk.raw", walk);
                float[] walkSlow = renderer.ReadImage(renderer.ScreenTraceImages.Specular.Slow(0));
                Write("walkslow.raw", walkSlow);
                sizes.Add($"walk {walk.Length / 4} walkslow {walkSlow.Length / 4}");
                float[]? mean = null;
                float[]? hdrMean = null;
                for (int still = 0; still < settle; still++)
                {
                    Place(scene, EyeAt(poseFrame), EyeAt(poseFrame));
                    scene.Time += FrameHistoryTesting.FilmStep;
                    renderer.Render(scene, 1f);
                    if (still < 4)
                        continue;
                    float[] hdr = renderer.ReadHdr();
                    hdrMean ??= new float[hdr.Length];
                    for (int i = 0; i < hdr.Length; i++)
                        hdrMean[i] += float.IsFinite(hdr[i]) ? hdr[i] / (settle - 4) : 0;
                    float[] sample = renderer.ReadImage(renderer.ScreenTraceImages.Specular.Sample(0));
                    mean ??= new float[sample.Length];
                    for (int i = 0; i < sample.Length; i++)
                        mean[i] += float.IsFinite(sample[i]) ? sample[i] / (settle - 4) : 0;
                }
                float[] stillHdr = renderer.ReadHdr();
                Write("still.raw", stillHdr);
                float[] stillSlow = renderer.ReadImage(renderer.ScreenTraceImages.Specular.Slow(0));
                Write("stillslow.raw", stillSlow);
                Write("raymean.raw", mean!);
                Write("hdrmean.raw", hdrMean!);
                sizes.Add($"still {stillHdr.Length / 4} stillslow {stillSlow.Length / 4} raymean {mean!.Length / 4}");
                sizes.Add($"width {Width} height {Height} roughness255 {r255} frame {poseFrame} settle {settle}");
                sizes.Add($"eye {EyeAt(poseFrame)}");
                File.WriteAllLines(Path.Combine(dir, "sizes.txt"), sizes);
                if (sceneDump)
                {
                    string sceneDir = Path.Combine(dir, "scene");
                    Directory.CreateDirectory(sceneDir);
                    renderer.DumpResearch(sceneDir, poseFrame, scene: true);
                }
            }
            finally
            {
                // The scene dump reads G-buffer images without the transfer usage, which the validation layers report: no clean check.
                renderer.Dispose();
            }
        }
    }
}
