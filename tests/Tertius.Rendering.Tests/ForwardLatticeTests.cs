using System.Numerics;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The lattice of a forward object's reflection probes (#383): the probes lie no farther apart than the spacing that the
/// eye's distance asks, a far object keeps one probe, and an eye that sways a little does not make the lattice flicker.
/// </summary>
public sealed class ForwardLatticeTests
{
    /// <summary>The orbit cabin's pane: 2.02 m by 1.22 m, flat, seen from 0.57 m.</summary>
    private static readonly Vector3 OrbitPane = new(1.01f, 0.61f, 0);

    private static int Axis(LatticeSize size, int axis) =>
        axis switch
        {
            0 => size.X,
            1 => size.Y,
            _ => size.Z,
        };

    private static float Axis(Vector3 v, int axis) =>
        axis switch
        {
            0 => v.X,
            1 => v.Y,
            _ => v.Z,
        };

    private static Vector3 RandomThinBox(Random random)
    {
        float a = Extent(random),
            b = Extent(random);
        float thin = MathF.Min(a, b) * 0.09f * (float)random.NextDouble();
        return random.Next(3) switch
        {
            0 => new(thin, a, b),
            1 => new(a, thin, b),
            _ => new(a, b, thin),
        };
    }

    private static int ThinAxis(Vector3 half)
    {
        if (half.X <= half.Y && half.X <= half.Z)
            return 0;
        return half.Y <= half.Z ? 1 : 2;
    }

    private static float Extent(Random random) => MathF.Exp((float)(random.NextDouble() * 6 - 4.5));

    private static float RandomDistance(Random random) => MathF.Exp((float)(random.NextDouble() * 7 - 3));

    [Fact]
    public void AWidePaneSeenFromCloseByGetsProbesNoFartherApartThanTheSpacing()
    {
        LatticeSize size = ForwardLattice.Choose(OrbitPane, eyeDistance: 0.57f, last: null);
        float spacing = ForwardLattice.Spacing(0.57f);

        (2 * OrbitPane.X / size.X).Should().BeLessThanOrEqualTo(spacing, "the probes across the pane's width");
        (2 * OrbitPane.Y / size.Y).Should().BeLessThanOrEqualTo(spacing, "the probes across the pane's height");
        size.Z.Should().Be(1, "a flat pane needs no probes across its thickness");
        size.Count.Should().BeGreaterThan(1);
    }

    [Fact]
    public void APaneSeenFromFarKeepsOneProbeAtItsMiddle()
    {
        ForwardLattice.Choose(OrbitPane, eyeDistance: 20, last: null).Should().Be(LatticeSize.One);
        ForwardLattice.ProbeOffset(LatticeSize.One, OrbitPane, 0).Should().Be(Vector3.Zero);
    }

    [Fact]
    public void TwoProbesAlongAnAxisSitAtTheMiddlesOfItsHalves()
    {
        var size = new LatticeSize(2, 1, 1);
        ForwardLattice.ProbeOffset(size, OrbitPane, 0).Should().Be(new Vector3(-0.505f, 0, 0));
        ForwardLattice.ProbeOffset(size, OrbitPane, 1).Should().Be(new Vector3(0.505f, 0, 0));
    }

    [Fact]
    public void AnEyeInsideTheBoxIsAtNoDistanceFromIt() =>
        ForwardLattice
            .EyeDistance(
                middle: Vector3.Zero,
                axisX: new(Vector3.UnitX, 1),
                axisY: new(Vector3.UnitY, 1),
                axisZ: new(Vector3.UnitZ, 1)
            )
            .Should()
            .Be(0);

    [Fact]
    public void ALongNarrowPaneSharesItsProbeBudgetAlongItsLongAxis()
    {
        // A 3.07 m by 0.67 m pane seen from 0.30 m (the shuttle's exit window) shares its probe budget proportionally
        // across its two wide axes instead of capping the long axis at 8 while oversampling the short axis.
        LatticeSize size = ForwardLattice.Choose(new(1.535f, 0.334f, 0.01f), eyeDistance: 0.30f, last: null);
        size.X.Should()
            .BeGreaterThan(8, "the long axis needs more than 8 probes when the pane is 4.6 times as long as tall");
        size.Z.Should().Be(1);
        size.Count.Should().BeLessThanOrEqualTo(48, "the surface stays within its probe budget");
    }

