namespace Tertius.Rendering.Tests;

/// <summary>
/// The faces that each drawn frame draws: the near map's faces on 3 of every 4 slots and the far maps' slots in turn on the
/// others, by the frame number, or all six faces of a map on a refresh (#74) (https://github.com/alexispurslane/tertius/wiki/environment-map, "Which faces a frame draws", and
/// https://github.com/alexispurslane/tertius/wiki/environment-maps-per-frame, decisions 10 and 11).
/// </summary>
public sealed class EnvironmentFacesTests
{
    private static FaceMask Faces(params int[] layers) =>
        layers.Aggregate(FaceMask.None, (mask, layer) => mask | (FaceMask)(1 << layer));

    /// <summary>The faces of each of <paramref name="maps"/> maps that drawn frame <paramref name="frame"/> draws in turn.</summary>
    private static FaceMask[] InTurn(long frame, int facesPerFrame, int maps)
    {
        var faces = new FaceMask[maps];
        EnvironmentFaces.InTurn(frame, facesPerFrame, faces);
        return faces;
    }

    [Fact]
    public void OneFacePerFrameVisitsTheFacesInLayerOrder()
    {
        FaceMask[] drawn = [.. Enumerable.Range(0, 8).Select(frame => InTurn(frame, facesPerFrame: 1, maps: 1)[0])];

        drawn
            .Should()
            .Equal(
                FaceMask.PositiveX,
                FaceMask.NegativeX,
                FaceMask.PositiveY,
                FaceMask.NegativeY,
                FaceMask.PositiveZ,
                FaceMask.NegativeZ,
                FaceMask.PositiveX,
                FaceMask.NegativeX
            );
    }

    [Fact]
    public void AtOneFacePerFrameEveryFaceIsDrawnOnceInSixFrames()
    {
        foreach (long start in new long[] { 0, 5, 1_000_003 })
        {
            int[] counts = new int[CubeFaces.Count];
            for (long frame = start; frame < start + 6; frame++)
            for (int layer = 0; layer < CubeFaces.Count; layer++)
                if (InTurn(frame, facesPerFrame: 1, maps: 1)[0].HasFlag((FaceMask)(1 << layer)))
                    counts[layer]++;

            counts.Should().AllBeEquivalentTo(1, $"the six frames from {start}");
        }
    }

    [Fact]
    public void FourFacesPerFrameWrapAroundTheLayers()
    {
        InTurn(0, facesPerFrame: 4, maps: 1).Should().Equal(Faces(0, 1, 2, 3));
        InTurn(1, facesPerFrame: 4, maps: 1).Should().Equal(Faces(4, 5, 0, 1));
        InTurn(2, facesPerFrame: 4, maps: 1).Should().Equal(Faces(2, 3, 4, 5));
    }

    [Fact]
    public void SixFacesPerFrameDrawEveryFace() => InTurn(17, facesPerFrame: 6, maps: 1).Should().Equal(FaceMask.All);

    /// <summary>The map that drawn frame <paramref name="frame"/> draws a face of, at one face per frame.</summary>
    private static int MapDrawn(long frame, int maps) =>
        Array.FindIndex(InTurn(frame, facesPerFrame: 1, maps: maps), faces => faces != FaceMask.None);

    [Fact]
    public void TheNearMapGetsThreeOfEveryFourDraws()
    {
        foreach (long start in new long[] { 0, 1, 2, 3, 1_000_003 })
            for (long first = start; first < start + 4 * 24; first++)
            {
                int near = Enumerable.Range(0, 4).Count(draw => MapDrawn(first + draw, maps: 4) == 3);

                near.Should().Be(3, $"the four draws from {first}");
            }
    }

    [Fact]
    public void TheNearMapDrawsItsFacesInLayerOrderOnItsDraws()
    {
        long[] nearDraws = [0, 1, 2, 4, 5, 6, 8, 9];

        nearDraws
            .Select(frame => InTurn(frame, facesPerFrame: 1, maps: 2)[1])
            .Should()
            .Equal(Faces(0), Faces(1), Faces(2), Faces(3), Faces(4), Faces(5), Faces(0), Faces(1));
    }

    [Fact]
    public void TheFarMapsShareTheOtherDrawsInTheirOldOrder()
    {
        // At one face per frame, every fourth draw from draw 3 is a far draw. The far draws visit every face of map 0, then
        // every face of map 1, as the schedule before the near map's share visited every map.
        FaceMask[][] drawn = [.. Enumerable.Range(0, 12).Select(i => InTurn(3 + 4 * i, facesPerFrame: 1, maps: 3))];

        FaceMask[][] expected =
        [
            .. Enumerable.Range(0, 6).Select(layer => new[] { Faces(layer), FaceMask.None, FaceMask.None }),
            .. Enumerable.Range(0, 6).Select(layer => new[] { FaceMask.None, Faces(layer), FaceMask.None }),
        ];
        drawn.Should().BeEquivalentTo(expected, options => options.WithStrictOrdering());
    }

