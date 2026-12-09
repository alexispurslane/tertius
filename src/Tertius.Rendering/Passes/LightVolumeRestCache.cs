using System.Numerics;
using System.Runtime.Intrinsics;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// THE REST CACHE (#151; volume_rest_cache.glsl; wiki light-volume-walls, "Rest cache of the capture"): the light volume's
/// capture of the surfaces at rest, kept from frame to frame, so that a frame captures only the movers and the cells that
/// the cache does not give. A slot holds the weight-1 capture of one lattice cell: the words that the capture writes into
/// the cell when no finer grid exists. A cell's slot is its cell from the anchor modulo the level's side along each axis,
/// so a grid holds each slot once, and a grid step reuses the slots of the cells that leave.
/// </summary>
/// <remarks>
/// <para>
/// The cache decides which slots a frame clears and captures again (the dirty slots), from three causes, in
/// <see cref="Mark"/>: a new lattice (the first frame, a new home, an anchor that started over or stepped), the cells that
/// a grid entered (the grid's box less the box that the cache holds), and the surfaces at rest whose inputs changed. The
/// ledger records the inputs of each surface at rest that the last update captured: its mesh, material, flags, light, rows
/// from the anchor, scale and radius, which name every word that its samples write. A surface whose inputs changed, came
/// or went marks its old and its new box of cells. The inputs hold everything that a sample reads, because meshes,
/// materials and textures never change after their upload.
/// </para>
/// <para>The invariants, which <see cref="AssertInvariants"/> checks on demand:</para>
/// <list type="number">
/// <item>Each slot holds, word for word, the weight-1 capture of the surfaces at rest of the last update, and the same
/// occupancy.</item>
/// <item>A slot whose occupancy is 0 holds only words of 0.</item>
/// <item>Each level's held box is the grid's box of the last update.</item>
/// </list>
/// </remarks>
internal sealed unsafe class LightVolumeRestCache : IDisposable
{
    private const int Levels = 3;
    private const int CellCount = 14024;

    /// <summary>
    /// The bytes of a slot: six faces' records of 48 bytes, their place words of 96 bytes, 18 bins of 32 and the 18 bins'
    /// looks of the group at rest, 28 bytes each (volume.glsl, THE PLANES' LOOK).
    /// </summary>
    private const ulong SlotBytes = 1944;

    /// <summary>Where the slots' place words start, after every slot's faces' records.</summary>
    internal const ulong PlacesOffset = CellCount * 6UL * 48;

    /// <summary>Where the slots' bins start, after every slot's place words.</summary>
    internal const ulong BinsOffset = PlacesOffset + CellCount * 6UL * 96;

    /// <summary>
    /// Where the slots' looks of the group at rest start, after every slot's bins, in the layout of the volume's looks of
    /// that group: the rest capture takes no mover.
    /// </summary>
    internal const ulong LooksOffset = BinsOffset + CellCount * 18UL * 32;

    /// <summary>Where the slots' occupancy words start, after every slot's looks.</summary>
    internal const ulong OccupancyOffset = CellCount * SlotBytes;

    /// <summary>Where the dirty bits start, after the occupancy words.</summary>
    private const ulong DirtyOffset = OccupancyOffset + CellCount * 4UL;

    private const int DirtyWords = (CellCount + 31) / 32;

    /// <summary>The size of the cache's buffer: 27,320,508 bytes (26.05 MiB).</summary>
    internal const ulong Bytes = DirtyOffset + DirtyWords * 4UL;

    private readonly VulkanDevice device;
    private readonly DeviceAllocator allocator;
    private readonly float reach;
    private readonly uint[] dirty = new uint[DirtyWords];
    private readonly GpuGridCells[] held = new GpuGridCells[Levels];
    private readonly CellBox[] dirtyBoxes = new CellBox[Levels];
    private Dictionary<RestKey, int> ledger = [];
    private Dictionary<RestKey, int> next = [];
    private bool holds;

    /// <summary>
    /// Makes the cache for a capture whose samples reach <paramref name="reach"/> of a cell's width past a surface's
    /// bounding sphere (LightVolumePass.CaptureReach).
    /// </summary>
    public LightVolumeRestCache(VulkanDevice device, DeviceAllocator allocator, float reach)
    {
        this.device = device;
        this.allocator = allocator;
        this.reach = reach;
        Buffer = Create("light volume rest cache");
    }

    /// <summary>The cache's buffer, which the capture and the cache's passes reach through its device address.</summary>
    public GpuBuffer Buffer { get; }

    /// <summary>
    /// A buffer of the cache's layout that the invariant check fills with a fresh capture of every slot
    /// (<see cref="AssertInvariants"/>), made on its first use.
    /// </summary>
    public GpuBuffer? Scratch { get; private set; }

