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

    /// <summary>The inner corners of the closed box around the camera, in m, and the thickness of its walls.</summary>
    private static readonly Vector3 BoxLow = new(-1, -1, -2),
        BoxHigh = new(1, 1, 0.5f);

    private const float BoxWall = 0.1f;

    /// <summary>The six walls of the closed box of <paramref name="material"/> around the camera.</summary>
    private static void AddClosedBox(RenderSnapshot scene, MeshId box, MaterialId material)
    {
        Vector3 inner0 = BoxLow,
            inner1 = BoxHigh;
        Vector3 outer0 = inner0 - new Vector3(BoxWall),
            outer1 = inner1 + new Vector3(BoxWall);
        uint entity = 10;
        void Wall(Vector3 min, Vector3 max) =>
            scene.Instances.Add(Slab(box: box, material: material, min: min, max: max, entity: entity++));
        Wall(outer0, outer1 with { X = inner0.X });
        Wall(outer0 with { X = inner1.X }, outer1);
        Wall(outer0, outer1 with { Y = inner0.Y });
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
        Vector3 closed = OpenFloorColor(up: Vector3.UnitY, screenProbes: false);
        Vector3 probed = OpenFloorColor(up: Vector3.UnitY, screenProbes: true);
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
        Vector3 closed = OpenFloorColor(up: -Vector3.UnitY, screenProbes: false);
        Vector3 probed = OpenFloorColor(up: -Vector3.UnitY, screenProbes: true);
        closed.Z.Should().BeGreaterThan(5 * closed.X, "the closed form gives the floor the blue ground");
        ExpectChannelsNear(probed, closed, "the probes read the hemisphere by the up of the floor's own instance");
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
        Vector3 closed = SkyLitFloorColor(screenProbes: false);
        Vector3 probed = SkyLitFloorColor(screenProbes: true);
        closed.X.Should().BeGreaterThan(0.05f, "the map's closed form gives the floor the sky");
        ExpectChannelsNear(probed, closed, "the probes' rays read the sky where they leave the ray scene");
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

    /// <summary>The white open floor, 40 m wide and 0.2 m thick, with its top 1.1 m below the camera.</summary>
    private static RenderInstance OpenFloor(MeshId box, MaterialId white, HemisphereUp hemisphere) =>
        RenderInstance.Create(
            mesh: box,
            material: white,
            position: new(0, -1.2f, -10),
            rotation: Quaternion.Identity,
            scale: new(40, 0.2f, 40),
            boundingRadius: 0,
            hemisphere: hemisphere,
            chainDepth: TestChains.CamerasFrame,
            flags: RenderFlags.CastsShadow | RenderFlags.Visible,
            entityIndex: 1,
            part: 0
        );

    private static Vector3 OpenFloorColor(Vector3 up, bool screenProbes)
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
                    hemisphere: HemisphereUp.Along(up)
                )
            );
            return MeanBottomColor(renderer, scene);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static Vector3 SkyLitFloorColor(bool screenProbes)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            environmentMap: SceneEnvironmentMap.Default with
            {
                FaceSize = 32,
            },
            screenProbes: screenProbes
        );
        try
        {
            // The sun stands high, so that the sky is painted, but sends almost nothing.
            RenderSnapshot scene = Gpu.Snapshot(Vector3.Normalize(new(0.3f, 1, 0.2f)), starIrradiance: 1e-6f);
            scene.Ambient = default;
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
            return MeanBottomColor(renderer, scene);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>The mean HDR color of the bottom quarter of the image, all floor, after three frames of <paramref name="scene"/>.</summary>
    private static Vector3 MeanBottomColor(VulkanRenderer renderer, RenderSnapshot scene)
    {
        for (int frame = 0; frame < 3; frame++)
            renderer.Render(scene, 1f);
        float[] hdr = renderer.ReadHdr();
        Vector3 sum = Vector3.Zero;
        int count = 0;
        for (int y = 3 * Height / 4; y < Height; y++)
        for (int x = 0; x < Width; x++)
        {
            int at = 4 * (y * Width + x);
            sum += new Vector3(hdr[at], hdr[at + 1], hdr[at + 2]);
            count++;
        }
        return sum / count;
    }
}
