using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE LINES' OCCLUDERS (#158): a cell keeps at most 6 planes and drops the rest of its surface bins, so a coarse cell's
/// planes miss surfaces that the finer grids' planes hold. The trace's rays meet the finest planes that hold each of
/// their points (THE TRACE), so no ray of a coarse cell passes a wall that its cell dropped. The scene is a closed box with
/// a red emitter inside on a white floor half a cell under it, as in <see cref="LightVolumeWallSceneTests"/>: a coarse
/// cell at the box's corner holds the floor's two faces and two faces of each of three walls. The test reads the field of
/// one frame and names every field entry outside the box that takes the box's red.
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
        Vector4[] Field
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

    /// <summary>
    /// Renders the box of <see cref="AddClosedBoxOnAFloor"/> in cells of <paramref name="cell"/> m with the camera at (4,
    /// 3, −1) cells, and reads the volume's records.
    /// </summary>
    private static Frame ClosedBoxOnAFloor(float cell)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            RenderSnapshot scene = Gpu.DarkSnapshot();
            (Vector3 lo, Vector3 hi, Vector3 inner) = AddClosedBoxOnAFloor(
                renderer: renderer,
                scene: scene,
                cell: cell
            );
            Vector3 eye = new Vector3(4, 3, -1) * cell;
            scene.Camera.Position = scene.Camera.PreviousPosition = eye;
            renderer.Render(scene, 1f);
            return new(
                InnerLo: lo + inner - eye,
                InnerHi: hi - inner - eye,
                OuterLo: lo - eye,
                OuterHi: hi - eye,
                Grids: renderer.ReadVolumeGrids(),
                FieldPoints: renderer.ReadVolumeFieldPoints(),
                Field: renderer.ReadVolumeField()
            );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Adds the closed box of <see cref="LightVolumeWallSceneTests"/> with its walls inside cells, 0.16 cells thick, its
    /// red emitter and a white floor half a cell under it, in cells of <paramref name="cell"/> m. Returns the box's corners
    /// and its walls' thickness on each axis (m).
    /// </summary>
    private static (Vector3 Lo, Vector3 Hi, Vector3 Inner) AddClosedBoxOnAFloor(
        VulkanRenderer renderer,
        RenderSnapshot scene,
        float cell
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
        Vector3 lo = new Vector3(-1.3f, -1.3f, -6.4f) * cell,
            hi = new Vector3(1.86f, 1.86f, -4.14f) * cell,
            inner = new(0.16f * cell);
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
        return (lo, hi, inner);
    }

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void NoRayFromOutsideAClosedBoxTakesTheRedOfItsInside(float cell)
    {
        Frame frame = ClosedBoxOnAFloor(cell);
        float inside = 0;
        var leaks = new List<string>();
        for (int global = 0; global < CellCount; global++)
        {
            (int level, Vector3 c) = Frame.CellOf(global);
            Vector3 point = frame.FieldPointOf(level, c);
            bool isInside = frame.Inside(point);
            if (!isInside && !frame.Outside(point))
                continue;
            int side = Sides[level];
            int local = global - FirstCells[level];
            for (int d = 0; d < 32; d++)
            {
                float red = frame.Field[32 * FirstCells[level] + d * side * side * side + local].X;
                if (isInside)
                    inside = MathF.Max(inside, red);
                else if (red > 1e-3f * Radiance)
                    leaks.Add($"level {level}: {c} direction {d} takes {red:G3}");
            }
        }

        VolumeTestReport.Write(
            $"closed box, cell {cell}: red inside up to {inside:G4}, {leaks.Count} rays outside take red"
        );
        inside.Should().BeGreaterThan(0.01f * Radiance, "the rays inside the box take the emitter's red");
        leaks.Should().BeEmpty("the box's walls close every ray between its inside and its outside");
    }
}
