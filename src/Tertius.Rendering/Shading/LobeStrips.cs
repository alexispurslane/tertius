namespace Tertius.Rendering;

/// <summary>
/// The GGX lobe integrated over a light's image in strips (#328), the C# copy of lobeStrips in lighting.glsl
/// (ARCHITECTURE.md, "Sized lights"). The sphere and the rectangle lights share it.
/// </summary>
/// <remarks>
/// The slope of the half vector, s = (h · t₁, h · t₂) / (h · n), carries GGX's distribution as the plain density
/// P₂₂(s) = α² / (π (α² + |s|²)²), and D(h) = P₂₂(s) (1 + |s|²)². The light's directions l = (c + q) / |c + q| lie on
/// the plane through c, the direction to its center, at the coordinates q, where a sphere is a disk of radius tan ϕ and
/// a rectangle a quadrilateral. Near c the slope is linear in q, s ≈ s₀ + J q. Along a line of that plane, then, D
/// integrates in closed form, and so do its first and second moments. The image is cut into chords: a disk along the
/// axis where the slope moves fastest or slowest, a quadrilateral along whichever pair of its sides, and the twist of
/// its perspective, leaves it narrower across in the slope's plane. 3 chords across the narrow axis sum the strips.
/// Each chord's line in the slope's plane goes through its exact slope at its point nearest s = 0, so a chord far from
/// the lobe keeps the lobe's tail. The rest of the integrand, Vis n · l dω / dq, is sampled at D's mean ± its standard
/// deviation along the chord, and the horizon cuts the chord. F and the energy compensation change slowly, and the
/// caller takes them at c. Where the image is wide next to the lobe or large near the lobe's core, 3 chords do not
/// resolve it, and the LTC takes over (<see cref="Weight"/>).
/// </remarks>
internal static class LobeStrips
{
    /// <summary>
    /// The image's width (<see cref="Lens.AxesFor"/>) at which the strips and the LTC each give half of the shine
    /// (<see cref="Weight"/>).
    /// </summary>
    internal const double HalfWayWidth = 1.5;

    /// <summary>
    /// The half extent of the image in the plane through c, in tan of the angle, that adds 1 to its width: the rest of
    /// the integrand, Vis n · l dω / dq, bends across the image by its half extent squared, and 3 chords stop resolving
    /// it on a sphere of sine 0.2 or more (#328).
    /// </summary>
    internal const double SizeScale = 0.15;

    /// <summary>
    /// The squared distance from s = 0 to the image, over α², at which the LTC keeps half of its trust (<see cref="Weight"/>).
    /// </summary>
    internal const double HalfWayTail = 16;

    /// <summary>Below it the shine is the LTC's alone, above 1 minus it the strips' alone.</summary>
    internal const double WeightCut = 1e-3;

    /// <summary>The 3 nodes of Gauss–Legendre and Gauss–Chebyshev quadrature on [−1, 1], symmetric about 0.</summary>
    private static readonly double LegendreNode = Math.Sqrt(0.6),
        ChebyshevNode = Math.Sqrt(0.5);

    /// <summary>
    /// ∫ D Vis n · l dω over a sphere's disk of directions, of radius tan ϕ about <paramref name="toLight"/>, and the
    /// image's width and tail for <see cref="Weight"/>. The chords run along J's right singular vector of the larger or
    /// the smaller rate, whichever leaves the image narrower, and 3 Gauss–Chebyshev chords across sum them.
    /// </summary>
    public static Strips OverDisk(Double3 normal, Double3 toView, Double3 toLight, double sine, double alpha)
    {
        double radius = sine / Math.Sqrt(Math.Max(1 - sine * sine, 1e-12));
        var lens = Lens.At(normal: normal, toView: toView, center: toLight);
        if (!lens.Valid)
            return Strips.None;
        (Flat fast, Flat slow) = lens.Singular();
        Axes byFast = lens.AxesFor(
                middle: default,
                along: fast * radius,
                across: slow * radius,
                twist: default,
                alpha: alpha
            ),
            bySlow = lens.AxesFor(
                middle: default,
                along: slow * radius,
                across: fast * radius,
                twist: default,
                alpha: alpha
            );
        Axes axes = byFast.Width <= bySlow.Width ? byFast : bySlow;
        double sum = 0;
        foreach ((double node, double weight) in Chebyshev)
        {
            double half = Math.Sqrt(1 - node * node);
            Chord chord = lens.CutAtHorizon(axes: axes, chord: new(Offset: node, Least: -half, Most: half));
            sum += weight * lens.Along(axes: axes, chord: chord, alpha: alpha) / half;
        }
        return new(Integral: sum, Width: axes.Width, Tail: axes.Tail);
    }

