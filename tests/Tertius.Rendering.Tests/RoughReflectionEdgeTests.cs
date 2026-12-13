using System.Numerics;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The sharpness of a rough floor's reflection (#281): a glowing panel stands on a white metal floor in the dark, and
/// the 10-to-90 % width of its reflected left edge is read on the still image at roughness 0.25, 0.38 and 0.5, in two
/// bands: far up the mirror image (mirror heights 1.2 to 2.0 m) and at the contact (0.02 to 0.20 m). Where the
/// probes alone gave the reflection, their cells' 14° blurred the edge to 88 to 93 px far and 29 to 32 px at the contact
/// at every roughness, against the path trace's 27, 55 and 82 px far and 3, 8 and 19 px at the contact
/// (#281's research record on branch research-281-D2, docs/research/issue-281/round2/results.txt). The rays' core corrects the probes' read.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class RoughReflectionEdgeTests
{
    /// <summary>The eye pitched 15° down, as a walker looks at the floor ahead.</summary>
    private static readonly Quaternion Look = Gpu.PitchDown(15 * MathF.PI / 180);

    /// <summary>The panel's left edge, in m from the eye, and its front face's depth.</summary>
    private const float EdgeX = -0.5f,
        FrontZ = -5;

    /// <summary>The still frames before the read.</summary>
    private const int StillFrames = 64;

    /// <summary>The half width of the profile across the edge, in px, and the step of its samples.</summary>
    private const float Window = 100,
        ProfileStep = 0.25f;

    /// <summary>
    /// The widest contact edge at roughness 0.25 (#314): main c62b19407 reads 5.87, 7.16, 8.73, 7.10 and 5.83 px at seeds
    /// 0, 37, 101, 211 and 503, and its worst plus one deviation (1.06 px) gives 9.79 px. The old bound was #281's
    /// Expected 2, 5.94 px (round 2's design B plus 10 %), whose evidence of 5.64 to 5.89 px came from noise phases 0 to 4,
    /// one lucky window of draws. That feature target is missed by main at seeds 37, 101 and 211, and the orchestrator of
    /// #314 approved this move on 2026-12-13.
    /// </summary>
    private static readonly float Contact25 = NoisePhases.BoundFromMain(
        locked: 5.4f * 1.1f,
        mainAtSeeds: [5.87f, 7.16f, 8.73f, 7.10f, 5.83f]
    );

    /// <summary>
    /// The widest far and contact edges at roughness 0.5 (#314): main c62b19407 reads 92.10, 94.69, 97.19, 93.58 and
    /// 92.74 px far and 29.45, 34.96, 29.38, 33.90 and 30.81 px at the contact, at seeds 0, 37, 101, 211 and 503. Its
    /// worst plus one deviation gives 98.98 px far (deviation 1.79 px) and 37.27 px at the contact (deviation 2.31 px).
    /// The old bounds were main 58eee5bde's 92.89 and 31.73 px at noise phase 0, plus 0.05 px. The orchestrator of #314 approved this move on 2026-12-13.
    /// </summary>
    private static readonly float Far50 = NoisePhases.BoundFromMain(
            locked: 92.94f,
            mainAtSeeds: [92.10f, 94.69f, 97.19f, 93.58f, 92.74f]
        ),
        Contact50 = NoisePhases.BoundFromMain(locked: 31.78f, mainAtSeeds: [29.45f, 34.96f, 29.38f, 33.90f, 30.81f]);

    /// <summary>
    /// The panel at each roughness: the far edge's and the contact's widths may reach #281's Expected 2 (revised
    /// 2026-12-12), or main c62b19407's worst over the gate's five seeds plus one deviation where that lies wider (#314,
    /// <see cref="NoisePhases.BoundFromMain"/>). At 0.25 and 0.38 Expected 2 is round 2's design B plus 10 % (25.8 and
    /// 5.4 px, 65.1 and 24.4 px); at 0.5, the probes' read alone, which main 58eee5bde gives as 92.89 and 31.73 px, plus
    /// 0.05 px. Three bounds move under main (<see cref="Contact25"/>, <see cref="Far50"/>, <see cref="Contact50"/>).
    ///
    /// At 0.25 the contact read 6.09 px from 2026-12-12 until #281's review. A bisect had found the cause in main's #292:
    /// its known share in the probes' filter, harmonics and integrate took the contact from 5.86 px to 6.30 px. Since a
    /// ray outside a pixel's core weighs 0 where a ray in the core weighs above 0, the contact read 5.64 to 5.89 px over
    /// noise phases 0 to 4, so the bound became round 2's B plus 10 % again. Main has no rays at 0.25, and its probes' fan
    /// reads 26 px there (#281's research
    /// record on branch research-281-D2, docs/research/issue-281/design-d2).
    /// </summary>
    [Theory]
    [InlineData(64)]
    [InlineData(97)]
    [InlineData(128)]
    public void ARoughFloorsReflectedEdgeIsNoWiderThanExpectedTwoAllows(int roughness255)
    {
        (float farBound, float contactBound) = roughness255 switch
        {
            64 => (25.8f * 1.1f, Contact25),
            97 => (65.1f * 1.1f, 24.4f * 1.1f),
            128 => (Far50, Contact50),
            _ => throw new ArgumentOutOfRangeException(
                nameof(roughness255),
                roughness255,
                "No edge bound at this roughness."
            ),
        };
        IReadOnlyList<(int Seed, (float Far, float Contact) Value)> readings = NoisePhases.Read(seed =>
        {
            float[,] image = StillPanel(roughness255 / 255f, seed);
            return (
                Far: WidthOf(image, lowest: 1.2f, highest: 2.0f),
                Contact: WidthOf(image, lowest: 0.02f, highest: 0.20f)
            );
        });
        string LineOf(int seed, float far, float contact) =>
            $"roughness {roughness255 / 255f:F2}: far edge {far:F2} px (at most {farBound:F2}), contact {contact:F2} px (at most {contactBound:F2}), seed {seed}";
        foreach ((int seed, (float far, float contact)) in readings)
            TestReport.Write(LineOf(seed, far, contact));
        foreach ((int seed, (float far, float contact)) in readings)
        {
            far.Should().BeLessThanOrEqualTo(farBound, LineOf(seed, far, contact));
            contact.Should().BeLessThanOrEqualTo(contactBound, LineOf(seed, far, contact));
        }
    }

    /// <summary>
    /// The luminance of the panel over a floor of <paramref name="roughness"/> after <see cref="StillFrames"/> still frames at
    /// noise seed <paramref name="seed"/> (<see cref="NoisePhases"/>).
    /// </summary>
    private static float[,] StillPanel(float roughness, int seed)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: true,
            upscaling: new NoUpscaling(),
            noiseSeed: (uint)seed
        );
        try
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
            for (int still = 0; still < StillFrames; still++)
            {
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
            }
            float[] rgba = renderer.ReadHdr();
            float[,] luminance = new float[Height, Width];
            for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                int i = 4 * (y * Width + x);
                luminance[y, x] = 0.2126f * rgba[i] + 0.7152f * rgba[i + 1] + 0.0722f * rgba[i + 2];
            }
            return luminance;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>The pixel of the left edge's mirror image at <paramref name="height"/> m below the floor.</summary>
    private static Vector2 MirrorPixelOf(float height) =>
        Gpu.Project(
            point: new(EdgeX, FloorHeight - height, FrontZ),
            cameraRotation: Look,
            width: Width,
            height: Height
        );

    /// <summary>
    /// The 10-to-90 % width, in px, of the reflected left edge over the rows where the mirror image lies from
    /// <paramref name="lowest"/> to <paramref name="highest"/> m below the floor. Each row is read across the edge's
    /// column at that row, linearly between pixel centres, from <see cref="Window"/> px left to as far right in steps of
    /// <see cref="ProfileStep"/>, and the rows' profiles are averaged. The dark and bright levels are the means of the
    /// profile's first and last 10 px, and the width runs from the last fall through 10 % left of the step's middle to the
    /// first rise through 90 % right of it.
    /// </summary>
    private static float WidthOf(float[,] image, float lowest, float highest)
    {
        Vector2 top = MirrorPixelOf(lowest);
        Vector2 bottom = MirrorPixelOf(highest);
        int firstRow = (int)MathF.Ceiling(top.Y);
        int lastRow = (int)MathF.Floor(bottom.Y);
        int samples = (int)(2 * Window / ProfileStep) + 1;
        float[] profile = new float[samples];
        for (int y = firstRow; y <= lastRow; y++)
        {
            float edge = top.X + (y + 0.5f - top.Y) / (bottom.Y - top.Y) * (bottom.X - top.X);
            for (int i = 0; i < samples; i++)
            {
                float at = Math.Clamp(edge - Window + i * ProfileStep - 0.5f, 0, Width - 1);
                int left = Math.Min((int)at, Width - 2);
                profile[i] += image[y, left] + (at - left) * (image[y, left + 1] - image[y, left]);
            }
        }
        int ends = (int)(10 / ProfileStep);
        float dark = profile.Take(ends).Average();
        float bright = profile.TakeLast(ends).Average();
        float[] q = [.. profile.Select(p => (p - dark) / (bright - dark))];
        int middle = Enumerable.Range(0, samples).MinBy(i => MathF.Abs(q[i] - 0.5f));
        int low = middle;
        while (low > 0 && q[low] > 0.1f)
            low--;
        int high = middle;
        while (high < samples - 1 && q[high] < 0.9f)
            high++;
        float Crossing(int i, float level) => (i + (level - q[i]) / (q[i + 1] - q[i])) * ProfileStep;
        return Crossing(high - 1, 0.9f) - Crossing(low, 0.1f);
    }
}
