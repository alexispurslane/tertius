#pragma warning disable
using System.Numerics;
using System.Text;
using Tertius.Testing;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

// Research for #311: the spread box's clamp traced (TERTIUS_REFLECTION_HISTORY_AGREEMENT=control-trace, with the research
// trace layout: layer 5 a = 1 where the clamp ran, 2 in a hit's hold; layer 7 = half width, claimed spread, noise history,
// length). R = |history - filtered mean| / an error. Rclaim uses the box's own deviation max(spread, noise); Rtrue uses
// the filtered mean's measured standard deviation over still frames at the same pixel. Output to R311_OUT ({s} = scene).
public sealed partial class GlossyFloorRenderTests
{
    private static float R311Spread =>
        float.Parse(Environment.GetEnvironmentVariable("P311_SPREAD") ?? "1.5", System.Globalization.CultureInfo.InvariantCulture);

    private static string R311Path(string scene) => Environment.GetEnvironmentVariable("R311_OUT")!.Replace("{s}", scene);

    private sealed class R311Px
    {
        public float Flag, Ls, Lc, Hw, Spread, Noise, Len, Move;
        public bool Outside;
        public float Dev => MathF.Max(Spread, Noise);
        public float D => MathF.Abs(Ls - Lc);
        public float Signed => Ls - Lc;
        public float Rclaim => Dev > 0 ? D / Dev : float.PositiveInfinity;
    }

    private static R311Px[] R311Read(VulkanRenderer renderer)
    {
        GpuImage trace = renderer.ScreenTraceImages.Specular.AccumulationTrace(0) ?? throw new InvalidOperationException("trace off");
        float[] l5 = renderer.ReadImageLayer(trace, 5), l6 = renderer.ReadImageLayer(trace, 6), l7 = renderer.ReadImageLayer(trace, 7);
        var px = new R311Px[Width * Height];
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
        {
            int i = y * Width + x, k = 4 * i;
            var p = new R311Px { Flag = l5[k + 3], Hw = l7[k], Spread = l7[k + 1], Noise = l7[k + 2], Len = l7[k + 3] };
            p.Ls = Luminance(l5, x, y);
            p.Lc = Luminance(l6, x, y);
            float[] clamped = new float[4];
            for (int c = 0; c < 3; c++)
            {
                clamped[c] = Math.Clamp(l5[k + c], l6[k + c] - p.Hw, l6[k + c] + p.Hw);
                if (p.Flag > 0 && MathF.Abs(l5[k + c] - l6[k + c]) > p.Hw)
                    p.Outside = true;
            }
            float pull = p.Flag > 1.5f ? 1f : 0.5f;
            p.Move = p.Flag > 0 ? pull * MathF.Abs(p.Ls - Luminance(clamped, 0, 0)) : 0;
            px[i] = p;
        }
        return px;
    }

    private static string R311Pct(List<float> v)
    {
        if (v.Count == 0)
            return "n 0";
        v.Sort();
        float At(double q) => v[Math.Clamp((int)(q * (v.Count - 1)), 0, v.Count - 1)];
        return $"n {v.Count} p10 {At(0.1):F2} p50 {At(0.5):F2} p90 {At(0.9):F2} p99 {At(0.99):F2} share>3 {v.Count(r => r > 3) / (double)v.Count:F3}";
    }

    // The residual pooled over the 3 x 3 neighbors that hold a history: |sum of (history - centre)| / sqrt(sum of E^2).
    private static float R311Pool(float[] d, Func<int, float> e, Func<int, bool> has, int x, int y)
    {
        double sum = 0, var = 0;
        for (int v = Math.Max(y - 1, 0); v <= Math.Min(y + 1, Height - 1); v++)
        for (int u = Math.Max(x - 1, 0); u <= Math.Min(x + 1, Width - 1); u++)
        {
            int j = v * Width + u;
            if (!has(j))
                continue;
            sum += d[j];
            var += e(j) * (double)e(j);
        }
        return var > 0 ? (float)(Math.Abs(sum) / Math.Sqrt(var)) : float.PositiveInfinity;
    }

