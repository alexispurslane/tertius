using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The screen probes of issue #223 (<see cref="RendererOptions.ScreenProbes"/>): probes on the visible surfaces gather the
/// light of hardware rays, and each hit is lit as the direct pass lights a pixel. The camera stands at the origin.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ScreenProbeRenderTests
{
    private const int Width = 320;
    private const int Height = 180;

    private static readonly MaterialDesc White = new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0);
    private static readonly MaterialDesc Black = new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0);

    private static VulkanRenderer Renderer(bool screenProbes) =>
        Gpu.Headless(width: Width, height: Height, exposure: new FixedExposure(0), screenProbes: screenProbes);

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

    private static float Luminance(float[] rgba, int at) =>
        0.2126f * rgba[at] + 0.7152f * rgba[at + 1] + 0.0722f * rgba[at + 2];

    /// <summary>
    /// The camera stands inside a closed box of walls 10 cm thick on a white floor, under the star and the ambient sky.
    /// No light reaches the inside: the probes' rays meet only the box's dark inner faces, so the inside stays dark where
    /// the closed forms of the environment light it.
    /// </summary>
    [Fact]
    public void TheInsideOfAClosedBoxOnALitFloorStaysDark()
    {
        float lit = MeanLuminanceInsideTheBox(screenProbes: false);
        float probed = MeanLuminanceInsideTheBox(screenProbes: true);
        lit.Should().BeGreaterThan(0.05f, "the ambient light of the closed forms reaches the box's inner faces");
        probed.Should().BeLessThan(0.01f * lit, "no ray from inside the closed box reaches a lit surface or the sky");
    }

    private static float MeanLuminanceInsideTheBox(bool screenProbes)
    {
        VulkanRenderer renderer = Renderer(screenProbes);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            RenderSnapshot scene = Gpu.Snapshot(Vector3.Normalize(new(0.3f, 1, 0.2f)));
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: white,
                    min: new(-20, BoxLow.Y - BoxWall - 0.2f, -20),
                    max: new(20, BoxLow.Y - BoxWall, 20),
                    entity: 1
                )
            );
            AddClosedBox(scene: scene, box: box, material: white);
            return MeanLuminance(renderer, scene);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A furnace: the camera stands inside a closed box whose inner faces all glow with one radiance L, and no light. Every
    /// ray meets a face that sends L, so every surface takes the irradiance π L, and a face of albedo ρ shows L (1 + ρ): its
    /// glow and the diffuse light ρ L. The ratio of the faces of albedo 0.5 to the faces of albedo 0 is 1.5, which holds the
    /// scale of the whole chain from the cells' solid angle to the composite.
    /// </summary>
    [Fact]
    public void InsideAGlowingClosedBoxEverySurfaceTakesTheGlowAsItsDiffuseLight()
    {
        float black = MeanLuminanceInsideAGlowingBox(albedo: 0);
        float gray = MeanLuminanceInsideAGlowingBox(albedo: 0.5f);
        black.Should().BeGreaterThan(0.05f, "the faces glow");
        (gray / black)
            .Should()
            .BeApproximately(1.5f, 0.03f, "a face of albedo 0.5 adds half of the glow that reaches it");
    }

    private static float MeanLuminanceInsideAGlowingBox(float albedo)
    {
        VulkanRenderer renderer = Renderer(screenProbes: true);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId glow = renderer.CreateMaterial(
                new(
                    BaseColor: new(x: albedo, y: albedo, z: albedo, w: 1),
                    Roughness: 1,
                    Reflectance: 0,
                    Emissive: new(0.5f, 0.5f, 0.5f)
                )
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            AddClosedBox(scene: scene, box: box, material: glow);
            return MeanLuminance(renderer, scene);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The camera stands inside the closed box of <see cref="TheInsideOfAClosedBoxOnALitFloorStaysDark"/> and looks 20° down
    /// at its floor, a mirror. Most of the mirror's rays meet the box's far wall on the screen, and a hit carries the light
    /// that leaves the wall's pixel. Under the probes that is the probes' light, as the composite gives the wall itself, so
    /// the reflected walls stay as dark as the walls. The closed forms of the environment light the walls and their
    /// reflection without the probes.
    /// </summary>
    [Fact]
    public void InsideAClosedBoxAMirrorFloorShowsTheWallsAsDarkAsTheProbesLightThem()
    {
        float lit = MeanLuminanceOverAMirrorFloor(screenProbes: false, pitch: -20);
        float probed = MeanLuminanceOverAMirrorFloor(screenProbes: true, pitch: -20);
        lit.Should().BeGreaterThan(0.02f, "the closed forms light the walls and their reflection without the probes");
        probed
            .Should()
            .BeLessThan(0.05f * lit, "a reflected wall takes the probes' light, which no ray brings into the box");
    }

    /// <summary>
    /// The camera inside the closed box looks straight down at the mirror floor, so every ray of the mirror leaves the
    /// screen toward the ceiling behind the camera. A miss reads the environment, which holds the light at the eye, and
    /// takes the probes' share of it at the floor, as the composite's broad reflection does: the probes see no light where
    /// the environment sees the sky, so the share is near 0.
    /// </summary>
    [Fact]
    public void InsideAClosedBoxAMirrorFloorWhoseRaysLeaveTheScreenTakesTheProbesShareOfTheEnvironment()
    {
        float lit = MeanLuminanceOverAMirrorFloor(screenProbes: false, pitch: -90);
        float probed = MeanLuminanceOverAMirrorFloor(screenProbes: true, pitch: -90);
        lit.Should().BeGreaterThan(0.02f, "a miss reads the environment's light without the probes");
        probed
            .Should()
            .BeLessThan(0.05f * lit, "a miss takes the probes' share of the environment's light at the floor");
    }

    /// <summary>
    /// The mean luminance of the image of the closed box with a mirror floor, under the screen tracer, with the camera
    /// turned <paramref name="pitch"/> degrees about the x axis, negative down.
    /// </summary>
    private static float MeanLuminanceOverAMirrorFloor(bool screenProbes, float pitch)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: screenProbes
        );
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            MaterialId mirror = renderer.CreateMaterial(
                new(BaseColor: Vector4.One, Roughness: 0, Model: new StandardShading(Metallic: 1))
            );
            RenderSnapshot scene = Gpu.Snapshot(Vector3.Normalize(new(0.3f, 1, 0.2f)));
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch * MathF.PI / 180);
            scene.Camera.Rotation = turn;
            scene.Camera.PreviousRotation = turn;
            AddClosedBox(scene: scene, box: box, material: white, floor: mirror);
            for (int frame = 0; frame < 5; frame++)
                renderer.Render(scene, 1f);
            return MeanLuminance(renderer, scene);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A furnace with a mirror floor: the camera stands inside a closed box whose walls of albedo 0.5 glow with one
    /// radiance L, looks 20° down, and the floor is a mirror without glow. A wall shows L (1 + 0.5) under the probes: its
    /// glow and the probes' diffuse light (<see cref="InsideAGlowingClosedBoxEverySurfaceTakesTheGlowAsItsDiffuseLight"/>).
    /// The mirror's ray that meets the far wall carries the light that leaves the wall's pixel, so the reflection shows
    /// the wall as bright as the wall itself. A hit that read no probe light would show the glow alone, L, two thirds of it.
    /// </summary>
    [Fact]
    public void InsideAGlowingClosedBoxAMirrorFloorShowsTheFarWallAsBrightAsTheWallItself()
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: true
        );
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId glow = renderer.CreateMaterial(
                new(
                    BaseColor: new(x: 0.5f, y: 0.5f, z: 0.5f, w: 1),
                    Roughness: 1,
                    Reflectance: 0,
                    Emissive: new(0.5f, 0.5f, 0.5f)
                )
            );
            MaterialId mirror = renderer.CreateMaterial(
                new(BaseColor: Vector4.One, Roughness: 0, Model: new StandardShading(Metallic: 1))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -20 * MathF.PI / 180);
            scene.Camera.Rotation = turn;
            scene.Camera.PreviousRotation = turn;
            AddClosedBox(scene: scene, box: box, material: glow, floor: mirror);
            for (int frame = 0; frame < 8; frame++)
                renderer.Render(scene, 1f);
            float[] hdr = renderer.ReadHdr();
            // A point on the far wall, half a meter above the floor, and its mirror image half a meter below the floor.
            float wall = MeanLuminanceAround(hdr, turn, new(0, BoxLow.Y + 0.5f, BoxLow.Z));
            float reflection = MeanLuminanceAround(hdr, turn, new(0, BoxLow.Y - 0.5f, BoxLow.Z));
            wall.Should().BeGreaterThan(0.05f, "the walls glow");
            (reflection / wall)
                .Should()
                .BeInRange(0.9f, 1.1f, "the hit carries the wall's glow and its diffuse light from the probes");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A mirror floor under the open sky of the hemisphere, seen straight down: every ray of the mirror leaves the screen
    /// toward the sky. The scene has no star, so the sky alone lights the mirror: a star's highlight would outshine the
    /// sky's reflection. The probes on the floor see the same sky as the environment, so their share is near 1 and a
    /// miss keeps the environment's reflection whole, as it does without the probes. A miss that read no probe share
    /// would be black.
    /// </summary>
    [Fact]
    public void UnderAnOpenSkyAMirrorFloorWhoseRaysLeaveTheScreenKeepsTheEnvironmentsReflection()
    {
        float lit = MirrorUnderTheSkyLuminance(screenProbes: false);
        float probed = MirrorUnderTheSkyLuminance(screenProbes: true);
        lit.Should().BeGreaterThan(0.02f, "the mirror reflects the sky");
        (probed / lit).Should().BeInRange(0.8f, 1.05f, "the probes see the sky that the environment holds");
    }

    private static float MirrorUnderTheSkyLuminance(bool screenProbes)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: screenProbes
        );
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId mirror = renderer.CreateMaterial(
                new(BaseColor: Vector4.One, Roughness: 0, Model: new StandardShading(Metallic: 1))
            );
            RenderSnapshot scene = Gpu.Snapshot(Vector3.Normalize(new(0.3f, 1, 0.2f)));
            scene.Lights.Clear();
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2);
            scene.Camera.Rotation = turn;
            scene.Camera.PreviousRotation = turn;
            scene.Instances.Add(
                Slab(box: box, material: mirror, min: new(-20, -1.2f, -20), max: new(20, -1, 20), entity: 1)
            );
            for (int frame = 0; frame < 5; frame++)
                renderer.Render(scene, 1f);
            return MeanLuminance(renderer, scene);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The mean luminance of the 5 × 5 pixels of <paramref name="hdr"/> around the pixel where the camera at the origin,
    /// turned by <paramref name="turn"/>, sees the point <paramref name="world"/>.
    /// </summary>
    private static float MeanLuminanceAround(float[] hdr, Quaternion turn, Vector3 world)
    {
        var view = Vector3.Transform(world, Quaternion.Inverse(turn));
        float scale = MathF.Tan(Gpu.Fov / 2);
        float aspect = (float)Width / Height;
        int column = (int)((1 + view.X / -view.Z / (scale * aspect)) / 2 * Width);
        int row = (int)((1 - view.Y / -view.Z / scale) / 2 * Height);
        double sum = 0;
        for (int y = row - 2; y <= row + 2; y++)
        for (int x = column - 2; x <= column + 2; x++)
            sum += Luminance(hdr, (y * Width + x) * 4);
        return (float)(sum / 25);
    }

    /// <summary>The inner corners of the closed box around the camera, in m, and the thickness of its walls.</summary>
    private static readonly Vector3 BoxLow = new(-1, -1, -2),
        BoxHigh = new(1, 1, 0.5f);

    private const float BoxWall = 0.1f;

    /// <summary>
    /// The six walls of the closed box of <paramref name="material"/> around the camera, with a floor of
    /// <paramref name="floor"/> when it is given.
    /// </summary>
    private static void AddClosedBox(RenderSnapshot scene, MeshId box, MaterialId material, MaterialId? floor = null)
    {
        Vector3 inner0 = BoxLow,
            inner1 = BoxHigh;
        Vector3 outer0 = inner0 - new Vector3(BoxWall),
            outer1 = inner1 + new Vector3(BoxWall);
        uint entity = 10;
        void Wall(Vector3 min, Vector3 max, MaterialId? own = null) =>
            scene.Instances.Add(Slab(box: box, material: own ?? material, min: min, max: max, entity: entity++));
        Wall(outer0, outer1 with { X = inner0.X });
        Wall(outer0 with { X = inner1.X }, outer1);
        Wall(outer0, outer1 with { Y = inner0.Y }, floor);
        Wall(outer0 with { Y = inner1.Y }, outer1);
        Wall(outer0, outer1 with { Z = inner0.Z });
        Wall(outer0 with { Z = inner1.Z }, outer1);
    }

    /// <summary>The mean luminance of the HDR image after three frames of <paramref name="scene"/>.</summary>
    private static float MeanLuminance(VulkanRenderer renderer, RenderSnapshot scene)
    {
        for (int frame = 0; frame < 3; frame++)
            renderer.Render(scene, 1f);
        float[] hdr = renderer.ReadHdr();
        double sum = 0;
        for (int at = 0; at < hdr.Length; at += 4)
            sum += Luminance(hdr, at);
        return (float)(sum / (hdr.Length / 4));
    }

    /// <summary>
    /// A white wall 4 m ahead faces the camera and the star behind it, over a black floor. The rays of the floor's probes
    /// that meet the wall carry the light that the direct pass gives the wall's pixels: the hit is lit as a pixel is. A
    /// cell holds the mean of its rays, so a cell on the wall's edge holds less, and no cell holds more.
    /// </summary>
    [Fact]
    public void ARayThatHitsALitWallCarriesTheLightThatTheDirectPassGivesTheWall()
    {
        VulkanRenderer renderer = Renderer(screenProbes: true);
        try
        {
            renderer.ScreenProbeFilterPasses = 0;
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            MaterialId black = renderer.CreateMaterial(Black);
            RenderSnapshot scene = Gpu.Snapshot(Vector3.Normalize(new(0, 0.3f, 1)));
            scene.Ambient = default;
            Quaternion camera = Gpu.PitchDown(15 * MathF.PI / 180);
            scene.Camera.Rotation = camera;
            scene.Camera.PreviousRotation = camera;
            scene.Instances.Add(
                Slab(box: box, material: black, min: new(-200, -1.2f, -4), max: new(200, -1, 1), entity: 1)
            );
            scene.Instances.Add(
                Slab(box: box, material: white, min: new(-200, -1.2f, -4.2f), max: new(200, 200, -4), entity: 2)
            );
            for (int frame = 0; frame < 3; frame++)
                renderer.Render(scene, 1f);

            float[] direct = renderer.ReadDirectDiffuse();
            Vector2 pixel = Gpu.Project(point: new(0, 0.5f, -4), cameraRotation: camera, width: Width, height: Height);
            int wallAt = 4 * ((int)pixel.Y * Width + (int)pixel.X);
            float wall = Luminance(direct, wallAt);
            wall.Should().BeGreaterThan(0.05f, "the star lights the wall's pixel");

            (float[] records, float[] cells) = renderer.ReadScreenProbes();
            var hits = new List<float>();
            for (int probe = 0; probe < records.Length / 8; probe++)
            {
                bool onTheFloor = records[8 * probe + 3] > 0 && records[8 * probe + 5] > 0.99f;
                if (!onTheFloor)
                    continue;
                for (int cell = 0; cell < 64; cell++)
                {
                    float light = Luminance(cells, 4 * (64 * probe + cell));
                    if (light > 0.05f * wall)
                        hits.Add(light / wall);
                }
            }
            hits.Count(ratio => Math.Abs(ratio - 1) <= 0.02f)
                .Should()
                .BeGreaterThan(
                    200,
                    "many of the floor probes' cells see only the wall, and a hit is lit as a pixel is"
                );
            hits.Should()
                .AllSatisfy(ratio => ratio.Should().BeLessThan(1.02f, "no ray carries more than the wall's light"));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>The hemisphere ambient light of the open-floor tests: a red sky over a blue ground, without the map.</summary>
    private static readonly AmbientLight RedSkyBlueGround = new()
    {
        SkyColor = new(0.6f, 0.05f, 0.05f),
        GroundColor = new(0.05f, 0.05f, 0.6f),
        Intensity = 1f,
    };

    /// <summary>
    /// A white floor 40 m wide lies 1.1 m below the camera, open above, under only the hemisphere ambient light, without
    /// the map. Every ray of a floor probe leaves the ray scene, so it reads the distant environment in its direction, and
    /// the hemisphere is that environment (issue #229). So the probes give the floor the sky's light, as the closed form of
    /// the hemisphere does when the probes are off.
    /// </summary>
    [Fact]
    public void UnderTheHemisphereAloneAnOpenFloorTakesTheSkysLightThroughTheProbes()
    {
        Vector3 closed = OpenFloorColor(HemisphereUp.Along(Vector3.UnitY), screenProbes: false);
        Vector3 probed = OpenFloorColor(HemisphereUp.Along(Vector3.UnitY), screenProbes: true);
        closed.X.Should().BeGreaterThan(5 * closed.Z, "the closed form gives an up-facing floor the red sky");
        ExpectChannelsNear(probed, closed, "the probes' rays read the hemisphere where they leave the ray scene");
    }

    /// <summary>
    /// The same open floor, but its instance's hemisphere has its up straight down, so the floor faces the ground color.
    /// A ray that leaves the ray scene reads the hemisphere by the up of the probe's own instance, as the closed form
    /// reads it by the pixel's instance, so the probes give the floor the blue ground's light.
    /// </summary>
    [Fact]
    public void AnOpenFloorWhoseHemisphereUpPointsDownTakesTheGroundsLightThroughTheProbes()
    {
        Vector3 closed = OpenFloorColor(HemisphereUp.Along(-Vector3.UnitY), screenProbes: false);
        Vector3 probed = OpenFloorColor(HemisphereUp.Along(-Vector3.UnitY), screenProbes: true);
        closed.Z.Should().BeGreaterThan(5 * closed.X, "the closed form gives the floor the blue ground");
        ExpectChannelsNear(probed, closed, "the probes read the hemisphere by the up of the floor's own instance");
    }

    /// <summary>
    /// The open floor's hemisphere leads up away from a point 100 m below it, as a planet's does. The probes read the up
    /// at the probe's point, away from that point, so they give the floor the red sky, as the closed form does.
    /// </summary>
    [Fact]
    public void AnOpenFloorWhoseHemisphereLeadsAwayFromAPointBelowItTakesTheSkysLightThroughTheProbes()
    {
        var awayFromBelow = HemisphereUp.AwayFrom(new(0, -100, 0));
        Vector3 closed = OpenFloorColor(awayFromBelow, screenProbes: false);
        Vector3 probed = OpenFloorColor(awayFromBelow, screenProbes: true);
        closed.X.Should().BeGreaterThan(5 * closed.Z, "the closed form gives the floor the red sky");
        ExpectChannelsNear(probed, closed, "the probes read the up away from the hemisphere's point");
    }

    /// <summary>
    /// Two open floors meet under the camera: the left one's hemisphere has its up straight down, and the right one's
    /// straight up. The left one is the first instance of the ray scene. Each probe reads the hemisphere of the instance
    /// that it stands on, so the left floor takes the blue ground and the right floor the red sky, as in the closed form.
    /// The outer thirds of the image lie beyond the reach of the probes' spatial filter from the seam.
    /// </summary>
    [Fact]
    public void TwoFloorsSideBySideTakeEachTheHemisphereOfItsOwnInstanceThroughTheProbes()
    {
        (Vector3 Left, Vector3 Right) closed = TwoFloorColors(screenProbes: false);
        (Vector3 Left, Vector3 Right) probed = TwoFloorColors(screenProbes: true);
        closed.Left.Z.Should().BeGreaterThan(5 * closed.Left.X, "the closed form gives the left floor the blue ground");
        closed.Right.X.Should().BeGreaterThan(5 * closed.Right.Z, "the closed form gives the right floor the red sky");
        ExpectChannelsNear(probed.Left, closed.Left, "the left floor's probes read the left floor's hemisphere");
        ExpectChannelsNear(probed.Right, closed.Right, "the right floor's probes read the right floor's hemisphere");
    }

    private static (Vector3 Left, Vector3 Right) TwoFloorColors(bool screenProbes)
    {
        VulkanRenderer renderer = Renderer(screenProbes);
        try
        {
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Ambient = RedSkyBlueGround;
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            scene.Instances.Add(
                OpenFloor(box: box, white: white, hemisphere: HemisphereUp.Along(-Vector3.UnitY), minX: -20, maxX: 0)
            );
            scene.Instances.Add(
                OpenFloor(box: box, white: white, hemisphere: HemisphereUp.Along(Vector3.UnitY), minX: 0, maxX: 20)
            );
            Render(renderer, scene);
            return (
                MeanBottomColor(renderer, fromX: 0, toX: Width / 3),
                MeanBottomColor(renderer, fromX: 2 * Width / 3, toX: Width)
            );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A white floor under a painted butterscotch sky and the environment map, with no hemisphere and no light that reaches
    /// the floor. The map holds the ray scene's surfaces and, where none lies, the sky, so the sky is the only part of the
    /// map beyond the ray scene. A probe ray that leaves the ray scene reads it, and the probes give the floor the light
    /// that the map's closed form gives it when the probes are off.
    /// </summary>
    [Fact]
    public void UnderAPaintedSkyAndTheMapAnOpenFloorTakesTheSkysLightThroughTheProbes()
    {
        Vector3 closed = SkyLitFloorColor(screenProbes: false, map: true, ambient: default);
        Vector3 probed = SkyLitFloorColor(screenProbes: true, map: true, ambient: default);
        closed.X.Should().BeGreaterThan(0.05f, "the map's closed form gives the floor the sky");
        ExpectChannelsNear(probed, closed, "the probes' rays read the sky where they leave the ray scene");
    }

    /// <summary>
    /// The same floor under the painted sky and the red-and-blue hemisphere, without the map. The hemisphere then stands
    /// for the whole distant environment, the sky's light included, as in the closed form, which reads the hemisphere
    /// alone. So a probe ray that leaves the ray scene reads the hemisphere and not the painted sky too, and the probes
    /// give the floor the closed form's light.
    /// </summary>
    [Fact]
    public void WithoutTheMapAnOpenFloorUnderAPaintedSkyTakesTheHemisphereAloneThroughTheProbes()
    {
        Vector3 closed = SkyLitFloorColor(screenProbes: false, map: false, ambient: RedSkyBlueGround);
        Vector3 probed = SkyLitFloorColor(screenProbes: true, map: false, ambient: RedSkyBlueGround);
        closed.X.Should().BeGreaterThan(5 * closed.Z, "the closed form gives the floor the red sky of the hemisphere");
        ExpectChannelsNear(
            probed,
            closed,
            "without the map, a ray that leaves the ray scene reads the hemisphere alone"
        );
    }

    private static void ExpectChannelsNear(Vector3 actual, Vector3 expected, string because)
    {
        for (int channel = 0; channel < 3; channel++)
            actual[channel]
                .Should()
                .BeApproximately(
                    expected[channel],
                    0.1f * expected[channel] + 0.002f,
                    $"{because}: {actual} against {expected}"
                );
    }

    /// <summary>
    /// A white open floor 40 m deep and 0.2 m thick, from <paramref name="minX"/> to <paramref name="maxX"/> m across, with
    /// its top 1.1 m below the camera.
    /// </summary>
    private static RenderInstance OpenFloor(
        MeshId box,
        MaterialId white,
        HemisphereUp hemisphere,
        float minX = -20,
        float maxX = 20
    ) =>
        RenderInstance.Create(
            mesh: box,
            material: white,
            position: new((minX + maxX) / 2, -1.2f, -10),
            rotation: Quaternion.Identity,
            scale: new(maxX - minX, 0.2f, 40),
            boundingRadius: 0,
            hemisphere: hemisphere,
            chainDepth: TestChains.CamerasFrame,
            flags: RenderFlags.CastsShadow | RenderFlags.Visible,
            entityIndex: minX < 0 ? 1u : 2u,
            part: 0
        );

    private static Vector3 OpenFloorColor(HemisphereUp hemisphere, bool screenProbes)
    {
        VulkanRenderer renderer = Renderer(screenProbes);
        try
        {
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Ambient = RedSkyBlueGround;
            scene.Instances.Add(
                OpenFloor(
                    box: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                    white: renderer.CreateMaterial(White),
                    hemisphere: hemisphere
                )
            );
            Render(renderer, scene);
            return MeanBottomColor(renderer);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The open floor under a painted butterscotch sky and <paramref name="ambient"/>, with the environment map when
    /// <paramref name="map"/>.
    /// </summary>
    private static Vector3 SkyLitFloorColor(bool screenProbes, bool map, AmbientLight ambient)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            environmentMap: map ? SceneEnvironmentMap.Default with { FaceSize = 32 } : null,
            screenProbes: screenProbes
        );
        try
        {
            // The sun stands high, so that the sky is painted, but sends almost nothing.
            RenderSnapshot scene = Gpu.Snapshot(Vector3.Normalize(new(0.3f, 1, 0.2f)), starIrradiance: 1e-6f);
            scene.Ambient = ambient;
            var medium = new PlanetMedium(
                Radius: 3_389_500,
                SurfaceDensity: 0.02f,
                ScaleHeight: 11_100,
                Drag: 2,
                SkyRadiance: new(0.6f, 0.4f, 0.25f)
            );
            var center = new Vector3(0, -((float)medium.Radius + 1.1f), 0);
            scene.Atmosphere = new(Center: center, PreviousCenter: center, Medium: medium, Sun: 0);
            scene.Instances.Add(
                OpenFloor(
                    box: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                    white: renderer.CreateMaterial(White),
                    hemisphere: HemisphereUp.Along(Vector3.UnitY)
                )
            );
            Render(renderer, scene);
            return MeanBottomColor(renderer);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>Three frames of <paramref name="scene"/>.</summary>
    private static void Render(VulkanRenderer renderer, RenderSnapshot scene)
    {
        for (int frame = 0; frame < 3; frame++)
            renderer.Render(scene, 1f);
    }

    /// <summary>
    /// The mean HDR color of the bottom quarter of the last frame, all floor, in the columns from <paramref name="fromX"/>
    /// up to <paramref name="toX"/>.
    /// </summary>
    private static Vector3 MeanBottomColor(VulkanRenderer renderer, int fromX = 0, int toX = Width)
    {
        float[] hdr = renderer.ReadHdr();
        Vector3 sum = Vector3.Zero;
        int count = 0;
        for (int y = 3 * Height / 4; y < Height; y++)
        for (int x = fromX; x < toX; x++)
        {
            int at = 4 * (y * Width + x);
            sum += new Vector3(hdr[at], hdr[at + 1], hdr[at + 2]);
            count++;
        }
        return sum / count;
    }

    /// <summary>
    /// A cabin lamp under a white roof, over a black floor, with no other light: a black panel 1.2 m square and 0.1 m
    /// thick against the roof, which glows with the face radiance of the rectangle light on its lower face, and holds that
    /// light. The light shines down, so the roof lies behind it, and the black floor sends nothing back. An entity sends
    /// its power once, through its light, so a probe ray that meets the panel's glowing side counts no glow, and the roof
    /// beside the panel stays as dark as the roof away from it. This is the walk slice's test of the ceiling panels
    /// (issue #229), without the Earth's light through the cabin's windows, whose blotches of white cloud and blue sea hide
    /// a warm ring in the cabin's picture.
    /// </summary>
    [Fact]
    public void ACeilingPanelThatHoldsItsLightSendsNoGlowToTheRoofBesideIt()
    {
        VulkanRenderer renderer = Renderer(screenProbes: true);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            const float power = 60,
                side = 1.2f;
            float faceRadiance = (float)(LightUnits.RectIntensity(power) / (side * side));
            MaterialId glow = renderer.CreateMaterial(
                new(
                    BaseColor: Vector4.UnitW,
                    Roughness: 1,
                    Reflectance: 0,
                    Emissive: new(faceRadiance, faceRadiance, faceRadiance)
                )
            );
            var panelCenter = new Vector3(0, 1.95f, -3);
            RenderSnapshot scene = Gpu.DarkSnapshot();
            Quaternion camera = Gpu.PitchDown(-35 * MathF.PI / 180);
            scene.Camera.Rotation = camera;
            scene.Camera.PreviousRotation = camera;
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: renderer.CreateMaterial(White),
                    min: new(-20, 2, -20),
                    max: new(20, 2.2f, 20),
                    entity: 1
                )
            );
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: renderer.CreateMaterial(Black),
                    min: new(-20, -1.9f, -20),
                    max: new(20, -1.7f, 20),
                    entity: 2
                )
            );
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: glow,
                    min: panelCenter - new Vector3(side / 2, 0.05f, side / 2),
                    max: panelCenter + new Vector3(side / 2, 0.05f, side / 2),
                    entity: Gpu.LampEntity
                )
            );
            Vector3 lightAt = panelCenter - new Vector3(0, 0.05f, 0);
            var down = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2);
            scene.Lights.Add(
                new RectRenderLight(
                    EntityIndex: Gpu.LampEntity,
                    EntityGeneration: 0,
                    Position: lightAt,
                    PreviousPosition: lightAt,
                    Rotation: down,
                    PreviousRotation: down,
                    Color: Vector3.One,
                    Power: power,
                    Width: side,
                    Height: side,
                    CastsShadow: false,
                    ChainDepth: TestChains.CamerasFrame
                )
            );
            for (int frame = 0; frame < 3; frame++)
                renderer.Render(scene, 1f);
            float[] hdr = renderer.ReadHdr();

            float MeanAround(Vector3 point)
            {
                Vector2 pixel = Gpu.Project(point: point, cameraRotation: camera, width: Width, height: Height);
                float sum = 0;
                for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                    sum += Luminance(hdr, 4 * (((int)pixel.Y + dy) * Width + (int)pixel.X + dx));
                return sum / 25;
            }

            float panel = MeanAround(panelCenter - new Vector3(0, 0.05f, 0));
            float beside = MeanAround(panelCenter + new Vector3(side / 2 + 0.25f, 0.05f, 0));
            float away = MeanAround(panelCenter + new Vector3(-side / 2 - 1.8f, 0.05f, 0));
            panel.Should().BeGreaterThan(1, "the camera sees the panel's glowing lower face");
            (beside - away)
                .Should()
                .BeLessThan(1e-4f * panel, "the panel holds its light, so its glowing sides send the roof nothing");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
