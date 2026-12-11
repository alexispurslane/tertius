using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The served chain, the map of an object, the draw rule and the kept maps (https://github.com/alexispurslane/tertius/wiki/environment-maps-per-frame,
/// "The served chain and the map of an object", decisions 8 to 10 and 19). The frame ids of the cabin's chain are 10 for
/// the sun, 11 for earth, 12 for earth-surface and 13 for the shuttle.
/// </summary>
public sealed class EnvironmentChainTests
{
    private const long Sun = 10;
    private const long Earth = 11;
    private const long EarthSurface = 12;
    private const long Shuttle = 13;

    /// <summary>A chain of the given frame ids, camera first, each in the axes of the camera's frame.</summary>
    private static List<RenderChainFrame> Chain(params long[] cameraFirst) =>
        [.. cameraFirst.Select(id => new RenderChainFrame(id, Quaternion.Identity, Quaternion.Identity))];

    private static long[] Served(List<RenderChainFrame> chain)
    {
        long[] served = new long[EnvironmentChain.Maps(chain.Count)];
        Array.Fill(served, -1);
        EnvironmentChain.Serve(chain, served);
        return served;
    }

    /// <summary>
    /// The map of <paramref name="drawnFor"/> whose content each map of <paramref name="served"/> takes, map 0 first, or
    /// −1 for a map that draws every face.
    /// </summary>
    private static int[] Sources(long[] drawnFor, long[] served, bool carriesTheCamera = true) =>
        [
            .. Enumerable
                .Range(0, served.Length)
                .Select(map =>
                    EnvironmentChain.SourceOf(
                        drawnFor: drawnFor,
                        served: served,
                        map: map,
                        carriesTheCamera: carriesTheCamera
                    )
                ),
        ];

    [Fact]
    public void AnEmptyChainServesOneMapOfFrameZero() => Served(Chain()).Should().Equal(0L);

    [Fact]
    public void TheRootTakesMapZeroAndTheCamerasFrameTheLastMap() =>
        Served(Chain(Shuttle, EarthSurface, Earth, Sun)).Should().Equal(Sun, Earth, EarthSurface, Shuttle);

    [Fact]
    public void AnObjectTakesTheMapOfItsChainDepth()
    {
        int[] maps = [.. Enumerable.Range(0, 4).Select(depth => EnvironmentChain.MapOf(chainDepth: depth, maps: 4))];

        maps.Should().Equal([3, 2, 1, 0], "the seat at depth 0 takes the shuttle's map, the Sun at depth 3 the sun's");
    }

    [Fact]
    public void AChainOfMoreThanFortyTwoFramesMergesItsOutermostFramesIntoMapZero()
    {
        long[] cameraFirst = [.. Enumerable.Range(0, 45).Select(depth => 100L + depth)];

        long[] served = Served(Chain(cameraFirst));

        served.Should().HaveCount(EnvironmentChain.MaxMaps);
        served[0].Should().Be(141, "the 42nd frame from the camera, at depth 41, is the outermost served frame");
        served[^1].Should().Be(100, "the camera's frame");
        EnvironmentChain.MapOf(chainDepth: 41, maps: 42).Should().Be(0);
        EnvironmentChain.MapOf(chainDepth: 44, maps: 42).Should().Be(0, "the root, deeper than the served chain");
    }

    [Fact]
    public void TheCamerasFrameMapDrawsEveryObject()
    {
        bool[] drawn = [.. Enumerable.Range(0, 4).Select(objectMap => EnvironmentChain.Draws(map: 3, objectMap))];

        drawn.Should().AllBeEquivalentTo(true);
    }

    [Fact]
    public void AMapDrawsTheObjectsOfItsFrameAndOfTheFramesOutsideItAndNoneBelow()
    {
        bool[] drawn = [.. Enumerable.Range(0, 4).Select(objectMap => EnvironmentChain.Draws(map: 1, objectMap))];

        drawn.Should().Equal([true, true, false, false], "earth's map draws the Sun and the Moon, not the ground");
    }

    [Fact]
    public void AMapDrawnForTheSameFrameAndTheSameFrameBelowItIsKept()
    {
        long[] drawnFor = [Sun, Earth, EarthSurface, 99];
        long[] served = [Sun, Earth, EarthSurface, Shuttle];

        Sources(drawnFor, served, carriesTheCamera: false)
            .Should()
            .Equal([0, 1, -1, -1], "maps 0 and 1 keep their frames and the frames below them");
    }

    [Fact]
    public void TheCamerasFrameMapDrawnForTheSameChainIsKept() =>
        Sources(drawnFor: [Sun, Earth, EarthSurface], served: [Sun, Earth, EarthSurface]).Should().Equal(0, 1, 2);

    [Fact]
    public void AMapWhoseFrameBelowChangedIsNotKept() =>
        EnvironmentChain
            .SourceOf(drawnFor: [Sun, Earth, EarthSurface], served: [Sun, Earth, 14], map: 1, carriesTheCamera: true)
            .Should()
            .Be(-1, "earth's map left out earth-surface and must now draw it");

    [Fact]
    public void WhenTheCameraEntersAChildTheOldCameraFramesMapKeepsWhatItHolds() =>
        Sources(
                drawnFor: [Sun, Earth, EarthSurface],
                served: [Sun, Earth, EarthSurface, Shuttle],
                carriesTheCamera: false
            )
            .Should()
            .Equal(
                [0, 1, 2, -1],
                "earth-surface's map held everything, the shuttle included, which its turn of the faces leaves out"
            );

    [Fact]
    public void WhenTheCameraEntersAChildThatKeepsItsAxesTheChildsMapTakesTheOldCameraFramesMap() =>
        Sources(drawnFor: [Sun, Earth, EarthSurface], served: [Sun, Earth, EarthSurface, Shuttle])
            .Should()
            .Equal([0, 1, 2, 2], "both camera maps hold everything around the eye, in the same axes");

    [Fact]
    public void WhenTheCameraLeavesForItsParentTheParentsMapTakesTheOldCameraFramesMap() =>
        Sources(drawnFor: [Sun, Earth, EarthSurface, Shuttle], served: [Sun, Earth, EarthSurface])
            .Should()
            .Equal([0, 1, 3], "earth-surface's map left out the shuttle, which the shuttle's map holds");

    [Fact]
    public void WhenTheCameraLeavesForItsParentWithoutACarryTheParentsMapRefreshes() =>
        Sources(
                drawnFor: [Sun, Earth, EarthSurface, Shuttle],
                served: [Sun, Earth, EarthSurface],
                carriesTheCamera: false
            )
            .Should()
            .Equal([0, 1, -1], "earth-surface's map no longer leaves out anything");

    [Fact]
    public void WhenTheCamerasFrameHandsOffToItsGrandparentItsMapMovesAndTheMapAboveRefreshes() =>
        Sources(drawnFor: [Sun, Earth, EarthSurface, Shuttle], served: [Sun, Earth, Shuttle])
            .Should()
            .Equal([0, -1, 3], "earth's map left out earth-surface, and the shuttle's map moves to map 2");

    [Fact]
    public void WhenTheCamerasParentHandsOffToTheRootBothMapsBelowItMoveUpAndTheRootsMapRefreshes() =>
        Sources(drawnFor: [Sun, Earth, EarthSurface, Shuttle], served: [Sun, EarthSurface, Shuttle])
            .Should()
            .Equal([-1, 2, 3], "the sun's map left out earth, and the two maps below it move up one place");

    [Fact]
    public void AMoveInOneImageReadsItsMapBeforeAnotherMoveWritesIt()
    {
        var moves = new MapMove[3];

        int count = EnvironmentChain.OrderMoves(sources: [-1, 2, 3], inPlace: true, moves: moves);

        moves[..count]
            .Should()
            .Equal(
                [new MapMove(From: 2, To: 1), new MapMove(From: 3, To: 2)],
                "map 2 is read before map 3 lands on it"
            );
    }

    [Fact]
    public void AMapThatKeepsItsPlaceInOneImageCopiesNothing()
    {
        var moves = new MapMove[4];

        int count = EnvironmentChain.OrderMoves(sources: [0, 1, 2, 2], inPlace: true, moves: moves);

        moves[..count]
            .Should()
            .Equal([new MapMove(From: 2, To: 3)], "only the child's map takes another map's content");
    }

    [Fact]
    public void OutOfOtherImagesEveryMapWithASourceCopies()
    {
        var moves = new MapMove[3];

        int count = EnvironmentChain.OrderMoves(sources: [0, -1, 2], inPlace: false, moves: moves);

        moves[..count].Should().Equal([new MapMove(From: 0, To: 0), new MapMove(From: 2, To: 2)]);
    }

    [Fact]
    public void NoMapIsKeptBeforeTheFirstDrawnFrame() =>
        Sources(drawnFor: [], served: [Sun, Earth, EarthSurface]).Should().AllBeEquivalentTo(-1);
}
