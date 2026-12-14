using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The tree that finds the point of an anchored mesh nearest to the camera (#97), against a search of every triangle.
/// </summary>
public sealed class TriangleTreeTests
{
    /// <summary>
    /// Random meshes, from one triangle to a few thousand, of free triangles, of slivers and of triangles without area,
    /// some far from the origin as a planet's are, and random points near them and far from them.
    /// </summary>
    [Fact]
    public void TheTreeFindsTheDistanceThatASearchOfEveryTriangleFinds()
    {
        var random = new Random(97);
        for (int mesh = 0; mesh < 200; mesh++)
        {
            int triangles = random.Next(1, mesh % 10 == 0 ? 4000 : 60);
            double spread = Math.Pow(10, random.Next(-1, 4));
            Vector3 middle = random.Next(3) == 0 ? new Vector3(0, 6.371e6f, 0) : Vector3.Zero;
            var positions = new Vector3[triangles * 3];
            for (int i = 0; i < positions.Length; i++)
            {
                Vector3 corner = middle + Point(random, spread);
                positions[i] = (i % 3, random.Next(8)) switch
                {
                    // A corner on the one before: a sliver or a triangle without area.
                    (> 0, 0) => positions[i - 1],
                    (2, 1) => positions[i - 1] + (positions[i - 1] - positions[i - 2]),
                    _ => corner,
                };
            }
            uint[] indices = [.. Enumerable.Range(0, positions.Length).Select(i => (uint)i)];
            TriangleTree tree = TriangleTree.Of(positions, indices)!;
            tree.AssertInvariants();
            for (int query = 0; query < 20; query++)
            {
                Double3 point = (Double3)(middle + Point(random, spread * Math.Pow(10, random.Next(-1, 3))));
                (Double3 found, double distance) = tree.Nearest(point);
                double searched = Searched(positions, point);
                double tolerance = 1e-9 * Math.Max(1, (double)middle.Length() + spread);
                distance.Should().BeApproximately(searched, tolerance, "mesh {0}, query {1}", mesh, query);
                (found - point).Length.Should().BeApproximately(distance, tolerance);
            }
        }
    }

    [Fact]
    public void AMeshWithoutATriangleHasNoTree() =>
        TriangleTree.Of([Vector3.Zero, Vector3.UnitX], [0, 1]).Should().BeNull();

    private static Vector3 Point(Random random, double spread) =>
        new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f) * (float)spread;

    /// <summary>The distance from <paramref name="point"/> to the nearest of all the triangles, one after the other.</summary>
    private static double Searched(Vector3[] positions, Double3 point)
    {
        double best = double.PositiveInfinity;
        for (int t = 0; t < positions.Length; t += 3)
            best = Math.Min(best, ToTriangle(p: point, a: positions[t], b: positions[t + 1], c: positions[t + 2]));
        return best;
    }

    /// <summary>
    /// The distance from <paramref name="p"/> to triangle (a, b, c): to its foot on the triangle's plane when the foot lies
    /// inside the triangle, else to the nearest of its three edges.
    /// </summary>
    private static double ToTriangle(Double3 p, Double3 a, Double3 b, Double3 c)
    {
        double edges = Math.Min(ToSegment(p, a, b), Math.Min(ToSegment(p, b, c), ToSegment(p, c, a)));
        Double3 normal = Double3.Cross(b - a, c - a);
        if (normal.LengthSquared == 0)
            return edges;
        normal = normal.Normalized();
        Double3 foot = p - normal * Double3.Dot(p - a, normal);
        bool inside =
            Double3.Dot(Double3.Cross(b - a, foot - a), normal) >= 0
            && Double3.Dot(Double3.Cross(c - b, foot - b), normal) >= 0
            && Double3.Dot(Double3.Cross(a - c, foot - c), normal) >= 0;
        return inside ? Math.Min(edges, (p - foot).Length) : edges;
    }

    private static double ToSegment(Double3 p, Double3 a, Double3 b)
    {
        Double3 ab = b - a;
        double t = ab.LengthSquared == 0 ? 0 : Math.Clamp(Double3.Dot(p - a, ab) / ab.LengthSquared, 0, 1);
        return (p - (a + ab * t)).Length;
    }
}
