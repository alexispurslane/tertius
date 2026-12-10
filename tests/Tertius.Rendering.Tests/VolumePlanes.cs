using System.Collections.Immutable;
using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The C# copy of the light volume's planes (issue #146; volume.glsl, THE BINS and THE PLANES): the bins that the capture
/// (volume_capture.comp) and the restriction (volume_restrict.comp) must write for a set of placed meshes, the planes that
/// the reduce pass (volume_planes.comp) keeps from bins, the packing of a plane in 64 bits, and the segment test. Each
/// method does its arithmetic in the order of the shader, in single floats, so that a test can compare the GPU's words
/// with these.
/// </summary>
internal static class VolumePlanes
{
    public const int PlanesPerCell = 6;
    public const int BinsPerCell = 18;
    public const int BinWords = 8;
    public const int HeightBins = 3;

    /// <summary>How far past its cell's faces a plane still blocks a segment, in cells (THE PLANES, the seam margin).</summary>
    public const float SeamMargin = 0.125f;

    // The fixed-point steps of a bin's sums (THE BINS): area times normal at 256 steps per unit of area, area times place
    // at 256 steps per cell.
    private const float NormalScale = 256;
    private const float PlaceScale = 256;
    private const float CaptureInset = 0.001f;

    /// <summary>One placed mesh, as the scene of a test places it.</summary>
    public readonly record struct Placed(MeshData Mesh, Vector3 Position, Quaternion Rotation, Vector3 Scale)
    {
        /// <summary>Whether the mesh moves in the captured frame, so its masks are the movers'.</summary>
        public bool Moves { get; init; }
    }

    /// <summary>
    /// A plane of a cell: its unit normal, its offset from the cell's center along the normal in cells (the plane is
    /// n · (x − center) = offset), its signed facing (2 × axis + 1 when the normal points down that axis) and its 4 × 4
    /// touch mask over the cell's face across the facing's axis, its 4 × 4 center mask (volume.glsl, THE TWO MASKS), and
    /// the share of a line that it blocks in the read (THE READ'S BLOCK). An empty touch mask marks an empty slot.
    /// </summary>
    public readonly record struct Plane(
        Vector3 Normal,
        float Offset,
        int Facing,
        uint Mask,
        uint Centers = 0,
        float Block = 1
    );

    /// <summary>
    /// Where the planes' center masks start in a planes array of the GPU or <see cref="Reduce"/>: after the two words of
    /// every slot, three words per cell, slot s in bits 16 × (s &amp; 1) of the word 3 × cell + s / 2.
    /// </summary>
    public const int CentersStart = 14024 * PlanesPerCell * 2;

    public static int SideOf(int level) => level == 2 ? 18 : 16;

    public static int FirstCellOf(int level) => level * 4096;

    public static int CellOf(int level, (int X, int Y, int Z) c) =>
        FirstCellOf(level) + c.X + SideOf(level) * (c.Y + SideOf(level) * c.Z);

    public static int LevelOfCell(int cell) =>
        cell switch
        {
            < 4096 => 0,
            < 8192 => 1,
            _ => 2,
        };

    // THE PACKING: the normal as two octahedral coordinates of 12 bits, the offset as 16 bits over [-2, 2) cells, the
    // facing as 3 bits, the block in the read as 4 bits in steps of 1 / BlockSteps, and the mask as 16 bits.
    public static (uint X, uint Y) Pack(Plane p)
    {
        Vector2 o = OctEncode(p.Normal);
        uint qu = (uint)MathF.Round((o.X * 0.5f + 0.5f) * 4095f);
        uint qv = (uint)MathF.Round((o.Y * 0.5f + 0.5f) * 4095f);
        uint qd = (uint)MathF.Round((Math.Clamp(p.Offset, -2f, 2f) + 2f) * 0.25f * 65535f);
        uint block = (uint)MathF.Round(p.Block * BlockSteps);
        return (qu | (qv << 12) | ((uint)p.Facing << 24) | (block << 28), qd | (p.Mask << 16));
    }

    public static Plane Unpack(uint x, uint y)
    {
        Vector2 o = new((x & 0xfff) / 4095f * 2f - 1f, ((x >> 12) & 0xfff) / 4095f * 2f - 1f);
        float offset = (y & 0xffff) / 65535f * 4f - 2f;
        return new(
            Normal: OctDecode(o),
            Offset: offset,
            Facing: (int)((x >> 24) & 7),
            Mask: y >> 16,
            Block: (x >> 28) / BlockSteps
        );
    }

    private static Vector2 OctEncode(Vector3 n)
    {
        float l1 = MathF.Abs(n.X) + MathF.Abs(n.Y) + MathF.Abs(n.Z);
        Vector2 p = new(n.X / l1, n.Y / l1);
        if (n.Z < 0)
            p = new((1 - MathF.Abs(p.Y)) * (p.X >= 0 ? 1 : -1), (1 - MathF.Abs(p.X)) * (p.Y >= 0 ? 1 : -1));
        return p;
    }

    private static Vector3 OctDecode(Vector2 p)
    {
        Vector3 n = new(p.X, p.Y, 1 - MathF.Abs(p.X) - MathF.Abs(p.Y));
        float t = MathF.Max(-n.Z, 0);
        n.X += n.X >= 0 ? -t : t;
        n.Y += n.Y >= 0 ? -t : t;
        return Vector3.Normalize(n);
    }

    /// <summary>The steps of a plane's block in the read in its 4 bits (volume.glsl, PlaneBlockSteps).</summary>
    public const float BlockSteps = 15;

    // The flatness at which a plane's block in the read falls to 0, the most that the heights of two planes of one sheet
    // differ halfway between their places, in cells, and the share that a slender part blocks (volume.glsl, THE READ'S
    // BLOCK).
    private const float CurvedFlatness = 0.8f;
    private const float SheetSlack = 1 / 3f;
    private const float SlenderReadBlock = 1 / 5f;

    // The share of its center columns that a bin's area fills at least where its surface is wider than half a column.
    private const float FilledCenters = 0.75f;

    /// <summary>
    /// The place, in the cell, and the normal of the plane of a bin with area (volume_planes.comp, binPlane).
    /// </summary>
    private static (Vector3 Place, Vector3 Normal) BinPlane(uint[] bins, int cell, int bin)
    {
        int at = (cell * BinsPerCell + bin) * BinWords;
        int facing = bin / HeightBins;
        Vector3 sums = new((int)bins[at + 1], (int)bins[at + 2], (int)bins[at + 3]);
        return (
            new Vector3((int)bins[at + 4], (int)bins[at + 5], (int)bins[at + 6]) / (bins[at] * PlaceScale),
            sums.LengthSquared() > 0 ? Vector3.Normalize(sums) : WithAxis(default, facing / 2, facing % 2 == 0 ? 1 : -1)
        );
    }