    /// <summary>The slots that the last <see cref="Mark"/> marked dirty.</summary>
    public int UpdatedSlots { get; private set; }

    /// <summary>
    /// The cells of <paramref name="level"/> whose slots the last <see cref="Mark"/> marked dirty, as the least box that
    /// holds them, in the level's cells from the anchor. Empty when none is.
    /// </summary>
    public CellBox DirtyBoxOf(int level) => dirtyBoxes[level];

    /// <summary>
    /// Forgets everything that the cache holds, so that the next <see cref="Mark"/> marks every slot: the light volume
    /// calls it for a frame that does not use the cache.
    /// </summary>
    public void Forget()
    {
        holds = false;
        ledger.Clear();
    }

    /// <summary>
    /// Marks the slots that this frame clears and captures again, and returns their count. <paramref name="cells"/> are the
    /// grids of the frame. <paramref name="renamed"/> says that the anchor started over or stepped, so every lattice cell
    /// has a new name and the rows of every surface changed. <paramref name="atRest"/> are the inputs of the frame's
    /// captured surfaces at rest.
    /// </summary>
    public int Mark(ReadOnlySpan<GpuGridCells> cells, bool renamed, ReadOnlySpan<RestKey> atRest)
    {
        Array.Clear(dirty);
        for (int level = 0; level < Levels; level++)
            dirtyBoxes[level] = CellBox.Empty;

        next.Clear();
        foreach (RestKey key in atRest)
            next[key] = next.GetValueOrDefault(key) + 1;

        if (!holds || renamed)
            for (int level = 0; level < Levels; level++)
                MarkCells(level, cells[level], GridBoxOf(level, cells[level]));
        else
        {
            for (int level = 0; level < Levels; level++)
                MarkEntered(level, cells[level], GridBoxOf(level, held[level]));
            foreach ((RestKey key, int count) in ledger)
                if (next.GetValueOrDefault(key) != count)
                    MarkSurface(key, cells);
            foreach ((RestKey key, int count) in next)
                if (ledger.GetValueOrDefault(key) != count)
                    MarkSurface(key, cells);
        }

        (ledger, next) = (next, ledger);
        cells.CopyTo(held);
        holds = true;
        int updated = 0;
        foreach (uint word in dirty)
            updated += BitOperations.PopCount(word);
        UpdatedSlots = updated;
        return updated;
    }

    /// <summary>
    /// The box of cells of <paramref name="level"/> that a surface at <paramref name="fromAnchor"/>, of
    /// <paramref name="radius"/>, can write into: its bounding sphere and the reach of its samples past it
    /// (<paramref name="reach"/>, a share of the cell width), from the anchor.
    /// </summary>
    public static CellBox SurfaceBoxOf(int level, Vector3 fromAnchor, float radius, float reach)
    {
        float width = WidthOf(level);
        float grow = radius + reach * width;
        Vector3 low = (fromAnchor - new Vector3(grow)) / width;
        Vector3 high = (fromAnchor + new Vector3(grow)) / width;
        return new(
            X0: (int)MathF.Floor(low.X),
            Y0: (int)MathF.Floor(low.Y),
            Z0: (int)MathF.Floor(low.Z),
            X1: (int)MathF.Floor(high.X),
            Y1: (int)MathF.Floor(high.Y),
            Z1: (int)MathF.Floor(high.Z)
        );
    }

    /// <summary>The box of a level's grid, in its cells from the anchor.</summary>
    public static CellBox GridBoxOf(int level, GpuGridCells cells)
    {
        int last = SideOf(level) - 1;
        return new(X0: cells.X, Y0: cells.Y, Z0: cells.Z, X1: cells.X + last, Y1: cells.Y + last, Z1: cells.Z + last);
    }

    /// <summary>
    /// Records the upload of the dirty bits when the last <see cref="Mark"/> marked any slot, and returns whether it did.
    /// The light volume then clears the dirty slots (volume_cache_clear.comp) and captures them again.
    /// </summary>
    public bool RecordDirtyUpload(FrameContext context)
    {
        if (UpdatedSlots == 0)
            return false;
        context.Barriers.Buffer(Buffer, BufferUse.TransferDestination);
        context.Barriers.Flush(context.Vk, context.CommandBuffer);
        fixed (uint* bits = dirty)
            context.Vk.CmdUpdateBuffer(
                commandBuffer: context.CommandBuffer,
                dstBuffer: Buffer.Handle,
                dstOffset: DirtyOffset,
                dataSize: DirtyWords * 4,
                pData: bits
            );
        return true;
    }

