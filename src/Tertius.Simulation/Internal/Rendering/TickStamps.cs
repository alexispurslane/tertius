namespace Tertius.Simulation;

/// <summary>
/// The generations that wrote the two remembered values of one item of the render snapshot builder's memory: the latest
/// value, and the older value before it. A generation counts the ticks that had a build, so all the builds of one tick
/// have one generation (#107). The default, two zeros, is an item with no remembered value.
/// </summary>
/// <remarks>
/// The rule of a write at generation g, which the owner of the two values follows:
/// <list type="bullet">
/// <item>The latest value has the stamp g: this is another build of the same tick. Nothing shifts, the latest value
/// takes the current value, and the older value stays.</item>
/// <item>The latest value has an older stamp: the memory shifts. The older value takes the latest value, and the latest
/// takes the current value.</item>
/// </list>
/// After the write, the older value is the item's previous value when its stamp is g − 1: the value at the build of the
/// tick before. Invariants, checked by <see cref="Holds"/>: no stamp is above the generation, and the older stamp is
/// below the latest stamp, or both are 0.
/// </remarks>
internal struct TickStamps
{
    /// <summary>The generation that wrote the latest value, or 0 for none.</summary>
    public long Latest;

    /// <summary>The generation that wrote the older value, or 0 for none.</summary>
    public long Older;

    /// <summary>
    /// Records a write at <paramref name="generation"/>, 1 or more and at least <see cref="Latest"/>. True when the memory
    /// shifts, so that its owner must move the latest value into the older one before it writes the current value.
    /// </summary>
    public bool Write(long generation)
    {
        Contract.Requires(generation >= 1 && generation >= Latest);
        if (Latest == generation)
            return false;
        Older = Latest;
        Latest = generation;
        return true;
    }

    /// <summary>
    /// True when the older value is the item's value at the generation before <paramref name="generation"/>, the
    /// generation of the last write.
    /// </summary>
    public readonly bool HasPrevious(long generation) => Older != 0 && Older == generation - 1;

    /// <summary>The invariants of the remarks, for the generation <paramref name="generation"/> of the latest build.</summary>
    public readonly bool Holds(long generation) =>
        Latest <= generation && Older >= 0 && (Latest == 0 ? Older == 0 : Older < Latest);
}
