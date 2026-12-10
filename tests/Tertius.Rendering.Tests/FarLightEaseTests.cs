using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE BORDER'S PLACES over time (#208, volume.glsl): a drawn frame redraws a few faces of the far store, and each
/// place on the border of the light volume reads its far light anew once per turn of the faces. The light then moves
/// linearly from what the place shows to what it read over the next turn, as the map's irradiance does
/// (face_ease.glsl). A refresh of every face shows every place's light at once. A place keeps its light while the grid
/// moves around it, and a place that the grid's move brings in has its own light at once. The far light here is a
/// glowing panel 15 m behind the eye, beyond the box, which lies on the face +Z alone. The tests read the far field,
/// the light that the sweeps carry from the places to each cell.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class FarLightEaseTests
{
    /// <summary>The draws of one turn of a single map's faces at one face per draw.</summary>
    private const int Turn = 6;

    /// <summary>
    /// A renderer at one face per draw. The tests of the places' ease read the far field, which holds one part of each
    /// cone per frame under THE TURNED LINES, so they sweep whole cones unless they say otherwise.
    /// </summary>
    private static VulkanRenderer Renderer(int parts = 1) =>
        Gpu.Headless(
            width: 96,
            height: 64,
            environmentMap: new SceneEnvironmentMap(FaceSize: SceneEnvironmentMap.Default.FaceSize, FacesPerFrame: 1),
            warmUpFrames: 0,
            lightVolume: true,
            farLightParts: parts
        );

    private static RenderSnapshot Space(float eye = 0)
    {
        RenderSnapshot snapshot = EnvironmentScenes.Dark();
        snapshot.Ambient = default;
        MoveTo(snapshot, eye);
        return snapshot;
    }

    private static void MoveTo(RenderSnapshot snapshot, float x)
    {
        snapshot.Camera.Position = new(x, 0, 0);
        snapshot.Camera.PreviousPosition = snapshot.Camera.Position;
    }

    private static void AddFarPanel(VulkanRenderer renderer, RenderSnapshot snapshot, float x = 0) =>
        snapshot.Instances.Add(
            EnvironmentScenes.Square(
                plane: renderer.CreateMesh(Primitives.Plane(1f)),
                material: EnvironmentScenes.Emissive(renderer, new(20f)),
                center: new(x, 0, 15),
                halfSize: 4,
                chainDepth: TestChains.CamerasFrame
            )
        );

    /// <summary>Draws the next frame of a running clock, 1/60 s later, and returns the red of its far field.</summary>
    private static float[] Draw(VulkanRenderer renderer, RenderSnapshot snapshot)
    {
        snapshot.Time += 1.0 / 60;
        renderer.Render(snapshot, 1f);
        return [.. renderer.ReadVolumeFarField().Select(light => light.X)];
    }

    private static float[] Draw(VulkanRenderer renderer, RenderSnapshot snapshot, int draws)
    {
        float[] shown = [];
        for (int draw = 0; draw < draws; draw++)
            shown = Draw(renderer, snapshot);
        return shown;
    }

    /// <summary>The far field on the first draw of a new renderer, which draws every face.</summary>
    private static float[] AtOnce(bool panel, float eye = 0)
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            RenderSnapshot snapshot = Space(eye);
            if (panel)
                AddFarPanel(renderer: renderer, snapshot: snapshot, x: MathF.Round(eye));
            return Draw(renderer, snapshot);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>The largest difference between two far fields, as a share of <paramref name="brightest"/>.</summary>
    private static float Difference(float[] shown, float[] expected, float brightest) =>
        shown.Zip(expected, (a, b) => MathF.Abs(a - b)).Max() / brightest;

    private static float BrightestOf(float[] field)
    {
        float brightest = field.Max();
        brightest.Should().BeGreaterThan(1f, "the panel lights the far field");
        return brightest;
    }

    /// <summary>
    /// A panel starts to glow between two draws. The face +Z takes it within one turn, every place reads it within the
    /// next turn, and the place's move takes one more. Over those draws the far field brightens without a step back, by
    /// at most one sixth of its whole change per draw. Before the ease, a redrawn face reached every lobe whole in one
    /// draw, and the near floor of the demo's hand-off rose from 17 to 23 display levels of 255 in one frame.
    /// </summary>
    [Fact]
    public void ANewFarLightReachesEveryCellInStepsOfAtMostOneTurnsShare()
    {
        float[] lit = AtOnce(panel: true);
        float brightest = BrightestOf(lit);
        VulkanRenderer renderer = Renderer();
        try
        {
            RenderSnapshot snapshot = Space();
            float[] dark = Draw(renderer, snapshot, draws: 4);
            float[] last = dark;
            AddFarPanel(renderer, snapshot);

            float largest = 0,
                back = 0;
            for (int draw = 1; draw <= 3 * Turn; draw++)
            {
                float[] shown = Draw(renderer, snapshot);
                for (int i = 0; i < shown.Length; i++)
                {
                    float change = lit[i] - dark[i];
                    if (change < 0.05f * brightest)
                        continue;
                    largest = MathF.Max(largest, (shown[i] - last[i]) / change);
                    back = MathF.Max(back, (last[i] - shown[i]) / change);
                }
                last = shown;
            }

            largest.Should().BeInRange(0.5f / Turn, 1.05f / Turn, "a place's move takes equal steps over one turn");
            back.Should().BeLessThan(0.005f, "no draw takes light back");
            Difference(shown: last, expected: lit, brightest: brightest)
                .Should()
                .BeLessThan(0.005f, "three turns show the new light whole");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A camera cut, another frame of the camera, whose map then serves the volume, and the first draw of a still
    /// refresh every face, so every place shows the new far light on that draw, also in the middle of a move.
    /// </summary>
    [Theory]
    [InlineData("cut")]
    [InlineData("frame")]
    [InlineData("still")]
    public void ARefreshOfEveryFaceShowsTheNewFarLightAtOnce(string refresh)
    {
        float[] dark = AtOnce(panel: false);
        float brightest = BrightestOf(AtOnce(panel: true));
        VulkanRenderer renderer = Renderer();
        try
        {
            RenderSnapshot snapshot = Space();
            TestChains.Of(snapshot, (1, Quaternion.Identity));
            Draw(renderer, snapshot, draws: 4);
            AddFarPanel(renderer, snapshot);
            float[] moving = Draw(renderer, snapshot, draws: Turn);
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
            float[] refreshed = Draw(renderer, snapshot);

            moving.Max().Should().BeInRange(0.1f * brightest, brightest, "the move is under way");
            Difference(shown: refreshed, expected: dark, brightest: brightest)
                .Should()
                .BeLessThan(0.001f, $"a {refresh} shows the dark at once");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// In a world at rest, the faces and the places redrawn in turn leave the far field at the light of the first draw,
    /// which took every face.
    /// </summary>
    [Fact]
    public void InAWorldAtRestTheFarFieldKeepsTheLightOfTheFirstDraw()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            RenderSnapshot snapshot = Space();
            AddFarPanel(renderer, snapshot);
            float[] first = Draw(renderer, snapshot);
            float brightest = BrightestOf(first);

            for (int draw = 1; draw <= 2 * Turn; draw++)
                Difference(shown: Draw(renderer, snapshot), expected: first, brightest: brightest)
                    .Should()
                    .BeLessThan(0.001f, $"draw {draw} shows the same world");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The eye moves by 2 cm along X, from <paramref name="from"/>. From 0.49 m the outer grid snaps by one cell: each
    /// place on the sides that face along X is new, and so is one row of each other side. From 15.99 m the light
    /// volume's anchor steps, which renames every cell, and from 16.49 m the grid snaps after that step. On the draw of
    /// the move, the far field is the one of a new renderer at the same eye: each place that stays keeps its own light,
    /// and no new place waits for its turn. The places that stay read their light from 2 cm away. There an arc of their
    /// lines can pass on the other side of the panel's edge, so one entry differs by up to 0.094 of the brightest. A
    /// place with another place's light differs by 0.18 to 0.30 of it.
    /// </summary>
    [Theory]
    [InlineData(0.49f)]
    [InlineData(15.99f)]
    [InlineData(16.49f)]
    public void WhenTheGridMovesEveryPlaceOfTheBorderHasItsOwnFarLightAtOnce(float from)
    {
        float to = from + 0.02f;
        float[] expected = AtOnce(panel: true, eye: to);
        float brightest = BrightestOf(expected);
        VulkanRenderer renderer = Renderer();
        try
        {
            // The anchor stands at the eye of the first draw.
            RenderSnapshot snapshot = Space();
            AddFarPanel(renderer: renderer, snapshot: snapshot, x: MathF.Round(to));
            Draw(renderer, snapshot);
            for (float x = 0; x < from; x += 0.5f)
            {
                MoveTo(snapshot, x);
                Draw(renderer, snapshot);
            }
            MoveTo(snapshot, from);
            Draw(renderer, snapshot, draws: 4 * Turn);

            MoveTo(snapshot, to);
            float[] moved = Draw(renderer, snapshot);

            Difference(shown: moved, expected: expected, brightest: brightest)
                .Should()
                .BeLessThan(0.12f, "a place's far light belongs to its place in the world");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A glowing panel stands 8.5 m from the eye, inside the outer grid's box, 0.5 m from its face. The eye moves by 2 cm
    /// along X from 0.49 m, and the grid snaps by one cell, so the panel lies outside the box. On the draw of the move,
    /// the places on the box's face read the panel, as a new renderer's places do, though the far store's faces are up to a
    /// turn old. The far store kept the panel before the move, because it lay outside the far box, the box less 1 m on
    /// every side (volume_layout.glsl, THE FAR BOX). Without the inset, the store lacked the panel until its face came
    /// round again.
    /// </summary>
    [Fact]
    public void APanelThatTheGridsMoveLeavesOutsideTheBoxLightsTheBorderOnTheDrawOfTheMove()
    {
        const float from = 0.49f,
            to = from + 0.02f;
        float[] expected;
        VulkanRenderer fresh = Renderer(),
            renderer = Renderer();
        try
        {
            RenderSnapshot atOnce = Space(to);
            AddInnerPanel(fresh, atOnce);
            expected = Draw(fresh, atOnce);
            float brightest = BrightestOf(expected);

            RenderSnapshot snapshot = Space();
            AddInnerPanel(renderer, snapshot);
            Draw(renderer, snapshot);
            MoveTo(snapshot, from);
            Draw(renderer, snapshot, draws: 4 * Turn);
            MoveTo(snapshot, to);

            Difference(shown: Draw(renderer, snapshot), expected: expected, brightest: brightest)
                .Should()
                .BeLessThan(0.12f, "the far store held the panel before the move");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
            Gpu.DisposeAndAssertClean(fresh);
        }

        static void AddInnerPanel(VulkanRenderer target, RenderSnapshot snapshot) =>
            snapshot.Instances.Add(
                EnvironmentScenes.Facing(
                    plane: target.CreateMesh(Primitives.Plane(1f)),
                    material: EnvironmentScenes.Emissive(target, new(20f)),
                    center: new(-8.5f, 0, 0),
                    normal: Vector3.UnitX,
                    halfSize: 4,
                    chainDepth: TestChains.CamerasFrame
                )
            );
    }

    /// <summary>
    /// After a camera cut, the border's places show what a renderer shows that drew the new place all along and cut at the
    /// same draw: neither the light that
    /// they read at the old place, nor the far store's surfaces lit by the old place's surroundings (face_light.glsl, THE
    /// SURROUNDINGS). The old place lies in front of a glowing panel. The new place has no light, only a white surface that
    /// the far store keeps: a wall 12 m ahead, beyond the box, or a floor 0.3 m below the eye, which the store keeps inside
    /// the box too, where it is a thin strip. Under THE TURNED LINES the cells' far lobes keep a window of the last frames
    /// (THE FAR WINDOW), and the cut empties it too: the filtered lobes are those of the other renderer. Both renderers draw
    /// the same frames, so that each frame carries the same part of each cone in both.
    /// </summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    public void AfterACameraCutNoPlaceOnTheBorderShowsTheLightOfTheOldPlace(bool floor, int parts)
    {
        (Vector3 center, Vector3 normal) = floor
            ? (-0.3f * Vector3.UnitY, Vector3.UnitY)
            : (-12 * Vector3.UnitZ, Vector3.UnitZ);
        VulkanRenderer fresh = Renderer(parts),
            renderer = Renderer(parts);
        try
        {
            RenderSnapshot newPlace = Space();
            AddUnlitSurface(fresh, newPlace);
            Draw(fresh, newPlace, draws: 3 * Turn);
            newPlace.CameraCuts++;

            RenderSnapshot snapshot = Space();
            AddFarPanel(renderer, snapshot);
            AddUnlitSurface(renderer, snapshot);
            float brightest = BrightestOf(Draw(renderer, snapshot, draws: 3 * Turn));
            snapshot.Instances.Clear();
            AddUnlitSurface(renderer, snapshot);
            snapshot.CameraCuts++;

            float brightestLobe = renderer.ReadVolumeFiltered().Max(lobe => lobe.X);
            for (int draw = 0; draw < 2 * Turn; draw++)
            {
                float[] expected = Draw(fresh, newPlace);
                float[] expectedLobes = [.. fresh.ReadVolumeFiltered().Select(lobe => lobe.X)];
                Difference(shown: Draw(renderer, snapshot), expected: expected, brightest: brightest)
                    .Should()
                    .BeLessThan(1e-5f, $"nothing lights the new place on draw {draw} after the cut");
                Difference(
                        shown: [.. renderer.ReadVolumeFiltered().Select(lobe => lobe.X)],
                        expected: expectedLobes,
                        brightest: brightestLobe
                    )
                    .Should()
                    .BeLessThan(1e-4f, $"the window of the far lobes holds nothing of the old place on draw {draw}");
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
            Gpu.DisposeAndAssertClean(fresh);
        }

        void AddUnlitSurface(VulkanRenderer target, RenderSnapshot snapshot) =>
            snapshot.Instances.Add(
                EnvironmentScenes.Facing(
                    plane: target.CreateMesh(Primitives.Plane(1f)),
                    material: EnvironmentScenes.Matte(target),
                    center: center,
                    normal: normal,
                    halfSize: 11,
                    chainDepth: TestChains.CamerasFrame
                )
            );
    }

    /// <summary>
    /// The debug switch <see cref="VulkanRenderer.KeepVolumeBins"/> ends the light volume's pass before the places read
    /// their far light, so the draw after it reads every place anew.
    /// </summary>
    [Fact]
    public void AfterADrawThatKeepsTheBinsEveryPlaceReadsItsFarLightAnew()
    {
        float[] dark = AtOnce(panel: false);
        VulkanRenderer renderer = Renderer();
        try
        {
            RenderSnapshot snapshot = Space();
            AddFarPanel(renderer, snapshot);
            float brightest = BrightestOf(Draw(renderer, snapshot, draws: 4));
            renderer.KeepVolumeBins = true;
            snapshot.Instances.Clear();
            for (int draw = 0; draw < Turn; draw++)
            {
                snapshot.Time += 1.0 / 60;
                renderer.Render(snapshot, 1f);
            }
            renderer.KeepVolumeBins = false;

            Difference(shown: Draw(renderer, snapshot), expected: dark, brightest: brightest)
                .Should()
                .BeLessThan(0.001f, "the panel is gone from every face");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
