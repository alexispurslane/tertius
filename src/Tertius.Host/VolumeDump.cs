// Research readout (#191 floor line): writes the frame's scene data and light terms after chosen shown frames.
using System.Runtime.InteropServices;
using Tertius.Rendering;

namespace Tertius.Host;

internal static class VolumeDump
{
    internal static void After(VulkanRenderer renderer, int frame)
    {
        string? dir = Environment.GetEnvironmentVariable("TERTIUS_DUMP_VOLUME");
        string? raw = Environment.GetEnvironmentVariable("TERTIUS_DUMP_RAW_FRAMES");
        if (dir is null || raw is null || !raw.Split(',').Select(int.Parse).Contains(frame))
            return;
        Directory.CreateDirectory(dir);
        renderer.DumpResearch(dir, frame, Environment.GetEnvironmentVariable("TERTIUS_DUMP_SCENE") == "1");
    }
}
