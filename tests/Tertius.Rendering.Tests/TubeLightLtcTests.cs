using System.Collections.Concurrent;

namespace Tertius.Rendering.Tests;

/// <summary>
/// A tube light's specular share through the lobe's LTC (ARCHITECTURE.md, "Tube lights"): the capsule's exact silhouette
/// integrated in LTC space and blended with lobe strips in the grazing tail (#355). The LTC oracle computes the 2D
/// gnomonic convex hull of the two end spheres' 256-vertex tangent circles (with no shared silhouette math), cut at
/// the LTC's horizon; the lobe oracle integrates the GGX BRDF directly over the capsule's surface.
/// </summary>
public sealed class TubeLightLtcTests
{
    /// <summary>Segments per end cap of the silhouette oracle: 512 total cap edges match the exact curve closely.</summary>
    private const int OracleCapSegments = 256;

    /// <summary>How many random capsules, views and roughnesses the silhouette oracle property draws.</summary>
    private const int Draws = 3000;

    /// <summary>Maximum absolute error of the adaptive capsule polygon against the 512-segment silhouette oracle.</summary>
    private const double MaxSilhouetteAbsError = 0.012;

    /// <summary>
    /// Relative error bound for uncut capsules whose share is above <see cref="SignificantShare"/>; smaller grazing
    /// slivers are governed by <see cref="MaxSilhouetteAbsError"/>.
    /// </summary>
    private const double UncutRelativeError = 0.025,
        SignificantShare = 1e-3;

    [Fact]
    public void ATubeLightsShareMatchesTheLtcIntegralOverItsCapsuleSilhouette()
    {
        var random = new Random(355);
        List<string> misses = [];
        for (int draw = 0; draw < Draws; draw++)
        {
            CapsuleDraw light = DrawCapsule(random);
            LtcMatrix inverse = LtcTable.Shared.Sample(roughness: light.Roughness, nDotV: light.ToView.Z);
            var tube = new TubeView(toCenter: light.ToCenter, halfSegment: light.HalfSegment, radius: light.Radius);
            double share = tube.LtcShare(normal: Double3.UnitZ, toView: light.ToView, inverse: inverse);
            (double oracle, bool cut) = SilhouetteOracleShare(light, inverse);
            double bound =
                !cut && oracle >= SignificantShare
                    ? Math.Min(MaxSilhouetteAbsError, UncutRelativeError * oracle + 1e-4)
                    : MaxSilhouetteAbsError;
            if (!double.IsFinite(share) || Math.Abs(share - oracle) > bound)
                misses.Add($"{light}: share {share:G6}, oracle {oracle:G6}, cut {cut}");
        }
        misses.Should().BeEmpty("the tube's LTC share integrates the LTC over the capsule's silhouette");
    }

    [Fact]
    public void AGlossyFloorShowsATubeLampsTailAsTheLobeIntegratedOverTheCapsuleDoes()
    {
        MaterialSample floor = new(BaseColor: new(1, 1, 1), Metallic: 1, Roughness: 0.1, Reflectance: 0.5);
        Double3 eye = new(8, 0, 1.5);
        (string Name, Double3 Center, Double3 HalfSegment, double Radius)[] tubes =
        [
            ("vertical", new(0, 0, 0.20), new(0, 0, 0.15), 0.05),
            ("horizontal", new(0, 0, 0.075), new(0, 0.15, 0), 0.05),
        ];
        List<string> misses = [];
        foreach ((string name, Double3 center, Double3 halfSegment, double radius) in tubes)
        foreach (double along in new[] { 0.4, 0.8, 1.5, 2.5, 4.0 })
        foreach (double beside in new[] { 0, 0.03 })
        {
            Double3 point = new(along, beside, 0);
            Double3 toView = (eye - point).Normalized();
            var tube = new TubeView(toCenter: center - point, halfSegment: halfSegment, radius: radius);
            double shine = floor
                .TubeTerms(normal: Double3.UnitZ, toView: toView, tube: tube, tables: BrdfTables.Shared)
                .Specular.X;
            double lobe = OverTheCapsule(
                material: floor,
                toView: toView,
                toCenter: center - point,
                halfSegment: halfSegment,
                radius: radius
            );
            double share = shine / lobe;
            TestReport.Write($"{name} {along} m along, {beside} m beside: shine is {share:F3} of the lobe");
            if (!double.IsFinite(share) || share is < 0.65 or > 1.35)
                misses.Add($"{name} ({along}, {beside}): shine {shine:G4}, lobe {lobe:G4}, ratio {share:F3}");
        }
        misses.Should().BeEmpty("a glossy floor's tube reflection keeps the GGX lobe integrated over the capsule");
    }