    /// <summary>
    /// Records the clear of the scratch buffer for the invariant check, and returns the buffer: every word of 0 and every
    /// slot dirty, so that a rest capture into it fills every slot afresh.
    /// </summary>
    public GpuBuffer RecordScratchClear(FrameContext context)
    {
        GpuBuffer scratch = Scratch ??= Create("light volume rest cache check");
        context.Barriers.Buffer(scratch, BufferUse.TransferDestination);
        context.Barriers.Flush(context.Vk, context.CommandBuffer);
        context.Vk.CmdFillBuffer(
            commandBuffer: context.CommandBuffer,
            dstBuffer: scratch.Handle,
            dstOffset: 0,
            size: DirtyOffset,
            data: 0
        );
        context.Vk.CmdFillBuffer(
            commandBuffer: context.CommandBuffer,
            dstBuffer: scratch.Handle,
            dstOffset: DirtyOffset,
            size: DirtyWords * 4,
            data: uint.MaxValue
        );
        return scratch;
    }

    /// <summary>
    /// Checks every invariant (the remarks) against the words of the cache, <paramref name="words"/>, and of the scratch
    /// buffer that the last frame filled with a fresh capture, <paramref name="fresh"/>, both from the first slot to the
    /// dirty bits, and the grids of the last frame, <paramref name="cells"/>. Throws a <see cref="ContractException"/> at
    /// the first that fails.
    /// </summary>
    public void AssertInvariants(uint[] words, uint[] fresh, ReadOnlySpan<GpuGridCells> cells)
    {
        Contract.Assert(holds, "the cache holds the grids of the last frame");
        for (int level = 0; level < Levels; level++)
            Contract.Assert(
                held[level].X == cells[level].X && held[level].Y == cells[level].Y && held[level].Z == cells[level].Z,
                $"the held box of level {level} is the grid's box of the last update"
            );
        for (int word = 0; word < words.Length; word++)
            Contract.Assert(
                words[word] == fresh[word],
                $"word {word} of the cache equals a fresh weight-1 capture: {words[word]} against {fresh[word]}"
            );
        int occupancy = (int)(OccupancyOffset / 4);
        for (int slot = 0; slot < CellCount; slot++)
        {
            if (words[occupancy + slot] != 0)
                continue;
            Contract.Assert(SlotIsZero(words, slot), $"slot {slot} is empty, so its words are 0");
        }
    }

    /// <summary>The words from the first slot to the dirty bits, which <see cref="AssertInvariants"/> compares.</summary>
    public static ulong CheckedBytes => DirtyOffset;

    public void Dispose()
    {
        Buffer.Dispose();
        Scratch?.Dispose();
    }

    private static bool SlotIsZero(uint[] words, int slot)
    {
        static bool Zero(uint[] words, ulong first, int count) =>
            words.AsSpan((int)(first / 4), count).IndexOfAnyExcept(0u) < 0;
        return Zero(words, (ulong)slot * 6 * 48, 72)
            && Zero(words, PlacesOffset + (ulong)slot * 6 * 96, 144)
            && Zero(words, BinsOffset + (ulong)slot * 18 * 32, 144)
            && Zero(words, LooksOffset + (ulong)slot * 18 * 28, 126);
    }

    private GpuBuffer Create(string name) =>
        GpuBuffer.Create(
            device: device,
            allocator: allocator,
            size: Bytes,
            usage: BufferUsageFlags.StorageBufferBit
                | BufferUsageFlags.ShaderDeviceAddressBit
                | BufferUsageFlags.TransferDstBit
                | BufferUsageFlags.TransferSrcBit,
            memoryUsage: MemoryUsage.GpuOnly,
            name: name
        );

    // Marks the cells of the grid at `cells` that lie outside `heldBox`, the box that the cache held: the slabs that a
    // grid step entered.
    private void MarkEntered(int level, GpuGridCells cells, CellBox heldBox)
    {
        CellBox grid = GridBoxOf(level, cells);
        if (grid == heldBox)
            return;
        for (int z = grid.Z0; z <= grid.Z1; z++)
        for (int y = grid.Y0; y <= grid.Y1; y++)
        for (int x = grid.X0; x <= grid.X1; x++)
            if (!heldBox.Holds(x, y, z))
                MarkCell(level: level, x: x, y: y, z: z);
    }

    // Marks the cells of `box` that lie in the grid at `cells`.
    private void MarkCells(int level, GpuGridCells cells, CellBox box)
    {
        CellBox inGrid = box.Within(GridBoxOf(level, cells));
        for (int z = inGrid.Z0; z <= inGrid.Z1; z++)
        for (int y = inGrid.Y0; y <= inGrid.Y1; y++)
        for (int x = inGrid.X0; x <= inGrid.X1; x++)
            MarkCell(level: level, x: x, y: y, z: z);
    }

    // Marks the cells that a surface at rest can write into, on every level.
    private void MarkSurface(in RestKey key, ReadOnlySpan<GpuGridCells> cells)
    {
        for (int level = 0; level < Levels; level++)
            MarkCells(
                level,
                cells[level],
                SurfaceBoxOf(level: level, fromAnchor: key.FromAnchor, radius: key.RadiusOf, reach: reach)
            );
    }

