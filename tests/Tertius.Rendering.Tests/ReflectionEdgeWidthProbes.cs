using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Tertius.Testing;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// RESEARCH PROBES of issue #281: how sharp the reflection of a glossy floor stays where the probes' cells give it. The
/// probes write raw images and numbers into the folder that <see cref="OutVariable"/> names, and do nothing without it.
/// Scripts outside the tree read the widths from them. The renderers are the default (the
/// probes alone at roughness 0.25 and up), the rays alone up to 0.6 (MaxRoughness 0.7), and design B's prototype, the
/// lobe split (lobe_split.glsl, TERTIUS_LOBE_SPLIT=1, or 3 for the nearest-cell tail) up to 0.6. Design A is a blend of
/// the rays' and the default's images, so it needs no renderer of its own.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class ReflectionEdgeWidthProbes
{
    private const string OutVariable = "TERTIUS_R281_OUT";

    private const string SplitVariable = "TERTIUS_LOBE_SPLIT";

    private const string ProbeRaysVariable = "TERTIUS_PROBE_RAYS";

    private const int EdgeWidth = 640,
        EdgeHeight = 360;

    /// <summary>The rays' MaxRoughness of the rays-only and split renderers: the rays alone up to 0.6.</summary>
    private const float RaysMaxRoughness = 0.7f;

    /// <summary>The still frames of a pose; the truth averages the samples of frames 4 to 63, 60 frames.</summary>
    private const int StillFrames = 64,
        TruthFrom = 4;

    /// <summary>The eye pitched 15° down, as a walker looks at the floor ahead.</summary>
    private static readonly Quaternion Look = Gpu.PitchDown(15 * MathF.PI / 180);

    /// <summary>The panel's left edge, in m from the eye, and its front face's depth.</summary>
    private const float EdgeX = -0.5f,
        FrontZ = -5;

    /// <summary>A renderer of the probes' configuration <paramref name="kind"/> at <paramref name="width"/> × <paramref name="height"/>.</summary>
    internal static VulkanRenderer Renderer(string kind, int width, int height)
    {
        ScreenTrace trace = kind is "current" or "probe-rays" or "probe-rays-sum" ? ScreenTrace.Default : ScreenTrace.Default with { MaxRoughness = RaysMaxRoughness };
        string? previous = Environment.GetEnvironmentVariable(SplitVariable);
        string? previousRays = Environment.GetEnvironmentVariable(ProbeRaysVariable);
        Environment.SetEnvironmentVariable(ProbeRaysVariable, kind switch { "probe-rays" => "1", "probe-rays-sum" => "3", _ => null });
        Environment.SetEnvironmentVariable(SplitVariable, kind switch
        {
            "split" => "1",
            "split-sky" => "2",
            "split-near" => "3",
            _ => null,
        });
        try
        {
            return Gpu.Headless(
                width: width,
                height: height,
                exposure: new FixedExposure(0),
                screenTrace: trace,
                screenProbes: true,
                upscaling: new NoUpscaling()
            );
        }
        finally
        {
            Environment.SetEnvironmentVariable(SplitVariable, previous);
            Environment.SetEnvironmentVariable(ProbeRaysVariable, previousRays);
        }
    }

    /// <summary>
    /// A dark scene: the metal floor of <paramref name="roughness"/> and a glowing panel 3 m tall that stands on it, its
    /// front face 5 m ahead and its left edge 0.5 m left of the eye, 10 m wide to the right.
    /// </summary>
    private static RenderSnapshot PanelOverAFloor(VulkanRenderer renderer, float roughness)
    {
        RenderSnapshot scene = Dark();
        scene.Camera.Rotation = Look;
        scene.Camera.PreviousRotation = Look;
        scene.Instances.Add(Floor(renderer, Mirror(roughness)));
        scene.Instances.Add(
            Block(
                box: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                material: Glow(renderer, new(4, 4, 4)),
                center: new(EdgeX + 5, FloorHeight + 1.5f, FrontZ - 0.05f),
                size: new(10, 3, 0.1f)
            )
        );
        return scene;
    }

    private static float[] LuminanceOf(float[] rgba)
    {
        float[] luminance = new float[rgba.Length / 4];
        for (int i = 0; i < luminance.Length; i++)
            luminance[i] = 0.2126f * rgba[4 * i] + 0.7152f * rgba[4 * i + 1] + 0.0722f * rgba[4 * i + 2];
        return luminance;
    }

    private static void Save(string folder, string name, float[] image) =>
        File.WriteAllBytes(Path.Combine(folder, name), MemoryMarshal.AsBytes(image.AsSpan()).ToArray());

    /// <summary>
    /// The still pose of the panel at each roughness under each renderer: the HDR luminance after 64 still frames, and
    /// under the rays-only renderer also the truth, the plain mean of the resolved reflection samples of frames 4 to 63.
    /// </summary>
    [Theory]
    [InlineData(64)]
    [InlineData(77)]
    [InlineData(97)]
    [InlineData(115)]
    [InlineData(128)]
    public void ThePanelsReflectedEdge(int roughness255)
    {
        if (Environment.GetEnvironmentVariable(OutVariable) is not { Length: > 0 } root)
            return;
        string folder = Directory.CreateDirectory(Path.Combine(root, "edge")).FullName;
        WriteGeometry(folder);
        foreach (string kind in new[] { "current", "rays", "split", "split-near" })
        {
            VulkanRenderer renderer = Renderer(kind, EdgeWidth, EdgeHeight);
            try
            {
                RenderSnapshot scene = PanelOverAFloor(renderer, roughness255 / 255f);
                float[] truth = new float[EdgeWidth * EdgeHeight];
                for (int still = 0; still < StillFrames; still++)
                {
                    scene.Time += FrameHistoryTesting.FilmStep;
                    renderer.Render(scene, 1f);
                    if (kind != "rays" || still < TruthFrom)
                        continue;
                    float[] sample = LuminanceOf(renderer.ReadImage(renderer.ScreenTraceImages.Specular.Sample(0)));
                    for (int i = 0; i < truth.Length; i++)
                        truth[i] += sample[i] / (StillFrames - TruthFrom);
                }
                Save(folder, $"{kind}-{roughness255}.f32", LuminanceOf(renderer.ReadHdr()));
                if (kind == "rays")
                    Save(folder, $"truth-{roughness255}.f32", truth);
            }
            finally
            {
                Gpu.DisposeAndAssertClean(renderer);
            }
        }
    }

    /// <summary>
    /// The path tracer's dump (pt268, VulkanRenderer.DumpResearch) of the panel's still pose at each roughness, frame 63,
    /// into TERTIUS_R281_OUT/pt/r&lt;roughness255&gt;/scene.
    /// </summary>
    [Fact]
    public void ThePanelsSceneDump()
    {
        if (Environment.GetEnvironmentVariable(OutVariable) is not { Length: > 0 } root)
            return;
        foreach (int roughness255 in new[] { 64, 77, 97, 115, 128 })
        {
            string folder = Directory.CreateDirectory(Path.Combine(root, "pt", $"r{roughness255}/scene")).FullName;
            VulkanRenderer renderer = Renderer("current", EdgeWidth, EdgeHeight);
            try
            {
                RenderSnapshot scene = PanelOverAFloor(renderer, roughness255 / 255f);
                for (int still = 0; still < StillFrames; still++)
                {
                    scene.Time += FrameHistoryTesting.FilmStep;
                    renderer.Render(scene, 1f);
                }
                renderer.DumpResearch(folder, StillFrames - 1, scene: true);
            }
            finally
            {
                // The dump reads G-buffer images without the transfer usage, which the validation layers report.
                renderer.Dispose();
            }
        }
    }

    /// <summary>The pixel of the panel's reflected left edge for mirror heights 0 to 3 m, by 1 cm.</summary>
    private static void WriteGeometry(string folder)
    {
        var rows = new List<float[]>();
        for (int cm = 0; cm <= 300; cm++)
        {
            float h = cm / 100f;
            Vector2 mirror = Gpu.Project(
                point: new(EdgeX, FloorHeight - h, FrontZ),
                cameraRotation: Look,
                width: EdgeWidth,
                height: EdgeHeight
            );
            Vector2 contact = Gpu.Project(
                point: new(EdgeX, FloorHeight, FrontZ),
                cameraRotation: Look,
                width: EdgeWidth,
                height: EdgeHeight
            );
            rows.Add([h, mirror.X, mirror.Y, contact.X, contact.Y]);
        }
        File.WriteAllText(
            Path.Combine(folder, "geometry.json"),
            JsonSerializer.Serialize(new { width = EdgeWidth, height = EdgeHeight, rows })
        );
    }

    /// <summary>
    /// The walk of <see cref="GlossyFloorRenderTests"/> toward the glowing doorway under each renderer: the walked and
    /// settled luminance of its measured frames, from which the grain off the edges is read (A's from the blend of the
    /// rays' and the current's images).
    /// </summary>
    [Theory]
    [InlineData(64)]
    [InlineData(77)]
    [InlineData(97)]
    [InlineData(115)]
    [InlineData(128)]
    public void TheWalksGrainOffTheEdges(int roughness255)
    {
        if (Environment.GetEnvironmentVariable(OutVariable) is not { Length: > 0 } root)
            return;
        string folder = Directory.CreateDirectory(Path.Combine(root, "walk")).FullName;
        float roughness = roughness255 / 255f;
        var frames = new Dictionary<string, GlossyFloorRenderTests.WalkFrames>();
        foreach (string kind in new[] { "current", "rays", "split" })
            frames[kind] = GlossyFloorRenderTests.WalkOn(
                demo: () => Renderer(kind, Width, Height),
                roughness: roughness,
                readsReflection: false
            );
        float w = Math.Clamp((0.5f - roughness) / (0.5f - 0.15f), 0, 1);
        frames["blend"] = new(
            Walked: Blend(frames["rays"].Walked, frames["current"].Walked, w),
            Settled: Blend(frames["rays"].Settled, frames["current"].Settled, w),
            WalkedReflection: [],
            TrueReflection: []
        );
        var grain = frames.ToDictionary(p => p.Key, p => GlossyFloorRenderTests.GrainOffEdgesOf(p.Value));
        File.WriteAllText(Path.Combine(folder, $"grain-{roughness255}.json"), JsonSerializer.Serialize(grain));
    }

    private static Dictionary<int, float[,]> Blend(
        Dictionary<int, float[,]> rays,
        Dictionary<int, float[,]> current,
        float w
    ) =>
        rays.ToDictionary(
            p => p.Key,
            p =>
            {
                float[,] blend = new float[Height, Width];
                for (int y = 0; y < Height; y++)
                for (int x = 0; x < Width; x++)
                    blend[y, x] = w * p.Value[y, x] + (1 - w) * current[p.Key][y, x];
                return blend;
            }
        );
}