    /// <summary>
    /// The share of a line that the plane of a bin blocks in the read where its mask covers the line whole (volume.glsl,
    /// THE READ'S BLOCK; volume_planes.comp, readBlock), from the bins around it: 1 for a sheet that covers the center of
    /// every column of the cell, else the block of the bin's <paramref name="flatness"/>, of which a slender part, with no read column
    /// in a wide part of its sheet, keeps <see cref="SlenderReadBlock"/>.
    /// </summary>
    private static float ReadBlock(uint[] bins, int cell, int bin, float flatness)
    {
        int level = LevelOfCell(cell);
        int side = SideOf(level);
        int index = cell - FirstCellOf(level);
        (int X, int Y, int Z) c = (index % side, index / side % side, index / side / side);
        int facing = bin / HeightBins;
        int axis = facing / 2;
        int across = (axis + 1) % 3;
        int along = (axis + 2) % 3;
        uint masks = bins[(cell * BinsPerCell + bin) * BinWords + 7];
        uint covered = masks >> 16 != 0 ? masks >> 16 : masks & 0xffffu;
        (Vector3 place, Vector3 normal) = BinPlane(bins, cell, bin);

        // The sheet's bins: the cells from the plane's cell to the bin's cell, and the bin's two masks.
        (int Across, int Along, uint Masks)[] sheet =
        [
            .. from x in Enumerable.Range(-1, 3)
            from y in Enumerable.Range(-1, 3)
            from z in Enumerable.Range(-1, 3)
            let q = (X: c.X + x, Y: c.Y + y, Z: c.Z + z)
            where new[] { q.X, q.Y, q.Z }.All(i => i >= 0 && i < side)
            let step = new Vector3(x, y, z)
            let other = CellOf(level, q)
            from third in Enumerable.Range(0, HeightBins)
            let otherBin = facing * HeightBins + third
            let at = (other * BinsPerCell + otherBin) * BinWords
            where bins[at] != 0
            let own = other == cell && otherBin == bin
            let sameColumns = Axis(step, across) == 0 && Axis(step, along) == 0
            // A bin in front of or behind the plane's own that covers all its columns is another surface.
            where own || !(sameColumns && (bins[at + 7] >> 16 & covered) == covered)
            let plane = BinPlane(bins, other, otherBin)
            let halfway = (place + plane.Place + step) / 2
            let height = Vector3.Dot(normal, place - halfway) / Axis(normal, axis)
            let otherHeight = Vector3.Dot(plane.Normal, plane.Place + step - halfway) / Axis(plane.Normal, axis)
            where MathF.Abs(height - otherHeight) <= SheetSlack
            select ((int)Axis(step, across), (int)Axis(step, along), bins[at + 7]),
        ];
        // Whether a bin of the sheet touches the column (x, y) from the cell's low corner, or covers its center.
        bool Holds(int x, int y, int bits)
        {
            int cellX = (int)MathF.Floor(x / 4f);
            int cellY = (int)MathF.Floor(y / 4f);
            int bit = bits + x - 4 * cellX + 4 * (y - 4 * cellY);
            return sheet.Any(b => b.Across == cellX && b.Along == cellY && (b.Masks >> bit & 1) != 0);
        }
        bool Touched(int x, int y) => Holds(x, y, bits: 0);
        bool Center(int x, int y) => Holds(x, y, bits: 16);
        // Whether the block of `size` × `size` columns from (x, y) is touched whole.
        bool TouchedBlock(int x, int y, int size) =>
            Enumerable.Range(0, size * size).All(k => Touched(x + k % size, y + k / size));
        bool CenterBlock(int x, int y) => Center(x, y) && Center(x + 1, y) && Center(x, y + 1) && Center(x + 1, y + 1);
        float area = Math.Abs((int)bins[(cell * BinsPerCell + bin) * BinWords + 1 + axis]) / NormalScale;
        int centers = BitOperations.PopCount(masks >> 16);
        bool filled = centers > 0 && area >= FilledCenters * 256 * centers;
        // Whether two neighbors of the block of 2 × 2 columns from (x, y) have their centers covered.
        bool CentersMeet(int x, int y) =>
            (Center(x, y) && Center(x + 1, y))
            || (Center(x, y + 1) && Center(x + 1, y + 1))
            || (Center(x, y) && Center(x, y + 1))
            || (Center(x + 1, y) && Center(x + 1, y + 1));

        if (Enumerable.Range(0, 16).All(k => Center(k % 4, k / 4)))
            return 1;
        uint read = ReadMask(touch: masks & 0xffffu, centers: masks >> 16);
        bool wide = Enumerable
            .Range(0, 16)
            .Where(k => (read >> k & 1) != 0)
            .Any(k =>
                Enumerable
                    .Range(0, 4)
                    .Select(low => (X: k % 4 - low % 2, Y: k / 4 - low / 2))
                    .Any(low =>
                        CenterBlock(low.X, low.Y)
                        || (filled && TouchedBlock(low.X, low.Y, size: 2) && CentersMeet(low.X, low.Y))
                    ) || Enumerable.Range(0, 9).Any(low => TouchedBlock(k % 4 - low % 3, k / 4 - low / 3, size: 3))
            );
        float body = Math.Clamp(1 - (1 - flatness) / (1 - CurvedFlatness), 0, 1);
        return wide ? body : SlenderReadBlock * body;
    }

    /// <summary>
    /// The bit of a cell's first plane word that the reduce pass sets when the cell had more bins with area than it keeps
    /// planes, so it dropped some (volume.glsl, THE PLANES).
    /// </summary>
    public const uint DroppedBinsBit = 1u << 27;

    /// <summary>Whether the cell dropped bins with area (<see cref="DroppedBinsBit"/>).</summary>
    public static bool DroppedBins(uint[] planes, int cell) => (planes[2 * cell * PlanesPerCell] & DroppedBinsBit) != 0;

    /// <summary>The planes of a cell that the GPU or <see cref="Reduce"/> wrote, empty slots left out.</summary>
    public static Plane[] PlanesOf(uint[] planes, int cell) => [.. SlotsOf(planes, cell).Select(s => s.Plane)];

    /// <summary>The kept slots of a cell that the GPU or <see cref="Reduce"/> wrote, each with its plane.</summary>
    public static (int Slot, Plane Plane)[] SlotsOf(uint[] planes, int cell)
    {
        var kept = new List<(int Slot, Plane Plane)>();
        for (int s = 0; s < PlanesPerCell; s++)
        {
            int i = 2 * (cell * PlanesPerCell + s);
            if (planes[i + 1] >> 16 == 0)
                continue;
            uint centers =
                planes.Length > CentersStart ? planes[CentersStart + 3 * cell + s / 2] >> (16 * (s & 1)) & 0xffffu : 0;
            kept.Add((s, Unpack(planes[i], planes[i + 1]) with { Centers = centers }));
        }
        return [.. kept];
    }

    private static float Axis(Vector3 v, int axis) =>
        axis switch
        {
            0 => v.X,
            1 => v.Y,
            _ => v.Z,
        };

    private static Vector3 WithAxis(Vector3 v, int axis, float value)
    {
        if (axis == 0)
            v.X = value;
        else if (axis == 1)
            v.Y = value;
        else
            v.Z = value;
        return v;
    }

    /// <summary>
    /// The light volume's anchor on the first frame with the eye at <paramref name="eye"/> in the camera's home: the
    /// lattice point of whole meters nearest it (LightVolumePass, THE ANCHOR).
    /// </summary>
    public static Double3 AnchorOf(Vector3 eye) =>
        new(Math.Round((double)eye.X), Math.Round((double)eye.Y), Math.Round((double)eye.Z));

    /// <summary>
    /// <paramref name="placed"/>, each at its place from the eye at <paramref name="eye"/> in the camera's home, placed
    /// instead at its place from the anchor, as the capture's rows place it: the place in the home less the anchor,
    /// rounded to floats once.
    /// </summary>
    public static Placed[] FromAnchor(Placed[] placed, Vector3 eye) =>
        [.. placed.Select(p => p with { Position = ((Double3)(p.Position + eye) - AnchorOf(eye)).ToVector3() })];

    /// <summary>
    /// The grids of a frame as <see cref="VulkanRenderer.ReadVolumeGrids"/> gives them, each one's low corner from the
    /// eye at <paramref name="eye"/>, with each one's low corner from the anchor instead: whole cells of its lattice.
    /// </summary>
    public static Vector4[] GridsFromAnchor(Vector4[] grids, Vector3 eye)
    {
        Double3 anchor = AnchorOf(eye);
        return
        [
            .. grids.Select(g => new Vector4(
                x: (float)((Math.Round((g.X + eye.X) / (double)g.W) - anchor.X / g.W) * g.W),
                y: (float)((Math.Round((g.Y + eye.Y) / (double)g.W) - anchor.Y / g.W) * g.W),
                z: (float)((Math.Round((g.Z + eye.Z) / (double)g.W) - anchor.Z / g.W) * g.W),
                w: g.W
            )),
        ];
    }