    [Fact]
    public void ATubeLightOfLengthZeroReflectsAsASphereLightDoes()
    {
        foreach (double roughness in new[] { 0.05, 0.1, 0.25, 0.6 })
        foreach (double viewTilt in new[] { 0.0, 0.6, 1.2 })
        {
            MaterialSample metal = new(BaseColor: new(1, 1, 1), Metallic: 1, Roughness: roughness, Reflectance: 0.5);
            Double3 toView = new(Math.Sin(viewTilt), 0, Math.Cos(viewTilt));
            Double3 toCenter = new(-0.5, 0.15, 1.2);
            const double radius = 0.08;
            double sine = radius / toCenter.Length;
            var tube = new TubeView(toCenter: toCenter, halfSegment: Double3.Zero, radius: radius);

            double tubeShine = metal
                .TubeTerms(normal: Double3.UnitZ, toView: toView, tube: tube, tables: BrdfTables.Shared)
                .Specular.X;
            double sphereShine =
                metal
                    .ReflectedTerms(
                        normal: Double3.UnitZ,
                        toView: toView,
                        toLight: toCenter.Normalized(),
                        tables: BrdfTables.Shared,
                        lightSine: sine
                    )
                    .Specular.X
                * Math.PI
                * sine
                * sine;

            (tubeShine / sphereShine)
                .Should()
                .BeApproximately(
                    1,
                    0.02,
                    "a tube of length 0 matches the sphere light of the same radius and face radiance (r={0}, tilt={1})",
                    roughness,
                    viewTilt
                );
        }
    }

    [Fact]
    public void APointInsideATubeLightsCapsuleTakesFullLtcShare()
    {
        var tube = new TubeView(toCenter: new(0.02, 0.01, 0.03), halfSegment: new(0, 0.4, 0), radius: 0.1);
        LtcMatrix inverse = LtcTable.Shared.Sample(roughness: 0.3, nDotV: 0.8);
        tube.LtcShare(normal: Double3.UnitZ, toView: Direction(zenithDegrees: 35, azimuthDegrees: 0), inverse: inverse)
            .Should()
            .Be(1, "a shaded point inside a tube's capsule sees the glowing surface in every direction");
    }

    [Fact]
    public void AShortTubeJustAboveTheZeroLengthThresholdMatchesASphereLight()
    {
        // halfLength = 1.5e-6 m with radius 0.08 m enters OverStadium (above ShortSegmentRatio * radius) and must match
        // the sphere's disk integral without the 4% rectangle jump.
        MaterialSample metal = new(BaseColor: new(1, 1, 1), Metallic: 1, Roughness: 0.2, Reflectance: 0.5);
        Double3 toCenter = new(0, 0.3, 1.5);
        const double radius = 0.08;
        double sine = radius / toCenter.Length;
        var tube = new TubeView(toCenter: toCenter, halfSegment: new(1.5e-6, 0, 0), radius: radius);
        double tubeShine = metal
            .TubeTerms(normal: Double3.UnitZ, toView: Double3.UnitZ, tube: tube, tables: BrdfTables.Shared)
            .Specular.X;
        double sphereShine =
            metal
                .ReflectedTerms(
                    normal: Double3.UnitZ,
                    toView: Double3.UnitZ,
                    toLight: toCenter.Normalized(),
                    tables: BrdfTables.Shared,
                    lightSine: sine
                )
                .Specular.X
            * Math.PI
            * sine
            * sine;
        (tubeShine / sphereShine)
            .Should()
            .BeApproximately(1, 0.01, "stadium quadrature matches the sphere's disk continuously as halfLength -> 0");
    }

