using System.Numerics;

namespace Tertius.Rendering;

/// <summary>
/// The box of a mesh's triangles: <see cref="Min"/> and <see cref="Max"/> lie in the box's own axes, which
/// <see cref="Turn"/> turns into the mesh's space. <see cref="Of"/> turns the box to the mesh's principal axes where that
/// box is smaller, so a pane whose mesh holds its slant gets the box of the pane (#383).
/// </summary>
internal readonly record struct MeshBox(Vector3 Min, Vector3 Max)
{
    /// <summary>
    /// The side under which <see cref="Of"/> counts a box's side as this long when it compares two boxes' volumes, in
    /// meters, so that two flat boxes compare by their areas.
    /// </summary>
    internal const float LeastSide = 1e-3f;

    /// <summary>How much smaller than the box in the mesh's axes the turned box must be to replace it.</summary>
    private const float TurnedShare = 0.99f;

    /// <summary>The turn from the box's own axes into the mesh's space: identity for a box in the mesh's axes.</summary>
    public Quaternion Turn
    {
        get => field == default ? Quaternion.Identity : field;
        init;
    }

    /// <summary>
    /// The box of the corners of the whole triangles that <paramref name="indices"/> name in <paramref name="vertices"/>,
    /// or null for a mesh without a triangle: the box in the axes of the corners' covariance where its volume is less
    /// than <see cref="TurnedShare"/> of the box in the mesh's axes, else the box in the mesh's axes.
    /// </summary>
    public static MeshBox? Of(ReadOnlySpan<GpuVertex> vertices, ReadOnlySpan<uint> indices)
    {
        int corners = indices.Length / 3 * 3;
        if (corners == 0)
            return null;
        ReadOnlySpan<uint> used = indices[..corners];
        MeshBox aligned = Around(vertices: vertices, indices: used, turn: Quaternion.Identity);
        MeshBox turned = Around(vertices: vertices, indices: used, turn: PrincipalAxes(vertices, used));
        return turned.Volume() < TurnedShare * aligned.Volume() ? turned : aligned;
    }

    /// <summary>
    /// The box of this box's mesh scaled by <paramref name="scale"/> along the mesh's axes, in the mesh's space: its
    /// middle, the turn of its axes and its half sides. A scale that is the same along every axis, or a box in the mesh's
    /// axes, keeps the box a box in its own axes. Any other scale shears a turned box, so its box then lies in the mesh's
    /// axes around the sheared one.
    /// </summary>
    public (Vector3 Middle, Quaternion Turn, Vector3 Half) Scaled(Vector3 scale)
    {
        Vector3 middle = Vector3.Transform((Min + Max) / 2, Turn) * scale;
        Vector3 half = (Max - Min) / 2;
        float largest = MathF.Max(MathF.Abs(scale.X), MathF.Max(MathF.Abs(scale.Y), MathF.Abs(scale.Z)));
        float smallest = MathF.Min(MathF.Abs(scale.X), MathF.Min(MathF.Abs(scale.Y), MathF.Abs(scale.Z)));
        if (Turn == Quaternion.Identity)
            return (middle, Quaternion.Identity, Vector3.Abs(half * scale));
        if (largest - smallest <= 1e-5f * largest)
            return (middle, Turn, half * largest);
        Vector3 reach =
            Vector3.Abs(Vector3.Transform(half.X * Vector3.UnitX, Turn) * scale)
            + Vector3.Abs(Vector3.Transform(half.Y * Vector3.UnitY, Turn) * scale)
            + Vector3.Abs(Vector3.Transform(half.Z * Vector3.UnitZ, Turn) * scale);
        return (middle, Quaternion.Identity, reach);
    }

    private float Volume()
    {
        var side = Vector3.Max(Max - Min, new Vector3(LeastSide));
        return side.X * side.Y * side.Z;
    }

    private static MeshBox Around(ReadOnlySpan<GpuVertex> vertices, ReadOnlySpan<uint> indices, Quaternion turn)
    {
        var back = Quaternion.Conjugate(turn);
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        foreach (uint index in indices)
        {
            var corner = Vector3.Transform(vertices[(int)index].Position, back);
            min = Vector3.Min(min, corner);
            max = Vector3.Max(max, corner);
        }

        return new(min, max) { Turn = turn };
    }

    /// <summary>
    /// The turn whose axes are the eigenvectors of the covariance of the vertices that <paramref name="indices"/> name,
    /// each counted once, found by cyclic Jacobi rotations, as a right-handed rotation. Each vertex counts once, so the
    /// two corners that a quad's triangles share do not turn the axes toward the quad's diagonal.
    /// </summary>
    private static Quaternion PrincipalAxes(ReadOnlySpan<GpuVertex> vertices, ReadOnlySpan<uint> indices)
    {
        bool[] seen = new bool[vertices.Length];
        var used = new List<Vector3>();
        foreach (uint index in indices)
            if (!seen[index])
            {
                seen[index] = true;
                used.Add(vertices[(int)index].Position);
            }
        double mx = 0,
            my = 0,
            mz = 0;
        foreach (Vector3 p in used)
            (mx, my, mz) = (mx + p.X, my + p.Y, mz + p.Z);
        (mx, my, mz) = (mx / used.Count, my / used.Count, mz / used.Count);
        double[,] a = new double[3, 3];
        foreach (Vector3 p in used)
        {
            double[] d = [p.X - mx, p.Y - my, p.Z - mz];
            for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                a[i, j] += d[i] * d[j];
        }
        double[,] v = Eigenvectors(a);
        var e0 = new Vector3((float)v[0, 0], (float)v[1, 0], (float)v[2, 0]);
        var e1 = new Vector3((float)v[0, 1], (float)v[1, 1], (float)v[2, 1]);
        e0 = Vector3.Normalize(e0);
        e1 = Vector3.Normalize(e1 - Vector3.Dot(e1, e0) * e0);
        var e2 = Vector3.Cross(e0, e1);
        var rows = new Matrix4x4(
            m11: e0.X,
            m12: e0.Y,
            m13: e0.Z,
            m14: 0,
            m21: e1.X,
            m22: e1.Y,
            m23: e1.Z,
            m24: 0,
            m31: e2.X,
            m32: e2.Y,
            m33: e2.Z,
            m34: 0,
            m41: 0,
            m42: 0,
            m43: 0,
            m44: 1
        );
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(rows));
    }

    /// <summary>The eigenvectors of the symmetric 3 × 3 matrix <paramref name="a"/>, as the columns of the result.</summary>
    private static double[,] Eigenvectors(double[,] a)
    {
        double[,] v = new double[3, 3]
        {
            { 1, 0, 0 },
            { 0, 1, 0 },
            { 0, 0, 1 },
        };
        for (int sweep = 0; sweep < 50; sweep++)
        {
            double off = a[0, 1] * a[0, 1] + a[0, 2] * a[0, 2] + a[1, 2] * a[1, 2];
            double scale = a[0, 0] * a[0, 0] + a[1, 1] * a[1, 1] + a[2, 2] * a[2, 2];
            if (off <= 1e-24 * scale || off == 0)
                break;
            foreach ((int p, int q) in ((int P, int Q)[])[(0, 1), (0, 2), (1, 2)])
            {
                if (a[p, q] == 0)
                    continue;
                double theta = (a[q, q] - a[p, p]) / (2 * a[p, q]);
                double t = Math.Sign(theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                if (theta == 0)
                    t = 1;
                double c = 1 / Math.Sqrt(t * t + 1),
                    s = t * c;
                RotateColumns(matrix: a, first: p, second: q, cos: c, sin: s);
                RotateRows(matrix: a, first: p, second: q, cos: c, sin: s);
                RotateColumns(matrix: v, first: p, second: q, cos: c, sin: s);
            }
        }
        return v;
    }

    private static void RotateColumns(double[,] matrix, int first, int second, double cos, double sin)
    {
        for (int row = 0; row < 3; row++)
            (matrix[row, first], matrix[row, second]) = (
                cos * matrix[row, first] - sin * matrix[row, second],
                sin * matrix[row, first] + cos * matrix[row, second]
            );
    }

    private static void RotateRows(double[,] matrix, int first, int second, double cos, double sin)
    {
        for (int column = 0; column < 3; column++)
            (matrix[first, column], matrix[second, column]) = (
                cos * matrix[first, column] - sin * matrix[second, column],
                sin * matrix[first, column] + cos * matrix[second, column]
            );
    }
}