    /// <summary>
    /// The bins that the capture and the restriction write for <paramref name="instances"/> under <paramref name="grids"/>
    /// (THE BINS), both from the light volume's anchor (<see cref="FromAnchor"/> and <see cref="GridsFromAnchor"/>). Each level captures every triangle outside its finer grid, and a level's bins inside the finer grid
    /// come from the finer grid's bins by the restriction. On each level, an instance gives the triangles of the level of
    /// detail that the capture reads there (<see cref="CapturedIndices"/>), or its mesh's own under
    /// <paramref name="fullDetail"/>.
    /// </summary>
    public static uint[] Bins(Placed[] instances, Vector4[] grids, bool fullDetail = false)
    {
        ImmutableArray<MeshLod>[] chains = [.. instances.Select(i => fullDetail ? [] : StagedMesh.Of(i.Mesh).Lods)];
        uint[] bins = new uint[14024 * BinsPerCell * BinWords];
        for (int level = 0; level < 3; level++)
        {
            Vector4 grid = grids[level];
            // The finer grid's first sub-voxel of this level from the anchor: a finer cell is 2 of them.
            Vector3 fineLo = default;
            if (level > 0)
            {
                Vector4 finer = grids[level - 1];
                fineLo =
                    2
                    * new Vector3(
                        MathF.Round(finer.X / finer.W),
                        MathF.Round(finer.Y / finer.W),
                        MathF.Round(finer.Z / finer.W)
                    );
            }
            for (int i = 0; i < instances.Length; i++)
                CaptureInstance(
                    bins: bins,
                    level: level,
                    grid: grid,
                    fineLo: fineLo,
                    instance: instances[i],
                    indices: CapturedIndices(
                        mesh: instances[i].Mesh,
                        lods: chains[i],
                        scale: instances[i].Scale,
                        gridLevel: level,
                        cellWidth: grid.W
                    )
                );
            if (level > 0)
                Restrict(bins, level, grids);
        }
        return bins;
    }

    /// <summary>
    /// The indices that the capture reads of <paramref name="mesh"/>, whose chain is <paramref name="lods"/>, on a grid
    /// level of cells <paramref name="cellWidth"/> meters wide, for an instance of <paramref name="scale"/>: those of the
    /// level that <see cref="LightVolumePass.CapturedLevelOf"/> chooses, or the mesh's own.
    /// </summary>
    public static uint[] CapturedIndices(
        MeshData mesh,
        ImmutableArray<MeshLod> lods,
        Vector3 scale,
        int gridLevel,
        float cellWidth
    )
    {
        // The levels follow the mesh's indices, as in the index buffer.
        var ranges = new LodRange[lods.Length];
        uint first = (uint)mesh.Indices.Length;
        for (int level = 0; level < lods.Length; level++)
        {
            ranges[level] = new(
                FirstIndex: first,
                IndexCount: (uint)lods[level].Indices.Length,
                Error: lods[level].Error
            );
            first += (uint)lods[level].Indices.Length;
        }

        var info = new MeshInfo(
            FirstIndex: 0,
            IndexCount: (uint)mesh.Indices.Length,
            VertexOffset: 0,
            VertexCount: (uint)mesh.Vertices.Length,
            Radius: 1,
            Deform: null,
            Closed: true
        )
        {
            Lods = ranges,
        };
        int captured = LightVolumePass.CapturedLevelOf(
            mesh: info,
            scale: scale,
            gridLevel: gridLevel,
            cellWidth: cellWidth
        );
        return captured == 0 ? mesh.Indices : lods[captured - 1].Indices;
    }

    private static void CaptureInstance(
        uint[] bins,
        int level,
        Vector4 grid,
        Vector3 fineLo,
        Placed instance,
        uint[] indices
    )
    {
        MeshData mesh = instance.Mesh;
        bool mirrored = instance.Scale.X * instance.Scale.Y * instance.Scale.Z < 0;
        (Vector4 row0, Vector4 row1, Vector4 row2) = GpuInstance.RowsOf(
            instance.Position,
            instance.Rotation,
            instance.Scale
        );
        Vector3 Transform(Vector3 p)
        {
            var p4 = new Vector4(p, 1);
            return new(Vector4.Dot(row0, p4), Vector4.Dot(row1, p4), Vector4.Dot(row2, p4));
        }

        // The grid's first sub-voxel from the anchor, and the sub-voxel's width, a power of two.
        var gridLo = new Vector3(
            4 * MathF.Round(grid.X / grid.W),
            4 * MathF.Round(grid.Y / grid.W),
            4 * MathF.Round(grid.Z / grid.W)
        );
        float h = 0.25f * grid.W;
        int maxVox = SideOf(level) * 4;
        for (int idx = 0; idx < indices.Length; idx += 3)
        {
            Vector3 v0 = Transform(mesh.Vertices[indices[idx]].Position);
            Vector3 v1 = Transform(mesh.Vertices[indices[idx + 1]].Position);
            Vector3 v2 = Transform(mesh.Vertices[indices[idx + 2]].Position);
            var rawFace = Vector3.Cross(v1 - v0, v2 - v0);
            float len2 = rawFace.LengthSquared();
            float longest = MathF.Max(
                (v1 - v0).LengthSquared(),
                MathF.Max((v2 - v1).LengthSquared(), (v0 - v2).LengthSquared())
            );
            if (len2 <= SliverShare * longest * longest)
                continue;
            Vector3 outward = rawFace * (1 / MathF.Sqrt(len2));
            if (mirrored)
                outward = -outward;
            Vector3 c0 = v0 * (1 / h);
            Vector3 c1 = v1 * (1 / h);
            Vector3 c2 = v2 * (1 / h);
            var face = Vector3.Abs(rawFace);
            int a = 2;
            if (face.X >= MathF.Max(face.Y, face.Z))
                a = 0;
            else if (face.Y >= face.Z)
                a = 1;
            int u = (a + 1) % 3;
            int v = (a + 2) % 3;
            Vector3 n = new(Axis(outward, u), Axis(outward, v), Axis(outward, a));
            if (MathF.Abs(n.Z) <= 1e-12f)
                continue;
            Vector3 p0 = new(Axis(c0, u), Axis(c0, v), Axis(c0, a));
            Vector3 p1 = new(Axis(c1, u), Axis(c1, v), Axis(c1, a));
            Vector3 p2 = new(Axis(c2, u), Axis(c2, v), Axis(c2, a));
            Vector2 s1 = new(p1.X - p0.X, p1.Y - p0.Y);
            Vector2 s2 = new(p2.X - p0.X, p2.Y - p0.Y);
            float det = s1.X * s2.Y - s1.Y * s2.X;
            if (det == 0)
                continue;
            var tri = new Triangle(
                P0: p0,
                P1: p1,
                P2: p2,
                N: n,
                Outward: outward,
                Axis: a,
                Turn: det < 0 ? -1 : 1,
                Slope: new(n.X / n.Z, n.Y / n.Z),
                AMin: MathF.Min(p0.Z, MathF.Min(p1.Z, p2.Z)),
                AMax: MathF.Max(p0.Z, MathF.Max(p1.Z, p2.Z)),
                SpanA: 0.5f * (MathF.Abs(n.X) + MathF.Abs(n.Y)) / MathF.Abs(n.Z)
            );
            if (level > 0)
            {
                var lo = Vector3.Min(c0, Vector3.Min(c1, c2));
                var hi = Vector3.Max(c0, Vector3.Max(c1, c2));
                Vector3 fineHi = fineLo + new Vector3(2 * SideOf(level - 1));
                if (
                    lo.X > fineLo.X + FineGuard
                    && lo.Y > fineLo.Y + FineGuard
                    && lo.Z > fineLo.Z + FineGuard
                    && hi.X < fineHi.X - FineGuard
                    && hi.Y < fineHi.Y - FineGuard
                    && hi.Z < fineHi.Z - FineGuard
                )
                    continue;
            }
            int loU = Math.Max((int)Axis(gridLo, u), (int)MathF.Floor(MathF.Min(p0.X, MathF.Min(p1.X, p2.X))));
            int hiU = Math.Min(
                (int)Axis(gridLo, u) + maxVox - 1,
                (int)MathF.Floor(MathF.Max(p0.X, MathF.Max(p1.X, p2.X)))
            );
            int loV = Math.Max((int)Axis(gridLo, v), (int)MathF.Floor(MathF.Min(p0.Y, MathF.Min(p1.Y, p2.Y))));
            int hiV = Math.Min(
                (int)Axis(gridLo, v) + maxVox - 1,
                (int)MathF.Floor(MathF.Max(p0.Y, MathF.Max(p1.Y, p2.Y)))
            );
            for (int py = loV; py <= hiV; py++)
            for (int px = loU; px <= hiU; px++)
                CaptureColumn(bins: bins, level: level, h: h, gridLo: gridLo, fineLo: fineLo, t: tri, px: px, py: py);
        }
    }

