using System.Numerics;
using Tertius.Testing;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

// Research for #304's clip check: counts of packed probe words at SharedExponentMax, and the doorway lamps' HDR.
internal static class R304
{
    internal static string? Out => Environment.GetEnvironmentVariable("R304_OUT");

    internal static void Log(string name, VulkanRenderer renderer)
    {
        if (Out is not string dir)
            return;
        Directory.CreateDirectory(dir);
        int[] counts = renderer.ResearchCountTopWords();
        (float stops, _) = renderer.ReadExposureStops();
        File.AppendAllText(Path.Combine(dir, name + ".txt"), string.Join(' ', counts) + $" {stops}\n");
    }

    internal static void Raw(string name, float[] values)
    {
        if (Out is not string dir)
            return;
        byte[] bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(values.AsSpan()).ToArray();
        File.WriteAllBytes(Path.Combine(dir, name), bytes);
    }
}

public sealed partial class GlossyFloorRenderTests
{
    [Theory]
    [InlineData(26)]
    [InlineData(51)]
    [InlineData(97)]
    public void Research304DoorwayClip(int roughness255)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: Environment.GetEnvironmentVariable("R304_STOPS") is string s ? new FixedExposure(float.Parse(s)) : AutoExposure.Default,
            screenTrace: ScreenTrace.Default,
            screenProbes: true,
            upscaling: new NoUpscaling()
        );
        try
        {
            RenderSnapshot scene = DoorwayOverAFloor(renderer, roughness255 / 255f);
            string name = $"door-r{roughness255}";
            Vector3 previous = EyeAt(0);
            for (int frame = 0; frame <= SharpnessFrame; frame++)
            {
                Place(scene, EyeAt(frame), previous);
                previous = EyeAt(frame);
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                R304.Log(name + "-walk", renderer);
            }
            R304.Raw(name + "-walk.raw", renderer.ReadHdr());
            R304.Raw(name + "-still.raw", R304StillMean(renderer, scene, name));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static float[] R304StillMean(VulkanRenderer renderer, RenderSnapshot scene, string name)
    {
        float[]? sum = null;
        for (int still = 0; still < SharpnessStillFrames; still++)
        {
            Place(scene, EyeAt(SharpnessFrame), EyeAt(SharpnessFrame));
            scene.Time += FrameHistoryTesting.FilmStep;
            renderer.Render(scene, 1f);
            R304.Log(name + "-still", renderer);
            if (still < 4)
                continue;
            float[] hdr = renderer.ReadHdr();
            sum ??= new float[hdr.Length];
            for (int i = 0; i < hdr.Length; i++)
                sum[i] += hdr[i] / (SharpnessStillFrames - 4);
        }
        return sum!;
    }

    [Fact]
    public void Research304LampWindows()
    {
        byte[] mask = new byte[Width * Height];
        for (int lamp = 0; lamp < LampSides.Length; lamp++)
        {
            int middle = (int)MathF.Round(SharpnessPixelOf(DoorFoot + new Vector3(LampSides[lamp], -0.075f, 0.075f)).X);
            for (int y = LampTop; y <= LampBottom; y++)
            for (int x = middle - LampHalfWidth; x <= middle + LampHalfWidth; x++)
                if (ShowsFloor(x, y))
                    mask[y * Width + x] = (byte)(lamp + 1);
        }
        Directory.CreateDirectory(R304.Out!);
        File.WriteAllBytes(Path.Combine(R304.Out!, "lamp-windows.u8"), mask);
    }
}
