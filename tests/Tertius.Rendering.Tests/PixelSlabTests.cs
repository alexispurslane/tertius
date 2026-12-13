using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The C# copy of the pixel slabs: the surface of each pixel and the slab of each pixel from its back share
/// (https://github.com/alexispurslane/tertius/wiki/screen-space-reflections, "The pixel's surface", and
/// https://github.com/alexispurslane/tertius/wiki/back-face-depth-layer, decision 3).
/// </summary>
public sealed class PixelSlabTests
{
    /// <summary>The back share of a solid pixel in these tests: its back face lies a third deeper than its front. A
    /// binary fraction, so that its products round alike in every test.</summary>
    private const float SolidShare = 0.75f;

    /// <summary>A floor 1.5 m below the eye that reaches 1 km in every direction.</summary>
    private static readonly SceneRectangle[] Floor = [new(new(0, -1.5f, 0), new(1_000, 0, 0), new(0, 0, 1_000))];

    /// <summary>A camera of 64 × 48 pixels that looks 0.3 rad below the horizon, so the floor fills its lower part.</summary>
    private static CameraView FloorCamera => ScreenTesting.Camera(width: 64, height: 48, pitchDown: 0.3f);

    [Fact]
    public void ABackShareBetweenZeroAndOneEndsTheSlabAtTheBackFace()
    {
        float back = Slab.SlabBack(1 / 5f, 5 / 6f);

        (1 / back)
            .Should()
            .BeApproximately(6, 1e-5f, "a surface 5 m away whose back face lies 6 m away fills 5 m to 6 m");
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(1f)]
    public void ASheetsShareOfZeroOrOneEndsTheSlabAtTheSheetsOwnW(float share) =>
        Slab.SlabBack(0.2f, share).Should().Be(0.2f, "a sheet has no thickness of its own");

    [Fact]
    public void EachPixelsSlabRunsFromItsCentersWToItsCentersWTimesItsBackShare()
    {
        var slabs = PixelSlabs.FromInverseDepths(
            inverseDepths: [0.1f, 0.5f],
            backShares: [0.5f, SolidShare],
            width: 2,
            height: 1
        );

        Slab slab = slabs.SlabOf(1, 0);

        slab.Should().Be(new Slab(Near: 0.5f, Back: 0.5f * SolidShare));
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(1f)]
    public void ASheetPixelHoldsItsSlabFromItsCentersWToItsPlanesFarW(float share)
    {
        // With no back face (0), or with its own fragment as the nearest (1), the floor pixel is a sheet.
        PixelSlabs slabs = FloorSlabs(share);

        (_, float far) = slabs.Surface(32, 40)!.Value.Bounds;
        far.Should()
            .BeLessThan(slabs.CenterInverseDepth(32, 40), "the premise: the floor's plane recedes over the pixel");
        slabs.SlabOf(32, 40).Should().Be(new Slab(Near: slabs.CenterInverseDepth(32, 40), Back: far));
    }

    [Fact]
    public void AThinClosedPlateAtAGrazingAngleStillReachesItsPlanesFarW()
    {
        // A plate whose back face lies a thousandth deeper than its front, seen at the floor's grazing angle: its plane
        // recedes over the pixel by more than the plate is thick.
        const float plateShare = 0.999f;
        PixelSlabs slabs = FloorSlabs(plateShare);

        float center = slabs.CenterInverseDepth(32, 40);
        (_, float far) = slabs.Surface(32, 40)!.Value.Bounds;
        far.Should().BeLessThan(center * plateShare, "the premise: the plane recedes past the plate's back face");
        slabs.SlabOf(32, 40).Back.Should().Be(far);
    }

