using System.Numerics;

namespace Tertius.Rendering;

/// <summary>The probes of a forward object's lattice along each of its box's three axes (#383).</summary>
internal readonly record struct LatticeSize(int X, int Y, int Z)
{
    /// <summary>One probe, at the box's middle.</summary>
    public static readonly LatticeSize One = new(1, 1, 1);

    /// <summary>The probes in all.</summary>
    public int Count => X * Y * Z;
}

/// <summary>
/// The lattice of a forward object's reflection probes (#383, ForwardLightPass): each point of a wide pane reflects
/// what lies before that point, so the probes that its reflection reads must lie near it.
/// </summary>
internal static class ForwardLattice
{
    /// <summary>The spacing of the probes per m of the eye's distance to the object's box.</summary>
    internal const float SpacingPerDistance = 0.45f;

    /// <summary>The least eye distance that the spacing takes, in m: an eye inside or on the box spaces as from here.</summary>
    internal const float NearestEye = 0.1f;

    /// <summary>
    /// The hysteresis of a level: an axis steps down only when its target count falls below this share of the next
    /// lower level, and a step down keeps this share of margin above its target.
    /// </summary>
    internal const float Margin = 0.8f;

    /// <summary>
    /// The largest share of its middle half-extent that a box's thinnest half-extent can take and still count as a thin
    /// surface. A probe's rays start where they leave the box (<c>exitDistance</c> in forward_light.comp): a thick box,
    /// such as a hollow shell of many windows, skips past its interior, so it keeps one probe at its middle.
    /// </summary>
    internal const float FlatShare = 0.1f;

    /// <summary>
    /// The probe count that a thin surface's spacing floor targets: where <see cref="Spacing"/> would ask for more probes
    /// across the surface's area, the spacing rises to keep the probes proportional to both wide axes.
    /// </summary>
    internal const int TargetProbeBudget = 36;

    /// <summary>
    /// The counts that an axis can take. A thin surface keeps 1 probe along its thinnest axis and shares its budget across
    /// its two wide axes, so a long narrow pane can reach 12 along its length without starving it at 8.
    /// </summary>
    internal static ReadOnlySpan<int> Levels => [1, 2, 3, 4, 6, 8, 12];

    /// <summary>The spacing of the probes for an eye <paramref name="eyeDistance"/> m from the box, in m.</summary>
    public static float Spacing(float eyeDistance) => SpacingPerDistance * MathF.Max(eyeDistance, NearestEye);

    /// <summary>
    /// The spacing that a thin box of <paramref name="halfExtents"/> m takes at <paramref name="eyeDistance"/> m:
    /// <see cref="Spacing"/> raised to the floor of <see cref="TargetProbeBudget"/> probes across its two wide axes.
    /// </summary>
    public static float EffectiveSpacing(Vector3 halfExtents, float eyeDistance)
    {
        int thin = ThinAxis(halfExtents);
        (float wideA, float wideB) = WideAxes(halfExtents, thin);
        return MathF.Max(Spacing(eyeDistance), MathF.Sqrt(4 * wideA * wideB / TargetProbeBudget));
    }

    /// <summary>
    /// The lattice of a box of <paramref name="halfExtents"/> m seen from <paramref name="eyeDistance"/> m, which had
    /// <paramref name="last"/> in the last frame, or null for an object new to the view. A thick box, or one that holds
    /// the eye, keeps <see cref="LatticeSize.One"/>; a thin surface puts probes across its two wide axes and 1 along its
    /// thinnest axis.
    /// </summary>
    public static LatticeSize Choose(Vector3 halfExtents, float eyeDistance, LatticeSize? last)
    {
        if (eyeDistance <= 0)
            return LatticeSize.One;
        int thin = ThinAxis(halfExtents);
        (float thinnest, float middle) = ThinAndMiddle(halfExtents, thin);
        if (middle <= 0 || thinnest > FlatShare * middle)
            return LatticeSize.One;
        float spacing = EffectiveSpacing(halfExtents, eyeDistance);
        return new LatticeSize(
            X: thin == 0 ? 1 : AxisLevel(target: 2 * halfExtents.X / spacing, last: last?.X),
            Y: thin == 1 ? 1 : AxisLevel(target: 2 * halfExtents.Y / spacing, last: last?.Y),
            Z: thin == 2 ? 1 : AxisLevel(target: 2 * halfExtents.Z / spacing, last: last?.Z)
        );
    }

