using System.Collections.Concurrent;
using static Tertius.Rendering.Tests.BrdfTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The specular lobe of a sphere light in the C# BRDF (ARCHITECTURE.md, "Sized lights"). The light keeps about the
/// energy of a point light of the same irradiance, and a mirror never shows it brighter than the light's own surface.
/// Against the GGX lobe integrated over the sphere (<see cref="SphereLobeOracle"/>, #328), the LTC draws the shine where
/// the sphere is wide next to the lobe, and the lobe itself, averaged over the disk, draws it where the lobe changes
/// little across the sphere. A white metal has F = 1, so the specular part is the compensated lobe alone.
/// </summary>
public sealed class SphereLightLobeTests
{
    /// <summary>The sine of the Sun's angular radius from Earth: 6.957 × 10⁸ m over 1 AU.</summary>
    private const double SunSine = 6.957e8 / 1.495978707e11;

    /// <summary>
    /// Roughness from the floor to rough, by the sine of the light's angular radius from the Sun to a lamp 5.7° wide,
    /// by the angle of the light's center from the normal, in rad.
    /// </summary>
    public static TheoryData<double, double, double> Lights
    {
        get
        {
            var lights = new TheoryData<double, double, double>();
            foreach (double roughness in new[] { 0, 0.18, 0.38, 0.8 })
            foreach (double lightSine in new[] { SunSine, 0.03, 0.1 })
            foreach (double lightAngle in new[] { 0, 0.6, 1.2 })
                lights.Add(roughness, lightSine, lightAngle);
            return lights;
        }
    }

    /// <summary>The sizes and angles of <see cref="Lights"/> on a mirror of the roughness floor.</summary>
    public static TheoryData<double, double> LightsOnAMirror
    {
        get
        {
            var lights = new TheoryData<double, double>();
            foreach (double lightSine in new[] { SunSine, 0.03, 0.1 })
            foreach (double lightAngle in new[] { 0, 0.6, 1.2 })
                lights.Add(lightSine, lightAngle);
            return lights;
        }
    }

    private static MaterialSample WhiteMetal(double roughness) =>
        new(BaseColor: new(1, 1, 1), Metallic: 1, Roughness: roughness, Reflectance: 0.5);

    /// <summary>The unit direction toward a light whose center stands <paramref name="lightAngle"/> rad from the normal +Z.</summary>
    private static Double3 TowardLight(double lightAngle) => new(Math.Sin(lightAngle), 0, Math.Cos(lightAngle));

    /// <summary>
    /// The specular part over every view direction from a light of unit irradiance: its radiance times n·v, summed over
    /// the hemisphere. The grid is polar about the mirror direction of the light's center, and its rings crowd toward
    /// it, θ = π u⁴, so the narrowest lobe spans over a hundred of them.
    /// </summary>
    private static double SpecularExitance(double roughness, double lightAngle, double lightSine)
    {
        const int rings = 800,
            spokes = 180;
        MaterialSample metal = WhiteMetal(roughness);
        Double3 toLight = TowardLight(lightAngle);
        Double3 mirror = Mirror(Double3.UnitZ, toLight);
        Double3 across = Double3.Cross(mirror, Double3.UnitY).Normalized();
        var up = Double3.Cross(mirror, across);
        double sum = 0;
        for (int ring = 0; ring < rings; ring++)
        {
            double u = (ring + 0.5) / rings;
            double theta = Math.PI * u * u * u * u;
            double ringWeight = Math.Sin(theta) * (4 * Math.PI * u * u * u / rings) * (2 * Math.PI / spokes);
            for (int spoke = 0; spoke < spokes; spoke++)
            {
                double phi = (spoke + 0.5) / spokes * 2 * Math.PI;
                Double3 toView =
                    Math.Cos(theta) * mirror + Math.Sin(theta) * (Math.Cos(phi) * across + Math.Sin(phi) * up);
                if (toView.Z <= 0)
                    continue;
                DirectTerms terms = metal.ReflectedTerms(
                    normal: Double3.UnitZ,
                    toView: toView,
                    toLight: toLight,
                    tables: BrdfTables.Shared,
                    lightSine: lightSine
                );
                sum += terms.Specular.X * toView.Z * ringWeight;
            }
        }

        return sum;
    }