    [Fact]
    public void APlaneThatReachesBehindTheEyeAtTheScreensEdgeEndsThePixelsSlabAtTheEyeNotBehindIt()
    {
        // A wall that holds the view ray of a one-pixel screen to a ten-thousandth of a radian. That is past the edge-on
        // share, so its plane keeps its gradient, and every edge of the pixel is the screen's edge, so the plane reaches
        // it.
        CameraView camera = ScreenTesting.Camera(width: 1, height: 1);
        var normal = Vector3.Normalize(camera.Right - 1e-4f * camera.Forward);
        var slabs = PixelSlabs.Of(camera: camera, distances: [5f], geometricNormals: [normal], backShares: [0.5f]);

        PixelSurface surface = slabs.Surface(0, 0)!.Value;
        (MathF.Abs(surface.Gradient.X) * 0.5f)
            .Should()
            .BeGreaterThan(surface.CenterInverseDepth, "the premise: the plane passes behind the eye inside the pixel");
        slabs.SlabOf(0, 0).Back.Should().Be(0, "no point behind the eye is part of the slab");
    }

    [Fact]
    public void SkyAndBeyondTheScreenHoldTheSlabZeroAndZero()
    {
        var slabs = PixelSlabs.FromInverseDepths(
            inverseDepths: [0.1f, 0],
            backShares: [SolidShare, 0],
            width: 2,
            height: 1
        );

        slabs.SlabOf(1, 0).Should().Be(new Slab(Near: 0, Back: 0), "the pixel sees the sky");
        slabs.SlabOf(2, 0).Should().Be(new Slab(Near: 0, Back: 0), "no surface lies beyond the screen");
    }

    [Fact]
    public void TheSlabOfEveryPixelRunsFromItsCenterBackToNoFartherThanTheEyeOnARandomSceneWithRandomBackShares()
    {
        var random = new Random(11);
        CameraView camera = ScreenTesting.Camera(width: 61, height: 37, pitchDown: 0.2f);
        SceneRectangle[] scene =
        [
            .. Enumerable
                .Range(0, 12)
                .Select(_ => new SceneRectangle(
                    Center: new(Spread(random, 6), Spread(random, 3), -2 - 10 * random.NextSingle()),
                    HalfSide: new(Spread(random, 2), Spread(random, 1), Spread(random, 2)),
                    HalfOtherSide: new(Spread(random, 1), Spread(random, 2), Spread(random, 2))
                )),
        ];
        (float[] distances, Vector3[] normals) = ScreenTesting.Surfaces(camera, scene);
        // No back face at one pixel in four, a sheet's own fragment at one in eight, and a back face elsewhere.
        float[] backShares =
        [
            .. distances.Select(_ =>
                random.Next(8) switch
                {
                    0 or 1 => 0,
                    2 => 1,
                    _ => random.NextSingle(),
                }
            ),
        ];
        var slabs = PixelSlabs.Of(
            camera: camera,
            distances: distances,
            geometricNormals: normals,
            backShares: backShares
        );

        for (int y = 0; y < camera.Height; y++)
        for (int x = 0; x < camera.Width; x++)
        {
            Slab slab = slabs.SlabOf(x, y);
            slab.Near.Should().Be(slabs.CenterInverseDepth(x, y), "a slab starts at its pixel's center w");
            slab.Back.Should().BeInRange(0, slab.Near, "and ends behind it, but not behind the eye");
        }
        Enumerable
            .Range(0, camera.Width * camera.Height)
            .Count(pixel => slabs.Surface(pixel % camera.Width, pixel / camera.Width) is null)
            .Should()
            .BeInRange(1, camera.Width * camera.Height / 2, "the premise: rectangles before the sky");
    }

    [Fact]
    public void AFloorPixelWhoseNeighborsContinueItsPlaneBoundsThePlaneAtTheCornersOfItsSquare()
    {
        CameraView camera = FloorCamera;

        (float Near, float Far) bounds = ScreenTesting.Slabs(camera, Floor).Surface(32, 40)!.Value.Bounds;

        float[] corners = [.. Corners(32, 40).Select(corner => FloorInverseDepth(camera, corner))];
        bounds
            .Near.Should()
            .BeApproximately(corners.Max(), 1e-5f * corners.Max(), "the plane is nearest at a lower corner");
        bounds.Far.Should().BeApproximately(corners.Min(), 1e-5f * corners.Min(), "and farthest at an upper corner");
    }

