using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// The device buffer of a store that grows by replacement: a growth records the copy of the old contents into a new
/// buffer. The copy runs only when its recording is submitted, so the old buffer, which holds what the submissions left,
/// stays until <see cref="Submitted"/> retires it, and <see cref="Threw"/> puts it back in place of a replacement that no
/// submission filled (ARCHITECTURE.md, "A frame that throws").
/// </summary>
/// <remarks>
/// Invariant: <c>submitted</c> is null, or it is the buffer that the last submission left, and <see cref="Current"/> is a
/// replacement that no submission has filled.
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

    public void Dispose()
    {
        Current.Dispose();
        submitted?.Dispose();
    }
}
