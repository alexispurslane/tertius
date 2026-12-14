namespace Tertius.Rendering.Tests;

/// <summary>
/// A sphere light's specular share through the lobe's LTC (ARCHITECTURE.md, "Sized lights"): the disk of the sphere's
/// tangent cone, which faces the shaded point, integrated in closed form (Heitz and Hill 2017). The oracle is the same
/// LTC integrated over a polygon of <see cref="Sides"/> sides inscribed in that disk, cut exactly at the LTC's horizon.
/// </summary>
public sealed class SphereLightLtcTests
{
    /// <summary>The sides of the oracle's polygon: it misses the disk's share by about 2.5 · 10⁻⁵ of it.</summary>
    private const int Sides = 512;

    /// <summary>How many random lights, views and surfaces each property draws.</summary>
    private const int Draws = 3000;

    /// <summary>
    /// The share's error relative to the oracle where the polygon lies wholly above the LTC's horizon: there the closed
    /// form is exact, and the error is the polygon's.
    /// </summary>
    private const double UncutRelativeError = 1e-3;

    /// <summary>The absolute error below which the double sums of both sides round: a share near 10⁻¹⁵ misses by 10⁻¹⁷.</summary>
    private const double RoundingFloor = 1e-12;

    /// <summary>
    /// The share's absolute error where the LTC's horizon cuts the disk: the closed form cuts the sphere of the same
    /// vector form factor instead (Heitz and Hill 2017). A light farther than 5 of its radii misses by less than
    /// <see cref="NearCutError"/>, a nearer one by less than <see cref="CloseCutError"/>.
    /// </summary>
    private const double NearCutError = 2e-3,
        CloseCutError = 0.02;

    /// <summary>The sine of the angular radius at and below which a light counts as farther than 5 of its radii.</summary>
    private const double NearSine = 0.2;

    [Fact]
    public void ASphereLightsShareMatchesTheLtcIntegralOverItsDisk()
    {
        var random = new Random(328);
        List<string> misses = [];
        for (int draw = 0; draw < Draws; draw++)
        {
            Light light = DrawLight(random);
            LtcMatrix inverse = LtcTable.Shared.Sample(roughness: light.Roughness, nDotV: light.ToView.Z);
            double share = SphereView.LtcShare(
                normal: Double3.UnitZ,
                toView: light.ToView,
                toLight: light.ToLight,
                lightSine: light.Sine,
                inverse: inverse
            );
            (double oracle, bool cut) = PolygonShare(light, inverse);
            double bound = (cut, light.Sine <= NearSine) switch
            {
                (false, _) => UncutRelativeError * oracle + RoundingFloor,
                (true, true) => NearCutError,
                (true, false) => CloseCutError,
            };
            if (!(Math.Abs(share - oracle) <= bound))
                misses.Add($"{light}: share {share:G6}, oracle {oracle:G6}, cut {cut}");
        }
        misses.Should().BeEmpty("the closed form integrates the LTC over the sphere's disk");
    }

    /// <summary>A sphere light over a surface of normal +Z: the unit directions toward the view and the light's center.</summary>
    private readonly record struct Light(double Roughness, Double3 ToView, Double3 ToLight, double Sine);

    /// <summary>
    /// A random light: roughness from the floor to 1, a view and a light's center above the surface, and the sine of the
    /// light's angular radius from 10⁻⁴ to 0.99, even in its logarithm.
    /// </summary>
    private static Light DrawLight(Random random)
    {
        double roughness = 0.045 + 0.955 * random.NextDouble();
        double viewAngle = Math.Acos(0.02 + 0.98 * random.NextDouble());
        Double3 toView = new(Math.Sin(viewAngle), 0, Math.Cos(viewAngle));
        Double3 toLight;
        do toLight = new Double3(Normal(random), Normal(random), Normal(random)).Normalized();
        while (toLight.Z <= 0.02);
        double sine = Math.Pow(10, -4 + 3.9956 * random.NextDouble());
        return new(Roughness: roughness, ToView: toView, ToLight: toLight, Sine: sine);
    }

