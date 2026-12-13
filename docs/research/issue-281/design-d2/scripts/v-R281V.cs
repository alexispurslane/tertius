using System.Security.Cryptography;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

// Research for #281 D2's VGPR cut of the integrate: a SHA-256 of every frame's HDR image on the doorway walk and the
// still, so that two builds can be compared to the bit.
public sealed partial class GlossyFloorRenderTests
{
    [Theory]
    [InlineData(51)]
    [InlineData(97)]
    public void Research281VHashes(int roughness255)
    {
        string dir = Environment.GetEnvironmentVariable("R281V_OUT")!;
        Directory.CreateDirectory(dir);
        VulkanRenderer renderer = Demo();
        try
        {
            RenderSnapshot scene = DoorwayOverAFloor(renderer, roughness255 / 255f);
            var lines = new List<string>();
            void Log(string pose, int frame)
            {
                float[] hdr = renderer.ReadHdr();
                byte[] bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(hdr.AsSpan()).ToArray();
                lines.Add($"{pose} {frame} {Convert.ToHexString(SHA256.HashData(bytes))}");
            }
            var previous = EyeAt(0);
            for (int frame = 0; frame <= SharpnessFrame; frame++)
            {
                Place(scene, EyeAt(frame), previous);
                previous = EyeAt(frame);
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                Log("walk", frame);
            }
            for (int still = 0; still < SharpnessStillFrames; still++)
            {
                Place(scene, EyeAt(SharpnessFrame), EyeAt(SharpnessFrame));
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                Log("still", still);
            }
            File.WriteAllLines(Path.Combine(dir, $"r{roughness255}.txt"), lines);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
