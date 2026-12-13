namespace Tertius.Rendering.Tests;

/// <summary>
/// The room that a frame's <see cref="StagingArena"/> keeps between its frames (#8): after a frame that staged more than
/// its buffer held, one buffer holds the same frame again, and after a load the arena gives the load's room back once a
/// frame stages little. A validating headless device; nothing is submitted.
/// </summary>
public sealed class StagingArenaTests
{
    private const ulong MiB = 1ul << 20;

    /// <summary>Stages <paramref name="bytes"/> in slices of 1 MiB, as a frame's uploads do, and gives the first slice.</summary>
    private static StagingSlice Stage(StagingArena arena, ulong bytes)
    {
        StagingSlice first = arena.Allocate(Math.Min(bytes, MiB));
        for (ulong staged = first.Size; staged < bytes; staged += MiB)
            arena.Allocate(Math.Min(bytes - staged, MiB));
        return first;
    }

    [Fact]
    public void AnArenaGivesBackTheRoomOfALoadAfterAFrameThatStagesLittle()
    {
        using var plumbing = new RecordingPlumbing();
        using var arena = new StagingArena(plumbing.Device, plumbing.Allocator, "test");
        Stage(arena, 100 * MiB);
        arena.Reset();

        Stage(arena, MiB);
        arena.Reset();

        arena
            .Capacity.Should()
            .BeLessThan(10 * MiB, "a frame that staged 1 MiB needs no room of the 100 MiB load before it");
    }

    [Fact]
    public void AFrameThatOverflowedLeavesOneBufferThatHoldsTheSameFrameAgain()
    {
        using var plumbing = new RecordingPlumbing();
        using var arena = new StagingArena(plumbing.Device, plumbing.Allocator, "test");
        Stage(arena, 10 * MiB);
        arena.Reset();
        ulong capacity = arena.Capacity;

        Stage(arena, 10 * MiB);

        arena.Capacity.Should().Be(capacity, "the buffer after the reset holds the whole frame, so no buffer is added");
    }

    [Fact]
    public void FramesThatStageALittleMoreOrLessKeepTheirBuffer()
    {
        using var plumbing = new RecordingPlumbing();
        using var arena = new StagingArena(plumbing.Device, plumbing.Allocator, "test");
        Stage(arena, 10 * MiB);
        arena.Reset();
        GpuBuffer buffer = Stage(arena, 6 * MiB).Buffer;
        arena.Reset();

        GpuBuffer next = Stage(arena, 10 * MiB).Buffer;

        next.Should().BeSameAs(buffer, "a frame of 6 MiB between frames of 10 MiB makes no new buffer");
    }
}
