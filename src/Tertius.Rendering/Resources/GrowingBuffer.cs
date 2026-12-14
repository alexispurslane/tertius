using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// The device buffer of a store that grows by replacement. The copy of the old contents runs at the submission of its
/// recording, so the old buffer stays until <see cref="Submitted"/> retires it, and <see cref="Threw"/> puts it back
/// (ARCHITECTURE.md, "A frame that throws").
/// </summary>
/// <remarks>
/// Invariants, checked by <see cref="AssertInvariants"/>:
/// <list type="bullet">
/// <item><c>submitted</c> is null, or it is the buffer that the last submission left, which is not <see cref="Current"/>.</item>
/// </list>
/// </remarks>
internal sealed unsafe class GrowingBuffer(VulkanDevice device, GpuBuffer initial) : IDisposable
{
    // The buffer that the last submission left, while the copy into Current waits for its submission, or null.
    private GpuBuffer? submitted;

    /// <summary>The buffer that the frame being recorded reads and writes.</summary>
    public GpuBuffer Current { get; private set; } = initial;

    /// <summary>
    /// Makes <paramref name="replacement"/> the current buffer, and records the copy of the first <paramref name="usedBytes"/>
    /// of the current one into it. A buffer that no submission filled, the target of an earlier growth since the last
    /// submission, retires after <paramref name="frame"/>, which recorded the copy out of it.
    /// </summary>
    public void Grow(
        GpuBuffer replacement,
        ulong usedBytes,
        CommandBuffer commandBuffer,
        BarrierBatch barriers,
        DeferredReleases releases,
        long frame
    )
    {
        if (usedBytes > 0)
        {
            barriers.Buffer(Current, BufferUse.TransferSource);
            barriers.Buffer(replacement, BufferUse.TransferDestination);
            barriers.Flush(device.Vk, commandBuffer);
            var copy = new BufferCopy(0, 0, usedBytes);
            device.Vk.CmdCopyBuffer(
                commandBuffer: commandBuffer,
                srcBuffer: Current.Handle,
                dstBuffer: replacement.Handle,
                regionCount: 1,
                pRegions: &copy
            );
        }

        if (submitted is null)
            submitted = Current;
        else
            releases.Retire(Current, frame);
        Current = replacement;
    }

    /// <summary>
    /// Commits the growth that the submission of <paramref name="frame"/> carried: the old buffer retires after that frame,
    /// whose copy reads it.
    /// </summary>
    public void Submitted(DeferredReleases releases, long frame)
    {
        if (submitted is { } old)
            releases.Retire(old, frame);
        submitted = null;
    }

    /// <summary>
    /// Puts back the buffer that the last submission left, after a recording that grew it threw. The replacement, which no
    /// submission names, retires after <paramref name="frame"/>. Returns whether the current buffer changed.
    /// </summary>
    public bool Threw(DeferredReleases releases, long frame)
    {
        if (submitted is not { } old)
            return false;
        releases.Retire(Current, frame);
        Current = old;
        submitted = null;
        return true;
    }

    /// <summary>Checks the invariants of the class remarks. A failure is a bug of the store that owns the buffer.</summary>
    public void AssertInvariants() => Contract.Invariant(submitted is null || !ReferenceEquals(submitted, Current));

    public void Dispose()
    {
        Current.Dispose();
        submitted?.Dispose();
    }
}
