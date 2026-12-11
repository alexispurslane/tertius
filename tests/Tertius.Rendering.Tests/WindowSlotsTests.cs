namespace Tertius.Rendering.Tests;

/// <summary>The slots of the windows' maps (<see cref="WindowSlots"/>), which keep a window's map over the frames.</summary>
public sealed class WindowSlotsTests
{
    private static readonly Entity A = new(Index: 1, Generation: 0),
        B = new(Index: 2, Generation: 0),
        C = new(Index: 3, Generation: 0);

    [Fact]
    public void AWindowKeepsItsSlotWhileItStaysAndItsSlotIsNewOnlyAtFirst()
    {
        var slots = new WindowSlots(4);

        (int first, bool fresh) = slots.SlotOf(A);
        slots.Keep([A]);
        (int again, bool freshAgain) = slots.SlotOf(A);

        fresh.Should().BeTrue("the window had no slot");
        again.Should().Be(first);
        freshAgain.Should().BeFalse("its map gathers on in the same slot");
        slots.CheckInvariants();
    }

    [Fact]
    public void AWindowThatLeavesFreesItsSlotForANewWindowWhoseMapStartsOver()
    {
        var slots = new WindowSlots(2);
        int a = slots.SlotOf(A).Slot;
        int b = slots.SlotOf(B).Slot;

        slots.Keep([B]);
        (int c, bool fresh) = slots.SlotOf(C);

        c.Should().Be(a, "C takes the slot that A freed");
        fresh.Should().BeTrue("C's map must not start from A's");
        slots.SlotOf(B).Should().Be((b, false));
        slots.Held.Should().Be(2);
        slots.CheckInvariants();
    }

    [Fact]
    public void TwoWindowsNeverShareASlot()
    {
        var slots = new WindowSlots(3);

        int[] taken = [slots.SlotOf(A).Slot, slots.SlotOf(B).Slot, slots.SlotOf(C).Slot];

        taken.Should().OnlyHaveUniqueItems();
        slots.CheckInvariants();
    }
}
