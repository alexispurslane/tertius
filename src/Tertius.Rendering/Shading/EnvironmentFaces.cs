namespace Tertius.Rendering;

/// <summary>
/// Which faces of the served maps a drawn frame draws (https://github.com/alexispurslane/tertius/wiki/environment-map, "Which faces a frame draws", and
/// https://github.com/alexispurslane/tertius/wiki/environment-maps-per-frame, "Which faces a frame draws"). Slot s is face s mod 6 of map ⌊s / 6⌋.
/// </summary>
internal static class EnvironmentFaces
{
    /// <summary>
    /// Clears <paramref name="faces"/>, one mask per served map, then sets the slots (<paramref name="frame"/> · F + k)
    /// mod 6M for k from 0 to F − 1, with F = <paramref name="facesPerFrame"/> from 1 to 6: a pure function of the frame
    /// number (decision 11).
    /// </summary>
    public static void InTurn(long frame, int facesPerFrame, Span<FaceMask> faces)
    {
        faces.Clear();
        long slots = (long)CubeFaces.Count * faces.Length;
        long first = frame * facesPerFrame;
        for (int k = 0; k < facesPerFrame; k++)
        {
            int slot = (int)((first + k) % slots);
            faces[slot / CubeFaces.Count] |= CubeFaces.Of((CubeFace)(slot % CubeFaces.Count));
        }
    }

    /// <summary>
    /// The fewest consecutive draws in which <see cref="InTurn"/> draws every slot of <paramref name="maps"/> served maps,
    /// from any frame: ⌈6M / F⌉, with F = <paramref name="facesPerFrame"/>. One draw fewer leaves a slot out.
    /// </summary>
    public static int TurnDraws(int maps, int facesPerFrame) =>
        (CubeFaces.Count * maps + facesPerFrame - 1) / facesPerFrame;

    /// <summary>
    /// The map of <paramref name="drawnFor"/> whose content map <paramref name="map"/> takes, or −1 when the map draws
    /// all six faces: no map holds what it must (<see cref="EnvironmentChain.SourceOf"/>), or <paramref name="everyFace"/>
    /// asks every map for every face (decision 10).
    /// </summary>
    /// <param name="everyFace">
    /// Whether the draw refreshes every face of every map (<see cref="FrameHistory.PendingFrame.RefreshesEveryFace"/>).
    /// </param>
    /// <param name="carriesTheCamera">
    /// Whether the draw continues the last drawn frame's axes (<see cref="FrameHistory.PendingFrame.ContinuesTheLastFrame"/>).
    /// </param>
    public static int SourceOf(
        ReadOnlySpan<long> drawnFor,
        ReadOnlySpan<long> served,
        int map,
        bool everyFace,
        bool carriesTheCamera
    ) =>
        everyFace
            ? -1
            : EnvironmentChain.SourceOf(
                drawnFor: drawnFor,
                served: served,
                map: map,
                carriesTheCamera: carriesTheCamera
            );
}
