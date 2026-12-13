using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The core of a reflection lobe (reflection_core.glsl, #281): the half vectors within 7.2° of the normal, which the
/// reflection rays draw from GGX's visible normals. Each case of reflection_core_probe.comp draws 16384 core directions at
/// one roughness and view (16384 draws), and the means of 1 / density and (l·n)² / density over the draws must equal the integrals of
/// 1 and (l·n)² over the reflected core, which the test sums over the cap of half vectors in doubles. A draw outside the
/// core, a density of the wrong shape or scale, or a view that turns past the cap's reach changes them. The core's share
/// of the visible normals must equal their integral over the cap.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ReflectionCoreTests(ITestOutputHelper output)
{
    private static readonly float[] Roughnesses = [0.1f, 0.2f, 0.25f, 0.3f, 0.38f, 0.5f, 0.6f];

    private static readonly float[] ViewDegrees = [0, 30, 60, 75, 82, 84, 88];

    /// <summary>The core's half angle, 7.2°, and the least cosine of the view at which the core's draw takes the view itself.</summary>
    private const double CoreDegrees = 7.2,
        CoreViewCosine = 0.1305;

    /// <summary>How far a mean of the 16384 Hammersley draws may lie from the integral, as a share of it.</summary>
    private const double Tolerance = 0.01;

    private static (Vector3d Normal, Vector3d View, double Alpha) CaseOf(int index)
    {
        double roughness = Roughnesses[index / 7];
        double theta = ViewDegrees[index % 7] * Math.PI / 180;
        double phi = 37.0 * index * Math.PI / 180;
        Vector3d n = new Vector3d(0.3, 1, -0.2).Normalized();
        Vector3d t = n.Cross(new(0, 0, 1)).Normalized();
        Vector3d b = n.Cross(t);
        Vector3d v = Math.Sin(theta) * (Math.Cos(phi) * t + Math.Sin(phi) * b) + Math.Cos(theta) * n;
        return (n, v, roughness * roughness);
    }

    /// <summary>The view that the core's draw takes: the view itself, or turned toward the normal to <see cref="CoreViewCosine"/>.</summary>
    private static Vector3d DrawViewOf(Vector3d n, Vector3d v)
    {
        double nv = n.Dot(v);
        if (nv >= CoreViewCosine)
            return v;
        Vector3d across = (v - nv * n).Normalized();
        return Math.Sqrt(1 - CoreViewCosine * CoreViewCosine) * across + CoreViewCosine * n;
    }

    /// <summary>
    /// The integrals over the cap of half vectors h within <see cref="CoreDegrees"/> of the normal, with V·h above 0, of
    /// 4 V·h and of 4 V·h (l·n)², l = reflect(−V, h): the solid angle of the reflected core and its moment. Also the
    /// visible normals' mass in the cap for the draw's view w, G1(w) max(w·h, 0) D(h) / (n·w).
    /// </summary>
    private static (double SolidAngle, double Moment, double Share) IntegralsOf(Vector3d n, Vector3d view, double alpha)
    {
        Vector3d t = n.Cross(new(0, 0, 1)).Normalized();
        Vector3d b = n.Cross(t);
        Vector3d w = DrawViewOf(n, view);
        double nw = n.Dot(w);
        double alphaSq = alpha * alpha;
        double g1 = 2 * nw / (nw + Math.Sqrt(alphaSq + (1 - alphaSq) * nw * nw));
        const int thetaSteps = 400,
            phiSteps = 800;
        double cap = CoreDegrees * Math.PI / 180;
        double solidAngle = 0,
            moment = 0,
            share = 0;
        for (int i = 0; i < thetaSteps; i++)
        {
            double theta = (i + 0.5) / thetaSteps * cap;
            double cosTheta = Math.Cos(theta);
            double d = cosTheta * cosTheta * (alphaSq - 1) + 1;
            double distribution = alphaSq / (Math.PI * d * d);
            for (int j = 0; j < phiSteps; j++)
            {
                double phi = (j + 0.5) / phiSteps * 2 * Math.PI;
                Vector3d h = Math.Sin(theta) * (Math.Cos(phi) * t + Math.Sin(phi) * b) + cosTheta * n;
                double area = Math.Sin(theta) * (cap / thetaSteps) * (2 * Math.PI / phiSteps);
                share += g1 * Math.Max(w.Dot(h), 0) * distribution / nw * area;
                double vh = view.Dot(h);
                if (vh <= 0)
                    continue;
                Vector3d l = 2 * vh * h - view;
                double ln = l.Dot(n);
                solidAngle += 4 * vh * area;
                moment += 4 * vh * ln * ln * area;
            }
        }
        return (solidAngle, moment, share);
    }

    /// <summary>
    /// At roughness 0.1 to 0.6, where the core is the 7.2° cap (#281: no whole lobe below 0.25), and views from the normal to 88° from it, every core draw lies in the core, the draws'
    /// density integrates to the reflected core's solid angle and moment, and the core's share is the visible normals'
    /// mass in the cap. At the normal the share is tan²θc / (α² + tan²θc), the c of #281's Expected 2.
    /// </summary>
    [Fact]
    public void TheCoreDrawsDensityAndShareMatchTheirIntegralsOverTheCap()
    {
        VulkanRenderer renderer = Gpu.Headless(width: 64, height: 8, screenTrace: ScreenTrace.Default, warmUpFrames: 0);
        try
        {
            var probe = ScreenTraceProbe.On(renderer, "reflection_core_probe.comp");
            renderer.Render(Dark(), 1f);
            float[] values = probe.Read();
            for (int index = 0; index < Roughnesses.Length * ViewDegrees.Length; index++)
            {
                (Vector3d n, Vector3d v, double alpha) = CaseOf(index);
                (double solidAngle, double moment, double share) = IntegralsOf(n, v, alpha);
                float drawnSolidAngle = values[4 * index],
                    drawnMoment = values[4 * index + 1],
                    drawnShare = values[4 * index + 2],
                    outside = values[4 * index + 3];
                string line =
                    $"roughness {Roughnesses[index / 7]:F2}, view {ViewDegrees[index % 7]}°: solid angle {drawnSolidAngle:F5} of {solidAngle:F5}, moment {drawnMoment:F5} of {moment:F5}, share {drawnShare:F4} of {share:F4}, outside {outside:F4}";
                output.WriteLine(line);
                TestReport.Write(line);
                // Float rounding can put a draw on the cap's rim a hair outside it, where it weighs 0.
                outside.Should().BeLessThan(0.001f, $"every core draw lies in the core ({line})");
                ((double)drawnSolidAngle).Should().BeApproximately(solidAngle, Tolerance * solidAngle, line);
                ((double)drawnMoment).Should().BeApproximately(moment, Tolerance * moment + 1e-6, line);
                ((double)drawnShare).Should().BeApproximately(share, Tolerance * share, line);
                if (ViewDegrees[index % 7] == 0)
                {
                    double tanSq = Math.Pow(Math.Tan(CoreDegrees * Math.PI / 180), 2);
                    ((double)drawnShare).Should().BeApproximately(tanSq / (alpha * alpha + tanSq), Tolerance, line);
                }
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A reflection ray's two numbers are (angle, radial), the order of reflectionNumbersOf. Both come from the blue-noise
    /// mask's radial bytes (#281): the angle from the ray's own cell, which spreads it evenly over a neighborhood, and
    /// the radius from a second read far from that cell. The core draw must take the first as the draw's angle around the
    /// cap's center and the second as its radius. Read the other way, the evenly spread number becomes the radius: at
    /// roughness 0.1 a smooth floor's reflected side edge then widened from main's 4.46 px to 4.80 px (#281).
    /// At the normal view the cap's ellipse is a circle about the normal, so the draw of (a, ρ) lies at the angle 2πa
    /// about the normal and at √ρ of the cap's radius on the stretched view's disk.
    /// </summary>
    [Fact]
    public void TheCoreDrawTakesTheMasksAngleAsItsAngleAndItsRadialNumberAsItsRadius()
    {
        VulkanRenderer renderer = Gpu.Headless(width: 64, height: 8, screenTrace: ScreenTrace.Default, warmUpFrames: 0);
        try
        {
            var probe = ScreenTraceProbe.On(renderer, "reflection_core_numbers_probe.comp");
            renderer.Render(Dark(), 1f);
            float[] values = probe.Read();
            const int steps = 8;
            for (int index = 0; index < 2 * steps * steps; index++)
            {
                int step = index % (steps * steps);
                double angle = (step % steps + 0.3) / steps,
                    radial = (step / steps + 0.5) / steps;
                float turn = values[4 * index],
                    radius = values[4 * index + 1];
                double turnError = Math.Abs(turn - angle);
                turnError = Math.Min(turnError, 1 - turnError);
                string line =
                    $"roughness {(index < steps * steps ? 0.1 : 0.2):F1}, numbers ({angle:F4}, {radial:F4}): turn {turn:F4}, radius {radius:F4} of {Math.Sqrt(radial):F4}";
                output.WriteLine(line);
                turnError.Should().BeLessThan(1e-3, $"the angle number is the draw's angle ({line})");
                ((double)radius)
                    .Should()
                    .BeApproximately(Math.Sqrt(radial), 1e-3, $"the radial number is the draw's radius ({line})");
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>A double-precision vector for the cap's sums.</summary>
    private readonly record struct Vector3d(double X, double Y, double Z)
    {
        public double Dot(Vector3d o) => X * o.X + Y * o.Y + Z * o.Z;

        public Vector3d Cross(Vector3d o) => new(Y * o.Z - Z * o.Y, Z * o.X - X * o.Z, X * o.Y - Y * o.X);

        public Vector3d Normalized() => this / Math.Sqrt(Dot(this));

        public static Vector3d operator +(Vector3d a, Vector3d b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

        public static Vector3d operator -(Vector3d a, Vector3d b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

        public static Vector3d operator *(double s, Vector3d a) => new(s * a.X, s * a.Y, s * a.Z);

        public static Vector3d operator /(Vector3d a, double s) => new(a.X / s, a.Y / s, a.Z / s);
    }
}
