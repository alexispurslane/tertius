using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The light volume's two sets of marks (volume_capture.comp, THE MARKS, PR #129 package P): a surface marks the
/// sub-voxels that it overlaps after it moves half the set's mark width behind itself. So the marks lie behind the
/// surface, and the sub-voxels in front of a floor stay free for the sweep's taps and the reader. The sweep's marks are
/// 26-separating: no step from a free sub-voxel to any of its 26 neighbors crosses a wall, even a wall thinner than a
/// sub-voxel. The reader's marks are 6-separating and one sub-voxel deep along a floor's axis.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeMarksTests
{
    private static RenderInstance Slab(
        MeshId box,
        MaterialId material,
        Vector3 position,
        Vector3 scale,
        Quaternion turn
    ) =>
        Gpu.Instance(
            mesh: box,
            material: material,
            position: position,
            scale: scale,
            chainDepth: TestChains.CamerasFrame,
            rotation: turn,
            entity: 1
        );

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(5, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(5, true)]
    public void AFloorLeavesEverySubVoxelInFrontOfItsSurfaceUnmarked(int seed, bool reader)
    {
        var random = new Random(seed);
        var turn = Quaternion.CreateFromYawPitchRoll(
            yaw: random.NextSingle() * MathF.Tau,
            pitch: (random.NextSingle() - 0.5f) * 0.8f,
            roll: (random.NextSingle() - 0.5f) * 0.8f
        );
        const float halfThickness = 0.15f;
        Vector3 center = new(random.NextSingle() * 0.2f - 0.1f, -0.6f + random.NextSingle() * 0.1f, -0.3f);
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId matte = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                Slab(box: box, material: matte, position: center, scale: new(2.4f, 2 * halfThickness, 2.4f), turn: turn)
            );
            renderer.Render(scene, 1f);
            Vector4 grid = renderer.ReadVolumeGrids()[0];
            uint[] occupancy = reader ? renderer.ReadVolumeReaderOccupancy() : renderer.ReadVolumeOccupancy();

            // The slab's top surface in sub-voxels of the finest grid: its unit normal and a point on it.
            float h = 0.25f * grid.W;
            var normal = Vector3.Transform(Vector3.UnitY, turn);
            Vector3 top = (center + halfThickness * normal - new Vector3(grid.X, grid.Y, grid.Z)) / h;
            var inPlaneU = Vector3.Transform(Vector3.UnitX, turn);
            var inPlaneV = Vector3.Transform(Vector3.UnitZ, turn);

            int columns = 0;
            int marksInFront = 0;
            int unmarkedColumns = 0;
            int columnsWithoutOneMark = 0;
            for (int vx = 0; vx < 64; vx++)
            for (int vz = 0; vz < 64; vz++)
            {
                int columnMarksInFront = 0;
                int marksBehind = 0;
                bool inside = false;
                for (int vy = 0; vy < 64; vy++)
                {
                    Vector3 c = new(vx + 0.5f, vy + 0.5f, vz + 0.5f);
                    float inFront = Vector3.Dot(c - top, normal);
                    // The column is inside the top face, 3 sub-voxels clear of its edges (1.2 m from its middle).
                    Vector3 lateral = (c - top) * h;
                    inside =
                        inside
                        || MathF.Abs(inFront) < 1
                            && MathF.Abs(Vector3.Dot(lateral, inPlaneU)) < 1.2f - 3 * h
                            && MathF.Abs(Vector3.Dot(lateral, inPlaneV)) < 1.2f - 3 * h;
                    if (!VolumeSweepLayout.Marked(occupancy, level: 0, (vx, vy, vz)))
                        continue;
                    if (inFront > 1e-3f)
                        columnMarksInFront++;
                    else if (inFront > -2)
                        marksBehind++;
                }
                if (!inside)
                    continue;
                columns++;
                marksInFront += columnMarksInFront;
                if (marksBehind == 0)
                    unmarkedColumns++;
                if (marksBehind != 1)
                    columnsWithoutOneMark++;
            }

            string marks = reader ? "reader's" : "sweep's";
            VolumeTestReport.Write(
                $"Marks, floor seed {seed}, {marks}: columns={columns}, marks in front={marksInFront}, "
                    + $"columns with no mark just behind={unmarkedColumns}, without exactly one={columnsWithoutOneMark}"
            );
            columns.Should().BeGreaterThan(500, $"the floor crosses many columns of the finest grid (seed {seed})");
            unmarkedColumns.Should().Be(0, $"the floor marks the sub-voxels just behind its surface (seed {seed})");
            marksInFront.Should().Be(0, $"every mark's center lies behind the floor's surface (seed {seed}, {marks})");
            if (reader)
                columnsWithoutOneMark
                    .Should()
                    .Be(0, $"the reader's thin marks are one sub-voxel deep along the floor's axis (seed {seed})");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A wall 0.3 sub-voxels thick on <paramref name="level"/>, turned at random by <paramref name="random"/>, and its
    /// marks, the sweep's and the reader's: the level's grid corner, its sub-voxel size h in meters, the wall's middle, half its span, its unit normal
    /// and two unit directions in its plane.
    /// </summary>
    private static (
        uint[] Occupancy,
        uint[] ReaderOccupancy,
        Vector3 Corner,
        float H,
        Vector3 Center,
        float HalfSpan,
        Vector3 Normal,
        Vector3 U,
        Vector3 V
    ) ThinWall(int level, Random random)
    {
        var turn = Quaternion.CreateFromYawPitchRoll(
            yaw: random.NextSingle() * MathF.Tau,
            pitch: random.NextSingle() * MathF.Tau,
            roll: random.NextSingle() * MathF.Tau
        );
        float scale = 1 << level;
        float halfSpan = 0.5f * scale;
        Vector3 center =
            new Vector3(
                0.6f * random.NextSingle() - 0.3f,
                0.6f * random.NextSingle() - 0.3f,
                -0.9f - 0.1f * random.NextSingle()
            ) * scale;
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId matte = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            // A sub-voxel of the level is a quarter of its cell, 0.25 m times 2 to the level.
            float thickness = 0.3f * 0.0625f * scale;
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: matte,
                    position: center,
                    scale: new(2 * halfSpan, thickness, 2 * halfSpan),
                    turn: turn
                )
            );
            renderer.Render(scene, 1f);
            Vector4 grid = renderer.ReadVolumeGrids()[level];
            return (
                renderer.ReadVolumeOccupancy(),
                renderer.ReadVolumeReaderOccupancy(),
                new(grid.X, grid.Y, grid.Z),
                0.25f * grid.W,
                center,
                halfSpan,
                Vector3.Transform(Vector3.UnitY, turn),
                Vector3.Transform(Vector3.UnitX, turn),
                Vector3.Transform(Vector3.UnitZ, turn)
            );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [InlineData(0, 11)]
    [InlineData(0, 12)]
    [InlineData(0, 13)]
    [InlineData(1, 21)]
    [InlineData(1, 22)]
    [InlineData(2, 31)]
    [InlineData(2, 32)]
    public void AWallThinnerThanASubVoxelStopsEveryStraightPathThroughIt(int level, int seed)
    {
        var random = new Random(seed);
        (
            uint[] occupancy,
            uint[] readerOccupancy,
            Vector3 corner,
            float h,
            Vector3 center,
            float halfSpan,
            Vector3 normal,
            Vector3 u,
            Vector3 v
        ) = ThinWall(level, random);
        int leaks = 0;
        int tested = 0;
        string firstLeak = "";
        const int Paths = 4000;
        int maxVox = VolumeSweepLayout.SideOf(level) * 4;
        for (int i = 0; i < Paths; i++)
        {
            // A point on the wall at least 3 sub-voxels inside its edges, and a path through it from 2 sub-voxels in
            // front to 2 sub-voxels behind, tilted up to 60 degrees from the normal.
            float reach = halfSpan - 3 * h;
            Vector3 through =
                center + (2 * random.NextSingle() - 1) * reach * u + (2 * random.NextSingle() - 1) * reach * v;
            Vector3 tilt = (2 * random.NextSingle() - 1) * u + (2 * random.NextSingle() - 1) * v;
            var direction = Vector3.Normalize(normal + 1.7f * tilt * MathF.Min(1, 1 / tilt.Length()));
            float along = 2 * h / MathF.Abs(Vector3.Dot(direction, normal));
            Vector3 a = (through - along * direction - corner) / h;
            Vector3 b = (through + along * direction - corner) / h;
            if (
                MathF.Min(Vector3.Min(a, b).X, MathF.Min(Vector3.Min(a, b).Y, Vector3.Min(a, b).Z)) < 1
                || MathF.Max(Vector3.Max(a, b).X, MathF.Max(Vector3.Max(a, b).Y, Vector3.Max(a, b).Z)) > maxVox - 1
            )
                continue;
            tested++;
            foreach ((uint[] marks, string set) in new[] { (occupancy, "sweep's"), (readerOccupancy, "reader's") })
                if (VolumeSweepLayout.SegmentClear(marks, level, (a, b)))
                {
                    if (leaks == 0)
                        firstLeak = $"{a} to {b} past the {set} marks";
                    leaks++;
                }
        }

        VolumeTestReport.Write($"Marks, wall L{level} seed {seed}: leaks={leaks} of {tested} {firstLeak}");
        tested.Should().BeGreaterThan(Paths / 2, "most paths stay inside the grid");
        leaks
            .Should()
            .Be(
                0,
                $"no straight path crosses either set of a thin wall's marks (level {level}, seed {seed}, first leak {firstLeak})"
            );
    }

    /// <summary>
    /// The sweep's taps meet at the cell centers, which are corners of sub-voxels, so two taps in a row can step from a
    /// sub-voxel to a neighbor that shares only a corner with it. Marks that are only 6-separating let such a step cross
    /// a wall between two free sub-voxels.
    /// </summary>
    [Theory]
    [InlineData(0, 11)]
    [InlineData(0, 12)]
    [InlineData(0, 13)]
    [InlineData(0, 14)]
    [InlineData(1, 21)]
    [InlineData(1, 22)]
    [InlineData(2, 31)]
    [InlineData(2, 32)]
    public void NoStepToAnyOfTheTwentySixNeighborsCrossesAThinWallBetweenTwoFreeSubVoxels(int level, int seed)
    {
        var random = new Random(seed);
        (
            uint[] occupancy,
            _,
            Vector3 corner,
            float h,
            Vector3 center,
            float halfSpan,
            Vector3 normal,
            Vector3 u,
            Vector3 v
        ) = ThinWall(level, random);
        Vector3 middle = (center - corner) / h;
        float reach = (halfSpan - 3 * h) / h;
        int maxVox = VolumeSweepLayout.SideOf(level) * 4;
        int steps = 0;
        int crossings = 0;
        string firstCrossing = "";
        for (int x = 0; x < maxVox; x++)
        for (int y = 0; y < maxVox; y++)
        for (int z = 0; z < maxVox; z++)
        {
            Vector3 from = new(x + 0.5f, y + 0.5f, z + 0.5f);
            Vector3 offset = from - middle;
            // A sub-voxel in front of the wall, 3 sub-voxels inside its edges.
            if (
                Vector3.Dot(offset, normal) <= 0.3f
                || Vector3.Dot(offset, normal) > 2
                || MathF.Abs(Vector3.Dot(offset, u)) > reach
                || MathF.Abs(Vector3.Dot(offset, v)) > reach
            )
                continue;
            bool fromFree = !VolumeSweepLayout.Marked(occupancy, level, (x, y, z));
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dz = -1; dz <= 1; dz++)
            {
                // The wall is 0.3 sub-voxels thick about its middle plane: a neighbor behind it lies more than 0.15
                // sub-voxels behind that plane.
                Vector3 to = from + new Vector3(dx, dy, dz);
                if (Vector3.Dot(to - middle, normal) >= -0.15f)
                    continue;
                steps++;
                if (fromFree && !VolumeSweepLayout.Marked(occupancy, level, (x + dx, y + dy, z + dz)))
                {
                    if (crossings == 0)
                        firstCrossing = $"({x}, {y}, {z}) to ({x + dx}, {y + dy}, {z + dz}), normal {normal}";
                    crossings++;
                }
            }
        }

        VolumeTestReport.Write(
            $"Marks, 26-step wall L{level} seed {seed}: crossings={crossings} of {steps} {firstCrossing}"
        );
        steps.Should().BeGreaterThan(200, "many steps from in front of the wall end behind it");
        crossings
            .Should()
            .Be(0, $"the marks are 26-separating (level {level}, seed {seed}, first crossing {firstCrossing})");
    }
}
