using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The screen probes of issue #223 (<see cref="RendererOptions.ScreenProbes"/>): probes on the visible surfaces gather the
/// light of hardware rays, and each hit is lit as the direct pass lights a pixel. The camera stands at the origin.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ScreenProbeRenderTests
{
    private const int Width = 320;
    private const int Height = 180;

    private static readonly MaterialDesc White = new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0);
    private static readonly MaterialDesc Black = new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0);

    private static VulkanRenderer Renderer(bool screenProbes) =>
        Gpu.Headless(width: Width, height: Height, exposure: new FixedExposure(0), screenProbes: screenProbes);

    private static RenderInstance Slab(MeshId box, MaterialId material, Vector3 min, Vector3 max, uint entity) =>
        Gpu.Instance(
            mesh: box,
            material: material,
            position: (min + max) / 2,
            scale: max - min,
            chainDepth: TestChains.CamerasFrame,
            flags: RenderFlags.CastsShadow,
            entity: entity
        );

    private static float Luminance(float[] rgba, int at) =>
        0.2126f * rgba[at] + 0.7152f * rgba[at + 1] + 0.0722f * rgba[at + 2];

    /// <summary>The star's direction in the closed box tests: up and to one side, onto two outer walls.</summary>
    private static readonly Vector3 BoxStar = Vector3.Normalize(new(0.3f, 1, 0.2f));

    /// <summary>
    /// The camera stands inside a closed box of walls 10 cm thick on a white floor, under the star and the ambient sky.
    /// No light reaches the inside: the probes' rays meet only the box's dark inner faces, so the inside stays dark where
    /// the closed forms of the environment light it. The box's faces have albedo 1, so no bounce loses light, and any
    /// light that leaks in grows with the frames: on main 2b5a5135d, with the cut's warm-up of #234, the star's light
    /// that the direct pass leaked along one inner edge raised the inside to 0.076 after 240 frames, as bright as the
    /// closed forms (#235). The test draws 240 stills, so the cut's warm-up adds its bounces to the hash grid cache
    /// 240 times.
    /// </summary>
    [Fact]
    public void TheInsideOfAClosedBoxOnALitFloorStaysDark()
    {
        float lit = MeanLuminanceInsideTheBox(screenProbes: false);
        float probed = MeanLuminanceInsideTheBox(screenProbes: true);
        TestContext.Current.TestOutputHelper!.WriteLine($"closed forms {lit}, probes {probed}");
        lit.Should().BeGreaterThan(0.05f, "the ambient light of the closed forms reaches the box's inner faces");
        probed.Should().BeLessThan(0.01f * lit, "no ray from inside the closed box reaches a lit surface or the sky");
    }

    private static float MeanLuminanceInsideTheBox(bool screenProbes)
    {
        VulkanRenderer renderer = Renderer(screenProbes);
        try
        {
            RenderSnapshot scene = Gpu.Snapshot(BoxStar);
            AddLitClosedBox(renderer, scene);
            return MeanLuminance(renderer, scene, frames: 240);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The direct pass lights no pixel inside a closed box under the star (#235): with the probes and the ambient light
    /// off, every pixel that the camera inside the box sees is 0. On main 2b5a5135d the star's light passed one inner
    /// vertical edge of the box and lit 11 pixels of column 237.
    /// </summary>
    [Fact]
    public void TheStarLightsNoPixelInsideAClosedBox()
    {
        VulkanRenderer renderer = Renderer(screenProbes: false);
        try
        {
            RenderSnapshot scene = Gpu.Snapshot(BoxStar);
            scene.Ambient = default;
            AddLitClosedBox(renderer, scene);
            FilmedMeanLuminance(renderer: renderer, scene: scene, frames: 3);
            float[] hdr = renderer.ReadHdr();
            var lit = Enumerable.Range(0, Width * Height).Where(i => Luminance(hdr, 4 * i) > 0).ToList();
            TestContext.Current.TestOutputHelper!.WriteLine(
                $"{lit.Count} lit pixels: "
                    + string.Join(
                        ' ',
                        lit.Take(40).Select(i => $"({i % Width},{i / Width}) {Luminance(hdr, 4 * i):G3}")
                    )
            );
            lit.Should().BeEmpty("the closed box keeps the star's light out");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>A white floor slab under the closed box, and the closed box of albedo 1 around the camera.</summary>
    private static void AddLitClosedBox(VulkanRenderer renderer, RenderSnapshot scene)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId white = renderer.CreateMaterial(White);
        scene.Instances.Add(
            Slab(
                box: box,
                material: white,
                min: new(-20, BoxLow.Y - BoxWall - 0.2f, -20),
                max: new(20, BoxLow.Y - BoxWall, 20),
                entity: 1
            )
        );
        AddClosedBox(scene: scene, box: box, material: white);
    }

    /// <summary>
    /// A furnace: the camera stands inside a closed box whose inner faces all glow with one radiance L, and no light. A face
    /// of albedo ρ sends its glow and ρ times the light that reaches it, and with every bounce counted that is the series
    /// L (1 + ρ + ρ² + ...) = L / (1 - ρ). The ratio of the faces of albedo 0.5 to the faces of albedo 0 is 2 once the hash
    /// grid cache has gathered the bounces over the frames, where one bounce gives 1.5. It holds the scale of the whole chain
    /// from the cells' solid angle and the cache's irradiance to the composite.
    /// </summary>
    [Fact]
    public void InsideAGlowingClosedBoxEverySurfaceTakesTheGlowOfAllBouncesAsItsDiffuseLight()
    {
        float black = MeanLuminanceInsideAGlowingBox(albedo: 0, frames: 60);
        float gray = MeanLuminanceInsideAGlowingBox(albedo: 0.5f, frames: 60);
        black.Should().BeGreaterThan(0.05f, "the faces glow");
        (gray / black)
            .Should()
            .BeApproximately(2f, 0.06f, "a face of albedo 0.5 sends L / (1 - 0.5) with every bounce counted");
    }

    private static float MeanLuminanceInsideAGlowingBox(float albedo, int frames)
    {
        VulkanRenderer renderer = Renderer(screenProbes: true);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId glow = renderer.CreateMaterial(
                new(
                    BaseColor: new(x: albedo, y: albedo, z: albedo, w: 1),
                    Roughness: 1,
                    Reflectance: 0,
                    Emissive: new(0.5f, 0.5f, 0.5f)
                )
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            AddClosedBox(scene: scene, box: box, material: glow);
            return MeanLuminance(renderer, scene, frames);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Two closed rooms side by side share one wall 2 cm thick, and one floor slab and one ceiling slab run under and over
    /// both. The far room glows on its walls and on a panel, and the near room holds no light and no glow. The wall stands
    /// inside one cell of the hash grid, so the floor on its two sides lies in that cell. The camera first stands in the
    /// glowing room and looks at the wall's foot, so the cache holds the bounce light of that floor. Then it steps through
    /// the wall into the dark room and looks at the wall's foot from there. A cache that merged the two sides would carry
    /// the glowing room's light into the dark room. No light may pass: the dark room stays black.
    /// </summary>
    [Fact]
    public void ALitRoomLeavesTheDarkRoomBehindAThinWallDark()
    {
        VulkanRenderer renderer = Renderer(screenProbes: true);
        try
        {
            RenderSnapshot scene = TwoRoomsAcrossAThinWall(renderer);
            // The glowing room: the camera at x 2 looks along -x and down at the wall's foot.
            Look(scene: scene, position: new(2, 0, 0), yaw: 90);
            float lit = MeanLuminance(renderer, scene, frames: 30);
            // The dark room: the camera at x 0 looks along +x and down at the wall's foot.
            Look(scene: scene, position: Vector3.Zero, yaw: -90);
            float dark = MeanLuminance(renderer, scene, frames: 20);

            lit.Should()
                .BeGreaterThan(
                    1.05f * GlowingRoomWithoutTheCache(),
                    "the glowing room's cells, the wall's foot among them, hold the light of its later bounces"
                );
            dark.Should()
                .BeLessThan(1e-3f, "no ray from the dark room meets the glow, and no cache cell spans the wall");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static float GlowingRoomWithoutTheCache()
    {
        VulkanRenderer renderer = Renderer(screenProbes: true);
        try
        {
            renderer.ScreenProbeCacheBounces = false;
            RenderSnapshot scene = TwoRoomsAcrossAThinWall(renderer);
            Look(scene: scene, position: new(2, 0, 0), yaw: 90);
            return MeanLuminance(renderer, scene, frames: 30);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The same frames on one machine draw the same image, bit for bit, with the hash grid cache on. The GPU runs the probe
    /// rays that claim a cell's anchor, and the cells' updates that read each other's light, in an order of its own. The
    /// ticket picks the anchor by the lowest ray index, and the update reads only the last frame's light, so that order
    /// changes nothing. Two renderers draw the two rooms of <see cref="TwoRoomsAcrossAThinWall"/>: 6 frames in the
    /// dark room, whose rays anchor slot 0 of the cells at the wall's foot, a cut, and 30 frames in the glowing room, whose
    /// rays at the wall's foot cannot see those anchors and make the cells of slot 1.
    /// </summary>
    [Fact]
    public void TheSameFramesDrawTheSameImageTwiceWithTheCacheOn()
    {
        float[] first = TwoRoomsImage(cache: true);
        float[] second = TwoRoomsImage(cache: true);
        float[] single = TwoRoomsImage(cache: false);
        first.Length.Should().Be(second.Length);
        int differ = 0;
        for (int at = 0; at < first.Length; at++)
            differ += BitConverter.SingleToInt32Bits(first[at]) != BitConverter.SingleToInt32Bits(second[at]) ? 1 : 0;
        first
            .Average()
            .Should()
            .BeGreaterThan(1.05f * single.Average(), "the cache adds the later bounces to the image that it compares");
        differ.Should().Be(0, "the GPU's order of invocations must not reach the image");
    }

    private static float[] TwoRoomsImage(bool cache)
    {
        VulkanRenderer renderer = Renderer(screenProbes: true);
        try
        {
            renderer.ScreenProbeCacheBounces = cache;
            RenderSnapshot scene = TwoRoomsAcrossAThinWall(renderer);
            Look(scene: scene, position: Vector3.Zero, yaw: -90);
            for (int frame = 0; frame < 6; frame++)
                renderer.Render(scene, 1f);
            Look(scene: scene, position: new(2, 0, 0), yaw: 90);
            for (int frame = 0; frame < 30; frame++)
                renderer.Render(scene, 1f);
            return renderer.ReadHdr();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Two closed rooms side by side share one wall 2 cm thick, and one floor slab and one ceiling slab run under and over
    /// both. The glowing room, x 1.05 to 3.05, glows on its walls and on a panel, and the dark room, x -1 to 1.03, holds no
    /// light and no glow. The wall stands inside one cell of the hash grid, so the floor on its two sides lies in that cell.
    /// </summary>
    private static RenderSnapshot TwoRoomsAcrossAThinWall(VulkanRenderer renderer)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId white = renderer.CreateMaterial(White);
        MaterialId glow = renderer.CreateMaterial(
            new(BaseColor: new(x: 0.8f, y: 0.8f, z: 0.8f, w: 1), Roughness: 1, Reflectance: 0, Emissive: new(4, 4, 4))
        );
        RenderSnapshot scene = Gpu.DarkSnapshot();
        // The thin wall runs from x 1.03 to 1.05, inside the cell of 1/8 m that starts at x 1.
        const float Wall = 1.03f;
        const float Thin = 0.02f;
        const float Thick = 0.1f;
        const float Far = Wall + Thin + 2;
        uint entity = 1;
        void Add(MaterialId material, Vector3 min, Vector3 max) =>
            scene.Instances.Add(Slab(box: box, material: material, min: min, max: max, entity: entity++));
        // The floor and the ceiling of both rooms, white, from the dark room's outer wall to the glowing room's.
        Add(white, new(-1 - Thick, -1 - Thick, -3 - Thick), new(Far + Thick, -1, 1 + Thick));
        Add(white, new(-1 - Thick, 1, -3 - Thick), new(Far + Thick, 1 + Thick, 1 + Thick));
        // The dark room's own walls, and the thin wall between the rooms.
        Add(white, new(-1 - Thick, -1, -3 - Thick), new(-1, 1, 1 + Thick));
        Add(white, new(-1, -1, -3 - Thick), new(Wall, 1, -3));
        Add(white, new(-1, -1, 1), new(Wall, 1, 1 + Thick));
        Add(white, new(Wall, -1, -3 - Thick), new(Wall + Thin, 1, 1 + Thick));
        // The glowing room's walls and a glowing panel, which leave its floor and ceiling white, so that they take
        // bounce light alone.
        Add(glow, new(Far, -1, -3 - Thick), new(Far + Thick, 1, 1 + Thick));
        Add(glow, new(Wall + Thin, -1, -3 - Thick), new(Far, 1, -3));
        Add(glow, new(Wall + Thin, -1, 1), new(Far, 1, 1 + Thick));
        Add(glow, new(2.5f, -0.3f, -2.5f), new(2.9f, 0.3f, -1.5f));
        return scene;
    }

    /// <summary>
    /// The cells of a room that the camera left are freed. The camera stands inside a glowing closed box, whose faces of
    /// albedo 0.5 light each other, so the update rays of its cells read each other's cells. Then it steps out of the box to
    /// z 1.2 m and looks away into the dark, where no probe ray reads a cell. Every face stays within 4 m of the eye, so
    /// the box's cells keep their size of 1/8 m and the update rays keep finding them. For CacheDecay frames
    /// (30) the update rays of the cells that a probe ray read keep the cells alive, and for CacheDecay frames more the
    /// sweep waits. After 70 frames the sweep has freed every cell. A rule by which any read keeps a cell alive leaves
    /// about 2,150 cells alive here, because the cells' update rays read each other.
    /// </summary>
    [Fact]
    public void TheCellsOfARoomThatTheCameraLeftAreFreed()
    {
        VulkanRenderer renderer = Renderer(screenProbes: true);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: new(x: 0.5f, y: 0.5f, z: 0.5f, w: 1), Roughness: 1, Reflectance: 0, Emissive: new(0.5f))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            AddClosedBox(scene: scene, box: box, material: glow);
            for (int frame = 0; frame < 20; frame++)
                renderer.Render(scene, 1f);
            uint inTheBox = renderer.ReadScreenProbeCacheActiveCells();
            Look(scene: scene, position: new(0, 0, 1.2f), yaw: 180);
            for (int frame = 0; frame < 70; frame++)
                renderer.Render(scene, 1f);
            uint left = renderer.ReadScreenProbeCacheActiveCells();

            inTheBox.Should().BeGreaterThan(100u, "the probes' rays meet every face of the box");
            left.Should().Be(0u, "no probe ray reads the box's cells, so their update rays keep none of them alive");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A teleport into a room lit by its bounces (issue #234). The camera films a frame every tick, first at
    /// <paramref name="away"/> m behind the glowing closed box of <see cref="InsideAGlowingClosedBoxEverySurfaceTakesTheGlowOfAllBouncesAsItsDiffuseLight"/>
    /// with faces of albedo 0.8, where it looks away into the dark, then the camera moves into the box, with a camera cut
    /// when <paramref name="cut"/>. The faces' light with every bounce counted is L / (1 - 0.8) = 5 L, and a cold cache
    /// gives the first frame about one bounce, 1.8 L. The frame of the move warms the cache, so the first frame after it
    /// holds the settled light within 10%, the bound of the issue's teleport into the orbit cabin. At 200 m the eye leaves
    /// the cache's reach, so the table starts over; at 4 m the cut keeps the table, which holds no cell of the box's
    /// inside. Without the cut, only the table's start-over makes the frame cold: no history resets.
    /// </summary>
    [Theory]
    [InlineData(200f, true)]
    [InlineData(4f, true)]
    [InlineData(200f, false)]
    public void TheFirstFrameAfterATeleportIntoARoomLitByItsBouncesHoldsTheSettledLight(float away, bool cut)
    {
        VulkanRenderer renderer = Renderer(screenProbes: true);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: new(x: 0.8f, y: 0.8f, z: 0.8f, w: 1), Roughness: 1, Reflectance: 0, Emissive: new(0.5f))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            AddClosedBox(scene: scene, box: box, material: glow);
            Look(scene: scene, position: new(0, 0, BoxHigh.Z + BoxWall + away), yaw: 180);
            FilmedMeanLuminance(renderer, scene, frames: 10);

            Look(scene: scene, position: Vector3.Zero, yaw: 0);
            if (cut)
                scene.CameraCuts++;
            float first = FilmedMeanLuminance(renderer, scene, frames: 1);
            float settled = FilmedMeanLuminance(renderer, scene, frames: 240);

            settled.Should().BeGreaterThan(1f, "the faces glow at 0.5 and their bounces add about four times that");
            first
                .Should()
                .BeGreaterThan(0.9f * settled, "the frame of the move gathers the bounces before its probes read them");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The coordinates change around a camera that stands still in the glowing closed box of
    /// <see cref="TheFirstFrameAfterATeleportIntoARoomLitByItsBouncesHoldsTheSettledLight"/> (issue #237). The world does
    /// not change: the box and the eye keep their places. When the camera boards a frame under its frame, as it boards the
    /// shuttle on the surface, its home changes. When its home's origin shifts, its place in the home changes. Either way
    /// the probes keep their cache, so the probe pass at the change costs what it costs on the frames before it. A cache
    /// that started over would warm up, and the warm-up's 32 cache frames and 8 traces take many times one frame's rays.
    /// </summary>
    [Theory]
    [InlineData(CoordinateChange.Boarding)]
    [InlineData(CoordinateChange.HomeShift)]
    [InlineData(CoordinateChange.TurnedBoarding)]
    public void AChangeOfTheCoordinatesAroundAStillCameraCostsTheProbesNoMoreThanTheFramesBeforeIt(
        CoordinateChange change
    )
    {
        // Without the first still's warm-up draws, draw k is the k-th call of Render, so the timings name the change's draw.
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            warmUpFrames: 0,
            screenProbes: true
        );
        try
        {
            RenderSnapshot scene = GlowingBoxInTheSurfaceFrame(renderer);
            var probeMilliseconds = new Dictionary<long, double>();
            long frame = 0;
            void Film(int frames)
            {
                for (int i = 0; i < frames; i++, frame++)
                {
                    scene.Time += FrameHistoryTesting.FilmStep;
                    renderer.Render(scene, 1f);
                    if (renderer.LastFrameStats.GpuTimings is { } timings)
                        foreach (PassTiming pass in timings.Passes.Span)
                            if (pass.Pass == "screen probes")
                                probeMilliseconds[timings.Frame] = pass.Milliseconds;
                }
            }

            Film(30);
            long changed = frame;
            Change(scene, change);
            Film(6);

            double before = Enumerable.Range(1, 6).Max(back => probeMilliseconds[changed - back]);
            probeMilliseconds[changed]
                .Should()
                .BeLessThan(2 * before, "the cache holds its cells across the change and does not warm up again");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The light of the still camera's view across the change of coordinates of
    /// <see cref="AChangeOfTheCoordinatesAroundAStillCameraCostsTheProbesNoMoreThanTheFramesBeforeIt"/>. The world does not
    /// change, so the settled light that the probes and their cache give the box's faces holds: the frame of the change
    /// shows what the frame before it showed, within the 1% that the probes' rays vary by from frame to frame.
    /// </summary>
    [Theory]
    [InlineData(CoordinateChange.Boarding)]
    [InlineData(CoordinateChange.HomeShift)]
    [InlineData(CoordinateChange.TurnedBoarding)]
    public void AChangeOfTheCoordinatesAroundAStillCameraKeepsTheLightOfItsView(CoordinateChange change)
    {
        VulkanRenderer renderer = Renderer(screenProbes: true);
        try
        {
            RenderSnapshot scene = GlowingBoxInTheSurfaceFrame(renderer);
            float before = FilmedMeanLuminance(renderer, scene, frames: 240);
            Change(scene, change);
            float after = FilmedMeanLuminance(renderer, scene, frames: 1);

            before.Should().BeGreaterThan(1f, "the faces glow at 0.5 and their bounces add about four times that");
            after.Should().BeApproximately(before, 0.01f * before, "the cache holds the settled light of every face");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A glowing panel of radiance 1 stands to the camera's right, over a black floor, in the dark. Steering splits the
    /// floor probes' cells that found light in the last frame into 4 rays each, and joins dark cells in blocks of 4 under
    /// one ray. A cell of one ray holds 0 or the panel's light, and a block's cell 0 or 4 times it. Only a split cell whose
    /// rays straddle the panel's edge holds a part of it: 1/4, 1/2 or 3/4. Then the camera boards a frame whose axes turn a
    /// quarter about y (#241). Each cell reads its last light from the cell that held its direction in the last axes. The
    /// cells along the panel's edge do not line up across the turn, so the frame of the hand-off splits about half as many
    /// of them as the frames after it settle to (183 against 355 on aleph). A cell that read its own place in the last
    /// frame, or turned the wrong way, would read darkness at the panel: the frame would split 29 or 19 of them.
    /// </summary>
    [Fact]
    public void AHandOffIntoTurnedAxesSteersTheProbesRaysToWhereTheLastFrameFoundLight()
    {
        VulkanRenderer renderer = Renderer(screenProbes: true);
        try
        {
            renderer.ScreenProbeFilterPasses = 0;
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId black = renderer.CreateMaterial(Black);
            MaterialId panel = renderer.CreateMaterial(Black with { Emissive = new(1f) });
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                Slab(box: box, material: black, min: new(-50, -1.2f, -50), max: new(50, -1, 50), entity: 1)
            );
            scene.Instances.Add(
                Slab(box: box, material: panel, min: new(2.5f, -1, -3), max: new(2.7f, 1, -1), entity: 2)
            );
            Look(scene: scene, position: Vector3.Zero, yaw: 0);
            StandIn(scene: scene, frame: SurfaceFrame, eye: EyeInTheSurfaceFrame);
            FilmedMeanLuminance(renderer, scene, frames: 6);

            Change(scene, CoordinateChange.TurnedBoarding);
            FilmedMeanLuminance(renderer, scene, frames: 1);
            int atTheHandOff = CellsThatHoldAPartOfThePanelsLight(renderer);
            FilmedMeanLuminance(renderer, scene, frames: 20);
            int settled = CellsThatHoldAPartOfThePanelsLight(renderer);

            settled.Should().BeGreaterThan(100, "the panel's edge crosses many cells of the floor's probes");
            atTheHandOff
                .Should()
                .BeGreaterThan(settled / 3, "the cells that saw the panel in the last axes still split their rays");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // The floor probes' cells whose light lies strictly between none and the panel's radiance of 1: split cells whose rays
    // straddle the panel's edge.
    private static int CellsThatHoldAPartOfThePanelsLight(VulkanRenderer renderer)
    {
        (float[] records, float[] cells) = renderer.ReadScreenProbes();
        int part = 0;
        for (int probe = 0; probe < records.Length / 8; probe++)
        {
            bool onTheFloor = records[8 * probe + 3] > 0 && records[8 * probe + 5] > 0.99f;
            if (!onTheFloor)
                continue;
            for (int cell = 0; cell < 64; cell++)
            {
                float light = Luminance(cells, 4 * (64 * probe + cell));
                if (light is > 0.01f and < 0.9f)
                    part++;
            }
        }
        return part;
    }

    public enum CoordinateChange
    {
        /// <summary>The camera boards a frame under its frame: its frame, its home and its place in them change.</summary>
        Boarding,

        /// <summary>The camera's home moves its origin: its place in the home changes, and the home's count of shifts.</summary>
        HomeShift,

        /// <summary>
        /// The camera boards a frame under its frame whose axes are turned a quarter about y in it (#241): its axes change
        /// too, so every place and direction relative to the eye turns.
        /// </summary>
        TurnedBoarding,
    }

    // THE SURFACE FRAME: the camera's frame and home before the change, of id 1, with the eye 1 km above its origin and off
    // its 1 m lattice. THE SHUTTLE FRAME: a frame of id 2 under it, with its origin 1,002 m above the surface frame's and the
    // axes of the surface frame.
    private const long SurfaceFrame = 1;
    private const long ShuttleFrame = 2;
    private static readonly Double3 EyeInTheSurfaceFrame = new(10.3, 1000.4, 0.2);
    private static readonly Double3 EyeInTheShuttleFrame = new(10.3, -1.6, 0.2);

    // The glowing closed box of albedo 0.8 around a camera that stands in the surface frame and looks at the box's floor.
    private static RenderSnapshot GlowingBoxInTheSurfaceFrame(VulkanRenderer renderer)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId glow = renderer.CreateMaterial(
            new(BaseColor: new(x: 0.8f, y: 0.8f, z: 0.8f, w: 1), Roughness: 1, Reflectance: 0, Emissive: new(0.5f))
        );
        RenderSnapshot scene = Gpu.DarkSnapshot();
        AddClosedBox(scene: scene, box: box, material: glow);
        Look(scene: scene, position: Vector3.Zero, yaw: 0);
        StandIn(scene: scene, frame: SurfaceFrame, eye: EyeInTheSurfaceFrame);
        return scene;
    }

    private static void Change(RenderSnapshot scene, CoordinateChange change)
    {
        if (change == CoordinateChange.HomeShift)
        {
            scene.Home.Origin -= new Double3(0, 1000, 0);
            scene.Home.LastShift = new(0, 1000, 0);
            scene.Home.Shifts++;
            PlaceInTheHome(scene);
            return;
        }
        // The surface's axes in the shuttle's: the identity, or a quarter turn about y.
        DQuaternion axes =
            change == CoordinateChange.TurnedBoarding
                ? DQuaternion.FromAxisAngle(new Double3(0, 1, 0), Math.PI / 2)
                : DQuaternion.Identity;
        TestChains.TurnTheView(scene, axes.ToQuaternion());
        StandIn(scene: scene, frame: ShuttleFrame, eye: EyeInTheShuttleFrame);
        scene.Chain.Add(
            new(FrameId: SurfaceFrame, Rotation: axes, PreviousRotation: axes)
            {
                Origin = -axes.Rotate(EyeInTheSurfaceFrame),
                PreviousOrigin = -axes.Rotate(EyeInTheSurfaceFrame),
            }
        );
    }

    /// <summary>
    /// Places the render origin at <paramref name="eye"/> in the frame of id <paramref name="frame"/>, which becomes the
    /// camera's frame, the only frame of its chain, and its home.
    /// </summary>
    private static void StandIn(RenderSnapshot scene, long frame, Double3 eye)
    {
        scene.Chain.Clear();
        scene.Chain.Add(
            new(FrameId: frame, Rotation: Quaternion.Identity, PreviousRotation: Quaternion.Identity)
            {
                Origin = -eye,
                PreviousOrigin = -eye,
            }
        );
        scene.OriginInFrame = eye;
        scene.Home = new() { Id = frame, Origin = eye };
        PlaceInTheHome(scene);
    }

    // Gives each instance of `scene` its place in the camera's home: its place from the render origin plus the origin's.
    private static void PlaceInTheHome(RenderSnapshot scene)
    {
        for (int i = 0; i < scene.Instances.Count; i++)
        {
            RenderInstance instance = scene.Instances[i];
            instance.PositionInHome = scene.Home.Origin + (Double3)instance.Position;
            scene.Instances[i] = instance;
        }
    }

    /// <summary>
    /// Cuts the camera to <paramref name="position"/>, turned by <paramref name="yaw"/> degrees about +y from -z and
    /// pitched 30° down.
    /// </summary>
    private static void Look(RenderSnapshot scene, Vector3 position, float yaw)
    {
        Quaternion rotation =
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * MathF.PI / 180) * Gpu.PitchDown(30 * MathF.PI / 180);
        scene.Camera.Position = position;
        scene.Camera.PreviousPosition = position;
        scene.Camera.Rotation = rotation;
        scene.Camera.PreviousRotation = rotation;
    }

    /// <summary>
    /// The camera stands inside the closed box of <see cref="TheInsideOfAClosedBoxOnALitFloorStaysDark"/> and looks 20° down
    /// at its floor, a mirror. Most of the mirror's rays meet the box's far wall on the screen, and a hit carries the light
    /// that leaves the wall's pixel. Under the probes that is the probes' light, as the composite gives the wall itself, so
    /// the reflected walls stay as dark as the walls. The closed forms of the environment light the walls and their
    /// reflection without the probes.
    /// </summary>
    [Fact]
    public void InsideAClosedBoxAMirrorFloorShowsTheWallsAsDarkAsTheProbesLightThem()
    {
        float lit = MeanLuminanceOverAMirrorFloor(screenProbes: false, pitch: -20);
        float probed = MeanLuminanceOverAMirrorFloor(screenProbes: true, pitch: -20);
        lit.Should().BeGreaterThan(0.02f, "the closed forms light the walls and their reflection without the probes");
        probed
            .Should()
            .BeLessThan(0.05f * lit, "a reflected wall takes the probes' light, which no ray brings into the box");
    }

    /// <summary>
    /// The camera inside the closed box looks straight down at the mirror floor, so every ray of the mirror leaves the
    /// screen toward the ceiling behind the camera. Without the hardware reflections, the rays walk the screen. Without
    /// the probes, a miss reads the environment, which holds the light at the eye. Under the probes, a miss takes the
    /// probes' reflection at the floor, as the composite's rough reflection does (#253). The probes see the closed box,
    /// which no light reaches, so the miss is near black, where the environment shows the sky.
    /// </summary>
    [Fact]
    public void InsideAClosedBoxAMirrorFloorWhoseRaysLeaveTheScreenTakesTheProbesReflectionAtTheFloor()
    {
        float lit = MeanLuminanceOverAMirrorFloor(screenProbes: false, pitch: -90, hardwareReflections: false);
        float probed = MeanLuminanceOverAMirrorFloor(screenProbes: true, pitch: -90, hardwareReflections: false);
        lit.Should().BeGreaterThan(0.02f, "a miss reads the environment's light without the probes");
        probed
            .Should()
            .BeLessThan(0.05f * lit, "a miss takes the probes' reflection at the floor, which no light reaches");
    }

    /// <summary>
    /// A rough reflection takes the light at its own surface's place from the probes' cells (#253). In a dark scene, a
    /// panel 1 m above the floor glows from every face, 5 m ahead of the eye, which stands 3 m above the floor. A metal
    /// floor of roughness 1 reflects about as a matte white floor scatters, because its lobe is about as wide as the cosine.
    /// So the light that the metal floor reflects lies near the light that a matte white floor shows in its place, the
    /// probes' irradiance over π. The image of a black floor, which holds the panel's own glow, is subtracted from both.
    /// The scene has no ambient light, so a reflection that read the environment's light would leave the metal floor black.
    /// </summary>
    [Fact]
    public void AFullyRoughMetalFloorReflectsAboutTheLightThatAMatteWhiteFloorShowsInItsPlace()
    {
        float black = FloorUnderAGlowingPanel(Black);
        float matte = FloorUnderAGlowingPanel(White) - black;
        float metal =
            FloorUnderAGlowingPanel(new(BaseColor: Vector4.One, Roughness: 1, Model: new StandardShading(Metallic: 1)))
            - black;

        matte.Should().BeGreaterThan(0.01f, "the panel's glow lights the floor beside it through the probes");
        (metal / matte)
            .Should()
            .BeInRange(0.4f, 1.3f, "the floor's rough reflection reads the probes' light around its lobe at its place");
    }

    /// <summary>
    /// A rough metal ball level with the eye, under a glowing ceiling and over a black floor, reflects the edge between
    /// them as a level line (#253). The light around the ball changes with the height of a direction alone, bright above
    /// the horizon and black below it, and the plane level with the eye and the ball's middle holds every ray that it
    /// reflects, so the reflections cross the horizon on the ball's middle row, and the dark edge just under it runs
    /// level near the middle. The probes keep their light in cells about 25° wide on an octahedral map, and a bilinear
    /// read on the map's own axes bent that edge into the cells' shapes, by 1.9 pixels, as the stars on the roughness
    /// row's balls at roughness 0.3 to 0.6 showed. The ball, of radius 0.4 m and roughness 0.4, lies 1.2 m ahead of the
    /// eye. In each column across the middle 60 % of the ball, the place under the middle where the light falls to 15 %
    /// of the light just above it, found to a fraction of a pixel, lies within 1 pixel of every other column's after 16
    /// frames.
    /// </summary>
    [Fact]
    public void ARoughBallLevelWithTheEyeReflectsTheHorizonAsAStraightLine()
    {
        VulkanRenderer renderer = Renderer(screenProbes: true);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId ball = renderer.CreateMesh(Primitives.Sphere(1f, 128, 64));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(0.5f, 0.5f, 0.5f))
            );
            MaterialId black = renderer.CreateMaterial(Black);
            MaterialId metal = renderer.CreateMaterial(
                new(BaseColor: Vector4.One, Roughness: 0.4f, Model: new StandardShading(Metallic: 1))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                Slab(box: box, material: black, min: new(-100, -1.2f, -100), max: new(100, -1, 100), entity: 10)
            );
            scene.Instances.Add(
                Slab(box: box, material: glow, min: new(-100, 3, -100), max: new(100, 3.2f, 100), entity: 11)
            );
            const float radius = 0.4f,
                distance = 1.2f;
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: ball,
                    material: metal,
                    position: Vector3.Zero,
                    scale: new(radius),
                    chainDepth: TestChains.CamerasFrame,
                    radius: radius,
                    entity: 30
                )
            );
            var eye = new Vector3(0, 0, distance);
            scene.Camera.Position = eye;
            scene.Camera.PreviousPosition = eye;
            scene.Camera.Rotation = Quaternion.Identity;
            scene.Camera.PreviousRotation = Quaternion.Identity;
            for (int frame = 0; frame < 16; frame++)
            {
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
            }
            float[] hdr = renderer.ReadHdr();
            int discPixels = (int)(MathF.Tan(MathF.Asin(radius / distance)) / MathF.Tan(Gpu.Fov / 2) * Height / 2);
            int middle = Height / 2;
            int half = (int)(0.3f * discPixels);
            var crossings = new List<float>();
            for (int x = Width / 2 - half; x < Width / 2 + half; x++)
            {
                float bright = Luminance(hdr, 4 * ((middle - discPixels / 4) * Width + x));
                float level = 0.15f * bright;
                int y = middle - discPixels / 4;
                while (y < middle + discPixels / 2 && Luminance(hdr, 4 * (y * Width + x)) >= level)
                    y++;
                float over = Luminance(hdr, 4 * ((y - 1) * Width + x));
                float under = Luminance(hdr, 4 * (y * Width + x));
                crossings.Add(y - 1 + (over - level) / MathF.Max(over - under, 1e-6f));
            }
            (crossings.Max() - crossings.Min())
                .Should()
                .BeLessThan(
                    1f,
                    $"the dark edge runs level across the ball's middle; rows {string.Join(' ', crossings.Select(c => c.ToString("F1")))}"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The hand-over from the reflection rays to the probes' reflection lies below the demo's usual roughness of 0.38
    /// (#253): there the rays, a quarter ray per pixel over a lobe about 22° wide, gave the boarding floor grain and
    /// sparkles, and the probes' reflection is still. A metal floor of roughness 0.38, 3 m below the eye, reflects a
    /// panel that glows 1 m above it. The panel's mirror image lies just below the image's middle. Off the reflection's
    /// edges, the grain of the floor's image, the mean of |luminance − its 5 × 5 box mean| over the rows from the middle to
    /// the bottom quarter, stays under 2 % of its mean after 16 frames. Rays over the whole lobe at this roughness leave
    /// several times that. The edges are the <see cref="GrainEdgeShare"/> of those pixels with the steepest light by the
    /// Sobel gradient of the image after <see cref="GrainSettledFrames"/> still frames, as #268 reads a walk's grain.
    /// Before #281 the measure took every pixel, because the probes alone reflected roughness 0.38 and gave no sharp
    /// edges. Since #281 the rays' core brings the panel's edges back at 0.38, and |luminance − its box mean| reads a
    /// sharp edge as grain: 90 % of the whole region's measure of 0.020 lay on the edges, and it did not fall after 256
    /// frames.
    /// </summary>
    [Fact]
    public void AFloorAtTheDemosUsualRoughnessReflectsWithoutGrain()
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: true
        );
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(5, 5, 5))
            );
            MaterialId metal = renderer.CreateMaterial(
                new(BaseColor: Vector4.One, Roughness: 0.38f, Model: new StandardShading(Metallic: 1))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                Slab(box: box, material: metal, min: new(-20, -3.1f, -30), max: new(20, -3, 10), entity: 10)
            );
            scene.Instances.Add(
                Slab(box: box, material: glow, min: new(-1, -2.1f, -7), max: new(1, -2, -5), entity: 11)
            );
            Look(scene, Vector3.Zero, yaw: 0);
            for (int frame = 0; frame < 16; frame++)
            {
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
            }
            float[,] luminance = LuminanceImage(renderer.ReadHdr());
            for (int frame = 16; frame < GrainSettledFrames; frame++)
            {
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
            }
            (float light, float grain) = GrainOffTheEdgesOf(
                luminance,
                GrainEdgesOf(LuminanceImage(renderer.ReadHdr()))
            );
            light.Should().BeGreaterThan(0.01f, "the floor reflects the panel's light");
            TestReport.Write($"grain off the edges {grain:F5} at roughness 0.38");
            grain.Should().BeLessThan(0.02f, "the reflection holds no grain of rays off its edges");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The mean light of <paramref name="luminance"/> off <paramref name="edges"/>, over the rows from the image's middle to
    /// its bottom quarter, and its grain there: the mean of |luminance − its 5 × 5 box mean| as a share of the mean light.
    /// </summary>
    private static (float Light, float Grain) GrainOffTheEdgesOf(float[,] luminance, bool[,] edges)
    {
        float sum = 0,
            grain = 0;
        int count = 0;
        for (int y = Height / 2; y < 3 * Height / 4; y++)
        for (int x = 2; x < Width - 2; x++)
        {
            if (edges[y, x])
                continue;
            float mean = 0;
            for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
                mean += luminance[y + dy, x + dx] / 25;
            grain += MathF.Abs(luminance[y, x] - mean);
            sum += luminance[y, x];
            count++;
        }
        return (sum / count, grain / sum);
    }

    /// <summary>The still frames after which <see cref="AFloorAtTheDemosUsualRoughnessReflectsWithoutGrain"/> finds the edges.</summary>
    private const int GrainSettledFrames = 256;

    /// <summary>The share of the grain's pixels that count as the reflection's edges: #268's share.</summary>
    private const float GrainEdgeShare = 0.1f;

    /// <summary>The luminance of each pixel of an RGBA image of the test's size.</summary>
    private static float[,] LuminanceImage(float[] rgba)
    {
        float[,] luminance = new float[Height, Width];
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
            luminance[y, x] = Luminance(rgba, 4 * (y * Width + x));
        return luminance;
    }

    /// <summary>
    /// The edges among the grain's pixels (the rows from the middle to the bottom quarter, 2 pixels in from the sides) of
    /// <paramref name="settled"/>: their <see cref="GrainEdgeShare"/> with the steepest light by the Sobel gradient.
    /// </summary>
    private static bool[,] GrainEdgesOf(float[,] settled)
    {
        float[,] steepness = new float[Height, Width];
        var all = new List<float>();
        for (int y = Height / 2; y < 3 * Height / 4; y++)
        for (int x = 2; x < Width - 2; x++)
        {
            float across =
                settled[y - 1, x + 1]
                + 2 * settled[y, x + 1]
                + settled[y + 1, x + 1]
                - settled[y - 1, x - 1]
                - 2 * settled[y, x - 1]
                - settled[y + 1, x - 1];
            float down =
                settled[y + 1, x - 1]
                + 2 * settled[y + 1, x]
                + settled[y + 1, x + 1]
                - settled[y - 1, x - 1]
                - 2 * settled[y - 1, x]
                - settled[y - 1, x + 1];
            steepness[y, x] = MathF.Sqrt(across * across + down * down);
            all.Add(steepness[y, x]);
        }
        all.Sort();
        float least = all[Math.Min(all.Count - 1, (int)((1 - GrainEdgeShare) * all.Count))];
        bool[,] edges = new bool[Height, Width];
        for (int y = Height / 2; y < 3 * Height / 4; y++)
        for (int x = 2; x < Width - 2; x++)
            edges[y, x] = steepness[y, x] > least || least > 0 && steepness[y, x] == least;
        return edges;
    }

    /// <summary>
    /// A rough reflection reads only the probes' light above its surface (#253). The camera stands 1 m above a metal floor
    /// of roughness 0.25, under a black roof that ends 12 m ahead, and looks 8° down. Beyond the roof, the ground glows, as
    /// sunlit ground beyond a hull's shadow does. The floor between the image's middle and its bottom quarter lies 8° to
    /// 23° below the eye, so its reflections go 8° to 23° up and meet the black roof or the black sky: no light. The
    /// middles of two cells of the probes lie about 25° apart, so the read of the 3 × 3 cells around a direction next to
    /// the floor's horizon takes cells below it. A probe's ray below the horizon meets the floor itself, not the glowing
    /// ground, so those cells hold no glow. The glow at the horizon itself lies in the cells next to it, so a read wider
    /// than its Gaussian of 0.2 rad brings it in: at 0.25 rad the floor read 0.115. The screen tracer is off, so the
    /// probes give every reflection.
    /// </summary>
    [Fact]
    public void AFloorUnderARoofReflectsNoneOfTheGlowingGroundThatLiesBelowItsHorizon()
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: new NoScreenTrace(),
            screenProbes: true
        );
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(5, 5, 5))
            );
            MaterialId metal = renderer.CreateMaterial(
                new(BaseColor: Vector4.One, Roughness: 0.25f, Model: new StandardShading(Metallic: 1))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                Slab(box: box, material: metal, min: new(-20, -1.1f, -12), max: new(20, -1, 10), entity: 10)
            );
            scene.Instances.Add(
                Slab(box: box, material: glow, min: new(-60, -1.1f, -80), max: new(60, -1, -12), entity: 11)
            );
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: renderer.CreateMaterial(Black),
                    min: new(-20, 0.5f, -12),
                    max: new(20, 0.6f, 10),
                    entity: 12
                )
            );
            Quaternion rotation = Gpu.PitchDown(8 * MathF.PI / 180);
            scene.Camera.Rotation = rotation;
            scene.Camera.PreviousRotation = rotation;
            for (int frame = 0; frame < 16; frame++)
            {
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
            }
            float[] hdr = renderer.ReadHdr();
            float sum = 0;
            int count = 0;
            for (int y = Height / 2 + 4; y < 3 * Height / 4; y++)
            for (int x = 0; x < Width; x++)
            {
                sum += Luminance(hdr, 4 * (y * Width + x));
                count++;
            }
            (sum / count).Should().BeLessThan(0.02f * 5, "the floor's reflections meet only the black roof and sky");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The mean luminance of the image of a floor of <paramref name="floor"/> under the glowing panel, after 16 filmed
    /// frames.
    /// </summary>
    private static float FloorUnderAGlowingPanel(MaterialDesc floor)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: true
        );
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(5, 5, 5))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: renderer.CreateMaterial(floor),
                    min: new(-20, -3.1f, -30),
                    max: new(20, -3, 10),
                    entity: 10
                )
            );
            scene.Instances.Add(
                Slab(box: box, material: glow, min: new(-1, -2.1f, -7), max: new(1, -2, -5), entity: 11)
            );
            Look(scene, Vector3.Zero, yaw: 0);
            return FilmedMeanLuminance(renderer, scene, 16);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The mean luminance of the image of the closed box with a mirror floor, under the screen tracer, with the camera
    /// turned <paramref name="pitch"/> degrees about the x axis, negative down.
    /// </summary>
    private static float MeanLuminanceOverAMirrorFloor(bool screenProbes, float pitch, bool hardwareReflections = true)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: screenProbes,
            hardwareReflections: hardwareReflections
        );
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            MaterialId mirror = renderer.CreateMaterial(
                new(BaseColor: Vector4.One, Roughness: 0, Model: new StandardShading(Metallic: 1))
            );
            RenderSnapshot scene = Gpu.Snapshot(Vector3.Normalize(new(0.3f, 1, 0.2f)));
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch * MathF.PI / 180);
            scene.Camera.Rotation = turn;
            scene.Camera.PreviousRotation = turn;
            AddClosedBox(scene: scene, box: box, material: white, floor: mirror);
            for (int frame = 0; frame < 5; frame++)
                renderer.Render(scene, 1f);
            return MeanLuminance(renderer, scene);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A furnace with a mirror floor: the camera stands inside a closed box whose walls of albedo 0.5 glow with one
    /// radiance L, looks 20° down, and the floor is a mirror without glow. A wall shows L (1 + 0.5) or more under the
    /// probes: its glow and the probes' diffuse light, which the hash grid cache raises toward L / (1 - 0.5) over the frames
    /// (<see cref="InsideAGlowingClosedBoxEverySurfaceTakesTheGlowOfAllBouncesAsItsDiffuseLight"/>). The mirror's ray
    /// that meets the far wall carries the light that leaves the wall's pixel, so the reflection shows the wall as bright
    /// as the wall itself. A hit that read no probe light would show the glow alone, L, at most two thirds of it.
    /// </summary>
    [Fact]
    public void InsideAGlowingClosedBoxAMirrorFloorShowsTheFarWallAsBrightAsTheWallItself()
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: true
        );
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId glow = renderer.CreateMaterial(
                new(
                    BaseColor: new(x: 0.5f, y: 0.5f, z: 0.5f, w: 1),
                    Roughness: 1,
                    Reflectance: 0,
                    Emissive: new(0.5f, 0.5f, 0.5f)
                )
            );
            MaterialId mirror = renderer.CreateMaterial(
                new(BaseColor: Vector4.One, Roughness: 0, Model: new StandardShading(Metallic: 1))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -20 * MathF.PI / 180);
            scene.Camera.Rotation = turn;
            scene.Camera.PreviousRotation = turn;
            AddClosedBox(scene: scene, box: box, material: glow, floor: mirror);
            for (int frame = 0; frame < 8; frame++)
                renderer.Render(scene, 1f);
            float[] hdr = renderer.ReadHdr();
            // A point on the far wall, half a meter above the floor, and its mirror image half a meter below the floor.
            float wall = MeanLuminanceAround(hdr, turn, new(0, BoxLow.Y + 0.5f, BoxLow.Z));
            float reflection = MeanLuminanceAround(hdr, turn, new(0, BoxLow.Y - 0.5f, BoxLow.Z));
            wall.Should().BeGreaterThan(0.05f, "the walls glow");
            (reflection / wall)
                .Should()
                .BeInRange(0.9f, 1.1f, "the hit carries the wall's glow and its diffuse light from the probes");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A mirror floor under the open sky of the hemisphere, seen straight down: every ray of the mirror leaves the screen
    /// toward the sky. The scene has no star, so the sky alone lights the mirror: a star's highlight would outshine the
    /// sky's reflection. Without the hardware reflections, the rays walk the screen, and under the probes a miss takes the
    /// probes' reflection at the floor (#253). The probes on the floor see the same sky as the environment, so a miss
    /// reflects about the sky that the environment shows without the probes. A miss that read no probe light would be
    /// black.
    /// </summary>
    [Fact]
    public void UnderAnOpenSkyAMirrorFloorWhoseRaysLeaveTheScreenReflectsTheSkyThatTheProbesSee()
    {
        float lit = MirrorUnderTheSkyLuminance(screenProbes: false);
        float probed = MirrorUnderTheSkyLuminance(screenProbes: true);
        lit.Should().BeGreaterThan(0.02f, "the mirror reflects the sky");
        (probed / lit).Should().BeInRange(0.8f, 1.05f, "the probes see the sky that the environment holds");
    }

    /// <summary>
    /// A reflection takes the light at its own surface's place (#247). The camera looks 45° down at a mirror floor 1 m
    /// below it, in a dark scene. A panel that glows hangs 1 m above the eye and 6 to 11 m ahead, above the top of the
    /// screen. The mirror point 20° below the eye's horizon reflects a ray 20° up, which leaves the screen and meets the
    /// panel's underside 8.2 m ahead. So that point shows the panel. The light at the eye has nothing in that direction:
    /// the scene's ambient light is 0. A miss that read the light at the eye would leave the point black.
    /// </summary>
    [Fact]
    public void AMirrorPointWhoseRayLeavesTheScreenShowsTheGlowingPanelThatItsRayMeets()
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: true
        );
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId mirror = renderer.CreateMaterial(
                new(BaseColor: Vector4.One, Roughness: 0, Model: new StandardShading(Metallic: 1))
            );
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(0.5f, 0.5f, 0.5f))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                Slab(box: box, material: mirror, min: new(-20, -1.2f, -20), max: new(20, -1, 5), entity: 1)
            );
            scene.Instances.Add(Slab(box: box, material: glow, min: new(-3, 1, -11), max: new(3, 1.2f, -6), entity: 2));
            var down = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 4);
            float reflection = MeanLuminanceAfterFrames(
                renderer: renderer,
                scene: scene,
                turn: down,
                world: new(0, -1, -1 / MathF.Tan(MathF.PI / 9))
            );
            // The panel itself, seen straight from the eye: its underside's middle.
            var up = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.Atan(1 / 8.5f));
            float panel = MeanLuminanceAfterFrames(renderer: renderer, scene: scene, turn: up, world: new(0, 1, -8.5f));
            panel.Should().BeGreaterThan(0.05f, "the panel glows");
            (reflection / panel)
                .Should()
                .BeInRange(0.8f, 1.1f, "the mirror's ray leaves the screen and meets the panel, whose glow it carries");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A reflection ray reads the light that the screen already computed for a hit that the screen shows (#247). A rough
    /// metal wall 6 m ahead stands on a mirror floor, under the test star behind the camera. The wall's light on the
    /// screen is the star's broad highlight, a specular term. A hit that the ray scene lit on its own would be black,
    /// because the lit hit takes only diffuse light and glow, and metal has no diffuse color. The wall's mirror image,
    /// 1 m lower than the wall point below the floor, shows the wall point's own light.
    /// </summary>
    [Fact]
    public void AMirrorRayThatMeetsASurfaceTheScreenShowsCarriesTheScreensLightOfIt()
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: true
        );
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId mirror = renderer.CreateMaterial(
                new(BaseColor: Vector4.One, Roughness: 0, Model: new StandardShading(Metallic: 1))
            );
            MaterialId metal = renderer.CreateMaterial(
                new(BaseColor: Vector4.One, Roughness: 0.6f, Model: new StandardShading(Metallic: 1))
            );
            RenderSnapshot scene = Gpu.Snapshot(Vector3.Normalize(new(0, 0.5f, 1)));
            scene.Ambient = default;
            scene.Instances.Add(
                Slab(box: box, material: mirror, min: new(-20, -1.2f, -20), max: new(20, -1, 5), entity: 1)
            );
            scene.Instances.Add(
                Slab(box: box, material: metal, min: new(-4, -1, -6.2f), max: new(4, 3, -6), entity: 2)
            );
            float wall = MeanLuminanceAfterFrames(
                renderer: renderer,
                scene: scene,
                turn: Quaternion.Identity,
                world: new(0, -0.5f, -6)
            );
            float reflection = MeanLuminanceAround(renderer.ReadHdr(), Quaternion.Identity, new(0, -1.5f, -6));
            wall.Should().BeGreaterThan(0.05f, "the star's highlight lights the metal wall");
            (reflection / wall)
                .Should()
                .BeInRange(0.8f, 1.2f, "the mirror's ray reads the light that the screen shows at the wall point");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A reflection ray whose hit projects inside the screen, where the screen shows a nearer surface, lights the hit
    /// itself (#247). The eye looks straight ahead over a mirror floor 1 m below it, in a dark scene. The mirror point 3 m
    /// ahead reflects a ray that meets a glowing panel's face 10 m ahead and 1.33 m up, 7.6° above the view's center. A
    /// black slab 5 m ahead, 0.2 to 0.9 m up, hides that point of the panel from the eye, and the ray passes 0.33 m below
    /// the slab. So the screen at the hit's pixel shows the slab, 5 m nearer than the hit. A ray that took the screen's
    /// light there would show the black slab, and a ray that lights its hit shows the panel's glow.
    /// </summary>
    [Fact]
    public void AMirrorRayWhoseHitANearerSurfaceHidesFromTheEyeShowsTheHitAndNotTheNearerSurface()
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: true
        );
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId mirror = renderer.CreateMaterial(
                new(BaseColor: Vector4.One, Roughness: 0, Model: new StandardShading(Metallic: 1))
            );
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(0.5f, 0.5f, 0.5f))
            );
            MaterialId black = renderer.CreateMaterial(Black);
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                Slab(box: box, material: mirror, min: new(-20, -1.2f, -20), max: new(20, -1, 5), entity: 1)
            );
            scene.Instances.Add(
                Slab(box: box, material: glow, min: new(-3, 0.5f, -10.2f), max: new(3, 2.5f, -10), entity: 2)
            );
            scene.Instances.Add(
                Slab(box: box, material: black, min: new(-3, 0.2f, -5.2f), max: new(3, 0.9f, -5), entity: 3)
            );
            float reflection = MeanLuminanceAfterFrames(
                renderer: renderer,
                scene: scene,
                turn: Quaternion.Identity,
                world: new(0, -1, -3)
            );
            float hidden = MeanLuminanceAround(renderer.ReadHdr(), Quaternion.Identity, new(0, 4f / 3, -10));
            // The panel where the eye sees it above the slab.
            float panel = MeanLuminanceAround(renderer.ReadHdr(), Quaternion.Identity, new(0, 2.2f, -10));
            panel.Should().BeGreaterThan(0.05f, "the panel glows");
            hidden.Should().BeLessThan(0.05f * panel, "the black slab hides the hit from the eye");
            (reflection / panel)
                .Should()
                .BeInRange(
                    0.8f,
                    1.1f,
                    "the screen shows the slab at the hit's pixel, so the ray lights the panel itself"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A smooth mirror that fills the view in open space reflects the stars under the probes as it does without them
    /// (#247). Every ray of the mirror leaves the scene behind the camera. The sky there is black apart from the stars,
    /// so the stars are the mirror's whole light. A miss that read the painted sky alone would leave the mirror black.
    /// </summary>
    [Fact]
    public void AMirrorInOpenSpaceReflectsTheStarsUnderTheProbesAsItDoesWithoutThem()
    {
        float lit = MirrorInOpenSpaceLuminance(screenProbes: false);
        float probed = MirrorInOpenSpaceLuminance(screenProbes: true);
        lit.Should().BeGreaterThan(0, "the mirror reflects the stars");
        (probed / lit).Should().BeInRange(0.9f, 1.1f, "a ray that leaves the ray scene reads the reflected stars");
    }

    private static float MirrorInOpenSpaceLuminance(bool screenProbes)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            environmentMap: SceneEnvironmentMap.Default with
            {
                FaceSize = 32,
            },
            screenTrace: ScreenTrace.Default,
            screenProbes: screenProbes
        );
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId mirror = renderer.CreateMaterial(
                new(BaseColor: Vector4.One, Roughness: 0, Model: new StandardShading(Metallic: 1))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                Slab(box: box, material: mirror, min: new(-20, -20, -3.2f), max: new(20, 20, -3), entity: 1)
            );
            return MeanLuminance(renderer, scene, frames: 5);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The mean luminance around the pixel of <paramref name="world"/> after 8 frames of <paramref name="scene"/> with the
    /// camera turned by <paramref name="turn"/> (<see cref="MeanLuminanceAround"/>).
    /// </summary>
    private static float MeanLuminanceAfterFrames(
        VulkanRenderer renderer,
        RenderSnapshot scene,
        Quaternion turn,
        Vector3 world
    )
    {
        scene.Camera.Rotation = turn;
        scene.Camera.PreviousRotation = turn;
        for (int frame = 0; frame < 8; frame++)
            renderer.Render(scene, 1f);
        return MeanLuminanceAround(renderer.ReadHdr(), turn, world);
    }

    private static float MirrorUnderTheSkyLuminance(bool screenProbes)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: screenProbes,
            hardwareReflections: false
        );
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId mirror = renderer.CreateMaterial(
                new(BaseColor: Vector4.One, Roughness: 0, Model: new StandardShading(Metallic: 1))
            );
            RenderSnapshot scene = Gpu.Snapshot(Vector3.Normalize(new(0.3f, 1, 0.2f)));
            scene.Lights.Clear();
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2);
            scene.Camera.Rotation = turn;
            scene.Camera.PreviousRotation = turn;
            scene.Instances.Add(
                Slab(box: box, material: mirror, min: new(-20, -1.2f, -20), max: new(20, -1, 20), entity: 1)
            );
            for (int frame = 0; frame < 5; frame++)
                renderer.Render(scene, 1f);
            return MeanLuminance(renderer, scene);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The mean luminance of the 5 × 5 pixels of <paramref name="hdr"/> around the pixel where the camera at the origin,
    /// turned by <paramref name="turn"/>, sees the point <paramref name="world"/>.
    /// </summary>
    private static float MeanLuminanceAround(float[] hdr, Quaternion turn, Vector3 world)
    {
        var view = Vector3.Transform(world, Quaternion.Inverse(turn));
        float scale = MathF.Tan(Gpu.Fov / 2);
        float aspect = (float)Width / Height;
        int column = (int)((1 + view.X / -view.Z / (scale * aspect)) / 2 * Width);
        int row = (int)((1 - view.Y / -view.Z / scale) / 2 * Height);
        double sum = 0;
        for (int y = row - 2; y <= row + 2; y++)
        for (int x = column - 2; x <= column + 2; x++)
            sum += Luminance(hdr, (y * Width + x) * 4);
        return (float)(sum / 25);
    }

    /// <summary>The inner corners of the closed box around the camera, in m, and the thickness of its walls.</summary>
    private static readonly Vector3 BoxLow = new(-1, -1, -2),
        BoxHigh = new(1, 1, 0.5f);

    private const float BoxWall = 0.1f;

    /// <summary>
    /// The six walls of the closed box of <paramref name="material"/> around the camera, with a floor of
    /// <paramref name="floor"/> when it is given.
    /// </summary>
    private static void AddClosedBox(RenderSnapshot scene, MeshId box, MaterialId material, MaterialId? floor = null)
    {
        Vector3 inner0 = BoxLow,
            inner1 = BoxHigh;
        Vector3 outer0 = inner0 - new Vector3(BoxWall),
            outer1 = inner1 + new Vector3(BoxWall);
        uint entity = 10;
        void Wall(Vector3 min, Vector3 max, MaterialId? own = null) =>
            scene.Instances.Add(Slab(box: box, material: own ?? material, min: min, max: max, entity: entity++));
        Wall(outer0, outer1 with { X = inner0.X });
        Wall(outer0 with { X = inner1.X }, outer1);
        Wall(outer0, outer1 with { Y = inner0.Y }, floor);
        Wall(outer0 with { Y = inner1.Y }, outer1);
        Wall(outer0, outer1 with { Z = inner0.Z });
        Wall(outer0 with { Z = inner1.Z }, outer1);
    }

    /// <summary>The mean luminance of the HDR image after <paramref name="frames"/> frames of <paramref name="scene"/>.</summary>
    private static float MeanLuminance(VulkanRenderer renderer, RenderSnapshot scene, int frames = 3)
    {
        for (int frame = 0; frame < frames; frame++)
            renderer.Render(scene, 1f);
        return MeanHdrLuminance(renderer);
    }

    /// <summary>
    /// Films <paramref name="frames"/> frames of <paramref name="scene"/>, one tick of the clock each, so that each is one
    /// draw that continues the last and none is a still, and returns the last frame's mean HDR luminance.
    /// </summary>
    private static float FilmedMeanLuminance(VulkanRenderer renderer, RenderSnapshot scene, int frames)
    {
        for (int frame = 0; frame < frames; frame++)
        {
            scene.Time += FrameHistoryTesting.FilmStep;
            renderer.Render(scene, 1f);
        }
        return MeanHdrLuminance(renderer);
    }

    private static float MeanHdrLuminance(VulkanRenderer renderer)
    {
        float[] hdr = renderer.ReadHdr();
        double sum = 0;
        for (int at = 0; at < hdr.Length; at += 4)
            sum += Luminance(hdr, at);
        return (float)(sum / (hdr.Length / 4));
    }

    /// <summary>
    /// A white wall 4 m ahead faces the camera and the star behind it, over a black floor. The rays of the floor's probes
    /// that meet the wall carry the light that the direct pass gives the wall's pixels: the hit is lit as a pixel is. A
    /// cell holds the mean of its rays, so a cell on the wall's edge holds less, and no cell holds more. The rays go one per
    /// cell: a steered block's cell holds its share of the block's ray, and a guided cell holds its rays' light over
    /// their density (screen_probe_trace.comp).
    /// </summary>
    [Fact]
    public void ARayThatHitsALitWallCarriesTheLightThatTheDirectPassGivesTheWall()
    {
        VulkanRenderer renderer = Renderer(screenProbes: true);
        try
        {
            renderer.ScreenProbeFilterPasses = 0;
            renderer.ScreenProbeSteering = false;
            renderer.ScreenProbeGuiding = false;
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            MaterialId black = renderer.CreateMaterial(Black);
            RenderSnapshot scene = Gpu.Snapshot(Vector3.Normalize(new(0, 0.3f, 1)));
            scene.Ambient = default;
            Quaternion camera = Gpu.PitchDown(15 * MathF.PI / 180);
            scene.Camera.Rotation = camera;
            scene.Camera.PreviousRotation = camera;
            scene.Instances.Add(
                Slab(box: box, material: black, min: new(-200, -1.2f, -4), max: new(200, -1, 1), entity: 1)
            );
            scene.Instances.Add(
                Slab(box: box, material: white, min: new(-200, -1.2f, -4.2f), max: new(200, 200, -4), entity: 2)
            );
            for (int frame = 0; frame < 3; frame++)
                renderer.Render(scene, 1f);

            float[] direct = renderer.ReadDirectDiffuse();
            Vector2 pixel = Gpu.Project(point: new(0, 0.5f, -4), cameraRotation: camera, width: Width, height: Height);
            int wallAt = 4 * ((int)pixel.Y * Width + (int)pixel.X);
            float wall = Luminance(direct, wallAt);
            wall.Should().BeGreaterThan(0.05f, "the star lights the wall's pixel");

            (float[] records, float[] cells) = renderer.ReadScreenProbes();
            var hits = new List<float>();
            for (int probe = 0; probe < records.Length / 8; probe++)
            {
                bool onTheFloor = records[8 * probe + 3] > 0 && records[8 * probe + 5] > 0.99f;
                if (!onTheFloor)
                    continue;
                for (int cell = 0; cell < 64; cell++)
                {
                    float light = Luminance(cells, 4 * (64 * probe + cell));
                    if (light > 0.05f * wall)
                        hits.Add(light / wall);
                }
            }
            hits.Count(ratio => Math.Abs(ratio - 1) <= 0.02f)
                .Should()
                .BeGreaterThan(
                    200,
                    "many of the floor probes' cells see only the wall, and a hit is lit as a pixel is"
                );
            hits.Should()
                .AllSatisfy(ratio => ratio.Should().BeLessThan(1.02f, "no ray carries more than the wall's light"));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>The hemisphere ambient light of the open-floor tests: a red sky over a blue ground, without the map.</summary>
    private static readonly AmbientLight RedSkyBlueGround = new()
    {
        SkyColor = new(0.6f, 0.05f, 0.05f),
        GroundColor = new(0.05f, 0.05f, 0.6f),
        Intensity = 1f,
    };

    /// <summary>
    /// A white floor 40 m wide lies 1.1 m below the camera, open above, under only the hemisphere ambient light, without
    /// the map. Every ray of a floor probe leaves the ray scene, so it reads the distant environment in its direction, and
    /// the hemisphere is that environment (issue #229). So the probes give the floor the sky's light, as the closed form of
    /// the hemisphere does when the probes are off.
    /// </summary>
    [Fact]
    public void UnderTheHemisphereAloneAnOpenFloorTakesTheSkysLightThroughTheProbes()
    {
        Vector3 closed = OpenFloorColor(HemisphereUp.Along(Vector3.UnitY), screenProbes: false);
        Vector3 probed = OpenFloorColor(HemisphereUp.Along(Vector3.UnitY), screenProbes: true);
        closed.X.Should().BeGreaterThan(5 * closed.Z, "the closed form gives an up-facing floor the red sky");
        ExpectChannelsNear(probed, closed, "the probes' rays read the hemisphere where they leave the ray scene");
    }

    /// <summary>
    /// The same open floor, but its instance's hemisphere has its up straight down, so the floor faces the ground color.
    /// A ray that leaves the ray scene reads the hemisphere by the up of the probe's own instance, as the closed form
    /// reads it by the pixel's instance, so the probes give the floor the blue ground's light.
    /// </summary>
    [Fact]
    public void AnOpenFloorWhoseHemisphereUpPointsDownTakesTheGroundsLightThroughTheProbes()
    {
        Vector3 closed = OpenFloorColor(HemisphereUp.Along(-Vector3.UnitY), screenProbes: false);
        Vector3 probed = OpenFloorColor(HemisphereUp.Along(-Vector3.UnitY), screenProbes: true);
        closed.Z.Should().BeGreaterThan(5 * closed.X, "the closed form gives the floor the blue ground");
        ExpectChannelsNear(probed, closed, "the probes read the hemisphere by the up of the floor's own instance");
    }

    /// <summary>
    /// The open floor's hemisphere leads up away from a point 100 m below it, as a planet's does. The probes read the up
    /// at the probe's point, away from that point, so they give the floor the red sky, as the closed form does.
    /// </summary>
    [Fact]
    public void AnOpenFloorWhoseHemisphereLeadsAwayFromAPointBelowItTakesTheSkysLightThroughTheProbes()
    {
        var awayFromBelow = HemisphereUp.AwayFrom(new(0, -100, 0));
        Vector3 closed = OpenFloorColor(awayFromBelow, screenProbes: false);
        Vector3 probed = OpenFloorColor(awayFromBelow, screenProbes: true);
        closed.X.Should().BeGreaterThan(5 * closed.Z, "the closed form gives the floor the red sky");
        ExpectChannelsNear(probed, closed, "the probes read the up away from the hemisphere's point");
    }

    /// <summary>
    /// Two open floors meet under the camera: the left one's hemisphere has its up straight down, and the right one's
    /// straight up. The left one is the first instance of the ray scene. Each probe reads the hemisphere of the instance
    /// that it stands on, so the left floor takes the blue ground and the right floor the red sky, as in the closed form.
    /// The outer thirds of the image lie beyond the reach of the probes' spatial filter from the seam.
    /// </summary>
    [Fact]
    public void TwoFloorsSideBySideTakeEachTheHemisphereOfItsOwnInstanceThroughTheProbes()
    {
        (Vector3 Left, Vector3 Right) closed = TwoFloorColors(screenProbes: false);
        (Vector3 Left, Vector3 Right) probed = TwoFloorColors(screenProbes: true);
        closed.Left.Z.Should().BeGreaterThan(5 * closed.Left.X, "the closed form gives the left floor the blue ground");
        closed.Right.X.Should().BeGreaterThan(5 * closed.Right.Z, "the closed form gives the right floor the red sky");
        ExpectChannelsNear(probed.Left, closed.Left, "the left floor's probes read the left floor's hemisphere");
        ExpectChannelsNear(probed.Right, closed.Right, "the right floor's probes read the right floor's hemisphere");
    }

    private static (Vector3 Left, Vector3 Right) TwoFloorColors(bool screenProbes)
    {
        VulkanRenderer renderer = Renderer(screenProbes);
        try
        {
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Ambient = RedSkyBlueGround;
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            scene.Instances.Add(
                OpenFloor(box: box, white: white, hemisphere: HemisphereUp.Along(-Vector3.UnitY), minX: -20, maxX: 0)
            );
            scene.Instances.Add(
                OpenFloor(box: box, white: white, hemisphere: HemisphereUp.Along(Vector3.UnitY), minX: 0, maxX: 20)
            );
            Render(renderer, scene);
            return (
                MeanBottomColor(renderer, fromX: 0, toX: Width / 3),
                MeanBottomColor(renderer, fromX: 2 * Width / 3, toX: Width)
            );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A white floor under a painted butterscotch sky and the environment map, with no hemisphere and no light that reaches
    /// the floor. The map holds the ray scene's surfaces and, where none lies, the sky, so the sky is the only part of the
    /// map beyond the ray scene. A probe ray that leaves the ray scene reads it, and the probes give the floor the light
    /// that the map's closed form gives it when the probes are off.
    /// </summary>
    [Fact]
    public void UnderAPaintedSkyAndTheMapAnOpenFloorTakesTheSkysLightThroughTheProbes()
    {
        Vector3 closed = SkyLitFloorColor(screenProbes: false, map: true, ambient: default);
        Vector3 probed = SkyLitFloorColor(screenProbes: true, map: true, ambient: default);
        closed.X.Should().BeGreaterThan(0.05f, "the map's closed form gives the floor the sky");
        ExpectChannelsNear(probed, closed, "the probes' rays read the sky where they leave the ray scene");
    }

    /// <summary>
    /// The same floor under the painted sky and the red-and-blue hemisphere, without the map. The hemisphere then stands
    /// for the whole distant environment, the sky's light included, as in the closed form, which reads the hemisphere
    /// alone. So a probe ray that leaves the ray scene reads the hemisphere and not the painted sky too, and the probes
    /// give the floor the closed form's light.
    /// </summary>
    [Fact]
    public void WithoutTheMapAnOpenFloorUnderAPaintedSkyTakesTheHemisphereAloneThroughTheProbes()
    {
        Vector3 closed = SkyLitFloorColor(screenProbes: false, map: false, ambient: RedSkyBlueGround);
        Vector3 probed = SkyLitFloorColor(screenProbes: true, map: false, ambient: RedSkyBlueGround);
        closed.X.Should().BeGreaterThan(5 * closed.Z, "the closed form gives the floor the red sky of the hemisphere");
        ExpectChannelsNear(
            probed,
            closed,
            "without the map, a ray that leaves the ray scene reads the hemisphere alone"
        );
    }

    private static void ExpectChannelsNear(Vector3 actual, Vector3 expected, string because)
    {
        for (int channel = 0; channel < 3; channel++)
            actual[channel]
                .Should()
                .BeApproximately(
                    expected[channel],
                    0.1f * expected[channel] + 0.002f,
                    $"{because}: {actual} against {expected}"
                );
    }

    /// <summary>
    /// A white open floor 40 m deep and 0.2 m thick, from <paramref name="minX"/> to <paramref name="maxX"/> m across, with
    /// its top 1.1 m below the camera.
    /// </summary>
    private static RenderInstance OpenFloor(
        MeshId box,
        MaterialId white,
        HemisphereUp hemisphere,
        float minX = -20,
        float maxX = 20
    ) =>
        RenderInstance.Create(
            mesh: box,
            material: white,
            position: new((minX + maxX) / 2, -1.2f, -10),
            rotation: Quaternion.Identity,
            scale: new(maxX - minX, 0.2f, 40),
            boundingRadius: 0,
            hemisphere: hemisphere,
            chainDepth: TestChains.CamerasFrame,
            flags: RenderFlags.CastsShadow | RenderFlags.Visible,
            entityIndex: minX < 0 ? 1u : 2u,
            part: 0
        );

    private static Vector3 OpenFloorColor(HemisphereUp hemisphere, bool screenProbes)
    {
        VulkanRenderer renderer = Renderer(screenProbes);
        try
        {
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Ambient = RedSkyBlueGround;
            scene.Instances.Add(
                OpenFloor(
                    box: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                    white: renderer.CreateMaterial(White),
                    hemisphere: hemisphere
                )
            );
            Render(renderer, scene);
            return MeanBottomColor(renderer);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The open floor under a painted butterscotch sky and <paramref name="ambient"/>, with the environment map when
    /// <paramref name="map"/>.
    /// </summary>
    private static Vector3 SkyLitFloorColor(bool screenProbes, bool map, AmbientLight ambient)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            environmentMap: map ? SceneEnvironmentMap.Default with { FaceSize = 32 } : null,
            screenProbes: screenProbes
        );
        try
        {
            // The sun stands high, so that the sky is painted, but sends almost nothing.
            RenderSnapshot scene = Gpu.Snapshot(Vector3.Normalize(new(0.3f, 1, 0.2f)), starIrradiance: 1e-6f);
            scene.Ambient = ambient;
            var medium = new PlanetMedium(
                Radius: 3_389_500,
                SurfaceDensity: 0.02f,
                ScaleHeight: 11_100,
                Drag: 2,
                SkyRadiance: new(0.6f, 0.4f, 0.25f)
            );
            var center = new Vector3(0, -((float)medium.Radius + 1.1f), 0);
            scene.Atmosphere = new(Center: center, PreviousCenter: center, Medium: medium, Sun: 0);
            scene.Instances.Add(
                OpenFloor(
                    box: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                    white: renderer.CreateMaterial(White),
                    hemisphere: HemisphereUp.Along(Vector3.UnitY)
                )
            );
            Render(renderer, scene);
            return MeanBottomColor(renderer);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>Three frames of <paramref name="scene"/>.</summary>
    private static void Render(VulkanRenderer renderer, RenderSnapshot scene)
    {
        for (int frame = 0; frame < 3; frame++)
            renderer.Render(scene, 1f);
    }

    /// <summary>
    /// The mean HDR color of the bottom quarter of the last frame, all floor, in the columns from <paramref name="fromX"/>
    /// up to <paramref name="toX"/>.
    /// </summary>
    private static Vector3 MeanBottomColor(VulkanRenderer renderer, int fromX = 0, int toX = Width)
    {
        float[] hdr = renderer.ReadHdr();
        Vector3 sum = Vector3.Zero;
        int count = 0;
        for (int y = 3 * Height / 4; y < Height; y++)
        for (int x = fromX; x < toX; x++)
        {
            int at = 4 * (y * Width + x);
            sum += new Vector3(hdr[at], hdr[at + 1], hdr[at + 2]);
            count++;
        }
        return sum / count;
    }

    /// <summary>
    /// A cabin lamp under a white roof, over a black floor, with no other light: a black panel 1.2 m square and 0.1 m
    /// thick against the roof, which glows with the face radiance of the rectangle light on its lower face, and holds that
    /// light. The light shines down, so the roof lies behind it, and the black floor sends nothing back. An entity sends
    /// its power once, through its light, so a probe ray that meets the panel's glowing side counts no glow, and the roof
    /// beside the panel stays as dark as the roof away from it. This is the walk slice's test of the ceiling panels
    /// (issue #229), without the Earth's light through the cabin's windows, whose blotches of white cloud and blue sea hide
    /// a warm ring in the cabin's picture.
    /// </summary>
    [Fact]
    public void ACeilingPanelThatHoldsItsLightSendsNoGlowToTheRoofBesideIt()
    {
        VulkanRenderer renderer = Renderer(screenProbes: true);
        try
        {
            const float side = 1.2f;
            var panelCenter = new Vector3(0, 1.95f, -3);
            Quaternion camera = Gpu.PitchDown(-35 * MathF.PI / 180);
            RenderSnapshot scene = WhiteRoofOverBlackFloor(renderer, camera);
            AddCeilingPanel(renderer: renderer, scene: scene, panelCenter: panelCenter, side: side, power: 60);
            for (int frame = 0; frame < 3; frame++)
                renderer.Render(scene, 1f);
            float[] hdr = renderer.ReadHdr();

            float panel = MeanLuminanceAround(hdr, camera, panelCenter - new Vector3(0, 0.05f, 0));
            float beside = MeanLuminanceAround(hdr, camera, panelCenter + new Vector3(side / 2 + 0.25f, 0.05f, 0));
            float away = MeanLuminanceAround(hdr, camera, panelCenter + new Vector3(-side / 2 - 1.8f, 0.05f, 0));
            panel.Should().BeGreaterThan(1, "the camera sees the panel's glowing lower face");
            (beside - away)
                .Should()
                .BeLessThan(1e-4f * panel, "the panel holds its light, so its glowing sides send the roof nothing");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>A dark scene with a white roof 2 m above the camera and a black floor 1.7 m below it.</summary>
    private static RenderSnapshot WhiteRoofOverBlackFloor(VulkanRenderer renderer, Quaternion camera)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        RenderSnapshot scene = Gpu.DarkSnapshot();
        scene.Camera.Rotation = camera;
        scene.Camera.PreviousRotation = camera;
        scene.Instances.Add(
            Slab(
                box: box,
                material: renderer.CreateMaterial(White),
                min: new(-20, 2, -20),
                max: new(20, 2.2f, 20),
                entity: 1
            )
        );
        scene.Instances.Add(
            Slab(
                box: box,
                material: renderer.CreateMaterial(Black),
                min: new(-20, -1.9f, -20),
                max: new(20, -1.7f, 20),
                entity: 2
            )
        );
        return scene;
    }

    /// <summary>
    /// A black panel <paramref name="side"/> m square and 0.1 m thick, centered at <paramref name="panelCenter"/>, whose
    /// lower face glows with the face radiance of a downward rectangle light of <paramref name="power"/> W, and that
    /// light, which belongs to the panel's entity.
    /// </summary>
    private static void AddCeilingPanel(
        VulkanRenderer renderer,
        RenderSnapshot scene,
        Vector3 panelCenter,
        float side,
        float power
    )
    {
        float faceRadiance = (float)(LightUnits.RectIntensity(power) / (side * side));
        MaterialId glow = renderer.CreateMaterial(
            new(
                BaseColor: Vector4.UnitW,
                Roughness: 1,
                Reflectance: 0,
                Emissive: new(faceRadiance, faceRadiance, faceRadiance)
            )
        );
        scene.Instances.Add(
            Slab(
                box: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                material: glow,
                min: panelCenter - new Vector3(side / 2, 0.05f, side / 2),
                max: panelCenter + new Vector3(side / 2, 0.05f, side / 2),
                entity: Gpu.LampEntity
            )
        );
        Vector3 lightAt = panelCenter - new Vector3(0, 0.05f, 0);
        var down = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2);
        scene.Lights.Add(
            new RectRenderLight(
                EntityIndex: Gpu.LampEntity,
                EntityGeneration: 0,
                Position: lightAt,
                PreviousPosition: lightAt,
                Rotation: down,
                PreviousRotation: down,
                Color: Vector3.One,
                Power: power,
                Width: side,
                Height: side,
                CastsShadow: false,
                ChainDepth: TestChains.CamerasFrame
            )
        );
    }
}