    [Fact]
    public void AHorizonThroughASubdividedCapArcClipsCleanly()
    {
        // A near-touching capsule at a grazing mirror view forces adaptive chord halving (dot < 0.85) on a cap arc
        // whose LTC image crosses the z = 0 horizon. Every subdivided cap vertex must stay strictly convex so TubeClip
        // sees at most one exit and one entry crossing.
        Double3 toView = Direction(zenithDegrees: 72, azimuthDegrees: 0);
        LtcMatrix inverse = LtcTable.Shared.Sample(roughness: 0.06, nDotV: toView.Z);
        foreach (double height in new[] { 0.02, 0.06, 0.12, 0.18 })
        {
            var toCenter = new Double3(-0.35, 0.05, height);
            var halfSegment = new Double3(0, 0.3, 0);
            const double radius = 0.22;
            var tube = new TubeView(toCenter: toCenter, halfSegment: halfSegment, radius: radius);
            double share = tube.LtcShare(normal: Double3.UnitZ, toView: toView, inverse: inverse);
            (double oracle, _) = SilhouetteOracleShare(
                new(ToCenter: toCenter, HalfSegment: halfSegment, Radius: radius, ToView: toView, Roughness: 0.06),
                inverse
            );
            share
                .Should()
                .BeApproximately(
                    oracle,
                    0.008,
                    "a subdivided cap arc crossing the LTC horizon stays strictly convex (height {0})",
                    height
                );
        }
    }

    [Fact]
    public void AnExtremeAspectRatioTubeComputesCapAnglesWithoutUnderflow()
    {
        // halfLength / radius = 1e14 (within ARCHITECTURE.md's 2^63 m legal segment length): cancelling r and cosE in
        // CapGeometry keeps atan2's arguments in [-1, 1] instead of clamping against 1e-12.
        Double3 toView = Direction(zenithDegrees: 45, azimuthDegrees: 0);
        LtcMatrix inverse = LtcTable.Shared.Sample(roughness: 0.25, nDotV: toView.Z);
        var toCenter = new Double3(0, 0, 100);
        var halfSegment = new Double3(1e12, 0, 0);
        const double radius = 0.01;
        var tube = new TubeView(toCenter: toCenter, halfSegment: halfSegment, radius: radius);
        double share = tube.LtcShare(normal: Double3.UnitZ, toView: toView, inverse: inverse);
        double.IsFinite(share).Should().BeTrue("extreme aspect ratio tubes stay finite");
        share.Should().BePositive("a wide overhead tube still sends specular light");
    }

    [Fact]
    public void ATubeLightGrazingSweepMatchesTheLobeOverTheCapsule()
    {
        ConcurrentBag<string> misses = [];
        (string Name, Double3 Axis)[] axes =
        [
            ("horizontal", Double3.UnitY),
            ("vertical", Double3.UnitZ),
            ("slanted", new Double3(1, 1, 1).Normalized()),
            ("along-view", Double3.UnitX),
        ];
        IEnumerable<(
            string Name,
            Double3 Axis,
            double Roughness,
            double ViewZenith,
            double Radius,
            double HalfLength
        )> sweeps =
            from axis in axes
            from roughness in new[] { 0.1, 0.2, 0.4 }
            from viewZenith in new[] { 60.0, 80.0 }
            from size in new[] { (Radius: 0.02, HalfLength: 0.15), (Radius: 0.05, HalfLength: 0.25) }
            select (axis.Name, axis.Axis, roughness, viewZenith, size.Radius, size.HalfLength);

        Parallel.ForEach(sweeps, sweep => CheckGrazingSweep(sweep, misses));
        foreach (string miss in misses.Order())
            TestReport.Write(miss);
        misses.Should().BeEmpty("the tube's grazing core and tail match the GGX lobe integrated over the capsule");
    }

    private static void CheckGrazingSweep(
        (string Name, Double3 Axis, double Roughness, double ViewZenith, double Radius, double HalfLength) sweep,
        ConcurrentBag<string> misses
    )
    {
        MaterialSample floor = new(BaseColor: new(1, 1, 1), Metallic: 1, Roughness: sweep.Roughness, Reflectance: 0.5);
        Double3 toView = Direction(zenithDegrees: sweep.ViewZenith, azimuthDegrees: 0);
        Double3 halfSegment = sweep.Axis * sweep.HalfLength;
        foreach (double offset in new[] { 0.0, 0.05, 0.15, 0.35 })
        {
            Double3 toLight = Direction(zenithDegrees: sweep.ViewZenith - offset * 180 / Math.PI, azimuthDegrees: 180);
            if (toLight.Z < 0.05)
                continue;
            Double3 toCenter = toLight * 1.5;
            if (toCenter.Z - Math.Abs(halfSegment.Z) - sweep.Radius < 0.02)
                continue;
            var tube = new TubeView(toCenter: toCenter, halfSegment: halfSegment, radius: sweep.Radius);
            double shine = floor
                .TubeTerms(normal: Double3.UnitZ, toView: toView, tube: tube, tables: BrdfTables.Shared)
                .Specular.X;
            double lobe = OverTheCapsule(
                material: floor,
                toView: toView,
                toCenter: toCenter,
                halfSegment: halfSegment,
                radius: sweep.Radius
            );
            if (lobe < 1e-9)
                continue;
            double share = shine / lobe;
            if (!double.IsFinite(share) || share is < 0.60 or > 1.35)
                misses.Add(
                    $"{sweep.Name} r={sweep.Roughness} v={sweep.ViewZenith} R={sweep.Radius} Lh={sweep.HalfLength} off={offset}: ratio {share:F3}"
                );
        }
    }