    // How far inside the finer grid's sub-voxels a triangle's bounds must lie for a coarser level to leave it to the
    // restriction: more than the sample's 1 mm in front of the surface in sub-voxels of any level.
    private const float FineGuard = 0.05f;

    // The least squared share of a triangle's cross product in its longest edge squared (volume_capture.comp).
    private const float SliverShare = 1e-8f;

    private readonly record struct Triangle(
        Vector3 P0,
        Vector3 P1,
        Vector3 P2,
        Vector3 N,
        Vector3 Outward,
        int Axis,
        float Turn,
        Vector2 Slope,
        float AMin,
        float AMax,
        float SpanA
    );

    // Whether the triangle (in u, v) overlaps the column's square [px, px + 1] x [py, py + 1]: its bounds and its three
    // edge lines (the separating axes of a triangle and a square).
    private static bool OverlapsSquare(Triangle t, int px, int py)
    {
        Vector2[] q = [new(t.P0.X, t.P0.Y), new(t.P1.X, t.P1.Y), new(t.P2.X, t.P2.Y)];
        float mnu = MathF.Min(q[0].X, MathF.Min(q[1].X, q[2].X));
        float mxu = MathF.Max(q[0].X, MathF.Max(q[1].X, q[2].X));
        float mnv = MathF.Min(q[0].Y, MathF.Min(q[1].Y, q[2].Y));
        float mxv = MathF.Max(q[0].Y, MathF.Max(q[1].Y, q[2].Y));
        if (mxu < px || mnu > px + 1 || mxv < py || mnv > py + 1)
            return false;
        for (int e = 0; e < 3; e++)
        {
            Vector2 from = q[e];
            Vector2 to = q[(e + 1) % 3];
            Vector2 other = q[(e + 2) % 3];
            float nu = from.Y - to.Y;
            float nv = to.X - from.X;
            float reference = nu * from.X + nv * from.Y;
            float third = nu * other.X + nv * other.Y - reference;
            float mn = float.MaxValue;
            float mx = float.MinValue;
            for (int k = 0; k < 4; k++)
            {
                float s = nu * (px + (k & 1)) + nv * (py + (k >> 1)) - reference;
                mn = MathF.Min(mn, s);
                mx = MathF.Max(mx, s);
            }
            if (third > 0 ? mx < 0 : mn > 0)
                return false;
        }
        return true;
    }

    // The paint's edge rule (volume_capture.comp, insideEdge): a center on an edge that two triangles share lies in one.
    private static bool InsideEdge(Vector2 from, Vector2 to, Vector2 at, float turn)
    {
        bool swap = from.X > to.X || (from.X == to.X && from.Y > to.Y);
        Vector2 low = swap ? to : from;
        Vector2 high = swap ? from : to;
        float side = (high.X - low.X) * (at.Y - low.Y) - (high.Y - low.Y) * (at.X - low.X);
        float sign = swap ? -turn : turn;
        if (side != 0)
            return side * sign > 0;
        Vector2 direction = (high - low) * sign;
        return direction.Y > 0 || (direction.Y == 0 && direction.X < 0);
    }

    // Adds the triangle `t` to the bins of the cells that it crosses in column (px, py), counted from the anchor, on a
    // level whose first sub-voxel from the anchor is `gridLo` (volume_capture.comp, binColumn).
    private static void CaptureColumn(
        uint[] bins,
        int level,
        float h,
        Vector3 gridLo,
        Vector3 fineLo,
        Triangle t,
        int px,
        int py
    )
    {
        if (!OverlapsSquare(t, px, py))
            return;
        int a = t.Axis;
        int u = (a + 1) % 3;
        int v = (a + 2) % 3;
        int side = SideOf(level);
        Vector2 center = new(px + 0.5f, py + 0.5f);
        Vector2 q0 = new(t.P0.X, t.P0.Y);
        Vector2 q1 = new(t.P1.X, t.P1.Y);
        Vector2 q2 = new(t.P2.X, t.P2.Y);
        bool inside =
            InsideEdge(from: q0, to: q1, at: center, turn: t.Turn)
            && InsideEdge(from: q1, to: q2, at: center, turn: t.Turn)
            && InsideEdge(from: q2, to: q0, at: center, turn: t.Turn);
        float height = t.P0.Z + t.Slope.X * (t.P0.X - center.X) + t.Slope.Y * (t.P0.Y - center.Y);
        Vector3 place = WithAxis(WithAxis(WithAxis(default, u, center.X), v, center.Y), a, height);
        place += CaptureInset / h * t.Outward;
        float pa = Axis(place, a);
        float lo = MathF.Max(pa - t.SpanA, t.AMin);
        float hi = MathF.Min(pa + t.SpanA, t.AMax);
        if (lo > hi)
        {
            lo = pa;
            hi = pa;
        }
        if (inside)
        {
            lo = MathF.Min(lo, pa);
            hi = MathF.Max(hi, pa);
        }
        bool inFineUV =
            level > 0
            && px >= Axis(fineLo, u)
            && px < Axis(fineLo, u) + 2 * SideOf(level - 1)
            && py >= Axis(fineLo, v)
            && py < Axis(fineLo, v) + 2 * SideOf(level - 1);
        float fineLoA = level > 0 ? Axis(fineLo, a) : 0;
        float fineHiA = fineLoA + (level > 0 ? 2 * SideOf(level - 1) : 0);
        int cu = px >> 2;
        int cv = py >> 2;
        int mainA = (int)MathF.Floor(pa * 0.25f);
        int facing = 2 * a + (t.N.Z < 0 ? 1 : 0);
        uint bit = 1u << ((px & 3) + 4 * (py & 3));
        int gridA = (int)Axis(gridLo, a) / 4;
        int caLo = Math.Max(gridA, (int)MathF.Floor(lo * 0.25f));
        int caHi = Math.Min(gridA + side - 1, (int)MathF.Floor(hi * 0.25f));
        for (int ca = caLo; ca <= caHi; ca++)
        {
            if (inFineUV && MathF.Max(lo, 4f * ca) >= fineLoA && MathF.Min(hi, 4f * ca + 4f) <= fineHiA)
                continue;
            int cell = CellAt(level: level, gridLo: gridLo, a: a, ca: ca, cu: cu, cv: cv);
            int bin = facing * HeightBins + HeightBin(t: t, ca: ca, cu: cu, cv: cv);
            int at = (cell * BinsPerCell + bin) * BinWords;
            bins[at + 7] |= inside ? bit | bit << 16 : bit;
            if (!inside || ca != mainA)
                AddSample(
                    bins: bins,
                    at: at,
                    area: 1,
                    normal: t.Outward,
                    local: place * 0.25f - CellCorner(a: a, ca: ca, cu: cu, cv: cv)
                );
        }
        if (!inside || mainA < gridA || mainA >= gridA + side)
            return;
        if (inFineUV && pa >= fineLoA && pa < fineHiA)
            return;
        int mainCell = CellAt(level: level, gridLo: gridLo, a: a, ca: mainA, cu: cu, cv: cv);
        int mainBin = facing * HeightBins + HeightBin(t: t, ca: mainA, cu: cu, cv: cv);
        AddSample(
            bins: bins,
            at: (mainCell * BinsPerCell + mainBin) * BinWords,
            area: MathF.Round(256f / MathF.Abs(t.N.Z)),
            normal: t.Outward,
            local: place * 0.25f - CellCorner(a: a, ca: mainA, cu: cu, cv: cv)
        );
    }