    /// <summary>
    /// ∫ D Vis n · l dω over a rectangle's image, whose corners are <paramref name="corners"/> from the shaded point,
    /// in the order of <see cref="RectView"/>'s corners, and the image's width and tail for <see cref="Weight"/>. The
    /// image is the quadrilateral of its corners' mean, half sides and twist, and 3 Gauss–Legendre chords across sum it,
    /// each from side to side. A corner behind the plane through the center leaves the face to the LTC.
    /// </summary>
    public static Strips OverQuad(Double3 normal, Double3 toView, Double3 toCenter, Double3[] corners, double alpha)
    {
        Double3 center = toCenter.Normalized();
        var lens = Lens.At(normal: normal, toView: toView, center: center);
        if (!lens.Valid)
            return Strips.None;
        var plane = new Flat[corners.Length];
        for (int i = 0; i < corners.Length; i++)
        {
            double depth = Double3.Dot(corners[i], center);
            if (depth <= 0)
                return Strips.None;
            Double3 q = corners[i] / depth;
            plane[i] = new(Double3.Dot(q, lens.First), Double3.Dot(q, lens.Second));
        }
        Flat middle = (plane[0] + plane[1] + plane[2] + plane[3]) * 0.25,
            width = (plane[2] + plane[3] - plane[0] - plane[1]) * 0.25,
            height = (plane[1] + plane[2] - plane[0] - plane[3]) * 0.25,
            twist = (plane[0] + plane[2] - plane[1] - plane[3]) * 0.25;
        Axes byWidth = lens.AxesFor(middle: middle, along: width, across: height, twist: twist, alpha: alpha),
            byHeight = lens.AxesFor(middle: middle, along: height, across: width, twist: twist, alpha: alpha);
        Axes axes = byWidth.Width <= byHeight.Width ? byWidth : byHeight;
        double sum = 0;
        foreach ((double node, double weight) in Legendre)
        {
            Chord chord = lens.CutAtHorizon(axes: axes, chord: new(Offset: node, Least: -1, Most: 1));
            sum += weight * lens.Along(axes: axes, chord: chord, alpha: alpha);
        }
        return new(Integral: sum, Width: axes.Width, Tail: axes.Tail);
    }

    /// <summary>
    /// The strips' share of the shine against the LTC's, from 0 to 1. The strips hold wherever the image is narrow
    /// next to the lobe and small, 1 / (1 + (width / <see cref="HalfWayWidth"/>)³). On a floor of the least roughness
    /// the LTC misses the Sun's disk by up to 11 %, where the strips miss it by 3 %. Where the image is wide, the LTC takes the rest
    /// only as far as it holds itself: near the lobe's core, 1 / (1 + (tail / <see cref="HalfWayTail"/>)²), and where
    /// its own horizon leaves the image whole (<see cref="LtcTrust"/>). The LTC fits the core of GGX's lobe and misses
    /// its tail at a grazing view by 0.02 to 33 times. The weight is stretched so that it reaches 0 and 1 exactly within
    /// <see cref="WeightCut"/>. A rectangle's LTC is clipped exactly at its horizon, so it passes a
    /// <paramref name="clearance"/> of 1.
    /// </summary>
    internal static double Weight(Strips strips, double clearance)
    {
        if (!strips.Valid)
            return 0;
        double ratio = strips.Width / HalfWayWidth,
            tail = strips.Tail / HalfWayTail;
        double narrow = 1 / (1 + ratio * ratio * ratio),
            core = 1 / (1 + tail * tail);
        double weight = 1 - (1 - narrow) * core * LtcTrust(clearance);
        return Math.Clamp((weight - WeightCut) / (1 - 2 * WeightCut), 0, 1);
    }

