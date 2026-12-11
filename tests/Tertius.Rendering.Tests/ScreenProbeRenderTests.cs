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
    /// A furnace: the camera stands inside a closed box whose inner faces all glow with one radiance L, and no light. A face
    /// of albedo ρ sends its glow and ρ times the light that reaches it, and with every bounce counted that is the series
    /// L (1 + ρ + ρ² + ...) = L / (1 - ρ). The ratio of the faces of albedo 0.5 to the faces of albedo 0 is 2 once the hash
    /// grid cache has gathered the bounces over the frames, where one bounce gives 1.5. It holds the scale of the whole chain
    /// from the cells' solid angle and the cache's irradiance to the composite.
    /// </summary>
    [Fact]
    public void InsideAGlowingClosedBoxEverySurfaceTakesTheGlowOfAllBouncesAsItsDiffuseLight()
    {
        float black = MeanLuminanceInsideAGlowingBox(albedo: 0, frames: 60);
        float gray = MeanLuminanceInsideAGlowingBox(albedo: 0.5f, frames: 60);
        black.Should().BeGreaterThan(0.05f, "the faces glow");
        (gray / black)
            .Should()
            .BeApproximately(2f, 0.06f, "a face of albedo 0.5 sends L / (1 - 0.5) with every bounce counted");
    }

    private static float MeanLuminanceInsideAGlowingBox(float albedo, int frames)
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
            return MeanLuminance(renderer, scene, frames);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Two closed rooms side by side share one wall 2 cm thick, and one floor slab and one ceiling slab run under and over
    /// both. The far room glows on its walls and on a panel, and the near room holds no light and no glow. The wall stands
    /// inside one cell of the hash grid, so the floor on its two sides lies in that cell. The camera first stands in the
    /// glowing room and looks at the wall's foot, so the cache holds the bounce light of that floor. Then it steps through
    /// the wall into the dark room and looks at the wall's foot from there. A cache that merged the two sides would carry
    /// the glowing room's light into the dark room. No light may pass: the dark room stays black.
    /// </summary>
    [Fact]
    public void ALitRoomLeavesTheDarkRoomBehindAThinWallDark()
    {
        VulkanRenderer renderer = Renderer(screenProbes: true);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            MaterialId glow = renderer.CreateMaterial(
                new(
                    BaseColor: new(x: 0.8f, y: 0.8f, z: 0.8f, w: 1),
                    Roughness: 1,
                    Reflectance: 0,
                    Emissive: new(4, 4, 4)
                )
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            // The thin wall runs from x 1.03 to 1.05, inside the cells of 1/16 m and 1/8 m that start at x 1.
            const float Wall = 1.03f;
            const float Thin = 0.02f;
            const float Thick = 0.1f;
            const float Far = Wall + Thin + 2;
            uint entity = 1;
            void Add(MaterialId material, Vector3 min, Vector3 max) =>
                scene.Instances.Add(Slab(box: box, material: material, min: min, max: max, entity: entity++));
            // The floor and the ceiling of both rooms, white, from the dark room's outer wall to the glowing room's.
            Add(white, new(-1 - Thick, -1 - Thick, -3 - Thick), new(Far + Thick, -1, 1 + Thick));
            Add(white, new(-1 - Thick, 1, -3 - Thick), new(Far + Thick, 1 + Thick, 1 + Thick));
            // The dark room's own walls, and the thin wall between the rooms.
            Add(white, new(-1 - Thick, -1, -3 - Thick), new(-1, 1, 1 + Thick));
            Add(white, new(-1, -1, -3 - Thick), new(Wall, 1, -3));
            Add(white, new(-1, -1, 1), new(Wall, 1, 1 + Thick));
            Add(white, new(Wall, -1, -3 - Thick), new(Wall + Thin, 1, 1 + Thick));
            // The glowing room's walls and a glowing panel, which leave its floor and ceiling white, so that they take
            // bounce light alone.
            Add(glow, new(Far, -1, -3 - Thick), new(Far + Thick, 1, 1 + Thick));
            Add(glow, new(Wall + Thin, -1, -3 - Thick), new(Far, 1, -3));
            Add(glow, new(Wall + Thin, -1, 1), new(Far, 1, 1 + Thick));
            Add(glow, new(2.5f, -0.3f, -2.5f), new(2.9f, 0.3f, -1.5f));

            // The glowing room: the camera at x 2 looks along -x and down at the wall's foot.
            Look(scene: scene, position: new(2, 0, 0), yaw: 90);
            float lit = MeanLuminance(renderer, scene, frames: 30);
            // The dark room: the camera at x 0 looks along +x and down at the wall's foot.
            Look(scene: scene, position: Vector3.Zero, yaw: -90);
            float dark = MeanLuminance(renderer, scene, frames: 20);

            lit.Should().BeGreaterThan(0.05f, "the glowing room's floor takes its bounce light into the cache");
            dark.Should()
                .BeLessThan(1e-3f, "no ray from the dark room meets the glow, and no cache cell spans the wall");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Cuts the camera to <paramref name="position"/>, turned by <paramref name="yaw"/> degrees about +y from -z and
    /// pitched 30° down.
    /// </summary>
    private static void Look(RenderSnapshot scene, Vector3 position, float yaw)
    {
        Quaternion rotation =
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * MathF.PI / 180) * Gpu.PitchDown(30 * MathF.PI / 180);
        scene.Camera.Position = position;
        scene.Camera.PreviousPosition = position;
        scene.Camera.Rotation = rotation;
        scene.Camera.PreviousRotation = rotation;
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

    /// <summary>The mean luminance of the HDR image after <paramref name="frames"/> frames of <paramref name="scene"/>.</summary>
    private static float MeanLuminance(VulkanRenderer renderer, RenderSnapshot scene, int frames = 3)
    {
        for (int frame = 0; frame < frames; frame++)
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
}
