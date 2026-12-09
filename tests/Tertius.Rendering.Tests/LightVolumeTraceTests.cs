using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE TRACE (#169, volume_trace.glsl): each cell of each grid casts one ray per field direction from its field point,
/// against the light's travel, and the field entry takes the light of the first plane that the ray crosses. A plane that
/// faces away from the ray gives no light, a ray that leaves the outer grid takes the environment's light in its
/// direction, and a hit takes its face's light only when nothing of its cell lies between the hit and the face's light
/// place. The camera stands at the origin, so the grids span ±2 m, ±4 m and ±9 m, and the tests read the field of the
/// frame: rgb the light and w the transmission that the read turns into the environment's light.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeTraceTests
{
    private const float Radiance = 8;
    private static readonly int[] Sides = [16, 16, 18];

    /// <summary>
    /// What one frame gives: the grids, each cell's field point, the field, the trace's hit words, the planes, and each
    /// cell face's place sums and area.
    /// </summary>
    private sealed record Frame(
        Vector4[] Grids,
        Vector3[] FieldPoints,
        Vector4[] Field,
        uint[] Hits,
        uint[] Planes,
        uint[] Places,
        Vector4[] Areas
    )
    {
        /// <summary>The field point of the cell <paramref name="c"/> of <paramref name="level"/>, in m from the camera.</summary>
        public Vector3 FieldPointOf(int level, (int X, int Y, int Z) c)
        {
            Vector4 grid = Grids[level];
            int global = VolumeSweepLayout.FirstCellOf(level) + VolumeSweepLayout.CellIndex(level, c);
            return new Vector3(grid.X, grid.Y, grid.Z)
                + (new Vector3(c.X, c.Y, c.Z) + new Vector3(0.5f) + FieldPoints[global]) * grid.W;
        }

        /// <summary>The field entry of the cell <paramref name="c"/> of <paramref name="level"/> in direction <paramref name="d"/>.</summary>
        public Vector4 EntryOf(int level, int d, (int X, int Y, int Z) c) =>
            Field[VolumeSweepLayout.FieldIndex(level, d, VolumeSweepLayout.CellIndex(level, c))];

        /// <summary>The ray of a field entry and its hit word, for a report: the hit's level, cell and slot.</summary>
        public string Describe(int level, int d, (int X, int Y, int Z) c)
        {
            uint word = Hits[VolumeSweepLayout.FieldIndex(level, d, VolumeSweepLayout.CellIndex(level, c))];
            string hit = word switch
            {
                0xffffffffu => "sky",
                _ => $"cell {word & 0x3fff} (level {(word & 0x3fff) / 4096}) slot {word >> 14 & 7}"
                    + (VolumeSweepLayout.TakesLight(word) ? "" : ", blocked"),
            };
            return $"L{level} {c} d{d} from {FieldPointOf(level, c)} along {RayOf(d)}: {hit}";
        }

        /// <summary>
        /// The light place of the cell face that the hit word <paramref name="word"/> names, in m from the camera: the
        /// face of the hit plane's facing in the hit cell, at the mean place of its surfaces (THE HIT'S LIGHT PLACE).
        /// </summary>
        public Vector3 LightPlaceOf(uint word)
        {
            int cell = (int)(word & 0x3fff);
            int slot = (int)(word >> 14);
            int level = Math.Min(cell / 4096, 2);
            int side = Sides[level];
            int local = cell - VolumeSweepLayout.FirstCellOf(level);
            int facing = VolumePlanes.Unpack(Planes[2 * (cell * 6 + slot)], Planes[2 * (cell * 6 + slot) + 1]).Facing;
            int face = cell * 6 + facing;
            float steps = 256 * MathF.Max(Areas[face].W, 1);
            Vector3 place = new Vector3(Places[face * 24], Places[face * 24 + 1], Places[face * 24 + 2]) / steps;
            Vector4 grid = Grids[level];
            return new Vector3(grid.X, grid.Y, grid.Z)
                + (new Vector3(local % side, local / side % side, local / (side * side)) + place) * grid.W;
        }

        /// <summary>Every cell of every level with its field point.</summary>
        public IEnumerable<(int Level, (int X, int Y, int Z) Cell, Vector3 Point)> Cells()
        {
            for (int level = 0; level < 3; level++)
            {
                int side = Sides[level];
                for (int z = 0; z < side; z++)
                for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++)
                    yield return (level, (x, y, z), FieldPointOf(level, (x, y, z)));
            }
        }
    }

    /// <summary>The unit vector along which the ray of direction <paramref name="d"/> runs: against the light's travel.</summary>
    private static Vector3 RayOf(int d)
    {
        (int x, int y, int z) = VolumeSweepLayout.DirectionStep(d);
        return -Vector3.Normalize(new(x, y, z));
    }

    /// <summary>Renders the scene that <paramref name="build"/> adds to a dark snapshot, and reads the frame's field.</summary>
    private static Frame Render(Action<VulkanRenderer, Boxes> build)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            RenderSnapshot scene = Gpu.DarkSnapshot();
            build(renderer, new Boxes(scene, renderer.CreateMesh(Primitives.Box(new(0.5f)))));
            renderer.Render(scene, 1f);
            return new(
                Grids: renderer.ReadVolumeGrids(),
                FieldPoints: renderer.ReadVolumeFieldPoints(),
                Field: renderer.ReadVolumeField(),
                Hits: renderer.ReadVolumeTraceHits(),
                Planes: renderer.ReadVolumePlanes(),
                Places: renderer.ReadVolumeCapture().Places,
                Areas: renderer.ReadVolumeFaceAreas()
            );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>Adds boxes of one mesh to a scene.</summary>
    private sealed class Boxes(RenderSnapshot scene, MeshId box)
    {
        public RenderSnapshot Scene => scene;

        /// <summary>Adds a box of <paramref name="material"/> from <paramref name="min"/> to <paramref name="max"/> (m).</summary>
        public void Add(MaterialId material, Vector3 min, Vector3 max) =>
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: material,
                    position: (min + max) / 2,
                    scale: max - min,
                    chainDepth: TestChains.CamerasFrame,
                    entity: (uint)scene.Instances.Count + 1
                )
            );
    }

    /// <summary>A black material that glows with <paramref name="glow"/>, so that it reflects nothing.</summary>
    private static MaterialId Glowing(VulkanRenderer renderer, Vector3 glow) =>
        renderer.CreateMaterial(new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: glow));

    [Fact]
    public void ARayTakesTheLightOfTheFirstPlaneThatItCrossesAndNotTheLightBehindIt()
    {
        // A red glowing panel 1 m wide at z = −1 m before a green glowing wall at z = −1.5 m. The panel's edges lie on
        // cell borders, so each cell that its face crosses holds a plane of cover 1 (THE PLANES' COVER). The rays of the
        // 0.25 m grid's cells between the camera and the panel that cross the panel's face 0.1 m or more inside its edges
        // take its red, and the rays that pass 0.1 m or more outside its edges take the wall's green.
        Frame frame = Render(
            (renderer, boxes) =>
            {
                boxes.Add(Glowing(renderer, new(Radiance, 0, 0)), new(-0.5f, -0.5f, -1.04f), new(0.5f, 0.5f, -1));
                boxes.Add(Glowing(renderer, new(0, Radiance, 0)), new(-2, -2, -1.54f), new(2, 2, -1.5f));
            }
        );

        var red = new List<Vector4>();
        var green = new List<Vector4>();
        foreach ((int level, (int X, int Y, int Z) c, Vector3 point) in frame.Cells())
        {
            if (level != 0 || point.Z < -0.8f || point.Z > -0.1f || MathF.Abs(point.X) > 1 || MathF.Abs(point.Y) > 1)
                continue;
            for (int d = 0; d < VolumeSweepLayout.Directions; d++)
            {
                Vector3 r = RayOf(d);
                if (r.Z >= 0)
                    continue;
                Vector3 onPanel = point + r * ((-1 - point.Z) / r.Z);
                float inside = 0.5f - MathF.Max(MathF.Abs(onPanel.X), MathF.Abs(onPanel.Y));
                Vector3 onWall = point + r * ((-1.5f - point.Z) / r.Z);
                if (inside >= 0.1f)
                    red.Add(frame.EntryOf(level, d, c));
                else if (inside <= -0.1f && MathF.Max(MathF.Abs(onWall.X), MathF.Abs(onWall.Y)) < 1.9f)
                    green.Add(frame.EntryOf(level, d, c));
            }
        }

        VolumeTestReport.Write(
            $"Trace, first plane: {red.Count} rays on the panel, red {red.Min(e => e.X):G4} to {red.Max(e => e.X):G4}, "
                + $"green up to {red.Max(e => e.Y):G4}; {green.Count} rays past it, green {green.Min(e => e.Y):G4} to "
                + $"{green.Max(e => e.Y):G4}, red up to {green.Max(e => e.X):G4}"
        );
        red.Should()
            .NotBeEmpty()
            .And.OnlyContain(
                e => MathF.Abs(e.X - Radiance) < 0.03f * Radiance && e.Y < 0.001f * Radiance,
                "a ray takes the panel's light where it crosses the panel"
            );
        green
            .Should()
            .NotBeEmpty()
            .And.OnlyContain(
                e => MathF.Abs(e.Y - Radiance) < 0.03f * Radiance && e.X < 0.001f * Radiance,
                "a ray that passes the panel takes the wall's light behind it"
            );
    }

    [Theory]
    [InlineData(1, 0.25f, 0.97, 1.05)]
    [InlineData(2, 0.25f, 0.97, 1.05)]
    [InlineData(1, 0.15f, 0.65, 0.75)]
    [InlineData(2, 0.15f, 2.6, 3.0)]
    public void ARayThatHitsASmallLampTakesItsLightSpreadOverItsPlanesMaskAcrossLatticeShifts(
        int level,
        float lampSide,
        double minBound,
        double maxBound
    )
    {
        // A red glowing lamp, a square of `lampSide` m that faces +z, in a layer of cells of the 0.5 m or the 1 m grid,
        // at eight shifts across a cell. A ray that hits one of the lamp's planes anywhere in its touch mask takes the
        // lamp's radiance times the plane's cover (THE PLANES' COVER), so the sum over the lamp's planes of their light
        // times their mask's area is the lamp's radiance times its projected area that the capture keeps, at every
        // shift. Measured: a 0.25 m lamp keeps 1.00 to 1.03 of its area on both grids. The capture keeps 0.69 to 0.71 of
        // a 0.15 m lamp's area on the 0.5 m grid, and on the 1 m grid it takes the lamp as one whole 0.25 m column, 2.78
        // to 2.85 of its area: a quantization of the capture, which this step leaves as it is.
        // This keeps the rule of the sweeps' test of a sub-cell lamp (#68), which one ray per direction cannot keep on
        // a receiver: a lamp of 0.004 sr lies between the rays of most cells (wiki light-volume-walls, "One plane model
        // (#168)").
        float cell = 0.25f * (1 << level);
        float z = level == 1 ? -3.25f : -6.5f;
        const int shifts = 8;
        double[] kept = new double[shifts];
        for (int k = 0; k < shifts; k++)
        {
            float offset = (k + 0.5f) / shifts * cell - 0.5f * cell;
            Frame frame = Render(
                (renderer, boxes) =>
                    boxes.Add(
                        Glowing(renderer, new(Radiance, 0, 0)),
                        new(offset - lampSide / 2, offset - lampSide / 2, z - 0.01f),
                        new(offset + lampSide / 2, offset + lampSide / 2, z)
                    )
            );
            var light = new Dictionary<uint, double>();
            foreach ((int l, (int X, int Y, int Z) c, Vector3 _) in frame.Cells())
                for (int d = 0; d < VolumeSweepLayout.Directions; d++)
                {
                    uint word = frame.Hits[VolumeSweepLayout.FieldIndex(l, d, VolumeSweepLayout.CellIndex(l, c))];
                    int hit = (int)(word & 0x3fff);
                    int slot = (int)(word >> 14 & 7);
                    // Each ray meets its own level's planes (THE OWN LEVEL'S PLANES), so the coarser grid's rays meet
                    // that grid's planes of the lamp too. The sum takes the planes of the lamp's own grid.
                    if (
                        !VolumeSweepLayout.TakesLight(word)
                        || light.ContainsKey(word)
                        || Math.Min(hit / 4096, 2) != level
                    )
                        continue;
                    VolumePlanes.Plane plane = VolumePlanes.Unpack(
                        frame.Planes[2 * (hit * 6 + slot)],
                        frame.Planes[2 * (hit * 6 + slot) + 1]
                    );
                    if (plane.Normal.Z > 0.99f)
                        light[word] =
                            frame.EntryOf(l, d, c).X * BitOperations.PopCount(plane.Mask) * (cell / 4) * (cell / 4);
                }
            kept[k] = light.Values.Sum() / (Radiance * lampSide * lampSide);
        }

        VolumeTestReport.Write(
            $"Trace, a {lampSide} m lamp in the {cell} m grid: the lamp's planes' light × mask's area / (radiance × lamp's "
                + $"area) over {shifts} shifts: {string.Join(", ", kept.Select(x => x.ToString("G4")))}"
        );
        kept.Min().Should().BeGreaterThan(minBound, "a small lamp's planes keep its projected area, not their masks'");
        kept.Max().Should().BeLessThan(maxBound, "a small lamp's planes take no more than its projected area");
        (kept.Max() / kept.Min()).Should().BeLessThan(1.05, "a small lamp's light stays steady across lattice shifts");
    }

    [Fact]
    public void ARayFromInsideASolidMeetsTheBackOfItsSurfaceAndTakesNoLight()
    {
        // A red glowing cube 1 m on a side, from −0.5 to 0.5 m in x and y and from −2 to −1 m in z. Every ray of a cell
        // whose field point lies 0.2 m or more inside it meets the back of one of its faces first.
        Frame frame = Render(
            (renderer, boxes) =>
                boxes.Add(Glowing(renderer, new(Radiance, 0, 0)), new(-0.5f, -0.5f, -2), new(0.5f, 0.5f, -1))
        );

        var inside = new List<Vector4>();
        string first = "";
        int lit = 0;
        foreach ((int level, (int X, int Y, int Z) c, Vector3 point) in frame.Cells())
        {
            var depth = Vector3.Min(point - new Vector3(-0.5f, -0.5f, -2), new Vector3(0.5f, 0.5f, -1) - point);
            if (MathF.Min(depth.X, MathF.Min(depth.Y, depth.Z)) < 0.2f)
                continue;
            for (int d = 0; d < VolumeSweepLayout.Directions; d++)
            {
                inside.Add(frame.EntryOf(level, d, c));
                if (frame.EntryOf(level, d, c) != Vector4.Zero && lit++ == 0)
                    first = frame.Describe(level, d, c);
            }
        }

        VolumeTestReport.Write(
            $"Trace, inside a glowing cube: {inside.Count} rays, light up to {inside.Max(e => e.X):G4}, transmission up to "
                + $"{inside.Max(e => e.W):G4}; {lit} with light or sky, the first {first}"
        );
        inside
            .Should()
            .NotBeEmpty()
            .And.OnlyContain(e => e == Vector4.Zero, "the back of a solid surface gives no light and no sky");
    }

    [Fact]
    public void ARayThatLeavesTheOuterGridTakesTheEnvironmentAndARayIntoAFloorDoesNot()
    {
        // A white floor 24 m across whose top lies at y = −1.03 m, under no light. A ray up from a field point above it
        // leaves the outer grid: transmission 1 and no light of its own. A ray down from a field point within 2 m of the
        // camera across that meets the floor a cell or more inside the outer grid's sides takes transmission 0.
        Frame frame = Render(
            (renderer, boxes) =>
                boxes.Add(
                    renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1)),
                    new(-12, -2.03f, -12),
                    new(12, -1.03f, 12)
                )
        );

        var up = new List<Vector4>();
        var down = new List<Vector4>();
        string firstDown = "";
        // The outer grid's middle in x and z, and its half side less one cell: its last cells fade (THE OUTER SHELL).
        Vector4 grid = frame.Grids[2];
        var outer = new Vector3(grid.X + 9 * grid.W, grid.Z + 9 * grid.W, 8 * grid.W);
        int open = 0;
        foreach ((int level, (int X, int Y, int Z) c, Vector3 point) in frame.Cells())
        {
            if (point.Y < -0.9f || point.Y > 2 || MathF.Abs(point.X) > 2 || MathF.Abs(point.Z) > 2)
                continue;
            for (int d = 0; d < VolumeSweepLayout.Directions; d++)
            {
                Vector3 r = RayOf(d);
                if (r.Y > 0)
                {
                    up.Add(frame.EntryOf(level, d, c));
                    continue;
                }
                Vector3 onFloor = point + r * ((-1.03f - point.Y) / r.Y);
                if (MathF.Max(MathF.Abs(onFloor.X - outer.X), MathF.Abs(onFloor.Z - outer.Y)) > outer.Z)
                    continue;
                down.Add(frame.EntryOf(level, d, c));
                if (frame.EntryOf(level, d, c).W != 0 && open++ == 0)
                    firstDown = frame.Describe(level, d, c);
            }
        }

        VolumeTestReport.Write(
            $"Trace, over a floor: {up.Count} rays up, transmission {up.Min(e => e.W):G4} to {up.Max(e => e.W):G4}; "
                + $"{down.Count} rays down, transmission up to {down.Max(e => e.W):G4}; {open} open, the first {firstDown}"
        );
        up.Should()
            .NotBeEmpty()
            .And.OnlyContain(e => e == Vector4.UnitW, "a ray up leaves the volume into the open sky");
        down.Should()
            .NotBeEmpty()
            .And.OnlyContain(e => e.W == 0, "a ray down meets the floor before it leaves the volume");
    }

    // A closed box of 2 cm gray walls, 1 m on a side, on a gray floor whose top lies at y = −1 m, a lattice plane of every
    // grid, with a red lamp that casts shadows at its middle. In a 0.5 m cell the floor outside and the box's own floor
    // slab 2 cm above it face the same way in the same third, so they share one face, whose light place lies inside the
    // box and takes the lamp's red (THE HIT'S LIGHT PLACE). Returns the frame and the box's two corners (m).
    private static (Frame Frame, Vector3 Lo, Vector3 Hi) ClosedBoxWithALamp()
    {
        Vector3 lo = new(-0.5f, -1, -2.5f),
            hi = new(0.5f, 0, -1.5f);
        Frame frame = Render(
            (renderer, boxes) =>
            {
                MaterialId gray = renderer.CreateMaterial(MaterialDesc.Color(new(x: 0.6f, y: 0.6f, z: 0.6f, w: 1), 1));
                const float t = 0.02f;
                boxes.Add(gray, new(-12, -2, -12), new(12, -1, 12));
                boxes.Add(gray, lo, hi with { Y = lo.Y + t });
                boxes.Add(gray, lo with { Y = hi.Y - t }, hi);
                boxes.Add(gray, lo with { Y = lo.Y + t }, new(lo.X + t, hi.Y - t, hi.Z));
                boxes.Add(gray, new(hi.X - t, lo.Y + t, lo.Z), hi with { Y = hi.Y - t });
                boxes.Add(gray, new(lo.X + t, lo.Y + t, lo.Z), new(hi.X - t, hi.Y - t, lo.Z + t));
                boxes.Add(gray, new(lo.X + t, lo.Y + t, hi.Z - t), new(hi.X - t, hi.Y - t, hi.Z));
                boxes.Scene.Lights.Add(
                    Gpu.Lamp(
                        position: (lo + hi) / 2,
                        color: new(1, 0.02f, 0.02f),
                        intensity: 2,
                        chainDepth: TestChains.CamerasFrame
                    ) with
                    {
                        Radius = 0.02f,
                        CastsShadow = true,
                    }
                );
            }
        );
        return (frame, lo, hi);
    }

    // Whether `point` lies more than `margin` m outside the box from `lo` to `hi`, or more than `margin` m inside it.
    private static bool Outside(Vector3 point, Vector3 lo, Vector3 hi, float margin) =>
        Vector3.Max(lo - point, point - hi) is var o && MathF.Max(o.X, MathF.Max(o.Y, o.Z)) > margin;

    private static bool Inside(Vector3 point, Vector3 lo, Vector3 hi, float margin) =>
        Vector3.Min(point - lo, hi - point) is var i && MathF.Min(i.X, MathF.Min(i.Y, i.Z)) > margin;

    [Fact]
    public void ARayFromOutsideAClosedBoxTakesNoFaceWhoseLightPlaceLiesInsideIt()
    {
        // The light place check: a ray from outside the box that hits the floor's face, whose light place lies inside
        // the box's floor slab, is blocked. Every face that a ray from outside takes has its light place on the box's
        // outer faces or outside the box.
        (Frame frame, Vector3 lo, Vector3 hi) = ClosedBoxWithALamp();

        int hits = 0;
        int placesInside = 0;
        string first = "";
        foreach ((int level, (int X, int Y, int Z) c, Vector3 point) in frame.Cells())
        {
            if (!Outside(point: point, lo: lo, hi: hi, margin: 0.05f))
                continue;
            for (int d = 0; d < VolumeSweepLayout.Directions; d++)
            {
                uint word = frame.Hits[VolumeSweepLayout.FieldIndex(level, d, VolumeSweepLayout.CellIndex(level, c))];
                if (!VolumeSweepLayout.TakesLight(word))
                    continue;
                hits++;
                if (Inside(point: frame.LightPlaceOf(word), lo: lo, hi: hi, margin: 0.005f) && placesInside++ == 0)
                    first = $"{frame.Describe(level, d, c)}, light place {frame.LightPlaceOf(word)}";
            }
        }

        VolumeTestReport.Write(
            $"Trace, closed box: {placesInside} of {hits} hits from outside take a light place inside {first}"
        );
        hits.Should().BeGreaterThan(10000, "the rays from outside hit the floor and the box");
        placesInside.Should().Be(0, $"no ray from outside takes the light of a place inside the box ({first})");
    }

    [Fact]
    public void ARayFromOutsideAClosedBoxTakesNoMoreOfTheLampsRedThanMainDid()
    {
        // The red bound. Each face that a ray from outside takes lies outside the box, but the floor's face beside the
        // box takes red of its own: its bounce-1 light reads the volume's field through the pixel read, which this step
        // leaves as it is (#167). Measured on main (taps and sweeps): 0.3547. With the trace: 0.3547, the floor face's own
        // light. Right: 0.
        (Frame frame, Vector3 lo, Vector3 hi) = ClosedBoxWithALamp();

        float inside = 0,
            outside = 0;
        string worst = "";
        foreach ((int level, (int X, int Y, int Z) c, Vector3 point) in frame.Cells())
        {
            bool isOutside = Outside(point: point, lo: lo, hi: hi, margin: 0.05f);
            bool isInside = Inside(point: point, lo: lo, hi: hi, margin: 0.05f);
            for (int d = 0; d < VolumeSweepLayout.Directions; d++)
            {
                float red = frame.EntryOf(level, d, c).X;
                if (isOutside && red > outside)
                {
                    outside = red;
                    worst = frame.Describe(level, d, c);
                }
                else if (isInside)
                    inside = MathF.Max(inside, red);
            }
        }

        VolumeTestReport.Write(
            $"Trace, closed box with a red lamp: red inside up to {inside:G4}, outside up to {outside:G4}, the most {worst}"
        );
        inside.Should().BeGreaterThan(0.01f, "the lamp lights the box's inner faces red");
        outside.Should().BeLessThanOrEqualTo(0.355f, "no ray from outside takes more of the box's red than on main");
    }

    /// <summary>The moving glowing panel (tests/STYLE.md, "Long tests").</summary>
    [Collection(GpuCollection.Name)]
    public sealed class MovingPanel
    {
        [Fact]
        public void ASmallGlowingPanelThatMovesAcrossCellBordersLightsAWallWithoutAPop()
        {
            // A white wall whose face lies at z = −1.75 m and a red glowing panel 0.2 m square, 0.45 m before it, that faces
            // the wall and moves in steps of 1 cm along x from −0.35 to 0.35 m and up from y = 0.45 to 0.55 m: it crosses
            // the 0.25 m grid's borders at x = −0.25, 0 and 0.25 m and every grid's border at y = 0.5 m. The camera at the
            // origin sees the wall below y = 0.3 m (image rows 24 and below), where the panel never stands. A pop is a
            // step of the wall's mean light from one frame to the next that the move does not explain.
            const int steps = 70;
            var means = new List<double>();
            VulkanRenderer renderer = Gpu.VolumeRenderer();
            try
            {
                MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
                MeshId plane = renderer.CreateMesh(Primitives.Plane(0.5f));
                MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
                MaterialId glow = Glowing(renderer, new(400, 0, 0));
                for (int i = 0; i <= steps; i++)
                {
                    RenderSnapshot scene = Gpu.DarkSnapshot();
                    new Boxes(scene, box).Add(white, new(-6, -4, -2), new(6, 4, -1.75f));
                    var center = new Vector3(-0.35f + 0.01f * i, 0.45f + 0.1f * i / steps, -1.3f);
                    scene.Instances.Add(
                        Gpu.Instance(
                            mesh: plane,
                            material: glow,
                            position: center,
                            scale: new(0.2f, 1, 0.2f),
                            chainDepth: TestChains.CamerasFrame,
                            rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2),
                            entity: 2
                        )
                    );
                    renderer.Render(scene, 1f);
                    float[] hdr = renderer.ReadHdr();
                    double sum = 0;
                    int count = 0;
                    for (int p = 24 * 64; p < 64 * 64; p++, count++)
                        sum += hdr[4 * p];
                    means.Add(sum / count);
                }
            }
            finally
            {
                Gpu.DisposeAndAssertClean(renderer);
            }

            double mean = means.Average();
            double[] jumps = [.. means.Zip(means.Skip(1), (a, b) => Math.Abs(b - a) / mean)];
            VolumeTestReport.Write(
                $"Trace, moving panel: mean {mean:G4}, least {means.Min():G4}, most {means.Max():G4}, largest step "
                    + $"{jumps.Max():G4}, median step {jumps.Order().ElementAt(jumps.Length / 2):G4} of the mean"
            );
            // Measured on main (taps and sweeps): mean 1.258, largest step 0.8936, median step 0. With the trace: mean 1.216,
            // largest step 0.5101, median step 0.1142: the light moves a little at each step and jumps less. Right: steps
            // as small as the move.
            mean.Should().BeGreaterThan(0.5, "the panel lights the wall");
            jumps.Max().Should().BeLessThan(0.6, "no step of the trace pops as far as main's largest");
        }
    }
}