    [Fact]
    public void TowardTheSkyAPixelsPlaneStopsAtItsCenterLine()
    {
        CameraView camera = FloorCamera;
        // The floor ends 20 m ahead, and the sky lies beyond its far edge.
        SceneRectangle[] floor = [new(new(0, -1.5f, -10), new(1_000, 0, 0), new(0, 0, 10))];
        PixelSlabs slabs = ScreenTesting.Slabs(camera, floor);
        int edge = Enumerable.Range(0, camera.Height).First(y => slabs.Surface(32, y) is not null);

        (float Near, float Far) bounds = slabs.Surface(32, edge)!.Value.Bounds;

        slabs.Surface(32, edge - 1).Should().BeNull("the row above the floor's far edge sees the sky");
        float centerLine = FloorInverseDepth(camera, new(32, edge + 0.5f));
        bounds
            .Far.Should()
            .BeApproximately(
                centerLine,
                1e-5f * centerLine,
                "past its center line the surface keeps the plane's value there"
            );
    }

    [Fact]
    public void AtTheScreensEdgeAPixelsPlaneReachesThePixelsEdge()
    {
        CameraView camera = FloorCamera;

        (float Near, float Far) bounds = ScreenTesting
            .Slabs(camera, Floor)
            .Surface(32, camera.Height - 1)!
            .Value.Bounds;

        float bottomEdge = FloorInverseDepth(camera, new(32, camera.Height));
        bounds.Near.Should().BeApproximately(bottomEdge, 1e-5f * bottomEdge, "no depth edge lies beyond the screen");
    }

    [Theory]
    [InlineData(0.008f, true)]
    [InlineData(-0.008f, true)]
    [InlineData(0.012f, false)]
    [InlineData(-0.012f, false)]
    public void ANeighborWithinOnePercentOfThePlaneInInverseDepthContinuesIt(float offPlane, bool continues)
    {
        CameraView camera = FloorCamera;
        (float[] distances, Vector3[] normals) = ScreenTesting.Surfaces(camera, Floor);
        // The neighbor above stands off the floor's plane by the share offPlane of its inverse depth.
        distances[39 * camera.Width + 32] /= 1 + offPlane;

        (float Near, float Far) bounds = PixelSlabs
            .Of(
                camera: camera,
                distances: distances,
                geometricNormals: normals,
                backShares: ScreenTesting.SheetShares(distances)
            )
            .Surface(32, 40)!
            .Value.Bounds;

        float reach = FloorInverseDepth(camera, new(32, continues ? 40 : 40.5f));
        bounds
            .Far.Should()
            .BeApproximately(
                reach,
                1e-5f * reach,
                "the plane reaches the pixel's top edge only toward a neighbor that continues it"
            );
    }

    [Fact]
    public void APlaneThatPassesTheCenterOfAFarNeighborByChanceStopsAtItsCenterLineTowardIt()
    {
        // A near pixel sees a steep surface whose plane runs through the center point of the wall pixel below it, as a
        // surface seen at a grazing angle can at its outline. The wall's plane faces the eye and never passes back
        // through the near pixel's center, so the two pixels see two surfaces with a depth edge between them.
        CameraView camera = ScreenTesting.Camera(width: 64, height: 48);
        SceneRectangle[] wall = [new(new(0, 0, -10), new(20, 0, 0), new(0, 20, 0))];
        (float[] distances, Vector3[] normals) = ScreenTesting.Surfaces(camera, wall);
        Vector3 nearPoint = Vector3.Normalize(camera.ViewRayThrough(new(20.5f, 30.5f))) * 5;
        Vector3 wallPoint = camera.ViewRayThrough(new(20.5f, 31.5f)) * 10;
        distances[30 * camera.Width + 20] = 5;
        normals[30 * camera.Width + 20] = Vector3.Normalize(Vector3.Cross(wallPoint - nearPoint, camera.Right));

        PixelSurface surface = PixelSlabs
            .Of(
                camera: camera,
                distances: distances,
                geometricNormals: normals,
                backShares: ScreenTesting.SheetShares(distances)
            )
            .Surface(20, 30)!
            .Value;

        surface
            .High.Y.Should()
            .Be(30.5f, "the plane stops at the center line toward a neighbor whose plane does not reach back");
    }

