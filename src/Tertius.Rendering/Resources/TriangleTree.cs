using System.Numerics;

namespace Tertius.Rendering;

/// <summary>
/// A tree of boxes over a mesh's triangles, in doubles, that finds the point of the triangles nearest to a point (#97).
/// The renderer keeps one for each anchored mesh, whose anchor follows the camera (GeometryStore.Anchors.cs).
/// </summary>
/// <remarks>
/// Each node holds the box of its triangles. A leaf holds at most <see cref="LeafSize"/> triangles, a run of
/// <see cref="corners"/>. An inner node's two children split its triangles at the median of their middles along the
/// longest side of the box of those middles. A search walks the nearer child first and skips a node whose box lies
/// farther than the nearest triangle found so far.
/// <para>
/// Invariants, checked by <see cref="AssertInvariants"/>:
/// <list type="bullet">
/// <item>Every node's box holds every corner of every triangle under it.</item>
/// <item>The leaves' runs cover every triangle once.</item>
/// </list>
/// </para>
/// </remarks>
internal sealed class TriangleTree
{
    private const int LeafSize = 4;

    /// <summary>The triangles' corners, three for each triangle, in the order of the leaves' runs.</summary>
    private readonly Double3[] corners;

    private readonly Node[] nodes;

    /// <param name="First">A leaf's first triangle, or an inner node's first child; the second child follows it.</param>
    /// <param name="Count">A leaf's count of triangles, or 0 for an inner node.</param>
    private readonly record struct Node(Double3 Min, Double3 Max, int First, int Count);

    private TriangleTree(Double3[] corners, Node[] nodes)
    {
        this.corners = corners;
        this.nodes = nodes;
    }

    /// <summary>How many triangles the tree holds.</summary>
    public int TriangleCount => corners.Length / 3;

    /// <summary>
    /// The tree of the whole triangles that <paramref name="indices"/> name in <paramref name="positions"/>, or null for
    /// a mesh without a triangle.
    /// </summary>
    public static TriangleTree? Of(ReadOnlySpan<Vector3> positions, ReadOnlySpan<uint> indices)
    {
        int count = indices.Length / 3;
        if (count == 0)
            return null;
        var triangles = new Double3[count * 3];
        for (int i = 0; i < triangles.Length; i++)
            triangles[i] = positions[(int)indices[i]];
        int[] order = [.. Enumerable.Range(0, count)];
        var middles = new Double3[count];
        for (int t = 0; t < count; t++)
            middles[t] = (triangles[3 * t] + triangles[3 * t + 1] + triangles[3 * t + 2]) / 3;
        // A tree of n leaves has 2n − 1 nodes, and a leaf holds at least one triangle.
        var nodes = new Node[2 * count];
        int nodeCount = 1;
        Build(node: 0, start: 0, end: count);
        var sorted = new Double3[triangles.Length];
        for (int i = 0; i < count; i++)
        {
            sorted[3 * i] = triangles[3 * order[i]];
            sorted[3 * i + 1] = triangles[3 * order[i] + 1];
            sorted[3 * i + 2] = triangles[3 * order[i] + 2];
        }
        return new TriangleTree(corners: sorted, nodes: nodes[..nodeCount]);

        void Build(int node, int start, int end)
        {
            var min = new Double3(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity);
            Double3 max = -min;
            Double3 middleMin = min;
            Double3 middleMax = max;
            for (int i = start; i < end; i++)
            {
                int t = order[i];
                for (int corner = 0; corner < 3; corner++)
                {
                    min = Min(min, triangles[3 * t + corner]);
                    max = Max(max, triangles[3 * t + corner]);
                }
                middleMin = Min(middleMin, middles[t]);
                middleMax = Max(middleMax, middles[t]);
            }
            if (end - start <= LeafSize)
            {
                nodes[node] = new(Min: min, Max: max, First: start, Count: end - start);
                return;
            }
            Double3 extent = middleMax - middleMin;
            int axis = (extent.X >= extent.Y && extent.X >= extent.Z, extent.Y >= extent.Z) switch
            {
                (true, _) => 0,
                (false, true) => 1,
                (false, false) => 2,
            };
            int half = (start + end) / 2;
            Array.Sort(
                array: order,
                index: start,
                length: end - start,
                comparer: Comparer<int>.Create((a, b) => Along(middles[a], axis).CompareTo(Along(middles[b], axis)))
            );
            int first = nodeCount;
            nodeCount += 2;
            nodes[node] = new(Min: min, Max: max, First: first, Count: 0);
            Build(node: first, start: start, end: half);
            Build(node: first + 1, start: half, end: end);
        }
    }

