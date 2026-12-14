namespace Tertius.Rendering;

/// <summary>
/// A sphere light seen from a shaded point (ARCHITECTURE.md, "Sized lights"): the C# copy of sphereLtcShare and its
/// helpers in lighting.glsl. The sphere shows the disk of its tangent cone, which faces the point. The lobe's linearly
/// transformed cosine (LTC) maps that disk to an ellipse, and the share of the lobe that the sphere covers is the
/// cosine's integral over the ellipse's cone, in closed form (Heitz and Hill 2017, "Real-Time Line- and Disk-Light
/// Shading").
/// </summary>
internal static class SphereView
{
    /// <summary>
    /// The sine of the angular radius below which a light shades as a point: there the ellipse's quadric would leave the
    /// float range on the GPU. A light of radius 1 mm passes it within 100 m.
    /// </summary>
    internal const double MinSine = 1e-5;

    /// <summary>The largest sine that the disk takes: at 1 the point lies on the sphere, and the disk shrinks to it.</summary>
    internal const double MaxSine = 0.99;

    /// <summary>
    /// ∫ D dω of the LTC D of <paramref name="inverse"/> over the sphere of angular radius sin⁻¹
    /// <paramref name="lightSine"/> whose center lies along the unit <paramref name="toLight"/>, for a surface of normal
    /// <paramref name="normal"/> seen from <paramref name="toView"/>. The integral is cut at the LTC's own horizon.
    /// </summary>
    public static double LtcShare(
        Double3 normal,
        Double3 toView,
        Double3 toLight,
        double lightSine,
        LtcMatrix inverse
    ) => LtcImage(normal: normal, toView: toView, toLight: toLight, lightSine: lightSine, inverse: inverse).Share;

    /// <summary>
    /// <see cref="LtcShare"/>, and the clearance of the sphere's image above the LTC's own horizon: the height of the
    /// ellipse's center over its half extent in z, in the LTC's space. At 1 or more the horizon cuts none of the image,
    /// and at −1 or less all of it. Where the horizon cuts the image, the LTC's share is Snyder's cut of a sphere, which
    /// misses the lobe: a lamp resting on a floor seen at a grazing view gets 0.02 to 33 times the lobe from it.
    /// </summary>
    public static (double Share, double Clearance) LtcImage(
        Double3 normal,
        Double3 toView,
        Double3 toLight,
        double lightSine,
        LtcMatrix inverse
    )
    {
        (Double3 first, Double3 second) = RectView.Basis(normal, toView);
        Double3 local = new(Double3.Dot(toLight, first), Double3.Dot(toLight, second), Double3.Dot(toLight, normal));
        double sine = Math.Min(lightSine, MaxSine);
        double cosine = Math.Sqrt(1 - sine * sine);

        // The tangent cone's disk, in units of the distance to the center: its center lies cos² ϕ along the axis, and its
        // radius is sin ϕ cos ϕ.
        (Double3 across, Double3 up) = RectView.Basis(local);
        Double3 center = inverse.Transform(local * (cosine * cosine));
        Double3 axisA = inverse.Transform(across * (sine * cosine));
        Double3 axisB = inverse.Transform(up * (sine * cosine));

        // The ellipse's lowest point lies Hypot(a_z, b_z) below its center: above z = 0 the horizon cuts none of it.
        double reach = Math.Sqrt(axisA.Z * axisA.Z + axisB.Z * axisB.Z);
        bool uncut = center.Z >= reach;
        (double formFactor, double height) = EllipseFormFactor(center, axisA, axisB);
        return (
            Share: uncut ? formFactor * height : CutSphere(formFactor, height),
            Clearance: center.Z / Math.Max(reach, 1e-12)
        );
    }

    /// <summary>
    /// The vector form factor of the ellipse center + cos t a + sin t b seen from the origin: its length F, the cosine
    /// integral over its cone with no cut, over π, and the z of its unit direction (Heitz and Hill 2017).
    /// </summary>
    internal static (double FormFactor, double Height) EllipseFormFactor(Double3 center, Double3 a, Double3 b)
    {
        (Double3 first, Double3 second, double firstScale, double secondScale) = PrincipalAxes(a, b);
        var normal = Double3.Cross(first, second);
        if (Double3.Dot(normal, center) < 0)
            normal = -normal;
        double distance = Double3.Dot(normal, center);
        double x0 = Double3.Dot(first, center) / distance;
        double y0 = Double3.Dot(second, center) / distance;

        // The ellipse on the plane at distance 1: (x − x0)² p + (y − y0)² q = 1, the cone's quadric. Its cubic in e is
        // solved for u = e / s, s = max(p, q, 1), from p / s and q / s, so that every coefficient stays within the
        // float range on the GPU: e³ + c₂ e² + c₁ e + c₀ = s³ (u³ + c₂ u² / s + c₁ u / s² + c₀ / s³).
        double p = firstScale * distance * distance;
        double q = secondScale * distance * distance;
        double scale = Math.Max(Math.Max(p, q), 1);
        double ps = p / scale;
        double qs = q / scale;

        double c0 = ps * qs / scale;
        double c1 = ps * qs * (1 + x0 * x0 + y0 * y0) - (ps + qs) / scale;
        double c2 = 1 / scale - ps * (1 + x0 * x0) - qs * (1 + y0 * y0);
        double root = SmallestCubicRoot(c0, c1, c2);

        // F² = e² / (e − e₁)(e − e₃), the derivative of the cubic at its negative root e, the same in u.
        double slope = (3 * root + 2 * c2) * root + c1;
        double formFactor = Math.Abs(root) / Math.Sqrt(slope);
        Double3 direction = ps * x0 / (ps - root) * first + qs * y0 / (qs - root) * second + normal;
        return (formFactor, direction.Z / direction.Length);
    }