    private static Vector3 CellCorner(int a, int ca, int cu, int cv) =>
        WithAxis(WithAxis(WithAxis(default, (a + 1) % 3, cu), (a + 2) % 3, cv), a, ca);

    // The index of the cell (ca, cu, cv) from the anchor, in the level whose first sub-voxel from the anchor is gridLo.
    private static int CellAt(int level, Vector3 gridLo, int a, int ca, int cu, int cv)
    {
        Vector3 c = CellCorner(a: a, ca: ca, cu: cu, cv: cv) - gridLo / 4;
        return CellOf(level, ((int)c.X, (int)c.Y, (int)c.Z));
    }

    // The third of the cell, along the triangle's axis, in which the triangle's plane crosses the cell's middle line.
    private static int HeightBin(Triangle t, int ca, int cu, int cv)
    {
        float middle = t.P0.Z + t.Slope.X * (t.P0.X - (4f * cu + 2f)) + t.Slope.Y * (t.P0.Y - (4f * cv + 2f));
        return Math.Clamp((int)MathF.Floor((middle * 0.25f - ca) * HeightBins), 0, HeightBins - 1);
    }

    private static void AddSample(uint[] bins, int at, float area, Vector3 normal, Vector3 local)
    {
        unchecked
        {
            bins[at] += (uint)area;
            bins[at + 1] += (uint)(int)MathF.Round(area * NormalScale * normal.X);
            bins[at + 2] += (uint)(int)MathF.Round(area * NormalScale * normal.Y);
            bins[at + 3] += (uint)(int)MathF.Round(area * NormalScale * normal.Z);
            bins[at + 4] += (uint)(int)MathF.Round(area * local.X * PlaceScale);
            bins[at + 5] += (uint)(int)MathF.Round(area * local.Y * PlaceScale);
            bins[at + 6] += (uint)(int)MathF.Round(area * local.Z * PlaceScale);
        }
    }

    /// <summary>
    /// The restriction of <paramref name="level"/>'s bins from the finer level (volume_restrict.comp): each child bin
    /// adds its sums to the parent's bin of the same facing and of the third where the child's plane crosses the
    /// parent's middle line, and ORs each 2 × 2 block of its mask into one parent bit.
    /// </summary>
    private static void Restrict(uint[] bins, int level, Vector4[] grids)
    {
        Vector4 parent = grids[level];
        Vector4 finer = grids[level - 1];
        (int X, int Y, int Z) offset = (
            (int)MathF.Round((parent.X - finer.X) / finer.W),
            (int)MathF.Round((parent.Y - finer.Y) / finer.W),
            (int)MathF.Round((parent.Z - finer.Z) / finer.W)
        );
        int side = SideOf(level);
        for (int pz = 0; pz < side; pz++)
        for (int py = 0; py < side; py++)
        for (int px = 0; px < side; px++)
        for (int facing = 0; facing < 6; facing++)
            RestrictCell(bins: bins, level: level, pc: (px, py, pz), offset: offset, facing: facing);
    }

    private static void RestrictCell(
        uint[] bins,
        int level,
        (int X, int Y, int Z) pc,
        (int X, int Y, int Z) offset,
        int facing
    )
    {
        (int X, int Y, int Z) first = (2 * pc.X + offset.X, 2 * pc.Y + offset.Y, 2 * pc.Z + offset.Z);
        int childSide = SideOf(level - 1);
        if (
            first.X < -1
            || first.Y < -1
            || first.Z < -1
            || first.X >= childSide
            || first.Y >= childSide
            || first.Z >= childSide
        )
            return;
        int a = facing / 2;
        int u = (a + 1) % 3;
        int v = (a + 2) % 3;
        float[] area = new float[HeightBins];
        var normal = new Vector3[HeightBins];
        var place = new Vector3[HeightBins];
        uint[] mask = new uint[HeightBins];
        for (int i = 0; i < 8; i++)
        {
            Vector3 oct = new(i & 1, (i >> 1) & 1, i >> 2);
            (int X, int Y, int Z) c = (first.X + (i & 1), first.Y + ((i >> 1) & 1), first.Z + (i >> 2));
            if (c.X < 0 || c.Y < 0 || c.Z < 0 || c.X >= childSide || c.Y >= childSide || c.Z >= childSide)
                continue;
            int childCell = CellOf(level - 1, c);
            for (int hb = 0; hb < HeightBins; hb++)
            {
                int at = (childCell * BinsPerCell + facing * HeightBins + hb) * BinWords;
                if (bins[at] == 0)
                    continue;
                float childArea = bins[at];
                Vector3 childNormal = new((int)bins[at + 1], (int)bins[at + 2], (int)bins[at + 3]);
                Vector3 childPlace =
                    new Vector3((int)bins[at + 4], (int)bins[at + 5], (int)bins[at + 6]) / (childArea * PlaceScale);
                Vector3 local = (oct + childPlace) * 0.5f;
                int parentBin = RestrictedHeightBin(childNormal, local, a);
                float share = childArea * 0.25f;
                area[parentBin] += share;
                normal[parentBin] += childNormal * 0.25f;
                place[parentBin] += share * PlaceScale * local;
                mask[parentBin] |= RestrictedMask(bins[at + 7], (int)Axis(oct, u), (int)Axis(oct, v));
            }
        }
        int parentCell = CellOf(level, pc);
        for (int hb = 0; hb < HeightBins; hb++)
        {
            if (area[hb] <= 0)
                continue;
            int at = (parentCell * BinsPerCell + facing * HeightBins + hb) * BinWords;
            float areaWord = MathF.Max(1, MathF.Round(area[hb]));
            Vector3 placeWords = place[hb] * (areaWord / area[hb]);
            unchecked
            {
                bins[at] += (uint)areaWord;
                bins[at + 1] += (uint)(int)MathF.Round(normal[hb].X);
                bins[at + 2] += (uint)(int)MathF.Round(normal[hb].Y);
                bins[at + 3] += (uint)(int)MathF.Round(normal[hb].Z);
                bins[at + 4] += (uint)(int)MathF.Round(placeWords.X);
                bins[at + 5] += (uint)(int)MathF.Round(placeWords.Y);
                bins[at + 6] += (uint)(int)MathF.Round(placeWords.Z);
            }
            bins[at + 7] |= mask[hb];
        }
    }

    // The parent's third where a child's plane, through `local` (parent cells) with the summed normal, crosses the
    // parent's middle line along the axis a.
    public static int RestrictedHeightBin(Vector3 normalSums, Vector3 local, int a)
    {
        int u = (a + 1) % 3;
        int v = (a + 2) % 3;
        float na = Axis(normalSums, a);
        float rise =
            MathF.Abs(na) > 1e-6f
                ? (Axis(normalSums, u) * (0.5f - Axis(local, u)) + Axis(normalSums, v) * (0.5f - Axis(local, v))) / na
                : 0f;
        float middle = Axis(local, a) - rise;
        return Math.Clamp((int)MathF.Floor(middle * HeightBins), 0, HeightBins - 1);
    }

    /// <summary>The words of one group's look in a bin (volume.glsl, THE PLANES' LOOK): four of paint, three of glow.</summary>
    public const int LookWords = 7;

    /// <summary>The groups of the look: 0 the surfaces at rest, 1 the movers.</summary>
    public const int LookGroups = 2;

    /// <summary>The block of the bins' looks after the two groups': the movers' shape, an area word, three normal words
    /// and three place words in the layout of a bin's first seven words.</summary>
    public const int MoversShapeBlock = 2;

    /// <summary>
    /// The first word of the look block <paramref name="group"/> (a group, or <see cref="MoversShapeBlock"/>) in
    /// <paramref name="bin"/> of <paramref name="cell"/>.
    /// </summary>
    public static int LookAt(int group, int cell, int bin) => ((group * 14024 + cell) * BinsPerCell + bin) * LookWords;

