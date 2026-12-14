namespace Tertius.Rendering;

/// <summary>
/// The first state before the frame of each image and buffer whose <see cref="ResourceState"/> the frame being recorded
/// changed (#379). A pass sets a state when it records a barrier, but the GPU runs the barrier only when the frame is
/// submitted. So the renderer opens the journal before it records a frame, commits it when it submits the frame, and
/// rolls it back when the frame throws before its submission: the frame's retry then builds its barriers from the states
/// that the last submitted frame left. A state set while the journal is closed, by a submission outside the frames, is
/// final at once.
/// </summary>
/// <remarks>
/// Invariant (<see cref="CheckInvariants"/>): a closed journal holds no states.
/// A device's renderers use it in turn, so one journal per device serves them all.
/// </remarks>
internal sealed class ResourceStateJournal
{
    private readonly Dictionary<GpuImage, ResourceState> images = [];
    private readonly Dictionary<GpuBuffer, ResourceState> buffers = [];

    /// <summary>Whether a frame is being recorded, so that the states set now wait for its submission.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Opens the journal for the frame that the renderer records next.</summary>
    public void Open()
    {
        Contract.Requires(!IsOpen && images.Count == 0 && buffers.Count == 0);
        IsOpen = true;
    }

    /// <summary>Notes the state of <paramref name="image"/> before the frame changes it, the first time it does.</summary>
    public void Note(GpuImage image, ResourceState before)
    {
        if (IsOpen)
            images.TryAdd(image, before);
    }

    /// <summary>Notes the state of <paramref name="buffer"/> before the frame changes it, the first time it does.</summary>
    public void Note(GpuBuffer buffer, ResourceState before)
    {
        if (IsOpen)
            buffers.TryAdd(buffer, before);
    }

    /// <summary>The frame is submitted, so the states that it set are final.</summary>
    public void Commit()
    {
        Contract.Requires(IsOpen);
        images.Clear();
        buffers.Clear();
        IsOpen = false;
    }

    /// <summary>The frame threw before its submission: puts back the state of each image and buffer that it changed.</summary>
    public void Rollback()
    {
        Contract.Requires(IsOpen);
        foreach ((GpuImage image, ResourceState before) in images)
            image.Restore(before);
        foreach ((GpuBuffer buffer, ResourceState before) in buffers)
            buffer.Restore(before);
        images.Clear();
        buffers.Clear();
        IsOpen = false;
    }

    public void CheckInvariants() =>
        Contract.Invariant(IsOpen || (images.Count == 0 && buffers.Count == 0));
}