    [Fact]
    public void AThickBoxKeepsOneProbeEvenFromCloseBy()
    {
        // A hollow hub, a station ring and a four-walled lift cab all have thick boxes whose probes' rays skip past the box.
        ForwardLattice.Choose(new(97, 107, 113), eyeDistance: 0.5f, last: null).Should().Be(LatticeSize.One);
        ForwardLattice.Choose(new(239, 1831, 1850), eyeDistance: 10f, last: null).Should().Be(LatticeSize.One);
        ForwardLattice.Choose(new(0.525f, 1.38f, 1.96f), eyeDistance: 0.5f, last: null).Should().Be(LatticeSize.One);
    }

    [Fact]
    public void AnEyeInsideTheBoxKeepsOneProbe() =>
        ForwardLattice.Choose(OrbitPane, eyeDistance: 0, last: null).Should().Be(LatticeSize.One);

    [Fact]
    public void TheEyeDistanceIsTheDistanceToTheBoxsNearestPoint()
    {
        var turn = Quaternion.CreateFromAxisAngle(Vector3.Normalize(new(1, 2, 3)), 0.7f);
        Vector3 x = Vector3.Transform(Vector3.UnitX, turn),
            y = Vector3.Transform(Vector3.UnitY, turn),
            z = Vector3.Transform(Vector3.UnitZ, turn);
        // The eye lies 0.3 m past the box's face along x and 0.4 m past it along y, and within the box along z.
        Vector3 middle = -(x * 1.3f + y * 0.9f + z * 0.1f);
        ForwardLattice
            .EyeDistance(middle: middle, axisX: new(x, 1), axisY: new(y, 0.5f), axisZ: new(z, 0.2f))
            .Should()
            .BeApproximately(0.5f, 1e-5f, "√(0.3² + 0.4²)");
    }

    /// <summary>
    /// A new thin object's lattice: its thinnest axis keeps one probe, and each of its two wide axes takes the fewest
    /// probes whose spacing is at most the spacing that the eye asks, unless the largest level stops it.
    /// </summary>
    [Fact]
    public void ANewObjectsProbesAreTheFewestThatTheSpacingAllows()
    {
        var random = new Random(383);
        for (int i = 0; i < 20000; i++)
        {
            Vector3 half = RandomThinBox(random);
            int thin = ThinAxis(half);
            float distance = RandomDistance(random);
            LatticeSize size = ForwardLattice.Choose(half, distance, last: null);
            float spacing = ForwardLattice.EffectiveSpacing(half, distance);
            Axis(size, thin).Should().Be(1, "case {0}: a thin box needs no probes across its thickness", i);
            for (int axis = 0; axis < 3; axis++)
            {
                if (axis == thin)
                    continue;
                int n = Axis(size, axis);
                ForwardLattice.Levels.ToArray().Should().Contain(n);
                float extent = 2 * Axis(half, axis);
                int below = n == 1 ? 0 : ForwardLattice.Levels[ForwardLattice.Levels.IndexOf(n) - 1];
                if (below > 0)
                    (extent / below)
                        .Should()
                        .BeGreaterThan(spacing, "case {0}: one level fewer would do along axis {1}", i, axis);
            }
            for (int axis = 0; axis < 3; axis++)
            {
                if (axis == thin)
                    continue;
                int n = Axis(size, axis);
                if (n < ForwardLattice.Levels[^1])
                    (2 * Axis(half, axis) / n)
                        .Should()
                        .BeLessThanOrEqualTo(spacing * 1.0001f, "case {0}: the probes along axis {1}", i, axis);
            }
        }
    }