    /// <summary>
    /// The first word of the look of <paramref name="group"/> in the plane slot <paramref name="slot"/> of
    /// <paramref name="cell"/>, as VulkanRenderer.ReadVolumePlaneLooks reads the planes' looks.
    /// </summary>
    public static int PlaneLookAt(int group, int cell, int slot) =>
        ((cell * PlanesPerCell + slot) * LookGroups + group) * LookWords;

    /// <summary>
    /// The looks that the restriction must leave (volume_restrict.comp, THE PLANES' LOOK): on the finest level the
    /// captured looks, and on a coarser level the captured looks plus, for each bin, a quarter of the look of every child
    /// bin whose shape the restriction adds to it, the shape's own weight. A child bin without area holds no look, so it
    /// adds none. Each parent bin's word rounds once. <paramref name="bins"/> are the bins after the restriction, which
    /// hold each child's shape as the restriction read it, and <paramref name="captured"/> the looks after the capture.
    /// </summary>
    public static uint[] RestrictedLooks(uint[] bins, uint[] captured, Vector4[] grids)
    {
        uint[] looks = (uint[])captured.Clone();
        for (int level = 1; level < 3; level++)
        {
            Vector4 parent = grids[level];
            Vector4 finer = grids[level - 1];
            (int X, int Y, int Z) offset = (
                (int)MathF.Round((parent.X - finer.X) / finer.W),
                (int)MathF.Round((parent.Y - finer.Y) / finer.W),
                (int)MathF.Round((parent.Z - finer.Z) / finer.W)
            );
            int side = SideOf(level);
            for (int pz = 0; pz < side; pz++)
            for (int py = 0; py < side; py++)
            for (int px = 0; px < side; px++)
            for (int facing = 0; facing < 6; facing++)
                RestrictCellLook(
                    bins: bins,
                    looks: looks,
                    level: level,
                    parentCell: CellOf(level, (px, py, pz)),
                    first: (2 * px + offset.X, 2 * py + offset.Y, 2 * pz + offset.Z),
                    facing: facing
                );
        }
        return looks;
    }

    // Adds the looks of the bins of `facing` of the eight children from `first` to the parent cell, each to the parent
    // bin that takes its shape.
    private static void RestrictCellLook(
        uint[] bins,
        uint[] looks,
        int level,
        int parentCell,
        (int X, int Y, int Z) first,
        int facing
    )
    {
        int childSide = SideOf(level - 1);
        if (
            Math.Min(first.X, Math.Min(first.Y, first.Z)) < -1
            || Math.Max(first.X, Math.Max(first.Y, first.Z)) >= childSide
        )
            return;
        int a = facing / 2;
        float[] sums = new float[HeightBins * LookGroups * LookWords];
        for (int i = 0; i < 8; i++)
        {
            Vector3 oct = new(i & 1, (i >> 1) & 1, i >> 2);
            (int X, int Y, int Z) c = (first.X + (i & 1), first.Y + ((i >> 1) & 1), first.Z + (i >> 2));
            if (c.X < 0 || c.Y < 0 || c.Z < 0 || c.X >= childSide || c.Y >= childSide || c.Z >= childSide)
                continue;
            int childCell = CellOf(level - 1, c);
            for (int hb = 0; hb < HeightBins; hb++)
            {
                int bin = facing * HeightBins + hb;
                int at = (childCell * BinsPerCell + bin) * BinWords;
                if (bins[at] == 0)
                    continue;
                int parentBin = ShapesParentBin(bins: bins, at: at, oct: oct, a: a);
                for (int g = 0; g < LookGroups; g++)
                for (int w = 0; w < LookWords; w++)
                    sums[(parentBin * LookGroups + g) * LookWords + w] += 0.25f * looks[LookAt(g, childCell, bin) + w];
            }
        }
        for (int hb = 0; hb < HeightBins; hb++)
        for (int g = 0; g < LookGroups; g++)
        for (int w = 0; w < LookWords; w++)
            unchecked
            {
                looks[LookAt(g, parentCell, facing * HeightBins + hb) + w] += (uint)
                    MathF.Round(sums[(hb * LookGroups + g) * LookWords + w], MidpointRounding.AwayFromZero);
            }
    }

    // The parent third that takes a child bin's shape: where the child's plane crosses the parent's middle line.
    private static int ShapesParentBin(uint[] bins, int at, Vector3 oct, int a)
    {
        float childArea = bins[at];
        Vector3 childNormal = new((int)bins[at + 1], (int)bins[at + 2], (int)bins[at + 3]);
        Vector3 childPlace =
            new Vector3((int)bins[at + 4], (int)bins[at + 5], (int)bins[at + 6]) / (childArea * PlaceScale);
        return RestrictedHeightBin(childNormal, (oct + childPlace) * 0.5f, a);
    }

    // A child's two masks restricted into the parent's quarter of the face at the child's place (ou, ov): each 2 × 2
    // block of child columns sets the parent column's touch bit when any of its touch bits is set, and its center bit
    // when at least two of its center bits are set (volume_restrict.comp, restrictedMask).
    private static uint RestrictedMask(uint childMask, int ou, int ov)
    {
        uint parent = 0;
        for (int b = 0; b < 4; b++)
        {
            int shift = 2 * (b & 1) + 8 * (b >> 1);
            uint bit = 1u << (2 * ou + (b & 1) + 4 * (2 * ov + (b >> 1)));
            if ((childMask >> shift & 0x33u) != 0)
                parent |= bit;
            if (BitOperations.PopCount(childMask >> (16 + shift) & 0x33u) >= 2)
                parent |= bit << 16;
        }
        return parent;
    }

    /// <summary>
    /// The read mask of a plane with the touch mask <paramref name="touch"/> and the center mask
    /// <paramref name="centers"/> (volume.glsl, THE TWO MASKS, planeReadMask): the center columns, and the touched columns
    /// that no center column borders.
    /// </summary>
    public static uint ReadMask(uint touch, uint centers)
    {
        uint across = centers | (centers << 1 & 0xeeeeu) | (centers >> 1 & 0x7777u);
        uint near = (across | across << 4 | across >> 4) & 0xffffu;
        return centers | (touch & ~near);
    }

    /// <summary>
    /// The bins of <paramref name="cell"/> that the reduce pass keeps from <paramref name="bins"/>, in the order of their
    /// plane slots (volume_planes.comp): the 6 bins of largest area, ties to the lower bin, largest first. A plane slot's
    /// look is the look of its bin (THE PLANES' LOOK).
    /// </summary>
    public static int[] KeptBins(uint[] bins, int cell)
    {
        var kept = new List<int>();
        uint taken = 0;
        for (int s = 0; s < PlanesPerCell; s++)
        {
            int best = -1;
            uint bestArea = 0;
            for (int b = 0; b < BinsPerCell; b++)
            {
                uint area = bins[(cell * BinsPerCell + b) * BinWords];
                if ((taken >> b & 1) == 0 && area > bestArea)
                {
                    best = b;
                    bestArea = area;
                }
            }
            if (best < 0)
                break;
            taken |= 1u << best;
            kept.Add(best);
        }
        return [.. kept];
    }

