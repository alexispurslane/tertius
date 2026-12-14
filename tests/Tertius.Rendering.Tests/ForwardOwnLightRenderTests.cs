using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Under the screen probes, glass, a hair fringe and a lit puff take their ambient light from their own place, as the
/// opaque surfaces do (issue #261), and the environment maps hold only the sky. Each test looks from the camera at the
/// origin through an opening into a room whose light differs from the light at the eye: a glowing room seen from the dark,
/// or a dark room seen from a bright yard. The forward surface stands deep in the room, where the light of the eye's place
/// does not reach it. With the light of the eye, which the environment map holds, it takes the wrong light in both cases.
/// The exposure is fixed at 0 stops. Each test reads the HDR image.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ForwardOwnLightRenderTests(ITestOutputHelper output)
{
    private const int Width = 320;
    private const int Height = 180;

    /// <summary>The inside of the room, in m: a cube of 2 m whose face toward the camera has the opening.</summary>
    private static readonly Vector3 RoomLow = new(-1, -1, -4.2f);

    private static readonly Vector3 RoomHigh = new(1, 1, -2.2f);

    /// <summary>The half side of the square opening in the room's face toward the camera, in m.</summary>
    private const float OpeningHalf = 0.25f;

    /// <summary>The thickness of each of the two layers of a wall, in m.</summary>
    private const float Layer = 0.1f;

    /// <summary>Where the forward surface stands: on the camera's axis, 0.3 m in front of the room's back wall.</summary>
    private static readonly Vector3 Spot = new(0, 0, -3.9f);

    /// <summary>The glow of the glowing room's inner faces, in W/(m² sr) per channel.</summary>
    private const float RoomGlow = 2;

    /// <summary>
    /// The share of the cosine-weighted hemisphere of a surface at <see cref="Spot"/> that faces the camera which the opening
    /// takes: its solid angle, 0.25 m² at 1.7 m, over π. The light of the room's place reaches the surface from the rest.
    /// </summary>
    private const float OpeningShare = 0.028f;

    /// <summary>The coverage of the fringe card's texels, below the cutoff of 0.5.</summary>
    private const float FringeAlpha = 0.4f;

    private static readonly Quaternion FacingTheCamera = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2);

    private static readonly Vector2 AtTheSpot = Gpu.Project(point: Spot, width: Width, height: Height);

    private static VulkanRenderer Renderer(
        int warmUpFrames = RendererOptions.DefaultWarmUpFrames,
        bool impostors = false
    ) =>
        Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            environmentMap: new SceneEnvironmentMap(FaceSize: 32, FacesPerFrame: 6),
            screenProbes: true,
            warmUpFrames: warmUpFrames,
            impostors: impostors
        );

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

    /// <summary>
    /// The room: walls of two layers, <paramref name="inner"/> inside and <paramref name="outer"/> outside, so that the
    /// glow of a glowing room's inner layer shows only through the opening. The face toward the camera is four slabs of
    /// each layer around the opening.
    /// </summary>
    private static void AddRoom(RenderSnapshot scene, MeshId box, MaterialId inner, MaterialId outer)
    {
        uint entity = 20;
        void Shell(float offset, MaterialId material)
        {
            Vector3 low = RoomLow - new Vector3(offset);
            Vector3 high = RoomHigh + new Vector3(offset);
            Vector3 lowOut = low - new Vector3(Layer);
            Vector3 highOut = high + new Vector3(Layer);
            void Wall(Vector3 min, Vector3 max) =>
                scene.Instances.Add(Slab(box: box, material: material, min: min, max: max, entity: entity++));
            Wall(lowOut, highOut with { X = low.X });
            Wall(lowOut with { X = high.X }, highOut);
            Wall(lowOut, highOut with { Y = low.Y });
            Wall(lowOut with { Y = high.Y }, highOut);
            Wall(lowOut, highOut with { Z = low.Z });
            // The face toward the camera, around the opening.
            float z0 = high.Z,
                z1 = highOut.Z;
            Wall(new(lowOut.X, lowOut.Y, z0), new(-OpeningHalf, highOut.Y, z1));
            Wall(new(OpeningHalf, lowOut.Y, z0), new(highOut.X, highOut.Y, z1));
            Wall(new(-OpeningHalf, lowOut.Y, z0), new(OpeningHalf, -OpeningHalf, z1));
            Wall(new(-OpeningHalf, OpeningHalf, z0), new(OpeningHalf, highOut.Y, z1));
        }
        Shell(0, inner);
        Shell(Layer, outer);
    }

    private static MaterialId Matte(VulkanRenderer renderer, float albedo, AlphaMode alpha = default) =>
        renderer.CreateMaterial(
            new MaterialDesc(BaseColor: new(x: albedo, y: albedo, z: albedo, w: 1), Roughness: 1, Reflectance: 0) with
            {
                Alpha = alpha,
            }
        );

    /// <summary>A white card of alpha <see cref="FringeAlpha"/> and the given albedo, whose texels all lie in the fringe.</summary>
    private static MaterialId FringeCard(VulkanRenderer renderer, float albedo) =>
        renderer.CreateMaterial(
            new MaterialDesc(
                BaseColor: new(x: albedo, y: albedo, z: albedo, w: FringeAlpha),
                Roughness: 1,
                Reflectance: 0
            ) with
            {
                Alpha = new FringedAlpha(0.5f),
            }
        );

    /// <summary>A clear pane of glass of reflectance 1: F0 = 0.16, opacity 0.</summary>
    private static MaterialId ClearGlass(VulkanRenderer renderer) =>
        renderer.CreateMaterial(
            new MaterialDesc(BaseColor: new(x: 1, y: 1, z: 1, w: 0), Roughness: 0.05f, Reflectance: 1) with
            {
                Alpha = new GlassAlpha(),
            }
        );

    private static RenderInstance Card(MeshId plane, MaterialId material, Quaternion rotation, float half = 0.2f) =>
        Gpu.Instance(
            mesh: plane,
            material: material,
            position: Spot,
            scale: new(half),
            rotation: rotation,
            radius: 1.5f * half,
            chainDepth: TestChains.CamerasFrame
        );

    private static RenderPuff Puff(int look) =>
        new()
        {
            Position = Spot,
            PreviousPosition = Spot,
            Age = 0f,
            Look = look,
        };

    private static void AddPuff(RenderSnapshot scene, PuffShading shading)
    {
        scene.PuffLooks.Add(
            new(Life: 2f, StartRadius: 0.15f, EndRadius: 0.15f, TemperatureRatio: 0.5f, Shading: shading)
        );
        scene.Puffs.Add(Puff(scene.PuffLooks.Count - 1));
    }

    /// <summary>A snapshot without the sun and without ambient light: the eye's place is dark.</summary>
    private static RenderSnapshot Dark()
    {
        RenderSnapshot snapshot = Gpu.Snapshot(Vector3.UnitY, starIrradiance: 0);
        snapshot.Ambient.Intensity = 0;
        return snapshot;
    }

    /// <summary>
    /// A snapshot whose eye stands in a bright yard: the sun stands high behind the room, so none of its light enters the
    /// opening, and a white floor that glows lies under the room and around the eye.
    /// </summary>
    private static RenderSnapshot BrightYard(VulkanRenderer renderer, MeshId box)
    {
        RenderSnapshot snapshot = Gpu.Snapshot(Vector3.Normalize(new(0.2f, 1, -0.6f)), starIrradiance: 3);
        MaterialId ground = renderer.CreateMaterial(
            new MaterialDesc(
                BaseColor: new(x: 0.8f, y: 0.8f, z: 0.8f, w: 1),
                Roughness: 1,
                Reflectance: 0,
                Emissive: new(1.5f)
            )
        );
        float y = RoomLow.Y - 2 * Layer;
        snapshot.Instances.Add(
            Slab(box: box, material: ground, min: new(-30, y - 0.2f, -30), max: new(30, y, 30), entity: 2)
        );
        return snapshot;
    }

    /// <summary>Renders <paramref name="scene"/> for <paramref name="frames"/> frames and gives the HDR pixel at the spot.</summary>
    private static Vector3 AtSpot(VulkanRenderer renderer, RenderSnapshot scene, int frames = 4)
    {
        for (int frame = 0; frame < frames; frame++)
        {
            scene.Time += FrameHistoryTesting.FilmStep;
            renderer.Render(scene, 1f);
        }
        float[] hdr = renderer.ReadHdr();
        int i = ((int)AtTheSpot.Y * Width + (int)AtTheSpot.X) * 4;
        return new(hdr[i], hdr[i + 1], hdr[i + 2]);
    }

    private static float Luminance(Vector3 c) => 0.2126f * c.X + 0.7152f * c.Y + 0.0722f * c.Z;

    /// <summary>
    /// The light that a fringe card of albedo <paramref name="albedo"/> at the spot sends toward the eye, from the pixel with
    /// the card and the pixel of what lies behind it: shown = a · L + (1 − a) · behind.
    /// </summary>
    private static float FringeLight(
        Func<VulkanRenderer, MeshId, RenderSnapshot> place,
        float albedo,
        bool glowing,
        Quaternion? rotation = null
    )
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1));
            RenderSnapshot Scene()
            {
                RenderSnapshot scene = place(renderer, box);
                MaterialId inner = glowing ? BrdfTesting.Glow(renderer, new(RoomGlow)) : Matte(renderer, 0.5f);
                AddRoom(scene: scene, box: box, inner: inner, outer: Matte(renderer, 0.8f));
                return scene;
            }
            Vector3 behind = AtSpot(renderer, Scene());
            RenderSnapshot withCard = Scene();
            withCard.Instances.Add(
                Card(plane: plane, material: FringeCard(renderer, albedo), rotation: rotation ?? FacingTheCamera)
            );
            Vector3 shown = AtSpot(renderer, withCard);
            return Luminance((shown - (1 - FringeAlpha) * behind) / FringeAlpha);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>The light that a lit puff of albedo <paramref name="albedo"/> at the spot adds to the pixel at its center.</summary>
    private static float PuffLight(Func<VulkanRenderer, MeshId, RenderSnapshot> place, float albedo, bool glowing)
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            RenderSnapshot Scene()
            {
                RenderSnapshot scene = place(renderer, box);
                MaterialId inner = glowing ? BrdfTesting.Glow(renderer, new(RoomGlow)) : Matte(renderer, 0.5f);
                AddRoom(scene: scene, box: box, inner: inner, outer: Matte(renderer, 0.8f));
                return scene;
            }
            Vector3 behind = AtSpot(renderer, Scene());
            RenderSnapshot withPuff = Scene();
            AddPuff(withPuff, PuffShading.Lit(new(albedo)));
            Vector3 shown = AtSpot(renderer, withPuff);
            // A glow puff of radiance 1 at the same place gives the share of its light that the sprite adds at the pixel.
            RenderSnapshot withUnitGlow = Scene();
            AddPuff(withUnitGlow, PuffShading.Glow(Vector3.One));
            Vector3 unit = AtSpot(renderer, withUnitGlow);
            return Luminance(shown - behind) / Luminance(unit - behind);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The camera looks from the dark into a room whose inner faces all glow <see cref="RoomGlow"/>. A matte fringe card
    /// of albedo 0.5 deep in the room takes the glow from every direction but the opening's, so it sends about
    /// 0.5 · RoomGlow, as an opaque surface there does. The environment map at the eye sees almost nothing but the dark.
    /// </summary>
    [Fact]
    public void AFringeInAGlowingRoomSeenFromTheDarkTakesTheRoomsGlow()
    {
        float light = FringeLight(place: (_, _) => Dark(), albedo: 0.5f, glowing: true);
        light
            .Should()
            .BeInRange(
                0.5f * RoomGlow * (1 - OpeningShare) * 0.9f,
                0.5f * RoomGlow * 1.1f,
                "the fringe takes the light of its own place, the room's glow, and not the dark at the eye"
            );
    }

    /// <summary>
    /// The camera stands in a bright yard and looks through the opening into a room of gray walls, into which no sunlight
    /// falls. The fringe card deep in the room takes about the light that the back wall behind it takes, which the probes
    /// give at the wall's own place. The environment map at the eye holds the yard's light, many times brighter.
    /// The card tilts 30° about X, as the clear pane does, so that its gloss reflects the room's ceiling and not the yard
    /// straight back through the opening, light that the matte wall does not reflect.
    /// </summary>
    [Fact]
    public void AFringeInADarkRoomSeenFromABrightYardStaysAsDarkAsTheWallBehindIt()
    {
        float wall = WallLight(BrightYard);
        float light = FringeLight(
            place: BrightYard,
            albedo: 0.5f,
            glowing: false,
            rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 6) * FacingTheCamera
        );
        light
            .Should()
            .BeLessThan(
                2 * wall + 0.002f,
                "the fringe takes the light of its own place, as the gray wall behind it does"
            );
    }

    /// <summary>The light of the room's inner back wall at the spot, without anything in front of it.</summary>
    private static float WallLight(Func<VulkanRenderer, MeshId, RenderSnapshot> place)
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            RenderSnapshot scene = place(renderer, box);
            AddRoom(scene: scene, box: box, inner: Matte(renderer, 0.5f), outer: Matte(renderer, 0.8f));
            return Luminance(AtSpot(renderer, scene));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A lit puff deep in the glowing room scatters the mean of the light around it, the glow from every direction but the
    /// opening's: about its albedo times <see cref="RoomGlow"/>. The environment map at the eye holds almost no light.
    /// </summary>
    [Fact]
    public void ALitPuffInAGlowingRoomSeenFromTheDarkTakesTheRoomsGlow()
    {
        float light = PuffLight((_, _) => Dark(), albedo: 0.5f, glowing: true);
        light
            .Should()
            .BeInRange(
                0.5f * RoomGlow * 0.9f,
                0.5f * RoomGlow * 1.05f,
                "the puff scatters the light around its own place, the room's glow, and not the dark at the eye"
            );
    }

    /// <summary>A lit puff deep in the dark room takes about the light that the gray wall behind it takes.</summary>
    [Fact]
    public void ALitPuffInADarkRoomSeenFromABrightYardStaysAsDarkAsTheWallBehindIt()
    {
        float wall = WallLight(BrightYard);
        float light = PuffLight(BrightYard, albedo: 0.5f, glowing: false);
        light
            .Should()
            .BeLessThan(
                2 * wall + 0.002f,
                "the puff takes the light of its own place, as the gray wall behind it does"
            );
    }

    /// <summary>
    /// A clear pane of glass deep in the glowing room, turned 45° about the vertical, reflects a side wall's glow and lets
    /// through the glow of the back wall. Clear glass lets through what it does not reflect, so in a room that glows the
    /// same everywhere it shows the glow itself: R + T · L = W · L + (1 − W) · L = L. With the environment map at the dark
    /// eye, the reflection's share W of about 0.17 at 45° goes missing.
    /// </summary>
    [Fact]
    public void ClearGlassInAGlowingRoomSeenFromTheDarkShowsTheRoomsGlowInFull()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1));
            RenderSnapshot scene = Dark();
            AddRoom(
                scene: scene,
                box: box,
                inner: BrdfTesting.Glow(renderer, new(RoomGlow)),
                outer: Matte(renderer, 0.8f)
            );
            scene.Instances.Add(
                Card(
                    plane: plane,
                    material: ClearGlass(renderer),
                    rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 4) * FacingTheCamera
                )
            );
            float shown = Luminance(AtSpot(renderer, scene));
            shown
                .Should()
                .BeInRange(
                    RoomGlow * 0.96f,
                    RoomGlow * 1.04f,
                    "the pane reflects the glow of the side wall at its own place, and lets the rest of the back wall's through"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The pane of <see cref="ClearGlassInAGlowingRoomSeenFromTheDarkShowsTheRoomsGlowInFull"/> traces one of each cell's
    /// rays per frame and keeps the others from the last frame. On its first frame in view it has no last frame, so it
    /// traces them all and already shows the glow in full. The renderer draws no warm-up frames, so the first render is the
    /// pane's first frame. Over the next frames it keeps the glow while it reuses the rays
    /// that it kept.
    /// </summary>
    [Fact]
    public void ClearGlassInAGlowingRoomShowsTheGlowFromItsFirstFrameAndKeepsIt()
    {
        VulkanRenderer renderer = Renderer(warmUpFrames: 0);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1));
            RenderSnapshot scene = Dark();
            AddRoom(
                scene: scene,
                box: box,
                inner: BrdfTesting.Glow(renderer, new(RoomGlow)),
                outer: Matte(renderer, 0.8f)
            );
            scene.Instances.Add(
                Card(
                    plane: plane,
                    material: ClearGlass(renderer),
                    rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 4) * FacingTheCamera
                )
            );
            float first = Luminance(AtSpot(renderer: renderer, scene: scene, frames: 1));
            float later = Luminance(AtSpot(renderer: renderer, scene: scene, frames: 9));
            first.Should().BeInRange(RoomGlow * 0.96f, RoomGlow * 1.04f, "a pane new to the view traces all its rays");
            later.Should().BeInRange(RoomGlow * 0.96f, RoomGlow * 1.04f, "the rays that the pane keeps hold the glow");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A white fringe card stands in the glowing room, and a pane stands in the dark behind the room. The frame's objects
    /// go from the farthest to the nearest, so the pane comes before the card. The pane then leaves the scene, so the card
    /// takes the pane's slot. The card's first frame without the pane shows the same light as the frame before: it keeps
    /// its own rays, not the pane's dark ones.
    /// </summary>
    [Fact]
    public void AFringeKeepsItsOwnRaysWhenAnObjectBeforeItLeaves()
    {
        VulkanRenderer renderer = Renderer(warmUpFrames: 0);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1));
            RenderSnapshot scene = Dark();
            AddRoom(
                scene: scene,
                box: box,
                inner: BrdfTesting.Glow(renderer, new(RoomGlow)),
                outer: Matte(renderer, 0.8f)
            );
            RenderInstance pane = Gpu.Instance(
                mesh: plane,
                material: ClearGlass(renderer),
                position: new(0, 0, -6),
                scale: new(0.2f),
                rotation: FacingTheCamera,
                radius: 0.3f,
                chainDepth: TestChains.CamerasFrame,
                entity: 70
            );
            scene.Instances.Add(pane);
            RenderInstance card = Card(plane: plane, material: FringeCard(renderer, 1), rotation: FacingTheCamera);
            card.EntityIndex = 71;
            scene.Instances.Add(card);
            float before = Luminance(AtSpot(renderer: renderer, scene: scene, frames: 8));
            scene.Instances.Remove(pane);

            float after = Luminance(AtSpot(renderer: renderer, scene: scene, frames: 1));

            after
                .Should()
                .BeInRange(before * 0.96f, before * 1.04f, "the card reads the rays that it kept, by its entity");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A white fringe card stands in the glowing room, whose glow then halves. Only the glow lights the scene, so the card's
    /// pixel halves too once every kept ray of the card holds the new glow. It does so by the fourth frame after the change.
    /// </summary>
    [Fact]
    public void AFringeShowsAChangeOfTheRoomsGlowInFullByTheFourthFrame()
    {
        VulkanRenderer renderer = Renderer(warmUpFrames: 0);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1));
            RenderSnapshot scene = Dark();
            MaterialId bright = BrdfTesting.Glow(renderer, new(RoomGlow));
            MaterialId dim = BrdfTesting.Glow(renderer, new(RoomGlow / 2));
            AddRoom(scene: scene, box: box, inner: bright, outer: Matte(renderer, 0.8f));
            scene.Instances.Add(Card(plane: plane, material: FringeCard(renderer, 1), rotation: FacingTheCamera));
            float before = Luminance(AtSpot(renderer: renderer, scene: scene, frames: 8));
            for (int i = 0; i < scene.Instances.Count; i++)
                if (scene.Instances[i].Material == bright)
                    scene.Instances[i] = scene.Instances[i] with { Material = dim };

            float fourth = Luminance(AtSpot(renderer: renderer, scene: scene, frames: 4));

            fourth.Should().BeInRange(before * 0.48f, before * 0.52f, "each frame traces one of a cell's four rays");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A white fringe card stands in the glowing room and then leaves it. Over the frames without it, no object draws
    /// forward and the room's glow halves. The card's first frame back shows the halved glow in full: it keeps no rays
    /// from before it left, because the frame before its return traced none (review of issue #375).
    /// </summary>
    [Fact]
    public void AFringeThatReturnsAfterFramesWithoutForwardObjectsKeepsNoRaysFromBeforeThem()
    {
        VulkanRenderer renderer = Renderer(warmUpFrames: 0);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1));
            RenderSnapshot scene = Dark();
            MaterialId bright = BrdfTesting.Glow(renderer, new(RoomGlow));
            MaterialId dim = BrdfTesting.Glow(renderer, new(RoomGlow / 2));
            AddRoom(scene: scene, box: box, inner: bright, outer: Matte(renderer, 0.8f));
            RenderInstance card = Card(plane: plane, material: FringeCard(renderer, 1), rotation: FacingTheCamera);
            scene.Instances.Add(card);
            float before = Luminance(AtSpot(renderer: renderer, scene: scene, frames: 8));
            scene.Instances.Remove(card);
            for (int i = 0; i < scene.Instances.Count; i++)
                if (scene.Instances[i].Material == bright)
                    scene.Instances[i] = scene.Instances[i] with { Material = dim };
            AtSpot(renderer: renderer, scene: scene, frames: 4);
            scene.Instances.Add(card);

            float back = Luminance(AtSpot(renderer: renderer, scene: scene, frames: 1));

            back.Should().BeInRange(before * 0.48f, before * 0.52f, "the returning card traces all its rays");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A matte ball is captured as an impostor in the glowing room. Several frames pass with no forward objects and no
    /// captures while the room's glow halves, and then the ball turns past the recapture rule. Its recapture takes the
    /// halved glow in full: it keeps no rays from the earlier capture, because the frames between traced none (review of
    /// issue #375).
    /// </summary>
    [Fact]
    public void AnImpostorRecapturedAfterFramesWithoutForwardObjectsKeepsNoRaysFromBeforeThem()
    {
        VulkanRenderer renderer = Renderer(warmUpFrames: 0, impostors: true);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId ball = renderer.CreateMesh(Primitives.Sphere(PropRadius, 48, 24));
            RenderSnapshot scene = Dark();
            MaterialId bright = BrdfTesting.Glow(renderer, new(RoomGlow));
            MaterialId dim = BrdfTesting.Glow(renderer, new(RoomGlow / 2));
            AddRoom(scene: scene, box: box, inner: bright, outer: Matte(renderer, 0.8f));
            PinToGeometry(scene);
            int ballIndex = scene.Instances.Count;
            scene.Instances.Add(BallInstance(ball: ball, material: Matte(renderer, 0.5f), impostor: true));
            // Frame 0 captures the ball; frame 1 draws the capture with no forward objects.
            float before = SpotMean3x3(renderer: renderer, scene: scene, frames: 2);
            renderer.LastFrameStats.Impostors.Should().Be(1);
            for (int i = 0; i < ballIndex; i++)
                if (scene.Instances[i].Material == bright)
                    scene.Instances[i] = scene.Instances[i] with { Material = dim };
            // Four frames without forward objects or captures while the glow is halved.
            SpotMean3x3(renderer: renderer, scene: scene, frames: 4);
            // Turn the ball past the recapture rule: one frame recaptures it, the next draws the recapture.
            scene.Instances[ballIndex] = scene.Instances[ballIndex] with
            {
                Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2),
            };
            float after = SpotMean3x3(renderer: renderer, scene: scene, frames: 2);

            after.Should().BeInRange(before * 0.45f, before * 0.55f, "the recapture traces all its rays");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A clear pane of glass in a gray room whose two side walls glow, turned 45° about y so that it reflects the glowing
    /// wall at +x. The camera then hands off into a frame whose axes turn a quarter about y (#241). The world keeps its
    /// look, but each of the pane's cells now points along another direction of the world: the cell toward the glowing
    /// wall pointed at the gray back wall before. The pane's first frame after the hand-off shows the same light as the
    /// frame before it.
    /// </summary>
    [Fact]
    public void ClearGlassKeepsItsReflectionAcrossAHandOffIntoTurnedAxes()
    {
        VulkanRenderer renderer = Renderer(warmUpFrames: 0);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1));
            RenderSnapshot scene = Dark();
            AddRoom(scene: scene, box: box, inner: Matte(renderer, 0.5f), outer: Matte(renderer, 0.8f));
            MaterialId glow = BrdfTesting.Glow(renderer, new(RoomGlow));
            const float Skin = 0.02f;
            scene.Instances.Add(
                Slab(box: box, material: glow, min: RoomLow, max: RoomHigh with { X = RoomLow.X + Skin }, entity: 60)
            );
            scene.Instances.Add(
                Slab(box: box, material: glow, min: RoomLow with { X = RoomHigh.X - Skin }, max: RoomHigh, entity: 61)
            );
            scene.Instances.Add(
                Card(
                    plane: plane,
                    material: ClearGlass(renderer),
                    rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 4) * FacingTheCamera
                )
            );
            TestChains.Of(scene, (1, Quaternion.Identity));
            float before = Luminance(AtSpot(renderer: renderer, scene: scene, frames: 8));
            var quarter = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);
            TestChains.Of(scene, (2, Quaternion.Identity), (1, quarter));
            TestChains.TurnTheView(scene, quarter);

            float after = Luminance(AtSpot(renderer: renderer, scene: scene, frames: 1));

            after
                .Should()
                .BeInRange(
                    before * 0.96f,
                    before * 1.04f,
                    "a turn of the axes leaves no kept ray in its cell's direction"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A clear pane of glass deep in the dark room, tilted 30° toward the floor, reflects the room's dark floor and lets
    /// through the gray back wall. Its pixel shows little more than the wall alone. With the environment map at the eye, it
    /// reflects the bright yard.
    /// </summary>
    [Fact]
    public void ClearGlassInADarkRoomSeenFromABrightYardReflectsTheDarkRoom()
    {
        float wall = WallLight(BrightYard);
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1));
            RenderSnapshot scene = BrightYard(renderer, box);
            AddRoom(scene: scene, box: box, inner: Matte(renderer, 0.5f), outer: Matte(renderer, 0.8f));
            scene.Instances.Add(
                Card(
                    plane: plane,
                    material: ClearGlass(renderer),
                    rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 6) * FacingTheCamera
                )
            );
            float shown = Luminance(AtSpot(renderer, scene));
            shown
                .Should()
                .BeLessThan(
                    1.5f * wall + 0.002f,
                    "the pane reflects the dark room at its own place, and not the bright yard at the eye"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>The radius of the prop at the spot, in m: about 20 px tall on the 180 px output, so it becomes an impostor.</summary>
    private const float PropRadius = 0.25f;

    private static void PinToGeometry(RenderSnapshot scene)
    {
        for (int i = 0; i < scene.Instances.Count; i++)
        {
            RenderInstance geometry = scene.Instances[i];
            geometry.Flags |= RenderFlags.NoImpostor;
            scene.Instances[i] = geometry;
        }
    }

    private static RenderInstance BallInstance(MeshId ball, MaterialId material, bool impostor) =>
        Gpu.Instance(
            mesh: ball,
            material: material,
            position: Spot,
            scale: Vector3.One,
            chainDepth: TestChains.CamerasFrame,
            flags: impostor ? RenderFlags.None : RenderFlags.NoImpostor,
            entity: 3
        );

    private static float SpotMean3x3(VulkanRenderer renderer, RenderSnapshot scene, int frames)
    {
        for (int frame = 0; frame < frames; frame++)
        {
            scene.Time += FrameHistoryTesting.FilmStep;
            renderer.Render(scene, 1f);
        }
        float[] hdr = renderer.ReadHdr();
        float sum = 0;
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
        {
            int i = (((int)AtTheSpot.Y + dy) * Width + (int)AtTheSpot.X + dx) * 4;
            sum += Luminance(new(hdr[i], hdr[i + 1], hdr[i + 2]));
        }
        return sum / 9;
    }

    /// <summary>
    /// The light that a matte ball of albedo 0.5 at the spot sends toward the eye, the mean luminance of the 3 × 3 pixels
    /// at its center after 8 frames, and the number of impostors of the last frame. With <paramref name="impostor"/> the
    /// ball may become an impostor, and without it the ball keeps <see cref="RenderFlags.NoImpostor"/> and draws as
    /// geometry, which the probes light from its own place.
    /// </summary>
    private static (float Light, int Impostors) PropLight(
        Func<VulkanRenderer, MeshId, RenderSnapshot> place,
        bool glowing,
        bool impostor
    )
    {
        VulkanRenderer renderer = Renderer(impostors: true);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId ball = renderer.CreateMesh(Primitives.Sphere(PropRadius, 48, 24));
            RenderSnapshot scene = place(renderer, box);
            MaterialId inner = glowing ? BrdfTesting.Glow(renderer, new(RoomGlow)) : Matte(renderer, 0.5f);
            AddRoom(scene: scene, box: box, inner: inner, outer: Matte(renderer, 0.8f));
            // The room and the yard stay geometry, so that only the ball differs between the two runs.
            PinToGeometry(scene);
            scene.Instances.Add(BallInstance(ball: ball, material: Matte(renderer, 0.5f), impostor: impostor));
            float light = SpotMean3x3(renderer: renderer, scene: scene, frames: 8);
            return (light, renderer.LastFrameStats.Impostors);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The camera stands in the bright yard (black sky, glowing floor) and looks into the dark room, where a matte ball
    /// stands deep inside: far enough that it becomes an impostor. Its capture bakes the light of its own place, as the same
    /// ball drawn as geometry shows it: within one stop of it, plus 0.002 for the dark. With the sky-only environment map
    /// (NoForwardLight), the impostor bakes the black sky (about 1e-9) instead of the room's bounce (issue #375).
    /// </summary>
    [Fact]
    public void AnImpostorInADarkRoomSeenFromABrightYardShowsTheLightOfItsGeometry()
    {
        (float geometry, int none) = PropLight(place: BrightYard, glowing: false, impostor: false);
        (float shown, int impostors) = PropLight(place: BrightYard, glowing: false, impostor: true);
        output.WriteLine($"dark room from the yard: impostor {shown:G4}, geometry {geometry:G4}");
        none.Should().Be(0);
        impostors.Should().Be(1, "the ball is about 20 px tall");
        shown
            .Should()
            .BeInRange(
                0.5f * geometry - 0.002f,
                2 * geometry + 0.002f,
                "the capture takes the light of the ball's own place, as the geometry does ({0} against {1})",
                shown,
                geometry
            );
    }

    /// <summary>
    /// The camera looks from the dark into the glowing room. The impostor of the ball deep inside shows the room's glow,
    /// within 0.75× to 1.33× of the same ball drawn as geometry, and not the dark at the eye.
    /// </summary>
    [Fact]
    public void AnImpostorInAGlowingRoomSeenFromTheDarkShowsTheLightOfItsGeometry()
    {
        (float geometry, int none) = PropLight(place: (_, _) => Dark(), glowing: true, impostor: false);
        (float shown, int impostors) = PropLight(place: (_, _) => Dark(), glowing: true, impostor: true);
        output.WriteLine($"glowing room from the dark: impostor {shown:G4}, geometry {geometry:G4}");
        none.Should().Be(0);
        impostors.Should().Be(1, "the ball is about 20 px tall");
        shown
            .Should()
            .BeInRange(
                0.75f * geometry,
                1.33f * geometry,
                "the capture takes the room's glow at the ball's own place, as the geometry does ({0} against {1})",
                shown,
                geometry
            );
    }

    /// <summary>
    /// Under the screen probes, nothing reads nearby geometry from the environment map, so the map draws only the sky:
    /// a white wall that the sun lights in front of the eye does not show in the map's face toward it, and every texel of
    /// that face marks the open sky. Without the probes the face shows the wall.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnderTheProbesAFaceOfTheMapShowsTheSkyWhereAWallStands(bool screenProbes)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            environmentMap: new SceneEnvironmentMap(FaceSize: EnvironmentScenes.FaceSize, FacesPerFrame: 6),
            screenProbes: screenProbes
        );
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            RenderSnapshot scene = Gpu.Snapshot(Vector3.UnitZ, starIrradiance: 3);
            scene.Instances.Add(
                Slab(box: box, material: Matte(renderer, 0.8f), min: new(-5, -5, -3.2f), max: new(5, 5, -3), entity: 3)
            );
            EnvironmentScenes.Still(renderer, scene, time: 0);
            Half[] face = EnvironmentScenes.Face(renderer, CubeFace.NegativeZ);
            Vector4 center = EnvironmentScenes.Texel(
                face: face,
                size: EnvironmentScenes.FaceSize,
                x: EnvironmentScenes.FaceSize / 2,
                y: EnvironmentScenes.FaceSize / 2
            );
            if (screenProbes)
                center.W.Should().Be(1, "under the probes the map holds only the sky, which marks the open sky");
            else
                center.W.Should().Be(0, "without the probes the map shows the wall, which marks no open sky");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A wide clear pane, 2.4 m by 1.4 m, stands 0.5 m before the eye in the dark, and a glowing box stands just behind the
    /// eye, as the player's body stands in the orbit cabin (#383). Each point of the pane reflects what lies along its own
    /// reflected ray: the camera at the eye's mirror image behind the pane, with the pane gone, sees it, and the pane shows
    /// F times that light. At the pane's middle the reflected ray meets the box. 0.24 m to the side it passes the box and
    /// meets the dark. The box's middle sees the box along that ray's direction too, 0.26 m from the box's edge, so a pane
    /// that reflects what its middle sees shows the glow there as well.
    /// </summary>
    [Fact]
    public void AWidePaneReflectsAtEachPointWhatTheEyesMirrorImageSeesThere()
    {
        const float paneDepth = 0.5f;
        const float glow = 4;
        // Schlick's F of the clear glass (F0 = 0.16) at both points: 26° from the normal at most, where F < 0.1601.
        const float reflected = 0.16f;
        Vector3 middle = new(0, 0, -paneDepth);
        Vector3 aside = new(0.24f, 0, -paneDepth);
        var mirrorEye = new Vector3(0, 0, -2 * paneDepth);
        var facingBack = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI);
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1));
            MaterialId glowing = BrdfTesting.Glow(renderer, new(glow));
            RenderSnapshot Scene(Vector3 eye, bool withPane)
            {
                RenderSnapshot scene = Dark();
                scene.Instances.Add(
                    Slab(
                        box: box,
                        material: glowing,
                        min: new Vector3(-0.35f, -1.2f, 0.05f) - eye,
                        max: new Vector3(0.35f, 0.25f, 0.55f) - eye,
                        entity: 3
                    )
                );
                if (withPane)
                    scene.Instances.Add(
                        Gpu.Instance(
                            mesh: plane,
                            material: ClearGlass(renderer),
                            position: middle - eye,
                            scale: new(1.2f, 1, 0.7f),
                            rotation: FacingTheCamera,
                            radius: 1.4f,
                            chainDepth: TestChains.CamerasFrame,
                            entity: 4
                        )
                    );
                return scene;
            }
            float[] Render(RenderSnapshot scene)
            {
                for (int frame = 0; frame < 4; frame++)
                {
                    scene.Time += FrameHistoryTesting.FilmStep;
                    renderer.Render(scene, 1f);
                }
                return renderer.ReadHdr();
            }
            float At(float[] hdr, Vector2 pixel)
            {
                int i = ((int)pixel.Y * Width + (int)pixel.X) * 4;
                return Luminance(new(hdr[i], hdr[i + 1], hdr[i + 2]));
            }
            float[] pane = Render(Scene(eye: Vector3.Zero, withPane: true));
            RenderSnapshot mirror = Scene(eye: mirrorEye, withPane: false);
            mirror.Camera.Rotation = mirror.Camera.PreviousRotation = facingBack;
            float[] reference = Render(mirror);
            Vector2 Seen(Vector3 point) => Gpu.Project(point: point, width: Width, height: Height);
            Vector2 Mirrored(Vector3 point) =>
                Gpu.Project(point: point - mirrorEye, cameraRotation: facingBack, width: Width, height: Height);

            float atMiddle = At(pane, Seen(middle)),
                middleReference = At(reference, Mirrored(middle));
            float atAside = At(pane, Seen(aside)),
                asideReference = At(reference, Mirrored(aside));
            middleReference
                .Should()
                .BeApproximately(glow, 0.1f * glow, "the mirror image sees the box past the pane's middle");
            asideReference.Should().BeLessThan(0.05f * glow, "the mirror image sees the dark beside the box");
            atMiddle
                .Should()
                .BeApproximately(
                    reflected * middleReference,
                    0.2f * reflected * middleReference,
                    "the pane's middle reflects the box, as the mirror image sees it"
                );
            atAside
                .Should()
                .BeApproximately(
                    reflected * asideReference,
                    0.2f * reflected * glow,
                    "0.24 m to the side the pane reflects the dark that the mirror image sees there, not the box that its middle sees"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A pane slanted 40° from the view reflects a glowing box 0.6 m before its middle, which the box in the axes of a
    /// mesh that holds the slant would hold: the shuttle's panes are such meshes (#383). The pane reflects the glow
    /// whether its instance or its mesh holds the slant.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASlantedPaneReflectsWhatLiesBeforeItWhetherItsMeshOrItsInstanceHoldsTheSlant(bool meshHoldsTheSlant)
    {
        const float glow = 4;
        Vector3 middle = new(0, 0, -1.5f);
        var slant = Quaternion.Concatenate(FacingTheCamera, Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.7f));
        var normal = Vector3.Transform(Vector3.UnitY, slant);
        var toMiddle = Vector3.Normalize(middle);
        Vector3 reflected = toMiddle - 2 * Vector3.Dot(toMiddle, normal) * normal;
        Vector3 glowing = middle + 0.6f * reflected;
        float cos = -Vector3.Dot(toMiddle, normal);
        float fresnel = 0.16f + 0.84f * MathF.Pow(1 - cos, 5);
        var scale = new Vector3(0.6f, 1, 0.6f);
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshData plane = Primitives.Plane(1);
            MeshId pane = renderer.CreateMesh(
                meshHoldsTheSlant
                    ? plane with
                    {
                        Vertices =
                        [
                            .. plane.Vertices.Select(v =>
                                v with
                                {
                                    Position = Vector3.Transform(v.Position * scale, slant),
                                    Normal = Vector3.Transform(v.Normal, slant),
                                    Tangent = new(
                                        Vector3.Transform(new Vector3(v.Tangent.X, v.Tangent.Y, v.Tangent.Z), slant),
                                        v.Tangent.W
                                    ),
                                }
                            ),
                        ],
                    }
                    : plane
            );
            RenderSnapshot scene = Dark();
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: BrdfTesting.Glow(renderer, new(glow)),
                    min: glowing - new Vector3(0.25f, 0.5f, 0.25f),
                    max: glowing + new Vector3(0.25f, 0.5f, 0.25f),
                    entity: 3
                )
            );
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: pane,
                    material: ClearGlass(renderer),
                    position: middle,
                    scale: meshHoldsTheSlant ? Vector3.One : scale,
                    rotation: meshHoldsTheSlant ? Quaternion.Identity : slant,
                    radius: 1,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 4
                )
            );
            for (int frame = 0; frame < 4; frame++)
            {
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
            }
            float[] hdr = renderer.ReadHdr();
            Vector2 pixel = Gpu.Project(point: middle, width: Width, height: Height);
            int i = ((int)pixel.Y * Width + (int)pixel.X) * 4;
            float atMiddle = Luminance(new(hdr[i], hdr[i + 1], hdr[i + 2]));

            atMiddle
                .Should()
                .BeApproximately(
                    fresnel * glow,
                    0.2f * fresnel * glow,
                    "the pane's middle reflects the glowing box before it, which its reflected ray meets after 0.35 m"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A wide translucent pane with a reflection lattice still reads its diffuse light from its middle probe's spherical
    /// harmonics, even though the lattice's own probes skip harmonics (#383). With reflectance 0 and opacity 0.5, the pane
    /// sends only diffuse light from a glowing wall that lights its front hemisphere.
    /// </summary>
    [Fact]
    public void ATranslucentWidePaneWithALatticeKeepsDiffuseLightFromItsMiddleProbe()
    {
        const float glow = 4;
        const float opacity = 0.5f;
        var middle = new Vector3(0, 0, -0.5f);
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1));
            MaterialId translucent = renderer.CreateMaterial(
                new MaterialDesc(BaseColor: new(x: 1, y: 1, z: 1, w: opacity), Roughness: 0.05f, Reflectance: 0) with
                {
                    Alpha = new GlassAlpha(),
                }
            );
            RenderSnapshot scene = Dark();
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: BrdfTesting.Glow(renderer, new(glow)),
                    min: new(-4, -4, 0.8f),
                    max: new(4, 4, 1.0f),
                    entity: 3
                )
            );
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: plane,
                    material: translucent,
                    position: middle,
                    scale: new(1.2f, 1, 0.7f),
                    rotation: FacingTheCamera,
                    radius: 1.4f,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 4
                )
            );
            for (int frame = 0; frame < 4; frame++)
            {
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
            }
            float[] hdr = renderer.ReadHdr();
            Vector2 pixel = Gpu.Project(point: middle, width: Width, height: Height);
            int i = ((int)pixel.Y * Width + (int)pixel.X) * 4;
            float atMiddle = Luminance(new(hdr[i], hdr[i + 1], hdr[i + 2]));

            atMiddle
                .Should()
                .BeGreaterThan(
                    0.3f * opacity * glow,
                    "the translucent wide pane reads diffuse light from its middle probe's harmonics"
                );
            atMiddle.Should().BeLessThan(1.1f * opacity * glow, "diffuse scatter cannot exceed the glowing hemisphere");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// When an outer probe of a wide pane's lattice lies inside an opaque solid frame, its rays meet back faces and
    /// <c>ownValidity</c> drops its weight so the exposed glass beside the frame still reflects the lit room instead of
    /// blending in dark light from the embedded probe (#383).
    /// </summary>
    [Fact]
    public void AWidePaneIgnoresALatticeProbeEmbeddedInAnOpaqueFrame()
    {
        const float glow = 4;
        const float reflected = 0.16f;
        var paneCenter = new Vector3(-0.75f, 0, -0.5f);
        // The 8-wide lattice puts probe 6 at x = 0.00 m and probe 7 at x = +0.30 m; x = +0.15 m sits halfway between them
        // on the exposed glass just clear of the dark frame box [0.18, 0.60] that encloses probe 7.
        var nearFrame = new Vector3(0.15f, 0, -0.5f);
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1));
            RenderSnapshot scene = Dark();
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: BrdfTesting.Glow(renderer, new(glow)),
                    min: new(-6, -4, 1.0f),
                    max: new(6, 4, 1.2f),
                    entity: 3
                )
            );
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: Matte(renderer, 0),
                    min: new(0.18f, -1.0f, -0.8f),
                    max: new(0.60f, 1.0f, -0.2f),
                    entity: 5
                )
            );
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: plane,
                    material: ClearGlass(renderer),
                    position: paneCenter,
                    scale: new(1.2f, 1, 0.7f),
                    rotation: FacingTheCamera,
                    radius: 1.4f,
                    chainDepth: TestChains.CamerasFrame,
                    entity: 4
                )
            );
            for (int frame = 0; frame < 4; frame++)
            {
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
            }
            float[] hdr = renderer.ReadHdr();
            Vector2 pixel = Gpu.Project(point: nearFrame, width: Width, height: Height);
            int i = ((int)pixel.Y * Width + (int)pixel.X) * 4;
            float atNearFrame = Luminance(new(hdr[i], hdr[i + 1], hdr[i + 2]));

            atNearFrame
                .Should()
                .BeApproximately(
                    reflected * glow,
                    0.2f * reflected * glow,
                    "exposed glass beside the frame drops the embedded probe's weight and keeps the room's full reflection"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
