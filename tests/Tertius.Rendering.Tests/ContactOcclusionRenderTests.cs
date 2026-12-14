using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The open share of issue #70: the share of a pixel's diffuse indirect light that geometry within 0.25 m of its surface
/// point lets through. Each test renders one scene twice under the screen tracer, with <see cref="RendererOptions.ContactOcclusion"/>
/// off, as main renders it, and on, and compares the HDR images. The camera stands at the origin. The contact scene's
/// floor lies 1.5 m below it, with a box of 0.5 m on the floor whose front face stands 1.25 m ahead.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ContactOcclusionRenderTests
{
    private const int Width = 160;
    private const int Height = 120;

    /// <summary>The front face of the contact scene's box, in m along −z.</summary>
    private const float BoxFront = 1.25f;

    /// <summary>
    /// The bound of the mean change, from one draw to the next, of the open share of a still contact shadow's pixels:
    /// twice the 0.0058 measured with the history of 8 draws on the development Mac (2026-11-29). Each draw blends its new
    /// slices in at 1/8, so a pass without the history changes several times as much.
    /// </summary>
    private const float MeanChangeOfAStillShadow = 0.012f;

    /// <summary>
    /// The least share of the change of a contact shadow's light that the history makes in 4 draws after its blocker
    /// arrives or moves within the radius (<see cref="AContactShadowFollowsItsBlockerWithinFourDraws"/>).
    /// </summary>
    private const float LeastShareOfAChangeInFourDraws = 0.7f;

    /// <summary>The step of a filmed draw, in s: 60 frames a second.</summary>
    private const double FrameSeconds = 1.0 / 60;

    /// <summary>The top of the contact scene's floor, in m along y.</summary>
    private const float FloorTop = -1.5f;

    /// <summary>
    /// The camera of the contact scenes: turned down by 50°, so that the box's foot lies near the view's center and a
    /// strip of floor 5 cm deep there spans about 2 pixels.
    /// </summary>
    private static readonly Quaternion ContactCamera = Gpu.PitchDown(50 * MathF.PI / 180);

    /// <summary>
    /// The light of a scene: the ambient hemisphere, an emitter above the scene whose light the screen probes carry, or a
    /// lamp.
    /// </summary>
    public enum SceneLight
    {
        Ambient,
        Emitter,
        Lamp,
    }

    /// <summary>The materials of the contact scene's floor and box.</summary>
    private readonly record struct ContactMaterials(MaterialDesc Floor, MaterialDesc Box);

    private static readonly MaterialDesc White = new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0);

    /// <summary>
    /// A dark blocker, of albedo 0.05: it reflects little of the light that it blocks, so its foot keeps a contact
    /// shadow. A white box on a white floor under the ambient light is a white furnace instead, where every surface has
    /// the sky's radiance and the foot keeps all of its light (#308).
    /// </summary>
    private static readonly MaterialDesc Dark = new(
        BaseColor: new(x: 0.05f, y: 0.05f, z: 0.05f, w: 1),
        Roughness: 1,
        Reflectance: 0
    );

    private static VulkanRenderer Renderer(
        bool contactOcclusion,
        bool screenProbes = false,
        bool screenTrace = true,
        int slices = RendererOptions.DefaultContactOcclusionSlices,
        int warmUpFrames = RendererOptions.DefaultWarmUpFrames
    ) =>
        Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: screenTrace ? ScreenTrace.Default : new NoScreenTrace(),
            warmUpFrames: warmUpFrames,
            screenProbes: screenProbes,
            contactOcclusion: contactOcclusion,
            contactOcclusionSlices: slices
        );

    /// <summary>A snapshot of the camera at <paramref name="camera"/> with the light of <paramref name="light"/> alone.</summary>
    private static RenderSnapshot Lit(SceneLight light, Quaternion camera)
    {
        RenderSnapshot scene = light == SceneLight.Ambient ? Gpu.Snapshot(Vector3.UnitY) : Gpu.DarkSnapshot();
        scene.Lights.Clear();
        if (light == SceneLight.Lamp)
            scene.Lights.Add(
                Gpu.Lamp(
                    position: new(0.6f, 0.2f, -1.6f),
                    color: Vector3.One,
                    intensity: 2,
                    chainDepth: TestChains.CamerasFrame
                )
            );
        scene.Camera.Rotation = camera;
        scene.Camera.PreviousRotation = camera;
        return scene;
    }

    /// <summary>A box of <paramref name="material"/> from <paramref name="min"/> to <paramref name="max"/>, in m.</summary>
    private static RenderInstance Slab(MeshId box, MaterialId material, Vector3 min, Vector3 max, uint entity) =>
        Gpu.Instance(
            mesh: box,
            material: material,
            position: (min + max) / 2,
            scale: max - min,
            chainDepth: TestChains.CamerasFrame,
            entity: entity
        );

    /// <summary>
    /// Renders the contact scene: a floor 20 m wide, and the box of 0.5 m on it from z = −1.25 m to −1.75 m, under
    /// <paramref name="light"/>. Under <see cref="SceneLight.Emitter"/>, an emitter of 2 m faces down 1.3 m above
    /// the floor over the box, outside the view, and the screen probes carry its light.
    /// </summary>
    private static float[] RenderContactScene(
        bool contactOcclusion,
        SceneLight light,
        ContactMaterials materials,
        int slices = RendererOptions.DefaultContactOcclusionSlices
    )
    {
        bool emitter = light == SceneLight.Emitter;
        VulkanRenderer renderer = Renderer(contactOcclusion: contactOcclusion, screenProbes: emitter, slices: slices);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MeshId plane = renderer.CreateMesh(Primitives.Plane(0.5f));
            MaterialId floor = renderer.CreateMaterial(materials.Floor);
            MaterialId boxMaterial = renderer.CreateMaterial(materials.Box);
            RenderSnapshot scene = Lit(light, ContactCamera);
            scene.Instances.Add(ContactFloor(box, floor));
            scene.Instances.Add(ContactBox(box, boxMaterial));
            if (emitter)
            {
                MaterialId glow = renderer.CreateMaterial(
                    new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(8, 8, 8))
                );
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: plane,
                        material: glow,
                        position: new(0, FloorTop + 1.3f, -BoxFront - 0.25f),
                        scale: new(2, 1, 2),
                        chainDepth: TestChains.CamerasFrame,
                        rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI),
                        entity: 3
                    )
                );
            }
            renderer.Render(scene, 1f);
            return renderer.ReadHdr();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static RenderInstance ContactFloor(MeshId box, MaterialId material) =>
        Slab(box: box, material: material, min: new(-10, FloorTop - 0.2f, -12), max: new(10, FloorTop, 2), entity: 1);

    private static RenderInstance ContactBox(MeshId box, MaterialId material) =>
        Slab(
            box: box,
            material: material,
            min: new(-0.25f, FloorTop, -BoxFront - 0.5f),
            max: new(0.25f, FloorTop + 0.5f, -BoxFront),
            entity: 2
        );

    /// <summary>
    /// The mean red light of the pixel of <paramref name="point"/> and its neighbors left and right: a row, because a
    /// strip of the contact scene's floor along the box spans few rows.
    /// </summary>
    private static float RedAround(float[] hdr, Vector3 point, Quaternion camera)
    {
        Vector2 pixel = Gpu.Project(point: point, cameraRotation: camera, width: Width, height: Height);
        int cx = (int)pixel.X,
            cy = (int)pixel.Y;
        float sum = 0;
        for (int x = cx - 1; x <= cx + 1; x++)
            sum += hdr[4 * (cy * Width + x)];
        return sum / 3;
    }

    /// <summary>The floor point 5 cm in front of the box's front face, on the box's center line.</summary>
    private static readonly Vector3 FootPoint = new(0, FloorTop, -BoxFront + 0.05f);

    [Theory]
    [InlineData(SceneLight.Ambient, 1)]
    [InlineData(SceneLight.Ambient, 2)]
    [InlineData(SceneLight.Emitter, 1)]
    [InlineData(SceneLight.Emitter, 2)]
    public void AFloorPointAtTheFootOfABoxReceivesLessDiffuseIndirectLight(SceneLight light, int slices)
    {
        // A dark box since #308: a white box reflects the light that it blocks, and its foot keeps most of that light.
        ContactMaterials materials = new(Floor: White, Box: Dark);
        float main = RedAround(
            RenderContactScene(contactOcclusion: false, light: light, materials: materials),
            FootPoint,
            ContactCamera
        );
        float shared = RedAround(
            RenderContactScene(contactOcclusion: true, light: light, materials: materials, slices: slices),
            FootPoint,
            ContactCamera
        );

        TestReport.Write(
            $"foot of the box under {light}, {slices} slices per draw: {main:G4} without the open share, {shared:G4} with it"
        );
        main.Should().BeGreaterThan(1e-4f, "the light reaches the floor in front of the box");
        shared
            .Should()
            .BeLessThan(
                0.85f * main,
                "the box's face blocks much of the light that reaches the floor 5 cm in front of it"
            );
    }

    /// <summary>
    /// A white box on a white floor under the ambient light is a white furnace: the box's face has the sky's radiance,
    /// so the light that it blocks at its foot comes back from the face, and a path trace shows no contact shadow
    /// there. Contact occlusion counts the blocker's own light (THE BLOCKERS' OWN LIGHT in contact_occlusion.comp), so
    /// the foot keeps nearly all of its light (#308).
    /// </summary>
    [Fact]
    public void TheFootOfAWhiteBoxUnderTheAmbientLightKeepsItsLight()
    {
        ContactMaterials materials = new(Floor: White, Box: White);
        float main = RedAround(
            RenderContactScene(contactOcclusion: false, light: SceneLight.Ambient, materials: materials),
            FootPoint,
            ContactCamera
        );
        float shared = RedAround(
            RenderContactScene(contactOcclusion: true, light: SceneLight.Ambient, materials: materials),
            FootPoint,
            ContactCamera
        );

        TestReport.Write($"foot of the white box: {main:G4} without the open share, {shared:G4} with it");
        shared.Should().BeGreaterThan(0.92f * main, "the white face gives back the sky's light that it blocks");
    }

    [Theory]
    [InlineData(SceneLight.Ambient)]
    [InlineData(SceneLight.Emitter)]
    public void AnOpenFloorPointReceivesTheSameDiffuseIndirectLight(SceneLight light)
    {
        ContactMaterials materials = new(Floor: White, Box: White);
        // 0.95 m beside the box's side face.
        Vector3 open = new(1.2f, FloorTop, -BoxFront + 0.05f);
        float main = RedAround(
            RenderContactScene(contactOcclusion: false, light: light, materials: materials),
            open,
            ContactCamera
        );
        float shared = RedAround(
            RenderContactScene(contactOcclusion: true, light: light, materials: materials),
            open,
            ContactCamera
        );

        main.Should().BeGreaterThan(1e-4f, "the light reaches the open floor");
        shared.Should().BeApproximately(main, 0.01f * main, "no geometry lies within 0.25 m of the open floor point");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ABoxFartherThanTheRadiusDoesNotDarkenAFloorPoint(int slices)
    {
        // A dark box since #308, whose contact shadow the radius must cut: a white box casts almost none.
        ContactMaterials materials = new(Floor: White, Box: Dark);
        // 0.30 m in front of the box's front face, so every point of the box lies more than 0.25 m away, but within twice
        // that.
        Vector3 point = new(0, FloorTop, -BoxFront + 0.30f);
        float main = RedAround(
            RenderContactScene(contactOcclusion: false, light: SceneLight.Ambient, materials: materials),
            point,
            ContactCamera
        );
        float shared = RedAround(
            RenderContactScene(contactOcclusion: true, light: SceneLight.Ambient, materials: materials, slices: slices),
            point,
            ContactCamera
        );

        shared.Should().BeApproximately(main, 0.01f * main, "the box lies outside the radius of the floor point");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void AFloorPointBehindAThickBoxDarkensWhereTheBoxsVisibleFrontLiesOutsideTheRadius(int slices)
    {
        ContactMaterials materials = new(Floor: White, Box: Dark);
        // 3 cm behind the box's back face and 12 cm beside its side face, just past the box's outline on the screen.
        // The camera sees neither face. The faces that it sees, the box's front and top, lie 0.5 m or more from the
        // point, but the box's back corner lies 0.124 m from it (issue #84). Within 0.25 m, the box blocks 8 % of the
        // point's directions, weighed by their cosine: an open share of 0.917, from a count of 200,000 directions.
        Vector3 point = new(0.37f, FloorTop, -BoxFront - 0.53f);
        float main = MeanRedAroundOverDraws(
            contactOcclusion: false,
            materials: materials,
            slices: slices,
            point: point
        );
        float shared = MeanRedAroundOverDraws(
            contactOcclusion: true,
            materials: materials,
            slices: slices,
            point: point
        );

        TestReport.Write(
            $"floor behind the thick box, {slices} slices per draw: {main:G4} without the open share, {shared:G4} with it"
        );
        main.Should().BeGreaterThan(1e-4f, "the light reaches the floor beside the box");
        // Over 64 draws the point keeps 0.980 of its light with 1 slice and 0.968 with 2. Before #84 it kept 0.9995: the
        // pass weighed the box at its front, outside the radius. The bar lies between them.
        shared
            .Should()
            .BeLessThan(
                0.99f * main,
                "the box's body, which the back faces show, blocks light within 0.25 m of the point"
            );
    }

    /// <summary>
    /// The mean of <see cref="RedAround"/> at <paramref name="point"/> over the draws of a still film of the contact
    /// scene under the ambient light, a dark box on a white floor. The shown share of one draw is the history clamped
    /// into the range of that draw's fresh shares of the pixel and its 3 × 3 neighbors. With 1 slice, each of those
    /// shares comes from one slice angle of the blue noise. Where no neighbor's angle crosses a small blocker, the range
    /// is 1 alone and the draw shows the open floor, whatever the history holds: a still of one draw then depends on the
    /// noise at a few pixels. The mean over the film's draws gives the share that a viewer sees.
    /// </summary>
    private static float MeanRedAroundOverDraws(
        bool contactOcclusion,
        ContactMaterials materials,
        int slices,
        Vector3 point
    )
    {
        const int Draws = 32;
        VulkanRenderer renderer = Renderer(contactOcclusion: contactOcclusion, slices: slices);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId floor = renderer.CreateMaterial(materials.Floor);
            MaterialId boxMaterial = renderer.CreateMaterial(materials.Box);
            float sum = 0;
            for (int draw = 0; draw < Draws; draw++)
            {
                RenderSnapshot scene = Lit(SceneLight.Ambient, ContactCamera);
                scene.Instances.Add(ContactFloor(box, floor));
                scene.Instances.Add(ContactBox(box, boxMaterial));
                // The headless clock reads the snapshot's time: a step of 0 would make each draw a still, which resets
                // every history.
                scene.Time = draw * FrameSeconds;
                renderer.Render(scene, 1f);
                sum += RedAround(renderer.ReadHdr(), point, ContactCamera);
            }

            return sum / Draws;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Renders a flat floor that the camera, 0.3 m above it, sees at grazing angles, under the ambient light. The floor
    /// turns by <paramref name="tilt"/> about its center 0.4 m below the camera.
    /// </summary>
    private static float[] RenderGrazingFloor(
        bool contactOcclusion,
        Quaternion camera,
        int slices = RendererOptions.DefaultContactOcclusionSlices,
        Quaternion? tilt = null
    )
    {
        VulkanRenderer renderer = Renderer(contactOcclusion: contactOcclusion, slices: slices);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId floor = renderer.CreateMaterial(White);
            RenderSnapshot scene = Lit(SceneLight.Ambient, camera);
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: floor,
                    position: new(0, -0.4f, -39.5f),
                    scale: new(80, 0.2f, 81),
                    chainDepth: TestChains.CamerasFrame,
                    rotation: tilt,
                    entity: 1
                )
            );
            renderer.Render(scene, 1f);
            return renderer.ReadHdr();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void AFlatFloorSeenAtAGrazingAngleKeepsAllItsDiffuseIndirectLight(int slices)
    {
        // Turned down by 5°: the floor fills the lower half of the view, at 5° from the view's center and less toward the horizon.
        Quaternion camera = Gpu.PitchDown(5 * MathF.PI / 180);
        float[] main = RenderGrazingFloor(contactOcclusion: false, camera: camera);
        float[] shared = RenderGrazingFloor(contactOcclusion: true, camera: camera, slices: slices);

        int floorPixels = 0;
        float leastShare = 1;
        for (int i = 0; i < Width * Height; i++)
        {
            if (main[4 * i] <= 1e-4f)
                continue;
            floorPixels++;
            leastShare = MathF.Min(leastShare, shared[4 * i] / main[4 * i]);
        }

        TestReport.Write(
            $"grazing floor, {slices} slices per draw: {floorPixels} pixels, the least share of main's light {leastShare:G5}"
        );
        floorPixels.Should().BeGreaterThan(Width * Height / 3, "the floor fills the lower half of the view");
        leastShare.Should().BeGreaterThan(0.99f, "nothing stands on the flat floor, so no light is blocked");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ATiltedFlatFloorSeenAtAGrazingAngleKeepsAllItsDiffuseIndirectLight(int slices)
    {
        // A floor turned by 2° about an axis off the world's axes, so that its normal is no axis and its 16-bit normals
        // round. The tangent cut keeps it open, as it keeps the level floor. It needs no plane tolerance: the faceted
        // sphere does (AFacetedSphereWithSmoothNormalsBlocksLittleOfItsOwnLight, issue #81).
        var tilt = Quaternion.CreateFromAxisAngle(Vector3.Normalize(new(1, 0.2f, 0.7f)), 2 * MathF.PI / 180);
        Quaternion camera = Gpu.PitchDown(5 * MathF.PI / 180);
        float[] main = RenderGrazingFloor(contactOcclusion: false, camera: camera, tilt: tilt);
        float[] shared = RenderGrazingFloor(contactOcclusion: true, camera: camera, slices: slices, tilt: tilt);

        int floorPixels = 0;
        float leastShare = 1;
        for (int i = 0; i < Width * Height; i++)
        {
            if (main[4 * i] <= 1e-4f)
                continue;
            floorPixels++;
            leastShare = MathF.Min(leastShare, shared[4 * i] / main[4 * i]);
        }

        TestReport.Write(
            $"tilted grazing floor, {slices} slices per draw: {floorPixels} pixels, the least share of main's light {leastShare:G5}"
        );
        floorPixels.Should().BeGreaterThan(Width * Height / 3, "the floor fills about the lower half of the view");
        leastShare
            .Should()
            .BeGreaterThan(
                0.99f,
                "each neighbor's slab is cut by its own tangent plane, so a flat floor blocks none of its own light"
            );
    }

    /// <summary>
    /// A sphere of 12 segments and 6 rings with smooth normals: each facet is flat, but its normals lean toward its
    /// corners, so the facet rises above the tangent plane of a point near a corner. The plane tolerance of
    /// contact_occlusion.comp counts that rise as the plane (issue #81). Without it, 66 % of the sphere's pixels kept
    /// less than 0.99 of their light, in a lattice of the facets. The sphere at 6 m is the one at 1.5 m scaled by 4, and
    /// the tolerance scales with the view depth as the facets do.
    /// </summary>
    [Theory]
    [InlineData(1.5f)]
    [InlineData(6f)]
    public void AFacetedSphereWithSmoothNormalsBlocksLittleOfItsOwnLight(float distance)
    {
        const int width = 2 * Width,
            height = 2 * Height;
        VulkanRenderer renderer = Gpu.Headless(
            width: width,
            height: height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            contactOcclusion: true
        );
        try
        {
            MeshId sphere = renderer.CreateMesh(Primitives.Sphere(radius: 0.5f, segments: 12, rings: 6));
            MaterialId white = renderer.CreateMaterial(White);
            RenderSnapshot scene = Lit(SceneLight.Ambient, Quaternion.Identity);
            // A radius of a third of the distance: the sphere fills about half the view's height.
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: sphere,
                    material: white,
                    position: new(0, 0, -distance),
                    scale: new(2 * distance / 3),
                    chainDepth: TestChains.CamerasFrame,
                    entity: 1
                )
            );
            renderer.Render(scene, 1f);
            float[] share = renderer.ReadOpenShare() ?? throw new InvalidOperationException("The pass is on.");

            // A pixel of the sphere has a history; a sky pixel has none.
            int spherePixels = 0,
                darkened = 0;
            for (int i = 0; i < width * height; i++)
            {
                if (share[2 * i + 1] <= 0)
                    continue;
                spherePixels++;
                if (share[2 * i] < 0.99f)
                    darkened++;
            }

            TestReport.Write(
                $"faceted sphere at {distance} m: {darkened} of {spherePixels} pixels with an open share below 0.99"
            );
            spherePixels.Should().BeGreaterThan(width * height / 8, "the sphere fills about half the view's height");
            darkened
                .Should()
                .BeLessThan(
                    spherePixels / 3,
                    "a facet that rises above a point's tangent plane by less than the tolerance counts as that plane"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void TheFootOfABoxDarkensAlikeWhenTheViewRollsEitherWay()
    {
        // Rolled by 35° each way, the line from the foot to the box runs at 55° and at 125° on the screen. The slices
        // spread over half a turn, so they cover both lines alike.
        static float FootLight(float roll, bool contactOcclusion)
        {
            Quaternion camera = ContactCamera * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, roll);
            VulkanRenderer renderer = Renderer(contactOcclusion: contactOcclusion);
            try
            {
                MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
                MaterialId white = renderer.CreateMaterial(White);
                // A dark box since #308, as in AFloorPointAtTheFootOfABoxReceivesLessDiffuseIndirectLight.
                MaterialId dark = renderer.CreateMaterial(Dark);
                RenderSnapshot scene = Lit(SceneLight.Ambient, camera);
                scene.Instances.Add(ContactFloor(box, white));
                scene.Instances.Add(ContactBox(box, dark));
                renderer.Render(scene, 1f);
                return RedAround(renderer.ReadHdr(), FootPoint, camera);
            }
            finally
            {
                Gpu.DisposeAndAssertClean(renderer);
            }
        }

        const float Roll = 35 * MathF.PI / 180;
        float left = FootLight(Roll, contactOcclusion: true);
        float right = FootLight(-Roll, contactOcclusion: true);
        float leftMain = FootLight(Roll, contactOcclusion: false);
        float rightMain = FootLight(-Roll, contactOcclusion: false);

        TestReport.Write(
            $"foot of the box with the view rolled 35° each way: {left:G4} and {right:G4}, without the share {leftMain:G4} and {rightMain:G4}"
        );
        left.Should().BeLessThan(0.85f * leftMain, "the box's face blocks much of the light at its foot");
        right.Should().BeLessThan(0.85f * rightMain, "the box's face blocks much of the light at its foot");
        left.Should()
            .BeApproximately(
                right,
                0.03f * right,
                "the scene is mirror symmetric, and the slices cover every line on the screen alike"
            );
    }

    /// <summary>
    /// Renders a wall 5 m ahead, facing the camera, and a pole 4 cm thick 3 m in front of it, under the ambient light. The
    /// camera looks along −z.
    /// </summary>
    private static float[] RenderPoleBeforeWall(
        bool contactOcclusion,
        int slices = RendererOptions.DefaultContactOcclusionSlices
    )
    {
        VulkanRenderer renderer = Renderer(contactOcclusion: contactOcclusion, slices: slices);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            // A dark pole since #308: a halo of a white pole would carry the pole's albedo and hardly show.
            MaterialId dark = renderer.CreateMaterial(Dark);
            RenderSnapshot scene = Lit(SceneLight.Ambient, Quaternion.Identity);
            scene.Instances.Add(
                Slab(box: box, material: white, min: new(-8, -6, -5.2f), max: new(8, 6, -5), entity: 1)
            );
            scene.Instances.Add(
                Slab(box: box, material: dark, min: new(-0.02f, -3, -2.02f), max: new(0.02f, 3, -1.98f), entity: 2)
            );
            renderer.Render(scene, 1f);
            return renderer.ReadHdr();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void AThinPoleInFrontOfAFarWallLeavesNoDarkHaloOnTheWall(int slices)
    {
        float[] main = RenderPoleBeforeWall(false);
        float[] shared = RenderPoleBeforeWall(true, slices);

        // The pole covers the columns 79 and 80. The wall's pixels within 20 columns of it, on the middle rows.
        float leastShare = 1;
        for (int y = 40; y < 80; y++)
        for (int x = 58; x < 102; x++)
        {
            if (x is >= 77 and <= 82)
                continue;
            int i = y * Width + x;
            leastShare = MathF.Min(leastShare, shared[4 * i] / main[4 * i]);
        }

        TestReport.Write(
            $"wall beside the pole, {slices} slices per draw: the least share of main's light {leastShare:G5}"
        );
        main[4 * (60 * Width + 60)].Should().BeGreaterThan(1e-4f, "the ambient light reaches the wall");
        leastShare.Should().BeGreaterThan(0.99f, "the pole stands 3 m in front of the wall, far outside the radius");
    }

    /// <summary>Whether every pixel of two images agrees within a share of 1e-4 of the larger, plus 1e-6.</summary>
    private static void ShouldMatch(float[] shared, float[] main, string because)
    {
        float worst = 0;
        int worstPixel = -1;
        for (int i = 0; i < main.Length; i++)
        {
            float off = MathF.Abs(shared[i] - main[i]) - 1e-4f * MathF.Max(MathF.Abs(shared[i]), MathF.Abs(main[i]));
            if (off > worst)
                (worst, worstPixel) = (off, i / 4);
        }
        worst.Should().BeLessThan(1e-6f, "{0}; pixel {1} differs most", because, worstPixel);
    }

    /// <summary>
    /// Films the contact scene under the ambient light at 60 frames a second, one draw per frame: 40 draws with the box
    /// at its place, then <paramref name="drawsAfter"/> draws with the box 1 m to the side. Returns the last draw's image.
    /// </summary>
    private static float[] FilmTheBoxMovingAway(bool contactOcclusion, int drawsAfter)
    {
        VulkanRenderer renderer = Renderer(contactOcclusion: contactOcclusion, warmUpFrames: 0);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            // A dark box since #308, whose contact shadow the history must drop: a white box casts almost none.
            MaterialId dark = renderer.CreateMaterial(Dark);
            RenderInstance standing = ContactBox(box, dark);
            // The same entity, 1 m along +x: it jumps there in one tick.
            RenderInstance moved = Slab(
                box: box,
                material: dark,
                min: new(0.75f, FloorTop, -BoxFront - 0.5f),
                max: new(1.25f, FloorTop + 0.5f, -BoxFront),
                entity: 2
            );
            for (int draw = 0; draw < 40 + drawsAfter; draw++)
            {
                RenderSnapshot scene = Lit(SceneLight.Ambient, ContactCamera);
                scene.Instances.Add(ContactFloor(box, white));
                scene.Instances.Add(draw < 40 ? standing : moved);
                // The headless clock reads the snapshot's time: a step of 0 would make each draw a still, which resets
                // every history.
                scene.Time = draw * FrameSeconds;
                renderer.Render(scene, 1f);
            }

            return renderer.ReadHdr();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void AContactShadowFadesWithinTwoDrawsAfterItsBlockerMovesAway()
    {
        float main = RedAround(FilmTheBoxMovingAway(contactOcclusion: false, drawsAfter: 2), FootPoint, ContactCamera);
        float shared = RedAround(FilmTheBoxMovingAway(contactOcclusion: true, drawsAfter: 2), FootPoint, ContactCamera);

        TestReport.Write($"the old foot 2 draws after the box left: {shared:G4} against {main:G4} without the share");
        shared
            .Should()
            .BeApproximately(
                main,
                0.02f * main,
                "the history moves into the range of its neighbors' new shares, which the box no longer darkens (issue #260)"
            );
    }

    /// <summary>
    /// Films the contact scene under the ambient light at 60 frames a second, one draw per frame: 40 draws with the box
    /// moved by <paramref name="from"/> from its place, then <paramref name="drawsAfter"/> draws with it moved by
    /// <paramref name="to"/>, the same entity. Returns the red light around <see cref="FootPoint"/> in the last draw.
    /// </summary>
    private static float FilmTheBoxJumping(int slices, Vector3 from, Vector3 to, int drawsAfter)
    {
        VulkanRenderer renderer = Renderer(contactOcclusion: true, slices: slices, warmUpFrames: 0);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            // A dark box since #308, whose contact shadow the history must follow: a white box casts almost none.
            MaterialId dark = renderer.CreateMaterial(Dark);
            RenderInstance At(Vector3 offset) =>
                Slab(
                    box: box,
                    material: dark,
                    min: new Vector3(-0.25f, FloorTop, -BoxFront - 0.5f) + offset,
                    max: new Vector3(0.25f, FloorTop + 0.5f, -BoxFront) + offset,
                    entity: 2
                );
            for (int draw = 0; draw < 40 + drawsAfter; draw++)
            {
                RenderSnapshot scene = Lit(SceneLight.Ambient, ContactCamera);
                scene.Instances.Add(ContactFloor(box, white));
                scene.Instances.Add(At(draw < 40 ? from : to));
                scene.Time = draw * FrameSeconds;
                renderer.Render(scene, 1f);
            }

            return RedAround(renderer.ReadHdr(), FootPoint, ContactCamera);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A blocker that arrives beside a surface, or moves within the radius, leaves the surface's history in place, and
    /// the clamp into this draw's shares around the pixel (issue #260) cuts it only as far as those shares reach. So 4
    /// draws after the move, the foot's light must have made at least <see cref="LeastShareOfAChangeInFourDraws"/> of its
    /// change, from the light of a box that stayed where it was to the light of a box that stood at its new place all
    /// along. 2 slices with a history of 8 draws make 77 % of the change on the arrival, 92 % on the move away and 101 %
    /// on the move toward the foot. 1 slice with a history of 24 draws, which flickers as little as they do on a still
    /// shadow, made 16 %, 69 % and 94 %: the one slice's shares around the pixel span too wide a range for the clamp, so
    /// an arriving box's contact shadow faded in over about 24 draws (#271).
    /// </summary>
    [Theory]
    [InlineData("arrives from 1 m to the side", 1.0f, 0f, 0f)]
    [InlineData("moves 0.1 m away from the foot", 0f, 0f, -0.1f)]
    [InlineData("moves 0.1 m toward the foot", 0f, 0f, 0.1f)]
    public void AContactShadowFollowsItsBlockerWithinFourDraws(string move, float fromX, float toX, float toZ)
    {
        var from = new Vector3(fromX, 0, 0);
        var to = new Vector3(toX, 0, toZ);
        int slices = RendererOptions.DefaultContactOcclusionSlices;
        float moved = FilmTheBoxJumping(slices: slices, from: from, to: to, drawsAfter: 4);
        float still = FilmTheBoxJumping(slices: slices, from: to, to: to, drawsAfter: 4);
        float before = FilmTheBoxJumping(slices: slices, from: from, to: from, drawsAfter: 4);

        TestReport.Write(
            $"the foot 4 draws after the box {move}, {slices} slices per draw: {moved:G4} against {still:G4} still there, {before:G4} where it was"
                + $", {(before - moved) / (before - still):P0} of the change"
        );
        float done = (before - moved) / (before - still);
        done.Should()
            .BeGreaterThanOrEqualTo(
                LeastShareOfAChangeInFourDraws,
                "the clamp into this draw's shares around the pixel cuts the history where the box changed the share"
            );
    }

    [Fact]
    public void AStillContactShadowChangesLittleFromOneDrawToTheNext()
    {
        VulkanRenderer renderer = Renderer(contactOcclusion: true, warmUpFrames: 0);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            RenderSnapshot scene = Lit(SceneLight.Ambient, ContactCamera);
            scene.Instances.Add(ContactFloor(box, white));
            scene.Instances.Add(ContactBox(box, white));
            // The headless clock reads the snapshot's time, so each draw steps one frame and keeps the histories.
            for (int draw = 0; draw < 40; draw++)
            {
                scene.Time = draw * FrameSeconds;
                renderer.Render(scene, 1f);
            }

            float[] before = renderer.ReadOpenShare() ?? throw new InvalidOperationException("The pass is on.");
            scene.Time = 40 * FrameSeconds;
            renderer.Render(scene, 1f);
            float[] after = renderer.ReadOpenShare() ?? throw new InvalidOperationException("The pass is on.");

            // The pixels in shadow: those whose share is below 0.98 in either draw.
            int shadowed = 0;
            float change = 0;
            for (int i = 0; i < Width * Height; i++)
            {
                if (MathF.Min(before[2 * i], after[2 * i]) >= 0.98f)
                    continue;
                shadowed++;
                change += MathF.Abs(after[2 * i] - before[2 * i]);
            }

            float meanChange = change / shadowed;
            TestReport.Write(
                $"still contact shadow: {shadowed} pixels, mean change of the share in one draw {meanChange:G4}"
            );
            shadowed.Should().BeGreaterThan(20, "the box's foot and sides are in shadow");
            meanChange
                .Should()
                .BeLessThan(
                    MeanChangeOfAStillShadow,
                    "the history of 8 draws blends each draw's new slices in at 1/8, so a still share moves little"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A clamp that takes its neighbors' shares only inside the pass's groups of 8 × 8 pixels gives a pixel on a
    /// group's edge 6 shares and one in a corner 4, where a pixel inside gets 9. A narrower range pulls a still history
    /// to one draw's noise more often, which shows as a lattice of flicker with a step of 8 pixels. So the mean change
    /// of a still shadow's share from one draw to the next must be as small in the groups' edge columns and rows (x or
    /// y modulo 8 of 0 or 7) as in the columns and rows beside them (1 or 6), which see nearly the same shadow. The
    /// scene is drawn at twice the test size: at the test size, the shadow held too few pixels, and shifts of the box
    /// by 1 to 3 cm moved the ratio of the two means from 1.02 to 1.10 without a clamp in groups (issue #84). At twice
    /// the size it lay from 0.95 to 1.01.
    /// </summary>
    [Fact]
    public void AStillContactShadowChangesAsLittleOnTheEdgesOfThePassesGroupsAsBesideThem()
    {
        const int width = 2 * Width,
            height = 2 * Height;
        VulkanRenderer renderer = Gpu.Headless(
            width: width,
            height: height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            warmUpFrames: 0,
            contactOcclusion: true
        );
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            RenderSnapshot scene = Lit(SceneLight.Ambient, ContactCamera);
            scene.Instances.Add(ContactFloor(box, white));
            scene.Instances.Add(ContactBox(box, white));
            for (int draw = 0; draw < 40; draw++)
            {
                scene.Time = draw * FrameSeconds;
                renderer.Render(scene, 1f);
            }

            float[] before = renderer.ReadOpenShare() ?? throw new InvalidOperationException("The pass is on.");
            (double Change, int Pixels) edge = (0, 0);
            (double Change, int Pixels) beside = (0, 0);
            for (int draw = 40; draw < 72; draw++)
            {
                scene.Time = draw * FrameSeconds;
                renderer.Render(scene, 1f);
                float[] after = renderer.ReadOpenShare() ?? throw new InvalidOperationException("The pass is on.");
                for (int i = 0; i < width * height; i++)
                {
                    if (MathF.Min(before[2 * i], after[2 * i]) >= 0.98f)
                        continue;
                    float change = MathF.Abs(after[2 * i] - before[2 * i]);
                    foreach (int place in (ReadOnlySpan<int>)[i % width % 8, i / width % 8])
                    {
                        if (place is 0 or 7)
                            edge = (edge.Change + change, edge.Pixels + 1);
                        else if (place is 1 or 6)
                            beside = (beside.Change + change, beside.Pixels + 1);
                    }
                }

                before = after;
            }

            double edgeMean = edge.Change / edge.Pixels;
            double besideMean = beside.Change / beside.Pixels;
            TestReport.Write(
                $"still contact shadow over 32 draws: mean change {edgeMean:G4} on the groups' edges ({edge.Pixels} pixels), "
                    + $"{besideMean:G4} beside them ({beside.Pixels} pixels)"
            );
            beside.Pixels.Should().BeGreaterThan(1000, "the box's foot and sides are in shadow");
            edgeMean.Should().BeLessThan(1.05 * besideMean, "the clamp must not leave a lattice of flicker");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>The open share of the contact scene under the ambient light after one draw with no history.</summary>
    private static float[] OpenShareOfOneDraw(int slices)
    {
        VulkanRenderer renderer = Renderer(contactOcclusion: true, slices: slices, warmUpFrames: 0);
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            RenderSnapshot scene = Lit(SceneLight.Ambient, ContactCamera);
            scene.Instances.Add(ContactFloor(box, white));
            scene.Instances.Add(ContactBox(box, white));
            renderer.Render(scene, 1f);
            return renderer.ReadOpenShare() ?? throw new InvalidOperationException("The pass is on.");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void OneSliceAndTwoSlicesWalkDifferentDirectionsInADraw()
    {
        float[] one = OpenShareOfOneDraw(slices: 1);
        float[] two = OpenShareOfOneDraw(slices: 2);

        int shadowed = 0;
        float difference = 0;
        for (int i = 0; i < Width * Height; i++)
        {
            if (MathF.Min(one[2 * i], two[2 * i]) >= 0.98f)
                continue;
            shadowed++;
            difference += MathF.Abs(one[2 * i] - two[2 * i]);
        }

        float meanDifference = difference / shadowed;
        TestReport.Write(
            $"one draw, 1 slice against 2: {shadowed} pixels in shadow, mean difference {meanDifference:G4}"
        );
        meanDifference
            .Should()
            .BeGreaterThan(
                1e-3f,
                "RendererOptions.ContactOcclusionSlices sets the slices that the pass walks in each draw"
            );
    }

    [Fact]
    public void AnOpenFlatWallHasAnOpenShareOfOne()
    {
        // A size that is no multiple of the pass's workgroups of 8 × 8 pixels, as the dynamic render scale gives, so the
        // last groups of each row and column reach past the image.
        const int width = 164,
            height = 124;
        VulkanRenderer renderer = Gpu.Headless(
            width: width,
            height: height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            contactOcclusion: true
        );
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            RenderSnapshot scene = Lit(SceneLight.Ambient, Quaternion.Identity);
            // 3 m ahead and far wider and taller than the view.
            scene.Instances.Add(
                Slab(box: box, material: white, min: new(-20, -15, -3.2f), max: new(20, 15, -3), entity: 1)
            );
            renderer.Render(scene, 1f);
            float[] share = renderer.ReadOpenShare() ?? throw new InvalidOperationException("The pass is on.");

            share.Should().HaveCount(2 * width * height, "the share has two channels at the render size");
            float least = 1;
            for (int i = 0; i < width * height; i++)
                least = MathF.Min(least, share[2 * i]);
            TestReport.Write($"open flat wall: the least open share {least:G5}");
            least
                .Should()
                .BeGreaterThan(
                    0.999f,
                    "the share divides the light that reaches the point by the light without blockers, so nothing blocked gives 1"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The contact scene under the ambient light at twice the test size: drawn once at the test size and then, after a
    /// resize, at twice it, or by a renderer made at twice it.
    /// </summary>
    private static float[] RenderContactSceneAtTwiceTheSize(bool resized)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: resized ? Width : 2 * Width,
            height: resized ? Height : 2 * Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            contactOcclusion: true
        );
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            RenderSnapshot scene = Lit(SceneLight.Ambient, ContactCamera);
            scene.Instances.Add(ContactFloor(box, white));
            scene.Instances.Add(ContactBox(box, white));
            if (resized)
            {
                renderer.Render(scene, 1f);
                renderer.Resize(2 * Width, 2 * Height);
            }

            renderer.Render(scene, 1f);
            renderer.AssertContactOcclusionInvariants();
            return renderer.ReadHdr();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void AResizedRendererDrawsTheSameContactsAsAFreshOneOfItsSize()
    {
        float[] fresh = RenderContactSceneAtTwiceTheSize(resized: false);
        float[] resized = RenderContactSceneAtTwiceTheSize(resized: true);

        resized.Should().HaveCount(fresh.Length, "both images have twice the test size");
        ShouldMatch(
            resized,
            fresh,
            "a resize makes the open share and its histories again, and the composite reads the new open share"
        );
    }

    [Fact]
    public void DirectLightIsUnchangedAtTheFootOfABox()
    {
        ContactMaterials materials = new(Floor: White, Box: White);
        float[] main = RenderContactScene(contactOcclusion: false, light: SceneLight.Lamp, materials: materials);
        float[] shared = RenderContactScene(contactOcclusion: true, light: SceneLight.Lamp, materials: materials);

        RedAround(main, FootPoint, ContactCamera).Should().BeGreaterThan(1e-3f, "the lamp lights the box's foot");
        ShouldMatch(
            shared,
            main,
            "the open share darkens only the diffuse indirect light, and the lamp gives direct light alone"
        );
    }

    [Fact]
    public void GlossyReflectionsAtTheFootOfABoxAreUnchanged()
    {
        // A black mirror floor shows only its reflection. The box and its reflection hold diffuse indirect light, which
        // the reflection's hits read without the open share.
        ContactMaterials materials = new(
            Floor: new(BaseColor: Vector4.UnitW, Roughness: 0.1f, Reflectance: 1),
            Box: White
        );
        float[] main = RenderContactScene(contactOcclusion: false, light: SceneLight.Ambient, materials: materials);
        float[] shared = RenderContactScene(contactOcclusion: true, light: SceneLight.Ambient, materials: materials);

        // The floor's pixels from the foot toward the camera, which reflect the box's lower part.
        Vector2 foot = Gpu.Project(point: FootPoint, cameraRotation: ContactCamera, width: Width, height: Height);
        float worstShare = 1;
        for (int y = (int)foot.Y + 1; y < (int)foot.Y + 12; y++)
        for (int x = (int)foot.X - 6; x <= (int)foot.X + 6; x++)
        {
            int i = y * Width + x;
            float ratio = shared[4 * i] / main[4 * i];
            worstShare = MathF.Min(worstShare, MathF.Min(ratio, 1 / ratio));
        }

        RedAround(main, FootPoint, ContactCamera).Should().BeGreaterThan(1e-4f, "the floor reflects the lit box");
        worstShare.Should().BeGreaterThan(0.99f, "the open share leaves glossy reflections and their hits alone");
    }

    [Fact]
    public void EmittedLightIsUnchangedAtTheFootOfABox()
    {
        // A black box that glows shows only its emission, at its foot too.
        ContactMaterials materials = new(
            Floor: White,
            Box: new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(0.2f, 0.1f, 0.05f))
        );
        float[] main = RenderContactScene(contactOcclusion: false, light: SceneLight.Ambient, materials: materials);
        float[] shared = RenderContactScene(contactOcclusion: true, light: SceneLight.Ambient, materials: materials);

        // The box's front face 8 cm above the floor.
        Vector3 boxFoot = new(0, FloorTop + 0.08f, -BoxFront);
        float mainLight = RedAround(main, boxFoot, ContactCamera);
        mainLight.Should().BeGreaterThan(0.05f, "the box's face shows its emission");
        RedAround(shared, boxFoot, ContactCamera)
            .Should()
            .BeApproximately(mainLight, 1e-4f * mainLight, "the open share leaves emitted light alone");
    }

    [Fact]
    public void WithTheScreenTracerOffTheImageIsUnchanged()
    {
        static float[] Render(bool contactOcclusion)
        {
            VulkanRenderer renderer = Renderer(contactOcclusion: contactOcclusion, screenTrace: false);
            try
            {
                MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
                MaterialId white = renderer.CreateMaterial(White);
                RenderSnapshot scene = Lit(SceneLight.Ambient, ContactCamera);
                scene.Instances.Add(ContactFloor(box, white));
                scene.Instances.Add(ContactBox(box, white));
                renderer.Render(scene, 1f);
                return renderer.ReadHdr();
            }
            finally
            {
                Gpu.DisposeAndAssertClean(renderer);
            }
        }

        ShouldMatch(
            Render(true),
            Render(false),
            "without the screen tracer there is no depth pyramid, and the open share is 1"
        );
    }

    [Theory]
    [InlineData(0)]
    [InlineData(RendererOptions.MaxContactOcclusionSlices + 1)]
    public void ASliceCountOutsideOneToFourIsRefusedWhenTheRendererIsMade(int slices) =>
        FluentActions
            .Invoking(() =>
                Gpu.CreateHeadless(
                    new()
                    {
                        Width = 64,
                        Height = 64,
                        ContactOcclusionSlices = slices,
                    }
                )
            )
            .Should()
            .ThrowExactly<ArgumentOutOfRangeException>()
            .WithMessage($"*ContactOcclusionSlices must be 1 to 4, not {slices}*");
}
