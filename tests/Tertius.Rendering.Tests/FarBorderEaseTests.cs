using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE FACES' PARTS (#191, volume.glsl): a drawn frame redraws a few faces of the far store, and each face's part of the
/// far lobes moves linearly from the light that the last draw showed to its new capture over one turn of the faces, as
/// the map's irradiance does (<see cref="EnvironmentMap.BlendFrames"/>). A refresh of every face takes its light at once.
/// The far light here is a glowing panel 15 m behind the eye, beyond the box, which lies on the face +Z alone.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class FarBorderEaseTests
{
    /// <summary>The draws of one turn of a single map's faces at one face per draw.</summary>
    private const int Turn = 6;

    /// <summary>
    /// A renderer at <paramref name="facesPerFrame"/> faces per draw. The tests read the far lobes' ease, which the far
    /// window of THE TURNED LINES would spread over more draws, so they sweep whole cones.
    /// </summary>
    private static VulkanRenderer Renderer(int facesPerFrame = 1) =>
        Gpu.Headless(
            width: 96,
            height: 64,
            environmentMap: new SceneEnvironmentMap(FaceSize: EnvironmentScenes.FaceSize, FacesPerFrame: facesPerFrame),
            warmUpFrames: 0,
            lightVolume: true,
            farLightParts: 1
        );

    private static RenderSnapshot Space()
    {
        RenderSnapshot snapshot = EnvironmentScenes.Dark();
        snapshot.Ambient = default;
        return snapshot;
    }

    private static void AddFarPanel(VulkanRenderer renderer, RenderSnapshot snapshot) =>
        snapshot.Instances.Add(
            EnvironmentScenes.Square(
                plane: renderer.CreateMesh(Primitives.Plane(1f)),
                material: EnvironmentScenes.Emissive(renderer, new(20f)),
                center: 15 * Vector3.UnitZ,
                halfSize: 4,
                chainDepth: TestChains.CamerasFrame
            )
        );

    /// <summary>A white matte wall 12 m in front of the eye, beyond the box, whose lit side faces <see cref="AddFarPanel"/>'s panel.</summary>
    private static void AddUnlitWallThatFacesThePanel(VulkanRenderer renderer, RenderSnapshot snapshot) =>
        snapshot.Instances.Add(
            EnvironmentScenes.Square(
                plane: renderer.CreateMesh(Primitives.Plane(1f)),
                material: EnvironmentScenes.Matte(renderer),
                center: -12 * Vector3.UnitZ,
                halfSize: 8,
                chainDepth: TestChains.CamerasFrame
            )
        );

    /// <summary>Draws the next frame of a running clock, 1/60 s later, and returns its far lobes.</summary>
    private static Vector3[] Draw(VulkanRenderer renderer, RenderSnapshot snapshot)
    {
        snapshot.Time += 1.0 / 60;
        renderer.Render(snapshot, 1f);
        return renderer.ReadVolumeBorderLobes();
    }

    private static Vector3[] Draw(VulkanRenderer renderer, RenderSnapshot snapshot, int draws)
    {
        Vector3[] shown = [];
        for (int draw = 0; draw < draws; draw++)
            shown = Draw(renderer, snapshot);
        return shown;
    }

    /// <summary>The far lobes of the scene that <paramref name="fill"/> makes, on the first draw of a new renderer, which draws every face.</summary>
    private static Vector3[] AtOnce(Action<VulkanRenderer, RenderSnapshot> fill)
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            RenderSnapshot snapshot = Space();
            fill(renderer, snapshot);
            return Draw(renderer, snapshot);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Asserts that every far lobe of <paramref name="shown"/> lies <paramref name="share"/> of the way from
    /// <paramref name="from"/> to <paramref name="to"/>, within 1e-5 of the brightest lobe.
    /// </summary>
    private static void ShouldLieBetween(Vector3[] shown, Vector3[] from, Vector3[] to, float share, string because)
    {
        float brightest = MathF.Max(from.Max(light => light.X), to.Max(light => light.X));
        brightest.Should().BeGreaterThan(0.1f, "the panel lights the far lobes");
        float largest = shown.Select((light, i) => Vector3.Distance(light, Vector3.Lerp(from[i], to[i], share))).Max();
        largest.Should().BeLessThanOrEqualTo(1e-5f * brightest, because);
    }

    [Fact]
    public void ARedrawnFaceMovesTheFarLobesInEqualStepsOverOneTurnOfTheFaces()
    {
        Vector3[] lit = AtOnce(AddFarPanel);
        VulkanRenderer renderer = Renderer();
        try
        {
            RenderSnapshot snapshot = Space();
            // Draw n captures face n mod 6, so the fifth draw captures +Z.
            Vector3[] dark = Draw(renderer, snapshot, draws: 4);
            AddFarPanel(renderer, snapshot);

            for (int draw = 1; draw <= Turn; draw++)
                ShouldLieBetween(
                    shown: Draw(renderer, snapshot),
                    from: dark,
                    to: lit,
                    share: draw / (float)Turn,
                    because: $"draw {draw} of the turn shows {draw} of {Turn} equal steps"
                );
            ShouldLieBetween(
                shown: Draw(renderer, snapshot),
                from: dark,
                to: lit,
                share: 1,
                because: "the next capture of the same light changes nothing"
            );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void ASecondCaptureDuringAMoveStartsFromTheFarLightShown()
    {
        Vector3[] lit = AtOnce(AddFarPanel);
        VulkanRenderer renderer = Renderer(facesPerFrame: 4);
        try
        {
            RenderSnapshot snapshot = Space();
            Vector3[] dark = Draw(renderer, snapshot);
            AddFarPanel(renderer, snapshot);

            // A turn takes two draws, and draws 1 and 2 both capture +Z. The panel goes dark between them.
            Vector3[] first = Draw(renderer, snapshot);
            snapshot.Instances.Clear();
            Vector3[] second = Draw(renderer, snapshot);
            Vector3[] settled = Draw(renderer, snapshot);

            ShouldLieBetween(shown: first, from: dark, to: lit, share: 0.5f, because: "the first move is half done");
            ShouldLieBetween(
                shown: second,
                from: dark,
                to: lit,
                share: 0.25f,
                because: "the second move starts from the light shown"
            );
            ShouldLieBetween(shown: settled, from: dark, to: lit, share: 0, because: "the latest capture has no panel");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>With two maps and six faces per draw, the camera's frame's map draws on every second draw, and a turn takes two.</summary>
    [Fact]
    public void TheFarLobesFinishTheirMoveWhileAnotherMapDraws()
    {
        Vector3[] lit = AtOnce(AddFarPanel);
        VulkanRenderer renderer = Renderer(facesPerFrame: 6);
        try
        {
            RenderSnapshot snapshot = Space();
            TestChains.Of(snapshot, (1, Quaternion.Identity), (0, Quaternion.Identity));
            Vector3[] dark = Draw(renderer, snapshot);
            AddFarPanel(renderer, snapshot);

            Vector3[] first = Draw(renderer, snapshot);
            Vector3[] second = Draw(renderer, snapshot);

            ShouldLieBetween(
                shown: first,
                from: dark,
                to: lit,
                share: 0.5f,
                because: "the turn of both maps takes two draws"
            );
            ShouldLieBetween(
                shown: second,
                from: dark,
                to: lit,
                share: 1,
                because: "the root's map draws, and the move goes on"
            );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A camera cut, another frame of the camera, whose map then serves the volume, and the first draw of a still refresh
    /// every face, so the border shows the new far light on that draw, also in the middle of a move.
    /// </summary>
    [Theory]
    [InlineData("cut")]
    [InlineData("frame")]
    [InlineData("still")]
    public void ARefreshOfEveryFaceShowsTheNewFarLightAtOnce(string refresh)
    {
        Vector3[] dark = AtOnce((_, _) => { });
        Vector3[] lit = AtOnce(AddFarPanel);
        VulkanRenderer renderer = Renderer();
        try
        {
            RenderSnapshot snapshot = Space();
            TestChains.Of(snapshot, (1, Quaternion.Identity));
            Draw(renderer, snapshot, draws: 4);
            AddFarPanel(renderer, snapshot);
            Vector3[] moving = Draw(renderer, snapshot, draws: 2);
            snapshot.Instances.Clear();
            switch (refresh)
            {
                case "cut":
                    snapshot.CameraCuts++;
                    break;
                case "frame":
                    TestChains.Of(snapshot, (2, Quaternion.Identity));
                    break;
                default:
                    snapshot.Time += 1;
                    break;
            }
            Vector3[] refreshed = Draw(renderer, snapshot);

            ShouldLieBetween(shown: moving, from: dark, to: lit, share: 2f / Turn, because: "the move is under way");
            ShouldLieBetween(
                shown: refreshed,
                from: dark,
                to: lit,
                share: 0,
                because: $"a {refresh} takes the new far light at once"
            );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The far store lights its surfaces with the map's last irradiance, the light of the eye's surroundings
    /// (face_light.glsl, THE SURROUNDINGS). After a camera cut inside the camera's frame, that irradiance is the old
    /// place's. Here the old place lies in front of a glowing panel, and the new place holds only an unlit white wall, so
    /// no draw after the cut may show any far light.
    /// </summary>
    [Fact]
    public void AfterACameraCutTheLightOfTheOldPlaceLightsNoSurfaceOfTheNewPlace()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            RenderSnapshot snapshot = Space();
            AddFarPanel(renderer, snapshot);
            AddUnlitWallThatFacesThePanel(renderer, snapshot);
            Vector3[] before = Draw(renderer, snapshot, draws: 3 * Turn);
            snapshot.Instances.Clear();
            AddUnlitWallThatFacesThePanel(renderer, snapshot);
            snapshot.CameraCuts++;

            before.Max(light => light.X).Should().BeGreaterThan(0.1f, "the panel lights the old place");
            for (int draw = 0; draw < 2 * Turn; draw++)
                Draw(renderer, snapshot)
                    .Max(light => light.X)
                    .Should()
                    .BeLessThan(1e-4f, $"nothing lights the new place on draw {draw} after the cut");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>In a world at rest, the faces redrawn in turn leave the far lobes at the sums of the first draw, which took every face.</summary>
    [Fact]
    public void InAWorldAtRestTheFarLobesStayAtTheSumsOfAllSixFaces()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            RenderSnapshot snapshot = Space();
            AddFarPanel(renderer, snapshot);
            Vector3[] first = Draw(renderer, snapshot);

            for (int draw = 1; draw <= 2 * Turn; draw++)
                ShouldLieBetween(
                    shown: Draw(renderer, snapshot),
                    from: first,
                    to: first,
                    share: 1,
                    because: $"draw {draw} shows the same world"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The debug switch <see cref="VulkanRenderer.KeepVolumeBins"/> ends the light volume's pass early. The parts must hear
    /// of every redrawn face, so the border records before the switch can end the pass.
    /// </summary>
    [Fact]
    public void AFaceRedrawnInADrawThatKeepsTheBinsStillMovesTheFarLobes()
    {
        Vector3[] lit = AtOnce(AddFarPanel);
        VulkanRenderer renderer = Renderer();
        try
        {
            RenderSnapshot snapshot = Space();
            Vector3[] dark = Draw(renderer, snapshot, draws: 4);
            AddFarPanel(renderer, snapshot);
            renderer.KeepVolumeBins = true;
            Draw(renderer, snapshot);
            renderer.KeepVolumeBins = false;

            Vector3[] second = Draw(renderer, snapshot);

            ShouldLieBetween(
                shown: second,
                from: dark,
                to: lit,
                share: 2f / Turn,
                because: "the move started on the draw before"
            );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
