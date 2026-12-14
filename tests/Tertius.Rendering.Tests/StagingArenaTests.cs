namespace Tertius.Rendering.Tests;

/// <summary>
/// The room that a frame's <see cref="StagingArena"/> keeps between its frames (#8): one buffer that holds a frame like
/// the last one, up to the room that shares a block, and no room of a load after a frame that stages little. A
/// validating headless device; nothing is submitted.
/// </summary>
public sealed class StagingArenaTests
{
    private const ulong MiB = 1ul << 20;

    /// <summary>
    /// Stages <paramref name="bytes"/> in slices of 1 MiB, as a frame's uploads do, and gives the first slice.
    /// </summary>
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
        arena.Reset(submission: 0);

        Stage(arena, MiB);
        arena.Reset(submission: 2);

        arena
            .Capacity.Should()
            .BeLessThan(10 * MiB, "a frame that staged 1 MiB needs no room of the 100 MiB load before it");
    }

    [Fact]
    public void ALoadLeavesAtMostTheRoomThatSharesABlock()
    {
        using var plumbing = new RecordingPlumbing();
        using var arena = new StagingArena(plumbing.Device, plumbing.Allocator, "test");
        Stage(arena, 100 * MiB);

        arena.Reset(submission: 0);

        arena
            .Capacity.Should()
            .BeLessThanOrEqualTo(
                DeviceAllocator.BlockSize / 2,
                "a load does not come again, so its room would wait in a dedicated allocation of its own"
            );
    }

    [Fact]
    public void AFirstSliceLargerThanTheKeptBufferReplacesIt()
    {
        // Given an arena that kept a small buffer after a frame that staged little
        using var plumbing = new RecordingPlumbing();
        using var arena = new StagingArena(plumbing.Device, plumbing.Allocator, "test");
        Stage(arena, MiB);
        arena.Reset(submission: 0);

        // When the first slice after the reset is a texture larger than that buffer, as in a staged load (#359)
        arena.Allocate(20 * MiB);

        // Then the arena holds one buffer for the texture, not the kept buffer beside it
        arena.Capacity.Should().Be(20 * MiB, "no slice was staged in the kept buffer, so nothing reads it");
    }

    [Fact]
    public void AResourceLargerThanTheSharedRoomLeavesNoBufferBeyondItAfterTheReset()
    {
        // Given an arena whose first slice after a reset was one texture of 40 MiB, which took a buffer of its own
        using var plumbing = new RecordingPlumbing();
        using var arena = new StagingArena(plumbing.Device, plumbing.Allocator, "test");
        Stage(arena, MiB);
        arena.Reset(submission: 0);
        arena.Allocate(40 * MiB);

        // When its submission is done
        arena.Reset(submission: 1);

        // Then the arena keeps at most the room that shares a block, as after a load of many slices
        arena
            .Capacity.Should()
            .BeLessThanOrEqualTo(
                DeviceAllocator.BlockSize / 2,
                "the texture's buffer is a dedicated allocation that the next submissions of a load need not"
            );
    }

    [Fact]
    public void AFrameThatOverflowedLeavesOneBufferThatHoldsTheSameFrameAgain()
    {
        using var plumbing = new RecordingPlumbing();
        using var arena = new StagingArena(plumbing.Device, plumbing.Allocator, "test");
        Stage(arena, 10 * MiB);
        arena.Reset(submission: 0);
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
        arena.Reset(submission: 0);
        GpuBuffer buffer = Stage(arena, 6 * MiB).Buffer;
        arena.Reset(submission: 2);

        GpuBuffer next = Stage(arena, 10 * MiB).Buffer;

        next.Should().BeSameAs(buffer, "a frame of 6 MiB between frames of 10 MiB makes no new buffer");
    }

    [Fact]
    public void ASecondResetAfterTheSameFrameKeepsTheRoomForTheNextFrame()
    {
        using var plumbing = new RecordingPlumbing();
        using var arena = new StagingArena(plumbing.Device, plumbing.Allocator, "test");
        Stage(arena, 20 * MiB);
        arena.Reset(submission: 0);
        ulong capacity = arena.Capacity;

        arena.Reset(submission: 0);

        arena
            .Capacity.Should()
            .Be(capacity, "the renderer collects a slot again after a capture, and no frame staged in between");
    }
}