    [Theory]
    [MemberData(nameof(Lights))]
    public void ASizedLightReflectsBetween85And105PercentOfTheLightOfAPointLight(
        double roughness,
        double lightSine,
        double lightAngle
    )
    {
        double point = SpecularExitance(roughness: roughness, lightAngle: lightAngle, lightSine: 0);
        double sized = SpecularExitance(roughness: roughness, lightAngle: lightAngle, lightSine: lightSine);

        (sized / point)
            .Should()
            .BeInRange(
                0.85,
                1.05,
                "a sphere light of the same irradiance reflects about the point light's energy, within the LTC's fit of "
                    + "the lobe, which adds up to 4.5 % at roughness 0.8 (roughness {0}, sine {1}, {2} rad from the normal)",
                roughness,
                lightSine,
                lightAngle
            );
    }

    [Theory]
    [MemberData(nameof(LightsOnAMirror))]
    public void AMirrorShowsASizedLightNoBrighterThanTheLightsOwnSurface(double lightSine, double lightAngle)
    {
        // A sphere of radiance L_e and angular radius ϕ gives the irradiance E = π sin²ϕ L_e across its axis, so its
        // surface shows E / (π sin²ϕ) per unit irradiance. A mirror shows it times F = 1 and the lobe's compensation.
        MaterialSample mirror = WhiteMetal(0);
        Double3 toLight = TowardLight(lightAngle);
        double surface = 1 / (Math.PI * lightSine * lightSine);
        double brightest = 0;
        for (int ring = 0; ring < 400; ring++)
        for (int spoke = 0; spoke < 36; spoke++)
        {
            // Out from the mirror direction to 3 times the light's angular radius, past the edge of its disc.
            double theta = 3 * Math.Asin(lightSine) * ring / 399.0;
            double phi = spoke / 36.0 * 2 * Math.PI;
            Double3 center = Mirror(Double3.UnitZ, toLight);
            Double3 across = Double3.Cross(center, Double3.UnitY).Normalized();
            var up = Double3.Cross(center, across);
            Double3 toView = Math.Cos(theta) * center + Math.Sin(theta) * (Math.Cos(phi) * across + Math.Sin(phi) * up);
            double nDotV = Math.Max(toView.Z, 1e-4);
            double compensation =
                1 / BrdfTables.Shared.SampleDfg(nDotV: nDotV, roughness: mirror.Lobe.Roughness).LobeAlbedo;
            DirectTerms terms = mirror.ReflectedTerms(
                normal: Double3.UnitZ,
                toView: toView,
                toLight: toLight,
                tables: BrdfTables.Shared,
                lightSine: lightSine
            );
            brightest = Math.Max(brightest, terms.Specular.X / compensation / surface);
        }

        brightest
            .Should()
            .BeLessThanOrEqualTo(
                1.01,
                "a mirror shows a sized light at most at the light's own surface radiance, with no clamp (sine {0}, "
                    + "{1} rad from the normal)",
                lightSine,
                lightAngle
            );
    }

    [Theory]
    [InlineData(0.1, 0.0)]
    [InlineData(0.1, 1.2)]
    [InlineData(0.3, 0.6)]
    public void AMirrorShowsALargeLightAtNearlyItsOwnSurfaceRadianceInsideItsDisc(double lightSine, double lightAngle)
    {
        // The floored lobe spreads a little of the disc's light past its edge.
        MaterialSample mirror = WhiteMetal(0);
        Double3 toLight = TowardLight(lightAngle);
        Double3 toView = Mirror(Double3.UnitZ, toLight);
        double compensation = 1 / BrdfTables.Shared.SampleDfg(nDotV: toView.Z, roughness: 0).LobeAlbedo;
        DirectTerms terms = mirror.ReflectedTerms(
            normal: Double3.UnitZ,
            toView: toView,
            toLight: toLight,
            tables: BrdfTables.Shared,
            lightSine: lightSine
        );

        (terms.Specular.X / compensation * Math.PI * lightSine * lightSine)
            .Should()
            .BeInRange(0.9, 1.0, "the disc shows the light's surface, less the floored lobe's spread");
    }