    private readonly record struct CapsuleDraw(
        double Roughness,
        Double3 ToView,
        Double3 ToCenter,
        Double3 HalfSegment,
        double Radius
    );

    private static CapsuleDraw DrawCapsule(Random random)
    {
        double roughness = 0.045 + 0.955 * random.NextDouble();
        double viewAngle = Math.Acos(0.02 + 0.98 * random.NextDouble());
        Double3 toView = new(Math.Sin(viewAngle), 0, Math.Cos(viewAngle));
        double radius = Math.Pow(10, -2.0 + 1.7 * random.NextDouble());
        double halfLength = Math.Pow(10, -3.0 + 3.3 * random.NextDouble());
        Double3 axis = RandomUnit(random);
        Double3 halfSegment = axis * halfLength;
        Double3 toCenter;
        while (true)
        {
            double distance = radius * (1.08 + Math.Pow(10, 2.5 * random.NextDouble()));
            toCenter = RandomUnit(random) * distance;
            double share = Math.Clamp(Double3.Dot(toCenter, axis) / halfLength, -1, 1);
            double nearest = (toCenter - axis * (share * halfLength)).Length;
            if (nearest > radius * 1.05 && toCenter.Z + Math.Abs(halfSegment.Z) + radius > 0.01)
                break;
        }
        return new(Roughness: roughness, ToView: toView, ToCenter: toCenter, HalfSegment: halfSegment, Radius: radius);
    }

    private static Double3 RandomUnit(Random random)
    {
        Double3 v;
        do v = new(Normal(random), Normal(random), Normal(random));
        while (v.LengthSquared < 1e-12);
        return v.Normalized();
    }

