namespace Tertius.Rendering;

/// <summary>
/// Which faces of the served maps a drawn frame draws (https://github.com/alexispurslane/tertius/wiki/environment-map, "Which faces a frame draws", and
/// https://github.com/alexispurslane/tertius/wiki/environment-maps-per-frame, "Which faces a frame draws"). A draw draws F
/// slots, numbered across draws. With more than one map, the near map, the map of the camera's own frame, takes
/// <see cref="NearSlots"/> of every <see cref="ShareSlots"/> slots, and the far maps take the others in turn (#74).
/// </summary>
internal static class EnvironmentFaces
{
    /// <summary>
    /// The near map's share of the slots (#74): of every <see cref="ShareSlots"/> consecutive slots, the first
    /// <see cref="NearSlots"/> draw a face of the near map, and the others draw a slot of the far maps. The near map's light
    /// changes the most when the camera moves, so its faces wait the least: at one face per draw its turn is 8 draws, and
    /// the far maps' turn is 24 draws per far map.
    /// </summary>
    public const int NearSlots = 3;

    /// <summary>The count of consecutive slots of which <see cref="NearSlots"/> go to the near map.</summary>
    public const int ShareSlots = 4;

    /// <summary>
    /// Clears <paramref name="faces"/>, one mask per served map with the near map last, then sets the faces of the slots
    /// <paramref name="frame"/> · F + k for k from 0 to F − 1, with F = <paramref name="facesPerFrame"/> from 1 to 6: a pure
    /// function of the frame number (decision 11). With one map every slot is the near map's, and slot n draws face n mod 6.
    /// With M maps, slot n is the near map's when n mod <see cref="ShareSlots"/> is below <see cref="NearSlots"/>. The near
    /// map's slots draw its six faces in layer order. The other slots draw the far maps' 6(M − 1) slots in turn: every face
    /// of map 0, then every face of map 1, and so on.
    /// </summary>
    public static void InTurn(long frame, int facesPerFrame, Span<FaceMask> faces)
    {
        faces.Clear();
        int near = faces.Length - 1;
        long farSlots = (long)CubeFaces.Count * near;
        long first = frame * facesPerFrame;
        for (long slot = first; slot < first + facesPerFrame; slot++)
        {
            long nearBefore = NearSlotsBefore(slot, faces.Length);
            if (IsNear(slot, faces.Length))
                faces[near] |= CubeFaces.Of((CubeFace)(nearBefore % CubeFaces.Count));
            else
            {
                int farSlot = (int)((slot - nearBefore) % farSlots);
                faces[farSlot / CubeFaces.Count] |= CubeFaces.Of((CubeFace)(farSlot % CubeFaces.Count));
            }
        }
    }

    /// <summary>
    /// The turn of map <paramref name="map"/> of <paramref name="maps"/> served maps: the fewest consecutive draws in which
    /// <see cref="InTurn"/> draws every slot of the map's kind from any frame, at F = <paramref name="facesPerFrame"/>. The
    /// near map's kind is its six faces. The far maps' kind is their 6(M − 1) slots, which they take in turn. One draw fewer
    /// leaves a slot out from some frame. With one map the turn is ⌈6 / F⌉.
    /// </summary>
    public static int TurnDraws(int maps, int facesPerFrame, int map)
    {
        bool near = map == maps - 1;
        long slotsOfKind = near ? CubeFaces.Count : (long)CubeFaces.Count * (maps - 1);
        for (int draws = (int)((slotsOfKind + facesPerFrame - 1) / facesPerFrame); ; draws++)
        {
            // The kinds of the slots repeat every ShareSlots slots, so the frames from 0 to ShareSlots − 1 start the draws
            // at every place in that pattern that a frame can start them.
            long fewest = long.MaxValue;
            for (long start = 0; start < ShareSlots; start++)
            {
                long first = start * facesPerFrame;
                long end = first + (long)draws * facesPerFrame;
                long nearIn = NearSlotsBefore(end, maps) - NearSlotsBefore(first, maps);
                fewest = Math.Min(fewest, near ? nearIn : end - first - nearIn);
            }

            if (fewest >= slotsOfKind)
                return draws;
        }
    }

    /// <summary>
    /// Writes into <paramref name="faces"/> the faces that drawn frame <paramref name="frame"/> draws of each served map, and
    /// into <paramref name="blendDraws"/> the draws over which those faces move each map's published diffuse light to their
    /// capture (#26). A map that <see cref="RefreshesAll"/> draws all six faces and eases over one draw. Every other map draws
    /// its faces of <see cref="InTurn"/> and eases over its own turn (<see cref="TurnDraws"/>).
    /// </summary>
    /// <param name="frame">The drawn frame's number.</param>
    /// <param name="facesPerFrame">F, the slots that each draw draws, from 1 to 6.</param>
    /// <param name="drawnFor">The served chain of the last submitted draw, frame ids root first.</param>
    /// <param name="served">This draw's served chain, frame ids root first, so the camera's frame is last.</param>
    /// <param name="everyFace">Whether the draw refreshes every face of every map.</param>
    /// <param name="faces">One mask per served map.</param>
    /// <param name="blendDraws">One count of draws per served map.</param>
    public static void Choose(
        long frame,
        int facesPerFrame,
        ReadOnlySpan<long> drawnFor,
        ReadOnlySpan<long> served,
        bool everyFace,
        Span<FaceMask> faces,
        Span<uint> blendDraws
    )
    {
        int near = served.Length - 1;
        InTurn(frame, facesPerFrame, faces);
        uint nearTurn = (uint)TurnDraws(maps: served.Length, facesPerFrame: facesPerFrame, map: near);
        uint farTurn = near == 0 ? 0 : (uint)TurnDraws(maps: served.Length, facesPerFrame: facesPerFrame, map: 0);
        for (int map = 0; map < faces.Length; map++)
        {
            bool refreshes = RefreshesAll(drawnFor: drawnFor, served: served, map: map, everyFace: everyFace);
            if (refreshes)
            {
                faces[map] = FaceMask.All;
                blendDraws[map] = 1;
            }
            else
                blendDraws[map] = map == near ? nearTurn : farTurn;
        }
    }

    /// <summary>
    /// Whether map <paramref name="map"/> draws all six faces: it is not kept from the faces drawn for
    /// <paramref name="drawnFor"/>, or <paramref name="everyFace"/> asks every map for every face (decision 10).
    /// </summary>
    /// <param name="everyFace">
    /// Whether the draw refreshes every face of every map (<see cref="FrameHistory.PendingFrame.RefreshesEveryFace"/>).
    /// </param>
    public static bool RefreshesAll(ReadOnlySpan<long> drawnFor, ReadOnlySpan<long> served, int map, bool everyFace) =>
        !EnvironmentChain.Keeps(drawnFor, served, map) || everyFace;

    /// <summary>Whether slot <paramref name="slot"/> of <paramref name="maps"/> served maps draws a face of the near map.</summary>
    private static bool IsNear(long slot, int maps) => maps == 1 || slot % ShareSlots < NearSlots;

    /// <summary>How many of the slots from 0 to <paramref name="slot"/> − 1 draw a face of the near map.</summary>
    private static long NearSlotsBefore(long slot, int maps) =>
        maps == 1 ? slot : slot / ShareSlots * NearSlots + Math.Min(slot % ShareSlots, NearSlots);
}
