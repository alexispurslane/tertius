namespace Tertius.Rendering;

/// <summary>
/// A tube light's capsule seen from a shaded point, per unit of its face radiance (ARCHITECTURE.md, "Tube lights"): the
/// C# copy of tubeView and tubeLtcShare in lighting.glsl. The side counts as a line whose elements show the cylinder's
/// width 2R sin ψ, and the two ends as two half spheres at the segment's ends. The specular part integrates the lobe's
/// LTC over the capsule's exact silhouette, cut at the LTC's own horizon.
/// </summary>
internal readonly record struct TubeView
{
    /// <summary>Maximum angular step, in rad, along a capsule end-cap silhouette arc before subdivision.</summary>
    private const double CapStep = Math.PI / 8;

    /// <summary>Minimum dot product between two consecutive LTC-space cap vertices before adaptive subdivision.</summary>
    private const double ChordDot = 0.85;

    /// <summary>Half-length to radius ratio below which a capsule shades as its end sphere.</summary>
    private const double ShortSegmentRatio = 1e-6;

    /// <summary>
    /// The capsule around the segment from <paramref name="toCenter"/> − <paramref name="halfSegment"/> to
    /// <paramref name="toCenter"/> + <paramref name="halfSegment"/>, relative to the shaded point, in m.
    /// </summary>
    /// <param name="radius">The capsule's radius in m, floored at LightUnits.NearestDistance as the shader floors it.</param>
    public TubeView(Double3 toCenter, Double3 halfSegment, double radius)
    {
        ToCenter = toCenter;
        HalfSegment = halfSegment;
        Radius = Math.Max(radius, LightUnits.NearestDistance);

        double halfLength = halfSegment.Length;
        Double3 axis = halfLength > 0 ? halfSegment / halfLength : Double3.UnitY;
        double along = Double3.Dot(toCenter, axis);
        Double3 across = toCenter - along * axis;
        double distance = across.Length;

        // A point beside the segment and inside the capsule counts as on its surface, where the line's light is the side's
        // πL. Beyond an end the floor only keeps the angle's division finite, so the side's light falls to 0 on the axis.
        bool beside = (along - halfLength) * (along + halfLength) <= 0;
        double floored = Math.Max(distance, beside ? Radius : 1e-20);
        Double3 inward = distance > 0 ? across / distance : Double3.Zero;
        double near = along - halfLength,
            far = along + halfLength;
        double nearSquared = floored * floored + near * near,
            farSquared = floored * floored + far * far;

        // The angle between the directions to the two ends, without the cancellation of two arctangents.
        double angle = Math.Atan2(floored * (far - near), floored * floored + near * far);
        double nearDistance = Math.Sqrt(nearSquared),
            farDistance = Math.Sqrt(farSquared);
        double sideSolidAngle = beside
            ? 2 * Radius / floored * (far / farDistance - near / nearDistance)
            // Beyond an end the sines of the two ends lie close: their difference without the cancellation.
            : 2
                * Radius
                * floored
                * (far * far - near * near)
                / ((far * nearDistance + near * farDistance) * nearDistance * farDistance);
        Double3 sideVector =
            Radius
            * (
                inward * (angle / floored + far / farSquared - near / nearSquared)
                - axis * (floored * (1 / farSquared - 1 / nearSquared))
            );

        double halfSphere = Math.PI * Radius * Radius / 2;
        (double nearEndSolidAngle, Double3 nearEndVector) = HalfSphere(toCenter - halfSegment, halfSphere, Radius);
        (double farEndSolidAngle, Double3 farEndVector) = HalfSphere(toCenter + halfSegment, halfSphere, Radius);
        SolidAngle = sideSolidAngle + nearEndSolidAngle + farEndSolidAngle;
        CosineVector = sideVector + nearEndVector + farEndVector;
    }

    /// <summary>From the shaded point to the segment's middle, in m.</summary>
    public Double3 ToCenter { get; }

    /// <summary>From the segment's middle to one of its ends, in m.</summary>
    public Double3 HalfSegment { get; }

    /// <summary>The capsule's radius, in m, at least LightUnits.NearestDistance.</summary>
    public double Radius { get; }

    /// <summary>
    /// Ω, the solid angle that the capsule fills seen from the point, in sr: its scalar irradiance over its face radiance.
    /// </summary>
    public double SolidAngle { get; }

    /// <summary>
    /// The vector irradiance over the face radiance, in sr: n · it is the irradiance on a surface of normal n, over the face
    /// radiance, where the whole capsule lies above the surface. The diffuse part takes it.
    /// </summary>
    public Double3 CosineVector { get; }

    /// <summary>
    /// ∫ D dω of the LTC D of <paramref name="inverse"/> over the capsule's silhouette, cut at the LTC's own horizon,
    /// for a surface of normal <paramref name="normal"/> seen from <paramref name="toView"/>. The silhouette is the
    /// convex union of the cylinder's tangent rectangle and the exposed circular arcs of the two end spheres, streamed
    /// through Lambert's horizon-clipped edge sum.
    /// </summary>
    public double LtcShare(Double3 normal, Double3 toView, LtcMatrix inverse)
    {
        (Double3 first, Double3 second) = RectView.Basis(normal, toView);
        Double3 cLoc =
            new(Double3.Dot(ToCenter, first), Double3.Dot(ToCenter, second), Double3.Dot(ToCenter, normal));
        Double3 hLoc =
            new(Double3.Dot(HalfSegment, first), Double3.Dot(HalfSegment, second), Double3.Dot(HalfSegment, normal));
        var frame = CapsuleSilhouette.Of(toCenter: cLoc, halfSegment: hLoc, radius: Radius);
        if (frame.Inside)
            return 1;

        var clip = new Clip();
        if (frame.SingleDisk)
        {
            (Double3 dir, double sine) = frame.NearDisk();
            double cosine = Math.Sqrt(1 - sine * sine);
            (Double3 uAx, Double3 vAx) = RectView.Basis(dir);
            clip.AddArc(
                center: inverse.Transform(dir * (cosine * cosine)),
                axisA: inverse.Transform(uAx * (sine * cosine)),
                axisB: inverse.Transform(vAx * (sine * cosine)),
                phiStart: 0,
                phiEnd: 2 * Math.PI
            );
            return clip.Finish();
        }

        AddCapArc(clip: ref clip, frame: frame, sigma: 1, inverse: inverse);
        AddCapArc(clip: ref clip, frame: frame, sigma: -1, inverse: inverse);
        return clip.Finish();
    }

    private static void AddCapArc(ref Clip clip, CapsuleSilhouette frame, double sigma, LtcMatrix inverse)
    {
        (Double3 dCenter, Double3 eHat, double rEnd, double alpha) = frame.CapGeometry(sigma);
        double phiStart = sigma > 0 ? alpha : -alpha;
        clip.AddArc(
            center: inverse.Transform(dCenter),
            axisA: inverse.Transform(eHat * rEnd),
            axisB: inverse.Transform(frame.VHat * rEnd),
            phiStart: phiStart,
            phiEnd: -phiStart
        );
    }

    /// <summary>
    /// Unit-scaled capsule silhouette frame shared by <see cref="LtcShare"/> and <see cref="LobeStrips.OverTube"/> so
    /// both paths classify inside/end-on capsules and place the two end-sphere tangent caps identically.
    /// </summary>
    internal readonly record struct CapsuleSilhouette(
        Double3 Center,
        Double3 HalfSegment,
        Double3 Axis,
        Double3 UHat,
        Double3 VHat,
        double Radius,
        double HalfLength,
        double Along,
        double AxisDist,
        bool Inside,
        bool SingleDisk
    )
    {
        public static CapsuleSilhouette Of(Double3 toCenter, Double3 halfSegment, double radius)
        {
            double scale = 1 / Math.Max(Math.Max(Math.Max(toCenter.Length, halfSegment.Length), radius), 1e-6);
            Double3 c = toCenter * scale,
                h = halfSegment * scale;
            double r = radius * scale;
            double halfLength = h.Length;
            Double3 axis = halfLength > 0 ? h / halfLength : Double3.UnitY;

            double along = Double3.Dot(c, axis);
            Double3 across = c - along * axis;
            double axisDist = across.Length;
            bool beside = (along - halfLength) * (along + halfLength) <= 0;
            double nearestSq = beside
                ? axisDist * axisDist
                : Math.Min((c - h).LengthSquared, (c + h).LengthSquared);

            bool singleDisk = halfLength <= ShortSegmentRatio * r || (!beside && axisDist <= r * (1 + 1e-6));
            Double3 uHat = !singleDisk && axisDist > 0 ? across / axisDist : Double3.UnitX;
            return new(
                Center: c,
                HalfSegment: h,
                Axis: axis,
                UHat: uHat,
                VHat: Double3.Cross(axis, uHat),
                Radius: r,
                HalfLength: halfLength,
                Along: along,
                AxisDist: axisDist,
                Inside: nearestSq <= r * r,
                SingleDisk: singleDisk
            );
        }

        public (Double3 Direction, double Sine) NearDisk()
        {
            Double3 pMinus = Center - HalfSegment,
                pPlus = Center + HalfSegment;
            Double3 closerEnd = pMinus.LengthSquared <= pPlus.LengthSquared ? pMinus : pPlus;
            Double3 near = HalfLength <= ShortSegmentRatio * Radius ? Center : closerEnd;
            double d = Math.Max(near.Length, 1e-6);
            return (near / d, Math.Min(Radius / d, SphereView.MaxSine));
        }

        public (Double3 DiskCenter, Double3 OutwardAxis, double DiskRadius, double ExposedHalfAngle) CapGeometry(
            double sigma
        )
        {
            Double3 pEnd = Center + sigma * HalfSegment;
            double zEnd = Along + sigma * HalfLength;
            double dEnd = Math.Max(pEnd.Length, 1e-6);
            double sinE = Math.Min(Radius / dEnd, SphereView.MaxSine);
            double cosE = Math.Sqrt(1 - sinE * sinE);
            double rEnd = Radius * cosE;

            Double3 eHat = (Axis * AxisDist - UHat * zEnd) * (sigma / dEnd);
            double sinAxis = Radius / AxisDist;
            double cosAxis = Math.Sqrt(Math.Max(1 - sinAxis * sinAxis, 0));
            double alpha = Math.Atan2(
                Math.Max(Radius * cosAxis / Math.Max(rEnd, 1e-12), 0),
                sigma * Radius * zEnd / Math.Max(AxisDist * dEnd * cosE, 1e-12)
            );
            return (pEnd * (cosE * cosE), eHat, rEnd, alpha);
        }
    }

    /// <summary>
    /// The solid angle, in sr, and the vector irradiance over the face radiance of a half sphere of
    /// <paramref name="area"/> m² seen across, at <paramref name="toEnd"/>, floored at <paramref name="radius"/>.
    /// </summary>
    private static (double SolidAngle, Double3 Vector) HalfSphere(Double3 toEnd, double area, double radius)
    {
        double share = area / Math.Max(toEnd.LengthSquared, radius * radius);
        return (SolidAngle: share, Vector: toEnd.NormalizedOr(Double3.Zero) * share);
    }

    /// <summary>
    /// Streaming Lambert edge sum over a convex spherical polygon in LTC space, clipped to z ≥ 0. Mirrors TubeClip in
    /// lighting.glsl with no vertex array.
    /// </summary>
    private struct Clip
    {
        private Double3 first;
        private Double3 prev;
        private Double3 exitPoint;
        private Double3 entryPoint;
        private double sum;
        private bool hasFirst;
        private bool cut;

        public void AddArc(Double3 center, Double3 axisA, Double3 axisB, double phiStart, double phiEnd)
        {
            double span = phiEnd - phiStart;
            double spanAbs = Math.Abs(span);
            int segments = Math.Clamp((int)Math.Ceiling(spanAbs / CapStep), 2, 16);
            double dphi = spanAbs / segments;
            double rho = 1;
            if (dphi > 1e-5)
            {
                double target = spanAbs / Math.Max(Math.Sin(dphi), 1e-12);
                int km2 = segments - 2;
                rho = km2 == 0 ? 0.5 * target : (-1 + Math.Sqrt(1 + km2 * target)) / km2;
            }

            Double3 PointAt(double phi, double radial) =>
                (center + radial * (Math.Cos(phi) * axisA + Math.Sin(phi) * axisB)).NormalizedOr(Double3.Zero);

            AddVertex(PointAt(phiStart, 1));
            for (int s = 0; s < segments; s++)
            {
                double aPhi = phiStart + span * ((double)s / segments);
                double bPhi = phiStart + span * ((double)(s + 1) / segments);
                double endRad = s + 1 == segments ? 1 : rho;
                Double3 uB = PointAt(bPhi, endRad);
                if (Double3.Dot(prev, uB) >= ChordDot)
                {
                    AddVertex(uB);
                    continue;
                }
                double curT = 0;
                for (int step = 0; step < 32 && curT < 1 - 1e-6; step++)
                {
                    double dt = 1 - curT;
                    double rad = endRad;
                    Double3 uNext = PointAt(aPhi + (bPhi - aPhi) * (curT + dt), rad);
                    while (dt > 1.0 / 64 && Double3.Dot(prev, uNext) < ChordDot)
                    {
                        dt *= 0.5;
                        rad = 1;
                        uNext = PointAt(aPhi + (bPhi - aPhi) * (curT + dt), rad);
                    }
                    AddVertex(uNext);
                    curT += dt;
                }
            }
        }

        public double Finish()
        {
            if (!hasFirst)
                return 0;
            AddEdge(prev, first);
            if (cut)
                sum += EdgeZ(exitPoint, entryPoint);
            return Math.Max(0.5 * sum, 0) / Math.PI;
        }

        private void AddVertex(Double3 u)
        {
            if (!hasFirst)
            {
                first = u;
                prev = u;
                hasFirst = true;
                return;
            }
            AddEdge(prev, u);
            prev = u;
        }

        private void AddEdge(Double3 a, Double3 b)
        {
            bool aAbove = a.Z >= 0,
                bAbove = b.Z >= 0;
            if (aAbove && bAbove)
            {
                sum += EdgeZ(a, b);
                return;
            }
            if (!aAbove && !bAbove)
                return;
            Double3 crossing = Double3.Lerp(a, b, a.Z / (a.Z - b.Z)).NormalizedOr(Double3.Zero);
            cut = true;
            if (aAbove)
            {
                sum += EdgeZ(a, crossing);
                exitPoint = crossing;
            }
            else
            {
                sum += EdgeZ(crossing, b);
                entryPoint = crossing;
            }
        }

        private static double EdgeZ(Double3 a, Double3 b)
        {
            var cross = Double3.Cross(a, b);
            return cross.Z * RectView.ThetaOverSine(cosine: Double3.Dot(a, b), sine: cross.Length);
        }
    }
}