    /// <summary>
    /// How far the LTC holds for an image whose clearance above the LTC's own horizon is <paramref name="clearance"/>
    /// (<see cref="SphereView.LtcImage"/>): 1 where the horizon cuts none of the image, 0 where it cuts half of it or more,
    /// and a smoothstep between.
    /// </summary>
    private static double LtcTrust(double clearance)
    {
        double x = Math.Clamp(clearance, 0, 1);
        return x * x * (3 - 2 * x);
    }

    /// <summary>The 3 nodes of Gauss–Chebyshev quadrature of the second kind and their weights.</summary>
    private static (double Node, double Weight)[] Chebyshev =>
        [(-ChebyshevNode, Math.PI / 8), (0, Math.PI / 4), (ChebyshevNode, Math.PI / 8)];

    /// <summary>The 3 nodes of Gauss–Legendre quadrature and their weights.</summary>
    private static (double Node, double Weight)[] Legendre =>
        [(-LegendreNode, 5.0 / 9), (0, 8.0 / 9), (LegendreNode, 5.0 / 9)];

    /// <summary>
    /// The lobe's integral over the image, ∫ P₂₂(s) n · l dω, the image's <paramref name="Width"/>, how far 3 chords are
    /// from resolving the integrand across it (<see cref="Lens.AxesFor"/>), and its <paramref name="Tail"/>, the squared distance from s = 0 to the image over
    /// α². <see cref="Weight"/> turns the two into the strips' share of the shine.
    /// </summary>
    internal readonly record struct Strips(double Integral, double Width, double Tail)
    {
        /// <summary>No image: the half vector toward its center lies below the surface, or a corner lies behind it.</summary>
        public static readonly Strips None = new(Integral: 0, Width: double.PositiveInfinity, Tail: 0);

        public bool Valid => !double.IsPositiveInfinity(Width);
    }

    /// <summary>
    /// A chord at <paramref name="Offset"/> across the image, from <paramref name="Least"/> to <paramref name="Most"/>
    /// along it, in units of the image's half extents, <see cref="Axes"/>.
    /// </summary>
    private readonly record struct Chord(double Offset, double Least, double Most);

    /// <summary>
    /// The image in the plane: its <paramref name="Middle"/>, its half extents <paramref name="Along"/> its chords and
    /// <paramref name="Across"/> them, and its <paramref name="Twist"/>, so that the point (τ, o) of the image is
    /// middle + τ along + o across + τ o twist, and its <paramref name="Width"/> across the chords in the slope's plane,
    /// squared over the lobe's width there. A disk and a parallelogram have no twist, and a rectangle's image in
    /// perspective does.
    /// </summary>
    private readonly record struct Axes(Flat Middle, Flat Along, Flat Across, Flat Twist, double Width, double Tail);

    /// <summary>A vector of a plane: the plane through the light's center, or the slope's plane.</summary>
    private readonly record struct Flat(double X, double Y)
    {
        public static Flat operator +(Flat a, Flat b) => new(a.X + b.X, a.Y + b.Y);

        public static Flat operator -(Flat a, Flat b) => new(a.X - b.X, a.Y - b.Y);

        public static Flat operator *(Flat a, double k) => new(a.X * k, a.Y * k);

        public static double Dot(Flat a, Flat b) => a.X * b.X + a.Y * b.Y;

        public static double Cross(Flat a, Flat b) => a.X * b.Y - a.Y * b.X;

        public double LengthSquared => X * X + Y * Y;
    }