    /// <summary>A nearer eye outside the box never gives a new object fewer probes along an axis.</summary>
    [Fact]
    public void ANearerEyeGivesAtLeastAsManyProbesAlongEachAxis()
    {
        var random = new Random(3830);
        for (int i = 0; i < 20000; i++)
        {
            Vector3 half = RandomThinBox(random);
            float far = RandomDistance(random);
            float near = far * (float)(0.01 + 0.99 * random.NextDouble());
            LatticeSize atFar = ForwardLattice.Choose(half, far, last: null);
            LatticeSize atNear = ForwardLattice.Choose(half, near, last: null);
            for (int axis = 0; axis < 3; axis++)
                Axis(atNear, axis)
                    .Should()
                    .BeGreaterThanOrEqualTo(Axis(atFar, axis), "case {0} along axis {1}", i, axis);
        }
    }

    /// <summary>An eye that holds still keeps its lattice, whatever the lattice of the last frame was.</summary>
    [Fact]
    public void AStillEyeKeepsItsLattice()
    {
        var random = new Random(3831);
        for (int i = 0; i < 20000; i++)
        {
            Vector3 half = RandomThinBox(random);
            float distance = RandomDistance(random);
            int[] levels = ForwardLattice.Levels.ToArray();
            var last = new LatticeSize(
                levels[random.Next(levels.Length)],
                levels[random.Next(levels.Length)],
                levels[random.Next(levels.Length)]
            );
            LatticeSize now = ForwardLattice.Choose(half, distance, last);
            ForwardLattice.Choose(half, distance, now).Should().Be(now, "case {0}", i);
        }
    }

    /// <summary>
    /// An eye that sways back and forth by up to 10 % of its distance changes the count along each axis of its object's
    /// lattice at most once, so no axis flickers between two levels.
    /// </summary>
    [Fact]
    public void AnEyeThatSwaysALittleChangesEachAxisAtMostOnce()
    {
        var random = new Random(3832);
        for (int i = 0; i < 20000; i++)
        {
            Vector3 half = RandomThinBox(random);
            float middle = RandomDistance(random);
            float sway = 0.1f * (float)random.NextDouble();
            LatticeSize size = ForwardLattice.Choose(
                half,
                middle * (1 + sway * (2 * (float)random.NextDouble() - 1)),
                null
            );
            int[] changes = new int[3];
            for (int step = 0; step < 12; step++)
            {
                float distance = middle * (1 + (step % 2 == 0 ? sway : -sway) * (float)random.NextDouble());
                LatticeSize next = ForwardLattice.Choose(half, distance, size);
                for (int axis = 0; axis < 3; axis++)
                    if (Axis(next, axis) != Axis(size, axis))
                        changes[axis]++;
                size = next;
            }
            changes.Max().Should().BeLessThanOrEqualTo(1, "case {0}: a sway of {1:P1} around {2} m", i, sway, middle);
        }
    }

    /// <summary>The probes of a lattice lie inside the box, each at its own place, symmetric about the middle.</summary>
    [Fact]
    public void TheProbesLieInsideTheBoxEachAtItsOwnPlace()
    {
        var random = new Random(3833);
        int[] levels = ForwardLattice.Levels.ToArray();
        for (int i = 0; i < 2000; i++)
        {
            Vector3 half = RandomThinBox(random);
            var size = new LatticeSize(
                levels[random.Next(levels.Length)],
                levels[random.Next(4)],
                levels[random.Next(3)]
            );
            var places = new HashSet<Vector3>();
            Vector3 sum = Vector3.Zero;
            for (int k = 0; k < size.Count; k++)
            {
                Vector3 p = ForwardLattice.ProbeOffset(size, half, k);
                for (int axis = 0; axis < 3; axis++)
                    MathF.Abs(Axis(p, axis)).Should().BeLessThanOrEqualTo(Axis(half, axis) * 1.0001f);
                places.Add(p);
                sum += p;
            }
            if (half.X > 0 && half.Y > 0 && half.Z > 0)
                places.Count.Should().Be(size.Count, "case {0}: no two probes share a place", i);
            (sum / size.Count).Length().Should().BeLessThan(1e-4f * (half.Length() + 1), "case {0}", i);
        }
    }
}
