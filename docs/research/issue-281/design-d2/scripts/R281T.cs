using System.Numerics;
using Tertius.Testing;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

// Research for #281 D2, round 4: the spread box's clamp across the doorway reflection's left edge on the walk. Run with
// TERTIUS_REFLECTION_HISTORY_AGREEMENT=control-trace, which renders exactly as the default. For the walk frames from
// R281T_FIRST to SharpnessFrame, each frame's profiles across the edge (the rows and steps of SideEdgeOf, at that frame's
// pose) of: the resolve's sample, the filtered sample (the box's centre, trace layer 6), the history before the clamp
// (layer 5), the box's half width (layer 7), the clamp's lag (layer 6 alpha), the history after the clamp and the slow
// history after the blend. The profiles are averaged over rows and frames and written to R281T_OUT.
public sealed partial class GlossyFloorRenderTests
{
    [Theory]
    [InlineData(26)]
    [InlineData(51)]
    public void Research281TClampAtTheSideEdge(int roughness255)
    {
        string path = Environment.GetEnvironmentVariable("R281T_OUT")!;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        int first = int.Parse(Environment.GetEnvironmentVariable("R281T_FIRST") ?? "80");
        float[] offsets = [.. Enumerable.Range(0, 241).Select(i => 30 - 0.25f * i)];
        string[] names = ["sample", "filtered", "unclamped", "halfwidth", "lag", "clamped", "slow", "spread"];
        double[][] sums = [.. names.Select(_ => new double[offsets.Length])];
        double[] clampedShare = new double[offsets.Length];
        int count = 0;
        var stillLines = new List<string>();
        VulkanRenderer renderer = Demo();
        try
        {
            RenderSnapshot scene = DoorwayOverAFloor(renderer, roughness255 / 255f);
            for (int i = 0; i < int.Parse(Environment.GetEnvironmentVariable("P300_PREROLL") ?? "0"); i++)
            {
                Place(scene, EyeAt(0), EyeAt(0));
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
            }
            Vector3 previous = EyeAt(0);
            for (int frame = 0; frame <= SharpnessFrame; frame++)
            {
                Place(scene, EyeAt(frame), previous);
                previous = EyeAt(frame);
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                if (frame < first)
                    continue;
                GpuImage trace = renderer.ScreenTraceImages.Specular.AccumulationTrace(0)
                    ?? throw new InvalidOperationException("The accumulation trace is off.");
                float[] sample = renderer.ReadImage(renderer.ScreenTraceImages.Specular.Sample(0));
                float[] slow = renderer.ReadImage(renderer.ScreenTraceImages.Specular.Slow(0));
                float[] spreads = renderer.ReadImage(renderer.ScreenTraceImages.Specular.SampleSpread(0)!);
                float[] l5 = renderer.ReadImageLayer(trace, 5), l6 = renderer.ReadImageLayer(trace, 6), l7 = renderer.ReadImageLayer(trace, 7);
                float Lum(float[] rgba, int x, int y) => Luminance(rgba, x, y);
                float Value(int k, int x, int y)
                {
                    int i = 4 * (y * Width + x);
                    switch (k)
                    {
                        case 0: return Lum(sample, x, y);
                        case 1: return Lum(l6, x, y);
                        case 2: return Lum(l5, x, y);
                        case 3: return l7[i];
                        case 4: return l6[i + 3];
                        case 5:
                        {
                            float u = Lum(l5, x, y), c = Lum(l6, x, y), h = l7[i];
                            return l5[i + 3] > 0 ? Math.Clamp(u, c - h, c + h) : u;
                        }
                        case 6: return Lum(slow, x, y);
                        default: return spreads[(spreads.Length / (Width * Height)) * (y * Width + x)];
                    }
                }
                Vector2 Pixel(Vector3 point) => Gpu.Project(point: point - EyeAt(frame), cameraRotation: WalkerLook, width: Width, height: Height);
                Vector2 top = Pixel(DoorFoot + new Vector3(-1.2f, 0, 0));
                Vector2 bottom = Pixel(DoorFoot + new Vector3(-1.2f, -2.5f, 0));
                for (int y = SideEdgeTop; y <= SideEdgeBottom; y++)
                {
                    float edge = top.X + (y + 0.5f - top.Y) / (bottom.Y - top.Y) * (bottom.X - top.X);
                    for (int o = 0; o < offsets.Length; o++)
                    {
                        float at = Math.Clamp(edge + offsets[o] - 0.5f, 0, Width - 1);
                        int left = Math.Min((int)at, Width - 2);
                        float t = at - left;
                        for (int k = 0; k < names.Length; k++)
                            sums[k][o] += Value(k, left, y) + t * (Value(k, left + 1, y) - Value(k, left, y));
                        int near = t < 0.5f ? left : left + 1;
                        int ni = 4 * (y * Width + near);
                        float un = Lum(l5, near, y), ce = Lum(l6, near, y);
                        clampedShare[o] += l5[ni + 3] > 0 && MathF.Abs(un - ce) > l7[ni] ? 1 : 0;
                    }
                    count++;
                }
            }

            int stillFrames = int.Parse(Environment.GetEnvironmentVariable("R281T_STILL") ?? "0");
            if (stillFrames > 0)
            {
                double[] s1 = new double[Width * Height], s2 = new double[Width * Height], sp = new double[Width * Height];
                for (int f = 0; f < 32 + stillFrames; f++)
                {
                    Place(scene, EyeAt(SharpnessFrame), EyeAt(SharpnessFrame));
                    scene.Time += FrameHistoryTesting.FilmStep;
                    renderer.Render(scene, 1f);
                    if (f < 32)
                        continue;
                    float[] sample = renderer.ReadImage(renderer.ScreenTraceImages.Specular.Sample(0));
                    float[] spreads = renderer.ReadImage(renderer.ScreenTraceImages.Specular.SampleSpread(0)!);
                    for (int y = 0; y < Height; y++)
                    for (int x = 0; x < Width; x++)
                    {
                        double l = Luminance(sample, x, y);
                        s1[y * Width + x] += l; s2[y * Width + x] += l * l; sp[y * Width + x] += spreads[(spreads.Length / (Width * Height)) * (y * Width + x)];
                    }
                }
                double Sd(int k) => Math.Sqrt(Math.Max(s2[k] / stillFrames - Math.Pow(s1[k] / stillFrames, 2), 0));
                Vector2 top = SharpnessPixelOf(DoorFoot + new Vector3(-1.2f, 0, 0));
                Vector2 bottom = SharpnessPixelOf(DoorFoot + new Vector3(-1.2f, -2.5f, 0));
                double[] mean = new double[offsets.Length], sd = new double[offsets.Length], claimed = new double[offsets.Length];
                int rows = 0;
                for (int y = SideEdgeTop; y <= SideEdgeBottom; y++)
                {
                    float edge = top.X + (y + 0.5f - top.Y) / (bottom.Y - top.Y) * (bottom.X - top.X);
                    for (int o = 0; o < offsets.Length; o++)
                    {
                        int x = Math.Clamp((int)MathF.Round(edge + offsets[o] - 0.5f), 0, Width - 1);
                        int k = y * Width + x;
                        mean[o] += s1[k] / stillFrames; sd[o] += Sd(k); claimed[o] += sp[k] / stillFrames;
                    }
                    rows++;
                }
                stillLines.Add($"still: {stillFrames} frames after 32 at the sharpness pose; per pixel the sample's standard deviation over time against the mean spread the resolve claims");
                stillLines.Add("offset mean truesd claimedspread ratio");
                double tsum = 0, csum = 0;
                for (int o = 0; o < offsets.Length; o++)
                {
                    if (offsets[o] is >= -8 and <= 8) { tsum += sd[o] / rows; csum += claimed[o] / rows; }
                    if (o % 4 == 0)
                        stillLines.Add($"{offsets[o]:F1} {mean[o] / rows:G5} {sd[o] / rows:G5} {claimed[o] / rows:G5} {claimed[o] / Math.Max(sd[o], 1e-12):F3}");
                }
                stillLines.Insert(0, $"still band -8..8 px: true sd {tsum:G5}, claimed spread {csum:G5}, claimed over true {csum / tsum:F3}");
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
        var lines = new List<string>();
        float Width10to90(double[] p)
        {
            double bright = offsets.Zip(p).Where(q => q.First is >= 10 and <= 20).Average(q => q.Second);
            double dark = offsets.Zip(p).Where(q => q.First is >= -20 and <= -10).Average(q => q.Second);
            float Fall(double share)
            {
                double level = dark + share * (bright - dark);
                for (int i = 1; i < offsets.Length; i++)
                    if (p[i] < level && level <= p[i - 1] || p[i] <= level && level < p[i - 1])
                        return offsets[i - 1] + (float)((p[i - 1] - level) / (p[i - 1] - p[i])) * (offsets[i] - offsets[i - 1]);
                return float.NaN;
            }
            return MathF.Abs(Fall(0.1) - Fall(0.9));
        }
        double[][] means = [.. sums.Select(s => s.Select(v => v / count).ToArray())];
        lines.Add($"roughness {roughness255 / 255f:F2}, walk frames {first} to {SharpnessFrame}, {count} row profiles");
        foreach (int k in new[] { 0, 1, 2, 5, 6 })
            lines.Add($"width10-90 {names[k]} {Width10to90(means[k]):F2}");
        lines.Add("offset " + string.Join(" ", names) + " clampedShare");
        for (int o = 0; o < offsets.Length; o += 4)
            lines.Add($"{offsets[o]:F1} " + string.Join(" ", means.Select(m => m[o].ToString("G5"))) + $" {clampedShare[o] / count:F3}");
        lines.AddRange(stillLines);
        File.WriteAllLines(path.Replace("{r}", roughness255.ToString()), lines);
    }
}
