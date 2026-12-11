using System.Diagnostics;

namespace Tertius.Rendering;

/// <summary>
/// The slots of the windows' maps of the outside (window_light.glsl): each window that a frame gathers holds one slot while
/// it stays among the gathered windows, so that its map gathers over the frames. A window that takes a slot gets it new,
/// and its map starts over there.
/// </summary>
/// <remarks>
/// Invariants, which <see cref="CheckInvariants"/> checks:
/// <list type="number">
/// <item>A slot is taken exactly when one window holds it.</item>
/// <item>No two windows hold the same slot.</item>
/// </list>
/// </remarks>
internal sealed class WindowSlots(int count)
{
    private readonly Dictionary<Entity, int> slotOf = [];
    private readonly bool[] taken = new bool[count];
    private readonly List<Entity> left = [];

    /// <summary>How many windows hold a slot.</summary>
    public int Held => slotOf.Count;

    /// <summary>Frees the slots of the windows that are not in <paramref name="kept"/>.</summary>
    public void Keep(HashSet<Entity> kept)
    {
        left.Clear();
        foreach (Entity window in slotOf.Keys)
            if (!kept.Contains(window))
                left.Add(window);
        foreach (Entity window in left)
        {
            taken[slotOf[window]] = false;
            slotOf.Remove(window);
        }
    }

    /// <summary>
    /// The slot of <paramref name="window"/>, and whether it is new: a window without a slot takes the first free one.
    /// Needs a free slot for a window without one.
    /// </summary>
    public (int Slot, bool Fresh) SlotOf(Entity window)
    {
        if (slotOf.TryGetValue(window, out int slot))
            return (slot, false);
        slot = Array.IndexOf(taken, false);
        Debug.Assert(slot >= 0, "a window takes a slot only while one is free");
        taken[slot] = true;
        slotOf[window] = slot;
        return (slot, true);
    }

    /// <summary>Throws when an invariant of the class does not hold. A failure is a bug.</summary>
    public void CheckInvariants()
    {
        if (taken.Count(isTaken => isTaken) != slotOf.Count)
            throw new InvalidOperationException("The taken slots and the windows that hold a slot differ in number.");
        if (slotOf.Values.Distinct().Count() != slotOf.Count)
            throw new InvalidOperationException("Two windows hold the same slot.");
        if (slotOf.Values.Any(slot => !taken[slot]))
            throw new InvalidOperationException("A window holds a slot that is not taken.");
    }
}
