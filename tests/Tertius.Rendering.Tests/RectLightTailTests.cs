using System.Collections.Concurrent;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The tail of a rectangle light's highlight at a grazing view (#328): there the LTC's cross-section of the lobe carries
/// more light than GGX's, and the rectangle and the sphere lights share the model that fixes it.
/// </summary>
public sealed class RectLightTailTests
{
    /// <summary>
    /// The share of a sweep's brightest point above which a point is the sweep's core: there the LTC's shape of the
    /// highlight stays.
    /// </summary>
    private const double CoreShare = 0.1;

    /// <summary>
    /// How far the core may miss the lobe over the face: no farther than the LTC alone missed it, plus
    /// <see cref="CoreSlack"/>, or within <see cref="CoreError"/>. The bound is twice the sphere lights' 3 %, because the
    /// half vector's path bends along a chord across a face 23° wide: the shoulder of such a face's core, 0.2 rad
    /// sideways at a 60° view on a floor of roughness 0.4, takes 0.948 of the lobe in strips, whatever the number of
    /// chords or of samples along them.
    /// </summary>
    private const double CoreSlack = 0.01,
        CoreError = 0.06;

    /// <summary>The shares of the lobe over the face between which the shine must lie in the tail (#328).</summary>
    private const double LeastTailShare = 0.6,
        MostTailShare = 1.2;

    /// <summary>The offsets of a sweep's faces from the view's mirror direction, in rad.</summary>
    private static readonly double[] Offsets = [0, 0.01, 0.02, 0.05, 0.1, 0.2, 0.4];

    /// <summary>
    /// A sweep of a square face of half side <paramref name="HalfSide"/>, 1 m away, across a metal floor of
    /// <paramref name="Roughness"/> seen <paramref name="ViewZenith"/>° off its normal: toward the normal from the mirror
    /// direction, or sideways from it. The face looks at the point, or down from a ceiling if <paramref name="Ceiling"/>.
    /// </summary>
    private sealed record Sweep(double Roughness, double ViewZenith, double HalfSide, bool Sideways, bool Ceiling)
    {
        /// <summary>
        /// Where the strips leave the tail to the LTC: a face of half side 0.2 m at a grazing view, across which the slope
        /// bends too far from linear.
        /// </summary>
        public bool KeepsTheLtc => ViewZenith >= 80 && HalfSide >= 0.2;
    }

    /// <summary>
    /// Sweeps of a square face 1 m away across a metal floor of roughness 0.1 to 0.4, seen 60° and 80° off its normal,
    /// with half sides of 0.01 to 0.2 m, facing the point or facing down: from the view's mirror direction toward the
    /// normal, and sideways from it. In each sweep's core the shine misses the lobe over the face no more than the LTC
    /// alone did (by <see cref="CoreSlack"/>), or by less than <see cref="CoreError"/>, so the highlight keeps its shape.
    /// In the tail it lies between <see cref="LeastTailShare"/> and <see cref="MostTailShare"/> of the lobe, the bounds
    /// of the sphere lights' tail, where the LTC alone gave 0.2 to 2.8 of it. A face of half side 0.2 m at an 80° view is
    /// too wide for the strips, and its tail misses the lobe no more than the LTC alone did.
    /// </summary>
    [Fact]
    public void ARectangleLightsTailIsTheLobeIntegratedOverItsFace()
    {
        ConcurrentBag<string> misses = [];
        IEnumerable<Sweep> sweeps =
            from roughness in new[] { 0.1, 0.2, 0.4 }
            from viewZenith in new[] { 60.0, 80 }
            from halfSide in new[] { 0.01, 0.05, 0.2 }
            from sideways in new[] { false, true }
            from ceiling in new[] { false, true }
            select new Sweep(
                Roughness: roughness,
                ViewZenith: viewZenith,
                HalfSide: halfSide,
                Sideways: sideways,
                Ceiling: ceiling
            );
        Parallel.ForEach(sweeps, sweep => CheckSweep(sweep, misses));
        foreach (string miss in misses.Order())
            TestReport.Write(miss);
        misses.Should().BeEmpty("the tail is the lobe integrated over the face");
    }

    private static void CheckSweep(Sweep sweep, ConcurrentBag<string> misses)
    {
        MaterialSample floor = new(BaseColor: new(1, 1, 1), Metallic: 1, Roughness: sweep.Roughness, Reflectance: 0.5);
        Double3 toView = Direction(zenithDegrees: sweep.ViewZenith, azimuthDegrees: 0);
        Double3 mirror = new(-toView.X, 0, toView.Z);
        List<(double Offset, double Shine, double Ltc, double Lobe)> points = [];
        foreach (double offset in Offsets)
        {
            Double3 toLight = sweep.Sideways
                ? (Math.Cos(offset) * mirror + Math.Sin(offset) * Double3.UnitY).Normalized()
                : Direction(zenithDegrees: sweep.ViewZenith - offset * 180 / Math.PI, azimuthDegrees: 180);
            RectView face = FaceAlong(toLight: toLight, halfSide: sweep.HalfSide, ceiling: sweep.Ceiling);
            if (toLight.Z < 0.02 || !face.InFront)
                continue;
            double shine = floor
                .RectTerms(
                    normal: Double3.UnitZ,
                    toView: toView,
                    rect: face,
                    tables: BrdfTables.Shared,
                    ltc: LtcTable.Shared
                )
                .Specular.X;
            points.Add(
                (
                    offset,
                    shine,
                    RectLtcShine(material: floor, toView: toView, face: face),
                    OverTheFace(material: floor, toView: toView, face: face)
                )
            );
        }
        double peak = points.Max(p => p.Lobe);
        foreach ((double offset, double shine, double ltc, double lobe) in points)
        {
            double share = shine / lobe,
                ltcShare = ltc / lobe;
            bool core = lobe >= CoreShare * peak;
            bool held = Held(sweep: sweep, core: core, share: share, ltcShare: ltcShare);
            if (!held)
                misses.Add(
                    $"{sweep}, offset {offset}: shine {share:F3} of the lobe over the face, the LTC {ltcShare:F3}"
                );
        }
    }

