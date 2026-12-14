namespace Tertius.Rendering.Tests;

/// <summary>
/// The exact shine of a sphere light: the GGX lobe of a material integrated over the sphere's disk of directions, per
/// unit irradiance. Its face radiance is 1 / (π sin² ϕ) per unit irradiance, and each direction of its disk shines as a
/// point light.
/// </summary>
internal static class SphereLobeOracle
{
    /// <summary>
    /// The fewest rings and spokes of the sum, so that a disk much wider than the lobe still sums finely.
    /// </summary>
    private const int FewestSteps = 200;

    /// <summary>The most rings, and the most spokes, of the sum.</summary>
    private const int MostRings = 1500,
        MostSpokes = 3000;

    /// <summary>
    /// The lobe of <paramref name="material"/> on a surface of normal +Z, toward <paramref name="toView"/>, integrated
    /// over the sphere of angular radius sin⁻¹ <paramref name="sine"/> along <paramref name="toLight"/>. The rings and
    /// spokes are a quarter of the lobe's width apart, α · max(v · h, 0.1) / 4, so a lobe narrower than the disk is
    /// summed as finely as a wide one.
    /// </summary>
    public static double OverTheSphere(MaterialSample material, Double3 toView, Double3 toLight, double sine)
    {
        double radius = Math.Asin(sine);
        double halfCosine = Double3.Dot(toView, (toView + toLight).Normalized());
        double step = 0.25 * material.Lobe.Alpha * Math.Max(halfCosine, 0.1);
        int rings = (int)Math.Clamp(Math.Ceiling(radius / step), FewestSteps, MostRings);
        int spokes = (int)Math.Clamp(Math.Ceiling(2 * Math.PI * radius / step), FewestSteps, MostSpokes);
        (Double3 across, Double3 up) = RectView.Basis(toLight);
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
                sum += Shine(material: material, toView: toView, toLight: direction, sine: 0) * ringArea;
            }
        }
        return sum / (Math.PI * sine * sine);
    }

    /// <summary>
    /// The renderer's shine of a light of <paramref name="sine"/> on a surface of normal +Z, red channel.
    /// </summary>
    public static double Shine(MaterialSample material, Double3 toView, Double3 toLight, double sine) =>
        material
            .ReflectedTerms(
                normal: Double3.UnitZ,
                toView: toView,
                toLight: toLight,
                tables: BrdfTables.Shared,
                lightSine: sine
            )
            .Specular.X;

    /// <summary>
    /// The shine of the sphere's LTC alone, the model before #328's point-lobe limit: the compensated specular albedo
    /// times the LTC's share of the disk, over π sin² ϕ.
    /// </summary>
    public static double LtcShine(MaterialSample material, Double3 toView, Double3 toLight, double sine)
    {
        double viewCosine = Math.Clamp(toView.Z, MaterialSample.MinViewCosine, 1);
        double share = SphereView.LtcShare(
            normal: Double3.UnitZ,
            toView: toView,
            toLight: toLight,
            lightSine: sine,
            inverse: LtcTable.Shared.Sample(roughness: material.Lobe.Roughness, nDotV: viewCosine)
        );
        Double3 weight = material.CompensatedSpecularAlbedo(
            normal: Double3.UnitZ,
            toView: toView,
            tables: BrdfTables.Shared
        );
        return weight.X * share / (Math.PI * sine * sine);
    }
}