    /// <summary>
    /// The ellipse center + cos t a + sin t b by its principal axes: two orthonormal directions, and the inverse squares
    /// of its half axes along them. a and b turn by the Jacobi rotation that makes them meet at a right angle, tan θ the
    /// root of smaller size of t² + 2τ t − 1, τ = (b·b − a·a) / 2 a·b, which stays exact in single floats on the GPU for a
    /// nearly round ellipse, where the eigenvalues' square roots lose every digit.
    /// </summary>
    private static (Double3 First, Double3 Second, double FirstScale, double SecondScale) PrincipalAxes(
        Double3 a,
        Double3 b
    )
    {
        double aa = Double3.Dot(a, a);
        double bb = Double3.Dot(b, b);
        double ab = Double3.Dot(a, b);

        double difference = bb - aa;
        double denominator = difference + Math.CopySign(Math.Sqrt(difference * difference + 4 * ab * ab), difference);
        double tangent = denominator != 0 ? 2 * ab / denominator : 0;
        double cosine = 1 / Math.Sqrt(1 + tangent * tangent);

        Double3 major = cosine * (a - tangent * b);
        Double3 minor = cosine * (tangent * a + b);
        double majorSquare = Double3.Dot(major, major);
        double minorSquare = Double3.Dot(minor, minor);
        return (major / Math.Sqrt(majorSquare), minor / Math.Sqrt(minorSquare), 1 / majorSquare, 1 / minorSquare);
    }

    /// <summary>
    /// The smallest real root of e³ + c₂ e² + c₁ e + c₀, by Blinn's two algorithms for the roots of largest and smallest
    /// magnitude ("How to solve a cubic equation, part 5: back to numerics", 2007), which keep their precision when the
    /// roots differ by orders of magnitude. The three roots must be real.
    /// </summary>
    internal static double SmallestCubicRoot(double c0, double c1, double c2)
    {
        double b = c2 / 3;
        double c = c1 / 3;
        double d = c0;
        double delta1 = c - b * b;
        double delta2 = d - c * b;
        double delta3 = b * d - c * c;
        double discriminant = Math.Sqrt(Math.Max(4 * delta1 * delta3 - delta2 * delta2, 0));

        // Algorithm A: the root of largest magnitude, as (numerator, denominator).
        double theta = Math.Atan2(discriminant, 2 * b * delta1 - delta2) / 3;
        double radius = 2 * Math.Sqrt(Math.Max(-delta1, 0));
        double x1 = radius * Math.Cos(theta);
        double x3 = radius * Math.Cos(theta + 2 * Math.PI / 3);
        (double Num, double Den) large = ((x1 + x3 > 2 * b ? x1 : x3) - b, 1);

        // Algorithm D: the root of smallest magnitude.
        theta = Math.Atan2(d * discriminant, d * delta2 - 2 * c * delta3) / 3;
        radius = 2 * Math.Sqrt(Math.Max(-delta3, 0));
        x1 = radius * Math.Cos(theta);
        x3 = radius * Math.Cos(theta + 2 * Math.PI / 3);
        (double Num, double Den) small = (-d, (x1 + x3 < 2 * c ? x1 : x3) + c);

        // The middle root from the other two.
        double e = large.Den * small.Den;
        double f = -large.Num * small.Den - large.Den * small.Num;
        double g = large.Num * small.Num;
        (double Num, double Den) middle = (c * f - b * g, -b * f + c * e);
        return Math.Min(Math.Min(large.Num / large.Den, small.Num / small.Den), middle.Num / middle.Den);
    }

    /// <summary>
    /// ∫ max(ω_z, 0) dω / π over the sphere of the vector form factor of length <paramref name="formFactor"/>, sin² of its
    /// angular radius, and the unit height <paramref name="height"/> of its center, cut at z = 0 (Snyder 1996, by way of
    /// Lagarde and de Rousiers 2014, "Moving Frostbite to physically based rendering", equation 18).
    /// </summary>
    internal static double CutSphere(double formFactor, double height)
    {
        if (height * height > formFactor)
            return Math.Max(formFactor * height, 0);
        double sine = Math.Sqrt(Math.Max(1 - height * height, 0));
        double x = Math.Sqrt(Math.Max(1 / formFactor - 1, 0));
        double y = -x * height / Math.Max(sine, 1e-30);
        double across = sine * Math.Sqrt(Math.Max(1 - y * y, 0));
        double cut = (height * Math.Acos(Math.Clamp(y, -1, 1)) - x * across) * formFactor + Math.Atan2(across, x);
        return Math.Max(cut / Math.PI, 0);
    }
}
