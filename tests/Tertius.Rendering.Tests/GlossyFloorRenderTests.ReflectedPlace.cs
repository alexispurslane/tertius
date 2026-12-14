using System.Numerics;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

public sealed partial class GlossyFloorRenderTests
{
    // ---------------------------------------------------------------------------------------------------------------
    // Where the reflection history takes its place under the walk (#385): the doorway's walk spread and walked shards
    // against main, the lamps' smear above and beside their streaks, and the hit distance that places the history.
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>The first and the last walk frame whose spread over the noise seeds the walk spread reads.</summary>
    private const int SpreadFirstFrame = 30,
        SpreadLastFrame = 56;

    /// <summary>
    /// Main 661ae5f06's walk spread (<see cref="WalkSpreadOf"/>) at roughness 0.2, 0.25 and 0.3: one value from all five
    /// noise seeds, rounded up in its fourth significant digit. Main reads 0.014904, 0.0088911 and 0.0056204.
    /// </summary>
    private const float MainWalkSpread20 = 0.01491f,
        MainWalkSpread25 = 0.008892f,
        MainWalkSpread30 = 0.005621f;

    /// <summary>
    /// Main 661ae5f06's walked dark shard pixels (<see cref="DarkShardsOf"/>) at seeds 0, 37, 101, 211 and 503, at
    /// roughness 0.2, 0.25 and 0.3.
    /// </summary>
    private static readonly float[] MainWalkedShards20 = [9, 4, 3, 8, 3],
        MainWalkedShards25 = [7, 6, 7, 7, 6],
        MainWalkedShards30 = [10, 10, 10, 21, 17];

    /// <summary>The walk's frame at which the smear reads the walked image: the last frame of #290's walk.</summary>
    private const int SmearFrame = 79;

    /// <summary>The still frames after the walk, at the pose of <see cref="SmearFrame"/>, after which the smear reads the still image.</summary>
    private const int SmearStillFrames = 256;

    /// <summary>How many columns to each side of a lamp's reflection the smear's window reaches.</summary>
    private const int SmearHalfWidth = 45;

    /// <summary>
    /// How many rows above and below the lamp's contact row the smear's window reaches. The rows above hold the floor
    /// behind the lamp, where #290's variant V drew a diagonal trail toward the doorway that a window from the contact row
    /// down did not see.
    /// </summary>
    private const int SmearRowsAbove = 45,
        SmearRowsBelow = 76;

    /// <summary>The share of the still window's brightest floor light from which a floor pixel lies in the still's lit region.</summary>
    private const float SmearLitShare = 0.1f;

    /// <summary>How many steps to its four neighbors the still's lit region grows, so that its edge's own noise stays out of the smear.</summary>
    private const int SmearGrowth = 2;

    /// <summary>
    /// Main 661ae5f06's smear (<see cref="SmearOf"/>) at seeds 0, 37, 101, 211 and 503, at roughness 0.2 and 0.25.
    /// </summary>
    private static readonly float[] MainSmear20 = [0.0258f, 0.0174f, 0.0260f, 0.0216f, 0.0224f],
        MainSmear25 = [0.0356f, 0.0071f, 0.0227f, 0.0246f, 0.0293f];

    /// <summary>The walk spread at <paramref name="roughness255"/>, or main's.</summary>
    private static float MainWalkSpreadAt(int roughness255) =>
        roughness255 switch
        {
            51 => MainWalkSpread20,
            64 => MainWalkSpread25,
            77 => MainWalkSpread30,
            _ => throw new ArgumentOutOfRangeException(nameof(roughness255), roughness255, "No main value here."),
        };