    private void MarkCell(int level, int x, int y, int z)
    {
        int side = SideOf(level);
        int slot = FirstCellOf(level) + SlotAlong(x, side) + side * (SlotAlong(y, side) + side * SlotAlong(z, side));
        dirty[slot >> 5] |= 1u << (slot & 31);
        dirtyBoxes[level] = dirtyBoxes[level].Including(x, y, z);
    }

    // A cell's slot along one axis: the cell modulo the side, as volume_rest_cache.glsl's slotOf gives it.
    private static int SlotAlong(int cell, int side) => (cell % side + side) % side;

    private static int SideOf(int level) => level == Levels - 1 ? 18 : 16;

    private static int FirstCellOf(int level) =>
        level switch
        {
            0 => 0,
            1 => 4096,
            _ => 8192,
        };

    private static float WidthOf(int level) => 0.25f * (1 << level);
}

/// <summary>
/// The inputs of a surface at rest that its capture reads (THE REST CACHE, the ledger): its mesh, material, flags (the
/// instance's facts of GpuCaptureJob.Flags), whether it holds a light, its model rows from the anchor, its scale and its
/// radius. The floats are kept as their bits, so two keys are equal only when the capture reads equal words from them,
/// and two surfaces with equal keys write equal words.
/// </summary>
internal readonly record struct RestKey(
    int Mesh,
    uint Material,
    uint Flags,
    uint HoldsLight,
    Vector128<int> Row0,
    Vector128<int> Row1,
    Vector128<int> Row2,
    Vector128<int> Scale,
    int Radius
)
{
    /// <summary>The key of the surface that <paramref name="job"/> captures, before it names a level or triangles.</summary>
    public static RestKey Of(in GpuCaptureJob job, int mesh, Vector3 scale, float radius) =>
        new(
            Mesh: mesh,
            Material: job.Material,
            Flags: job.Flags,
            HoldsLight: job.HoldsLight,
            Row0: job.Row0.AsVector128().AsInt32(),
            Row1: job.Row1.AsVector128().AsInt32(),
            Row2: job.Row2.AsVector128().AsInt32(),
            Scale: new Vector4(scale, 0f).AsVector128().AsInt32(),
            Radius: BitConverter.SingleToInt32Bits(radius)
        );

    /// <summary>The surface's place from the anchor: the rows' translation.</summary>
    public Vector3 FromAnchor =>
        new(Row0.AsSingle().GetElement(3), Row1.AsSingle().GetElement(3), Row2.AsSingle().GetElement(3));

    /// <summary>The surface's radius in meters.</summary>
    public float RadiusOf => BitConverter.Int32BitsToSingle(Radius);
}

/// <summary>A box of cells of one level, from (X0, Y0, Z0) to (X1, Y1, Z1) inclusive, in the level's cells from the anchor.</summary>
internal readonly record struct CellBox(int X0, int Y0, int Z0, int X1, int Y1, int Z1)
{
    /// <summary>The box that holds no cell.</summary>
    public static CellBox Empty => new(X0: 0, Y0: 0, Z0: 0, X1: -1, Y1: -1, Z1: -1);

    public bool IsEmpty => X1 < X0 || Y1 < Y0 || Z1 < Z0;

    public bool Holds(int x, int y, int z) => x >= X0 && x <= X1 && y >= Y0 && y <= Y1 && z >= Z0 && z <= Z1;

    /// <summary>Whether this box holds a cell and lies wholly inside <paramref name="other"/>.</summary>
    public bool LiesIn(CellBox other) =>
        !IsEmpty
        && X0 >= other.X0
        && Y0 >= other.Y0
        && Z0 >= other.Z0
        && X1 <= other.X1
        && Y1 <= other.Y1
        && Z1 <= other.Z1;

    /// <summary>The part of this box inside <paramref name="other"/>.</summary>
    public CellBox Within(CellBox other) =>
        new(
            X0: Math.Max(X0, other.X0),
            Y0: Math.Max(Y0, other.Y0),
            Z0: Math.Max(Z0, other.Z0),
            X1: Math.Min(X1, other.X1),
            Y1: Math.Min(Y1, other.Y1),
            Z1: Math.Min(Z1, other.Z1)
        );

    /// <summary>The least box that holds this box and the cell (x, y, z).</summary>
    public CellBox Including(int x, int y, int z) =>
        IsEmpty
            ? new(X0: x, Y0: y, Z0: z, X1: x, Y1: y, Z1: z)
            : new(
                X0: Math.Min(X0, x),
                Y0: Math.Min(Y0, y),
                Z0: Math.Min(Z0, z),
                X1: Math.Max(X1, x),
                Y1: Math.Max(Y1, y),
                Z1: Math.Max(Z1, z)
            );
}
