using System.Numerics;

namespace Tertius.Rendering;

/// <summary>
/// The parts of the light volume's far cones (volume.glsl, THE TURNED LINES), as the shaders define them, and the table
/// of each part's line that the sweeps take. Each of the 32 cones splits into k × k parts by two coordinates across the
/// cone's source: its tangent toward the horizon and its tangent upward. Each coordinate runs over
/// [−<see cref="TangentReach"/>, <see cref="TangentReach"/>] in k equal steps, and a direction past either end counts in
/// the part at that end.
/// </summary>
internal static class FarLightParts
{
    /// <summary>The most parts of a cone: <see cref="RendererOptions.MaxFarLightPartsPerAxis"/> squared.</summary>
    public const int MaxParts = RendererOptions.MaxFarLightPartsPerAxis * RendererOptions.MaxFarLightPartsPerAxis;

    /// <summary>
    /// The tangent coordinate at the outer edge of a cone's parts. The cones reach about 0.36 from their sources, so the
    /// parts of a tilted cone each hold some of its directions (docs/research/issue-208, the turned lines).
    /// </summary>
    public const float TangentReach = 0.36f;

    private const int Directions = 32;

    /// <summary>The step of direction <paramref name="d"/>: the way its light travels (volume.glsl, directionStep).</summary>
    public static Vector3 StepOf(int d)
    {
        int octant = d / 4;
        int major = d % 4;
        var v = Vector3.One;
        if (major < 3)
            v[major] = 3;
        return v * new Vector3(1 - 2 * (octant & 1), 1 - 2 * ((octant >> 1) & 1), 1 - 2 * (octant >> 2));
    }

    /// <summary>The source of direction <paramref name="d"/>: the unit direction that its light comes from.</summary>
    public static Vector3 SourceOf(int d) => -Vector3.Normalize(StepOf(d));

    /// <summary>The direction whose cone holds the unit vector <paramref name="w"/> (volume.glsl, directionFrom).</summary>
    public static int DirectionFrom(Vector3 w)
    {
        Vector3 a = Vector3.Abs(w);
        float most = MathF.Max(a.X, MathF.Max(a.Y, a.Z));
        float sum = a.X + a.Y + a.Z;
        int octant = (w.X > 0 ? 1 : 0) | (w.Y > 0 ? 2 : 0) | (w.Z > 0 ? 4 : 0);
        if (sum * 0.57735027f >= (sum + 2 * most) * 0.30151134f)
            return octant * 4 + 3;
        if (a.X == most)
            return octant * 4;
        if (a.Y == most)
            return octant * 4 + 1;
        return octant * 4 + 2;
    }

    /// <summary>
    /// The two tangents across direction <paramref name="d"/>'s source: the first is horizontal, the second lies in the
    /// vertical plane of the source. No source is vertical.
    /// </summary>
    public static (Vector3 Across, Vector3 Up) TangentsOf(int d)
    {
        Vector3 source = SourceOf(d);
        var across = Vector3.Normalize(Vector3.Cross(source, Vector3.UnitY));
        return (across, Vector3.Cross(source, across));
    }

    /// <summary>
    /// The part of direction <paramref name="d"/>'s cone that holds the unit vector <paramref name="w"/>, from 0 to
    /// <paramref name="partsPerAxis"/>² − 1: <c>column * partsPerAxis + row</c>, the column along the horizontal tangent
    /// and the row along the other.
    /// </summary>
    public static int PartOf(int d, Vector3 w, int partsPerAxis)
    {
        (Vector3 across, Vector3 up) = TangentsOf(d);
        return Step(Vector3.Dot(w, across)) * partsPerAxis + Step(Vector3.Dot(w, up));

        int Step(float tangent) =>
            Math.Clamp((int)((tangent / TangentReach + 1) / 2 * partsPerAxis), 0, partsPerAxis - 1);
    }

    /// <summary>
    /// A part's line for the sweep (volume_sweep.comp): the slopes of the part's mean travel direction along the two minor
    /// axes of its direction's sweep, over its slope along the major axis, each clamped to [0, 1] on the side of the
    /// direction's own step, and the part's share of its cone's solid angle. An empty part has the share 0.
    /// </summary>
    public readonly record struct Line(float ShiftU, float ShiftV, float Share);

    /// <summary>
    /// The lines of every part of every cone, at <c>d * MaxParts + part</c>, for <paramref name="partsPerAxis"/> parts
    /// per axis. Each part's mean direction weighs its directions by their solid angle, over the texels of a cube of
    /// <paramref name="faceSize"/> texels a side.
    /// </summary>
    public static Line[] Lines(int partsPerAxis, int faceSize = 256)
    {
        var sums = new Vector3[Directions * MaxParts];
        var angles = new double[Directions * MaxParts];
        var cones = new double[Directions];
        for (int face = 0; face < CubeFaces.Count; face++)
        for (int y = 0; y < faceSize; y++)
        for (int x = 0; x < faceSize; x++)
        {
            var w = Vector3.Normalize(
                CubeFaces.Direction((CubeFace)face, (x + 0.5f) / faceSize, (y + 0.5f) / faceSize)
            );
            double angle = CubeFaces.TexelSolidAngle(x, y, faceSize);
            int d = DirectionFrom(w);
            int at = d * MaxParts + PartOf(d, w, partsPerAxis);
            sums[at] += (float)angle * w;
            angles[at] += angle;
            cones[d] += angle;
        }

        var lines = new Line[Directions * MaxParts];
        for (int d = 0; d < Directions; d++)
        {
            Vector3 step = StepOf(d);
            int axis = MajorAxis(step);
            int u = (axis + 1) % 3,
                v = (axis + 2) % 3;
            for (int part = 0; part < MaxParts; part++)
            {
                int at = d * MaxParts + part;
                if (angles[at] == 0)
                    continue;
                // The light travels against the directions that it comes from.
                Vector3 travel = -sums[at];
                float along = travel[axis] * MathF.Sign(step[axis]);
                lines[at] = new(
                    ShiftU: Math.Clamp(travel[u] * MathF.Sign(step[u]) / along, 0, 1),
                    ShiftV: Math.Clamp(travel[v] * MathF.Sign(step[v]) / along, 0, 1),
                    Share: (float)(angles[at] / cones[d])
                );
            }
        }
        return lines;
    }

    /// <summary>The axis of a step's largest component, the first of a tie (volume.glsl, majorAxis).</summary>
    private static int MajorAxis(Vector3 step)
    {
        Vector3 m = Vector3.Abs(step);
        if (m.X >= MathF.Max(m.Y, m.Z))
            return 0;
        if (m.Y >= m.Z)
            return 1;
        return 2;
    }
}
