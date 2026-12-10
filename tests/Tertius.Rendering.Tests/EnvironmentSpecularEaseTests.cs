using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE EASED LEVELS (environment_specular_targets.glsl, #45 and #112): a drawn frame redraws a few faces of the map. The
/// specular levels that rough surfaces read move linearly from the light that the last draw showed to the new capture over
/// one turn of the faces, and the sharper levels show the capture at once. A refresh of every face shows its light at once
/// in every level. The light here is a glowing panel 15 m behind the eye, which lies on the face +Z alone.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class EnvironmentSpecularEaseTests
{
    /// <summary>The draws of one turn of a single map's faces at one face per draw.</summary>
    private const int Turn = 6;

    private const int FaceSize = 128;
    private static readonly int Levels = PrefilterLevels.Count(FaceSize);
    private static readonly int FirstEased = PrefilterLevels.FirstEased(Levels);

    private static VulkanRenderer Renderer(int facesPerFrame = 1) =>
        Gpu.Headless(
            width: 96,
            height: 64,
            environmentMap: new SceneEnvironmentMap(FaceSize: FaceSize, FacesPerFrame: facesPerFrame),
            warmUpFrames: 0
        );

    private static RenderSnapshot Space()
    {
        RenderSnapshot snapshot = EnvironmentScenes.Dark();
        snapshot.Ambient = default;
        TestChains.Of(snapshot, (1, Quaternion.Identity));
        return snapshot;
    }

    private static void AddPanel(VulkanRenderer renderer, RenderSnapshot snapshot) =>
        snapshot.Instances.Add(
            EnvironmentScenes.Square(
                plane: renderer.CreateMesh(Primitives.Plane(1f)),
                material: EnvironmentScenes.Emissive(renderer, new(20f)),
                center: 15 * Vector3.UnitZ,
                halfSize: 4,
                chainDepth: TestChains.CamerasFrame
            )
        );

    /// <summary>Draws the next frames of a running clock, 1/60 s apart, and returns the red light of the face +Z of the camera's frame's map, the last of the maps, by level.</summary>
    private static float[][] Draw(VulkanRenderer renderer, RenderSnapshot snapshot, int draws = 1)
    {
        for (int draw = 0; draw < draws; draw++)
        {
            snapshot.Time += 1.0 / 60;
            renderer.Render(snapshot, 1f);
        }
        return
        [
            .. Enumerable
                .Range(0, Levels)
                .Select(level =>
                    renderer
                        .ReadEnvironmentFace(
                            map: snapshot.Chain.Count - 1,
                            face: CubeFace.PositiveZ,
                            level: level,
                            image: EnvironmentImage.Specular
                        )
                        .Where((_, channel) => channel % 4 == 0)
                        .Select(light => (float)light)
                        .ToArray()
                ),
        ];
    }

    /// <summary>The levels of the panel's light, on the first draw of a new renderer, which draws every face.</summary>
    private static float[][] Lit()
    {
        using var scene = new Scene();
        AddPanel(scene.Renderer, scene.Snapshot);
        return Draw(scene.Renderer, scene.Snapshot);
    }

    /// <summary>A renderer and a world without light, whose disposal asserts that the validation layers stayed silent.</summary>
    private sealed class Scene(int facesPerFrame = 1) : IDisposable
    {
        public VulkanRenderer Renderer { get; } = EnvironmentSpecularEaseTests.Renderer(facesPerFrame);
        public RenderSnapshot Snapshot { get; } = Space();

        public void Dispose() => Gpu.DisposeAndAssertClean(Renderer);
    }

    /// <summary>
    /// Asserts that every texel of the levels from <paramref name="firstLevel"/> up to <paramref name="endLevel"/> shows
    /// <paramref name="share"/> of the panel's light, within 0.2% of its level's brightest texel: the levels hold halves.
    /// </summary>
    private static void ShouldShow(
        float[][] shown,
        float[][] lit,
        float share,
        int firstLevel,
        int endLevel,
        string because
    )
    {
        for (int level = firstLevel; level < endLevel; level++)
        {
            float brightest = lit[level].Max();
            brightest.Should().BeGreaterThan(0.1f, "the panel lights level {0}", level);
            float largest = shown[level].Zip(lit[level], (a, b) => MathF.Abs(a - share * b)).Max();
            largest.Should().BeLessThanOrEqualTo(2e-3f * brightest, "{0} (level {1})", because, level);
        }
    }

    private static void RoughLevelsShouldShow(float[][] shown, float[][] lit, float share, string because) =>
        ShouldShow(
            shown: shown,
            lit: lit,
            share: share,
            firstLevel: FirstEased,
            endLevel: Levels,
            because: because
        );

    [Fact]
    public void ARedrawnFaceMovesTheRoughLevelsInEqualStepsOverOneTurnOfTheFaces()
    {
        float[][] lit = Lit();
        using var scene = new Scene();
        // Draw n captures face n mod 6, so the fifth draw captures +Z.
        Draw(scene.Renderer, scene.Snapshot, draws: 4);
        AddPanel(scene.Renderer, scene.Snapshot);

        for (int draw = 1; draw <= Turn + 1; draw++)
            RoughLevelsShouldShow(
                shown: Draw(scene.Renderer, scene.Snapshot),
                lit: lit,
                share: MathF.Min(1, draw / (float)Turn),
                because: $"draw {draw} of a turn of {Turn} equal steps"
            );
    }

    [Fact]
    public void ARedrawnFaceShowsInTheSharpLevelsAtOnce()
    {
        float[][] lit = Lit();
        using var scene = new Scene();
        Draw(scene.Renderer, scene.Snapshot, draws: 4);
        AddPanel(scene.Renderer, scene.Snapshot);

        ShouldShow(
            shown: Draw(scene.Renderer, scene.Snapshot),
            lit: lit,
            share: 1,
            firstLevel: 0,
            endLevel: FirstEased,
            because: "a mirror shows one picture"
        );
    }

    [Fact]
    public void ASecondCaptureDuringAMoveStartsFromTheLightShown()
    {
        float[][] lit = Lit();
        using var scene = new Scene(facesPerFrame: 4);
        Draw(scene.Renderer, scene.Snapshot);
        AddPanel(scene.Renderer, scene.Snapshot);

        // A turn takes two draws, and draws 1 and 2 both capture +Z. The panel goes dark between them.
        float[][] first = Draw(scene.Renderer, scene.Snapshot);
        scene.Snapshot.Instances.Clear();
        float[][] second = Draw(scene.Renderer, scene.Snapshot);
        float[][] settled = Draw(scene.Renderer, scene.Snapshot);

        RoughLevelsShouldShow(shown: first, lit: lit, share: 0.5f, because: "the first move is half done");
        RoughLevelsShouldShow(shown: second, lit: lit, share: 0.25f, because: "the second starts from the light shown");
        RoughLevelsShouldShow(shown: settled, lit: lit, share: 0, because: "the latest capture has no panel");
    }

    /// <summary>With two maps and six faces per draw, a draw captures one whole map, and a turn takes two draws.</summary>
    [Fact]
    public void AWholeMapCapturedOnItsTurnMovesWhileAnotherMapDraws()
    {
        float[][] lit = Lit();
        using var scene = new Scene(facesPerFrame: 6);
        TestChains.Of(scene.Snapshot, (1, Quaternion.Identity), (0, Quaternion.Identity));
        Draw(scene.Renderer, scene.Snapshot);
        AddPanel(scene.Renderer, scene.Snapshot);

        float[][] first = Draw(scene.Renderer, scene.Snapshot);
        float[][] second = Draw(scene.Renderer, scene.Snapshot);

        RoughLevelsShouldShow(shown: first, lit: lit, share: 0.5f, because: "the turn of both maps takes two draws");
        RoughLevelsShouldShow(shown: second, lit: lit, share: 1, because: "the root's map draws, and the move goes on");
    }

    /// <summary>A camera cut, another frame of the camera with a new map, and the first draw of a still refresh every face.</summary>
    [Theory]
    [InlineData("cut")]
    [InlineData("frame")]
    [InlineData("still")]
    public void ARefreshOfEveryFaceShowsItsLightInEveryLevelAtOnce(string refresh)
    {
        float[][] lit = Lit();
        using var scene = new Scene();
        Draw(scene.Renderer, scene.Snapshot, draws: 4);
        AddPanel(scene.Renderer, scene.Snapshot);
        float[][] moving = Draw(scene.Renderer, scene.Snapshot, draws: 2);
        scene.Snapshot.Instances.Clear();
        switch (refresh)
        {
            case "cut":
                scene.Snapshot.CameraCuts++;
                break;
            case "frame":
                TestChains.Of(scene.Snapshot, (2, Quaternion.Identity));
                break;
            default:
                scene.Snapshot.Time += 1;
                break;
        }

        float[][] refreshed = Draw(scene.Renderer, scene.Snapshot);

        RoughLevelsShouldShow(shown: moving, lit: lit, share: 2f / Turn, because: "the move is under way");
        ShouldShow(
            shown: refreshed,
            lit: lit,
            share: 0,
            firstLevel: 0,
            endLevel: Levels,
            because: $"a {refresh} takes the new light at once"
        );
    }
}