    private static int ThinAxis(Vector3 half)
    {
        if (half.X <= half.Y && half.X <= half.Z)
            return 0;
        return half.Y <= half.Z ? 1 : 2;
    }

    private static (float WideA, float WideB) WideAxes(Vector3 half, int thin) =>
        thin switch
        {
            0 => (half.Y, half.Z),
            1 => (half.X, half.Z),
            _ => (half.X, half.Y),
        };

    private static (float Thinnest, float Middle) ThinAndMiddle(Vector3 half, int thin) =>
        thin switch
        {
            0 => (half.X, MathF.Min(half.Y, half.Z)),
            1 => (half.Y, MathF.Min(half.X, half.Z)),
            _ => (half.Z, MathF.Min(half.X, half.Y)),
        };

    /// <summary>
    /// The count along an axis that asks for <paramref name="target"/> probes, the extent over the spacing, which had
    /// <paramref name="last"/> in the last frame: the fewest level that reaches the target, kept while the target stays
    /// between <see cref="Margin"/> of the next lower level and the count. A step down keeps that margin.
    /// </summary>
    private static int AxisLevel(float target, int? last)
    {
        if (last is not { } kept || target > kept)
            return LevelFor(target);
        if (target >= Margin * LevelBelow(kept))
            return kept;
        return LevelFor(target / Margin);
    }

    /// <summary>The fewest level that reaches <paramref name="target"/>, or the largest.</summary>
    private static int LevelFor(float target)
    {
        foreach (int level in Levels)
            if (level >= target)
                return level;
        return Levels[^1];
    }

    /// <summary>The next lower level than <paramref name="count"/>, or 0 below the first.</summary>
    private static int LevelBelow(int count)
    {
        int below = 0;
        foreach (int level in Levels)
            if (level < count)
                below = level;
        return below;
    }

    /// <summary>
    /// The distance from the eye, at the origin, to the box of middle <paramref name="middle"/> whose unit axes are the xyz
    /// of <paramref name="axisX"/>, <paramref name="axisY"/> and <paramref name="axisZ"/>, with its half extents in w.
    /// 0 when the eye is inside the box.
    /// </summary>
    public static float EyeDistance(Vector3 middle, Vector4 axisX, Vector4 axisY, Vector4 axisZ)
    {
        static float Outside(Vector3 eye, Vector4 axis)
        {
            float along = Vector3.Dot(eye, new Vector3(axis.X, axis.Y, axis.Z));
            return MathF.Max(MathF.Abs(along) - axis.W, 0);
        }
        Vector3 eye = -middle;
        var outside = new Vector3(Outside(eye, axisX), Outside(eye, axisY), Outside(eye, axisZ));
        return outside.Length();
    }

    /// <summary>
    /// The place of probe <paramref name="index"/> of a lattice of <paramref name="size"/> on a box of
    /// <paramref name="halfExtents"/>, along the box's axes from its middle, in m. The probes sit at the middles of equal
    /// parts of the box, x fastest, then y, then z.
    /// </summary>
    public static Vector3 ProbeOffset(LatticeSize size, Vector3 halfExtents, int index)
    {
        static float Along(int i, int count, float half) => half * ((2 * i + 1) / (float)count - 1);
        return new Vector3(
            Along(index % size.X, size.X, halfExtents.X),
            Along(index / size.X % size.Y, size.Y, halfExtents.Y),
            Along(index / (size.X * size.Y), size.Z, halfExtents.Z)
        );
    }
}
