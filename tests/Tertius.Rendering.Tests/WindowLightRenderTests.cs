using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The window lights of issue #219 (<see cref="WindowRenderLight"/>): the screen probes gather the light that comes in
/// through a window as an area light, each from its own map of the outside, instead of by the chance that one of their rays
/// finds the window. The scene is a closed room with one small window in its +x wall. Outside, a glowing floor lies below
/// the window, so its light comes up through the window and lands on the ceiling, as the Earth's light does in the orbit
/// cabin. No lamp, no star and no sky light the scene.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class WindowLightRenderTests
{
    private const int Width = 320;
    private const int Height = 180;

    private static readonly MaterialDesc White = new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0);
    private static readonly MaterialDesc Black = new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0);

    private static readonly MaterialDesc Glass = new(
        BaseColor: new(x: 1, y: 1, z: 1, w: 0),
        Roughness: 0,
        Reflectance: 0.5f,
        Alpha: new GlassAlpha()
    );

    /// <summary>The radiance of the glowing floor outside, in W/(sr m²).</summary>
    private const float OutsideGlow = 40;

    /// <summary>The inner corners of the room, in m, and the thickness of its walls.</summary>
    private static readonly Vector3 RoomLow = new(-2, -1, -3),
        RoomHigh = new(2, 1.5f, 1);

    private const float Wall = 0.1f;

    /// <summary>
    /// The center of the window in the +x wall, and its half sides along z and y, in m. The window lies in the outer face of
    /// the wall, so that the whole depth of its opening lies on the room's side, where the visibility rays see it.
    /// </summary>
    private static readonly Vector3 WindowCenter = new(RoomHigh.X + Wall, 0, -1);

    /// <summary>Where the pane stands along x: in the middle of the wall.</summary>
    private static readonly float PaneX = RoomHigh.X + Wall / 2;

    /// <summary>The half sides of the window at a window scale of 1, in m: 0.5 m by 0.3 m.</summary>
    private const float HalfWidth = 0.25f;
    private const float HalfHeight = 0.15f;

    /// <summary>The entity of the window's pane, which also holds the window light.</summary>
    private const uint PaneEntity = 99;

    private static VulkanRenderer Renderer() =>
        Gpu.Headless(width: Width, height: Height, exposure: new FixedExposure(0), screenProbes: true);

    private static RenderInstance Slab(MeshId box, MaterialId material, Vector3 min, Vector3 max, uint entity) =>
        Gpu.Instance(
            mesh: box,
            material: material,
            position: (min + max) / 2,
            scale: max - min,
            chainDepth: TestChains.CamerasFrame,
            flags: RenderFlags.CastsShadow,
            entity: entity
        );

    /// <summary>What a test room holds besides its walls, its window opening and the glowing floor outside.</summary>
    private sealed record Room(
        bool WindowLight = true,
        bool Blocker = false,
        bool Neighbor = false,
        bool Lamp = false,
        bool Stripes = false,
        float WindowScale = 1
    );

    /// <summary>
    /// The scene of <paramref name="room"/>: the room's six walls with the window's opening in the +x wall, the pane in the
    /// opening, the glowing floor outside below the window, and the window light on the pane's entity when the room has
    /// one. A blocker is a black wall inside the room, a little in front of the window, that hides the window from the
    /// whole ceiling. A neighbor is a second closed room behind the room's -x wall, with no window. A room with a lamp has
    /// no glow outside: a rectangle lamp of the window's size lies on the floor below the window and shines up, so the
    /// direct pass lights the ceiling where the window's light would land. With stripes, the glow outside stands instead as a wall
    /// 40 m away, below the window's height, in stripes 20 m wide across z with dark stripes as wide between them, far
    /// enough that every point of the window sees it alike.
    /// </summary>
    private static RenderSnapshot Scene(VulkanRenderer renderer, Room room)
    {
        var parts = new Parts(renderer: renderer, windowScale: room.WindowScale);
        parts.AddRoom(glowOutside: !room.Lamp, stripes: room.Stripes);
        parts.AddPane(windowLight: room.WindowLight);
        if (room.Lamp)
            parts.AddLamp();
        if (room.Blocker)
            parts.AddBlocker();
        if (room.Neighbor)
            parts.AddNeighbor();
        return parts.Scene;
    }

    /// <summary>The scene of a test room as it grows, with the mesh, the materials and the next entity that its parts use.</summary>
    private sealed class Parts(VulkanRenderer renderer, float windowScale)
    {
        private readonly MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        private readonly MaterialId white = renderer.CreateMaterial(White);
        private readonly MaterialId black = renderer.CreateMaterial(Black);
        private readonly MaterialId glass = renderer.CreateMaterial(Glass);
        private readonly MaterialId glow = renderer.CreateMaterial(
            new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(OutsideGlow))
        );
        private uint entity = 1;

        public RenderSnapshot Scene { get; } = Gpu.DarkSnapshot();

        private static readonly Vector3 Outer0 = RoomLow - new Vector3(Wall),
            Outer1 = RoomHigh + new Vector3(Wall);

        // The half sides of the window, and its opening through the +x wall.
        private readonly float halfWidth = HalfWidth * windowScale,
            halfHeight = HalfHeight * windowScale;
        private static readonly float X0 = RoomHigh.X,
            X1 = RoomHigh.X + Wall;
        private float Z0 => WindowCenter.Z - halfWidth;
        private float Z1 => WindowCenter.Z + halfWidth;
        private float Y0 => WindowCenter.Y - halfHeight;
        private float Y1 => WindowCenter.Y + halfHeight;

        private void Add(MaterialId material, Vector3 min, Vector3 max) =>
            Scene.Instances.Add(Slab(box: box, material: material, min: min, max: max, entity: entity++));

        /// <summary>The room's walls, with the window's opening in the +x wall, and the glowing floor outside.</summary>
        public void AddRoom(bool glowOutside, bool stripes)
        {
            // The floor, the ceiling, and the -x, -z and +z walls.
            Add(white, Outer0, Outer1 with { Y = RoomLow.Y });
            Add(white, Outer0 with { Y = RoomHigh.Y }, Outer1);
            Add(white, Outer0, Outer1 with { X = RoomLow.X });
            Add(white, Outer0, Outer1 with { Z = RoomLow.Z });
            Add(white, Outer0 with { Z = RoomHigh.Z }, Outer1);
            // The +x wall in four pieces around the window's opening.
            Add(white, new(X0, Outer0.Y, Outer0.Z), new(X1, Outer1.Y, Z0));
            Add(white, new(X0, Outer0.Y, Z1), new(X1, Outer1.Y, Outer1.Z));
            Add(white, new(X0, Outer0.Y, Z0), new(X1, Y0, Z1));
            Add(white, new(X0, Y1, Z0), new(X1, Outer1.Y, Z1));
            // The glowing floor outside, 3 m below the window, whole or in stripes.
            if (glowOutside && !stripes)
                Add(glow, new(X1 + 0.5f, -3.1f, -15), new(X1 + 20, -3, 15));
            for (float z = -100; glowOutside && stripes && z < 100; z += 40)
                Add(glow, new(40, -60, z), new(41, 0, z + 20));
        }

        /// <summary>
        /// The pane: 2 cm of glass in the middle of the opening. With <paramref name="windowLight"/>, its entity carries the
        /// window, whose front faces the room (-x).
        /// </summary>
        public void AddPane(bool windowLight)
        {
            Scene.Instances.Add(
                Slab(
                    box: box,
                    material: glass,
                    min: new(PaneX - 0.01f, Y0, Z0),
                    max: new(PaneX + 0.01f, Y1, Z1),
                    entity: PaneEntity
                )
            );
            if (!windowLight)
                return;
            var facingMinusX = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -MathF.PI / 2);
            Scene.Lights.Add(
                new WindowRenderLight(
                    EntityIndex: PaneEntity,
                    EntityGeneration: 0,
                    Position: WindowCenter,
                    PreviousPosition: WindowCenter,
                    Rotation: facingMinusX,
                    PreviousRotation: facingMinusX,
                    Corner0: new(-halfWidth, -halfHeight, 0),
                    Corner1: new(halfWidth, -halfHeight, 0),
                    Corner2: new(halfWidth, halfHeight, 0),
                    Corner3: new(-halfWidth, halfHeight, 0),
                    ChainDepth: TestChains.CamerasFrame
                )
            );
        }

        /// <summary>A rectangle lamp of the window's size on the floor below the window, which shines up.</summary>
        public void AddLamp()
        {
            Vector3 place = new(RoomHigh.X - 0.5f, RoomLow.Y + 0.05f, WindowCenter.Z);
            var up = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2);
            Scene.Lights.Add(
                new RectRenderLight(
                    EntityIndex: 500,
                    EntityGeneration: 0,
                    Position: place,
                    PreviousPosition: place,
                    Rotation: up,
                    PreviousRotation: up,
                    Color: Vector3.One,
                    Power: 20,
                    Width: 2 * halfWidth,
                    Height: 2 * halfHeight,
                    CastsShadow: true,
                    ChainDepth: TestChains.CamerasFrame
                )
            );
        }

        /// <summary>A black wall from the floor to the ceiling, half a meter in front of the window and wider than it.</summary>
        public void AddBlocker() =>
            Add(black, new(X0 - 0.6f, RoomLow.Y, Z0 - 0.6f), new(X0 - 0.5f, RoomHigh.Y, Z1 + 0.6f));

        /// <summary>A second room from x -5 to the room's -x wall, which it shares.</summary>
        public void AddNeighbor()
        {
            Vector3 low = new(-5, RoomLow.Y, RoomLow.Z),
                high = new(Outer0.X, RoomHigh.Y, RoomHigh.Z);
            Add(white, new(low.X - Wall, Outer0.Y, Outer0.Z), new(high.X, low.Y, Outer1.Z));
            Add(white, new(low.X - Wall, high.Y, Outer0.Z), new(high.X, Outer1.Y, Outer1.Z));
            Add(white, new(low.X - Wall, Outer0.Y, Outer0.Z), new(low.X, Outer1.Y, Outer1.Z));
            Add(white, new(low.X, low.Y, Outer0.Z), new(high.X, high.Y, low.Z));
            Add(white, new(low.X, low.Y, high.Z), new(high.X, high.Y, Outer1.Z));
        }
    }

    /// <summary>
    /// Cuts the camera to <paramref name="position"/>, turned by <paramref name="yaw"/> degrees about +y from -z and
    /// pitched <paramref name="pitchUp"/> degrees up.
    /// </summary>
    private static void Look(RenderSnapshot scene, Vector3 position, float yaw, float pitchUp)
    {
        Quaternion rotation =
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * MathF.PI / 180)
            * Gpu.PitchDown(-pitchUp * MathF.PI / 180);
        scene.Camera.Position = position;
        scene.Camera.PreviousPosition = position;
        scene.Camera.Rotation = rotation;
        scene.Camera.PreviousRotation = rotation;
    }

    /// <summary>The camera in the room's -x half looks along +x and up at the ceiling, where the window's light lands.</summary>
    private static void LookAtTheCeiling(RenderSnapshot scene) =>
        Look(scene: scene, position: new(-1.5f, 0, -1), yaw: -90, pitchUp: 50);

    private static float[] Luminances(float[] rgba)
    {
        float[] luminances = new float[rgba.Length / 4];
        for (int pixel = 0; pixel < luminances.Length; pixel++)
            luminances[pixel] =
                0.2126f * rgba[4 * pixel] + 0.7152f * rgba[4 * pixel + 1] + 0.0722f * rgba[4 * pixel + 2];
        return luminances;
    }

    /// <summary>
    /// After <paramref name="settle"/> frames of <paramref name="scene"/>, the mean over <paramref name="pairs"/> pairs of
    /// following frames of the mean change of a pixel's luminance between the two frames, divided by the mean luminance of
    /// the image: 0 for an image that stays still.
    /// </summary>
    private static double ChangeBetweenFrames(VulkanRenderer renderer, RenderSnapshot scene, int settle, int pairs)
    {
        for (int frame = 0; frame < settle; frame++)
            renderer.Render(scene, 1f);
        renderer.Render(scene, 1f);
        float[] last = Luminances(renderer.ReadHdr());
        double change = 0,
            mean = 0;
        for (int pair = 0; pair < pairs; pair++)
        {
            renderer.Render(scene, 1f);
            float[] next = Luminances(renderer.ReadHdr());
            for (int pixel = 0; pixel < next.Length; pixel++)
            {
                change += Math.Abs(next[pixel] - last[pixel]);
                mean += next[pixel];
            }
            last = next;
        }
        return change / mean;
    }

    /// <summary>The mean luminance of the HDR image over <paramref name="frames"/> frames after <paramref name="settle"/>.</summary>
    private static double MeanLuminance(VulkanRenderer renderer, RenderSnapshot scene, int settle, int frames)
    {
        for (int frame = 0; frame < settle; frame++)
            renderer.Render(scene, 1f);
        double sum = 0;
        long count = 0;
        for (int frame = 0; frame < frames; frame++)
        {
            renderer.Render(scene, 1f);
            foreach (float luminance in Luminances(renderer.ReadHdr()))
                sum += luminance;
            count += Width * Height;
        }
        return sum / count;
    }

    /// <summary>
    /// The mean luminance of each block of <see cref="Block"/> × <see cref="Block"/> pixels of the HDR image, over
    /// <paramref name="frames"/> frames after <paramref name="settle"/>, row by row.
    /// </summary>
    private static double[] BlockMeans(VulkanRenderer renderer, RenderSnapshot scene, int settle, int frames)
    {
        for (int frame = 0; frame < settle; frame++)
            renderer.Render(scene, 1f);
        int across = Width / Block;
        double[] blocks = new double[across * (Height / Block)];
        for (int frame = 0; frame < frames; frame++)
        {
            renderer.Render(scene, 1f);
            float[] luminances = Luminances(renderer.ReadHdr());
            for (int y = 0; y < Height / Block * Block; y++)
            for (int x = 0; x < across * Block; x++)
                blocks[y / Block * across + x / Block] += luminances[y * Width + x] / (frames * Block * Block);
        }
        return blocks;
    }

    /// <summary>The side of a block of <see cref="BlockMeans"/>, in pixels.</summary>
    private const int Block = 20;

    private static T WithRenderer<T>(Func<VulkanRenderer, T> run)
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            return run(renderer);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A probe ray finds a small window by chance, so a ceiling that the window lights changed from frame to frame in
    /// blotches (issue #219): 4.5 times the change of the same ceiling under a lamp of the direct pass. The probes now
    /// gather the window's light from its map in every frame, so the ceiling changes about as little as under the lamp, whose
    /// image changes by the jitter of the frames and the noise of its bounce light alone.
    /// </summary>
    [Fact]
    public void TheLightThroughASmallWindowStaysAsStillAsTheLightOfALamp()
    {
        double window = WithRenderer(renderer =>
        {
            RenderSnapshot scene = Scene(renderer, new Room());
            LookAtTheCeiling(scene);
            return ChangeBetweenFrames(renderer: renderer, scene: scene, settle: 40, pairs: 10);
        });
        double lamp = WithRenderer(renderer =>
        {
            RenderSnapshot scene = Scene(renderer, new Room(WindowLight: false, Lamp: true));
            LookAtTheCeiling(scene);
            return ChangeBetweenFrames(renderer: renderer, scene: scene, settle: 40, pairs: 10);
        });
        lamp.Should().BeGreaterThan(0, "the frames' jitter moves the lamp's image a little");
        window.Should().BeLessThan(1.3 * lamp, "the probes gather the window's light in every frame, not by chance");
    }

    /// <summary>
    /// A probe ray that meets the pane from the room's side counts nothing, because the window light already holds the
    /// light from beyond the pane. Over many frames the room takes as much light through the window as it took when the
    /// probes' rays passed through the opening: a double count would give twice as much. The test compares the first
    /// bounce alone, with the cache off, because the cache's light of later bounces follows its own estimate on each path.
    /// </summary>
    [Fact]
    public void AWindowsLightIsCountedOnce()
    {
        double gathered = WithRenderer(renderer =>
        {
            renderer.ScreenProbeCacheBounces = false;
            RenderSnapshot scene = Scene(renderer, new Room());
            LookAtTheCeiling(scene);
            return MeanLuminance(renderer: renderer, scene: scene, settle: 40, frames: 120);
        });
        double traced = WithRenderer(renderer =>
        {
            renderer.ScreenProbeCacheBounces = false;
            RenderSnapshot scene = Scene(renderer, new Room(WindowLight: false));
            LookAtTheCeiling(scene);
            return MeanLuminance(renderer: renderer, scene: scene, settle: 40, frames: 120);
        });
        traced.Should().BeGreaterThan(0.01, "the light through the window reaches the ceiling");
        (gathered / traced)
            .Should()
            .BeInRange(0.9, 1.15, "the window light replaces the rays through the opening, and adds nothing to them");
    }

    /// <summary>
    /// A black wall stands a little inside the window and hides it from the whole ceiling. The probes' visibility rays to
    /// the window meet the wall, so the ceiling stays dark, as it would under the old path.
    /// </summary>
    [Fact]
    public void AnObjectBetweenTheWindowAndTheCeilingShadowsTheWindowsLight()
    {
        double open = WithRenderer(renderer =>
        {
            RenderSnapshot scene = Scene(renderer, new Room());
            LookAtTheCeiling(scene);
            return MeanLuminance(renderer: renderer, scene: scene, settle: 40, frames: 20);
        });
        double blocked = WithRenderer(renderer =>
        {
            RenderSnapshot scene = Scene(renderer, new Room(Blocker: true));
            LookAtTheCeiling(scene);
            return MeanLuminance(renderer: renderer, scene: scene, settle: 40, frames: 20);
        });
        open.Should().BeGreaterThan(0.01, "the light through the window reaches the ceiling");
        blocked.Should().BeLessThan(0.3 * open, "the black wall hides the window from the ceiling");
    }

    /// <summary>
    /// A second room behind the room's -x wall lies in front of the window's plane, but no line joins it to the window. It
    /// takes no light.
    /// </summary>
    [Fact]
    public void ARoomWithoutASightOfTheWindowTakesNoneOfItsLight()
    {
        double dark = WithRenderer(renderer =>
        {
            RenderSnapshot scene = Scene(renderer, new Room(Neighbor: true));
            // The camera stands in the second room and looks along +x at the shared wall and the ceiling.
            Look(scene: scene, position: new(-4, 0, -1), yaw: -90, pitchUp: 20);
            return MeanLuminance(renderer: renderer, scene: scene, settle: 40, frames: 5);
        });
        dark.Should().BeLessThan(1e-3, "no ray from the second room reaches the window or the glow");
    }

    /// <summary>
    /// Near a large window, a probe splits the window into patches far wider than a texel of its map. A patch that read the
    /// map at its center alone took one texel's light for its whole width. Where the outside had detail, the light of a
    /// surface beside the window then followed the texels under the patches' centers and mottled from probe to probe (issue
    /// #219, the exit cabin's panels beside its windows). A patch now reads the level of the map's mip chain whose texel
    /// covers as much solid angle as the patch. So under far stripes of glow, the ceiling's light keeps an even ratio to the
    /// light that the probes' rays through the opening find: the standard deviation of the ratio's logarithm over the
    /// ceiling's blocks was 0.10 with one texel per patch, and is 0.05 with the levels. The blocks are those of the upper
    /// 100 pixels, on the ceiling away from its corner with the window's wall, where the rays' light also passes the
    /// probes' spatial filter between the ceiling and the wall. The cache is off, so both sides give the first bounce alone.
    /// </summary>
    [Fact]
    public void BesideALargeWindowUnderStripesOfGlowTheCeilingTakesTheLightOfTheRaysThroughTheWindowEvenly()
    {
        double[] BlocksOf(bool windowLight) =>
            WithRenderer(renderer =>
            {
                renderer.ScreenProbeCacheBounces = false;
                RenderSnapshot scene = Scene(
                    renderer,
                    new Room(WindowLight: windowLight, Stripes: true, WindowScale: 5)
                );
                Look(scene: scene, position: new(0.2f, 0, -1), yaw: -90, pitchUp: 60);
                return BlockMeans(renderer: renderer, scene: scene, settle: 40, frames: 120);
            });
        double[] gathered = BlocksOf(windowLight: true);
        double[] traced = BlocksOf(windowLight: false);
        double[] logRatios =
        [
            .. Enumerable
                .Range(0, 100 / Block * (Width / Block))
                .Select(block => Math.Log(gathered[block] / traced[block])),
        ];
        double mean = logRatios.Average();
        double spread = Math.Sqrt(logRatios.Average(r => (r - mean) * (r - mean)));
        traced
            .Take(logRatios.Length)
            .Min()
            .Should()
            .BeGreaterThan(0.01, "the light through the window reaches the ceiling");
        spread.Should().BeLessThan(0.07, "each patch reads the mean of the map over its own solid angle");
    }
}