    [Fact]
    public void AtFourFacesPerFrameThreeOfTheFourSlotsFallInTheNearMap() =>
        InTurn(1, facesPerFrame: 4, maps: 2).Should().Equal(Faces(1), Faces(3, 4, 5));

    [Fact]
    public void AMapWithoutASlotInTheFrameDrawsNoFace()
    {
        FaceMask[] faces = [FaceMask.All, FaceMask.All, FaceMask.All];

        EnvironmentFaces.InTurn(7, 1, faces);

        faces.Should().Equal(Faces(1), FaceMask.None, FaceMask.None);
    }

    [Fact]
    public void AtOneFacePerFrameTheNearMapsTurnIsEightDrawsAndTheFarMapsTurnIsTwentyFourDrawsPerFarMap()
    {
        int[] turns =
        [
            .. Enumerable.Range(0, 4).Select(map => EnvironmentFaces.TurnDraws(maps: 4, facesPerFrame: 1, map: map)),
        ];

        turns.Should().Equal(72, 72, 72, 8);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void WithOneMapADrawDrawsTheFacesAndEasesOverTheDrawsOfTheScheduleBeforeTheShare(int facesPerFrame)
    {
        // One map is the camera in a root frame. The schedule before the near map's share drew slots
        // (frame · F + k) mod 6 and eased over ⌈6 / F⌉ draws, so the frame draws the same faces and writes the same pixels.
        for (long frame = 0; frame < 60; frame++)
        {
            FaceMask before = Enumerable
                .Range(0, facesPerFrame)
                .Aggregate(
                    FaceMask.None,
                    (mask, k) => mask | Faces((int)((frame * facesPerFrame + k) % CubeFaces.Count))
                );
            var faces = new FaceMask[1];
            uint[] blendDraws = [0];

            EnvironmentFaces.Choose(
                frame: frame,
                facesPerFrame: facesPerFrame,
                drawnFor: [5],
                served: [5],
                everyFace: false,
                faces: faces,
                blendDraws: blendDraws
            );

            faces[0].Should().Be(before, $"draw {frame}");
            blendDraws[0].Should().Be((uint)((CubeFaces.Count + facesPerFrame - 1) / facesPerFrame), $"draw {frame}");
        }
    }

    [Fact]
    public void TheFacesOfADrawDependOnlyOnItsFrameNumberAndItsChains()
    {
        long[] chain = [10, 11, 12, 13];
        long[] frames = [.. Enumerable.Range(0, 200).Select(frame => (long)frame)];
        long[] shuffled = [.. frames.OrderBy(frame => frame * 7919 % 200)];

        Dictionary<long, FaceMask[]> inOrder = frames.ToDictionary(
            frame => frame,
            frame => Choose(frame, chain, chain).Faces
        );
        Dictionary<long, FaceMask[]> outOfOrder = shuffled.ToDictionary(
            frame => frame,
            frame => Choose(frame, chain, chain).Faces
        );

        outOfOrder.Should().BeEquivalentTo(inOrder);
    }

    [Fact]
    public void WhenTheCameraLeavesAFrameTheNewNearMapRedrawsEveryFaceAtOnceAndTakesTheNearShareFromTheNextDraw()
    {
        // The chain of the sun, the earth, a station and a shuttle: the camera walks out of the shuttle onto the station's
        // deck. The station's map is the near map at once. It redraws all six faces in that draw with an easing of one
        // draw, because the frame below it changed. The sun's and the earth's maps keep their faces and take far slots.
        long[] inShuttle = [1, 2, 3, 4];
        long[] onDeck = [1, 2, 3];

        (FaceMask[] faces, uint[] blendDraws) = Choose(frame: 103, drawnFor: inShuttle, served: onDeck);

        FaceMask[] inTurn = InTurn(103, facesPerFrame: 1, maps: 3);
        faces.Should().Equal(inTurn[0], inTurn[1], FaceMask.All);
        blendDraws.Should().Equal(48, 48, 1);

        FaceMask nearDrawn = FaceMask.None;
        for (long frame = 104; frame < 104 + 8; frame++)
        {
            (faces, blendDraws) = Choose(frame: frame, drawnFor: onDeck, served: onDeck);
            nearDrawn |= faces[2];
            blendDraws[2].Should().Be(8, "the near map eases over its own turn");
        }

        nearDrawn.Should().Be(FaceMask.All, "the near map's turn is 8 draws");
    }

    /// <summary>The faces and the easing of each map that drawn frame <paramref name="frame"/> chooses, at one face per frame.</summary>
    private static (FaceMask[] Faces, uint[] BlendDraws) Choose(long frame, long[] drawnFor, long[] served)
    {
        var faces = new FaceMask[served.Length];
        uint[] blendDraws = new uint[served.Length];
        EnvironmentFaces.Choose(
            frame: frame,
            facesPerFrame: 1,
            drawnFor: drawnFor,
            served: served,
            everyFace: false,
            faces: faces,
            blendDraws: blendDraws
        );
        return (faces, blendDraws);
    }

    [Fact]
    public void AMapThatIsNotKeptRefreshesEveryFace() =>
        EnvironmentFaces.RefreshesAll(drawnFor: [10, 11], served: [10, 12], map: 1, everyFace: false).Should().BeTrue();

    [Fact]
    public void ADrawThatRefreshesEveryFaceRefreshesEveryMap()
    {
        long[] chain = [10, 11, 12];

        bool[] refreshed =
        [
            .. Enumerable
                .Range(0, chain.Length)
                .Select(map =>
                    EnvironmentFaces.RefreshesAll(drawnFor: chain, served: chain, map: map, everyFace: true)
                ),
        ];

        refreshed.Should().AllBeEquivalentTo(true);
    }

    [Fact]
    public void AKeptMapDrawsItsFacesInTurnInADrawThatRefreshesNoFace()
    {
        long[] chain = [10, 11, 12];

        bool[] refreshed =
        [
            .. Enumerable
                .Range(0, chain.Length)
                .Select(map =>
                    EnvironmentFaces.RefreshesAll(drawnFor: chain, served: chain, map: map, everyFace: false)
                ),
        ];

        refreshed.Should().AllBeEquivalentTo(false);
    }

    /// <summary>
    /// The most frames that a face of map <paramref name="map"/> waits between two draws when the served maps go from
    /// <paramref name="before"/> to <paramref name="after"/>, at one face per frame, over every frame of the change in two
    /// periods of both schedules.
    /// </summary>
    private static int OldestFaceAcrossAChange(int before, int after, int map)
    {
        int period = 4 * CubeFaces.Count * before * CubeFaces.Count * after;
        int oldest = 0;
        for (int change = period; change < 2 * period; change++)
        for (int layer = 0; layer < CubeFaces.Count; layer++)
        {
            var face = (FaceMask)(1 << layer);
            int last = change - 1;
            while (!InTurn(last, facesPerFrame: 1, maps: before)[map].HasFlag(face))
                last--;
            int next = change;
            while (!InTurn(next, facesPerFrame: 1, maps: after)[map].HasFlag(face))
                next++;
            oldest = Math.Max(oldest, next - 1 - last);
        }

        return oldest;
    }

    [Fact]
    public void AcrossAChangeOfTheMapCountAFaceCanBeOlderThanItsNewTurnButNoOlderThanBothItsTurnsLessTwo()
    {
        int[] oldest =
        [
            .. Enumerable.Range(0, 3).Select(map => OldestFaceAcrossAChange(before: 3, after: 4, map: map)),
        ];

        for (int map = 0; map < 3; map++)
            oldest[map]
                .Should()
                .BeLessThanOrEqualTo(
                    EnvironmentFaces.TurnDraws(maps: 3, facesPerFrame: 1, map: map)
                        + EnvironmentFaces.TurnDraws(maps: 4, facesPerFrame: 1, map: map)
                        - 2,
                    $"map {map}"
                );
        oldest[0].Should().BeGreaterThan(72 - 1, "the face waits for its slot in the new schedule");
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 1)]
    [InlineData(4, 1)]
    [InlineData(1, 4)]
    [InlineData(2, 2)]
    [InlineData(2, 6)]
    [InlineData(3, 4)]
    [InlineData(4, 3)]
    [InlineData(42, 5)]
    public void EachMapGetsAllSixFacesInOneTurnOfItsOwnScheduleFromAnyFrame(int maps, int facesPerFrame)
    {
        int[] turns =
        [
            .. Enumerable.Range(0, maps).Select(map => EnvironmentFaces.TurnDraws(maps, facesPerFrame, map)),
        ];
        int frames = 3 * turns.Max() + 8;
        FaceMask[][] drawn = [.. Enumerable.Range(0, frames).Select(frame => InTurn(frame, facesPerFrame, maps))];

        for (int map = 0; map < maps; map++)
        {
            int turn = turns[map];
            bool fewerMisses = false;
            for (int start = 0; start + turn <= frames; start++)
            {
                FaceMask inTurn = FaceMask.None;
                for (int frame = start; frame < start + turn - 1; frame++)
                    inTurn |= drawn[frame][map];
                fewerMisses |= inTurn != FaceMask.All;
                (inTurn | drawn[start + turn - 1][map])
                    .Should()
                    .Be(FaceMask.All, $"map {map}'s turn from frame {start}");
            }

            fewerMisses.Should().BeTrue($"one draw fewer than map {map}'s turn misses a face from some frame");
        }
    }
}
