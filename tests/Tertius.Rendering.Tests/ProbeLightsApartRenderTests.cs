using System.Numerics;
using Tertius.Testing;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The screen probes' per-pixel filter keeps its two lights, the diffuse light and the reflection, apart: each has its
/// own moved mark, its own hold after the mark and its own noise in its box (THE BOX, THE MOTION and THE HOLD in
/// screen_probe_temporal.comp, THE FOLLOW WEIGHT in screen_probe_integrate.comp, #258, #270, #275). A still, level eye
/// looks at a glossy metal floor in the dark. In the tests of the marks, a black block appears for one frame's mark: a
/// new instance marks the probes' cells that see it. Some frames later, the block's material turns to a glow, which no
/// mark tells the filter. A light that its hold still holds takes that glow by the moved blend of 2 frames, about half
/// of it on the first frame. A light that no hold holds takes it through its box, which raises the short history at
/// most to twice its level and 0.02 per frame, a few hundredths of it. The tests read each light apart, from the
/// history that the composite reads (<see cref="VulkanRenderer.ReadScreenProbeDiffuse"/>): the diffuse light from its
/// RGB, the reflection from its packed word.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ProbeLightsApartRenderTests(ITestOutputHelper output)
{
    private static VulkanRenderer Demo() =>
        Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: true
        );

    /// <summary>The floor's roughness, #257's boarding floor's: its reflection reads only the probes' cells around the mirror direction.</summary>
    private const float GlossyRoughness = 97 / 255f;

    /// <summary>The frames before the block appears and after its glow turns on, for the probes' cache and every history to settle.</summary>
    private const int SettlingFrames = 64;

    /// <summary>
    /// The panel: 6 m wide and 3 m tall, 10 m ahead of the eye, in the mirror direction of the floor ahead. Both lights
    /// of the floor below it read it, so its mark marks both.
    /// </summary>
    private static readonly Vector3 PanelCenter = new(0, 0.5f, -10),
        PanelSize = new(6, 3, 0.2f);

    /// <summary>
    /// The slab: 6 m by 6 m, 4 m above the floor, over the eye, from 2 m ahead of it to 4 m behind it. The eye does not
    /// see it. The floor ahead sees it high and behind its probes, far outside the 3 × 3 cells around the mirror
    /// direction that the reflection of this roughness reads (THE MOVED MARK in screen_probe_integrate.comp), so its
    /// mark marks only the diffuse light.
    /// </summary>
    private static readonly Vector3 SlabCenter = new(0, 2.5f, 1),
        SlabSize = new(6, 0.2f, 6);

    /// <summary>The floor's pixels whose reflection shows the panel: the rows and columns of the measure.</summary>
    private const int Top = 255,
        Bottom = 325,
        Left = 260,
        Right = 380;

    /// <summary>The least share of the new glow that a held light takes on the glow's first frame: the moved blend gives about 1/2.</summary>
    private const float HeldShare = 0.35f;

    /// <summary>The most share of the new glow that a light that no hold holds takes on the glow's first frame: its box gives a few hundredths.</summary>
    private const float BoxShare = 0.1f;

    // ---------------------------------------------------------------------------------------------------------------
    // A mark of both lights: the panel appears in the mirror direction.
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The panel appears black, so its mark marks the floor's reflection for one frame, and its glow turns on 1, 2 or 3
    /// frames later. The reflection's hold holds it for the 3 frames after its marked frame, so it takes about half of
    /// the glow on the glow's first frame (THE HOLD). A hold that ended a frame early would leave the third frame to
    /// the box. Main reads 0.54, 0.45 and 0.54.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void AReflectionMarkedForOneFrameFollowsAGlowThatTurnsOnWithinTheThreeFramesAfter(int framesAfter)
    {
        GlowShares shares = SharesOfTheGlow(slabMarks: false, framesAfter: framesAfter);
        Report($"panel's mark, glow {framesAfter} frames after: reflection takes {shares.Reflection:F3}");
        shares
            .Reflection.Should()
            .BeGreaterThanOrEqualTo(HeldShare, "the reflection's hold holds the 3 frames after its marked frame");
    }

    /// <summary>
    /// The panel appears black, so its mark marks the floor's reflection for one frame, and its glow turns on 4 frames
    /// later. The reflection's hold has ended, so the box takes the glow, a few hundredths of it on its first frame. A
    /// hold one frame longer would take about half. Main reads 0.004.
    /// </summary>
    [Fact]
    public void AReflectionMarkedForOneFrameLeavesAGlowThatTurnsOnOnTheFourthFrameAfterToItsBox()
    {
        GlowShares shares = SharesOfTheGlow(slabMarks: false, framesAfter: 4);
        Report($"panel's mark, glow 4 frames after: reflection takes {shares.Reflection:F3}");
        shares
            .Reflection.Should()
            .BeLessThanOrEqualTo(BoxShare, "the reflection's hold ends 3 frames after its marked frame");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // A mark of the diffuse light alone: the slab appears over and behind the eye.
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The panel stands black from the start, and the slab appears black over and behind the eye, so its mark marks
    /// only the floor's diffuse light, for one frame. The glow of both turns on 1, 2 or 3 frames later. The diffuse
    /// light's own hold holds it, so it takes about half of the glow on the glow's first frame, though the reflection
    /// holds no weight. Main reads 0.52, 0.49 and 0.53.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ADiffuseLightMarkedAloneForOneFrameFollowsAGlowThatTurnsOnWithinTheThreeFramesAfter(int framesAfter)
    {
        GlowShares shares = SharesOfTheGlow(slabMarks: true, framesAfter: framesAfter);
        Report($"slab's mark, glow {framesAfter} frames after: diffuse light takes {shares.Diffuse:F3}");
        shares
            .Diffuse.Should()
            .BeGreaterThanOrEqualTo(
                HeldShare,
                "the diffuse light's own hold holds the 3 frames after its marked frame"
            );
    }

    /// <summary>
    /// The slab's mark marks only the floor's diffuse light, for one frame, and the glow turns on 4 frames later. The
    /// diffuse light's hold has ended, so its box takes the glow. Main reads 0.011.
    /// </summary>
    [Fact]
    public void ADiffuseLightMarkedAloneForOneFrameLeavesAGlowThatTurnsOnOnTheFourthFrameAfterToItsBox()
    {
        GlowShares shares = SharesOfTheGlow(slabMarks: true, framesAfter: 4);
        Report($"slab's mark, glow 4 frames after: diffuse light takes {shares.Diffuse:F3}");
        shares
            .Diffuse.Should()
            .BeLessThanOrEqualTo(BoxShare, "the diffuse light's hold ends 3 frames after its marked frame");
    }

    /// <summary>
    /// The slab's mark marks only the floor's diffuse light, and the panel's glow, in the mirror direction, turns on
    /// the frame after. The reflection holds no weight of the diffuse light's mark, so its box takes the panel's glow.
    /// Main reads 0.002.
    /// </summary>
    [Fact]
    public void AMarkOfTheDiffuseLightAloneLeavesTheReflectionToItsBox()
    {
        GlowShares shares = SharesOfTheGlow(slabMarks: true, framesAfter: 1);
        Report($"slab's mark, glow 1 frame after: reflection takes {shares.Reflection:F3}");
        shares.Reflection.Should().BeLessThanOrEqualTo(BoxShare, "the slab marks no cell that the reflection reads");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Each light's box reads its own noise.
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The small lamps over and behind the eye: four cubes of 15 cm, 3.5 m above the floor, that glow 50 times brighter
    /// than the panel. The floor's diffuse light takes them through few of its probes' rays, so it is noisy. Its
    /// reflection reads only the cells around the mirror direction, which hold the panel's even glow, so it is calm.
    /// </summary>
    private static readonly Vector3[] SmallLamps = [new(-3, 2, 1), new(-1, 2, 1), new(1, 2, 1), new(3, 2, 1)];

    /// <summary>The frames after the panel's glow steps up at which the reflection's share is read.</summary>
    private const int StepFrames = 12;

    /// <summary>
    /// The least share of the panel's step that the calm reflection takes in <see cref="StepFrames"/> frames: its box,
    /// which its own small noise keeps narrow, cuts its long history. Main reads 0.59. With the diffuse light's noise,
    /// the box stays wide, and the long history of 48 frames took 0.24 (#272's S08).
    /// </summary>
    private const float OwnBoxShare = 0.4f;

    /// <summary>
    /// The panel glows from the start, and the small lamps over and behind the eye make the floor's diffuse light noisy
    /// while its reflection stays calm. The panel's glow doubles, which marks nothing. The reflection's box reads the
    /// reflection's own noise, so it is narrow, the step leaves it, and the reflection takes at least <see
    /// cref="OwnBoxShare"/> of the step in <see cref="StepFrames"/> frames (THE BOX in screen_probe_temporal.comp).
    /// </summary>
    [Fact]
    public void ACalmReflectionBesideANoisyDiffuseLightFollowsAStepOfItsLightThroughItsOwnBox()
    {
        VulkanRenderer renderer = Demo();
        try
        {
            RenderSnapshot scene = Dark();
            scene.Instances.Add(Floor(renderer, Mirror(GlossyRoughness)));
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: Glow(renderer, new(4, 4, 4)),
                    position: PanelCenter,
                    scale: PanelSize,
                    radius: PanelSize.Length() / 2,
                    entity: 2,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            MaterialId lamp = Glow(renderer, new(200, 200, 200));
            for (int i = 0; i < SmallLamps.Length; i++)
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: lamp,
                        position: SmallLamps[i],
                        scale: new(0.15f),
                        radius: 0.15f,
                        entity: (uint)(4 + i),
                        chainDepth: TestChains.CamerasFrame
                    )
                );
            for (int frame = 0; frame < 2 * SettlingFrames; frame++)
                Step(renderer, scene);
            float before = MeanReflection(renderer, scene);
            RenderInstance panel = scene.Instances[1];
            panel.Material = Glow(renderer, new(8, 8, 8));
            scene.Instances[1] = panel;
            for (int frame = 0; frame < StepFrames; frame++)
                Step(renderer, scene);
            float stepped = LightsOf(renderer).Reflection;
            for (int frame = 0; frame < 2 * SettlingFrames; frame++)
                Step(renderer, scene);
            float settled = MeanReflection(renderer, scene);
            float share = (stepped - before) / (settled - before);
            Report($"the calm reflection takes {share:F3} of the step in {StepFrames} frames");
            share.Should().BeGreaterThanOrEqualTo(OwnBoxShare, "the reflection's box reads the reflection's own noise");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>The frames whose mean gives the light before the step and the settled light.</summary>
    private const int MeanFrames = 8;

    /// <summary>
    /// The mean reflection over the measured pixels in the next <see cref="MeanFrames"/> frames, so that the
    /// reflection's own small noise does not move the step's two ends.
    /// </summary>
    private static float MeanReflection(VulkanRenderer renderer, RenderSnapshot scene)
    {
        float mean = 0;
        for (int frame = 0; frame < MeanFrames; frame++)
        {
            Step(renderer, scene);
            mean += LightsOf(renderer).Reflection / MeanFrames;
        }
        return mean;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The follow weight falls with the share of the probes that see a mark.
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The wall: 10 cm thick, 6 m tall and 28 m long, along the eye's line of sight from 2 m ahead. The eye sees it
    /// edge on, as a narrow strip down the middle of the floor. It hides each side of the floor from the other.
    /// </summary>
    private static readonly Vector3 WallCenter = new(0, 1.5f, -16),
        WallSize = new(0.1f, 6, 28);

    /// <summary>The two panels beside the wall, 4 m wide and 3 m tall, 10 m ahead: the left one appears, the right one stands.</summary>
    private static readonly Vector3 LeftPanelCenter = new(-4, 0.5f, -10),
        RightPanelCenter = new(4, 0.5f, -10),
        SidePanelSize = new(4, 3, 0.2f);

    /// <summary>The floor rows of the measure beside the wall: the floor from about 3.1 m to 4.2 m ahead.</summary>
    private const int WallTop = 290,
        WallBottom = 330;

    /// <summary>The band of the measure on each side of the wall, in pixels from the wall's face on the screen.</summary>
    private const int BandFrom = 12,
        BandTo = 24;

    /// <summary>
    /// The most share of the glow that the diffuse light takes in the band right of the wall, whose probes do not see
    /// the left panel. Main reads 0.033. Without the share part of the follow weight, every pixel that any marking
    /// probe reaches followed in full, and the band took 0.21 (#278's mutant).
    /// </summary>
    private const float FarBandShare = 0.12f;

    /// <summary>
    /// A wall along the eye's line of sight hides the left side of the floor from the right. The left panel appears
    /// black, so its mark marks the diffuse light of the probes on the left only, and the right panel stands black from
    /// the start. Both glow the frame after. A pixel's follow weight grows with the share of the probes around it that
    /// mark its light, up to the moved share MovedFull (THE FOLLOW WEIGHT in screen_probe_integrate.comp). So the
    /// diffuse light left of the wall follows the glow, and 12 to 24 pixels right of the wall, where only the few left
    /// probes near the wall reach, it follows by their small share. Without the share's part, every pixel that any
    /// marking probe reaches would follow in full up to the reach's edge. The test reads one band on each side: it
    /// does not measure the weight's fall from pixel to pixel inside the band.
    /// </summary>
    [Fact]
    public void BesideAWallThatHidesAMarkFromSomeProbesTheDiffuseLightFollowsByTheShareOfProbesThatSeeIt()
    {
        VulkanRenderer renderer = Demo();
        try
        {
            RenderSnapshot scene = Dark();
            scene.Instances.Add(Floor(renderer, Mirror(GlossyRoughness)));
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId black = Glow(renderer, Vector3.Zero);
            // The entities rise in the order of the instances, so that each has an identity (MotionJoin).
            RenderInstance Block(Vector3 center, Vector3 size, uint entity) =>
                Gpu.Instance(
                    mesh: box,
                    material: black,
                    position: center,
                    scale: size,
                    radius: size.Length() / 2,
                    entity: entity,
                    chainDepth: TestChains.CamerasFrame
                );
            scene.Instances.Add(Block(WallCenter, WallSize, 2));
            scene.Instances.Add(Block(RightPanelCenter, SidePanelSize, 3));
            for (int frame = 0; frame < SettlingFrames; frame++)
                Step(renderer, scene);
            scene.Instances.Add(Block(LeftPanelCenter, SidePanelSize, 4));
            Step(renderer, scene);
            float[] before = DiffuseOf(renderer);
            MaterialId glow = Glow(renderer, new(4, 4, 4));
            for (int i = 2; i < scene.Instances.Count; i++)
            {
                RenderInstance panel = scene.Instances[i];
                panel.Material = glow;
                scene.Instances[i] = panel;
            }
            Step(renderer, scene);
            float[] first = DiffuseOf(renderer);
            for (int frame = 0; frame < SettlingFrames; frame++)
                Step(renderer, scene);
            float[] settled = DiffuseOf(renderer);
            float near = BandShare(new(Before: before, First: first, Settled: settled), side: -1);
            float far = BandShare(new(Before: before, First: first, Settled: settled), side: 1);
            Report($"left of the wall the diffuse light takes {near:F3} of the glow, right of it {far:F3}");
            near.Should().BeGreaterThanOrEqualTo(HeldShare, "the probes left of the wall see the new panel");
            far.Should().BeLessThanOrEqualTo(FarBandShare, "few of the probes that reach right of the wall see it");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>The diffuse light of each pixel before the glow, on its first frame, and settled.</summary>
    private readonly record struct DiffuseFrames(float[] Before, float[] First, float[] Settled);

    /// <summary>
    /// The share of the glow that the diffuse light takes on the glow's first frame in the band from
    /// <see cref="BandFrom"/> to <see cref="BandTo"/> pixels beside the wall's face, on the left for a
    /// <paramref name="side"/> of −1 and on the right for 1.
    /// </summary>
    private static float BandShare(DiffuseFrames frames, int side)
    {
        float taken = 0,
            change = 0;
        for (int y = WallTop; y <= WallBottom; y++)
        {
            // The wall's face on this side at the depth of the floor that the row shows.
            float depth = -FloorHeight / MathF.Tan(Gpu.Fov / 2) / ((y + 0.5f) / (Height / 2f) - 1);
            float face = Gpu.Project(
                point: new(side * WallSize.X / 2, FloorHeight, -depth),
                width: Width,
                height: Height
            ).X;
            for (int d = BandFrom; d < BandTo; d++)
            {
                int at = y * Width + (int)MathF.Floor(face + side * d);
                taken += frames.First[at] - frames.Before[at];
                change += frames.Settled[at] - frames.Before[at];
            }
        }
        return taken / change;
    }

    /// <summary>The luminance of the diffuse light of each pixel, from the history of the last frame.</summary>
    private static float[] DiffuseOf(VulkanRenderer renderer)
    {
        float[] history = renderer.ReadScreenProbeDiffuse();
        float[] diffuse = new float[Width * Height];
        for (int at = 0; at < diffuse.Length; at++)
            diffuse[at] = Luminance(new(history[4 * at], history[4 * at + 1], history[4 * at + 2]));
        return diffuse;
    }

    /// <summary>The shares of the new glow that the floor's two lights take on the glow's first frame.</summary>
    private readonly record struct GlowShares(float Diffuse, float Reflection);

    /// <summary>
    /// The shares of the new glow that the floor's diffuse light and reflection take on the first frame of the glow,
    /// <paramref name="framesAfter"/> frames after the marked frame: the frame's light over the light that the glow
    /// settles to, above the light before it. Without <paramref name="slabMarks"/>, the panel appears black on the
    /// marked frame. With it, the panel stands black from the start and the slab appears black on the marked frame. On
    /// the glow's frame both blocks that stand take the glow, which marks nothing.
    /// </summary>
    private static GlowShares SharesOfTheGlow(bool slabMarks, int framesAfter)
    {
        VulkanRenderer renderer = Demo();
        try
        {
            RenderSnapshot scene = Dark();
            scene.Instances.Add(Floor(renderer, Mirror(GlossyRoughness)));
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId black = Glow(renderer, Vector3.Zero);
            // Each block's own entity gives it an identity apart from the floor's, so its first frame is new.
            RenderInstance panel = Gpu.Instance(
                mesh: box,
                material: black,
                position: PanelCenter,
                scale: PanelSize,
                radius: PanelSize.Length() / 2,
                entity: 2,
                chainDepth: TestChains.CamerasFrame
            );
            if (slabMarks)
                scene.Instances.Add(panel);
            for (int frame = 0; frame < SettlingFrames; frame++)
                Step(renderer, scene);
            scene.Instances.Add(
                slabMarks
                    ? Gpu.Instance(
                        mesh: box,
                        material: black,
                        position: SlabCenter,
                        scale: SlabSize,
                        radius: SlabSize.Length() / 2,
                        entity: 3,
                        chainDepth: TestChains.CamerasFrame
                    )
                    : panel
            );
            for (int frame = 0; frame < framesAfter; frame++)
                Step(renderer, scene);
            Lights before = LightsOf(renderer);
            MaterialId glow = Glow(renderer, new(4, 4, 4));
            for (int i = 1; i < scene.Instances.Count; i++)
            {
                RenderInstance block = scene.Instances[i];
                block.Material = glow;
                scene.Instances[i] = block;
            }
            Step(renderer, scene);
            Lights first = LightsOf(renderer);
            for (int frame = 0; frame < SettlingFrames; frame++)
                Step(renderer, scene);
            Lights settled = LightsOf(renderer);
            return new(
                Diffuse: (first.Diffuse - before.Diffuse) / (settled.Diffuse - before.Diffuse),
                Reflection: (first.Reflection - before.Reflection) / (settled.Reflection - before.Reflection)
            );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static void Step(VulkanRenderer renderer, RenderSnapshot scene)
    {
        scene.Time += FrameHistoryTesting.FilmStep;
        renderer.Render(scene, 1f);
    }

    /// <summary>The mean luminance of the floor's two lights over the measured pixels, in the history's units.</summary>
    private readonly record struct Lights(float Diffuse, float Reflection);

    /// <summary>
    /// The mean luminance of the diffuse light and of the reflection over the measured pixels, from the history of the
    /// last frame. The fixed exposure of 0 stops makes the reflection's stored unit physical.
    /// </summary>
    private static Lights LightsOf(VulkanRenderer renderer)
    {
        float[] history = renderer.ReadScreenProbeDiffuse();
        float diffuse = 0,
            reflection = 0;
        for (int y = Top; y <= Bottom; y++)
        for (int x = Left; x <= Right; x++)
        {
            int at = 4 * (y * Width + x);
            diffuse += Luminance(new(history[at], history[at + 1], history[at + 2]));
            reflection += Luminance(SharedExponent(BitConverter.SingleToUInt32Bits(history[at + 3])));
        }
        int pixels = (Bottom - Top + 1) * (Right - Left + 1);
        return new(Diffuse: diffuse / pixels, Reflection: reflection / pixels);
    }

    private static float Luminance(Vector3 rgb) => 0.2126f * rgb.X + 0.7152f * rgb.Y + 0.0722f * rgb.Z;

    /// <summary>The RGB of a shared-exponent word (shared_exponent.glsl): 9 bits of mantissa per channel and a 5-bit exponent.</summary>
    private static Vector3 SharedExponent(uint word) =>
        new Vector3(word & 0x1FF, (word >> 9) & 0x1FF, (word >> 18) & 0x1FF) * MathF.Pow(2, (int)(word >> 27) - 24);

    private void Report(string line)
    {
        output.WriteLine(line);
        TestReport.Write(line);
    }
}
