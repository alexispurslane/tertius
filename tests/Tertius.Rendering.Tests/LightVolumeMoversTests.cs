using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// How moving objects block and send light in the light volume (volume_movers.glsl, THE MOVERS' BUNDLE): by the share of a bundle
/// of lines that they stop, in front of everything that the surfaces at rest do.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeMoversTests
{
    private const int Directions = 32;

    // A box in meters from the place of its body.
    private readonly record struct Part(Vector3 Center, Vector3 Size, Quaternion Turn);

    private static Quaternion Turned(float yaw, float pitch) =>
        Quaternion.CreateFromYawPitchRoll(yaw * MathF.PI / 180, pitch * MathF.PI / 180, 0);

    private static readonly Part Leg = new(Center: default, Size: new(0.14f, 0.9f, 0.14f), Turn: Turned(20, 8));

    private static readonly Part[] Person =
    [
        new(new(0.12f, -0.45f, 0.10f), new(0.14f, 0.85f, 0.16f), Turned(0, 12)),
        new(new(-0.12f, -0.45f, -0.10f), new(0.14f, 0.85f, 0.16f), Turned(0, -12)),
        new(new(0, 0.27f, 0), new(0.40f, 0.6f, 0.24f), Quaternion.Identity),
        new(new(0.26f, 0.22f, -0.08f), new(0.1f, 0.6f, 0.1f), Turned(0, -15)),
        new(new(-0.26f, 0.22f, 0.08f), new(0.1f, 0.6f, 0.1f), Turned(0, 15)),
        new(new(0, 0.72f, 0), new(0.2f, 0.24f, 0.2f), Quaternion.Identity),
    ];

    private static MaterialId Black(VulkanRenderer renderer) =>
        renderer.CreateMaterial(new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0));

    private static MeshId UnitBox(VulkanRenderer renderer) => renderer.CreateMesh(Primitives.Box(new(0.5f)));

    private static void Add(RenderSnapshot scene, MeshId box, MaterialId material, Part part, Vector3 at, bool moving)
    {
        RenderInstance instance = Gpu.Instance(
            mesh: box,
            material: material,
            position: at + part.Center,
            scale: part.Size,
            chainDepth: TestChains.CamerasFrame,
            rotation: part.Turn,
            entity: (uint)scene.Instances.Count + 1
        );
        if (moving)
            instance.PreviousPosition = instance.Position + new Vector3(0, 0.01f, 0);
        scene.Instances.Add(instance);
    }

    private static void AddBox(
        RenderSnapshot scene,
        MeshId box,
        MaterialId material,
        Vector3 low,
        Vector3 high,
        bool moving = false
    ) =>
        Add(
            scene: scene,
            box: box,
            material: material,
            part: new(Center: (low + high) / 2, Size: high - low, Turn: Quaternion.Identity),
            at: default,
            moving: moving
        );

    // The area that the parts hide along `step`, on the plane across `axis`, in m², by samples 1/128 m apart.
    private static float Silhouette(Part[] parts, Vector3 step, int axis)
    {
        const int samples = 384;
        const float span = 3;
        int hidden = 0;
        for (int j = 0; j < samples; j++)
        for (int i = 0; i < samples; i++)
        {
            Vector3 p = default;
            p[(axis + 1) % 3] = (i + 0.5f) * span / samples - span / 2;
            p[(axis + 2) % 3] = (j + 0.5f) * span / samples - span / 2;
            if (parts.Any(part => Meets(part: part, p: p, step: step)))
                hidden++;
        }
        return hidden * span * span / (samples * samples);
    }

    private static bool Meets(Part part, Vector3 p, Vector3 step)
    {
        var back = Quaternion.Inverse(part.Turn);
        var a = Vector3.Transform(p - part.Center, back);
        var w = Vector3.Transform(step, back);
        Vector3 t0 = (-part.Size / 2 - a) / w,
            t1 = (part.Size / 2 - a) / w;
        Vector3 near = Vector3.Min(t0, t1),
            far = Vector3.Max(t0, t1);
        return MathF.Max(near.X, MathF.Max(near.Y, near.Z)) < MathF.Min(far.X, MathF.Min(far.Y, far.Z));
    }

    private static Vector3 StepOf(int direction)
    {
        (int x, int y, int z) = VolumeSweepLayout.DirectionStep(direction);
        return new(x, y, z);
    }

    // The axis that the direction's light crosses slices of cells along: a (1, 1, 1) direction takes x.
    private static int AxisOf(int direction) => direction % 4 == 3 ? 0 : direction % 4;

    // A channel of the field, summed over the slice of cells across the direction's axis that lies past `end` m.
    private static float PastBody(
        Vector4[] field,
        Vector4 grid,
        int level,
        int direction,
        float end,
        Func<Vector4, float> value
    )
    {
        int axis = AxisOf(direction);
        int slice = (int)MathF.Floor((end - grid[axis]) / grid.W) + MathF.Sign(StepOf(direction)[axis]);
        int side = VolumeSweepLayout.SideOf(level);
        float sum = 0;
        for (int j = 0; j < side; j++)
        for (int i = 0; i < side; i++)
        {
            int[] c = new int[3];
            c[axis] = slice;
            c[(axis + 1) % 3] = i;
            c[(axis + 2) % 3] = j;
            int cell = VolumeSweepLayout.CellIndex(level, (c[0], c[1], c[2]));
            sum += value(field[VolumeSweepLayout.FieldIndex(level, direction, cell)]);
        }
        return sum;
    }

    // The mean over the directions, without the steep ones, of what `value` sums past the body over the body's silhouette.
    private static float OverSilhouette(
        VulkanRenderer renderer,
        Part[] parts,
        Vector3 at,
        int level,
        Func<Vector4, float> value
    )
    {
        Vector4[] field = renderer.ReadVolumeField();
        Vector4 grid = renderer.ReadVolumeGrids()[level];
        var ratios = new List<float>();
        for (int d = 0; d < Directions; d++)
        {
            int axis = AxisOf(d);
            if (axis == 1)
                continue; // A standing body's shadow leaves the finest grid along y.
            Vector3 step = StepOf(d);
            float reach = parts.Max(p => MathF.Abs(p.Center[axis]) + p.Size[axis] / 2 + 0.1f);
            float end = at[axis] + MathF.Sign(step[axis]) * reach;
            float sum = PastBody(field: field, grid: grid, level: level, direction: d, end: end, value: value);
            ratios.Add(sum * grid.W * grid.W / Silhouette(parts, step, axis));
        }
        return ratios.Average();
    }

    // The mean over 8 seeded places of a moving body in the open, in one cell of the grid, of OverSilhouette.
    private static float MeanOverPlaces(Part[] parts, int level, bool glows, Func<Vector4, float> value)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = UnitBox(renderer);
            MaterialId material = glows ? EnvironmentScenes.Emissive(renderer, new(1)) : Black(renderer);
            var random = new Random(11);
            var means = new List<float>();
            for (int i = 0; i < 8; i++)
            {
                Vector3 at = new(random.NextSingle(), random.NextSingle(), random.NextSingle());
                at *= 0.25f * (1 << level);
                RenderSnapshot scene = Gpu.DarkSnapshot();
                foreach (Part part in parts)
                    Add(scene: scene, box: box, material: material, part: part, at: at, moving: true);
                renderer.Render(scene, 1f);
                means.Add(OverSilhouette(renderer: renderer, parts: parts, at: at, level: level, value: value));
            }
            return means.Average();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void AMovingPersonBlocksAboutTheLightOfItsSilhouette(int level)
    {
        float blocked = MeanOverPlaces(parts: Person, level: level, glows: false, value: entry => 1 - entry.W);
        VolumeTestReport.Write($"movers: person on grid {level} blocks {blocked:F3} of its silhouette");
        blocked.Should().BeInRange(0.9f, 1.25f, "one line per tap blocked 1.4 to 2.1 silhouettes (#191)");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void AMovingLegBlocksAboutTheLightOfItsSilhouette(int level)
    {
        float blocked = MeanOverPlaces(parts: [Leg], level: level, glows: false, value: entry => 1 - entry.W);
        VolumeTestReport.Write($"movers: leg on grid {level} blocks {blocked:F3} of its silhouette");
        blocked.Should().BeInRange(0.85f, 1.5f, "one line per tap blocked 1.7 to 4.5 silhouettes (#191)");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void AGlowingMoverSendsAboutTheLightOfItsSilhouette(int level)
    {
        float cell = 0.25f * (1 << level);
        Part cube = new(Center: default, Size: new(0.8f * cell), Turn: Quaternion.Identity);
        float sent = MeanOverPlaces(parts: [cube], level: level, glows: true, value: entry => entry.X);
        VolumeTestReport.Write($"movers: glowing cube on grid {level} sends {sent:F3} of its silhouette");
        sent.Should().BeInRange(0.8f, 1.2f);
    }

    [Fact]
    public void ALegThatWalksThroughACellChangesTheLightPastItInSmallSteps()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = UnitBox(renderer);
            MaterialId black = Black(renderer);
            const int level = 2,
                steps = 50;
            int direction = Enumerable.Range(0, Directions).First(d => AxisOf(d) == 0 && StepOf(d) is { X: 3 });
            var blocked = new List<float>();
            for (int i = 0; i <= steps; i++)
            {
                Vector3 at = new(0.2f, 0.4f, (float)i / steps);
                RenderSnapshot scene = Gpu.DarkSnapshot();
                Add(scene: scene, box: box, material: black, part: Leg, at: at, moving: true);
                renderer.Render(scene, 1f);
                blocked.Add(
                    PastBody(
                        field: renderer.ReadVolumeField(),
                        grid: renderer.ReadVolumeGrids()[level],
                        level: level,
                        direction: direction,
                        end: 1.5f,
                        value: entry => 1 - entry.W
                    )
                );
            }
            float largest = blocked.Zip(blocked.Skip(1), (a, b) => MathF.Abs(b - a)).Max();
            VolumeTestReport.Write(
                $"movers: the leg's largest step is {largest:F3} cells, its mean {blocked.Average():F3}"
            );
            largest
                .Should()
                .BeLessThan(
                    0.2f,
                    "one line of the bundle is an eighth of a cell, and one line per tap jumped by 0.67 (#191)"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void AMoverLeavesTheTapsAndTheFieldPointsOfTheSurfacesAtRestAlone()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = UnitBox(renderer);
            MaterialId black = Black(renderer);
            (uint[] Taps, Vector3[] Points) Read(bool withMover)
            {
                RenderSnapshot scene = Gpu.DarkSnapshot();
                AddBox(scene: scene, box: box, material: black, low: new(-3, -1.1f, -3), high: new(3, -1, 3));
                AddBox(scene: scene, box: box, material: black, low: new(1.2f, -1, -3), high: new(1.3f, 2, 3));
                if (withMover)
                    Add(scene: scene, box: box, material: black, part: Leg, at: new(0.9f, -0.5f, 0.1f), moving: true);
                renderer.Render(scene, 1f);
                return (renderer.ReadVolumeTaps(), renderer.ReadVolumeFieldPoints());
            }
            (uint[] restTaps, Vector3[] restPoints) = Read(withMover: false);
            (uint[] taps, Vector3[] points) = Read(withMover: true);

            const uint moversBit = 1u << 23;
            int marked = taps.Where((word, i) => i % 2 == 0 && (word & moversBit) != 0).Count();
            int changed = taps.Where((word, i) => (i % 2 == 0 ? word & ~moversBit : word) != restTaps[i]).Count();
            changed.Should().Be(0, "a walker must not switch what the surfaces at rest do");
            points.Should().Equal(restPoints);
            marked.Should().BePositive("the leg stops lines of the taps around it");
            restTaps.Where((word, i) => i % 2 == 0 && (word & moversBit) != 0).Should().BeEmpty("nothing moves");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private enum Motion
    {
        Still,
        Moving,
    }

    // What the volume holds around a leg near a wall, with the leg moving or still at one and the same place.
    private static (Vector4[] Field, uint[] Taps) AroundLeg(VulkanRenderer renderer, Motion motion, RenderFlags canMove)
    {
        MeshId box = UnitBox(renderer);
        MaterialId black = Black(renderer);
        RenderSnapshot scene = Gpu.DarkSnapshot();
        AddBox(scene: scene, box: box, material: black, low: new(1.2f, -1, -3), high: new(1.3f, 2, 3));
        Add(
            scene: scene,
            box: box,
            material: black,
            part: Leg,
            at: new(0.9f, -0.5f, 0.1f),
            moving: motion == Motion.Moving
        );
        RenderInstance leg = scene.Instances[1];
        leg.Flags |= canMove;
        scene.Instances[1] = leg;
        renderer.Render(scene, 1f);
        return (renderer.ReadVolumeField(), renderer.ReadVolumeTaps());
    }

    [Theory]
    [InlineData("stops")]
    [InlineData("starts")]
    public void AThingThatCanMoveChangesNoLightInTheFrameWhereIt(string change)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            (Motion before, Motion after) =
                change == "stops" ? (Motion.Moving, Motion.Still) : (Motion.Still, Motion.Moving);

            (Vector4[] field, uint[] taps) = AroundLeg(renderer, before, RenderFlags.CanMove);
            (Vector4[] fieldAfter, uint[] tapsAfter) = AroundLeg(renderer, after, RenderFlags.CanMove);

            tapsAfter.Should().Equal(taps);
            fieldAfter.Should().Equal(field);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void AStillThingThatCannotMoveDecidesTheTapsAroundIt()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            uint[] still = AroundLeg(renderer, Motion.Still, RenderFlags.None).Taps;
            uint[] loose = AroundLeg(renderer, Motion.Still, RenderFlags.CanMove).Taps;

            still.Should().NotEqual(loose, "a surface at rest blocks light by its planes, not by the movers' bundle");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private enum Door
    {
        None,
        AtRest,
        Moving,
    }

    // A closed dark room 4 m a side, whose +x wall at `wallX` has a doorway 1 m wide and 2.1 m high, and a door 5 cm thick
    // in the room that overlaps the doorway by 5 cm on every side.
    private static void RenderRoom(VulkanRenderer renderer, float wallX, Door door, bool doorGlows)
    {
        MeshId box = UnitBox(renderer);
        MaterialId black = Black(renderer);
        RenderSnapshot scene = Gpu.DarkSnapshot();
        const float lo = -2.02f,
            hi = 2.02f;
        float back = wallX - 4;
        (Vector3 Low, Vector3 High)[] walls =
        [
            (new(back - 0.1f, lo, lo), new(back, hi, hi)),
            (new(back, lo, lo), new(wallX, lo + 0.1f, hi)),
            (new(back, hi - 0.1f, lo), new(wallX, hi, hi)),
            (new(back, lo, lo), new(wallX, hi, lo + 0.1f)),
            (new(back, lo, hi - 0.1f), new(wallX, hi, hi)),
            (new(wallX, lo, lo), new(wallX + 0.1f, hi, -0.5f)),
            (new(wallX, lo, 0.5f), new(wallX + 0.1f, hi, hi)),
            (new(wallX, 0.08f, -0.5f), new(wallX + 0.1f, hi, 0.5f)),
        ];
        foreach ((Vector3 low, Vector3 high) in walls)
            AddBox(scene: scene, box: box, material: black, low: low, high: high);
        if (door != Door.None)
            AddBox(
                scene: scene,
                box: box,
                material: doorGlows ? EnvironmentScenes.Emissive(renderer, new(1)) : black,
                low: new(wallX - 0.08f, lo, -0.55f),
                high: new(wallX - 0.03f, 0.13f, 0.55f),
                moving: door == Door.Moving
            );
        renderer.Render(scene, 1f);
    }

    // The mean of a channel of the field over the directions and the cells of the level that lie in the room of RenderRoom.
    private static float MeanInRoom(VulkanRenderer renderer, float wallX, int level, Func<Vector4, float> value)
    {
        Vector4[] field = renderer.ReadVolumeField();
        Vector4 grid = renderer.ReadVolumeGrids()[level];
        int side = VolumeSweepLayout.SideOf(level);
        Vector3 low = new Vector3(wallX - 4, -1.92f, -1.92f) + new Vector3(grid.W / 2);
        Vector3 high = new Vector3(wallX - 0.08f, 1.92f, 1.92f) - new Vector3(grid.W / 2);
        var values = new List<float>();
        for (int z = 0; z < side; z++)
        for (int y = 0; y < side; y++)
        for (int x = 0; x < side; x++)
        {
            Vector3 p = grid.AsVector3() + (new Vector3(x, y, z) + new Vector3(0.5f)) * grid.W;
            if (Vector3.Clamp(p, low, high) != p)
                continue;
            int cell = VolumeSweepLayout.CellIndex(level, (x, y, z));
            for (int d = 0; d < Directions; d++)
                values.Add(value(field[VolumeSweepLayout.FieldIndex(level, d, cell)]));
        }
        return values.Average();
    }

    // The three places of the wall in the cells: on a border of the 1 m cells, and before and past a cell's center.
    [Theory]
    [InlineData(2f)]
    [InlineData(1.87f)]
    [InlineData(1.69f)]
    public void AMovingDoorShutsItsDoorwayOnEveryGrid(float wallX)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            float[] Passed(Door door)
            {
                RenderRoom(renderer: renderer, wallX: wallX, door: door, doorGlows: false);
                return
                [
                    .. Enumerable
                        .Range(0, VolumeSweepLayout.Levels)
                        .Select(level =>
                            MeanInRoom(renderer: renderer, wallX: wallX, level: level, value: entry => entry.W)
                        ),
                ];
            }
            float[] open = Passed(Door.None);
            float[] shut = Passed(Door.Moving);
            for (int level = 0; level < VolumeSweepLayout.Levels; level++)
            {
                VolumeTestReport.Write(
                    $"movers: door at {wallX} on grid {level}: {shut[level]:F5} of {open[level]:F5}"
                );
                open[level].Should().BeGreaterThan(0.001f, "the open doorway lets light in");
                (shut[level] / open[level]).Should().BeLessThan(0.05f, $"the door covers the doorway on grid {level}");
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [InlineData(2f)]
    [InlineData(1.87f)]
    [InlineData(1.69f)]
    public void AGlowingMovingDoorLightsItsRoomAsOneAtRestDoes(float wallX)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            float[] Light(Door door)
            {
                RenderRoom(renderer: renderer, wallX: wallX, door: door, doorGlows: true);
                return
                [
                    .. Enumerable
                        .Range(0, VolumeSweepLayout.Levels)
                        .Select(level =>
                            MeanInRoom(renderer: renderer, wallX: wallX, level: level, value: entry => entry.X)
                        ),
                ];
            }
            float[] atRest = Light(Door.AtRest);
            float[] moving = Light(Door.Moving);
            for (int level = 0; level < VolumeSweepLayout.Levels; level++)
            {
                VolumeTestReport.Write(
                    $"movers: lit door at {wallX} on grid {level}: {moving[level]:F5}, at rest {atRest[level]:F5}"
                );
                (moving[level] / atRest[level])
                    .Should()
                    .BeInRange(0.7f, 1.7f, $"no class of objects loses its light, on grid {level} either");
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // A panel 11 cells square, turned 25 degrees: its plane runs through both cells of many taps, so each tap's lines meet
    // it in part. The two steps of a ray must not multiply two such parts.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void AWidePanelThatMovesTurnedStopsTheLightAcrossIt(int level)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = UnitBox(renderer);
            MaterialId black = Black(renderer);
            float cell = 0.25f * (1 << level);
            Part panel = new(Center: default, Size: new Vector3(0.05f, 11, 11) * cell, Turn: Turned(25, 0));
            float most = 0;
            foreach (float place in new[] { 0.1f, 0.3f, 0.5f, 0.7f, 0.9f })
            {
                RenderSnapshot scene = Gpu.DarkSnapshot();
                Vector3 at = new Vector3(place, 0.5f, 0.5f) * cell;
                Add(scene: scene, box: box, material: black, part: panel, at: at, moving: true);
                renderer.Render(scene, 1f);
                Vector4[] field = renderer.ReadVolumeField();
                int zero = (int)MathF.Round(-renderer.ReadVolumeGrids()[level].X / cell);
                int behind = VolumeSweepLayout.CellIndex(level, (zero + 1, zero, zero));
                for (int d = 0; d < Directions; d++)
                    if (AxisOf(d) == 0 && StepOf(d).X > 0)
                        most = MathF.Max(most, field[VolumeSweepLayout.FieldIndex(level, d, behind)].W);
            }
            VolumeTestReport.Write($"movers: the turned panel on grid {level} passes at most {most:F4}");
            most.Should().BeLessThan(0.02f);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void AMovingBodyThatGlowsAsTheFurnaceDoesKeepsTheFurnacesLight()
    {
        VulkanRenderer renderer = LightVolumeFurnaceTests.Renderer();
        try
        {
            const float size = 5;
            MeshId box = UnitBox(renderer);
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
            MaterialId glow = EnvironmentScenes.Emissive(renderer, LightVolumeFurnaceTests.Glow);
            RenderSnapshot scene = EnvironmentScenes.Dark();
            scene.Ambient = default;
            LightVolumeFurnaceTests.AddRoom(snapshot: scene, plane: plane, walls: glow, half: size / 2);
            Vector3 at = new(0.37f, 0.05f, -0.21f);
            foreach (Part part in Person)
                Add(scene: scene, box: box, material: glow, part: part, at: at, moving: true);
            for (int frame = 0; frame < 2; frame++)
                EnvironmentScenes.Still(renderer, scene, time: 1);

            for (int level = 0; level < VolumeSweepLayout.Levels; level++)
            {
                List<float> light = FurnaceLight(renderer: renderer, level: level, half: size / 2, at: at);
                float off = light.Count(value => MathF.Abs(value - 1) > 0.05f) / (float)light.Count;
                VolumeTestReport.Write(
                    $"movers: furnace grid {level}: {off:F4} off by 5%, {light.Min():F3} to {light.Max():F3}"
                );
                off.Should().BeLessThan(0.02f, "one line per tap left 5% of the finest grid's entries dark (#191)");
                light.Max().Should().BeLessThan(1.1f, "the furnace's light is the most that there is");
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // The field over the glow, for the cells of the level that lie wholly in the room and whose centers lie outside the
    // person at `at`.
    private static List<float> FurnaceLight(VulkanRenderer renderer, int level, float half, Vector3 at)
    {
        Vector4[] field = renderer.ReadVolumeField();
        Vector4 grid = renderer.ReadVolumeGrids()[level];
        int side = VolumeSweepLayout.SideOf(level);
        var light = new List<float>();
        for (int z = 0; z < side; z++)
        for (int y = 0; y < side; y++)
        for (int x = 0; x < side; x++)
        {
            Vector3 p = grid.AsVector3() + (new Vector3(x, y, z) + new Vector3(0.5f)) * grid.W;
            var r = Vector3.Abs(p - LightVolumeFurnaceTests.Center);
            bool inRoom = MathF.Max(r.X, MathF.Max(r.Y, r.Z)) <= half - grid.W;
            if (!inRoom || Person.Any(part => Holds(part, p - at)))
                continue;
            int cell = VolumeSweepLayout.CellIndex(level, (x, y, z));
            for (int d = 0; d < Directions; d++)
                light.Add(field[VolumeSweepLayout.FieldIndex(level, d, cell)].X / LightVolumeFurnaceTests.Glow.X);
        }
        return light;
    }

    private static bool Holds(Part part, Vector3 p)
    {
        var inside = Vector3.Abs(Vector3.Transform(p - part.Center, Quaternion.Inverse(part.Turn)));
        return Vector3.Min(inside, part.Size / 2 + new Vector3(0.01f)) == inside;
    }
}
