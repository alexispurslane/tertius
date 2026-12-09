using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE BUNDLE in volume.glsl (#185): a corner's line in the read stands for the bundle of lines from the line's start to
/// the corner's cell. Where the bundle crosses a plane, it covers a box of the plane's mask as wide as the corner's cell
/// times the crossing's distance from the start over the line's length, stretched along the line's way across the plane.
/// The box's penumbra spreads outward from the read's contour as the box widens, and the bundle never passes more of a
/// plane than its bare line does. The box's block fades as the plane nears the corner's field point, and a plane's
/// shadow fades out over the seam margin past its cell. No GPU needed: the C#
/// copy (VolumePlanes) walks one plane through the center of the 0.25 m grid's cell (5, 5, 5), facing +z. Places are in
/// cells of that grid.
/// </summary>
public sealed class LightVolumeBundleTests
{
    // The plane's cell, and the height of its plane, through the cell's center.
    private static readonly (int X, int Y, int Z) Cell = (5, 5, 5);
    private const float PlaneZ = 5.5f;

    // The mask's left half: the columns over x from 5 to 5.5, at every y.
    private const uint LeftHalf = 0x3333;
    private const uint Full = 0xffff;

    // A corner's cell, in cells of the grid.
    private static readonly VolumePlanes.Bundle OneCell = new(Corner: 1, From: 0, Span: 1);

    private static uint[] OnePlane(uint mask)
    {
        var planes = new uint[VolumePlanes.CentersStart + 3 * 14024];
        int cell = VolumePlanes.CellOf(level: 0, c: Cell);
        (uint x, uint y) = VolumePlanes.Pack(new(Normal: Vector3.UnitZ, Offset: 0, Facing: 4, Mask: mask));
        planes[2 * cell * VolumePlanes.PlanesPerCell] = x;
        planes[2 * cell * VolumePlanes.PlanesPerCell + 1] = y;
        planes[VolumePlanes.CentersStart + 3 * cell] = mask;
        return planes;
    }

    // The share that passes the planes along the line from `a` to `b`.
    private static float Pass(uint[] planes, Vector3 a, Vector3 b, VolumePlanes.Bundle bundle) =>
        VolumePlanes.BundleTransmission(planes: planes, level: 0, a: a, b: b, bundle: bundle, slab: VolumePlanes.Slab);

    // How far, in cells along x, the share that passes a line moves from 0.9 to 0.1 as the line's crossing of the plane
    // moves over the left half's edge, at x = 5.5: `line` gives the line's ends for a crossing at x.
    private static float PenumbraWidth(uint[] planes, Func<float, (Vector3 A, Vector3 B)> line, VolumePlanes.Bundle bundle)
    {
        const int Steps = 2000;
        float width = 0;
        for (int i = 0; i < Steps; i++)
        {
            float x = 5.05f + 0.9f * (i + 0.5f) / Steps;
            (Vector3 a, Vector3 b) = line(x);
            float pass = Pass(planes: planes, a: a, b: b, bundle: bundle);
            if (pass is > 0.1f and < 0.9f)
                width += 0.9f / Steps;
        }
        return width;
    }

    [Fact]
    public void ABoxOfHalfAColumnReadsTheMasksBilinearCover()
    {
        var random = new Random(185);
        for (int i = 0; i < 4000; i++)
        {
            uint mask = (uint)random.Next(1 << 16);
            float u = -0.125f + 1.25f * random.NextSingle();
            float v = -0.125f + 1.25f * random.NextSingle();
            VolumePlanes
                .BoxCover(mask: mask, u: u, v: v, ru: 0.5f, rv: 0.5f)
                .Should()
                .BeApproximately(VolumePlanes.Cover(mask, u, v), 1e-5f, $"mask {mask:x4} at ({u}, {v})");
        }
    }

    [Fact]
    public void AWideBoxReadsTheShareOfTheCellThatTheMaskCovers()
    {
        VolumePlanes
            .BoxCover(mask: LeftHalf, u: 0.5f, v: 0.5f, ru: 8, rv: 8)
            .Should()
            .BeApproximately(0.5f, 1e-5f, "the left half covers half the cell");
        VolumePlanes
            .BoxCover(mask: 0xf000, u: 0.5f, v: 0.5f, ru: 8, rv: 8)
            .Should()
            .BeApproximately(0.25f, 1e-5f, "the box ends at the cell's faces, so the top row counts as a quarter of it");
    }

    [Fact]
    public void AWideBundlesPenumbraSpreadsOutwardFromTheReadsContour()
    {
        foreach (float r in new[] { 0.5f, 2, 8 })
            VolumePlanes
                .CoverTransmission(cover: VolumePlanes.CoverEdge + VolumePlanes.CoverBand, r: r)
                .Should()
                .Be(0, $"at the read's contour a bundle {r} columns wide passes nothing, as a bare line does");
        VolumePlanes
            .CoverTransmission(cover: 0.2f, r: 8)
            .Should()
            .BeLessThan(0.9f, "a wide box that the mask covers a fifth of still lies in the penumbra");
        VolumePlanes
            .CoverTransmission(cover: 0.2f, r: 0.5f)
            .Should()
            .Be(1, "a bare line past the touch contour passes whole");
        VolumePlanes
            .CoverTransmission(cover: 0.5f, r: 0.5f)
            .Should()
            .Be(VolumePlanes.Transmission(mask: LeftHalf, u: 0.5f, v: 0.5f), "a bundle of half a column is a line");
    }

    [Fact]
    public void ABundleNeverPassesMoreOfAPlaneThanItsBareLine()
    {
        var random = new Random(1185);
        for (int i = 0; i < 2000; i++)
        {
            uint[] planes = OnePlane((uint)random.Next(1 << 16));
            var crossing = new Vector3(5 + random.NextSingle(), 5 + random.NextSingle(), PlaneZ);
            var way = new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, 1);
            Vector3 a = crossing - 3 * way;
            Vector3 b = crossing + way;
            Pass(planes: planes, a: a, b: b, bundle: new(Corner: 4, From: 0, Span: 1))
                .Should()
                .BeLessThanOrEqualTo(
                    VolumePlanes.SegmentTransmission(planes: planes, level: 0, a: a, b: b) + 1e-6f,
                    $"a line crossing at {crossing} along {way}"
                );
        }
    }

    [Fact]
    public void TheBundlesPenumbraWidensWithTheCrossingsDistanceFromTheStart()
    {
        uint[] planes = OnePlane(LeftHalf);

        float near = PenumbraWidth(planes, x => (new(x, 5.5f, PlaneZ - 0.1f), new(x, 5.5f, PlaneZ + 3.9f)), OneCell);
        float far = PenumbraWidth(planes, x => (new(x, 5.5f, PlaneZ - 3), new(x, 5.5f, PlaneZ + 1)), OneCell);

        far.Should().BeGreaterThan(4 * near, "at 3/4 of the line, the bundle is 3/4 of the corner's cell wide");
        far.Should().BeLessThan(0.75f, "the penumbra lies within the corner's cell as the start sees it");
    }

    [Fact]
    public void ABundleThatCrossesAPlaneSlantwiseCoversABoxStretchedAlongItsWayAcrossThePlane()
    {
        uint[] planes = OnePlane(LeftHalf);

        float square = PenumbraWidth(planes, x => (new(x, 5.5f, PlaneZ - 3), new(x, 5.5f, PlaneZ + 1)), OneCell);
        float alongX = PenumbraWidth(
            planes,
            x => (new(x - 3, 5.5f, PlaneZ - 3), new(x + 1, 5.5f, PlaneZ + 1)),
            OneCell
        );
        float alongY = PenumbraWidth(
            planes,
            x => (new(x, 5.5f - 3, PlaneZ - 3), new(x, 5.5f + 1, PlaneZ + 1)),
            OneCell
        );

        alongX.Should().BeGreaterThan(1.25f * square, "a line at 45° along x spreads its box by √2 along x");
        alongY.Should().BeApproximately(square, 0.01f, "a line at 45° along y spreads its box along y alone");
    }

    [Fact]
    public void ABundlesBlockPastAPlanesContourFadesAsThePlaneNearsTheCornersFieldPoint()
    {
        uint[] planes = OnePlane(LeftHalf);
        // The line crosses the plane at x = 5.6, past the left half's contour, where the bare line passes whole.
        float PassWithEndAbove(float height) =>
            Pass(planes: planes, a: new(5.6f, 5.5f, PlaneZ - 3), b: new(5.6f, 5.5f, PlaneZ + height), bundle: OneCell);

        VolumePlanes
            .SegmentTransmission(planes: planes, level: 0, a: new(5.6f, 5.5f, PlaneZ - 3), b: new(5.6f, 5.5f, PlaneZ + 0.5f))
            .Should()
            .Be(1, "the bare line passes the plane past its contour");
        PassWithEndAbove(0.5f).Should().BeLessThan(0.5f, "the bundle's box lies half on the left half");
        PassWithEndAbove(0.125f)
            .Should()
            .BeApproximately(PassWithEndAbove(0.5f), 0.05f, "an eighth of a cell past the plane, the box blocks whole");
        PassWithEndAbove(1f / 16).Should().BeInRange(0.3f, 0.8f, "the box's block grows over an eighth of the cell");
        PassWithEndAbove(0.001f).Should().BeGreaterThan(0.95f, "a plane through the field point hides none of its cell");
    }

    [Fact]
    public void APlanesShadowFadesOutOverTheSeamMarginPastItsCell()
    {
        uint[] planes = OnePlane(Full);
        float PassCrossingAt(float x) =>
            VolumePlanes.BundleTransmission(
                planes: planes,
                level: 0,
                a: new Vector3(x, 5.5f, PlaneZ) - 0.2f * new Vector3(1, 0, 1),
                b: new Vector3(x, 5.5f, PlaneZ) + 0.2f * new Vector3(1, 0, 1),
                bundle: VolumePlanes.Bundle.None,
                slab: 0
            );

        PassCrossingAt(5.99f).Should().Be(0, "inside its cell, the full mask blocks the line whole");
        PassCrossingAt(6.15f).Should().Be(1, "past the seam margin, the plane does not block");
        float largestChange = Enumerable
            .Range(0, 300)
            .Select(i => MathF.Abs(PassCrossingAt(6 + 0.15f * (i + 1) / 300) - PassCrossingAt(6 + 0.15f * i / 300)))
            .Max();
        largestChange.Should().BeLessThan(0.05f, "the block fades out as the crossing leaves the cell");
    }
}