    /// <summary>
    /// The packed planes that the reduce pass keeps from <paramref name="bins"/> (volume_planes.comp): each cell keeps
    /// its 6 bins of largest area, ties to the lower bin, largest first. A kept bin's plane has the normalized summed
    /// normal and passes through the area-weighted mean place, and keeps the bin's flatness, the length of the summed
    /// normal over the area. A cell with more bins of area than planes sets
    /// <see cref="DroppedBinsBit"/>.
    /// </summary>
    public static uint[] Reduce(uint[] bins)
    {
        uint[] planes = new uint[CentersStart + 14024 * 3];
        for (int cell = 0; cell < 14024; cell++)
        {
            uint taken = 0;
            for (int s = 0; s < PlanesPerCell; s++)
            {
                int best = -1;
                uint bestArea = 0;
                for (int b = 0; b < BinsPerCell; b++)
                {
                    uint area = bins[(cell * BinsPerCell + b) * BinWords];
                    if ((taken >> b & 1) == 0 && area > bestArea)
                    {
                        best = b;
                        bestArea = area;
                    }
                }
                if (best < 0)
                    break;
                taken |= 1u << best;
                int at = (cell * BinsPerCell + best) * BinWords;
                Vector3 sums = new((int)bins[at + 1], (int)bins[at + 2], (int)bins[at + 3]);
                (Vector3 local, Vector3 n) = BinPlane(bins, cell, best);
                (uint x, uint y) = Pack(
                    new(
                        Normal: n,
                        Offset: Vector3.Dot(n, local - new Vector3(0.5f)),
                        Facing: best / HeightBins,
                        Mask: bins[at + 7] & 0xffffu,
                        Block: ReadBlock(
                            bins: bins,
                            cell: cell,
                            bin: best,
                            flatness: sums.Length() / (bestArea * NormalScale)
                        )
                    )
                );
                planes[2 * (cell * PlanesPerCell + s)] = x;
                planes[2 * (cell * PlanesPerCell + s) + 1] = y;
                planes[CentersStart + 3 * cell + s / 2] |= bins[at + 7] >> 16 << (16 * (s & 1));
            }
            if (
                Enumerable.Range(0, BinsPerCell).Count(b => bins[(cell * BinsPerCell + b) * BinWords] != 0)
                > PlanesPerCell
            )
                planes[2 * cell * PlanesPerCell] |= DroppedBinsBit;
        }
        return planes;
    }

    /// <summary>
    /// Whether the segment from <paramref name="a"/> to <paramref name="b"/>, in cells of <paramref name="level"/> from
    /// its low corner, crosses a plane of a cell that it touches, inside that cell's box grown by
    /// <see cref="SeamMargin"/>, at a set column of the plane's mask (<see cref="Holds"/>; volume.glsl,
    /// planeSegmentBlocked). Where the segment crosses an edge or a corner of cells, it also touches the cells that share
    /// that edge or corner, and where it ends on a border of a cell with planes, the cells that share that border.
    /// </summary>
    public static bool Blocked(uint[] planes, int level, Vector3 a, Vector3 b) =>
        Walk(planes: planes, level: level, a: a, b: b, soft: false) == 0;

    /// <summary>
    /// The share of the segment from <paramref name="a"/> to <paramref name="b"/> that passes the planes: the product of
    /// <see cref="Transmission"/> over the planes that it crosses, on the cells of <see cref="Blocked"/> (volume.glsl,
    /// planeSegmentTransmission).
    /// </summary>
    public static float SegmentTransmission(uint[] planes, int level, Vector3 a, Vector3 b) =>
        Walk(planes: planes, level: level, a: a, b: b, soft: true);

    /// <summary>
    /// The plane that blocks the segment from <paramref name="a"/> to <paramref name="b"/> first in the order of the walk
    /// of <see cref="Blocked"/>, or null when the segment passes (volume.glsl, the hit of planeSegmentBlocked): its cell
    /// in cells of <paramref name="level"/>, its slot, and the cosine between its normal and the segment's direction,
    /// below 0 where the plane faces <paramref name="a"/>.
    /// </summary>
    public static ((int X, int Y, int Z) Cell, int Slot, float Cosine)? FirstHit(
        uint[] planes,
        int level,
        Vector3 a,
        Vector3 b
    )
    {
        var hit = new Hit();
        return Walk(planes: planes, level: level, a: a, b: b, soft: false, hit: hit) == 0 && hit.Slot >= 0
            ? (hit.Cell, hit.Slot, hit.Den / (b - a).Length())
            : null;
    }

    // The plane that blocked a binary walk: its cell, its slot and the dot product of its normal with the segment.
    private sealed class Hit
    {
        public (int X, int Y, int Z) Cell;
        public int Slot = -1;
        public float Den;
    }

    /// <summary>
    /// The cover of a plane's mask at (<paramref name="u"/>, <paramref name="v"/>), in cells on the mask's two axes: the
    /// bilinear field of the 4 × 4 bits as samples at the column centers, with the place clamped to the outermost
    /// centers, so that a surface that goes on into the next cell stays covered to the cell's face (volume.glsl,
    /// planeMaskCover).
    /// </summary>
    public static float Cover(uint mask, float u, float v)
    {
        float su = Math.Clamp(u * 4 - 0.5f, 0, 3);
        float sv = Math.Clamp(v * 4 - 0.5f, 0, 3);
        int iu = Math.Min((int)su, 2);
        int iv = Math.Min((int)sv, 2);
        float tu = su - iu;
        float tv = sv - iv;
        int at = iu + 4 * iv;
        float Bit(int k) => (mask >> (at + k)) & 1;
        float low = Bit(0) + tu * (Bit(1) - Bit(0));
        float high = Bit(4) + tu * (Bit(5) - Bit(4));
        return low + tv * (high - low);
    }

    /// <summary>
    /// Whether the column of <paramref name="mask"/> that holds (<paramref name="u"/>, <paramref name="v"/>) is set: the
    /// test of the binary walks (volume.glsl, planeMaskHolds).
    /// </summary>
    public static bool Holds(uint mask, float u, float v)
    {
        int mu = Math.Clamp((int)MathF.Floor(u * 4), 0, 3);
        int mv = Math.Clamp((int)MathF.Floor(v * 4), 0, 3);
        return (mask >> (mu + 4 * mv) & 1) != 0;
    }

    /// <summary>
    /// Whether the reader's line through a plane with <paramref name="mask"/> at (<paramref name="u"/>,
    /// <paramref name="v"/>) lies inside the contour of the plane's shadow: where its <see cref="Cover"/> is at least
    /// <see cref="CoverEdge"/>, where <see cref="Transmission"/> is below a tenth.
    /// </summary>
    public static bool Covers(uint mask, float u, float v) => Cover(mask, u, v) >= CoverEdge;

    /// <summary>
    /// The share of a line that passes a plane with <paramref name="mask"/> where it crosses it at (<paramref name="u"/>,
    /// <paramref name="v"/>): 1 up to the cover <see cref="TouchEdge"/>, 0 from <see cref="CoverEdge"/> plus
    /// <see cref="CoverBand"/>, and a smoothstep between them.
    /// </summary>
    public static float Transmission(uint mask, float u, float v)
    {
        float t = Math.Clamp((Cover(mask, u, v) - TouchEdge) / (CoverEdge + CoverBand - TouchEdge), 0, 1);
        return 1 - t * t * (3 - 2 * t);
    }

    /// <summary>The cover of a plane's read mask from which the read blocks a line (volume.glsl, ReadCoverEdge).</summary>
    public const float CoverEdge = 0.46875f;

    /// <summary>How far past <see cref="CoverEdge"/> the cover reaches where <see cref="Transmission"/> reaches 0.</summary>
    public const float CoverBand = 0.05f;

    /// <summary>The cover of a plane's touch mask from which the field point moves off the plane (volume.glsl, TouchCoverEdge).</summary>
    public const float TouchEdge = 0.25f;

    /// <summary>How far the field point moves off a plane, in cells (volume.glsl, FieldPointClearance).</summary>
    public const float FieldPointClearance = 0.125f;

    /// <summary>
    /// The field point of the cell <paramref name="cell"/> from the planes that the GPU or <see cref="Reduce"/> wrote, as
    /// its offset from the cell's center in cells (volume.glsl, THE FIELD POINT; volume_planes.comp, fieldPointOffset).
    /// </summary>
    public static Vector3 FieldPointOffset(uint[] planes, int cell) => FieldPointOffset(PlanesOf(planes, cell));