    [Theory]
    [InlineData(0.3, 0.0)]
    [InlineData(0.3, 0.6)]
    [InlineData(0.5, 0.0)]
    [InlineData(0.5, 0.6)]
    public void AFullyRoughSurfaceReflectsALargeLightWithNearlyThePointLightsEnergy(double lightSine, double lightAngle)
    {
        // The LTC's share gives 1.026 and 1.045 of the point light's energy at sine 0.3 and 0.5, 0.6 rad from the normal.
        double point = SpecularExitance(roughness: 1, lightAngle: lightAngle, lightSine: 0);
        double sized = SpecularExitance(roughness: 1, lightAngle: lightAngle, lightSine: lightSine);

        (sized / point)
            .Should()
            .BeInRange(
                0.95,
                1.05,
                "a fully rough surface reflects a large light with nearly the point light's energy (sine {0}, {1} rad from the "
                    + "normal)",
                lightSine,
                lightAngle
            );
    }

    /// <summary>The share of the lobe over the Sun's disk by which the Sun's shine on rough gold may miss it.</summary>
    private const double SunError = 0.03;

    /// <summary>
    /// The Sun shines on gold of roughness 0.4, 0.6 and 0.8 from 20°, 50° and 70° off the normal, seen from 0° to 85°
    /// off it, in the plane of the light, across it and on the light's side. The shine is the GGX lobe integrated over
    /// the Sun's disk within <see cref="SunError"/>, at grazing views and past the LTC's horizon too. The LTC alone
    /// gave 0.1 to 0.6 of it at grazing views and nothing past its horizon, which darkened the rim of sunlit rough
    /// metal.
    /// </summary>
    [Fact]
    public void TheSunOnRoughGoldShinesAsTheLobeOverItsDiskDoes()
    {
        ConcurrentBag<string> misses = [];
        IEnumerable<(double roughness, double lightZenith, double viewZenith, double azimuth)> cases =
            from roughness in new[] { 0.4, 0.6, 0.8 }
            from lightZenith in new[] { 20.0, 50, 70 }
            from viewZenith in new[] { 0.0, 30, 60, 75, 85 }
            from azimuth in new[] { 180.0, 90, 0 }
            select (roughness, lightZenith, viewZenith, azimuth);
        Parallel.ForEach(
            cases,
            c =>
            {
                MaterialSample gold = new(
                    BaseColor: new(1, 0.71, 0.29),
                    Metallic: 1,
                    Roughness: c.roughness,
                    Reflectance: 0.5
                );
                Double3 toLight = Direction(zenithDegrees: c.lightZenith, azimuthDegrees: 0);
                Double3 toView = Direction(zenithDegrees: c.viewZenith, azimuthDegrees: c.azimuth);
                double shine = SphereLobeOracle.Shine(material: gold, toView: toView, toLight: toLight, sine: SunSine);
                double lobe = SphereLobeOracle.OverTheSphere(
                    material: gold,
                    toView: toView,
                    toLight: toLight,
                    sine: SunSine
                );
                if (Math.Abs(shine / lobe - 1) > SunError)
                    misses.Add($"{c}: the shine is {shine / lobe:F3} of the lobe over the disk");
            }
        );
        foreach (string miss in misses.Order())
            TestReport.Write(miss);
        misses.Should().BeEmpty("the Sun's shine is the lobe integrated over its disk");
    }

    /// <summary>The share of the lobe over the Sun's disk by which the Sun's image in a smooth floor may miss it.</summary>
    private const double MirrorSunError = 0.05;