    /// <summary>
    /// The slope of the half vector over the plane through <paramref name="Center"/>, spanned by <paramref name="First"/>
    /// and <paramref name="Second"/>: <paramref name="Slope"/> at the center, and its rates along the two, J's columns.
    /// The slope is measured along <paramref name="Tangent"/> and <paramref name="Bitangent"/>. Not
    /// <paramref name="Valid"/> where the half vector at the center lies on or below the surface.
    /// </summary>
    private readonly record struct Lens(
        Double3 Normal,
        Double3 View,
        Double3 Center,
        Double3 First,
        Double3 Second,
        Double3 Tangent,
        Double3 Bitangent,
        Flat Slope,
        Flat RateFirst,
        Flat RateSecond,
        double ViewCosine,
        bool Valid
    )
    {
        public static Lens At(Double3 normal, Double3 toView, Double3 center)
        {
            (Double3 first, Double3 second) = RectView.Basis(center);
            (Double3 tangent, Double3 bitangent) = RectView.Basis(normal);
            Double3 sum = toView + center;
            double length = sum.Length;
            Double3 half = sum / length;
            double rise = Double3.Dot(half, normal);
            if (rise <= 1e-6)
                return default;
            Flat slope = new(Double3.Dot(half, tangent) / rise, Double3.Dot(half, bitangent) / rise);
            // dl / dq = e at the center, and dh = (e − h (h · e)) / |V + l|.
            Flat Rate(Double3 e)
            {
                Double3 turn = (e - half * Double3.Dot(half, e)) / length;
                double lift = Double3.Dot(turn, normal);
                return new(
                    (Double3.Dot(turn, tangent) - slope.X * lift) / rise,
                    (Double3.Dot(turn, bitangent) - slope.Y * lift) / rise
                );
            }
            return new(
                Normal: normal,
                View: toView,
                Center: center,
                First: first,
                Second: second,
                Tangent: tangent,
                Bitangent: bitangent,
                Slope: slope,
                RateFirst: Rate(first),
                RateSecond: Rate(second),
                ViewCosine: Math.Clamp(Double3.Dot(normal, toView), MaterialSample.MinViewCosine, 1),
                Valid: true
            );
        }

        /// <summary>J q, the slope's change along <paramref name="q"/> of the plane.</summary>
        private Flat Rate(Flat q) => RateFirst * q.X + RateSecond * q.Y;

        /// <summary>The exact slope of the half vector toward the direction at <paramref name="q"/> of the plane.</summary>
        private Flat SlopeAt(Flat q)
        {
            Double3 toLight = (Center + First * q.X + Second * q.Y).Normalized();
            Double3 half = (View + toLight).Normalized();
            double rise = Math.Max(Double3.Dot(half, Normal), 1e-6);
            return new(Double3.Dot(half, Tangent) / rise, Double3.Dot(half, Bitangent) / rise);
        }

        /// <summary>n · (c + q), the numerator of n · l, at <paramref name="q"/> of the plane.</summary>
        private double Rise(Flat q) =>
            Double3.Dot(Normal, Center) + q.X * Double3.Dot(Normal, First) + q.Y * Double3.Dot(Normal, Second);

        /// <summary>
        /// The image of <paramref name="middle"/> and the half extents <paramref name="along"/> its chords and
        /// <paramref name="across"/> them. Its width sums how far 3 chords are from resolving the integrand across the
        /// image. D's part is half the image's extent across the chords in the slope's plane and the slope's bends over
        /// the half extents, squared, over α² plus the squared distance from s = 0 to the image's middle: across the
        /// chords, and along them beyond their ends. Where s = 0 lies past the chords' ends, the lobe changes across them
        /// as slowly as its tail does. The rest's part is the larger half extent squared over <see cref="SizeScale"/>².
        /// </summary>
        public Axes AxesFor(Flat middle, Flat along, Flat across, Flat twist, double alpha)
        {
            Flat alongRate = Rate(along),
                acrossRate = Rate(across);
            double alongLength = Math.Sqrt(Math.Max(alongRate.LengthSquared, 1e-24));
            Flat direction = alongRate * (1 / alongLength);
            double width = Math.Abs(Flat.Cross(acrossRate, direction));
            double reach = alongLength + Math.Abs(Flat.Dot(acrossRate, direction));

            Flat center = Slope + Rate(middle);
            double beyond = Math.Max(Math.Abs(Flat.Dot(center, direction)) - reach, 0),
                aside = Math.Max(Math.Abs(Flat.Cross(center, direction)) - width, 0);

            double alongBend = Bend(middle: middle, step: along),
                acrossBend = Bend(middle: middle, step: across);
            double scale = alpha * alpha + beyond * beyond + aside * aside;
            return new(
                Middle: middle,
                Along: along,
                Across: across,
                Twist: twist,
                Tail: (beyond * beyond + aside * aside) / (alpha * alpha),
                Width: (width * width + alongBend * alongBend + acrossBend * acrossBend) / scale
                    + Math.Max(along.LengthSquared, across.LengthSquared) / (SizeScale * SizeScale)
            );
        }

        /// <summary>How far the exact slope bends from linear over <paramref name="step"/> to either side of
        /// <paramref name="middle"/>: half its second difference's length.</summary>
        private double Bend(Flat middle, Flat step) =>
            0.5 * Math.Sqrt((SlopeAt(middle + step) + SlopeAt(middle - step) - SlopeAt(middle) * 2).LengthSquared);

        /// <summary>The right singular vectors of J, of the larger rate first.</summary>
        public (Flat Fast, Flat Slow) Singular()
        {
            double a = RateFirst.LengthSquared,
                b = Flat.Dot(RateFirst, RateSecond),
                c = RateSecond.LengthSquared;
            double angle = 0.5 * Math.Atan2(2 * b, a - c);
            return (new(Math.Cos(angle), Math.Sin(angle)), new(-Math.Sin(angle), Math.Cos(angle)));
        }

        /// <summary>
        /// ∫ D Vis n · l dω along <paramref name="chord"/>, per unit offset across it. The chord's line in the slope's
        /// plane runs along J's rate, through the exact slope at its point nearest s = 0, which two Gauss–Newton steps
        /// from its middle find. Along that line D's integral and its first and second moments in y have closed forms
        /// (<see cref="OverLine"/>). The rest of the integrand, Vis n · l dω / dq times the image's area per unit τ,
        /// is sampled at D's mean ± its standard deviation along the chord, which integrates it exactly while it is a
        /// quadratic in y. The samples are the integrand's own values, so a Vis n · l that saturates near the horizon
        /// keeps its shape, where a fit through the chord's ends and middle missed by up to 8 %.
        /// </summary>
        public double Along(Axes axes, Chord chord, double alpha)
        {
            if (chord.Most <= chord.Least)
                return 0;
            Flat Point(double tau) =>
                axes.Middle + axes.Across * chord.Offset + (axes.Along + axes.Twist * chord.Offset) * tau;
            Flat rate = Rate(axes.Along + axes.Twist * chord.Offset);
            double speed = Math.Sqrt(Math.Max(rate.LengthSquared, 1e-12));
            Flat direction = rate * (1 / speed);
            double nearest = 0.5 * (chord.Least + chord.Most);
            for (int step = 0; step < 2; step++)
            {
                double miss = Flat.Dot(SlopeAt(Point(nearest)), direction) / speed;
                nearest = Math.Clamp(nearest - miss, chord.Least, chord.Most);
            }
            Flat foot = SlopeAt(Point(nearest));
            double footAlong = Flat.Dot(foot, direction);
            double least = footAlong + (chord.Least - nearest) * speed,
                most = footAlong + (chord.Most - nearest) * speed;
            (double density, double moment, double second) = OverLine(
                alpha: alpha,
                aside: Math.Max(foot.LengthSquared - footAlong * footAlong, 0),
                least: least,
                most: most
            );
            // Vis n · l dω / dq times the image's area per unit τ, at the D-weighted mean ± one standard deviation.
            double mean = moment / density,
                spread = Math.Sqrt(Math.Max(second / density - mean * mean, 0));
            double toTau = 1 / speed,
                offset = nearest - footAlong * toTau;
            double atLow = AreaShine(axes: axes, chord: chord, tau: offset + (mean - spread) * toTau, alpha: alpha),
                atHigh = AreaShine(axes: axes, chord: chord, tau: offset + (mean + spread) * toTau, alpha: alpha);
            return 0.5 * (atLow + atHigh) * density * toTau;
        }

        /// <summary>
        /// Vis · n · l dω / dq at <paramref name="tau"/> along <paramref name="chord"/>, clamped to its ends, times the
        /// image's area per unit τ and per unit offset across there.
        /// </summary>
        private double AreaShine(Axes axes, Chord chord, double tau, double alpha)
        {
            double along = Math.Clamp(tau, chord.Least, chord.Most);
            Flat step = axes.Along + axes.Twist * chord.Offset,
                side = axes.Across + axes.Twist * along;
            Flat q = axes.Middle + axes.Across * chord.Offset + step * along;
            return Shine(q, alpha) * Math.Abs(Flat.Cross(step, side));
        }

        /// <summary>
        /// Vis · n · l times dω / dq, 1 / |c + q|³, at <paramref name="q"/> of the plane: the part of the integrand
        /// besides D. n · l = n · (c + q) / |c + q|, and 0 below the horizon.
        /// </summary>
        private double Shine(Flat q, double alpha)
        {
            double reachSquared = 1 + q.LengthSquared,
                reach = Math.Sqrt(reachSquared);
            return Shade(cosine: Math.Max(Rise(q) / reach, 0), alpha: alpha) / (reachSquared * reach);
        }

        /// <summary>
        /// Vis · n · l at the light's <paramref name="cosine"/>, n · l, with the height-correlated Smith Vis of
        /// <see cref="GgxLobe.Visibility"/>: it changes slowly where n · l is well above α and falls to 0 at the horizon.
        /// </summary>
        private double Shade(double cosine, double alpha)
        {
            double squared = alpha * alpha;
            double viewPart = Math.Sqrt(ViewCosine * ViewCosine * (1 - squared) + squared),
                lightPart = Math.Sqrt(cosine * cosine * (1 - squared) + squared);
            return 0.5 * cosine / (cosine * viewPart + ViewCosine * lightPart);
        }

        /// <summary>
        /// ∫ D dy, ∫ y D dy and ∫ y² D dy from <paramref name="least"/> to <paramref name="most"/> along a line of the
        /// slope's plane whose squared distance from s = 0 is <paramref name="aside"/>, with y measured from its point
        /// nearest s = 0. D = α² (b + y²)² / (π (a² + y²)²) there, with b = 1 + p² and a² = α² + p², so with
        /// k = b − a² = 1 − α² the integrand splits into 1 + 2 k / (a² + y²) + k² / (a² + y²)², each in closed form. The
        /// differences of the arctangents and of the fractions are taken as single terms, so a short chord far in the
        /// tail keeps its precision in float.
        /// </summary>
        private static (double Density, double Moment, double Second) OverLine(
            double alpha,
            double aside,
            double least,
            double most
        )
        {
            double squared = alpha * alpha + aside,
                root = Math.Sqrt(squared),
                k = 1 - alpha * alpha;

            double span = most - least,
                atLeast = squared + least * least,
                atMost = squared + most * most;
            double angle = Math.Atan2(root * span, squared + least * most);
            double fraction = span * (squared - least * most) / (atLeast * atMost);
            double inverseSquare = fraction / (2 * squared) + angle / (2 * squared * root);
            double squares = span * (least + most),
                cubes = span * (least * least + least * most + most * most);

            double density = span + 2 * k * angle / root + k * k * inverseSquare;
            double moment = 0.5 * squares + k * Math.Log(atMost / atLeast) + k * k * squares / (2 * atLeast * atMost);
            double second = cubes / 3 + 2 * k * (span - root * angle) + k * k * (angle / (2 * root) - 0.5 * fraction);
            double scale = alpha * alpha / Math.PI;
            return (scale * density, scale * moment, scale * second);
        }

        /// <summary><paramref name="chord"/> cut to where τ a + b ≥ 0 along it.</summary>
        public static Chord Cut(Chord chord, double a, double b)
        {
            if (Math.Abs(a) < 1e-12)
                return b >= 0 ? chord : chord with { Most = chord.Least };
            double edge = -b / a;
            return a > 0
                ? chord with
                {
                    Least = Math.Max(chord.Least, edge),
                }
                : chord with
                {
                    Most = Math.Min(chord.Most, edge),
                };
        }

        /// <summary><paramref name="chord"/> cut where its direction falls below the horizon.</summary>
        public Chord CutAtHorizon(Axes axes, Chord chord)
        {
            double atStart = Rise(axes.Middle + axes.Across * chord.Offset);
            double rate = Rise(axes.Along + axes.Twist * chord.Offset) - Rise(default);
            return Cut(chord: chord, a: rate, b: atStart);
        }
    }
}