    /// <summary>
    /// The doorway foot's walk spread over the noise seeds at <paramref name="roughness255"/>: in each walk frame from
    /// <see cref="SpreadFirstFrame"/> to <see cref="SpreadLastFrame"/>, each pixel's sample standard deviation over the
    /// five seeds' walked light at that frame, each image first averaged over 3 × 3 pixels, as a root mean square over the
    /// doorway's foot band (<see cref="FootBandOf"/>) of the five seeds' mean, over the band's plateau. The mean over
    /// those frames. The renderer gives the same bits for the same frames, so the seeds are how the spread of the light
    /// that a walker sees from one walk to the next shows: the grain and the blotches that move with the noise.
    /// </summary>
    private static float WalkSpreadOf(int roughness255)
    {
        Dictionary<int, float[,]>[] walks =
        [
            .. NoisePhases.Seeds.Select(seed =>
                WalkedLight(roughness: roughness255 / 255f, seed: seed, first: SpreadFirstFrame, last: SpreadLastFrame)
            ),
        ];
        float sum = 0;
        for (int frame = SpreadFirstFrame; frame <= SpreadLastFrame; frame++)
        {
            float[][,] blurred = [.. walks.Select(walk => Blurred(walk[frame]))];
            float[,] mean = new float[Height, Width];
            foreach (float[,] walked in walks.Select(walk => walk[frame]))
                for (int y = 0; y < Height; y++)
                for (int x = 0; x < Width; x++)
                    mean[y, x] += walked[y, x] / walks.Length;
            bool[,] band = FootBandOf(mean, frame, out float plateau);
            double squares = 0;
            int count = 0;
            foreach ((int x, int y) in FloorPixels(frame).Where(p => band[p.Y, p.X]))
            {
                float average = blurred.Average(image => image[y, x]);
                squares +=
                    blurred.Sum(image => (image[y, x] - average) * (image[y, x] - average)) / (blurred.Length - 1);
                count++;
            }
            sum += (float)Math.Sqrt(squares / count) / plateau;
        }
        return sum / (SpreadLastFrame - SpreadFirstFrame + 1);
    }

    /// <summary><paramref name="image"/> averaged over the 3 × 3 pixels around each pixel, cut at the image's border.</summary>
    private static float[,] Blurred(float[,] image)
    {
        float[,] blurred = new float[Height, Width];
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
            blurred[y, x] = BoxMean(image: image, x: x, y: y, radius: 1);
        return blurred;
    }