    /// <summary>
    /// The Sun seen in a metal floor of the least roughness from 0°, 30° and 60° off its normal, from the middle of its
    /// image out past its rim to 1.5 times its angular radius. The shine is the lobe integrated over the Sun's disk within
    /// <see cref="MirrorSunError"/>. The image is about as wide as the floored lobe, and the LTC alone misses it by up to
    /// 11 %: too wide at a view from the normal, so the GPU's image of the Sun in a mirror grew past its bound (#328).
    /// </summary>
    [Fact]
    public void TheSunInASmoothFloorShinesAsTheLobeOverItsDiskDoes()
    {
        MaterialSample mirror = new(BaseColor: new(1, 1, 1), Metallic: 1, Roughness: 0, Reflectance: 0.5);
        double radius = Math.Asin(SunSine);
        List<string> misses = [];
        foreach (double viewZenith in new[] { 0.0, 30, 60 })
        {
            Double3 toView = Direction(zenithDegrees: viewZenith, azimuthDegrees: 0);
            for (int step = 0; step <= 12; step++)
            {
                double offset = 1.5 * radius * step / 12;
                Double3 toLight = Direction(zenithDegrees: viewZenith - offset * 180 / Math.PI, azimuthDegrees: 180);
                double shine = SphereLobeOracle.Shine(
                    material: mirror,
                    toView: toView,
                    toLight: toLight,
                    sine: SunSine
                );
                double lobe = SphereLobeOracle.OverTheSphere(
                    material: mirror,
                    toView: toView,
                    toLight: toLight,
                    sine: SunSine
                );
                if (Math.Abs(shine / lobe - 1) > MirrorSunError)
                    misses.Add(
                        $"view {viewZenith}°, offset {offset:F5} rad: the shine is {shine / lobe:F3} of the lobe"
                    );
            }
        }
        foreach (string miss in misses)
            TestReport.Write(miss);
        misses.Should().BeEmpty("the Sun's image in a smooth floor is the lobe integrated over its disk");
    }

    /// <summary>
    /// The share of a sweep's brightest point above which a point is the sweep's core: there the LTC's shape of the
    /// highlight stays.
    /// </summary>
    private const double CoreShare = 0.1;

    /// <summary>
    /// How far the core may miss the lobe over the sphere: no farther than the LTC alone missed it, plus
    /// <see cref="CoreSlack"/>, or within <see cref="CoreError"/>.
    /// </summary>
    private const double CoreSlack = 0.01,
        CoreError = 0.03;

    /// <summary>The shares of the lobe over the sphere between which the shine must lie in the tail (#328).</summary>
    private const double LeastTailShare = 0.6,
        MostTailShare = 1.2;

    /// <summary>
    /// Sweeps of a light across a metal floor seen from 30°, 60° and 80° off its normal, for roughness 0.05 to 0.5 and
    /// sines of 10⁻⁴ to 0.5: from the view's mirror direction toward the normal, and sideways from it, out to 0.7 rad. In
    /// each sweep's core the shine misses the lobe over the sphere no more than the LTC alone did (by
    /// <see cref="CoreSlack"/>), or by less than <see cref="CoreError"/>, so the highlight keeps its shape. In the tail it
    /// lies between <see cref="LeastTailShare"/> and <see cref="MostTailShare"/> of the lobe (#328), where the LTC alone
    /// gave 0.05 to 3.5 of it. At an 80° view the lobe is far narrower across the plane of the view than along it, and the
    /// LTC's cross-section carries more light than GGX's: there the lobe integrated in strips holds the tail. A sphere of
    /// sine 0.2 or more, or any sphere on a floor of roughness 0.05, is too wide for the strips, and the tail misses the
    /// lobe no more than the LTC alone did.
    /// </summary>
    [Fact]
    public void ASphereLightsTailIsTheLobeIntegratedOverTheSphere()
    {
        ConcurrentBag<string> misses = [];
        IEnumerable<Sweep> sweeps =
            from roughness in new[] { 0.05, 0.1, 0.2, 0.3, 0.5 }
            from viewZenith in new[] { 30.0, 60, 80 }
            from sine in new[] { 1e-4, 1e-3, 0.01, 0.05, 0.2, 0.5 }
            from sideways in new[] { false, true }
            select new Sweep(Roughness: roughness, ViewZenith: viewZenith, Sine: sine, Sideways: sideways);
        Parallel.ForEach(sweeps, sweep => CheckSweep(sweep, misses));
        foreach (string miss in misses.Order())
            TestReport.Write(miss);
        misses.Should().BeEmpty("the tail is the lobe integrated over the sphere");
    }

    /// <summary>
    /// A sweep of a light of <paramref name="Sine"/> across a metal floor of <paramref name="Roughness"/>.
    /// </summary>
    private sealed record Sweep(double Roughness, double ViewZenith, double Sine, bool Sideways)
    {
        /// <summary>
        /// Where the strips leave the tail to the LTC at a grazing view: a sphere so wide that the slope bends too far from
        /// linear across it, or a floor so smooth that even a small sphere spans the lobe's whole cross-section (#328).
        /// </summary>
        public bool KeepsTheLtc => ViewZenith >= 80 && (Sine >= 0.2 || Roughness <= 0.05);
    }