    /// <summary>
    /// The field point of a cell with <paramref name="planes"/> in its slot order, as its offset from the cell's center
    /// in cells: the plane nearest the point moves it first, the earlier slot at a tie, and each plane moves it once. A
    /// plane that moved it before and faces against the move keeps it at least as far in front of itself as of the moving
    /// plane, so in a gap narrower than two clearances the point stands in the middle.
    /// </summary>
    public static Vector3 FieldPointOffset(Plane[] planes)
    {
        Vector3 point = Vector3.Zero;
        bool[] moved = new bool[planes.Length];
        for (int move = 0; move < planes.Length; move++)
        {
            int nearest = -1;
            float nearestHeight = FieldPointClearance;
            for (int s = 0; s < planes.Length; s++)
            {
                Plane p = planes[s];
                float height = Vector3.Dot(p.Normal, point) - p.Offset;
                if (moved[s] || MathF.Abs(height) >= MathF.Abs(nearestHeight))
                    continue;
                int axis = p.Facing / 2;
                Vector3 at = point + new Vector3(0.5f);
                if (Cover(p.Mask, Axis(at, (axis + 1) % 3), Axis(at, (axis + 2) % 3)) < TouchEdge)
                    continue;
                nearest = s;
                nearestHeight = height;
            }
            if (nearest < 0)
                break;
            Vector3 normal = planes[nearest].Normal;
            float distance = FieldPointClearance - nearestHeight;
            for (int s = 0; s < planes.Length; s++)
            {
                float facing = Vector3.Dot(planes[s].Normal, normal);
                if (!moved[s] || facing >= 0)
                    continue;
                float height = Vector3.Dot(planes[s].Normal, point) - planes[s].Offset;
                distance = MathF.Min(distance, (height - nearestHeight) / (1 - facing));
            }
            moved[nearest] = true;
            point += MathF.Max(distance, 0) * normal;
        }
        return point;
    }

    /// <summary>
    /// How far a plane's slab in the read reaches to each side of the plane along its normal, in cells (volume.glsl,
    /// PlaneSlab): a soft walk blocks at a plane by the part of the slab's thickness that its segment crosses.
    /// </summary>
    public const float Slab = 1f / 16;

    // The walk of Blocked and SegmentTransmission: the product of the planes' transmissions, binary when `soft` is false.
    private static float Walk(uint[] planes, int level, Vector3 a, Vector3 b, bool soft, Hit? hit = null)
    {
        Vector3 w = b - a;
        float length = w.Length();
        if (length < 1e-6f)
            return 1;
        int side = SideOf(level);
        float t0 = 0;
        float t1 = 1;
        for (int k = 0; k < 3; k++)
        {
            float wk = Axis(w, k);
            float ak = Axis(a, k);
            if (MathF.Abs(wk) > 1e-9f)
            {
                float ta = (0 - ak) / wk;
                float tb = (side - ak) / wk;
                t0 = MathF.Max(t0, MathF.Min(ta, tb));
                t1 = MathF.Min(t1, MathF.Max(ta, tb));
            }
            else if (ak < 0 || ak > side)
                return 1;
        }
        if (t0 >= t1)
            return 1;
        Vector3 start = a + w * (t0 + 1e-6f);
        int[] c = new int[3];
        int[] step = new int[3];
        float[] tDelta = new float[3];
        float[] tMax = new float[3];
        for (int k = 0; k < 3; k++)
        {
            float wk = Axis(w, k);
            c[k] = Math.Clamp((int)MathF.Floor(Axis(start, k)), 0, side - 1);
            step[k] = wk > 0 ? 1 : -1;
            tDelta[k] = MathF.Abs(wk) > 1e-9f ? MathF.Abs(1 / wk) : 1e30f;
            tMax[k] = MathF.Abs(wk) > 1e-9f ? (c[k] + (wk > 0 ? 1 : 0) - Axis(a, k)) / wk : 1e30f;
        }
        float margin = SeamMargin / length;
        float tIn = t0;
        float transmission = 1;
        for (int n = 0; n < 4 * 3 * side; n++)
        {
            float tOut = MathF.Min(MathF.Min(tMax[0], tMax[1]), MathF.Min(tMax[2], t1));
            transmission *= CellTransmission(
                planes: planes,
                level: level,
                c: (c[0], c[1], c[2]),
                a: a,
                w: w,
                tFrom: tIn - margin,
                tTo: tOut + margin,
                soft: soft,
                hit: hit
            );
            if (transmission == 0)
                return 0;
            bool ends = tOut >= t1;
            if (ends && (soft || PlanesOf(planes, CellOf(level, (c[0], c[1], c[2]))).Length == 0))
                return transmission;
            int moving = 0;
            int[] next = [.. c];
            for (int k = 0; k < 3; k++)
                if (tMax[k] <= tOut + 1e-6f)
                {
                    moving |= 1 << k;
                    next[k] += step[k];
                }
            if (ends && !Within((next[0], next[1], next[2]), side))
                return transmission;
            for (int subset = ends ? moving : (moving - 1) & moving; subset != 0; subset = (subset - 1) & moving)
            {
                (int X, int Y, int Z) side3 = (
                    c[0] + ((subset & 1) != 0 ? step[0] : 0),
                    c[1] + ((subset & 2) != 0 ? step[1] : 0),
                    c[2] + ((subset & 4) != 0 ? step[2] : 0)
                );
                if (!Within(side3, side))
                    continue;
                transmission *= CellTransmission(
                    planes: planes,
                    level: level,
                    c: side3,
                    a: a,
                    w: w,
                    tFrom: tOut - margin,
                    tTo: tOut + margin,
                    soft: soft,
                    hit: hit
                );
                if (transmission == 0)
                    return 0;
            }
            if (ends)
                return transmission;
            for (int k = 0; k < 3; k++)
                if ((moving >> k & 1) != 0)
                {
                    c[k] += step[k];
                    tMax[k] += tDelta[k];
                }
            if (!Within((c[0], c[1], c[2]), side))
                return transmission;
            tIn = tOut;
        }
        return 0;
    }

    private static bool Within((int X, int Y, int Z) c, int side) =>
        c.X >= 0 && c.Y >= 0 && c.Z >= 0 && c.X < side && c.Y < side && c.Z < side;

    private static float CellTransmission(
        uint[] planes,
        int level,
        (int X, int Y, int Z) c,
        Vector3 a,
        Vector3 w,
        float tFrom,
        float tTo,
        bool soft,
        Hit? hit
    )
    {
        Vector3 cell = new(c.X, c.Y, c.Z);
        float transmission = 1;
        foreach ((int slot, Plane p) in SlotsOf(planes, CellOf(level, c)))
        {
            float den = Vector3.Dot(p.Normal, w);
            if (MathF.Abs(den) < 1e-9f)
                continue;
            float t = (p.Offset - Vector3.Dot(p.Normal, a - cell - new Vector3(0.5f))) / den;
            // The read's slab behind the plane: the span of t over which the segment crosses the plane or starts in
            // the slab, the part of the slab between the segment's start and its far side, and the segment's point
            // nearest the plane (volume.glsl, THE SLAB).
            float slab = soft ? Slab / MathF.Abs(den) : 0;
            float behindFrom = den < 0 ? t : t - slab;
            float behindTo = den < 0 ? t + slab : t;
            float crossedFrom = MathF.Max(MathF.Max(tFrom, 0), behindFrom);
            float crossedTo = MathF.Min(MathF.Min(tTo, 1), behindTo);
            if (t > 1 || crossedFrom > crossedTo)
                continue;
            float crossed = soft ? MathF.Min(behindTo / slab, 1) : 1;
            t = Math.Clamp(t, crossedFrom, crossedTo);
            Vector3 x = a + w * t - cell;
            if (
                MathF.Min(x.X, MathF.Min(x.Y, x.Z)) < -SeamMargin
                || MathF.Max(x.X, MathF.Max(x.Y, x.Z)) > 1 + SeamMargin
            )
                continue;
            int axis = p.Facing / 2;
            float u = Axis(x, (axis + 1) % 3);
            float v = Axis(x, (axis + 2) % 3);
            if (!soft && Holds(p.Mask, u, v))
            {
                if (hit != null)
                    (hit.Cell, hit.Slot, hit.Den) = (c, slot, den);
                return 0;
            }
            if (soft)
                transmission *=
                    1 - p.Block * crossed * (1 - Transmission(ReadMask(touch: p.Mask, centers: p.Centers), u, v));
            if (transmission == 0)
                return 0;
        }
        return transmission;
    }
}
