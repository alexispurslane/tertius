namespace Tertius.Rendering;

/// <summary>
/// The rules of the served chain, an object's map, the draw rule and kept maps, as pure functions
/// (https://github.com/alexispurslane/tertius/wiki/environment-maps-per-frame, "The served chain and the map of an object"). Maps are indexed root first.
/// </summary>
internal static class EnvironmentChain
{
    /// <summary>The most maps that the renderer serves: 6 × 42 layers fit the spec's least maxImageArrayLayers (decision 19).</summary>
    public const int MaxMaps = 42;

    /// <summary>
    /// The maps that the images hold once a chain of <paramref name="maps"/> served maps grows them: the capacity doubles
    /// from one map until it holds them, up to <see cref="MaxMaps"/> (#240). So a chain that grows by one frame at a time
    /// grows the images at 2, 3, 5, 9, 17 and 33 maps, and a frame that grows them copies the kept maps.
    /// </summary>
    public static int CapacityFor(int maps) =>
        Math.Min(MaxMaps, (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)maps));

    /// <summary>
    /// The capacities that the images can take, from 1 map to <see cref="MaxMaps"/>: 1, 2, 4, 8, 16, 32 and 42. Each has
    /// its own sets, so the descriptor pool holds this many generations of the maps' sets.
    /// </summary>
    public static readonly int Capacities =
        System.Numerics.BitOperations.Log2(System.Numerics.BitOperations.RoundUpToPowerOf2((uint)MaxMaps)) + 1;

    /// <summary>M, the number of served maps for a chain of <paramref name="chainLength"/> frames.</summary>
    public static int Maps(int chainLength) => Math.Clamp(chainLength, 1, MaxMaps);

    /// <summary>
    /// Writes the frame ids of the served chain, root first, into <paramref name="served"/> of length
    /// <see cref="Maps"/>: the M frames of <paramref name="chain"/> nearest the camera, or frame 0 for an empty chain.
    /// </summary>
    /// <param name="chain">The camera's chain, camera first, as <see cref="RenderSnapshot.Chain"/> holds it.</param>
    public static void Serve(List<RenderChainFrame> chain, Span<long> served)
    {
        if (chain.Count == 0)
        {
            served[0] = 0;
            return;
        }
        for (int map = 0; map < served.Length; map++)
            served[map] = chain[served.Length - 1 - map].FrameId;
    }

    /// <summary>The map of an object at <paramref name="chainDepth"/>: one deeper than the served chain takes map 0.</summary>
    public static int MapOf(int chainDepth, int maps) => maps - 1 - Math.Min(chainDepth, maps - 1);

    /// <summary>The draw rule: map <paramref name="map"/> draws an object of map <paramref name="objectMap"/>.</summary>
    public static bool Draws(int map, int objectMap) => objectMap <= map;

    /// <summary>
    /// The map of <paramref name="drawnFor"/> whose content map <paramref name="map"/> of <paramref name="served"/> takes,
    /// or −1 for a map that draws every face again (decision 9, #240). A map draws its frame's objects and those of the
    /// frames above it, so the map drawn for the same frame keeps when the frame below it is the same, or when the old map
    /// had no frame below it: then it drew the new frame below too, and a map may hold more than it should, never less.
    /// The camera's map takes the old camera's map when <paramref name="carriesTheCamera"/>: the hand-off kept the axes,
    /// so the old camera map saw the same world from the same place.
    /// </summary>
    public static int SourceOf(ReadOnlySpan<long> drawnFor, ReadOnlySpan<long> served, int map, bool carriesTheCamera)
    {
        int drawn = drawnFor.IndexOf(served[map]);
        if (drawn >= 0)
        {
            bool drewNothingBelow = drawn == drawnFor.Length - 1;
            if (drewNothingBelow || map + 1 < served.Length && drawnFor[drawn + 1] == served[map + 1])
                return drawn;
        }
        bool cameraMap = map == served.Length - 1;
        return cameraMap && carriesTheCamera && drawnFor.Length > 0 ? drawnFor.Length - 1 : -1;
    }

    /// <summary>
    /// Writes the copies that give each map the content of its source into <paramref name="moves"/>, and returns their
    /// count. <paramref name="sources"/> holds <see cref="SourceOf"/> for each served map, −1 for a map that draws every
    /// face. Out of other images, every map with a source copies. In the same images, <paramref name="inPlace"/>, a map
    /// that keeps its place copies nothing, and a move that reads a map runs before the move that writes it, so that each
    /// copy reads the map that the last frame drew. The sources keep the order of their maps, so the moves form no cycle.
    /// </summary>
    public static int OrderMoves(ReadOnlySpan<int> sources, bool inPlace, Span<MapMove> moves)
    {
        Span<MapMove> pending = stackalloc MapMove[sources.Length];
        int left = 0;
        for (int map = 0; map < sources.Length; map++)
            if (sources[map] >= 0 && (!inPlace || sources[map] != map))
                pending[left++] = new(From: sources[map], To: map);
        if (!inPlace)
        {
            pending[..left].CopyTo(moves);
            return left;
        }
        int count = 0;
        while (left > 0)
        {
            int next = 0;
            while (next < left && ReadsBeforeWritten(pending[..left], pending[next].To))
                next++;
            Contract.Assert(next < left, "the in-place moves of the maps form no cycle");
            moves[count++] = pending[next];
            pending[next] = pending[--left];
        }
        return count;
    }

    // Whether a move of `pending` must read map `map` before it is written.
    private static bool ReadsBeforeWritten(ReadOnlySpan<MapMove> pending, int map)
    {
        foreach (MapMove move in pending)
            if (move.From == map)
                return true;
        return false;
    }
}

/// <summary>One map's copy: the content of map <paramref name="From"/> of the copy's source into map <paramref name="To"/>.</summary>
internal readonly record struct MapMove(int From, int To);