    private static double Normal(Random random) =>
        Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());

    /// <summary>
    /// The oracle: ∫ D dω over the polygon inscribed in the disk of the light's tangent cone, mapped by
    /// <paramref name="inverse"/> in the frame whose x points toward the view, cut at z = 0, and whether the cut took any
    /// of it. The cut keeps the polygon's plane, so it is exact.
    /// </summary>
    private static (double Share, bool Cut) PolygonShare(Light light, LtcMatrix inverse)
    {
        double cosine = Math.Sqrt(1 - light.Sine * light.Sine);
        Double3 center = light.ToLight * cosine * cosine;
        (Double3 first, Double3 second) = RectView.Basis(light.ToLight);
        List<Double3> polygon = [];
        for (int side = 0; side < Sides; side++)
        {
            double angle = 2 * Math.PI * side / Sides;
            Double3 rim = center + light.Sine * cosine * (Math.Cos(angle) * first + Math.Sin(angle) * second);
            // The frame of the LTC: +Z is the normal, and x points toward the view, which lies in the x–z plane.
            polygon.Add(inverse.Transform(rim));
        }
        List<Double3> kept = CutAtHorizon(polygon);
        return (EdgeSum(kept) / Math.PI, polygon.Any(p => p.Z < 0));
    }

    /// <summary>The part of the planar convex polygon <paramref name="polygon"/> at z ≥ 0 (Sutherland and Hodgman).</summary>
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
                kept.Add(a + (b - a) * (a.Z / (a.Z - b.Z)));
        }
        return kept;
    }

    /// <summary>∫ max(ω_z, 0) dω over the polygon above z = 0 seen from the origin, by Lambert's exact edge sum, in sr.</summary>
    private static double EdgeSum(List<Double3> polygon)
    {
        double sum = 0;
        for (int i = 0; i < polygon.Count; i++)
        {
            Double3 a = polygon[i].Normalized();
            Double3 b = polygon[(i + 1) % polygon.Count].Normalized();
            var normal = Double3.Cross(a, b);
            double sine = normal.Length;
            if (sine > 0)
                sum += Math.Atan2(sine, Double3.Dot(a, b)) * normal.Z / sine;
        }
        return Math.Abs(0.5 * sum);
    }

    /// <summary>
    /// A lamp of radius 7.5 cm stands on a white metal floor of roughness 0.1, 8 m ahead of an eye 1.5 m above the floor,
    /// as in the doorway walk. At each floor point from the bulb's mirror image back toward the eye, and beside that line,
    /// the shine per unit irradiance matches the GGX lobe integrated over the sphere within <see cref="CoreError"/> at
    /// the bright core, up to <see cref="CoreEnd"/> m along, and lies between <see cref="LeastTailShare"/> and
    /// <see cref="MostTailShare"/> of it along the tail (#329). Karis's representative point narrowed the lobe by the
    /// sphere's normalization, and showed the tail from 1 m on at about a tenth of it.
    /// </summary>
    [Fact]
    public void AGlossyFloorShowsASmallLampsTailAsTheLobeIntegratedOverTheLampDoes()
    {
        MaterialSample floor = new(BaseColor: new(1, 1, 1), Metallic: 1, Roughness: 0.1, Reflectance: 0.5);
        Double3 eye = new(8, 0, 1.5);
        Double3 lamp = new(0, 0, 0.075);
        List<string> misses = [];
        foreach (double along in new[] { 0.4, 0.6, 1, 1.5, 2.5, 4 })
        foreach (double beside in new[] { 0, 0.02, 0.05 })
        {
            Double3 point = new(along, beside, 0);
            Double3 toView = (eye - point).Normalized();
            Double3 toLight = (lamp - point).Normalized();
            double sine = 0.075 / (lamp - point).Length;
            double shine = floor
                .ReflectedTerms(
                    normal: Double3.UnitZ,
                    toView: toView,
                    toLight: toLight,
                    tables: BrdfTables.Shared,
                    lightSine: sine
                )
                .Specular.X;
            double lobe = LobeOverTheSphere(material: floor, toView: toView, toLight: toLight, sine: sine);
            double share = shine / lobe;
            TestReport.Write($"{along} m along, {beside} m beside: the shine is {share:F3} of the lobe over the lamp");
            bool held = along <= CoreEnd
                ? Math.Abs(share - 1) <= CoreError
                : share >= LeastTailShare && share <= MostTailShare;
            if (!held)
                misses.Add($"{along} m along, {beside} m beside: shine {shine:G4}, lobe over the sphere {lobe:G4}");
        }
        misses.Should().BeEmpty("the lamp's tail is the lobe integrated over the lamp");
    }

    /// <summary>
    /// The bright core, up to 0.6 m along, where the LTC table's fit matches the lobe integrated over the sphere within
    /// 1 %: it gives 0.994 to 1.005 of it.
    /// </summary>
    private const double CoreEnd = 0.6,
        CoreError = 0.01;

    /// <summary>
    /// The shares of the lobe integrated over the sphere between which a sphere light's shine must lie along the tail:
    /// the reach of the LTC table's fit, whose tail runs heavier than the lobe, 1.16 to 1.37 times it on the line
    /// through the lamp and up to 1.61 times 5 cm beside it.
    /// </summary>
    private const double LeastTailShare = 0.75,
        MostTailShare = 1.7;

    /// <summary>
    /// The GGX lobe of <paramref name="material"/> integrated over the sphere of angular radius sin⁻¹
    /// <paramref name="sine"/> along <paramref name="toLight"/>, per unit irradiance: its face radiance is 1 / (π sin² ϕ)
    /// per unit irradiance, and each direction of its disk shines as a point light. Rings crowd toward the edge, where
    /// the cone's area grows.
    /// </summary>
    private static double LobeOverTheSphere(MaterialSample material, Double3 toView, Double3 toLight, double sine)
    {
        const int rings = 400,
            spokes = 400;
        (Double3 across, Double3 up) = RectView.Basis(toLight);
        double radius = Math.Asin(sine);
        double sum = 0;
        for (int ring = 0; ring < rings; ring++)
        {
            double theta = radius * (ring + 0.5) / rings;
            double ringArea = Math.Sin(theta) * (radius / rings) * (2 * Math.PI / spokes);
            for (int spoke = 0; spoke < spokes; spoke++)
            {
                double phi = 2 * Math.PI * (spoke + 0.5) / spokes;
                Double3 direction =
                    Math.Cos(theta) * toLight + Math.Sin(theta) * (Math.Cos(phi) * across + Math.Sin(phi) * up);
                DirectTerms terms = material.ReflectedTerms(
                    normal: Double3.UnitZ,
                    toView: toView,
                    toLight: direction,
                    tables: BrdfTables.Shared,
                    lightSine: 0
                );
                sum += terms.Specular.X * ringArea;
            }
        }
        return sum / (Math.PI * sine * sine);
    }
}