    /// <summary>
    /// Whether a point of <paramref name="sweep"/> whose shine is <paramref name="share"/> of the lobe over the face, and
    /// the LTC's alone <paramref name="ltcShare"/> of it, holds the bounds of <see
    /// cref="ARectangleLightsTailIsTheLobeIntegratedOverItsFace"/>.
    /// </summary>
    private static bool Held(Sweep sweep, bool core, double share, double ltcShare)
    {
        if (core)
            return Math.Abs(share - 1) <= Math.Max(Math.Abs(ltcShare - 1) + CoreSlack, CoreError);
        if (sweep.KeepsTheLtc)
            return Math.Abs(Math.Log(share)) <= Math.Abs(Math.Log(ltcShare)) + CoreSlack;
        return share is >= LeastTailShare and <= MostTailShare;
    }

    /// <summary>
    /// The square face of half side <paramref name="halfSide"/> centered 1 m along <paramref name="toLight"/>: facing
    /// the point, or facing down if <paramref name="ceiling"/>.
    /// </summary>
    private static RectView FaceAlong(Double3 toLight, double halfSide, bool ceiling)
    {
        if (ceiling)
            return new(toCenter: toLight, halfWidth: new(halfSide, 0, 0), halfHeight: new(0, -halfSide, 0));
        (Double3 across, Double3 up) = RectView.Basis(toLight);
        return new(toCenter: toLight, halfWidth: up * halfSide, halfHeight: across * halfSide);
    }

    /// <summary>The LTC's shine of the face alone, the model before #328: W times the LTC's share of the face.</summary>
    private static double RectLtcShine(MaterialSample material, Double3 toView, RectView face)
    {
        double share = face.LtcShare(
            normal: Double3.UnitZ,
            toView: toView,
            inverse: LtcTable.Shared.Sample(
                roughness: material.Lobe.Roughness,
                nDotV: Math.Clamp(toView.Z, MaterialSample.MinViewCosine, 1)
            )
        );
        return material.CompensatedSpecularAlbedo(normal: Double3.UnitZ, toView: toView, tables: BrdfTables.Shared).X
            * share;
    }

    /// <summary>
    /// The lobe of <paramref name="material"/> integrated over <paramref name="face"/> per unit face radiance: the point
    /// light's shine summed over a grid of cells a quarter of the lobe's width apart, at least 64 and at most 600 a side.
    /// </summary>
    private static double OverTheFace(MaterialSample material, Double3 toView, RectView face)
    {
        double width = 0.25 * material.Lobe.Alpha * Math.Max(toView.Z, 0.1) * face.ToCenter.Length;
        double side = 2 * Math.Max(face.HalfWidth.Length, face.HalfHeight.Length);
        int cells = (int)Math.Clamp(Math.Ceiling(side / width), 64, 600);
        Double3 faceNormal = Double3.Cross(face.HalfWidth, face.HalfHeight).Normalized();
        double cellArea = 4 * face.HalfWidth.Length * face.HalfHeight.Length / (cells * cells);
        double sum = 0;
        for (int a = 0; a < cells; a++)
        for (int b = 0; b < cells; b++)
        {
            Double3 toCell =
                face.ToCenter
                + face.HalfWidth * (2 * (a + 0.5) / cells - 1)
                + face.HalfHeight * (2 * (b + 0.5) / cells - 1);
            double distance = toCell.Length;
            Double3 toLight = toCell / distance;
            if (toLight.Z <= 0)
                continue;
            double solidAngle = cellArea * Math.Abs(Double3.Dot(faceNormal, toLight)) / (distance * distance);
            sum += SphereLobeOracle.Shine(material: material, toView: toView, toLight: toLight, sine: 0) * solidAngle;
        }
        return sum;
    }

    /// <summary>
    /// The direction <paramref name="zenithDegrees"/> off +Z, turned <paramref name="azimuthDegrees"/> about it.
    /// </summary>
    private static Double3 Direction(double zenithDegrees, double azimuthDegrees)
    {
        double zenith = zenithDegrees * Math.PI / 180,
            azimuth = azimuthDegrees * Math.PI / 180;
        return new(Math.Sin(zenith) * Math.Cos(azimuth), Math.Sin(zenith) * Math.Sin(azimuth), Math.Cos(zenith));
    }
}