    private static double Normal(Random random) =>
        Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());

    /// <summary>
    /// Independent oracle: ∫ D dω over a 512-segment polygon of the capsule's exact silhouette in LTC space, clipped
    /// exactly at z = 0, and summed with Lambert's exact arctangent edge formula.
    /// </summary>
    private static (double Share, bool Cut) SilhouetteOracleShare(CapsuleDraw light, LtcMatrix inverse)
    {
        List<Double3> polygon = ExactCapsuleSilhouette(
            toCenter: light.ToCenter,
            halfSegment: light.HalfSegment,
            radius: light.Radius
        );
        List<Double3> mapped = [with(polygon.Count)];
        bool cut = false;
        foreach (Double3 vertex in polygon)
        {
            Double3 v = inverse.Transform(vertex);
            if (v.Z < 0)
                cut = true;
            mapped.Add(v.Normalized());
        }
        List<Double3> kept = CutAtHorizon(mapped);
        return (EdgeSum(kept) / Math.PI, cut);
    }

    /// <summary>
    /// Independent capsule silhouette oracle: a capsule is the convex hull of its two end spheres, so its spherical
    /// silhouette is the convex hull of the two end spheres' tangent circles in the gnomonic plane perpendicular to
    /// the nearest point on the segment (which strictly separates the capsule from the origin). Uses no CapGeometry,
    /// eHat, alpha, cosAxis, or singleDisk logic from production code.
    /// </summary>
    private static List<Double3> ExactCapsuleSilhouette(Double3 toCenter, Double3 halfSegment, double radius)
    {
        double hSq = halfSegment.LengthSquared;
        double tNearest = hSq > 0 ? Math.Clamp(-Double3.Dot(toCenter, halfSegment) / hSq, -1, 1) : 0;
        Double3 refDir = (toCenter + tNearest * halfSegment).Normalized();
        (Double3 b1, Double3 b2) = RectView.Basis(refDir);
        if (Double3.Dot(Double3.Cross(b1, b2), refDir) < 0)
            b2 = -b2;

        List<(double X, double Y)> projected = [with(2 * OracleCapSegments)];
        AppendSphereTangentCircle(
            projected: projected,
            center: toCenter - halfSegment,
            radius: radius,
            refDir: refDir,
            b1: b1,
            b2: b2
        );
        AppendSphereTangentCircle(
            projected: projected,
            center: toCenter + halfSegment,
            radius: radius,
            refDir: refDir,
            b1: b1,
            b2: b2
        );

        List<(double X, double Y)> hull = ConvexHull2D(projected);
        List<Double3> pts = [with(hull.Count)];
        foreach ((double x, double y) in hull)
            pts.Add((refDir + x * b1 + y * b2).Normalized());
        return pts;
    }

    private static void AppendSphereTangentCircle(
        List<(double X, double Y)> projected,
        Double3 center,
        double radius,
        Double3 refDir,
        Double3 b1,
        Double3 b2
    )
    {
        double d = center.Length;
        Double3 dir = center / d;
        double s = Math.Min(radius / d, 0.9999),
            c = Math.Sqrt(1 - s * s);
        (Double3 u, Double3 v) = RectView.Basis(dir);
        Double3 diskCenter = dir * (c * c);
        double rad = s * c;
        for (int i = 0; i < OracleCapSegments; i++)
        {
            double phi = 2 * Math.PI * i / OracleCapSegments;
            Double3 p = diskCenter + rad * (Math.Cos(phi) * u + Math.Sin(phi) * v);
            double depth = Double3.Dot(p, refDir);
            projected.Add((Double3.Dot(p, b1) / depth, Double3.Dot(p, b2) / depth));
        }
    }

    private static List<(double X, double Y)> ConvexHull2D(List<(double X, double Y)> points)
    {
        points.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
        static double Cross((double X, double Y) o, (double X, double Y) a, (double X, double Y) b) =>
            (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);

        List<(double X, double Y)> lower = [];
        foreach ((double X, double Y) p in points)
        {
            while (lower.Count >= 2 && Cross(lower[^2], lower[^1], p) <= 0)
                lower.RemoveAt(lower.Count - 1);
            lower.Add(p);
        }
        List<(double X, double Y)> upper = [];
        for (int i = points.Count - 1; i >= 0; i--)
        {
            (double X, double Y) p = points[i];
            while (upper.Count >= 2 && Cross(upper[^2], upper[^1], p) <= 0)
                upper.RemoveAt(upper.Count - 1);
            upper.Add(p);
        }
        lower.RemoveAt(lower.Count - 1);
        upper.RemoveAt(upper.Count - 1);
        lower.AddRange(upper);
        return lower;
    }

    private static List<Double3> CutAtHorizon(List<Double3> polygon)
    {
        List<Double3> kept = [];
        for (int i = 0; i < polygon.Count; i++)
        {
            Double3 a = polygon[i];
            Double3 b = polygon[(i + 1) % polygon.Count];
            if (a.Z >= 0)
                kept.Add(a);
            if (a.Z >= 0 != b.Z >= 0)
                kept.Add((a + (b - a) * (a.Z / (a.Z - b.Z))).Normalized());
        }
        return kept;
    }

    private static double EdgeSum(List<Double3> polygon)
    {
        double sum = 0;
        for (int i = 0; i < polygon.Count; i++)
        {
            Double3 a = polygon[i];
            Double3 b = polygon[(i + 1) % polygon.Count];
            var normal = Double3.Cross(a, b);
            double sine = normal.Length;
            if (sine > 0)
                sum += Math.Atan2(sine, Double3.Dot(a, b)) * normal.Z / sine;
        }
        return Math.Max(0.5 * sum, 0);
    }

    /// <summary>
    /// Exact GGX specular radiance per unit face radiance integrated over the capsule's surface on a surface of normal +Z.
    /// Steps scale with the lobe's angular width (matching <see cref="SphereLobeOracle.OverTheSphere"/>) so narrow
    /// grazing peaks never fall between grid samples.
    /// </summary>
    private static double OverTheCapsule(
        MaterialSample material,
        Double3 toView,
        Double3 toCenter,
        Double3 halfSegment,
        double radius
    )
    {
        double halfLength = halfSegment.Length;
        Double3 axis = halfLength > 0 ? halfSegment / halfLength : Double3.UnitY;
        Double3 across = toCenter - Double3.Dot(toCenter, axis) * axis;
        (Double3 u1, Double3 u2) =
            across.Length > 1e-9
                ? (-across.Normalized(), Double3.Cross(axis, -across.Normalized()))
                : RectView.Basis(axis);

        double dNear = Math.Max(toCenter.Length - halfLength - radius, radius);
        double halfCosine = Math.Max(Double3.Dot(toView, (toView + toCenter.Normalized()).Normalized()), 0.1);
        double angularStep = 0.25 * material.Lobe.Alpha * halfCosine;
        int turnSteps = (int)Math.Clamp(Math.Ceiling(Math.PI * radius / (dNear * angularStep)), 96, 512);
        int lengthSteps = (int)Math.Clamp(Math.Ceiling(2 * halfLength / (dNear * angularStep)), 160, 768);
        int capSteps = (int)Math.Clamp(Math.Ceiling(0.5 * Math.PI * radius / (dNear * angularStep)), 32, 128);

        double total = SumCapsuleSide(
            material: material,
            toView: toView,
            toCenter: toCenter,
            axis: axis,
            u1: u1,
            u2: u2,
            halfLength: halfLength,
            radius: radius,
            lengthSteps: lengthSteps,
            turnSteps: turnSteps
        );
        total += SumCapsuleCaps(
            material: material,
            toView: toView,
            toCenter: toCenter,
            halfSegment: halfSegment,
            axis: axis,
            u1: u1,
            u2: u2,
            radius: radius,
            capSteps: capSteps,
            capTurnSteps: Math.Min(turnSteps, 256)
        );
        return total;
    }

    private static double ElementShine(
        MaterialSample material,
        Double3 toView,
        Double3 place,
        Double3 outward,
        double area
    )
    {
        double d2 = place.LengthSquared;
        Double3 toLight = place / Math.Sqrt(d2);
        double facing = -Double3.Dot(outward, toLight);
        return facing <= 0 || toLight.Z <= 0
            ? 0
            : SphereLobeOracle.Shine(material: material, toView: toView, toLight: toLight, sine: 0)
                * (facing * area / d2);
    }

    private static double SumCapsuleSide(
        MaterialSample material,
        Double3 toView,
        Double3 toCenter,
        Double3 axis,
        Double3 u1,
        Double3 u2,
        double halfLength,
        double radius,
        int lengthSteps,
        int turnSteps
    )
    {
        if (halfLength <= 0)
            return 0;
        double dPhi = Math.PI / turnSteps,
            dAlong = 2 * halfLength / lengthSteps;
        double cellArea = radius * dPhi * dAlong,
            total = 0;
        for (int i = 0; i < lengthSteps; i++)
        {
            double along = -halfLength + (i + 0.5) * dAlong;
            for (int j = 0; j < turnSteps; j++)
            {
                double phi = -0.5 * Math.PI + (j + 0.5) * dPhi;
                Double3 outward = Math.Cos(phi) * u1 + Math.Sin(phi) * u2;
                total += ElementShine(
                    material: material,
                    toView: toView,
                    place: toCenter + along * axis + radius * outward,
                    outward: outward,
                    area: cellArea
                );
            }
        }
        return total;
    }

    private static double SumCapsuleCaps(
        MaterialSample material,
        Double3 toView,
        Double3 toCenter,
        Double3 halfSegment,
        Double3 axis,
        Double3 u1,
        Double3 u2,
        double radius,
        int capSteps,
        int capTurnSteps
    )
    {
        double dCapPhi = 2 * Math.PI / capTurnSteps,
            dPolar = Math.PI / 2 / capSteps,
            total = 0;
        foreach (double end in new[] { -1.0, 1.0 })
            for (int i = 0; i < capSteps; i++)
            {
                double polar = (i + 0.5) * dPolar;
                double sinP = Math.Sin(polar),
                    cosP = Math.Cos(polar);
                double cellArea = radius * radius * sinP * dPolar * dCapPhi;
                for (int j = 0; j < capTurnSteps; j++)
                {
                    double phi = (j + 0.5) * dCapPhi;
                    Double3 outward = cosP * end * axis + sinP * (Math.Cos(phi) * u1 + Math.Sin(phi) * u2);
                    total += ElementShine(
                        material: material,
                        toView: toView,
                        place: toCenter + end * halfSegment + radius * outward,
                        outward: outward,
                        area: cellArea
                    );
                }
            }
        return total;
    }

    private static Double3 Direction(double zenithDegrees, double azimuthDegrees)
    {
        double zenith = zenithDegrees * Math.PI / 180,
            azimuth = azimuthDegrees * Math.PI / 180;
        return new(Math.Sin(zenith) * Math.Cos(azimuth), Math.Sin(zenith) * Math.Sin(azimuth), Math.Cos(zenith));
    }
}
