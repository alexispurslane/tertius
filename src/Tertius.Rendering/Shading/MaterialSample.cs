namespace Tertius.Rendering;

/// <summary>A material at one point, after its maps, as the BRDF reads it.</summary>
/// <remarks>The terms and their sources are in https://github.com/alexispurslane/tertius/wiki/pbr-brdf, "The BRDF".</remarks>
internal readonly record struct MaterialSample(Double3 BaseColor, double Metallic, double Roughness, double Reflectance)
{
    // A normal map can turn the shading normal away from the eye, and the visibility term divides by μ.
    internal const double MinViewCosine = 1e-4;

    private static Double3 One => new(1, 1, 1);

    /// <summary>The Lambert color, b (1 − m): a metal has none.</summary>
    public Double3 DiffuseColor => BaseColor * (1 - Metallic);

    /// <summary>The share of light reflected head on, per channel: 0.16 ρ² for a non-metal, b for a metal.</summary>
    public Double3 F0 => One * ((1 - Metallic) * 0.16 * Reflectance * Reflectance) + BaseColor * Metallic;

    /// <summary>The GGX lobe of the material's roughness, after the floor.</summary>
    public GgxLobe Lobe => new(Roughness);

    /// <summary>Schlick's Fresnel term at the cosine of the view direction to the half vector.</summary>
    public Double3 Fresnel(double vDotH) => F0 + (One - F0) * Math.Pow(1 - vDotH, 5);

    /// <summary>f_ss, the BRDF with single scattering, per steradian, for unit directions above the horizon.</summary>
    public Double3 SingleScatteringBrdf(Double3 normal, Double3 toView, Double3 toLight) =>
        DiffuseColor / Math.PI + SingleScatteringLobe(normal: normal, toView: toView, toLight: toLight);

    /// <summary>
    /// f · max(n·l, 0): the share of the irradiance from <paramref name="toLight"/> that the point sends toward
    /// <paramref name="toView"/>, per steradian, with the energy compensation.
    /// </summary>
    /// <param name="lightSine">sin ϕ of the light's angular radius at the point, R / d: 0 for a point light.</param>
    public Double3 Reflected(Double3 normal, Double3 toView, Double3 toLight, BrdfTables tables, double lightSine)
    {
        DirectTerms terms = ReflectedTerms(
            normal: normal,
            toView: toView,
            toLight: toLight,
            tables: tables,
            lightSine: lightSine
        );
        return terms.Diffuse + terms.Specular;
    }

    /// <summary>
    /// <see cref="Reflected"/> in its two parts, the C# copy of surfaceResponse: c_diff / π · (n·l) toward the light's
    /// center, and the compensated lobe times n·l of a point light, or <see cref="SphereSpecular"/> for a light whose sine
    /// reaches <see cref="SphereView.MinSine"/> (ARCHITECTURE.md, "Sized lights").
    /// </summary>
    /// <param name="lightSine">sin ϕ of the light's angular radius at the point, R / d: 0 for a point light.</param>
    public DirectTerms ReflectedTerms(
        Double3 normal,
        Double3 toView,
        Double3 toLight,
        BrdfTables tables,
        double lightSine
    )
    {
        double nDotL = Double3.Dot(normal, toLight);
        if (nDotL <= 0)
            return default;
        Double3 diffuse = DiffuseColor / Math.PI * nDotL;
        if (lightSine >= SphereView.MinSine)
            return new(
                Diffuse: diffuse,
                Specular: SphereSpecular(
                    normal: normal,
                    toView: toView,
                    toLight: toLight,
                    lightSine: lightSine,
                    tables: tables
                )
            );
        double lobeAlbedo = tables.SampleDfg(nDotV: ViewCosine(normal, toView), roughness: Lobe.Roughness).LobeAlbedo;
        Double3 lobe = SingleScatteringLobe(normal: normal, toView: toView, toLight: toLight);
        return new(Diffuse: diffuse, Specular: lobe * EnergyCompensation(lobeAlbedo) * nDotL);
    }

    /// <summary>
    /// The light of a tube light toward <paramref name="toView"/> per unit of its face radiance, the C# copy of tubeResponse
    /// in lighting.glsl (ARCHITECTURE.md, "Tube lights"): c_diff / π · (n · <see cref="TubeView.CosineVector"/>), and the
    /// compensated specular albedo times the lobe's LTC share over the capsule's silhouette, blended with lobe strips in
    /// the grazing tail (#355). Nothing where the cosine vector points below the surface.
    /// </summary>
    public DirectTerms TubeTerms(Double3 normal, Double3 toView, TubeView tube, BrdfTables tables)
    {
        double cosine = Double3.Dot(normal, tube.CosineVector);
        if (cosine <= 0)
            return default;
        Double3 diffuse = DiffuseColor / Math.PI * cosine;
        if (TubePointSpecular(normal: normal, toView: toView, tube: tube, tables: tables) is { } pointSpecular)
            return new(Diffuse: diffuse, Specular: pointSpecular);

        (LobeStrips.Strips strips, Double3 stripDir) = LobeStrips.OverTube(
            normal: normal,
            toView: toView,
            tube: tube,
            alpha: Lobe.Alpha
        );
        double weight = LobeStrips.Weight(strips: strips, clearance: 1);
        Double3 specular = Double3.Zero;
        if (weight < 1)
        {
            double share = tube.LtcShare(
                normal: normal,
                toView: toView,
                inverse: LtcTable.Shared.Sample(roughness: Lobe.Roughness, nDotV: ViewCosine(normal, toView))
            );
            specular =
                CompensatedSpecularAlbedo(normal: normal, toView: toView, tables: tables) * (share * (1 - weight));
        }
        if (weight > 0)
        {
            specular +=
                StripsSpecular(
                    normal: normal,
                    toView: toView,
                    toLight: stripDir,
                    integral: strips.Integral,
                    tables: tables
                ) * weight;
        }
        return new(Diffuse: diffuse, Specular: specular);
    }

    private Double3? TubePointSpecular(Double3 normal, Double3 toView, TubeView tube, BrdfTables tables)
    {
        double distanceSquared = tube.ToCenter.LengthSquared;
        if (
            distanceSquared <= 1e-12
            || Double3.Dot(normal, tube.ToCenter) <= Math.Abs(Double3.Dot(normal, tube.HalfSegment)) + 2 * tube.Radius
        )
            return null;
        double distance = Math.Sqrt(distanceSquared);
        Double3 toCenter = tube.ToCenter / distance;
        if (
            !LobeStrips.IsPoint(
                normal: normal,
                toView: toView,
                toLight: toCenter,
                angularRadius: (tube.HalfSegment.Length + tube.Radius) / distance,
                alpha: Lobe.Alpha
            )
        )
            return null;
        double lobeAlbedo = tables.SampleDfg(nDotV: ViewCosine(normal, toView), roughness: Lobe.Roughness).LobeAlbedo;
        return SingleScatteringLobe(normal: normal, toView: toView, toLight: toCenter)
            * EnergyCompensation(lobeAlbedo)
            * (Double3.Dot(normal, toCenter) * tube.SolidAngle);
    }

    /// <summary>
    /// The light of a rectangle light toward <paramref name="toView"/> per unit of its face radiance, the C# copy of
    /// rectResponse in lighting.glsl (ARCHITECTURE.md, "Rectangle lights"): c_diff / π times the face's cosine integral cut
    /// at the horizon, and the compensated specular albedo times the share of the LTC of the lobe that the face covers. A
    /// far face (<see cref="RectView.ShadesAsPointOn"/>) gives n · L times its projected solid angle as the cosine
    /// integral, and on a surface of at least <see cref="RectView.PointRoughness"/> it gives the point light's response
    /// times that solid angle.
    /// </summary>
    public DirectTerms RectTerms(Double3 normal, Double3 toView, RectView rect, BrdfTables tables, LtcTable ltc)
    {
        bool point = rect.ShadesAsPointOn(normal);
        double solidAngle = rect.PointSolidAngle;
        Double3 toCenter = rect.ToCenter.Normalized();
        double extent = Math.Max(rect.HalfWidth.Length, rect.HalfHeight.Length);
        if (
            point
            && (
                Roughness >= RectView.PointRoughness
                || LobeStrips.IsPoint(
                    normal: normal,
                    toView: toView,
                    toLight: toCenter,
                    angularRadius: extent / Math.Max(rect.ToCenter.Length, 1e-6),
                    alpha: Lobe.Alpha
                )
            )
        )
        {
            DirectTerms sphere = ReflectedTerms(
                normal: normal,
                toView: toView,
                toLight: toCenter,
                tables: tables,
                lightSine: 0
            );
            return new(Diffuse: sphere.Diffuse * solidAngle, Specular: sphere.Specular * solidAngle);
        }
        double cosine = point ? Double3.Dot(normal, toCenter) * solidAngle : rect.ClippedCosine(normal);
        if (cosine <= 0)
            return default;
        double share = rect.LtcShare(
            normal: normal,
            toView: toView,
            inverse: ltc.Sample(roughness: Lobe.Roughness, nDotV: ViewCosine(normal, toView))
        );
        Double3 ltcShine = CompensatedSpecularAlbedo(normal: normal, toView: toView, tables: tables) * share;
        LobeStrips.Strips strips = LobeStrips.OverQuad(
            normal: normal,
            toView: toView,
            toCenter: rect.ToCenter,
            corners: [rect.Corner(0), rect.Corner(1), rect.Corner(2), rect.Corner(3)],
            alpha: Lobe.Alpha
        );
        double weight = LobeStrips.Weight(strips: strips, clearance: 1);
        Double3 lobe = StripsSpecular(
            normal: normal,
            toView: toView,
            toLight: toCenter,
            integral: strips.Integral,
            tables: tables
        );
        return new(Diffuse: DiffuseColor / Math.PI * cosine, Specular: ltcShine * (1 - weight) + lobe * weight);
    }

    /// <summary>
    /// The C# copy of hemisphereAmbient: the diffuse color by the normal's sky share, and the compensated specular albedo
    /// by the lobe's sky share.
    /// </summary>
    public AmbientTerms HemisphereTerms(
        Double3 normal,
        Double3 toView,
        Double3 sky,
        Double3 ground,
        double normalSkyShare,
        double lobeSkyShare,
        BrdfTables tables
    ) =>
        new(
            Diffuse: DiffuseColor * Double3.Lerp(ground, sky, normalSkyShare),
            Specular: CompensatedSpecularAlbedo(normal: normal, toView: toView, tables: tables)
                * Double3.Lerp(ground, sky, lobeSkyShare)
        );

    /// <summary>
    /// The C# copy of ambientLight: the light that the hemisphere ambient light sends toward <paramref name="toView"/>,
    /// as the sum of its diffuse and specular terms.
    /// </summary>
    public Double3 ReflectedHemisphere(
        Double3 normal,
        Double3 toView,
        Double3 sky,
        Double3 ground,
        double normalSkyShare,
        double lobeSkyShare,
        BrdfTables tables
    )
    {
        AmbientTerms terms = HemisphereTerms(
            normal: normal,
            toView: toView,
            sky: sky,
            ground: ground,
            normalSkyShare: normalSkyShare,
            lobeSkyShare: lobeSkyShare,
            tables: tables
        );
        return terms.Diffuse + terms.Specular;
    }

    /// <summary>
    /// E · c, the compensated specular albedo per channel: the share of a uniform light that the specular part sends
    /// toward <paramref name="toView"/>. It weights the ambient specular term, and a pane lets through what it leaves.
    /// </summary>
    public Double3 CompensatedSpecularAlbedo(Double3 normal, Double3 toView, BrdfTables tables)
    {
        (double schlickPart, double lobeAlbedo) = tables.SampleDfg(
            nDotV: ViewCosine(normal, toView),
            roughness: Lobe.Roughness
        );
        return (One * schlickPart + F0 * (lobeAlbedo - schlickPart)) * EnergyCompensation(lobeAlbedo);
    }

    /// <summary>
    /// T = (1 − opacity)(1 − E · c), per channel and clamped to [0, 1]: the share of the light behind a pane of this
    /// material that passes through it toward <paramref name="toView"/> (ARCHITECTURE.md, "Transparent objects").
    /// </summary>
    /// <param name="opacity">The base color's alpha, clamped to [0, 1] as the transparent pass clamps it.</param>
    public Double3 Transmittance(double opacity, Double3 normal, Double3 toView, BrdfTables tables)
    {
        Double3 passed =
            (1 - Math.Clamp(opacity, 0, 1))
            * (One - CompensatedSpecularAlbedo(normal: normal, toView: toView, tables: tables));
        return new(Math.Clamp(passed.X, 0, 1), Math.Clamp(passed.Y, 0, 1), Math.Clamp(passed.Z, 0, 1));
    }

    /// <summary>μ, the cosine of the view direction to the normal, with its floor.</summary>
    private static double ViewCosine(Double3 normal, Double3 toView) =>
        Math.Clamp(Double3.Dot(normal, toView), MinViewCosine, 1);

    /// <summary>
    /// The C# copy of sphereSpecular: the shine of a sphere light per unit irradiance (ARCHITECTURE.md, "Sized lights").
    /// It is the lobe integrated over the sphere's disk in strips (<see cref="LobeStrips.OverDisk"/>), and where the
    /// sphere is wide next to the lobe near its core, the compensated specular albedo times the share of the lobe's LTC
    /// that the sphere covers (<see cref="SphereView.LtcImage"/>). <see cref="LobeStrips.Weight"/> blends the two, and
    /// each is over π sin² ϕ, the sphere's face radiance per unit irradiance (#328).
    /// </summary>
    private Double3 SphereSpecular(Double3 normal, Double3 toView, Double3 toLight, double lightSine, BrdfTables tables)
    {
        double sine = Math.Min(lightSine, SphereView.MaxSine);
        double radius = sine / Math.Sqrt(Math.Max(1 - sine * sine, 1e-12));
        if (
            Double3.Dot(normal, toLight) > 2 * radius
            && LobeStrips.IsPoint(
                normal: normal,
                toView: toView,
                toLight: toLight,
                angularRadius: radius,
                alpha: Lobe.Alpha
            )
        )
        {
            double lobeAlbedo = tables
                .SampleDfg(nDotV: ViewCosine(normal, toView), roughness: Lobe.Roughness)
                .LobeAlbedo;
            return SingleScatteringLobe(normal: normal, toView: toView, toLight: toLight)
                * EnergyCompensation(lobeAlbedo)
                * Double3.Dot(normal, toLight);
        }
        LobeStrips.Strips strips = LobeStrips.OverDisk(
            normal: normal,
            toView: toView,
            toLight: toLight,
            sine: sine,
            alpha: Lobe.Alpha
        );
        (double share, double clearance) = SphereView.LtcImage(
            normal: normal,
            toView: toView,
            toLight: toLight,
            lightSine: sine,
            inverse: LtcTable.Shared.Sample(roughness: Lobe.Roughness, nDotV: ViewCosine(normal, toView))
        );
        double weight = LobeStrips.Weight(strips: strips, clearance: clearance);
        Double3 ltc = CompensatedSpecularAlbedo(normal: normal, toView: toView, tables: tables) * share;
        Double3 lobe = StripsSpecular(
            normal: normal,
            toView: toView,
            toLight: toLight,
            integral: strips.Integral,
            tables: tables
        );
        return (ltc * (1 - weight) + lobe * weight) / (Math.PI * sine * sine);
    }

    /// <summary>
    /// The compensated lobe integrated over a light's image, from the strips' <paramref name="integral"/>, ∫ D Vis n · l dω:
    /// times the part of the lobe that changes slowly across it, F · c, at <paramref name="toLight"/>.
    /// </summary>
    private Double3 StripsSpecular(Double3 normal, Double3 toView, Double3 toLight, double integral, BrdfTables tables)
    {
        Double3 halfVector = (toView + toLight).Normalized();
        double lobeAlbedo = tables.SampleDfg(nDotV: ViewCosine(normal, toView), roughness: Lobe.Roughness).LobeAlbedo;
        return Fresnel(Double3.Dot(toView, halfVector)) * EnergyCompensation(lobeAlbedo) * integral;
    }

    /// <summary>D · Vis · F, the GGX lobe with single scattering, per steradian.</summary>
    private Double3 SingleScatteringLobe(Double3 normal, Double3 toView, Double3 toLight)
    {
        Double3 halfVector = (toView + toLight).Normalized();
        GgxLobe lobe = Lobe;
        double distribution = lobe.Distribution(Double3.Dot(normal, halfVector));
        double visibility = lobe.Visibility(nDotL: Double3.Dot(normal, toLight), nDotV: ViewCosine(normal, toView));
        return Fresnel(Double3.Dot(toView, halfVector)) * (distribution * visibility);
    }

    /// <summary>
    /// c = 1 + F0 (1 / E₁ − 1), per channel, from the lobe albedo E₁: gives back the light that single scattering
    /// loses.
    /// </summary>
    private Double3 EnergyCompensation(double lobeAlbedo) => One + F0 * (1 / lobeAlbedo - 1);
}
