using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

// Research for #281 D2's check of the stored read X: per frame of the doorway walk and still, #304's top word counts
// and the non-finite floats of the probes' records and of the HDR; and the still's mean HDR.
public sealed partial class GlossyFloorRenderTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    [InlineData(26)]
    [InlineData(51)]
    public void Research281XCheck(int roughness255)
    {
        string dir = Environment.GetEnvironmentVariable("R281X_OUT")!;
        Directory.CreateDirectory(dir);
        int preroll = int.Parse(Environment.GetEnvironmentVariable("P300_PREROLL") ?? "0");
        VulkanRenderer renderer = Demo();
        try
        {
            RenderSnapshot scene = DoorwayOverAFloor(renderer, roughness255 / 255f);
            string name = Path.Combine(dir, $"r{roughness255}-p{preroll}");
            for (int i = 0; i < preroll; i++)
            {
                Place(scene, EyeAt(0), EyeAt(0));
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
            }
            var lines = new List<string>();
            void Log(string pose)
            {
                float[] hdr = renderer.ReadHdr();
                int bad = hdr.Count(v => !float.IsFinite(v));
                lines.Add($"{pose} {string.Join(' ', renderer.ResearchCountTopWords())} {string.Join(' ', renderer.ResearchCountNonFinite())} {bad}");
            }
            Vector3 previous = EyeAt(0);
            for (int frame = 0; frame <= SharpnessFrame; frame++)
            {
                Place(scene, EyeAt(frame), previous);
                previous = EyeAt(frame);
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                Log("walk");
            }
            float[]? sum = null;
            for (int still = 0; still < SharpnessStillFrames; still++)
            {
                Place(scene, EyeAt(SharpnessFrame), EyeAt(SharpnessFrame));
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                Log("still");
                if (still < 4)
                    continue;
                float[] hdr = renderer.ReadHdr();
                sum ??= new float[hdr.Length];
                for (int i = 0; i < hdr.Length; i++)
                    sum[i] += hdr[i] / (SharpnessStillFrames - 4);
            }
            File.WriteAllLines(name + ".txt", lines);
            File.WriteAllBytes(name + "-still.raw", System.Runtime.InteropServices.MemoryMarshal.AsBytes(sum!.AsSpan()).ToArray());
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