    [Fact]
    public void ANeighborBeyondTheImageContinuesASamplesPlane()
    {
        PixelPlane plane = FloorPlane(32, 40);

        plane.ContinuesInto(insideImage: false, neighbor: null).Should().BeTrue("no depth edge lies beyond the image");
    }

    [Fact]
    public void ANeighborThatSeesTheSkyDoesNotContinueASamplesPlane()
    {
        PixelPlane plane = FloorPlane(32, 40);

        plane.ContinuesInto(insideImage: true, neighbor: null).Should().BeFalse("the sky lies beyond every surface");
    }

    [Fact]
    public void APixelThatFacesTheEyeBoundsOnlyItsCentersInverseDepth()
    {
        CameraView camera = ScreenTesting.Camera(width: 64, height: 48);
        SceneRectangle[] wall = [new(new(0, 0, -10), new(20, 0, 0), new(0, 20, 0))];

        (float Near, float Far) bounds = ScreenTesting.Slabs(camera, wall).Surface(20, 30)!.Value.Bounds;

        bounds.Should().Be((0.1f, 0.1f), "a plane that faces the eye has one inverse depth over the pixel");
    }

    [Fact]
    public void TheCenterInverseDepthIsTheInverseDepthOfEachPixelsCenter()
    {
        CameraView camera = FloorCamera;

        float centerW = ScreenTesting.Slabs(camera, Floor).CenterInverseDepth(32, 41);

        float center = FloorInverseDepth(camera, new(32.5f, 41.5f));
        centerW.Should().BeApproximately(center, 1e-5f * center, "a pixel's slab starts at the center's w");
    }

    [Fact]
    public void TheCenterInverseDepthIsZeroForSkyAndBeyondTheScreen()
    {
        PixelSlabs slabs = ScreenTesting.Slabs(FloorCamera, Floor);

        slabs.CenterInverseDepth(32, 2).Should().Be(0, "the camera sees the sky above the horizon");
        slabs.CenterInverseDepth(-1, 41).Should().Be(0, "no surface lies beyond the screen's edge");
    }

    [Fact]
    public void AnEdgeOnPixelKeepsItsCentersInverseDepthOverItsWholeSquare()
    {
        // The screen's middle pixel sees the wall, but its geometric normal stands at a right angle to its view ray. Its
        // plane then holds that ray, and the plane's inverse depth would change without bound across the pixel.
        CameraView camera = ScreenTesting.Camera(width: 65, height: 49);
        SceneRectangle[] wall = [new(new(0, 0, -10), new(20, 0, 0), new(0, 20, 0))];
        (float[] distances, Vector3[] normals) = ScreenTesting.Surfaces(camera, wall);
        normals[24 * camera.Width + 32] = Vector3.UnitY;

        (float Near, float Far) bounds = PixelSlabs
            .Of(
                camera: camera,
                distances: distances,
                geometricNormals: normals,
                backShares: ScreenTesting.SheetShares(distances)
            )
            .Surface(32, 24)!
            .Value.Bounds;

        bounds.Should().Be((0.1f, 0.1f), "an edge-on plane keeps its center's inverse depth, with no gradient");
    }

