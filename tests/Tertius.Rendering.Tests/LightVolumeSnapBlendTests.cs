using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE SNAP BLEND (#191, volume_snap_blend.comp): when the outer grid snaps, the lobes that the read takes from it move
/// from the last frame's lobes of each place to the new ones over <see cref="BlendFrames"/> frames, so the picture shows
/// the change as a ramp and not as a step. A cell that the last frame's box did not hold takes the new lobes at once. A
/// frame that resets every history, a jump of more than one cell and a new home show the frame's own lobes.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeSnapBlendTests
{
    private const int BlendFrames = 8;
    private const int Outer = VolumeSweepLayout.Levels - 1;

    // The outer grid snaps along an axis where the eye crosses a half meter. The finer grids snap at multiples of 0.125 m
    // away from it.
    private static readonly Vector3 BeforeTheSnap = new(0.2f, 0.2f, 0.49f);
    private static readonly Vector3 AfterTheSnap = new(0.2f, 0.2f, 0.51f);

    /// <summary>What breaks the camera's path from one frame to the next.</summary>
    public enum PathBreak
    {
        /// <summary>Another camera, at most 2 cm away (RenderSnapshot.CameraCuts).</summary>
        Cut,

        /// <summary>The same camera, 3 m away.</summary>
        Teleport,

        /// <summary>The same camera in another physics home (RenderHome.Id).</summary>
        Home,

        /// <summary>The same camera in another semantic frame (RenderSnapshot.OriginFrameId).</summary>
        Frame,

        /// <summary>A headless still: the clock does not move.</summary>
        Still,
    }

    /// <summary>
    /// A lit room's lobes, with the eye held at z = 0.49 m and then at 0.51 m, across the outer grid's snap at 0.5 m. At
    /// the frame of the snap, each outer cell that the last frame's box held shows 7/8 of the last frame's lobes of its
    /// place and 1/8 of the new ones, which the eye's later frames show once the blend ends.
    /// </summary>
    [Fact]
    public void AtTheOuterGridsSnapEachCellShowsAnEighthOfItsNewLobesAndTheRestFromTheLastFrame() =>
        Walk(walk =>
        {
            Shown last = walk.Stand(BeforeTheSnap, frames: BlendFrames);
            Shown atSnap = walk.Stand(AfterTheSnap);
            Shown settled = walk.Stand(AfterTheSnap, frames: 2 * BlendFrames);

            (settled.Low - last.Low).Should().Be(Vector3.UnitZ, "the eye crosses the outer grid's snap at 0.5 m");
            AssertBlends(last: last, shown: atSnap, settled: settled, left: BlendFrames);
        });

    /// <summary>
    /// At the frame of the snap, the outer cells of the slab that enters the box have no lobes from the last frame, so
    /// they show their new lobes whole.
    /// </summary>
    [Fact]
    public void AtTheOuterGridsSnapTheCellsThatEnterTheBoxShowTheirNewLobes() =>
        Walk(walk =>
        {
            walk.Stand(BeforeTheSnap, frames: BlendFrames);
            Shown atSnap = walk.Stand(AfterTheSnap);
            Shown settled = walk.Stand(AfterTheSnap, frames: 2 * BlendFrames);

            int side = VolumeSweepLayout.SideOf(Outer);
            float largest = 0;
            for (int x = 0; x < side; x++)
            for (int y = 0; y < side; y++)
            for (int lobe = 0; lobe < 12; lobe++)
            {
                int i = LobeIndex(x: x, y: y, z: side - 1, lobe: lobe);
                largest = MathF.Max(largest, Vector4.Distance(atSnap.Lobes[i], settled.Lobes[i]));
            }
            largest.Should().BeLessThanOrEqualTo(1e-6f, "a cell without history takes the new lobes");
        });

    /// <summary>
    /// The blend ends after <see cref="BlendFrames"/> frames: the last blended frame shows the same lobes as a frame long
    /// after the snap.
    /// </summary>
    [Fact]
    public void TheBlendEndsAfterEightFrames() =>
        Walk(walk =>
        {
            walk.Stand(BeforeTheSnap, frames: BlendFrames);
            Shown ended = walk.Stand(AfterTheSnap, frames: BlendFrames);
            Shown later = walk.Stand(AfterTheSnap, frames: 4);

            AssertShowsItsOwn(ended, later);
        });

    /// <summary>
    /// The outer grid snaps along z, and 3 frames later, with 5 frames of the blend left, it snaps again: on along z, along
    /// x, along y, or back along z. The second snap starts a whole blend from the lobes that the frame before it showed,
    /// the half-moved ones. So snaps that follow each other faster than the blend ends leave the light behind, but the
    /// frame of a snap moves each lobe by only 1/8 of the way to its new value.
    /// </summary>
    [Theory]
    [InlineData(0.2f, 0.2f, 1.51f)]
    [InlineData(0.51f, 0.2f, 0.51f)]
    [InlineData(0.2f, 0.51f, 0.51f)]
    [InlineData(0.2f, 0.2f, 0.49f)]
    public void ASecondSnapDuringABlendStartsFromTheLobesShownAtThatMoment(float x, float y, float z) =>
        Walk(walk =>
        {
            var second = new Vector3(x, y, z);
            walk.Stand(BeforeTheSnap, frames: BlendFrames);
            Shown last = walk.Stand(AfterTheSnap, frames: 3);
            Shown atSnap = walk.Stand(second);
            Shown next = walk.Stand(second);
            Shown settled = walk.Stand(second, frames: 2 * BlendFrames);

            (settled.Low - last.Low).Length().Should().Be(1, "the outer grid snaps by one cell again");
            AssertBlends(last: last, shown: atSnap, settled: settled, left: BlendFrames);
            AssertBlends(last: atSnap, shown: next, settled: settled, left: BlendFrames - 1);
        });

    /// <summary>
    /// A break of the camera's path that also moves the outer grid: the frame shows its own lobes, because the light of the
    /// view before it must not ramp into the new one.
    /// </summary>
    [Theory]
    [InlineData(PathBreak.Cut)]
    [InlineData(PathBreak.Teleport)]
    [InlineData(PathBreak.Home)]
    [InlineData(PathBreak.Frame)]
    [InlineData(PathBreak.Still)]
    public void ABreakOfTheCamerasPathThatMovesTheGridStartsNoBlend(PathBreak kind) =>
        Walk(walk =>
        {
            Shown last = walk.Stand(BeforeTheSnap, frames: BlendFrames);
            Vector3 eye = kind == PathBreak.Teleport ? AfterTheSnap + new Vector3(0, 0, 3) : AfterTheSnap;
            Shown broken = walk.Break(kind, eye);
            Shown settled = walk.Stand(eye, frames: 2 * BlendFrames);

            settled.Low.Should().NotBe(last.Low, "the break moves the outer grid");
            AssertShowsItsOwn(broken, settled);
        });

    /// <summary>
    /// The same breaks with 5 frames of a blend left. All but the teleport leave the grid where it is. The frame of the
    /// break and the next one show their own lobes.
    /// </summary>
    [Theory]
    [InlineData(PathBreak.Cut)]
    [InlineData(PathBreak.Teleport)]
    [InlineData(PathBreak.Home)]
    [InlineData(PathBreak.Frame)]
    [InlineData(PathBreak.Still)]
    public void ABreakOfTheCamerasPathEndsARunningBlend(PathBreak kind) =>
        Walk(walk =>
        {
            walk.Stand(BeforeTheSnap, frames: BlendFrames);
            walk.Stand(AfterTheSnap, frames: 3);
            Vector3 eye = kind == PathBreak.Teleport ? AfterTheSnap + new Vector3(0, 0, 3) : AfterTheSnap;
            Shown broken = walk.Break(kind, eye);
            Shown next = walk.Stand(eye);
            Shown settled = walk.Stand(eye, frames: 2 * BlendFrames);

            AssertShowsItsOwn(broken, settled);
            AssertShowsItsOwn(next, settled);
        });

    /// <summary>
    /// The anchor steps when the eye stands more than 16 m from it along an axis (LightVolumePass.MoveAnchor), half a cell
    /// after the outer grid's snap at 15.5 m. A camera faster than 3.75 m/s at 60 fps gets there with the blend of that
    /// snap still running. The step renames the lattice's cells and moves nothing, so the blend goes on.
    /// </summary>
    [Fact]
    public void AStepOfTheAnchorDoesNotDisturbARunningBlend() =>
        Walk(
            walk =>
            {
                walk.Stand(Vector3.Zero);
                walk.Stand(new(0.2f, 0.2f, 15.49f), frames: BlendFrames);
                Shown last = walk.Stand(new(0.2f, 0.2f, 15.51f), frames: 3);
                var past = new Vector3(0.2f, 0.2f, 16.01f);
                Shown atStep = walk.Stand(past);
                Shown settled = walk.Stand(past, frames: 2 * BlendFrames);

                settled.Low.Should().Be(last.Low, "the outer grid stays where it is while the anchor steps");
                AssertBlends(last: last, shown: atStep, settled: settled, left: BlendFrames - 3);
            },
            middle: new(0, 0, 16)
        );

    /// <summary>A snap along z in the frame in which the anchor steps along x or y blends as every other snap.</summary>
    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    public void ASnapInTheFrameOfAnAnchorStepBlends(float x, float y) =>
        Walk(
            walk =>
            {
                var axis = new Vector3(x, y, 0);
                walk.Stand(Vector3.Zero);
                Shown last = walk.Stand(15.99f * axis + new Vector3(0, 0, 0.49f), frames: BlendFrames);
                Vector3 past = 16.01f * axis + new Vector3(0, 0, 0.51f);
                Shown atStep = walk.Stand(past);
                Shown settled = walk.Stand(past, frames: 2 * BlendFrames);

                (settled.Low - last.Low).Should().Be(Vector3.UnitZ, "the outer grid snaps along z alone");
                AssertBlends(last: last, shown: atStep, settled: settled, left: BlendFrames);
            },
            middle: 16 * new Vector3(x, y, 0)
        );

    /// <summary>
    /// A numeric home moves its origin now and then (a recenter), and the anchor moves with it. The outer grid keeps its
    /// place in the room, so a running blend goes on.
    /// </summary>
    [Fact]
    public void ARecenterOfTheHomeDoesNotDisturbARunningBlend() =>
        Walk(walk =>
        {
            walk.Stand(BeforeTheSnap, frames: BlendFrames);
            Shown last = walk.Stand(AfterTheSnap, frames: 3);
            walk.Recenter(new(3.25, -1.5, 40.75));
            Shown after = walk.Stand(AfterTheSnap);
            Shown settled = walk.Stand(AfterTheSnap, frames: 2 * BlendFrames);

            AssertBlends(last: last, shown: after, settled: settled, left: BlendFrames - 3);
        });

    // Each cell of `shown` that the box of `last` held shows the lobes of its place in `last`, moved 1 / left of the way
    // to its own lobes, which `settled` holds. Every other cell shows its own.
    private static void AssertBlends(Shown last, Shown shown, Shown settled, int left)
    {
        shown.Low.Should().Be(settled.Low);
        Vector3 move = shown.Low - last.Low;
        float brightest = settled.Lobes.Max(l => l.X),
            largest = 0,
            change = 0;
        string at = "";
        int side = VolumeSweepLayout.SideOf(Outer);
        for (int x = 0; x < side; x++)
        for (int y = 0; y < side; y++)
        for (int z = 0; z < side; z++)
        for (int lobe = 0; lobe < 12; lobe++)
        {
            int i = LobeIndex(x: x, y: y, z: z, lobe: lobe);
            Vector4 own = settled.Lobes[i],
                expected = own;
            (int x0, int y0, int z0) = (x + (int)move.X, y + (int)move.Y, z + (int)move.Z);
            if (Inside(x0) && Inside(y0) && Inside(z0))
            {
                Vector4 before = last.Lobes[LobeIndex(x: x0, y: y0, z: z0, lobe: lobe)];
                expected = before + (own - before) / left;
                change = MathF.Max(change, Vector4.Distance(before, own));
            }
            float error = Vector4.Distance(shown.Lobes[i], expected);
            if (error > largest)
                (largest, at) = (error, $"cell ({x}, {y}, {z}) lobe {lobe}");
        }
        VolumeTestReport.Write(
            $"snap blend: brightest lobe {brightest:G4}, largest change {change:G4}, largest error {largest:G4} at {at}"
        );

        brightest.Should().BeGreaterThan(0.01f, "the panels light the room");
        change.Should().BeGreaterThan(0.01f * brightest, "the lobes have a way to go");
        largest.Should().BeLessThanOrEqualTo(1e-4f * brightest, $"the frame blends the two lobes ({at})");

        bool Inside(int cell) => cell >= 0 && cell < side;
    }

    // The frame shows the lobes of its own light, which `settled` holds.
    private static void AssertShowsItsOwn(Shown shown, Shown settled)
    {
        shown.Low.Should().Be(settled.Low);
        float largest = shown.Lobes.Zip(settled.Lobes, Vector4.Distance).Max();
        largest.Should().BeLessThanOrEqualTo(1e-6f, "the frame shows its new lobes whole");
    }

    // The filtered lobes that a frame showed, and the outer grid's low corner in the room's meters, a whole number on each
    // axis.
    private sealed record Shown(Vector4[] Lobes, Vector3 Low);

    private static void Walk(Action<Walker> steps, Vector3 middle = default)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            steps(new(renderer, LitRoom(renderer, middle)));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // A camera that looks at the scene from one place per frame, at 60 frames per second.
    private sealed class Walker(VulkanRenderer renderer, RenderSnapshot scene)
    {
        // Renders `frames` frames at `eye` and gives what the last one showed.
        public Shown Stand(Vector3 eye, int frames = 1)
        {
            for (int frame = 0; frame < frames; frame++)
            {
                scene.Time += 1.0 / 60;
                Render(eye);
            }
            return Read(eye);
        }

        // Renders one frame at `eye` after a break of the camera's path and gives what it showed.
        public Shown Break(PathBreak kind, Vector3 eye)
        {
            if (kind != PathBreak.Still)
                scene.Time += 1.0 / 60;
            if (kind == PathBreak.Cut)
                scene.CameraCuts++;
            if (kind == PathBreak.Home)
                scene.Home.Id++;
            if (kind == PathBreak.Frame)
                TestChains.Of(scene, (7, Quaternion.Identity));
            Render(eye);
            return Read(eye);
        }

        // Moves the origin of the camera's home by `shift`. Everything keeps its place relative to the render origin.
        public void Recenter(Double3 shift)
        {
            scene.Home.Origin -= shift;
            scene.Home.Shifts++;
            scene.Home.LastShift = shift;
            for (int i = 0; i < scene.Instances.Count; i++)
                scene.Instances[i] = scene.Instances[i] with
                {
                    PositionInHome = scene.Instances[i].PositionInHome - shift,
                };
        }

        private void Render(Vector3 eye)
        {
            scene.Camera.Position = scene.Camera.PreviousPosition = eye;
            renderer.Render(scene, 1f);
        }

        private Shown Read(Vector3 eye)
        {
            // The grids' corners are relative to the eye.
            Vector4 grid = renderer.ReadVolumeGrids()[Outer];
            return new(Lobes: LobesOf(renderer), Low: Vector3.Round(grid.AsVector3() + eye));
        }
    }

    // A gray room 6 m wide, 4 m high and 14 m long along z around `middle`, lit by a red glowing panel at its -z end and a
    // white one at its +z end, so that the outer grid's lobes vary along z.
    private static RenderSnapshot LitRoom(VulkanRenderer renderer, Vector3 middle)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId gray = renderer.CreateMaterial(MaterialDesc.Color(new(x: 0.5f, y: 0.5f, z: 0.5f, w: 1), 1));
        MaterialId red = renderer.CreateMaterial(
            new(BaseColor: Vector4.Zero with { W = 1 }, Roughness: 1, Emissive: new(8, 0.5f, 0.5f))
        );
        MaterialId white = renderer.CreateMaterial(
            new(BaseColor: Vector4.Zero with { W = 1 }, Roughness: 1, Emissive: new(3, 3, 3))
        );
        RenderSnapshot scene = Gpu.DarkSnapshot();
        uint entity = 1;
        void Add(MaterialId material, Vector3 center, Vector3 size) =>
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: material,
                    position: center + middle,
                    scale: size,
                    chainDepth: TestChains.CamerasFrame,
                    entity: entity++
                )
            );
        Add(material: gray, center: new(0, -1.5f, 0), size: new(6, 0.08f, 14));
        Add(material: gray, center: new(0, 2.5f, 0), size: new(6, 0.08f, 14));
        Add(material: gray, center: new(-3, 0.5f, 0), size: new(0.08f, 4, 14));
        Add(material: gray, center: new(3, 0.5f, 0), size: new(0.08f, 4, 14));
        Add(material: red, center: new(0, 0.5f, -7), size: new(6, 4, 0.08f));
        Add(material: white, center: new(0, 0.5f, 7), size: new(6, 4, 0.08f));
        return scene;
    }

    // The lobes that the read takes, twelve per cell: the six diffuse ones, then the transmission of the six glossy ones in w.
    private static Vector4[] LobesOf(VulkanRenderer renderer)
    {
        Vector4[] diffuse = renderer.ReadVolumeFiltered();
        float[] open = renderer.ReadVolumeGlossyOpen();
        return
        [
            .. Enumerable
                .Range(0, 2 * diffuse.Length)
                .Select(i =>
                    i % 12 < 6 ? diffuse[i / 12 * 6 + i % 12] : new(Vector3.Zero, open[i / 12 * 6 + i % 12 - 6])
                ),
        ];
    }

    // The index of a lobe of the outer grid's cell (x, y, z) in LobesOf.
    private static int LobeIndex(int x, int y, int z, int lobe) =>
        (VolumeSweepLayout.FirstCellOf(Outer) + VolumeSweepLayout.CellIndex(Outer, (x, y, z))) * 12 + lobe;
}