    /// <summary>
    /// The luminance of the lit image at each walk frame from <paramref name="first"/> to <paramref name="last"/>, as the
    /// eye walks over the floor of <paramref name="roughness"/> at noise seed <paramref name="seed"/>.
    /// </summary>
    private static Dictionary<int, float[,]> WalkedLight(float roughness, int seed, int first, int last)
    {
        VulkanRenderer renderer = Demo(seed);
        try
        {
            RenderSnapshot scene = DoorwayOverAFloor(renderer, roughness);
            Dictionary<int, float[,]> walked = [];
            Vector3 previous = EyeAt(0);
            for (int frame = 0; frame <= last; frame++)
            {
                Place(scene, EyeAt(frame), previous);
                previous = EyeAt(frame);
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                if (frame >= first)
                    walked[frame] = LuminanceOf(renderer.ReadHdr());
            }
            return walked;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The lit image's luminance at walk frame <see cref="SmearFrame"/>, and after <see cref="SmearStillFrames"/> still
    /// frames at its pose, over the floor of <paramref name="roughness"/> at noise seed <paramref name="seed"/>.
    /// </summary>
    private static (float[,] Walked, float[,] Still) WalkedAndStill(float roughness, int seed)
    {
        VulkanRenderer renderer = Demo(seed);
        try
        {
            RenderSnapshot scene = DoorwayOverAFloor(renderer, roughness);
            Vector3 previous = EyeAt(0);
            for (int frame = 0; frame <= SmearFrame; frame++)
            {
                Place(scene, EyeAt(frame), previous);
                previous = EyeAt(frame);
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
            }
            float[,] walked = LuminanceOf(renderer.ReadHdr());
            for (int still = 0; still < SmearStillFrames; still++)
            {
                Place(scene, EyeAt(SmearFrame), EyeAt(SmearFrame));
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
            }
            return (walked, LuminanceOf(renderer.ReadHdr()));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>The screen row of a lamp's contact with the floor at <see cref="SmearFrame"/>: the foot of its front face, <paramref name="side"/> m across.</summary>
    private static int ContactRow(float side) =>
        (int)
            MathF.Round(
                Gpu.Project(
                    point: DoorFoot + new Vector3(side, 0, 0.075f) - EyeAt(SmearFrame),
                    cameraRotation: WalkerLook,
                    width: Width,
                    height: Height
                ).Y
            );

    /// <summary>
    /// The smear of a walk (#385): the light that the walked image <paramref name="walked"/> holds outside the lit region of
    /// the still image <paramref name="still"/>, less the still's own light there, as a share of the still's light inside
    /// it. Each lamp's window holds the floor pixels (<see cref="ShowsFloor"/>) within <see cref="SmearHalfWidth"/>
    /// columns of the lamp's reflection, from <see cref="SmearRowsAbove"/> rows above its contact row to
    /// <see cref="SmearRowsBelow"/> rows below it. The lit region holds the window's floor pixels whose still light is at
    /// least <see cref="SmearLitShare"/> of the window's brightest, grown by <see cref="SmearGrowth"/> steps. The sums run
    /// over both lamps. A history that keeps the streak's light where the streak was, or that takes a lit place's history
    /// for a pixel that the light never reaches, smears it outside the region. <paramref name="above"/> is the part of the
    /// smear above the contact rows.
    /// </summary>
    private static float SmearOf(float[,] walked, float[,] still, out float above)
    {
        float outside = 0;
        float inside = 0;
        above = 0;
        foreach (float side in LampSides)
        {
            int column = LampColumn(side, SmearFrame);
            int contact = ContactRow(side);
            List<(int X, int Y)> window = [];
            for (int y = contact - SmearRowsAbove; y <= contact + SmearRowsBelow; y++)
            for (int x = column - SmearHalfWidth; x <= column + SmearHalfWidth; x++)
                if (ShowsFloor(x, y, SmearFrame))
                    window.Add((x, y));
            float brightest = window.Max(p => still[p.Y, p.X]);
            HashSet<(int X, int Y)> lit = [.. window.Where(p => still[p.Y, p.X] >= SmearLitShare * brightest)];
            for (int step = 0; step < SmearGrowth; step++)
                lit.UnionWith([
                    .. lit.SelectMany(p =>
                        new (int X, int Y)[] { (p.X + 1, p.Y), (p.X - 1, p.Y), (p.X, p.Y + 1), (p.X, p.Y - 1) }
                    ),
                ]);
            foreach ((int x, int y) in window)
            {
                if (lit.Contains((x, y)))
                {
                    inside += still[y, x];
                    continue;
                }
                outside += walked[y, x] - still[y, x];
                if (y < contact)
                    above += walked[y, x] - still[y, x];
            }
        }
        above /= inside;
        return outside / inside;
    }

    /// <summary>The place of the reflection history under the walk (#385; tests/STYLE.md, "Long tests").</summary>
    [Collection(GpuCollection.Name)]
    public sealed class ReflectedPlaceUnderTheWalk
    {
        /// <summary>
        /// The eye walks toward the glowing doorway over a floor of roughness 0.2, 0.25 or 0.3. The doorway's foot varies
        /// over the five noise seeds no more than main's did (<see cref="WalkSpreadOf"/>, #385 criterion 1). The doorway is
        /// a bare emitter that stays in production content: its reflection takes its history from where its light comes
        /// from, so a walker sees no more of the rays' noise than main showed. #290's variant V, which placed the history
        /// by the light-weighted hit distance, more than halved main's spread.
        /// </summary>
        [Theory]
        [InlineData(51)]
        [InlineData(64)]
        [InlineData(77)]
        public void AGlossyFloorsDoorwayFootVariesOverTheNoiseSeedsNoMoreThanMainsUnderAWalkingEye(int roughness255)
        {
            float main = MainWalkSpreadAt(roughness255);

            float spread = WalkSpreadOf(roughness255);

            TestReport.Write(
                $"doorway foot walk spread {spread:F5} at roughness {roughness255 / 255f:F2}; main 661ae5f06 {main:F5}"
            );
            spread
                .Should()
                .BeLessThanOrEqualTo(main, "the doorway's walked foot varies over the seeds no more than main's");
        }

        /// <summary>
        /// The eye walks toward the glowing doorway over a floor of roughness 0.2, 0.25 or 0.3. The walked reflection holds
        /// no more dark shard pixels (<see cref="DarkShardsOf"/>) than main's, as a mean over the five noise seeds
        /// (<see cref="NoisePhases.MeanBoundFromMain"/>, #385 criterion 1). A reflected place that takes the history on one
        /// frame's agreement of its hit flips whole pixels between the two places' light.
        /// </summary>
        [Theory]
        [InlineData(51)]
        [InlineData(64)]
        [InlineData(77)]
        public void ASmoothFloorsWalkedReflectionHoldsNoMoreDarkShardsThanMainsDid(int roughness255)
        {
            float[] main = roughness255 switch
            {
                51 => MainWalkedShards20,
                64 => MainWalkedShards25,
                77 => MainWalkedShards30,
                _ => throw new ArgumentOutOfRangeException(nameof(roughness255), roughness255, "No main value here."),
            };
            float bound = NoisePhases.MeanBoundFromMain(main);

            (IReadOnlyList<(int Seed, float Value)> readings, float mean) = NoisePhases.ReadMean(seed =>
                DarkShardsOf(Walk(roughness: roughness255 / 255f, readsReflection: false, seed: seed))
            );

            foreach ((int seed, float shards) in readings)
                TestReport.Write(
                    $"walked dark shard pixels {shards:F0} at roughness {roughness255 / 255f:F2}, seed {seed}"
                );
            TestReport.Write(
                $"walked dark shard pixels {mean:F2} over the seeds at roughness {roughness255 / 255f:F2}; at most {bound:F2}, main 661ae5f06 {main.Average():F2}"
            );
            mean.Should().BeLessThanOrEqualTo(bound, "the walked reflection holds no more dark shards than main's");
        }

        /// <summary>
        /// The eye walks toward the glowing doorway over a floor of roughness 0.2 or 0.25, then stands still. Outside the
        /// still image's lit region around each lamp, above its contact row and below it, the walked image holds no more
        /// light over the still's than main's did (<see cref="SmearOf"/>, #385 criterion 2), as a mean over the five noise
        /// seeds. #290's variant V gave a pixel behind a lamp, whose rays rarely hit the lamp, the history of the lamp's
        /// mirror image on one frame's agreement of the hit, and drew a diagonal trail toward the doorway above the contact
        /// row. #290's window, which began at the contact row, read +0.040 for V against main's −0.000 at 0.2. This window
        /// reads main 661ae5f06 at +0.023, nearly all of it above the contact rows.
        /// </summary>
        [Theory]
        [InlineData(51)]
        [InlineData(64)]
        public void ALampsWalkedReflectionLeavesNoMoreLightOutsideItsStreakThanMainsDid(int roughness255)
        {
            float[] main = roughness255 == 51 ? MainSmear20 : MainSmear25;
            float bound = NoisePhases.MeanBoundFromMain(main);

            (IReadOnlyList<(int Seed, float Value)> readings, float mean) = NoisePhases.ReadMean(seed =>
            {
                (float[,] walked, float[,] still) = WalkedAndStill(roughness255 / 255f, seed);
                float smear = SmearOf(walked, still, out float above);
                TestReport.Write(
                    $"smear {smear:+0.0000;-0.0000} at roughness {roughness255 / 255f:F2}, {above:+0.0000;-0.0000} of it above the contact rows, seed {seed}"
                );
                return smear;
            });

            TestReport.Write(
                $"smear {mean:+0.0000;-0.0000} over the seeds at roughness {roughness255 / 255f:F2}; at most {bound:+0.0000;-0.0000}"
            );
            readings.Should().HaveCount(NoisePhases.Seeds.Count);
            mean.Should()
                .BeLessThanOrEqualTo(bound, "the walk leaves no more light outside the still's streak than main's");
        }
    }
}
