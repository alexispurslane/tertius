using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The rest cache of the light volume's capture (#151, step 2; wiki light-volume-walls, "Rest cache of the capture"). The
/// cache keeps, for each lattice cell that the grids hold, the capture's words of the surfaces at rest, so that a frame
/// captures only the movers and the hand-over band. A frame's capture with the cache must equal a full capture, the
/// capture of every surface in the frame, word for word on one machine. These tests render each frame twice, with one
/// renderer that keeps the cache and one that captures in full (<see cref="VulkanRenderer.UseRestCache"/>), and compare
/// the capture's own words (<see cref="VulkanRenderer.KeepVolumeCapture"/>).
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeRestCacheTests
{
    // Where the scene stands in the camera's physics home: far from the home's origin, on whole meters.
    private static readonly Double3 SceneInHome = new(1234, 6, -2000);

    // A move of the home's origin, as a recenter makes it, off every grid's lattice, in short binary fractions.
    private static readonly Double3 Recenter = new(1024.375, -3.625, 640.125);

    // The slots of a level 0 slab of 16 × 16 cells, which a step of that grid alone along one axis enters.
    private const int FineSlab = 16 * 16;

    // Every cell of the three grids: 16³ + 16³ + 18³.
    private const int CellCount = 14024;

    /// <summary>
    /// A seeded camera path walks through a still scene with a mover: moves of millimeters inside one placement of the
    /// grids, steps of each grid back and forth, diagonal steps, a jump of meters, a jump past the anchor's reach, a
    /// recenter of the home and two shifts between frames. On every frame, the capture with the cache equals a full
    /// capture, word for word, and the cache's invariants hold.
    /// </summary>
    [Fact]
    public void TheCachedCaptureEqualsAFullCaptureOnEveryFrameOfARandomCameraPath()
    {
        var random = new Random(151);
        var frames = new List<Frame>();
        Vector3 eye = new(0.31f, 0.07f, -0.19f);
        long shifts = 0;
        Double3 moved = Double3.Zero;
        for (int frame = 0; frame < 28; frame++)
        {
            Double3 lastShift = Double3.Zero;
            switch (frame)
            {
                case 9:
                    eye += new Vector3(3.3f, -0.6f, 2.1f);
                    break;
                case 14:
                    eye += new Vector3(19.5f, 0, -0.4f);
                    break;
                case 17:
                    eye -= new Vector3(19.25f, 0, -0.4f);
                    break;
                case 20:
                    shifts++;
                    lastShift = Recenter;
                    moved += Recenter;
                    break;
                case 24:
                    shifts += 2;
                    lastShift = Recenter;
                    moved += 2 * Recenter;
                    break;
                default:
                    eye += Step(random);
                    break;
            }
            frames.Add(new(Eye: eye, Shifts: shifts, LastShift: lastShift, Moved: moved, Scene: StillScene(frame)));
        }

        List<string> differences = CompareWithFullCapture(frames);

        differences.Should().BeEmpty();
    }

    /// <summary>
    /// On a seeded camera path, seeded changes strike the instances at rest: a new instance, a removal, a hidden one, a
    /// change of mesh, of material, of scale and of pose, an instance that starts moving and one that stops. On every
    /// frame, the capture with the cache equals a full capture, word for word, and the cache's invariants hold.
    /// </summary>
    [Fact]
    public void TheCachedCaptureEqualsAFullCaptureUnderRandomChangesOfInstancesAtRest()
    {
        var random = new Random(1510);
        var frames = new List<Frame>();
        Vector3 eye = new(0.31f, 0.07f, -0.19f);
        var props = new List<Prop>
        {
            new(Mesh: 0, Material: 0, Place: new(1.2f, -0.4f, -1.1f), Scale: 0.6f, Turn: 0.2f),
            new(Mesh: 1, Material: 1, Place: new(-1.6f, 0.3f, -2.4f), Scale: 0.8f, Turn: 1.1f),
            new(Mesh: 0, Material: 1, Place: new(0.4f, 0.9f, 1.7f), Scale: 0.5f, Turn: 2.3f),
            new(Mesh: 1, Material: 0, Place: new(2.6f, -0.9f, 0.8f), Scale: 0.4f, Turn: 0.7f),
        };
        for (int frame = 0; frame < 32; frame++)
        {
            if (frame > 1)
                props = Change(random, props);
            eye += Step(random) * 0.5f;
            frames.Add(new(Eye: eye, Scene: StillScene(frame) with { Props = [.. props] }));
        }

        List<string> differences = CompareWithFullCapture(frames);

        differences.Should().BeEmpty();
    }

    /// <summary>A camera that stands still over a still scene updates no slot of the cache after the first frame.</summary>
    [Fact]
    public void AStillCameraOverAStillSceneUpdatesNoSlot()
    {
        Vector3 eye = new(0.31f, 0.07f, -0.19f);

        int[] updated = UpdatedSlots(
            new Frame(Eye: eye, Scene: StillScene(0)),
            new Frame(Eye: eye, Scene: StillScene(1))
        );

        updated[0].Should().Be(CellCount, "the first frame fills every slot");
        updated[1].Should().Be(0);
    }

    /// <summary>
    /// The camera crosses a step of the finest grid alone, along x. The cache updates exactly the slots of the slab of
    /// cells that the finest grid enters, and none of the other levels.
    /// </summary>
    [Fact]
    public void AStepOfTheFinestGridUpdatesOnlyTheEnteredSlab()
    {
        // The finest grid steps where the camera crosses an odd multiple of 0.125 m, and the coarser grids at odd multiples
        // of 0.25 m and 0.5 m: 0.1 m to 0.15 m crosses 0.125 m alone.
        int[] updated = UpdatedSlots(
            new Frame(Eye: new(0.1f, 0.07f, -0.19f), Scene: StillScene(0)),
            new Frame(Eye: new(0.15f, 0.07f, -0.19f), Scene: StillScene(1))
        );

        updated[1].Should().Be(FineSlab);
    }

    /// <summary>
    /// An instance that moves in one frame and stands still from the next enters the cache once: the frame where it
    /// stops updates slots, and the frame after it updates none.
    /// </summary>
    [Fact]
    public void AnInstanceThatStopsMovingEntersTheCacheOnce()
    {
        Vector3 eye = new(0.31f, 0.07f, -0.19f);
        Scene moving = StillScene(0) with { MoverStep = new(0.02f, 0, 0) };
        Scene stopped = StillScene(1) with { MoverStep = Vector3.Zero };

        int[] updated = UpdatedSlots(
            new Frame(Eye: eye, Scene: moving),
            new Frame(Eye: eye, Scene: moving with { Tick = 1 }),
            new Frame(Eye: eye, Scene: stopped with { Tick = 2 }),
            new Frame(Eye: eye, Scene: stopped with { Tick = 3 })
        );

        updated[1].Should().Be(0, "a mover never enters the cache");
        updated[2].Should().BeGreaterThan(0, "the stopped instance enters the cache");
        updated[3].Should().Be(0, "it entered once");
    }

    /// <summary>The camera moves to another physics home: the cache empties, and the frame updates every slot.</summary>
    [Fact]
    public void ANewHomeEmptiesTheCache()
    {
        Vector3 eye = new(0.31f, 0.07f, -0.19f);

        int[] updated = UpdatedSlots(
            new Frame(Eye: eye, Scene: StillScene(0)),
            new Frame(Eye: eye, Scene: StillScene(1) with { Home = 2 })
        );

        updated[1].Should().Be(CellCount);
    }

    /// <summary>
    /// A sphere at rest ends half a millimeter under a plane of the finest grid's cells, with its pole on a column's
    /// center. The pole's sample lies 1 mm in front of the surface, past the bounding sphere, in the cell above. When the
    /// sphere's material changes, the cache takes that cell again too.
    /// </summary>
    [Fact]
    public void ASampleJustPastASurfacesBoundingSphereLeavesItsCellWhenTheSurfaceChanges()
    {
        // Column centers of the finest grid lie at odd multiples of 1/32 m from the anchor, and the anchor lies at the
        // scene's origin for this eye.
        var pole = new Prop(Mesh: 0, Material: 0, Place: new(2.03125f, -0.2505f, 0.03125f), Scale: 0.5f, Turn: 0);

        List<string> differences = ChangeOneProp(pole, pole with { Material = 1 }, eye: new(0.31f, 0.07f, -0.19f));

        differences.Should().BeEmpty();
    }

    /// <summary>
    /// A wall at rest lies just outside the finest grid, its face exactly on the grid's low x face, and changes its
    /// material. The capture with the cache equals a full capture.
    /// </summary>
    [Fact]
    public void AWallOnTheFinerGridsLowFaceTakesTheSameCaptureWithTheCache()
    {
        // For this eye the finest grid's low x cell is -6, so its low x face lies at -1.5 m from the anchor.
        var wall = new Prop(
            Mesh: 1,
            Material: 0,
            Place: new(-1.5625f, 0, 0),
            Scale: 1,
            Turn: 0,
            Stretch: new(0.125f, 1, 1)
        );

        List<string> differences = ChangeOneProp(wall, wall with { Material = 1 }, eye: new(0.56f, 0.07f, -0.19f));

        differences.Should().BeEmpty();
    }

    /// <summary>
    /// A sphere at rest inside the finest grid has a corner exactly on the grid's high x face. The bins' range of a
    /// slanted triangle at that corner ends exactly on the face, so one of its bin samples falls in the coarser cell
    /// beyond the face, and the coarser grid leaves that sample to the restriction. So the coarser cell that touches the
    /// finer grid only at its high face is not one that the cache gives, and the capture with the cache equals a full
    /// capture.
    /// </summary>
    [Fact]
    public void ACornerOnTheFinerGridsHighFaceLeavesItsBinToTheRestriction()
    {
        // For this eye the finest grid runs from -1.5 m to 2.5 m along x. The sphere's vertex at its equator's first
        // segment lies at (r, 0, 0) exactly, so a sphere of radius 0.25 m centered at x = 2.25 m puts it on 2.5 m.
        var sphere = new Prop(Mesh: 0, Material: 0, Place: new(2.25f, 0, 0), Scale: 0.5f, Turn: 0);

        List<string> differences = ChangeOneProp(sphere, sphere with { Material = 1 }, eye: new(0.56f, 0.07f, -0.19f));

        differences.Should().BeEmpty();
    }

    /// <summary>
    /// A wall at rest lies wholly in the coarser cells that touch the finest grid's low x face from outside, 1 cm from
    /// that face. Those cells take the frame's capture of the surfaces at rest, and the capture with the cache equals a
    /// full capture.
    /// </summary>
    [Fact]
    public void AWallInTheCoarseLayerAroundTheFinerGridTakesTheFramesCapture()
    {
        var wall = new Prop(
            Mesh: 1,
            Material: 0,
            Place: new(-1.5725f, 0, 0),
            Scale: 1,
            Turn: 0,
            Stretch: new(0.125f, 1, 1)
        );

        List<string> differences = ChangeOneProp(wall, wall with { Material = 1 }, eye: new(0.56f, 0.07f, -0.19f));

        differences.Should().BeEmpty();
    }

    /// <summary>
    /// A wall at rest lies in the finest grid's outermost layer of cells on the high x side, where the hand-over gives
    /// the coarser grid a part of its paint. The coarser grid's band holds it, and the capture with the cache equals a
    /// full capture.
    /// </summary>
    [Fact]
    public void AWallInTheFinerGridsOutermostLayerTakesItsBandPaint()
    {
        // For this eye the finest grid runs from -1.5 m to 2.5 m along x, so its outermost cells on the high side run
        // from 2.25 m to 2.5 m.
        var wall = new Prop(
            Mesh: 1,
            Material: 0,
            Place: new(2.375f, 0, 0),
            Scale: 1,
            Turn: 0,
            Stretch: new(0.0625f, 1, 1)
        );

        List<string> differences = ChangeOneProp(wall, wall with { Material = 1 }, eye: new(0.56f, 0.07f, -0.19f));

        differences.Should().BeEmpty();
    }

    /// <summary>
    /// The game sets a bounding radius smaller than the mesh's extent. The cache still takes again every cell that the
    /// changed mesh writes into, and the capture with the cache equals a full capture.
    /// </summary>
    [Fact]
    public void ABoundingRadiusSmallerThanTheMeshStillMarksEveryCellOfTheMesh()
    {
        var prop = new Prop(Mesh: 1, Material: 0, Place: new(1.2f, -0.4f, 0.6f), Scale: 0.8f, Turn: 0.3f, Bound: 0.01f);

        List<string> differences = ChangeOneProp(prop, prop with { Material = 1 }, eye: new(0.31f, 0.07f, -0.19f));

        differences.Should().BeEmpty();
    }

    /// <summary>
    /// The camera crosses the anchor's reach by millimeters, so the anchor steps by 16 m while the grids move by a cell
    /// at most. Every lattice cell has a new name, and the capture with the cache equals a full capture.
    /// </summary>
    [Fact]
    public void ACameraThatCrossesTheAnchorsReachByMillimetersRenamesTheCache()
    {
        Prop[] props =
        [
            new(Mesh: 1, Material: 0, Place: new(15.1f, 0.2f, 0.4f), Scale: 0.7f, Turn: 0.4f),
            new(Mesh: 0, Material: 1, Place: new(17.3f, -0.6f, -1.2f), Scale: 0.9f, Turn: 0),
            new(Mesh: 1, Material: 1, Place: new(22.6f, 1.1f, 2.4f), Scale: 0.5f, Turn: 1.3f),
            new(Mesh: 0, Material: 0, Place: new(9.4f, 0.3f, -3.1f), Scale: 0.6f, Turn: 0),
        ];
        Scene scene = StillScene(0) with { Props = props };

        List<string> differences = CompareWithFullCapture([
            new(Eye: new(15.98f, 0.07f, -0.19f), Scene: scene),
            new(Eye: new(16.004f, 0.07f, -0.19f), Scene: scene with { Tick = 1 }),
            new(Eye: new(16.012f, 0.07f, -0.19f), Scene: scene with { Tick = 2 }),
        ]);

        differences.Should().BeEmpty();
    }

    // Renders two frames, the first with `before` and the second with `after`, at `eye`, with the cache and without it.
    private static List<string> ChangeOneProp(Prop before, Prop after, Vector3 eye) =>
        CompareWithFullCapture([
            new(Eye: eye, Scene: StillScene(0) with { Props = [before] }),
            new(Eye: eye, Scene: StillScene(1) with { Props = [after] }),
        ]);

    /// <summary>
    /// Two equal surfaces at rest stand in one place, and one of them leaves. The ledger counts equal surfaces, so the
    /// cache takes the leaving one out, and the capture with the cache equals a full capture.
    /// </summary>
    [Fact]
    public void OneOfTwoEqualSurfacesAtRestInOnePlaceLeavesTheCache()
    {
        Vector3 eye = new(0.31f, 0.07f, -0.19f);
        var twin = new Prop(Mesh: 0, Material: 0, Place: new(1.2f, -0.4f, -1.1f), Scale: 0.6f, Turn: 0.2f);
        Scene both = StillScene(0) with { Props = [twin, twin] };
        Scene one = StillScene(1) with { Props = [twin, twin with { Material = 2 }] };

        List<string> differences = CompareWithFullCapture([new(Eye: eye, Scene: both), new(Eye: eye, Scene: one)]);

        differences.Should().BeEmpty();
    }

    /// <summary>
    /// With the rest cache, the frame's capture spreads each cluster's columns over workgroups (#162): a floor 40 m wide
    /// at rest crosses every grid, a slab's columns end on the high x face of the 0.5 m grid's band, and a small box lies
    /// in the band's hole, while the camera moves inside a placement and steps two grids. On every frame the words equal
    /// those of a capture that gives each cluster one workgroup.
    /// </summary>
    [Fact]
    public void SpreadingAClustersColumnsChangesNoWordOfTheCachedCapture()
    {
        List<string> differences = CompareWithOneWorkgroupPerCluster(SpreadFrames(), cached: true);

        differences.Should().BeEmpty();
    }

    /// <summary>The same scene and path without the rest cache: the full capture's words do not change with the spread either.</summary>
    [Fact]
    public void SpreadingAClustersColumnsChangesNoWordOfTheFullCapture()
    {
        List<string> differences = CompareWithOneWorkgroupPerCluster(SpreadFrames(), cached: false);

        differences.Should().BeEmpty();
    }

    /// <summary>
    /// The band jobs of the floor 40 m wide take more workgroups than its clusters: its columns spread over several
    /// workgroups.
    /// </summary>
    [Fact]
    public void AFloorAcrossTheBandSpreadsItsColumnsOverSeveralWorkgroups()
    {
        uint spread = 0,
            single = 0;
        RunSpreadPair(
            [SpreadFrames()[0]],
            cached: true,
            (_, spreading, one) =>
            {
                spread = spreading.FrameCaptureWorkgroups;
                single = one.FrameCaptureWorkgroups;
            }
        );

        spread.Should().BeGreaterThan(single);
    }

    // The scene and camera path of the spread tests. For the first eye, the 0.5 m grid's band of cells around the finest
    // grid runs from -2 m to 3 m along x, and its inner cells from -1 m to 2 m.
    private static List<Frame> SpreadFrames()
    {
        Prop[] props =
        [
            new(Mesh: 1, Material: 0, Place: new(0, -0.9f, 0), Scale: 1, Turn: 0, Stretch: new(40, 0.1f, 40)),
            new(Mesh: 1, Material: 1, Place: new(1.75f, -0.6f, 0), Scale: 1, Turn: 0, Stretch: new(2.5f, 0.05f, 3)),
            new(Mesh: 1, Material: 0, Place: new(0.5f, 0.1f, 0), Scale: 0.3f, Turn: 0.4f),
        ];
        Scene scene = StillScene(0) with { Props = props };
        Vector3 eye = new(0.56f, 0.07f, -0.19f);
        return
        [
            new(Eye: eye, Scene: scene),
            new(Eye: eye + new Vector3(0.003f, -0.002f, 0.001f), Scene: scene with { Tick = 1 }),
            new(Eye: eye + new Vector3(0.263f, 0, 0), Scene: scene with { Tick = 2 }),
            new(Eye: eye + new Vector3(0.263f, 0.51f, 0.13f), Scene: scene with { Tick = 3 }),
        ];
    }

    // Renders every frame with a renderer that spreads each cluster's columns and one that gives each cluster one
    // workgroup, both with or both without the rest cache, and lists the frames whose capture words differ.
    private static List<string> CompareWithOneWorkgroupPerCluster(List<Frame> frames, bool cached)
    {
        var differences = new List<string>();
        RunSpreadPair(
            frames,
            cached,
            (frame, spread, single) =>
            {
                (uint[] Faces, uint[] Places, uint[] Bins) a = spread.ReadVolumeCapture();
                (uint[] Faces, uint[] Places, uint[] Bins) b = single.ReadVolumeCapture();
                int faces = Differing(a.Faces, b.Faces);
                int places = Differing(a.Places, b.Places);
                int bins = Differing(a.Bins, b.Bins);
                int looks = Differing(spread.ReadVolumeLooks(), single.ReadVolumeLooks());
                if (faces + places + bins + looks > 0)
                    differences.Add(
                        $"frame {frame}: {faces} face words, {places} place words, {bins} bin words, {looks} look words"
                    );
            }
        );
        return differences;
    }

    // Renders each frame with a renderer that spreads each cluster's columns and one that does not, and hands each frame
    // to `check`.
    private static void RunSpreadPair(
        List<Frame> frames,
        bool cached,
        Action<int, VulkanRenderer, VulkanRenderer> check
    )
    {
        VulkanRenderer spread = Gpu.VolumeRenderer();
        VulkanRenderer single = Gpu.VolumeRenderer();
        try
        {
            spread.UseRestCache = cached;
            single.UseRestCache = cached;
            single.SpreadCaptureColumns = false;
            var spreadWorld = new World(spread);
            var singleWorld = new World(single);
            for (int index = 0; index < frames.Count; index++)
            {
                spreadWorld.Render(frames[index]);
                singleWorld.Render(frames[index]);
                check(index, spread, single);
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(single);
            Gpu.DisposeAndAssertClean(spread);
        }
    }

    /// <summary>
    /// The scene of one frame: its tick, the home's id, the still props, and the mover's step since the tick before,
    /// which is 0 for a mover at rest.
    /// </summary>
    private sealed record Scene(int Tick, long Home, Prop[] Props, Vector3 MoverStep);

    /// <summary>
    /// A still prop: its mesh (0 a sphere 1 m wide, 1 a box 1 m wide, 2 none: removed), its material (0 matte, 1 red, 2
    /// hidden), its place from the scene, its scale and its turn about y. A prop whose Moving is set moves by 3 cm along x
    /// in its frame. Stretch, when it is not 0, scales each axis instead of Scale, and Bound, when it is not 0, is the
    /// bounding radius that the game sets (RenderInstance.BoundingRadius).
    /// </summary>
    private sealed record Prop(
        int Mesh,
        int Material,
        Vector3 Place,
        float Scale,
        float Turn,
        bool Moving = false,
        Vector3 Stretch = default,
        float Bound = 0
    );

    /// <summary>One frame: the eye from the scene, the home's shifts so far with the last one's move and their sum, the scene.</summary>
    private sealed record Frame(
        Vector3 Eye,
        Scene Scene,
        long Shifts = 0,
        Double3 LastShift = default,
        Double3 Moved = default
    );

    // The still sphere and slab of the lattice tests, with a mover that steps 2 cm along x in each frame.
    private static Scene StillScene(int tick) => new(Tick: tick, Home: 1, Props: [], MoverStep: new(0.02f, 0, 0));

    // A seeded step of the camera: mostly millimeters, now and then a step of a grid or a diagonal step of several.
    private static Vector3 Step(Random random) =>
        random.Next(4) switch
        {
            0 => new Vector3(Signed(random) * 0.003f, Signed(random) * 0.002f, Signed(random) * 0.003f),
            1 => new Vector3(Signed(random) * 0.26f, 0, 0),
            2 => new Vector3(0, Signed(random) * 0.51f, Signed(random) * 0.13f),
            _ => new Vector3(Signed(random) * 0.6f, Signed(random) * 0.3f, Signed(random) * 1.1f),
        };

    private static float Signed(Random random) => (float)(random.NextDouble() * 2 - 1);

    // One seeded change of one prop at rest, or of none on some frames.
    private static List<Prop> Change(Random random, List<Prop> props)
    {
        var changed = new List<Prop>(props);
        int at = random.Next(changed.Count);
        Prop prop = changed[at];
        switch (random.Next(9))
        {
            case 0:
                changed.Add(
                    new(
                        Mesh: random.Next(2),
                        Material: random.Next(2),
                        Place: new(Signed(random) * 3, Signed(random), Signed(random) * 3),
                        Scale: 0.3f + (float)random.NextDouble() * 0.5f,
                        Turn: Signed(random) * 3
                    )
                );
                break;
            case 1:
                changed[at] = prop with { Mesh = 2 };
                break;
            case 2:
                changed[at] = prop with { Material = prop.Material == 2 ? 0 : 2 };
                break;
            case 3:
                changed[at] = prop with { Mesh = prop.Mesh is 0 or 1 ? 1 - prop.Mesh : prop.Mesh };
                break;
            case 4:
                changed[at] = prop with { Material = prop.Material == 0 ? 1 : 0 };
                break;
            case 5:
                changed[at] = prop with { Scale = prop.Scale * 1.25f };
                break;
            case 6:
                changed[at] = prop with { Place = prop.Place + new Vector3(0.37f, 0, -0.21f), Turn = prop.Turn + 0.3f };
                break;
            case 7:
                changed[at] = prop with { Moving = !prop.Moving };
                break;
            default:
                break;
        }
        return changed;
    }

    /// <summary>
    /// Renders every frame with a renderer that keeps the rest cache and one that captures in full, checks the cache's
    /// invariants after each frame, and lists the frames whose capture words differ, with the count of words that
    /// differ in each part.
    /// </summary>
    private static List<string> CompareWithFullCapture(List<Frame> frames)
    {
        var differences = new List<string>();
        RunPair(
            frames,
            (frame, cached, full) =>
            {
                try
                {
                    cached.AssertRestCacheInvariants();
                }
                catch (ContractException failure)
                {
                    differences.Add($"frame {frame}: {failure.Message}");
                }
                (uint[] Faces, uint[] Places, uint[] Bins) withCache = cached.ReadVolumeCapture();
                (uint[] Faces, uint[] Places, uint[] Bins) inFull = full.ReadVolumeCapture();
                int faces = Differing(withCache.Faces, inFull.Faces);
                int places = Differing(withCache.Places, inFull.Places);
                int bins = Differing(withCache.Bins, inFull.Bins);
                int looks = Differing(cached.ReadVolumeLooks(), full.ReadVolumeLooks());
                if (faces + places + bins + looks > 0)
                    differences.Add(
                        $"frame {frame}: {faces} face words, {places} place words, {bins} bin words, {looks} look words"
                    );
            }
        );
        return differences;
    }

    // The slots that the cache updated in each frame, rendered with the cache alone.
    private static int[] UpdatedSlots(params Frame[] frames)
    {
        var updated = new List<int>();
        RunPair([.. frames], (_, cached, _) => updated.Add(cached.RestCacheUpdatedSlots));
        return [.. updated];
    }

    private static int Differing(uint[] a, uint[] b) => a.Zip(b).Count(pair => pair.First != pair.Second);

    // Renders each frame with both renderers, one with the cache and one without it, and hands each frame to `check`.
    private static void RunPair(List<Frame> frames, Action<int, VulkanRenderer, VulkanRenderer> check)
    {
        VulkanRenderer cached = Gpu.VolumeRenderer();
        VulkanRenderer full = Gpu.VolumeRenderer();
        try
        {
            full.UseRestCache = false;
            cached.CheckRestCache = true;
            var cachedWorld = new World(cached);
            var fullWorld = new World(full);
            for (int index = 0; index < frames.Count; index++)
            {
                cachedWorld.Render(frames[index]);
                fullWorld.Render(frames[index]);
                check(index, cached, full);
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(full);
            Gpu.DisposeAndAssertClean(cached);
        }
    }

    /// <summary>One renderer's meshes, materials and snapshot, which renders a frame as the game's snapshot builder places it.</summary>
    private sealed class World
    {
        private readonly VulkanRenderer renderer;
        private readonly MeshId[] meshes;
        private readonly MaterialId[] materials;
        private readonly RenderSnapshot snapshot = Gpu.DarkSnapshot();

        public World(VulkanRenderer renderer)
        {
            this.renderer = renderer;
            renderer.KeepVolumeCapture = true;
            meshes =
            [
                renderer.CreateMesh(Primitives.Sphere(0.5f, segments: 48, rings: 24)),
                renderer.CreateMesh(Primitives.Box(new(0.5f))),
                renderer.CreateMesh(Primitives.Sphere(1f, segments: 192, rings: 96)),
            ];
            materials =
            [
                renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1)),
                renderer.CreateMaterial(
                    MaterialDesc.Color(new(x: 0.9f, y: 0.2f, z: 0.1f, w: 1), 1) with
                    {
                        Emissive = new(2, 0.5f, 0),
                    }
                ),
            ];
        }

        // Renders `frame`: the render origin at the eye, each place in the home less the origin rounded to floats, as the
        // game's snapshot builder gives them, and the home's shifts.
        public void Render(Frame frame)
        {
            Double3 sceneInHome = SceneInHome - frame.Moved;
            Double3 origin = sceneInHome + frame.Eye;
            snapshot.OriginInFrame = origin;
            snapshot.Home = new()
            {
                Id = frame.Scene.Home,
                Origin = origin,
                Shifts = frame.Shifts,
                LastShift = frame.LastShift,
            };
            snapshot.Time = frame.Scene.Tick / 60.0;
            snapshot.Instances.Clear();
            uint entity = 1;
            Add(
                mesh: meshes[2],
                material: materials[0],
                place: new(0.31f, -0.17f, -1.43f),
                rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.37f),
                scale: new(1.1f, 0.9f, 1)
            );
            Add(
                mesh: meshes[1],
                material: materials[0],
                place: new(0.41f, -1.33f, -2.07f),
                rotation: Quaternion.CreateFromYawPitchRoll(0.4f, 0.3f, 0.11f),
                scale: new(15, 0.12f, 13)
            );
            Vector3 mover = new Vector3(-2.2f, 0.4f, -0.6f) + frame.Scene.Tick * frame.Scene.MoverStep;
            Add(
                mesh: meshes[1],
                material: materials[1],
                place: mover,
                rotation: Quaternion.Identity,
                scale: new(0.7f),
                step: frame.Scene.MoverStep
            );
            foreach (Prop prop in frame.Scene.Props)
            {
                if (prop.Mesh == 2)
                {
                    entity++;
                    continue;
                }
                var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, prop.Turn);
                Vector3 step = prop.Moving ? new Vector3(0.03f, 0, 0) : Vector3.Zero;
                Add(
                    mesh: meshes[prop.Mesh],
                    material: materials[prop.Material == 2 ? 0 : prop.Material],
                    place: prop.Place + (prop.Moving ? frame.Scene.Tick * step : Vector3.Zero),
                    rotation: turn,
                    scale: prop.Stretch == Vector3.Zero ? new(prop.Scale) : prop.Stretch,
                    bound: prop.Bound,
                    step: step,
                    hidden: prop.Material == 2
                );
            }
            renderer.Render(snapshot, 1f);

            void Add(
                MeshId mesh,
                MaterialId material,
                Vector3 place,
                Quaternion rotation,
                Vector3 scale,
                Vector3 step = default,
                float bound = 0,
                bool hidden = false
            )
            {
                Double3 inHome = sceneInHome + place;
                var instance = RenderInstance.Create(
                    mesh: mesh,
                    material: material,
                    position: (inHome - origin).ToVector3(),
                    rotation: rotation,
                    scale: scale,
                    boundingRadius: bound,
                    hemisphere: HemisphereUp.Along(Vector3.UnitY),
                    chainDepth: TestChains.CamerasFrame,
                    entityIndex: entity++,
                    positionInHome: inHome
                );
                instance.PreviousPosition -= step;
                if (hidden)
                    instance.Flags &= ~RenderFlags.Visible;
                snapshot.Instances.Add(instance);
            }
        }
    }
}
