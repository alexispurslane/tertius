using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE LINES' OCCLUDERS (#158): a cell keeps at most 6 planes and drops the rest of its surface bins, so a coarse cell's
/// planes miss surfaces that the finer grids' planes hold. The lines that the volume's own passes draw once per frame, the
/// taps of the sweep and the planes' visibility, meet the finest planes that hold each of their points, so no coarse line
/// passes a wall that its cell dropped. The scene is a closed box with a red emitter inside on a white floor half a cell
/// under it, as in <see cref="LightVolumeWallSceneTests"/>: a coarse cell at the box's corner holds the floor's two faces
/// and two faces of each of three walls. Each test reads the volume's records of one frame and names every line that
/// joins the inside of the box to its outside.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeDroppedPlanesTests
{
    private const float Radiance = 8;
    private const int CellCount = 14024;
    private static readonly int[] Sides = [16, 16, 18];
    private static readonly int[] FirstCells = [0, 4096, 8192];

    /// <summary>What one frame of the box gives: the box's inside and outside, and the volume's records.</summary>
    private sealed record Frame(
        Vector3 InnerLo,
        Vector3 InnerHi,
        Vector3 OuterLo,
        Vector3 OuterHi,
        Vector4[] Grids,
        Vector3[] FieldPoints,
        uint[] Taps,
        Vector4[] AreaNormals,
        Vector3[] Places,
        uint[] VisMasks
    )
    {
        public bool Inside(Vector3 p) =>
            Vector3.Min(p - InnerLo, InnerHi - p) is var d && MathF.Min(d.X, MathF.Min(d.Y, d.Z)) > 0.01f;

        public bool Outside(Vector3 p) =>
            Vector3.Max(OuterLo - p, p - OuterHi) is var d && MathF.Max(d.X, MathF.Max(d.Y, d.Z)) > 0.01f;

        /// <summary>The cell of global index <paramref name="global"/>: its level and its coordinates.</summary>
        public static (int Level, Vector3 Cell) CellOf(int global)
        {
            int level = FirstCells.Count(first => global >= first) - 1;
            int local = global - FirstCells[level],
                side = Sides[level];
            return (level, new(local % side, local / side % side, local / (side * side)));
        }

        public static int GlobalOf(int level, Vector3 cell) =>
            FirstCells[level] + (int)cell.X + Sides[level] * ((int)cell.Y + Sides[level] * (int)cell.Z);

        public static bool WithinGrid(int level, Vector3 cell) =>
            cell.X >= 0
            && cell.Y >= 0
            && cell.Z >= 0
            && cell.X < Sides[level]
            && cell.Y < Sides[level]
            && cell.Z < Sides[level];

        /// <summary>A place in cells of <paramref name="level"/>, in m from the camera.</summary>
        public Vector3 World(int level, Vector3 cells) =>
            new Vector3(Grids[level].X, Grids[level].Y, Grids[level].Z) + cells * Grids[level].W;

        public Vector3 FieldPointOf(int level, Vector3 cell) =>
            World(level, cell + new Vector3(0.5f) + FieldPoints[GlobalOf(level, cell)]);
    }

    // The tap vector of a slot, each component -1, 0 or 1 (volume_layout.glsl, tapVector).
    private static Vector3 TapVector(int slot) => new(slot % 3 - 1, slot / 3 % 3 - 1, slot / 9 - 1);

    /// <summary>
    /// How a box stands in the lattice, in cells: how far it and its floor move, the eye, its walls' thickness, and the
    /// small boxes inside it, each one's size and its place in the room from 0 to 1 on each axis.
    /// </summary>
    private sealed record Setup(Vector3 Shift, Vector3 Eye, float Wall, (Vector3 Size, Vector3 Place)[] Clutter);

    private static readonly Setup Plain = new(Shift: default, Eye: new(4, 3, -1), Wall: 0.16f, Clutter: []);

    /// <summary>
    /// Renders the box of <see cref="AddClosedBoxOnAFloor"/> in cells of <paramref name="cell"/> m as
    /// <paramref name="setup"/> has it, and reads the volume's records.
    /// </summary>
    private static Frame ClosedBoxOnAFloor(float cell, Setup setup)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            RenderSnapshot scene = Gpu.DarkSnapshot();
            (Vector3 lo, Vector3 hi, Vector3 inner) = AddClosedBoxOnAFloor(
                renderer: renderer,
                scene: scene,
                cell: cell,
                setup: setup
            );
            Vector3 eye = setup.Eye * cell;
            scene.Camera.Position = scene.Camera.PreviousPosition = eye;
            renderer.Render(scene, 1f);
            (Vector4[] areaNormals, Vector3[] places, _, uint[] visMasks) = renderer.ReadVolumePlaneVisibility();
            return new(
                InnerLo: lo + inner - eye,
                InnerHi: hi - inner - eye,
                OuterLo: lo - eye,
                OuterHi: hi - eye,
                Grids: renderer.ReadVolumeGrids(),
                FieldPoints: renderer.ReadVolumeFieldPoints(),
                Taps: renderer.ReadVolumeTaps(),
                AreaNormals: areaNormals,
                Places: places,
                VisMasks: visMasks
            );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Adds the closed box of <see cref="LightVolumeWallSceneTests"/>, its red emitter, the clutter of
    /// <paramref name="setup"/> and a white floor half a cell under it, in cells of <paramref name="cell"/> m. Returns the
    /// box's corners and its walls' thickness on each axis (m).
    /// </summary>
    private static (Vector3 Lo, Vector3 Hi, Vector3 Inner) AddClosedBoxOnAFloor(
        VulkanRenderer renderer,
        RenderSnapshot scene,
        float cell,
        Setup setup
    )
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MeshId plane = renderer.CreateMesh(Primitives.Plane(0.5f));
        MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
        MaterialId glow = renderer.CreateMaterial(
            new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(Radiance, 0, 0))
        );
        void Slab(Vector3 min, Vector3 max) =>
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: (min + max) / 2,
                    scale: max - min,
                    chainDepth: TestChains.CamerasFrame,
                    entity: (uint)scene.Instances.Count + 1
                )
            );
        Vector3 lo = (new Vector3(-1.3f, -1.3f, -6.4f) + setup.Shift) * cell,
            hi = (new Vector3(1.86f, 1.86f, -4.14f) + setup.Shift) * cell,
            inner = new(setup.Wall * cell);
        Slab(lo, hi with { X = lo.X + inner.X });
        Slab(lo with { X = hi.X - inner.X }, hi);
        Slab(lo, hi with { Y = lo.Y + inner.Y });
        Slab(lo with { Y = hi.Y - inner.Y }, hi);
        Slab(lo, hi with { Z = lo.Z + inner.Z });
        Slab(lo with { Z = hi.Z - inner.Z }, hi);
        Slab(new(-40 * cell, lo.Y - 0.6f * cell, -40 * cell), new(40 * cell, lo.Y - 0.5f * cell, 40 * cell));
        scene.Instances.Add(
            Gpu.Instance(
                mesh: plane,
                material: glow,
                position: new((lo.X + hi.X) / 2, (lo.Y + hi.Y) / 2, lo.Z + inner.Z + 0.02f * cell),
                scale: new(2 * cell, 1, 2 * cell),
                chainDepth: TestChains.CamerasFrame,
                rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2),
                entity: (uint)scene.Instances.Count + 1
            )
        );
        foreach ((Vector3 size, Vector3 place) in setup.Clutter)
        {
            Vector3 low = lo + inner + (hi - lo - 2 * inner - size * cell) * place;
            Slab(low, low + size * cell);
        }
        return (lo, hi, inner);
    }

    // The taps that pass between a field point inside the box and one outside it.
    private static List<string> TapsThatJoin(Frame frame)
    {
        var joins = new List<string>();
        for (int global = 0; global < CellCount; global++)
        {
            (int level, Vector3 c) = Frame.CellOf(global);
            for (int slot = 0; slot < 27; slot++)
            {
                // The tap of the cell C at the slot of v takes the light of the cell C − v; its pass share is the low 16
                // bits of its first word (volume.glsl, packTap).
                Vector3 source = c - TapVector(slot);
                if (slot == 13 || !Frame.WithinGrid(level, source))
                    continue;
                float pass = (frame.Taps[2 * (slot * CellCount + global)] & 0xffff) / 65535f;
                Vector3 from = frame.FieldPointOf(level, source),
                    to = frame.FieldPointOf(level, c);
                if (
                    pass >= 0.5f
                    && (frame.Inside(from) && frame.Outside(to) || frame.Outside(from) && frame.Inside(to))
                )
                    joins.Add($"level {level}: {source} -> {c}");
            }
        }
        return joins;
    }

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void NoTapJoinsTheInsideOfAClosedBoxToItsOutside(float cell)
    {
        List<string> joins = TapsThatJoin(ClosedBoxOnAFloor(cell, Plain));

        VolumeTestReport.Write($"closed box, cell {cell}: {joins.Count} taps join its inside to its outside");
        joins.Should().BeEmpty("the box's walls close every line between its inside and its outside");
    }

    /// <summary>
    /// 250 boxes whose faces lie on and near the borders of the cells and of their masks' columns, with walls 0.04 to 0.16
    /// cells thick and up to 16 small boxes inside, so that finer cells drop walls too (#191, BOTH SIDES OF A BORDER in
    /// volume.glsl). Box 206 has an edge of the 0.25 m and the 0.5 m grid's cells where three of the four cells around a
    /// coarser line hold the wall across it and the fourth dropped it. The rule that let the fourth side open the line
    /// carried the box's light out there.
    /// </summary>
    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    public void NoTapJoinsTheInsideOfAClutteredClosedBoxToItsOutsideWhereverItStandsInTheLattice(float cell)
    {
        var random = new Random(158);
        var joins = new List<string>();
        for (int i = 0; i < 250; i++)
        {
            float wall = random.Next(1, 5) * 0.04f;
            int clutter = random.Next(0, 3) * 8;
            float NearAnEighth() => random.Next(-8, 9) / 8f;
            float Beside() => (float)(random.NextDouble() * 0.06 - 0.03);
            Vector3 shift = new(NearAnEighth() + Beside(), NearAnEighth() + Beside(), NearAnEighth() + Beside());
            Vector3 eye = 2 * new Vector3(NearAnEighth(), NearAnEighth(), NearAnEighth());
            eye += Plain.Eye + new Vector3(Beside(), Beside(), Beside());
            var boxes = new Random(i);
            Vector3 Next() => new(boxes.NextSingle(), boxes.NextSingle(), boxes.NextSingle());
            var setup = new Setup(
                Shift: shift,
                Eye: eye,
                Wall: wall,
                Clutter: [.. Enumerable.Range(0, clutter).Select(_ => (new Vector3(0.1f) + 0.4f * Next(), Next()))]
            );
            joins.AddRange(TapsThatJoin(ClosedBoxOnAFloor(cell, setup)).Select(join => $"box {i}, {join}"));
        }

        joins.Should().BeEmpty("the box's walls close every line between its inside and its outside");
    }

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void NoPlaneInsideAClosedBoxSeesAFieldPointOutsideIt(float cell)
    {
        Frame frame = ClosedBoxOnAFloor(cell, Plain);
        var sights = new List<string>();
        for (int k = 0; k < CellCount * 6; k++)
        {
            if (frame.AreaNormals[k].W <= 0)
                continue;
            (int level, Vector3 c) = Frame.CellOf(k / 6);
            // The plane's place, clamped to its cell (volume.glsl, planePlaceOf).
            Vector3 place = frame.World(level, c + Vector3.Clamp(frame.Places[k], Vector3.Zero, Vector3.One));
            if (!frame.Inside(place))
                continue;
            uint mask = frame.VisMasks[k % 6 * CellCount + k / 6];
            for (int slot = 0; slot < 27; slot++)
            {
                Vector3 target = c + TapVector(slot);
                if ((mask >> slot & 1) != 0 && frame.Outside(frame.FieldPointOf(level, target)))
                    sights.Add($"level {level}: plane slot {k % 6} of {c} sees {target}");
            }
        }

        VolumeTestReport.Write($"closed box, cell {cell}: {sights.Count} planes inside see a field point outside");
        sights.Should().BeEmpty("the box's walls close every line from its inside to its outside");
    }
}