    [Fact]
    public void APlaneStopsAtItsCenterLineTowardAnEdgeOnNeighbor()
    {
        // A wall that leans back, so that its inverse depth falls by about 0.24 % per row upward, well within 1 %. The
        // screen's middle pixel sees it with a normal at a right angle to its view ray: an edge-on plane, whose center
        // lies on the plane of the pixel below, and whose one inverse depth holds that pixel's center within 1 %.
        CameraView camera = ScreenTesting.Camera(width: 65, height: 49);
        SceneRectangle[] wall = [new(new(0, 0, -10), new(20, 0, 0), new(0, 20, -2))];
        (float[] distances, Vector3[] normals) = ScreenTesting.Surfaces(camera, wall);
        normals[24 * camera.Width + 32] = Vector3.UnitY;

        (float Near, float Far) bounds = PixelSlabs
            .Of(
                camera: camera,
                distances: distances,
                geometricNormals: normals,
                backShares: ScreenTesting.SheetShares(distances)
            )
            .Surface(32, 25)!
            .Value.Bounds;

        float centerLine = (float)(1 / ScreenTesting.DepthAlong(camera.ViewRayThrough(new(32.5f, 25.5f)), wall)!.Value);
        bounds
            .Far.Should()
            .BeApproximately(centerLine, 1e-5f * centerLine, "no plane continues into an edge-on neighbor");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheSlabsOfAFrameRefuseOneDistanceOrOneNormalTooFew(bool fewerDistances)
    {
        CameraView camera = FloorCamera;
        (float[] distances, Vector3[] normals) = ScreenTesting.Surfaces(camera, Floor);

        Action build = () =>
            PixelSlabs.Of(
                camera: camera,
                distances: fewerDistances ? distances[1..] : distances,
                geometricNormals: fewerDistances ? normals : normals[1..],
                backShares: ScreenTesting.SheetShares(distances)
            );

        build.Should().Throw<ArgumentException>("the slabs need one distance and one normal for each pixel");
    }

    [Fact]
    public void TheSlabsOfInverseDepthsRefuseOneBackShareTooFew()
    {
        float[] inverseDepths = [0.1f, 0.2f, 0.3f, 0.4f];

        Action build = () =>
            PixelSlabs.FromInverseDepths(
                inverseDepths: inverseDepths,
                backShares: Solid(inverseDepths).AsSpan(1),
                width: 2,
                height: 2
            );

        build.Should().Throw<ArgumentException>("the slabs need one back share for each pixel");
    }

    [Fact]
    public void TheSlabsOfAFrameRefuseOneBackShareTooFew()
    {
        CameraView camera = FloorCamera;
        (float[] distances, Vector3[] normals) = ScreenTesting.Surfaces(camera, Floor);

        Action build = () =>
            PixelSlabs.Of(
                camera: camera,
                distances: distances,
                geometricNormals: normals,
                backShares: ScreenTesting.SheetShares(distances).AsSpan(1)
            );

        build.Should().Throw<ArgumentException>("the slabs need one back share for each pixel");
    }

    /// <summary>The back share <see cref="SolidShare"/> for each pixel of <paramref name="inverseDepths"/>.</summary>
    private static float[] Solid(float[] inverseDepths) => [.. inverseDepths.Select(_ => SolidShare)];

    /// <summary>The slabs of <see cref="Floor"/> under <see cref="FloorCamera"/>, with one back share at every pixel.
    /// </summary>
    private static PixelSlabs FloorSlabs(float share)
    {
        CameraView camera = FloorCamera;
        (float[] distances, Vector3[] normals) = ScreenTesting.Surfaces(camera, Floor);
        return PixelSlabs.Of(
            camera: camera,
            distances: distances,
            geometricNormals: normals,
            backShares: [.. distances.Select(_ => share)]
        );
    }

    /// <summary>A random value from −<paramref name="half"/> to <paramref name="half"/>.</summary>
    private static float Spread(Random random, float half) => (2 * random.NextSingle() - 1) * half;

    /// <summary>The four corners of a pixel's square, in pixels.</summary>
    private static Vector2[] Corners(int x, int y) => [new(x, y), new(x + 1, y), new(x, y + 1), new(x + 1, y + 1)];

    /// <summary>The plane of the floor pixel (<paramref name="x"/>, <paramref name="y"/>) under <see cref="FloorCamera"/>.
    /// </summary>
    private static PixelPlane FloorPlane(int x, int y)
    {
        CameraView camera = FloorCamera;
        (float[] distances, Vector3[] normals) = ScreenTesting.Surfaces(camera, Floor);
        return PixelPlane.Of(x: x, y: y, distances: distances, geometricNormals: normals, camera: camera)!.Value;
    }

    /// <summary>The inverse view depth of the floor 1.5 m below the eye on the view ray through a screen position.</summary>
    private static float FloorInverseDepth(in CameraView camera, Vector2 position) =>
        (float)(1 / ScreenTesting.DepthAlong(camera.ViewRayThrough(position), Floor)!.Value);
}
