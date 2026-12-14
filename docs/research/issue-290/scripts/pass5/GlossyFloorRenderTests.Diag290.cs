using System.Numerics;
using Tertius.Testing;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

// Research only (#290): the reflection's place split in the streak's band over walk frames 60 to 79, and the band's
// slow length, slow and fast light and short-history noise at frame 79, at the five far-apart seeds. Never merged.
public sealed partial class GlossyFloorRenderTests
{
    [Collection(GpuCollection.Name)]
    public sealed class Diag290
    {
        private const int SplitFrom = 60;
        private const int BandHalf = 5;

        [Fact]
        public void Diagnose()
        {
            string? report = Environment.GetEnvironmentVariable("P290_DIAG");
            if (report is null)
                return;
            bool placeRecord = Environment.GetEnvironmentVariable("P290_RECORD") == "1";
            using StreamWriter writer = new(report, append: true);
            foreach (int roughness255 in new[] { 51, 64 })
            foreach (int seed in NoisePhases.Seeds)
            {
                (PathTracedStreak pathTrace, _) = StreakTruthOf(roughness255);
                VulkanRenderer renderer = Demo(seed);
                try
                {
                    // Place codes, see diagedit.py: counts by base 0 to 4, stored-hit, sameHit-fail and no-history flags.
                    double[] bases = new double[5];
                    double stored = 0, hitFail = 0, none = 0, shareSum = 0, total = 0;
                    double jumps = 0, jumpPixels = 0;
                    RenderSnapshot scene = DoorwayOverAFloor(renderer, roughness255 / 255f);
                    Vector3 previous = EyeAt(0);
                    for (int frame = 0; frame <= StreakFrame; frame++)
                    {
                        Place(scene, EyeAt(frame), previous);
                        previous = EyeAt(frame);
                        scene.Time += FrameHistoryTesting.FilmStep;
                        renderer.Render(scene, 1f);
                        if (frame < SplitFrom || !placeRecord)
                            continue;
                        int parity = (int)((renderer.DrawnFrames - 1) & 1);
                        float[] noise = renderer.ReadImage(renderer.ScreenTraceImages.Specular.NoiseHistory(0, parity)!);
                        foreach (float side in LampSides)
                        {
                            Vector2 front = Gpu.Project(point: DoorFoot + new Vector3(side, -0.075f, 0.075f) - EyeAt(frame),
                                cameraRotation: WalkerLook, width: Width, height: Height);
                            Vector2 top = Gpu.Project(point: DoorFoot + new Vector3(side, -0.15f, 0.075f) - EyeAt(frame),
                                cameraRotation: WalkerLook, width: Width, height: Height);
                            int middle = (int)MathF.Round(front.X);
                            int bandTop = (int)MathF.Round(top.Y) + BandFirstRow;
                            for (int y = bandTop; y < bandTop + BandRows; y++)
                            for (int x = middle - BandHalf; x <= middle + BandHalf; x++)
                            {
                                if (!ShowsFloor(x, y, frame))
                                    continue;
                                if (frame == StreakFrame && ShowsFloor(x + 1, y, frame) && ShowsFloor(x, y + 1, frame))
                                {
                                    float d = noise[4 * (y * Width + x) + 2], dx = noise[4 * (y * Width + x + 1) + 2], dy = noise[4 * ((y + 1) * Width + x) + 2];
                                    bool jump = MathF.Abs(d - dx) > 0.5f * MathF.Max(d, dx) || MathF.Abs(d - dy) > 0.5f * MathF.Max(d, dy);
                                    jumps += jump ? 1 : 0;
                                    jumpPixels++;
                                }
                                float code = noise[4 * (y * Width + x) + 3];
                                if (code < 0)
                                    continue;
                                if (code >= 100) { none++; code -= 100; }
                                if (code >= 20) { hitFail++; code -= 20; }
                                if (code >= 10) { stored++; code -= 10; }
                                int b = Math.Min((int)MathF.Floor(code), 4);
                                bases[b]++;
                                if (b == 4)
                                    shareSum += code - 4;
                                total++;
                            }
                        }
                    }
                    float[,] walked = LuminanceOf(renderer.ReadHdr());
                    Streak[] streaks = StreaksOf(walked);
                    int last = (int)((renderer.DrawnFrames - 1) & 1);
                    float[] slow = renderer.ReadImage(renderer.ScreenTraceImages.Specular.Slow(0));
                    float[] fast = renderer.ReadImage(renderer.ScreenTraceImages.Specular.Fast(0, last));
                    float[] sample = renderer.ReadImage(renderer.ScreenTraceImages.Specular.Sample(0));
                    double length = 0, slowLight = 0, fastLight = 0, fastNoise = 0, sampleLight = 0, count = 0;
                    foreach (Streak streak in streaks)
                        for (int y = streak.BandTop; y < streak.BandTop + BandRows; y++)
                        for (int x = streak.Column - StillBandHalfWidth; x <= streak.Column + StillBandHalfWidth; x++)
                        {
                            int i = 4 * (y * Width + x);
                            length += slow[i + 3];
                            slowLight += Lum(slow, i);
                            fastLight += Lum(fast, i);
                            fastNoise += Math.Sqrt(Math.Max(fast[i + 3], 0) / 7.0);
                            if (float.IsFinite(sample[i]))
                                sampleLight += Lum(sample, i);
                            count++;
                        }
                    string split = total > 0
                        ? $" split60-79 n={total} nosample={bases[0] / total:F3} nottried={bases[1] / total:F3} reflnone={bases[2] / total:F3} surfnone={bases[3] / total:F3} both={bases[4] / total:F3} reflshare={(bases[4] > 0 ? shareSum / bases[4] : 0):F3} stored={stored / total:F3} hitfail={hitFail / total:F3} nohistory={none / total:F3} hitjump79={(jumpPixels > 0 ? jumps / jumpPixels : 0):F3}"
                        : "";
                    writer.WriteLine(
                        $"r{roughness255} seed {seed}: peak {streaks.Average(s => s.Peak) / pathTrace.Peak:F3} glow {LagGlowOf(walked) / pathTrace.Glow:F2} f79band length {length / count:F1} slow {slowLight / count:F4} fast {fastLight / count:F4} sample {sampleLight / count:F4} shortsd {fastNoise / count:F3}{split}"
                    );
                    writer.Flush();
                }
                finally
                {
                    Gpu.DisposeAndAssertClean(renderer);
                }
            }
        }

        private static double Lum(float[] rgba, int i) => 0.2126 * rgba[i] + 0.7152 * rgba[i + 1] + 0.0722 * rgba[i + 2];
    }
}