    /// <summary>The offsets of a sweep's lights from the view's mirror direction, in rad.</summary>
    private static readonly double[] Offsets = [0, 0.005, 0.01, 0.02, 0.05, 0.1, 0.2, 0.4, 0.7];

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
            if (toLight.Z < 0.02)
                continue;
            points.Add(
                (
                    offset,
                    SphereLobeOracle.Shine(material: floor, toView: toView, toLight: toLight, sine: sweep.Sine),
                    SphereLobeOracle.LtcShine(material: floor, toView: toView, toLight: toLight, sine: sweep.Sine),
                    SphereLobeOracle.OverTheSphere(material: floor, toView: toView, toLight: toLight, sine: sweep.Sine)
                )
            );
        }
        double peak = points.Max(p => p.Lobe);
        foreach ((double offset, double shine, double ltc, double lobe) in points)
        {
            double share = shine / lobe,
                ltcShare = ltc / lobe;
            bool held = Held(sweep: sweep, core: lobe >= CoreShare * peak, share: share, ltcShare: ltcShare);
            if (!held)
                misses.Add(
                    $"{sweep}, offset {offset}: shine {share:F3} of the lobe over the sphere, the LTC {ltcShare:F3}"
                );
        }
    }

    /// <summary>
    /// Whether a point's shine of <paramref name="share"/> of the lobe over the sphere holds, where the LTC alone gave
    /// <paramref name="ltcShare"/> of it: see <see cref="ASphereLightsTailIsTheLobeIntegratedOverTheSphere"/>.
    /// </summary>
    private static bool Held(Sweep sweep, bool core, double share, double ltcShare)
    {
        if (core)
            return Math.Abs(share - 1) <= Math.Max(Math.Abs(ltcShare - 1) + CoreSlack, CoreError);
        if (sweep.KeepsTheLtc)
            return Math.Abs(Math.Log(share)) <= Math.Abs(Math.Log(ltcShare)) + CoreSlack;
        return share is >= LeastTailShare and <= MostTailShare;
    }

    [Fact]
    public void StripsStayFiniteAtGrazingAndNearlyOppositeEdges()
    {
        Double3 normal = Double3.UnitZ;
        // V nearly opposite L with dot(V, N) < 0 and |V + L| <= 1e-6 returns Strips.None.
        Double3 toLight = new Double3(1, 0, 1e-7).Normalized();
        Double3 toView = new Double3(-1, 0, -5e-8).Normalized();
        LobeStrips
            .OverDisk(normal: normal, toView: toView, toLight: toLight, sine: 0.1, alpha: 0.04)
            .Valid.Should()
            .BeFalse("a half vector with |V + L| <= 1e-6 falls back to the LTC");

        // Grazing half vector near the 1e-6 rise guard stays finite and non-negative.
        Double3 grazingView = new Double3(-0.9999, 0, -0.014).Normalized();
        Double3 grazingLight = new Double3(0.99989, 0.001, 0.014005).Normalized();
        LobeStrips.Strips grazing = LobeStrips.OverDisk(
            normal: normal,
            toView: grazingView,
            toLight: grazingLight,
            sine: 0.05,
            alpha: 0.04
        );
        double.IsFinite(grazing.Integral).Should().BeTrue("grazing strip integral must stay finite");
        grazing.Integral.Should().BeGreaterThanOrEqualTo(0);

        // A quad whose corner approaches 90 degrees from center falls back to Strips.None.
        var nearRect = new RectView(toCenter: new(0, 0, 0.1), halfWidth: new(20, 0, 0), halfHeight: new(0, 20, 0));
        Double3[] nearCorners = [nearRect.Corner(0), nearRect.Corner(1), nearRect.Corner(2), nearRect.Corner(3)];
        LobeStrips
            .OverQuad(
                normal: normal,
                toView: Double3.UnitZ,
                toCenter: nearRect.ToCenter,
                corners: nearCorners,
                alpha: 0.04
            )
            .Valid.Should()
            .BeFalse("a near-hemisphere quad with corner depth <= 1e-2 * |p| falls back to the LTC");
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
