using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The lattice-exact capture (#151, step 1; wiki light-volume-walls, "Rest cache of the capture", decision 1). The render
/// origin is the eye at each tick, so an eye-relative place of a still surface rounds differently at each eye place. The
/// capture of a still surface must depend on the surface and the lattice alone: it computes every coordinate from a
/// point of the lattice that the light volume holds (the anchor), from each instance's place in the camera's frame in
/// doubles. These tests walk the camera as the game does, with the render origin at the eye, and read the capture's own
/// words, before the restriction (<see cref="VulkanRenderer.KeepVolumeCapture"/>).
/// </summary>
/// <remarks>
/// A coarser level's cell is of one of three kinds, by the next finer grid. An owned cell holds no part of the finer grid.
/// An inner cell lies wholly inside the finer grid's inner cells, which every cell of the finer grid but its outermost
/// layer is. A band cell is every other cell that overlaps the finer grid. A band cell's paint is weighed by the finer
/// grid's share, which follows the camera's place continuously, so its weighed words change with every camera move.
/// </remarks>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeLatticeCaptureTests
{
    // Where the scene stands in the camera's physics home: far from the home's origin, as a station's deck does, on
    // whole meters, so that every grid's lattice passes the scene as it passes the origin.
    private static readonly Double3 SceneInHome = new(1234, 6, -2000);

    // A move of the home's origin, as a recenter makes it: not on any grid's lattice, so that a lattice that the move
    // carried and a lattice through the moved home's origin differ. Its parts are short binary fractions, so the moved
    // places are exact.
    private static readonly Double3 Recenter = new(1024.375, -3.625, 640.125);

    // The camera's places from SceneInHome. A lies in one placement of every grid, and B and D lie 1 to 3 mm from it
    // in the same placement: a grid steps when the camera crosses an odd multiple of 0.125 m, 0.25 m and 0.5 m on the
    // three grids. C lies past a step of every grid along x.
    private static readonly Vector3 A = new(0.31f, 0.07f, -0.19f);
    private static readonly Vector3 B = A + new Vector3(0.0013f, 0.0021f, 0.0029f);
    private static readonly Vector3 C = new(0.9f, 0.07f, -0.19f);
    private static readonly Vector3 D = A + new Vector3(-0.0021f, 0.0012f, 0.0017f);

    private const int Levels = 3;
    private const int FaceWords = 12;
    private const int PlaceWords = 24;
    private const int BinsPerCell = 18;
    private const int BinWords = 8;

    // The words of a face's place sums that weigh no sample by the share: the plain sums of the lasting surface and their
    // normal (volume.glsl, SurfacePlaces.plain and plainNormal).
    private const int FirstPlainWord = 4;
    private const int EndPlainWord = 12;

    /// <summary>
    /// A still sphere of small triangles and a still slab of large ones, which together reach every level, stand still
    /// while the camera moves 1 to 3 mm in one placement of the grids. Every bin, every word of every owned and inner
    /// cell, and the plain sums of every band cell stay the same, on every level.
    /// </summary>
    [Fact]
    public void AStillSurfaceGivesTheSameCaptureWordsWhereverTheCameraStandsInOneGridPlacement()
    {
        Capture[] walk = Walk(A, B);

        PlacementOf(walk[1]).Should().Equal(PlacementOf(walk[0]), "the move stays in one placement of every grid");
        List<string> changed = ChangedWords(walk[0], walk[1]);
        changed.Should().BeEmpty("the words depend on the surface and the lattice alone: {0}", Summary(changed));
    }

    /// <summary>
    /// The camera steps every grid away and comes back into the first placement at another place. Every bin, every word
    /// of every owned and inner cell, and the plain sums of every band cell are the same as before the step.
    /// </summary>
    [Fact]
    public void AStillSurfaceGivesTheSameWordsInALatticeCellAfterTheGridStepsAwayAndBack()
    {
        Capture[] walk = Walk(A, C, D);

        PlacementOf(walk[1]).Should().NotIntersectWith(PlacementOf(walk[0]), "every grid steps at C");
        PlacementOf(walk[2]).Should().Equal(PlacementOf(walk[0]), "the camera at D stands in the placement of A");
        List<string> changed = ChangedWords(walk[0], walk[2]);
        changed.Should().BeEmpty("the words depend on the surface and the lattice alone: {0}", Summary(changed));
    }

    /// <summary>
    /// A coarser level's cell inside the finer grid's inner cells takes all of its light from the finer grid through the
    /// restriction. The capture writes no word there, neither paint, nor the plain sums of the lasting surface, nor a bin,
    /// though the still sphere crosses such cells.
    /// </summary>
    [Fact]
    public void ACoarserLevelWritesNothingIntoACellInsideTheFinerGridsInnerCells()
    {
        Capture capture = Walk(A)[0];

        var written = new List<string>();
        int innerCellsWithFinerSurface = 0;
        for (int level = 1; level < Levels; level++)
            foreach (int cell in CellsOf(level))
            {
                if (KindOf(capture.Grids, level, cell) != CellKind.Inner)
                    continue;
                if (FinerChildrenHoldSurface(capture, level, cell))
                    innerCellsWithFinerSurface++;
                int global = FirstCellOf(level) + cell;
                for (int side = 0; side < 6; side++)
                {
                    int face = global * 6 + side;
                    if (Words(capture.Faces, face, FaceWords).Any(word => word != 0))
                        written.Add($"level {level} cell {cell} side {side}: face record");
                    if (Words(capture.Places, face, PlaceWords).Any(word => word != 0))
                        written.Add($"level {level} cell {cell} side {side}: place words");
                }
                if (Words(capture.Bins, global, BinsPerCell * BinWords).Any(word => word != 0))
                    written.Add($"level {level} cell {cell}: bins");
            }

        innerCellsWithFinerSurface.Should().BeGreaterThan(0, "the sphere crosses the coarser levels' inner cells");
        written.Should().BeEmpty();
    }

    /// <summary>
    /// The camera's physics home recenters: its origin moves, and the still surfaces' places and the eye's place in it
    /// lose the move. The light volume carries its lattice along, so every word of the capture stays the same.
    /// </summary>
    [Fact]
    public void AStillSurfaceGivesTheSameCaptureWordsAfterTheHomeRecenters()
    {
        Capture[] walk = Walk(new Stop(Eye: A), new Stop(Eye: A, Shifts: 1, LastShift: Recenter, Moved: Recenter));

        List<string> changed = ChangedWords(walk[0], walk[1]);
        changed.Should().BeEmpty("the lattice follows the home's contents across the shift: {0}", Summary(changed));
    }

    /// <summary>
    /// The home's origin moves twice between two frames, so the last move alone does not say where the lattice went. The
    /// light volume starts over from the moved home's origin, and its capture equals the capture of a renderer that
    /// starts there.
    /// </summary>
    [Fact]
    public void TwoHomeShiftsBetweenFramesStartTheLatticeOverFromTheMovedHome()
    {
        var twice = new Stop(Eye: A, Shifts: 2, LastShift: Recenter, Moved: 2 * Recenter);
        Capture[] walk = Walk(new Stop(Eye: A), twice);
        Capture fresh = Walk(twice)[0];

        List<string> changed = ChangedWords(fresh, walk[1]);
        changed.Should().BeEmpty("both lattices run through the moved home's lattice: {0}", Summary(changed));
        ChangedWords(walk[0], walk[1]).Should().NotBeEmpty("the moved home's lattice differs from the first");
    }

    /// <summary>
    /// One frame of a walk: the eye's place from the scene, and the home's origin shifts so far, with the last one's move
    /// and the sum of their moves.
    /// </summary>
    private sealed record Stop(Vector3 Eye, long Shifts = 0, Double3 LastShift = default, Double3 Moved = default);

    /// <summary>The capture's words of one frame and the grids that the frame placed.</summary>
    private sealed record Capture(uint[] Faces, uint[] Places, uint[] Bins, Vector4[] Grids, Vector3 Eye);

    private enum CellKind
    {
        Owned,
        Band,
        Inner,
    }

    /// <summary>
    /// Renders the still sphere and slab with the eye at each of <paramref name="eyes"/> from SceneInHome in turn, with
    /// one renderer and a home that never shifts, and gives the capture of each frame.
    /// </summary>
    private static Capture[] Walk(params Vector3[] eyes) => Walk([.. eyes.Select(eye => new Stop(Eye: eye))]);

    /// <summary>
    /// Renders the still sphere and slab at each of <paramref name="stops"/> in turn, with one renderer, and gives the
    /// capture of each frame. The render origin is the eye, as the game's snapshot builder puts it: each instance's place
    /// relative to it is its place in the home less the origin, rounded to floats. A shift of the home takes its move from
    /// every place in the home.
    /// </summary>
    private static Capture[] Walk(params Stop[] stops)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MaterialId matte = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            MeshId sphere = renderer.CreateMesh(Primitives.Sphere(1f, segments: 192, rings: 96));
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            (MeshId Mesh, Vector3 Place, Quaternion Rotation, Vector3 Scale)[] still =
            [
                (
                    sphere,
                    new(0.31f, -0.17f, -1.43f),
                    Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.37f),
                    new(1.1f, 0.9f, 1)
                ),
                (
                    box,
                    new(0.41f, -1.33f, -2.07f),
                    Quaternion.CreateFromYawPitchRoll(0.4f, 0.3f, 0.11f),
                    new(15, 0.12f, 13)
                ),
            ];
            RenderSnapshot scene = Gpu.DarkSnapshot();
            renderer.KeepVolumeCapture = true;
            var captures = new List<Capture>();
            foreach (Stop stop in stops)
            {
                Double3 sceneInHome = SceneInHome - stop.Moved;
                Double3 origin = sceneInHome + stop.Eye;
                scene.OriginInFrame = origin;
                scene.Home = new()
                {
                    Id = 1,
                    Origin = origin,
                    Shifts = stop.Shifts,
                    LastShift = stop.LastShift,
                };
                scene.Time += 1.0 / 60;
                scene.Instances.Clear();
                uint entity = 1;
                foreach ((MeshId mesh, Vector3 place, Quaternion rotation, Vector3 scale) in still)
                {
                    Double3 inHome = sceneInHome + place;
                    scene.Instances.Add(
                        RenderInstance.Create(
                            mesh: mesh,
                            material: matte,
                            position: (inHome - origin).ToVector3(),
                            rotation: rotation,
                            scale: scale,
                            boundingRadius: 0,
                            hemisphere: HemisphereUp.Along(Vector3.UnitY),
                            chainDepth: TestChains.CamerasFrame,
                            entityIndex: entity++,
                            positionInHome: inHome
                        )
                    );
                }
                renderer.Render(scene, 1f);
                (uint[] faces, uint[] places, uint[] bins) = renderer.ReadVolumeCapture();
                captures.Add(
                    new(Faces: faces, Places: places, Bins: bins, Grids: renderer.ReadVolumeGrids(), Eye: stop.Eye)
                );
            }
            return [.. captures];
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The words that differ between two captures in one placement of the grids, but for the weighed words of the band
    /// cells: every bin, every face record and place word of an owned or inner cell, and the plain sums of a band cell.
    /// The list ends with the share of the used bins that changed on each level, as the issue measured it.
    /// </summary>
    private static List<string> ChangedWords(Capture before, Capture after)
    {
        var changed = new List<string>();
        for (int level = 0; level < Levels; level++)
        {
            int usedBins = 0,
                changedBins = 0;
            foreach (int cell in CellsOf(level))
            {
                int global = FirstCellOf(level) + cell;
                CellKind kind = KindOf(before.Grids, level, cell);
                for (int side = 0; side < 6; side++)
                {
                    int face = global * 6 + side;
                    if (
                        kind != CellKind.Band
                        && !Words(before.Faces, face, FaceWords).SequenceEqual(Words(after.Faces, face, FaceWords))
                    )
                        changed.Add($"level {level} cell {cell} ({kind}) side {side}: face record");
                    uint[] placesBefore = Words(before.Places, face, PlaceWords);
                    uint[] placesAfter = Words(after.Places, face, PlaceWords);
                    bool placesKept =
                        kind == CellKind.Band
                            ? placesBefore
                                .AsSpan(FirstPlainWord..EndPlainWord)
                                .SequenceEqual(placesAfter.AsSpan(FirstPlainWord..EndPlainWord))
                            : placesBefore.SequenceEqual(placesAfter);
                    if (!placesKept)
                        changed.Add($"level {level} cell {cell} ({kind}) side {side}: place words");
                }
                for (int bin = 0; bin < BinsPerCell; bin++)
                {
                    uint[] binBefore = Words(before.Bins, global * BinsPerCell + bin, BinWords);
                    uint[] binAfter = Words(after.Bins, global * BinsPerCell + bin, BinWords);
                    if (binBefore.All(word => word == 0) && binAfter.All(word => word == 0))
                        continue;
                    usedBins++;
                    if (!binBefore.SequenceEqual(binAfter))
                        changedBins++;
                }
            }
            if (changedBins > 0)
                changed.Add($"level {level}: {changedBins} of {usedBins} used bins changed");
        }
        return changed;
    }

    // The changed bins of each level and the number of the other changed words.
    private static string Summary(List<string> changed) =>
        string.Join("; ", changed.Where(line => line.Contains("used bins", StringComparison.Ordinal)))
        + $"; {changed.Count(line => !line.Contains("used bins", StringComparison.Ordinal))} face records and place words changed";

    /// <summary>
    /// The kind of <paramref name="cell"/> of <paramref name="level"/> by the next finer grid: the finer grid lies a whole
    /// or a half coarser cell off the coarser grid's lattice, and its inner cells, all but its outermost layer, lie half a
    /// coarser cell inside its faces.
    /// </summary>
    private static CellKind KindOf(Vector4[] grids, int level, int cell)
    {
        if (level == 0)
            return CellKind.Owned;
        Vector4 grid = grids[level],
            finer = grids[level - 1];
        int side = SideOf(level);
        float finerSpan = SideOf(level - 1) * 0.5f;
        int[] at = [cell % side, cell / side % side, cell / (side * side)];
        float[] low = [finer.X - grid.X, finer.Y - grid.Y, finer.Z - grid.Z];
        bool overlaps = true,
            inner = true;
        for (int axis = 0; axis < 3; axis++)
        {
            float offset = MathF.Round(low[axis] / grid.W * 2) / 2;
            overlaps &= at[axis] + 1 > offset && at[axis] < offset + finerSpan;
            inner &= at[axis] >= offset + 0.5f && at[axis] + 1 <= offset + finerSpan - 0.5f;
        }
        if (!overlaps)
            return CellKind.Owned;
        return inner ? CellKind.Inner : CellKind.Band;
    }

    // Whether a finer cell inside the coarser cell holds captured area on a face.
    private static bool FinerChildrenHoldSurface(Capture capture, int level, int cell)
    {
        Vector4 grid = capture.Grids[level],
            finer = capture.Grids[level - 1];
        int side = SideOf(level),
            finerSide = SideOf(level - 1);
        int[] at = [cell % side, cell / side % side, cell / (side * side)];
        int[] first = new int[3];
        float[] low = [finer.X - grid.X, finer.Y - grid.Y, finer.Z - grid.Z];
        for (int axis = 0; axis < 3; axis++)
            first[axis] = 2 * at[axis] - (int)MathF.Round(low[axis] / grid.W * 2);
        for (int child = 0; child < 8; child++)
        {
            int x = first[0] + (child & 1),
                y = first[1] + (child >> 1 & 1),
                z = first[2] + (child >> 2);
            int global = FirstCellOf(level - 1) + x + finerSide * (y + finerSide * z);
            for (int side6 = 0; side6 < 6; side6++)
                if (capture.Faces[(global * 6 + side6) * FaceWords + 3] != 0)
                    return true;
        }
        return false;
    }

    /// <summary>
    /// Each grid's low corner in whole cells of its lattice, from the scene's place in the frame, finest first: the grid's
    /// eye-relative corner plus the eye.
    /// </summary>
    private static (int X, int Y, int Z)[] PlacementOf(Capture capture) =>
        [
            .. capture.Grids.Select(grid =>
                (
                    X: (int)MathF.Round((grid.X + capture.Eye.X) / grid.W),
                    Y: (int)MathF.Round((grid.Y + capture.Eye.Y) / grid.W),
                    Z: (int)MathF.Round((grid.Z + capture.Eye.Z) / grid.W)
                )
            ),
        ];

    private static uint[] Words(uint[] words, int index, int count) => words[(index * count)..((index + 1) * count)];

    private static int SideOf(int level) => level == Levels - 1 ? 18 : 16;

    private static IEnumerable<int> CellsOf(int level) =>
        Enumerable.Range(0, SideOf(level) * SideOf(level) * SideOf(level));

    private static int FirstCellOf(int level) =>
        Enumerable.Range(0, level).Sum(finer => SideOf(finer) * SideOf(finer) * SideOf(finer));
}
