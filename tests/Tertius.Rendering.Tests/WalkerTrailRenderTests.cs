using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The floor's diffuse light behind a walking boot (issue #260): the screen probes' light times the contact occlusion's
/// open share, as the composite gives it. A boot that swings across a lit floor must leave no trail in it. The boot moves
/// away from a camera that walks behind it, as the follow camera of the boarding walk does.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class WalkerTrailRenderTests
{
    private const int Width = 640;
    private const int Height = 360;

    // The floor's top, in m below the eye, and the camera's pitch down, in degrees.
    private const float FloorTop = -1.5f;
    private const float Pitch = 30;

    // The black block that stands in for a boot, with a leg over its back: their sizes, in m. The camera walks along -z
    // at 1.5 m/s and the boot swings at 3.9 m/s, as in a step of a walk: their steps per frame at 60 Hz.
    private static readonly Vector3 BootSize = new(0.12f, 0.12f, 0.30f);
    private static readonly Vector3 LegSize = new(0.12f, 0.80f, 0.12f);
    private const float CameraStep = 0.025f;
    private const float BootStep = 0.065f;

    // The frames before the boot starts to move, so that every history holds its full length, and the frames that it
    // moves.
    private const int SettleFrames = 40;
    private const int MoveFrames = 16;

    private const double FrameSeconds = 1.0 / 60;

    private static readonly MaterialDesc White = new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0);
    private static readonly MaterialDesc Dark = new(
        BaseColor: new(x: 0.04f, y: 0.04f, z: 0.04f, w: 1),
        Roughness: 1,
        Reflectance: 0
    );

    /// <summary>
    /// The floor where the boot stood two to eight frames ago must show the diffuse light that a still render shows with
    /// the boot at its last place, as #260's expected result asks. The comparison is over the mean of those pixels, so the
    /// noise of the shorter histories behind the boot averages out. Before #260 the contact occlusion's history kept the
    /// boot's darkening there: the open share read 0.919 against 0.993 still, and the diffuse light 8.3% under the still
    /// render's. Its clamp (contact_occlusion.comp) gives 0.984 against 0.993, and the diffuse light 1.9% under. The
    /// probes' light stays 0.9% under (2.5% before #243's guided rays). That part is not their pixel history: with it cut
    /// to 1 frame, most of it remained, so it comes from the light that their rays meet, such as the hash grid cache's
    /// mean over its frames. The bar on the diffuse light leaves that part room.
    /// </summary>
    [Fact]
    public void TheFloorThatAWalkingBootLeftShowsItsOwnDiffuseLightWithinTwoFrames()
    {
        Floor moving = FilmTheWalk(move: true);
        Floor still = FilmTheWalk(move: false);
        int[] left = PixelsTheBootLeft();
        float movingMean = left.Average(moving.Diffuse);
        float stillMean = left.Average(still.Diffuse);
        float movingOpen = left.Average(at => moving.Open[at]);
        float stillOpen = left.Average(at => still.Open[at]);
        TestReport.Write(
            $"floor the boot left, {left.Length} pixels: diffuse {movingMean:G4} against still {stillMean:G4}; open share "
                + $"{movingOpen:G4} against {stillOpen:G4}; probes' light "
                + $"{left.Average(at => moving.Probes[at]):G4} against {left.Average(at => still.Probes[at]):G4}"
        );

        left.Length.Should().BeGreaterThan(100, "the boot's path behind it covers many floor pixels");
        stillMean.Should().BeGreaterThan(0.01f, "the sun's bounce off the floor lights the floor");
        movingOpen
            .Should()
            .BeApproximately(
                stillOpen,
                0.02f * stillOpen,
                "the contact occlusion's history must drop the darkening of a blocker that moved away"
            );
        movingMean
            .Should()
            .BeApproximately(
                stillMean,
                0.05f * stillMean,
                "the floor that the boot left must take its own light, not the darkening that the boot gave it"
            );
    }

    // The probes' light and the open share at each pixel of the last frame: luminances, row by row from the top.
    private sealed record Floor(float[] Probes, float[] Open)
    {
        public float Diffuse(int at) => Probes[at] * Open[at];
    }

    // The visible floor pixels whose point lies under the boot of 2 to 8 frames before the last, and not under the boot
    // of the last two frames.
    private static int[] PixelsTheBootLeft()
    {
        Quaternion rotation = Gpu.PitchDown(Pitch * MathF.PI / 180);
        var left = new List<int>();
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
        {
            Vector3 ray = RayOf(x: x, y: y, rotation: rotation);
            if (ray.Y > -0.01f || HitsTheWalker(ray: ray, frame: MoveFrames, grow: 0.02f))
                continue;
            Vector3 floor = EyeAt(MoveFrames) + (ray * (FloorTop / ray.Y));
            bool before = Enumerable.Range(2, 7).Any(k => OnFootprint(floor: floor, frame: MoveFrames - k, grow: 0));
            bool lately = Enumerable
                .Range(0, 2)
                .Any(k => OnFootprint(floor: floor, frame: MoveFrames - k, grow: 0.02f));
            if (before && !lately)
                left.Add((y * Width) + x);
        }

        return [.. left];
    }

    /// <summary>The boot's center <paramref name="frame"/> frames after it starts to move: it rests on the floor.</summary>
    private static Vector3 BootAt(int frame) => new(0, FloorTop + (BootSize.Y / 2), -2.2f - (BootStep * frame));

    // The leg's center, over the boot's back.
    private static Vector3 LegAt(int frame) =>
        BootAt(frame) + new Vector3(0, (BootSize.Y + LegSize.Y) / 2, (BootSize.Z - LegSize.Z) / 2);

    // The eye <paramref name="frame"/> frames after it starts to move.
    private static Vector3 EyeAt(int frame) => new(0, 0, -CameraStep * frame);

    // Films the walk: SettleFrames frames at the first place, then MoveFrames frames that step the eye and the boot. A
    // still film holds both at their last place throughout.
    private static Floor FilmTheWalk(bool move)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            contactOcclusion: true,
            screenProbes: true
        );
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            MaterialId dark = renderer.CreateMaterial(Dark);
            RenderSnapshot scene = Gpu.Snapshot(Vector3.Normalize(new(0.3f, 1, 0.2f)));
            int first = move ? 0 : MoveFrames;
            Quaternion rotation = Gpu.PitchDown(Pitch * MathF.PI / 180);
            scene.Camera.Rotation = rotation;
            scene.Camera.PreviousRotation = rotation;
            scene.Camera.Position = EyeAt(first);
            scene.Camera.PreviousPosition = EyeAt(first);
            scene.Instances.Add(
                Part(box: box, material: white, center: new(0, FloorTop - 0.1f, 0), size: new(40, 0.2f, 40), entity: 1)
            );
            scene.Instances.Add(Part(box: box, material: dark, center: BootAt(first), size: BootSize, entity: 2));
            scene.Instances.Add(Part(box: box, material: dark, center: LegAt(first), size: LegSize, entity: 3));
            for (int frame = 0; frame < SettleFrames + MoveFrames; frame++)
            {
                int at = move ? Math.Max(frame - SettleFrames + 1, 0) : MoveFrames;
                scene.Camera.PreviousPosition = scene.Camera.Position;
                scene.Camera.Position = EyeAt(at);
                MoveTo(scene: scene, index: 1, center: BootAt(at));
                MoveTo(scene: scene, index: 2, center: LegAt(at));
                // The headless clock reads the snapshot's time: a step of 0 would make each draw a still, which resets
                // every history.
                scene.Time = frame * FrameSeconds;
                renderer.Render(scene, 1f);
            }

            float[] probes = renderer.ReadScreenProbeDiffuse();
            float[] open = renderer.ReadOpenShare() ?? throw new InvalidOperationException("The pass is on.");
            probes
                .Length.Should()
                .Be(
                    Width * Height * 4,
                    "the walk indexes rows of the output's width, so it must draw at the output's size"
                );
            return new(
                Probes: [.. Enumerable.Range(0, Width * Height).Select(at => Luminance(rgba: probes, at: 4 * at))],
                Open: [.. Enumerable.Range(0, Width * Height).Select(at => open[2 * at])]
            );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static RenderInstance Part(MeshId box, MaterialId material, Vector3 center, Vector3 size, uint entity) =>
        Gpu.Instance(
            mesh: box,
            material: material,
            position: center,
            scale: size,
            chainDepth: TestChains.CamerasFrame,
            flags: RenderFlags.CastsShadow,
            entity: entity
        );

    private static void MoveTo(RenderSnapshot scene, int index, Vector3 center)
    {
        RenderInstance part = scene.Instances[index];
        part.PreviousPosition = part.Position;
        part.Position = center;
        part.PositionInHome = new(center.X, center.Y, center.Z);
        scene.Instances[index] = part;
    }

    // The direction of the ray through a pixel's center, in world axes (the inverse of Gpu.Project).
    private static Vector3 RayOf(int x, int y, Quaternion rotation)
    {
        float tanY = MathF.Tan(Gpu.Fov / 2);
        float tanX = tanY * Width / Height;
        float ndcX = ((x + 0.5f) / Width * 2) - 1;
        float ndcY = 1 - ((y + 0.5f) / Height * 2);
        return Vector3.Normalize(Vector3.Transform(new Vector3(ndcX * tanX, ndcY * tanY, -1), rotation));
    }

    // Whether a ray from the eye of the last frame meets the boot or the leg of a frame, each face moved out by grow, in m.
    private static bool HitsTheWalker(Vector3 ray, int frame, float grow) =>
        Hits(ray: ray, center: BootAt(frame), size: BootSize, grow: grow)
        || Hits(ray: ray, center: LegAt(frame), size: LegSize, grow: grow);

    // Whether a ray from the eye of the last frame meets a box (the slab test).
    private static bool Hits(Vector3 ray, Vector3 center, Vector3 size, float grow)
    {
        Vector3 half = (size / 2) + new Vector3(grow);
        Vector3 relative = center - EyeAt(MoveFrames);
        Vector3 low = (relative - half) / ray;
        Vector3 high = (relative + half) / ray;
        var near = Vector3.Min(low, high);
        var far = Vector3.Max(low, high);
        float enter = MathF.Max(near.X, MathF.Max(near.Y, near.Z));
        float leave = MathF.Min(far.X, MathF.Min(far.Y, far.Z));
        return enter <= leave && leave > 0;
    }

    // Whether a point of the floor lies under the boot of a frame, its sole grown by grow on each side, in m.
    private static bool OnFootprint(Vector3 floor, int frame, float grow)
    {
        Vector3 center = BootAt(frame);
        return MathF.Abs(floor.X - center.X) <= (BootSize.X / 2) + grow
            && MathF.Abs(floor.Z - center.Z) <= (BootSize.Z / 2) + grow;
    }

    private static float Luminance(float[] rgba, int at) =>
        (0.2126f * rgba[at]) + (0.7152f * rgba[at + 1]) + (0.0722f * rgba[at + 2]);
}