    /// <summary>The point of the triangles nearest to <paramref name="query"/>, and its distance from it.</summary>
    public (Double3 Point, double Distance) Nearest(Double3 query)
    {
        double best = double.PositiveInfinity;
        Double3 bestPoint = default;
        Span<int> stack = stackalloc int[64];
        int depth = 0;
        stack[depth++] = 0;
        while (depth > 0)
        {
            Node node = nodes[stack[--depth]];
            if (BoxDistanceSquared(query, node.Min, node.Max) >= best)
                continue;
            if (node.Count > 0)
            {
                for (int t = node.First; t < node.First + node.Count; t++)
                {
                    Double3 point = NearestOnTriangle(
                        p: query,
                        a: corners[3 * t],
                        b: corners[3 * t + 1],
                        c: corners[3 * t + 2]
                    );
                    double squared = (point - query).LengthSquared;
                    if (squared < best)
                    {
                        best = squared;
                        bestPoint = point;
                    }
                }
                continue;
            }
            Node left = nodes[node.First];
            Node right = nodes[node.First + 1];
            bool leftNearer =
                BoxDistanceSquared(query, left.Min, left.Max) <= BoxDistanceSquared(query, right.Min, right.Max);
            // The nearer child goes on top, so the search walks it first.
            stack[depth++] = leftNearer ? node.First + 1 : node.First;
            stack[depth++] = leftNearer ? node.First : node.First + 1;
        }
        return (bestPoint, Math.Sqrt(best));
    }

    /// <summary>Checks the invariants of the class remarks. A failure is a bug of the tree.</summary>
    public void AssertInvariants()
    {
        int[] covered = new int[TriangleCount];
        Check(0);
        Contract.Invariant(Array.TrueForAll(covered, count => count == 1));

        // A child's box lies inside its parent's, so a corner inside its leaf's box lies inside every box above it.
        void Check(int n)
        {
            Node node = nodes[n];
            if (node.Count > 0)
            {
                for (int t = node.First; t < node.First + node.Count; t++)
                {
                    covered[t]++;
                    for (int corner = 0; corner < 3; corner++)
                        Contract.Invariant(InBox(corners[3 * t + corner], node.Min, node.Max));
                }
                return;
            }
            for (int child = node.First; child < node.First + 2; child++)
            {
                Contract.Invariant(
                    InBox(nodes[child].Min, node.Min, node.Max) && InBox(nodes[child].Max, node.Min, node.Max)
                );
                Check(child);
            }
        }
    }

    private static bool InBox(Double3 p, Double3 min, Double3 max) =>
        p.X >= min.X && p.Y >= min.Y && p.Z >= min.Z && p.X <= max.X && p.Y <= max.Y && p.Z <= max.Z;

    private static double Along(Double3 v, int axis) =>
        axis switch
        {
            0 => v.X,
            1 => v.Y,
            _ => v.Z,
        };

    private static Double3 Min(Double3 a, Double3 b) => new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));

    private static Double3 Max(Double3 a, Double3 b) => new(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z));

    private static double BoxDistanceSquared(Double3 p, Double3 min, Double3 max)
    {
        double dx = Math.Max(Math.Max(min.X - p.X, 0), p.X - max.X);
        double dy = Math.Max(Math.Max(min.Y - p.Y, 0), p.Y - max.Y);
        double dz = Math.Max(Math.Max(min.Z - p.Z, 0), p.Z - max.Z);
        return dx * dx + dy * dy + dz * dz;
    }

    /// <summary>The point of triangle (a, b, c) nearest to <paramref name="p"/>, by its regions (Ericson, Real-Time Collision Detection, 5.1.5).</summary>
    internal static Double3 NearestOnTriangle(Double3 p, Double3 a, Double3 b, Double3 c)
    {
        Double3 ab = b - a,
            ac = c - a,
            ap = p - a;
        // A triangle without area has no inside, and its nearest point lies on one of its edges. The regions below
        // would divide 0 by 0 for two equal corners.
        if (Double3.Cross(ab, ac).LengthSquared == 0)
            return Nearer(p: p, x: OnSegment(p, a, b), y: Nearer(p: p, x: OnSegment(p, b, c), y: OnSegment(p, c, a)));
        double d1 = Double3.Dot(ab, ap),
            d2 = Double3.Dot(ac, ap);
        if (d1 <= 0 && d2 <= 0)
            return a;
        Double3 bp = p - b;
        double d3 = Double3.Dot(ab, bp),
            d4 = Double3.Dot(ac, bp);
        if (d3 >= 0 && d4 <= d3)
            return b;
        double vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0)
            return a + ab * (d1 / (d1 - d3));
        Double3 cp = p - c;
        double d5 = Double3.Dot(ab, cp),
            d6 = Double3.Dot(ac, cp);
        if (d6 >= 0 && d5 <= d6)
            return c;
        double vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0)
            return a + ac * (d2 / (d2 - d6));
        double va = d3 * d6 - d5 * d4;
        if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0)
            return b + (c - b) * ((d4 - d3) / (d4 - d3 + (d5 - d6)));
        double denominator = 1 / (va + vb + vc);
        return a + ab * (vb * denominator) + ac * (vc * denominator);
    }

    /// <summary>Whichever of <paramref name="x"/> and <paramref name="y"/> lies nearer to <paramref name="p"/>.</summary>
    private static Double3 Nearer(Double3 p, Double3 x, Double3 y) =>
        (x - p).LengthSquared <= (y - p).LengthSquared ? x : y;

    /// <summary>The point of segment (a, b) nearest to <paramref name="p"/>.</summary>
    private static Double3 OnSegment(Double3 p, Double3 a, Double3 b)
    {
        Double3 ab = b - a;
        double length = ab.LengthSquared;
        return length > 0 ? a + ab * Math.Clamp(Double3.Dot(p - a, ab) / length, 0, 1) : a;
    }
}