    // A: the still shards at 0.2 (or 0.1), the poses and frames of StillFrames.
    [Theory]
    [InlineData(51)]
    [InlineData(26)]
    public void Research311StillShards(int roughness255)
    {
        var lines = new List<string> { $"still shards, roughness {roughness255 / 255f:F2}, spreadSigmas {R311Spread}" };
        const int window = 64;
        VulkanRenderer renderer = Demo();
        try
        {
            RenderSnapshot scene = DoorwayOverAFloor(renderer, roughness255 / 255f);
            int preroll = int.Parse(Environment.GetEnvironmentVariable("P300_PREROLL") ?? "0");
            Vector3 previous = EyeAt(0);
            for (int frame = 0; frame <= MeasuredFrames[^1]; frame++)
            {
                Place(scene, EyeAt(frame), previous);
                previous = EyeAt(frame);
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
            }
            var allClaim = new List<float>();
            var allTrue = new List<float>();
            var allCal = new List<float>();
            var shardClaim = new List<float>();
            var shardTrue = new List<float>();
            var shardCal = new List<float>();
            var allPoolC = new List<float>(); var allPoolT = new List<float>(); var shardPoolC = new List<float>(); var shardPoolT = new List<float>();
            long litFrames = 0, litOutside = 0, shardFrames = 0, shardOutside = 0;
            foreach (int pose in MeasuredFrames)
            {
                var d = new float[window][];
                var dev = new float[window][];
                var flag = new float[window][];
                double[] s1 = new double[Width * Height], s2 = new double[Width * Height];
                var last = new R311Px[8][];
                float[,] walked = new float[Height, Width];
                float[,] settled = new float[Height, Width];
                for (int still = 0; still < StillSettling + StillMean; still++)
                {
                    Place(scene, EyeAt(pose), EyeAt(pose));
                    scene.Time += FrameHistoryTesting.FilmStep;
                    renderer.Render(scene, 1f);
                    if (still >= StillSettling - window && still < StillSettling)
                    {
                        R311Px[] px = R311Read(renderer);
                        int w = still - (StillSettling - window);
                        d[w] = px.Select(p => p.Signed).ToArray();
                        dev[w] = px.Select(p => p.Dev).ToArray();
                        flag[w] = px.Select(p => p.Flag + (p.Outside ? 10 : 0)).ToArray();
                        for (int i = 0; i < px.Length; i++)
                        {
                            s1[i] += px[i].Lc;
                            s2[i] += px[i].Lc * (double)px[i].Lc;
                        }
                        if (still >= StillSettling - 8)
                            last[still - (StillSettling - 8)] = px;
                    }
                    if (still == StillSettling - 1)
                        walked = LuminanceOf(renderer.ReadHdr());
                    if (still < StillSettling)
                        continue;
                    float[,] light = LuminanceOf(renderer.ReadHdr());
                    for (int y = 0; y < Height; y++)
                    for (int x = 0; x < Width; x++)
                        settled[y, x] += light[y, x] / StillMean;
                }
                float[] eTrue = new float[Width * Height];
                for (int i = 0; i < eTrue.Length; i++)
                    eTrue[i] = (float)Math.Sqrt(Math.Max(s2[i] / window - Math.Pow(s1[i] / window, 2), 0));
                // The shard pixels, as DarkShardsOf finds them in this pose's still frame.
                (int X, int Y)[] neighbors = [(1, 0), (-1, 0), (0, 1), (0, -1)];
                float brightest = Percentile([.. FloorPixels().Select(p => settled[p.Y, p.X])], 0.99f);
                var lit = new HashSet<int>();
                var shards = new List<(int X, int Y)>();
                foreach ((int x, int y) in FloorPixels())
                {
                    if (settled[y, x] < FringeLeast * brightest)
                        continue;
                    lit.Add(y * Width + x);
                    if (walked[y, x] >= (1 - ShardStep) * settled[y, x])
                        continue;
                    float local = BoxMean(image: settled, x: x, y: y, radius: 4) + 0.01f * brightest;
                    bool steps = neighbors.Any(n =>
                    {
                        int u = Math.Clamp(x + n.X, 0, Width - 1);
                        int v = Math.Clamp(y + n.Y, 0, Height - 1);
                        return walked[v, u] - walked[y, x] > ShardStep * local
                            && MathF.Abs(settled[v, u] - settled[y, x]) < ShardStep / 3 * local;
                    });
                    if (steps)
                        shards.Add((x, y));
                }
                var shardSet = shards.Select(s => s.Y * Width + s.X).ToHashSet();
                for (int w = 0; w < window; w++)
                    foreach (int i in lit)
                    {
                        if (flag[w][i] % 10 <= 0)
                            continue;
                        int pw = w;
                        float[] dW = d[pw], devW = dev[pw];
                        float pc = R311Pool(dW, j => devW[j], j => flag[pw][j] % 10 > 0, i % Width, i / Width);
                        float pt = R311Pool(dW, j => MathF.Max(devW[j], eTrue[j]), j => flag[pw][j] % 10 > 0, i % Width, i / Width);
                        allPoolC.Add(pc); allPoolT.Add(pt);
                        if (shardSet.Contains(i)) { shardPoolC.Add(pc); shardPoolT.Add(pt); }
                        float rc = dev[w][i] > 0 ? MathF.Abs(d[w][i]) / dev[w][i] : float.PositiveInfinity;
                        float rt = eTrue[i] > 0 ? MathF.Abs(d[w][i]) / eTrue[i] : float.PositiveInfinity;
                        float cal = dev[w][i] > 0 ? eTrue[i] / dev[w][i] : float.NaN;
                        bool outside = flag[w][i] >= 10;
                        allClaim.Add(rc);
                        allTrue.Add(rt);
                        if (w == 0)
                            allCal.Add(cal);
                        litFrames++;
                        litOutside += outside ? 1 : 0;
                        if (!shardSet.Contains(i))
                            continue;
                        shardClaim.Add(rc);
                        shardTrue.Add(rt);
                        if (w == 0)
                            shardCal.Add(cal);
                        shardFrames++;
                        shardOutside += outside ? 1 : 0;
                    }
                lines.Add($"pose {pose}: {shards.Count} shard pixels, {lit.Count} lit floor pixels");
                foreach ((int x, int y) in shards.Take(12))
                {
                    int i = y * Width + x;
                    lines.Add($"  shard ({x},{y}): settled {settled[y, x]:G4}, still frame {walked[y, x]:G4}, filtered mean's measured sd {eTrue[i]:G4}");
                    lines.Add("    frame  history  centre  halfwidth  spread  noise  length  outside  move  Rclaim  Rtrue");
                    for (int f = 0; f < 8; f++)
                    {
                        R311Px p = last[f][i];
                        lines.Add($"    {StillSettling - 8 + f,5}  {p.Ls,7:G4}  {p.Lc,6:G4}  {p.Hw,9:G4}  {p.Spread,6:G4}  {p.Noise,5:G4}  {p.Len,6:F1}  {(p.Outside ? "yes" : "no"),7}  {p.Move,6:G4}  {p.Rclaim,6:F2}  {(eTrue[i] > 0 ? p.D / eTrue[i] : float.PositiveInfinity),5:F2}  flag {p.Flag}");
                    }
                }
            }
            lines.Add($"lit floor, still frames {StillSettling - window} to {StillSettling - 1}: clamp acts (outside the box) on {litOutside / (double)Math.Max(litFrames, 1):F3} of pixel-frames");
            lines.Add($"  Rclaim {R311Pct(allClaim)}");
            lines.Add($"  Rtrue  {R311Pct(allTrue)}");
            lines.Add($"  measured sd of the filtered mean / the box's deviation: {R311Pct(allCal.Where(float.IsFinite).ToList())}");
            lines.Add($"shard pixels, same frames: clamp acts on {shardOutside / (double)Math.Max(shardFrames, 1):F3} of pixel-frames");
            lines.Add($"  Rclaim {R311Pct(shardClaim)}");
            lines.Add($"  Rtrue  {R311Pct(shardTrue)}");
            lines.Add($"  measured sd / deviation: {R311Pct(shardCal.Where(float.IsFinite).ToList())}");
            lines.Add($"pooled 3x3, lit floor: E = claimed {R311Pct(allPoolC)}");
            lines.Add($"pooled 3x3, lit floor: E = max(claimed, measured) {R311Pct(allPoolT)}");
            lines.Add($"pooled 3x3, shard pixels: E = claimed {R311Pct(shardPoolC)}");
            lines.Add($"pooled 3x3, shard pixels: E = max(claimed, measured) {R311Pct(shardPoolT)}");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
        File.WriteAllLines(R311Path($"shards{roughness255}"), lines);
    }

    // B and C: the walk's moving door edge (frames 80 to 100) and the still side edge after it, at the side edge rows.
    [Theory]
    [InlineData(26)]
    [InlineData(51)]
    public void Research311Edge(int roughness255)
    {
        var lines = new List<string> { $"side edge, roughness {roughness255 / 255f:F2}, spreadSigmas {R311Spread}" };
        const int reach = 12;
        int bins = 2 * reach + 1;
        VulkanRenderer renderer = Demo();
        try
        {
            RenderSnapshot scene = DoorwayOverAFloor(renderer, roughness255 / 255f);
            Vector3 previous = EyeAt(0);
            var walkR = Enumerable.Range(0, bins).Select(_ => new List<float>()).ToArray();
            var walkOut = new double[bins];
            var walkLc = new double[bins];
            var walkLs = new double[bins];
            var walkN = new double[bins];
            var walkSigned = Enumerable.Range(0, bins).Select(_ => new List<float>()).ToArray();
            var walkD = Enumerable.Range(0, bins).Select(_ => new List<float>()).ToArray();
            var walkKeep = new List<(float[] D, float[] Dev, bool[] Has, List<(int I, int B)> Band)>();
            for (int frame = 0; frame <= SharpnessFrame; frame++)
            {
                Place(scene, EyeAt(frame), previous);
                previous = EyeAt(frame);
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                if (frame < 80)
                    continue;
                R311Px[] pxw = R311Read(renderer);
                var bandW = new List<(int I, int B)>();
                walkKeep.Add((pxw.Select(p => p.Signed).ToArray(), pxw.Select(p => p.Dev).ToArray(), pxw.Select(p => p.Flag > 0).ToArray(), bandW));
                R311Px[] px = R311Read(renderer);
                Vector2 Pixel(Vector3 point) =>
                    Gpu.Project(point: point - EyeAt(frame), cameraRotation: WalkerLook, width: Width, height: Height);
                Vector2 top = Pixel(DoorFoot + new Vector3(-1.2f, 0, 0));
                Vector2 bottom = Pixel(DoorFoot + new Vector3(-1.2f, -2.5f, 0));
                for (int y = SideEdgeTop; y <= SideEdgeBottom; y++)
                {
                    float edge = top.X + (y + 0.5f - top.Y) / (bottom.Y - top.Y) * (bottom.X - top.X);
                    for (int o = -reach; o <= reach; o++)
                    {
                        int x = Math.Clamp((int)MathF.Round(edge + o - 0.5f), 0, Width - 1);
                        R311Px p = px[y * Width + x];
                        if (p.Flag <= 0)
                            continue;
                        walkR[o + reach].Add(p.Rclaim);
                        if (Math.Abs(o) <= 6) bandW.Add((y * Width + x, o + reach));
                        walkD[o + reach].Add(p.D);
                        walkSigned[o + reach].Add(p.Dev > 0 ? p.Signed / p.Dev : 0);
                        walkOut[o + reach] += p.Outside ? 1 : 0;
                        walkLc[o + reach] += p.Lc;
                        walkLs[o + reach] += p.Ls;
                        walkN[o + reach]++;
                    }
                }
            }
            // The still pose: early still frames 0 to 15 (the history settling after the walk) and late 192 to 255.
            const int early = 16, lateStart = 192, lateEnd = 256;
            Vector2 sTop = SharpnessPixelOf(DoorFoot + new Vector3(-1.2f, 0, 0));
            Vector2 sBottom = SharpnessPixelOf(DoorFoot + new Vector3(-1.2f, -2.5f, 0));
            int XAt(int y, int o)
            {
                float edge = sTop.X + (y + 0.5f - sTop.Y) / (sBottom.Y - sTop.Y) * (sBottom.X - sTop.X);
                return Math.Clamp((int)MathF.Round(edge + o - 0.5f), 0, Width - 1);
            }
            int rows = SideEdgeBottom - SideEdgeTop + 1;
            double[] s1 = new double[Width * Height], s2 = new double[Width * Height];
            var lateFrames = new List<R311Px[]>();
            var earlyR = Enumerable.Range(0, bins).Select(_ => new List<float>()).ToArray();
            var earlyOut = new double[bins];
            var earlyN = new double[bins];
            for (int still = 0; still < lateEnd; still++)
            {
                Place(scene, EyeAt(SharpnessFrame), EyeAt(SharpnessFrame));
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                if (still < early)
                {
                    R311Px[] px = R311Read(renderer);
                    for (int y = SideEdgeTop; y <= SideEdgeBottom; y++)
                    for (int o = -reach; o <= reach; o++)
                    {
                        R311Px p = px[y * Width + XAt(y, o)];
                        if (p.Flag <= 0)
                            continue;
                        earlyR[o + reach].Add(p.Rclaim);
                        earlyOut[o + reach] += p.Outside ? 1 : 0;
                        earlyN[o + reach]++;
                    }
                }
                if (still < lateStart)
                    continue;
                R311Px[] late = R311Read(renderer);
                // Keep only the band's pixels.
                var band = new R311Px[Width * Height];
                for (int y = SideEdgeTop; y <= SideEdgeBottom; y++)
                for (int o = -reach; o <= reach; o++)
                {
                    int i = y * Width + XAt(y, o);
                    band[i] = late[i];
                    s1[i] += late[i].Lc;
                    s2[i] += late[i].Lc * (double)late[i].Lc;
                }
                lateFrames.Add(band);
            }
            int n = lateFrames.Count;
            float ETrue(int i) => (float)Math.Sqrt(Math.Max(s2[i] / n - Math.Pow(s1[i] / n, 2), 0));
            lines.Add($"still side edge of the slow history (SideEdgeOf): {SideEdgeOf(LuminanceOf(renderer.ReadImage(renderer.ScreenTraceImages.Specular.Slow(0)))):F2} px");
            lines.Add("offset: walk frames 80-100 [mean history, mean centre, share outside the box, Rclaim p50/p90, signed R mean, Rwalk-vs-still-sd p50/p90] | still 0-15 [outside, Rclaim p50/p90] | still 192-255 [mean centre, outside, length, halfwidth, spread, noise, measured sd, sd/dev, Rclaim p50/p90, Rtrue p50/p90, mean move]");
            var stillAll = new List<float>();
            var stillTrue = new List<float>();
            var walkAll = new List<float>();
            var walkVsStill = new List<float>();
            var earlyAll = new List<float>();
            for (int o = -reach; o <= reach; o++)
            {
                int b = o + reach;
                var lateR = new List<float>();
                var lateT = new List<float>();
                double outside = 0, len = 0, hw = 0, sp = 0, no = 0, et = 0, lc = 0, move = 0, cnt = 0, cal = 0;
                var eByRow = new List<float>();
                for (int y = SideEdgeTop; y <= SideEdgeBottom; y++)
                {
                    int i = y * Width + XAt(y, o);
                    float e = ETrue(i);
                    eByRow.Add(e);
                    foreach (R311Px[] f in lateFrames)
                    {
                        R311Px p = f[i];
                        if (p is null || p.Flag <= 0)
                            continue;
                        lateR.Add(p.Rclaim);
                        lateT.Add(e > 0 ? p.D / e : float.PositiveInfinity);
                        outside += p.Outside ? 1 : 0;
                        len += p.Len; hw += p.Hw; sp += p.Spread; no += p.Noise; et += e; lc += p.Lc; move += p.Move;
                        cal += p.Dev > 0 ? e / p.Dev : 0;
                        cnt++;
                    }
                }
                float eMedian = eByRow.OrderBy(v => v).ElementAt(eByRow.Count / 2);
                var vsStill = walkD[b].Select(dd => eMedian > 0 ? dd / eMedian : float.PositiveInfinity).ToList();
                string Q(List<float> v)
                {
                    if (v.Count == 0) return "-";
                    var s = v.OrderBy(t => t).ToList();
                    return $"{s[s.Count / 2]:F2}/{s[(int)(0.9 * (s.Count - 1))]:F2}";
                }
                lines.Add($"{o,3}: walk [{walkLs[b] / Math.Max(walkN[b], 1):G4} {walkLc[b] / Math.Max(walkN[b], 1):G4} {walkOut[b] / Math.Max(walkN[b], 1):F3} {Q(walkR[b])} {(walkSigned[b].Count > 0 ? walkSigned[b].Average() : 0):F2} {Q(vsStill)}]"
                    + $" | early [{earlyOut[b] / Math.Max(earlyN[b], 1):F3} {Q(earlyR[b])}]"
                    + $" | late [{lc / Math.Max(cnt, 1):G4} {outside / Math.Max(cnt, 1):F3} {len / Math.Max(cnt, 1):F1} {hw / Math.Max(cnt, 1):G3} {sp / Math.Max(cnt, 1):G3} {no / Math.Max(cnt, 1):G3} {et / Math.Max(cnt, 1):G3} {cal / Math.Max(cnt, 1):F2} {Q(lateR)} {Q(lateT)} {move / Math.Max(cnt, 1):G3}]");
                if (Math.Abs(o) <= 6)
                {
                    stillAll.AddRange(lateR);
                    stillTrue.AddRange(lateT);
                    walkAll.AddRange(walkR[b]);
                    earlyAll.AddRange(earlyR[b]);
                    walkVsStill.AddRange(vsStill);
                }
            }
            {
                var eBin = new float[bins];
                for (int o = -reach; o <= reach; o++)
                {
                    var es = new List<float>();
                    for (int y = SideEdgeTop; y <= SideEdgeBottom; y++) es.Add(ETrue(y * Width + XAt(y, o)));
                    es.Sort();
                    eBin[o + reach] = es[es.Count / 2];
                }
                var wpc = new List<float>(); var wpt = new List<float>();
                foreach (var k in walkKeep)
                    foreach ((int i, int b) in k.Band)
                    {
                        wpc.Add(R311Pool(k.D, j => k.Dev[j], j => k.Has[j], i % Width, i / Width));
                        wpt.Add(R311Pool(k.D, j => MathF.Max(k.Dev[j], eBin[b]), j => k.Has[j], i % Width, i / Width));
                    }
                var spc = new List<float>(); var spt = new List<float>();
                foreach (R311Px[] f in lateFrames)
                {
                    float[] dd = f.Select(p => p is null ? 0 : p.Signed).ToArray();
                    float[] dv = f.Select(p => p is null ? 0 : p.Dev).ToArray();
                    for (int y = SideEdgeTop; y <= SideEdgeBottom; y++)
                    for (int o = -6; o <= 6; o++)
                    {
                        int i = y * Width + XAt(y, o);
                        if (f[i] is null || f[i].Flag <= 0) continue;
                        spc.Add(R311Pool(dd, j => dv[j], j => f[j] is not null && f[j].Flag > 0, i % Width, i / Width));
                        spt.Add(R311Pool(dd, j => MathF.Max(dv[j], ETrue(j)), j => f[j] is not null && f[j].Flag > 0, i % Width, i / Width));
                    }
                }
                lines.Add($"pooled 3x3 within 6 px: walk E = claimed {R311Pct(wpc)}");
                lines.Add($"pooled 3x3 within 6 px: walk E = max(claimed, still measured at the offset) {R311Pct(wpt)}");
                lines.Add($"pooled 3x3 within 6 px: still 192-255 E = claimed {R311Pct(spc)}");
                lines.Add($"pooled 3x3 within 6 px: still 192-255 E = max(claimed, measured) {R311Pct(spt)}");
            }
            lines.Add($"within 6 px of the edge: walk Rclaim {R311Pct(walkAll)}");
            lines.Add($"  walk distance / the still pose's measured sd at the same offset {R311Pct(walkVsStill)}");
            lines.Add($"  still 0-15 Rclaim {R311Pct(earlyAll)}");
            lines.Add($"  still 192-255 Rclaim {R311Pct(stillAll)}");
            lines.Add($"  still 192-255 Rtrue {R311Pct(stillTrue)}");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
        File.WriteAllLines(R311Path($"edge{roughness255}"), lines);
    }

    // D: the held block: the moving block's reflection (frames 60 to 100) and the same block standing still after.
    [Theory]
    [InlineData(26)]
    [InlineData(51)]
    public void Research311HeldBlock(int roughness255)
    {
        var lines = new List<string> { $"held block, roughness {roughness255 / 255f:F2}, spreadSigmas {R311Spread}" };
        VulkanRenderer renderer = Demo();
        try
        {
            RenderSnapshot scene = Dark();
            scene.Instances.Add(Floor(renderer, Mirror(roughness255 / 255f)));
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                    material: Glow(renderer, new(4, 4, 4)),
                    position: MoverStart,
                    scale: MoverSize,
                    radius: MoverSize.Length() / 2,
                    entity: MoverEntity,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            (int top, int bottom) mirrorRows = (RowsBetween(FloorHeight, FloorHeight).top + 2, Height - 1);
            var trailing = new List<float>();
            var leading = new List<float>();
            var steady = new List<float>();
            double tOut = 0, lOut = 0, sOut = 0;
            for (int frame = 0; frame <= LastMeasuredFrame; frame++)
            {
                Move(scene, MoverStart + new Vector3(MoverStep * frame, 0, 0));
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                if (frame < FirstMeasuredFrame)
                    continue;
                R311Px[] px = R311Read(renderer);
                float most = 0;
                for (int y = mirrorRows.top; y <= mirrorRows.bottom; y++)
                for (int x = 0; x < Width; x++)
                    most = MathF.Max(most, px[y * Width + x].Lc);
                for (int y = mirrorRows.top; y <= mirrorRows.bottom; y++)
                for (int x = 0; x < Width; x++)
                {
                    R311Px p = px[y * Width + x];
                    if (p.Flag <= 0 || MathF.Max(p.Ls, p.Lc) < 0.2f * most)
                        continue;
                    // Trailing: the history holds light that this frame's mean no longer has; leading: the reverse.
                    if (p.Ls - p.Lc > 0.5f * MathF.Max(p.Ls, p.Lc))
                    {
                        trailing.Add(p.Rclaim);
                        tOut += p.Outside ? 1 : 0;
                    }
                    else if (p.Lc - p.Ls > 0.5f * MathF.Max(p.Ls, p.Lc))
                    {
                        leading.Add(p.Rclaim);
                        lOut += p.Outside ? 1 : 0;
                    }
                    else
                    {
                        steady.Add(p.Rclaim);
                        sOut += p.Outside ? 1 : 0;
                    }
                }
            }
            lines.Add($"moving, frames {FirstMeasuredFrame}-{LastMeasuredFrame}, reflection pixels (history or centre over 20 % of the brightest centre):");
            lines.Add($"  trailing (history over 1.5x the centre): outside {tOut / Math.Max(trailing.Count, 1):F3}, Rclaim {R311Pct(trailing)}");
            lines.Add($"  leading (centre over 1.5x the history): outside {lOut / Math.Max(leading.Count, 1):F3}, Rclaim {R311Pct(leading)}");
            lines.Add($"  the rest: outside {sOut / Math.Max(steady.Count, 1):F3}, Rclaim {R311Pct(steady)}");
            // The block stands still: the last 32 of 96 frames.
            Move(scene, MoverStart + new Vector3(MoverStep * (FirstMeasuredFrame + LastMeasuredFrame) / 2, 0, 0));
            double[] s1 = new double[Width * Height], s2 = new double[Width * Height];
            var frames = new List<R311Px[]>();
            for (int frame = 0; frame < 96; frame++)
            {
                Move(scene, scene.Instances[1].Position);
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                if (frame < 64)
                    continue;
                R311Px[] px = R311Read(renderer);
                frames.Add(px);
                for (int i = 0; i < px.Length; i++)
                {
                    s1[i] += px[i].Lc;
                    s2[i] += px[i].Lc * (double)px[i].Lc;
                }
            }
            int n = frames.Count;
            var rc = new List<float>();
            var rt = new List<float>();
            double outside = 0;
            float bright = 0;
            for (int y = mirrorRows.top; y <= mirrorRows.bottom; y++)
            for (int x = 0; x < Width; x++)
                bright = MathF.Max(bright, (float)(s1[y * Width + x] / n));
            for (int y = mirrorRows.top; y <= mirrorRows.bottom; y++)
            for (int x = 0; x < Width; x++)
            {
                int i = y * Width + x;
                if (s1[i] / n < 0.2f * bright)
                    continue;
                float e = (float)Math.Sqrt(Math.Max(s2[i] / n - Math.Pow(s1[i] / n, 2), 0));
                foreach (R311Px[] f in frames)
                {
                    if (f[i].Flag <= 0)
                        continue;
                    rc.Add(f[i].Rclaim);
                    rt.Add(e > 0 ? f[i].D / e : float.PositiveInfinity);
                    outside += f[i].Outside ? 1 : 0;
                }
            }
            lines.Add($"still block, frames 64-95: outside {outside / Math.Max(rc.Count, 1):F3}, Rclaim {R311Pct(rc)}");
            lines.Add($"  Rtrue {R311Pct(rt)}");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
        File.WriteAllLines(R311Path($"block{roughness255}"), lines);
    }

    // E: does the clamp run at the turning-light tests' roughness (0.38)? The pixels whose clamp ran, per frame.
    [Fact]
    public void Research311TurningLightRoughness()
    {
        VulkanRenderer renderer = Demo();
        var lines = new List<string>();
        try
        {
            RenderSnapshot scene = DoorwayOverAFloor(renderer, 97 / 255f);
            for (int frame = 0; frame < 16; frame++)
            {
                Place(scene, EyeAt(0), EyeAt(0));
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                if (frame >= 8)
                    lines.Add($"roughness 0.38, frame {frame}: clamp ran at {R311Read(renderer).Count(p => p.Flag > 0)} pixels");
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
        File.WriteAllLines(R311Path("turning"), lines);
    }

    // E: a light that changes with nothing moving. The doorway's glow is scaled by factor after 96 still frames; the
    // reflection pixels' R in the frame before and in the 8 frames after.
    [Theory]
    [InlineData(26, 0.8f)]
    [InlineData(26, 0.5f)]
    [InlineData(26, 0f)]
    [InlineData(51, 0.8f)]
    [InlineData(51, 0.5f)]
    [InlineData(51, 0f)]
    public void Research311LightChange(int roughness255, float factor)
    {
        VulkanRenderer renderer = Demo();
        var lines = new List<string> { $"light change, roughness {roughness255 / 255f:F2}, glow x{factor}, spreadSigmas {R311Spread}" };
        try
        {
            RenderSnapshot scene = DoorwayOverAFloor(renderer, roughness255 / 255f);
            HashSet<int>? reflecting = null;
            for (int frame = 0; frame < 104; frame++)
            {
                if (frame == 96)
                {
                    RenderInstance doorway = scene.Instances[1];
                    doorway.Material = Glow(renderer, factor * new Vector3(3, 2.8f, 2.4f));
                    scene.Instances[1] = doorway;
                }
                Place(scene, EyeAt(0), EyeAt(0));
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                if (frame < 95)
                    continue;
                R311Px[] px = R311Read(renderer);
                if (reflecting == null)
                {
                    var (top, bottom) = FloorRows(0);
                    float brightest = Percentile([.. px.Select(p => p.Lc)], 0.999f);
                    reflecting = [.. Enumerable.Range(0, px.Length).Where(i => i / Width >= top && i / Width <= bottom && px[i].Flag > 0 && Math.Max(px[i].Ls, px[i].Lc) > 0.2f * brightest)];
                }
                var r = reflecting.Select(i => px[i].Rclaim).ToList();
                float outside = reflecting.Count(i => px[i].Outside) / (float)reflecting.Count;
                float meanH = reflecting.Average(i => px[i].Ls), meanC = reflecting.Average(i => px[i].Lc), meanLen = reflecting.Average(i => px[i].Len);
                lines.Add($"frame {frame}{(frame == 95 ? " (before)" : "")}: history {meanH:G4} centre {meanC:G4} length {meanLen:F1} outside {outside:F3} Rclaim {R311Pct(r)}");
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
        File.WriteAllLines(R311Path($"light{roughness255}x{factor}"), lines);
    }

    // F: the frames that the slow history takes to settle after the doorway's glow is scaled by factor, with nothing
    // moving, at phases 0 to 4 (k still frames before). The level is the mean luminance of the slow history over the floor
    // pixels that reflect the doorway before the change (centre over 20 % of the brightest). The new level is the mean of
    // the last 32 of 128 frames after the change. Settled: the first frame after the change from which every later frame
    // lies within the tolerance (5 % or 2 % of the step) of the new level.
    [Theory]
    [InlineData(26)]
    [InlineData(51)]
    public void Research311DimSettle(int roughness255)
    {
        var lines = new List<string>();
        foreach (float factor in new[] { 0.8f, 0.5f, 0f })
        for (int phase = 0; phase < 5; phase++)
        {
            VulkanRenderer renderer = Demo();
            try
            {
                RenderSnapshot scene = DoorwayOverAFloor(renderer, roughness255 / 255f);
                HashSet<int>? reflecting = null;
                double before = 0;
                var levels = new List<double>();
                const int change = 96, after = 128;
                for (int frame = 0; frame < phase + change + after; frame++)
                {
                    if (frame == phase + change)
                    {
                        RenderInstance doorway = scene.Instances[1];
                        doorway.Material = Glow(renderer, factor * new Vector3(3, 2.8f, 2.4f));
                        scene.Instances[1] = doorway;
                    }
                    Place(scene, EyeAt(0), EyeAt(0));
                    scene.Time += FrameHistoryTesting.FilmStep;
                    renderer.Render(scene, 1f);
                    if (frame < phase + change - 1)
                        continue;
                    float[,] slow = LuminanceOf(renderer.ReadImage(renderer.ScreenTraceImages.Specular.Slow(0)));
                    if (reflecting == null)
                    {
                        R311Px[] px = R311Read(renderer);
                        var (top, bottom) = FloorRows(0);
                        float brightest = Percentile([.. px.Select(p => p.Lc)], 0.999f);
                        reflecting = [.. Enumerable.Range(0, px.Length).Where(i => i / Width >= top && i / Width <= bottom && px[i].Flag > 0 && px[i].Lc > 0.2f * brightest)];
                        before = reflecting.Average(i => (double)slow[i / Width, i % Width]);
                        continue;
                    }
                    levels.Add(reflecting.Average(i => (double)slow[i / Width, i % Width]));
                }
                double level = levels.Skip(after - 32).Average();
                double step = Math.Abs(before - level);
                int Settle(double share)
                {
                    int last = levels.FindLastIndex(l => Math.Abs(l - level) > share * step);
                    return last + 1;
                }
                lines.Add($"dim roughness {roughness255 / 255f:F2} x{factor} phase {phase}: settle5 {Settle(0.05)} settle2 {Settle(0.02)} frames, before {before:G4} new {level:G4}, frames 1-8 {string.Join(" ", levels.Take(8).Select(l => l.ToString("G4")))} pixels {reflecting!.Count}");
            }
            finally
            {
                Gpu.DisposeAndAssertClean(renderer);
            }
        }
        File.WriteAllLines(R311Path($"dim{roughness255}"), lines);
    }
}
