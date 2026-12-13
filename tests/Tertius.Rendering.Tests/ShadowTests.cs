using System.Numerics;
using Silk.NET.Vulkan;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>Cascaded sun shadow maps on the GPU: what they shadow, how far, and that lit surfaces stay clean.</summary>
[Collection(GpuCollection.Name)]
public sealed partial class ShadowTests
{
    private const RenderFlags Caster = RenderFlags.CastsShadow;

    /// <summary>The view and the wall of the scene along the cascade seams, which <see cref="SeamsScene"/> builds.</summary>
    private const int SeamsWidth = 960,
        SeamsHeight = 540;
    private const float SeamsFov = 50f * MathF.PI / 180f,
        SeamsWallHeight = 16f;

    /// <summary>The sun of the scene along the cascade seams: 30 degrees up from +X.</summary>
    private static readonly float SeamsSunElevation = 30f * MathF.PI / 180f;

    /// <summary>
    /// The height of the wall of the scene along the cascade seams under a sun at <paramref name="sunElevation"/>, in
    /// meters: <see cref="SeamsWallHeight"/> at <see cref="SeamsSunElevation"/>, and so tall at any other elevation
    /// that the shadow of its top falls at the same place on the ground.
    /// </summary>
    private static float SeamsWallHeightUnder(float sunElevation) =>
        SeamsWallHeight * MathF.Tan(sunElevation) / MathF.Tan(SeamsSunElevation);

    /// <summary>The meshes and materials most shadow scenes need.</summary>
    private sealed class Kit
    {
        public required MeshId Box { get; init; }
        public required MeshId Plane { get; init; }
        public required MeshId Sphere { get; init; }
        public required MaterialId Ground { get; init; }
        public required MaterialId White { get; init; }

        public static Kit Create(VulkanRenderer renderer) =>
            new()
            {
                Box = renderer.CreateMesh(Primitives.Box(new(0.5f))),
                Plane = renderer.CreateMesh(Primitives.Plane(1f)),
                Sphere = renderer.CreateMesh(Primitives.Sphere(1f, 48, 24)),
                Ground = renderer.CreateMaterial(
                    MaterialDesc.Color(new(x: 0.6f, y: 0.6f, z: 0.6f, w: 1), roughness: 0.7f) with
                    {
                        Reflectance = 0.3f,
                    }
                ),
                White = renderer.CreateMaterial(
                    MaterialDesc.Color(new(x: 0.8f, y: 0.8f, z: 0.8f, w: 1), roughness: 0.55f)
                ),
            };
    }

    /// <summary>The ground point that the sun direction <paramref name="sun"/> projects <paramref name="point"/> onto.</summary>
    private static Vector3 ShadowOnGround(Vector3 point, Vector3 sun, float groundY)
    {
        var l = Vector3.Normalize(sun);
        return point - l * ((point.Y - groundY) / l.Y);
    }

    /// <summary>
    /// The scene of the box on the ground at <paramref name="ground"/>, lit by <paramref name="sun"/>, a star with almost
    /// no disc, seen through <paramref name="camera"/>. An invisible sphere far toward the sun eclipses part of the ground.
    /// </summary>
    private static RenderSnapshot BoxAndFarSphereScene(
        Kit kit,
        Vector3 sun,
        Quaternion camera,
        float ground,
        Vector3 box
    )
    {
        RenderSnapshot snapshot = Gpu.Snapshot(sun);
        snapshot.Camera.Rotation = camera;
        snapshot.Camera.PreviousRotation = camera;
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: kit.Plane,
                material: kit.Ground,
                position: new(0, ground, -15),
                scale: new(30, 1, 30),
                flags: Caster,
                chainDepth: TestChains.CamerasFrame
            )
        );
        // Turned so that its sunlit +X face looks toward the camera.
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: kit.Box,
                material: kit.White,
                position: box,
                scale: new(1.5f),
                rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitY, -0.5f),
                flags: Caster,
                chainDepth: TestChains.CamerasFrame
            )
        );
        // The analytic term: an invisible sphere of 20 m radius 2.2 km toward the sun from the ground at (28, ground, -10).
        // It stays farther than 2 km from the camera, so it casts a far shadow, an ellipse on the ground 25 m along x and
        // 20 m along z. Its edge passes between the box, which stays lit, and the patch at x = 4, which it covers. A sun
        // with almost no disc keeps that edge sharp; the disc plays no part in the shadow maps.
        Gpu.Star(snapshot: snapshot, angularRadius: 0f);
        snapshot.Instances.Add(
            RenderInstance.Create(
                mesh: kit.Sphere,
                material: kit.White,
                position: new Vector3(28f, ground, -10f) + Vector3.Normalize(sun) * 2_200f,
                rotation: Quaternion.Identity,
                scale: new(20f),
                boundingRadius: 0,
                hemisphere: HemisphereUp.Even,
                chainDepth: TestChains.CamerasFrame,
                flags: RenderFlags.CastsShadow,
                entityIndex: 0,
                part: 0
            )
        );
        return snapshot;
    }

    [Fact]
    public void BoxCastsAShadowOnTheGroundAndTheEclipseTermStillApplies()
    {
        const int width = 960,
            height = 540;
        VulkanRenderer renderer = Gpu.Headless(width: width, height: height);
        try
        {
            var kit = Kit.Create(renderer);
            // The sun is up and to the right, so the box's shadow falls to its left.
            var sun = new Vector3(0.6f, 0.8f, 0f);
            Quaternion camera = Gpu.PitchDown(0.25f);
            const float ground = -3f;
            var box = new Vector3(0, ground + 0.75f, -8);
            // The far sphere's shadow covers the patch at x = 4.
            Vector3 eclipsed = new(4f, ground, -10f);
            RenderSnapshot snapshot = BoxAndFarSphereScene(
                kit: kit,
                sun: sun,
                camera: camera,
                ground: ground,
                box: box
            );

            Capture image = Gpu.RenderAndCapture(renderer: renderer, snapshot: snapshot, name: "shadow-box");
            RenderStats stats = renderer.LastFrameStats;
            stats.ShadowCascades.Should().Be(4);
            stats.ShadowCasters.Should().Be(2);

            Vector2 Pixel(Vector3 p) => Gpu.Project(point: p, cameraRotation: camera, width: width, height: height);
            // The top's shadow lands 1.1 m left of the box center; a little further left it is clear of the box itself.
            Vector3 shadowCenter =
                ShadowOnGround(box + new Vector3(0, 0.75f, 0), sun, ground) - new Vector3(0.25f, 0, 0);
            float shadowed = image.MeanLuma(Pixel(shadowCenter), 2);
            float lit = image.MeanLuma(Pixel(new(-shadowCenter.X, ground, shadowCenter.Z)), 2);
            float litFar = image.MeanLuma(Pixel(new(-3f, ground, -12f)), 2);
            float top = image.MeanLuma(Pixel(box + new Vector3(0, 0.75f, 0)), 2);
            float occluded = image.MeanLuma(Pixel(eclipsed), 2);
            lit.Should().BeGreaterThan(0.35f, "the ground beside the box is in the sun");
            shadowed.Should().BeLessThan(0.5f * lit, "the box shadows the ground beside it");
            shadowed.Should().BeLessThan(0.5f * litFar, "the shadow is darker than lit ground further back");
            top.Should().BeGreaterThan(lit, "the box's top faces the sun more than the ground does");
            occluded
                .Should()
                .BeLessThan(0.5f * lit, "the far sphere's analytic shadow multiplies with the shadow maps");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The scene of the 20 m box at <paramref name="box"/> inside the bounding sphere of an invisible caster, 1 km in
    /// radius and 5 km away, lit by <paramref name="sun"/> and seen through <paramref name="camera"/> with the narrow
    /// view <paramref name="fov"/>.
    /// </summary>
    private static RenderSnapshot BoxInsideAFarCasterScene(
        Kit kit,
        Vector3 sun,
        Vector3 box,
        Quaternion camera,
        float fov
    )
    {
        RenderSnapshot snapshot = Gpu.Snapshot(sun);
        snapshot.Camera.Rotation = camera;
        snapshot.Camera.PreviousRotation = camera;
        snapshot.Camera.VerticalFov = fov;
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: kit.Box,
                material: kit.White,
                position: box,
                scale: new(10f),
                chainDepth: TestChains.CamerasFrame
            )
        );
        snapshot.Instances.Add(
            RenderInstance.Create(
                mesh: kit.Sphere,
                material: kit.White,
                position: new(0, 0, -5_000),
                rotation: Quaternion.Identity,
                scale: new(1_000f),
                boundingRadius: 0,
                hemisphere: HemisphereUp.Even,
                chainDepth: TestChains.CamerasFrame,
                flags: Caster,
                entityIndex: 0,
                part: 0
            )
        );
        return snapshot;
    }

    [Fact]
    public void AnObjectInsideTheBoundingSphereOfAFarCasterIsNotShadowedByIt()
    {
        const int width = 640,
            height = 360;
        const float fov = 0.02f;
        VulkanRenderer renderer = Gpu.Headless(width: width, height: height);
        try
        {
            var kit = Kit.Create(renderer);
            // The sun is up and toward the camera. An invisible caster that is not round, 1 km in radius and 5 km away,
            // holds a 20 m box 500 m below its center, so the caster's center lies toward the sun from the box. A narrow view
            // looks straight at the box.
            var sun = new Vector3(0, 1, 1);
            var box = new Vector3(0, -500, -5_000);
            Quaternion camera = Gpu.PitchDown(MathF.Atan2(500, 5_000));
            RenderSnapshot snapshot = BoxInsideAFarCasterScene(kit: kit, sun: sun, box: box, camera: camera, fov: fov);

            Capture image = Gpu.RenderAndCapture(renderer: renderer, snapshot: snapshot, name: "far-caster-inside");

            // The box's face toward the camera faces the sun at 45 degrees, so the sun lights it.
            float face = image.MeanLuma(
                Gpu.Project(
                    point: box + new Vector3(0, 0, 5f),
                    cameraRotation: camera,
                    width: width,
                    height: height,
                    fov: fov
                ),
                2
            );
            face.Should().BeGreaterThan(0.3f, "a bounding sphere does not shadow what lies inside it");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The scene of the 150 m sphere at <paramref name="center"/> above the ground at <paramref name="ground"/>, lit by the
    /// low <paramref name="sun"/> alone, without ambient light, and seen through <paramref name="camera"/> with the view
    /// <paramref name="fov"/>.
    /// </summary>
    private static RenderSnapshot SphereAboveWideGroundScene(
        Kit kit,
        Vector3 sun,
        Quaternion camera,
        float fov,
        float ground,
        Vector3 center
    )
    {
        RenderSnapshot snapshot = Gpu.Snapshot(sun);
        snapshot.Camera.Rotation = camera;
        snapshot.Camera.PreviousRotation = camera;
        snapshot.Camera.VerticalFov = fov;
        // No ambient light, so that the low sun alone lights the ground and the shadow shows plainly.
        snapshot.Ambient = default;
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: kit.Plane,
                material: kit.Ground,
                position: new(0, ground, -3_000f),
                scale: new(3_000f, 1, 3_000f),
                chainDepth: TestChains.CamerasFrame
            )
        );
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: kit.Sphere,
                material: kit.White,
                position: center,
                scale: new(150f),
                flags: Caster,
                chainDepth: TestChains.CamerasFrame
            )
        );
        return snapshot;
    }

    [Fact]
    public void ACasterInTheShadowMapsAlsoShadowsTheGroundBeyondThemWithItsSphere()
    {
        const int width = 960,
            height = 540;
        const float fov = 40f * MathF.PI / 180f;
        VulkanRenderer renderer = Gpu.Headless(width: width, height: height);
        try
        {
            var kit = Kit.Create(renderer);
            // The camera is 300 m up. The sun is 5 degrees up, behind the camera and to its right. A sphere of 150 m radius,
            // 1.5 km away, stands 150 m above the ground, so it is in the shadow maps. Its shadow falls 1.7 km from it, to the
            // left and away from the camera, about 2.7 km deep: beyond the maps.
            float elevation = 5f * MathF.PI / 180f,
                across = MathF.Cos(elevation) * MathF.Sqrt(0.5f);
            var sun = new Vector3(across, MathF.Sin(elevation), across);
            const float ground = -300f;
            var center = new Vector3(0, ground + 150f, -1_500f);
            Vector3 shadow = center - Vector3.Normalize(sun) * (150f / MathF.Sin(elevation));
            Quaternion camera = Gpu.PitchDown(6f * MathF.PI / 180f);
            RenderSnapshot snapshot = SphereAboveWideGroundScene(
                kit: kit,
                sun: sun,
                camera: camera,
                fov: fov,
                ground: ground,
                center: center
            );

            Capture image = Gpu.RenderAndCapture(
                renderer: renderer,
                snapshot: snapshot,
                name: "mapped-caster-far-shadow"
            );

            Vector2 Pixel(Vector3 p) =>
                Gpu.Project(point: p, cameraRotation: camera, width: width, height: height, fov: fov);

            Gpu.ViewDepth(shadow, camera)
                .Should()
                .BeGreaterThan(ShadowCascades.Distance, "the shadow lies beyond the maps");
            float shadowed = image.MeanLuma(Pixel(shadow), 2);
            float lit = image.MeanLuma(Pixel(new(600f, ground, shadow.Z)), 2);
            lit.Should().BeGreaterThan(0.03f, "the ground away from the shadow is in the low sun");
            shadowed.Should().BeLessThan(0.1f * lit, "the sphere shadows the ground beyond the maps");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // ---- A far shadow of a caster that its light's set does not draw ------------------------------------------
    // The camera, 40 m above the ground, looks level along −Z with a view 0.88 wide per unit of depth and 0.05 high, so
    // that set 0's coarsest box ends 10 m past the view's right edge at 2 km. A large star of 0.1 rad stands overhead
    // and takes set 0. A sphere of 50 km lies 5 m past that box's side, its center 2 km above the ground: it comes within
    // 2 km of the camera, but its light's set does not draw it, so near the right edge it dims the ground through its
    // far shadow alone.

    private const int UndrawnWidth = 880,
        UndrawnHeight = 50;
    private const float UndrawnTanHalfY = 0.05f,
        UndrawnGround = -40f,
        UndrawnSphereRadius = 50_000f;

    /// <summary>The scene of the sphere that its light's set does not draw, and the ground that it dims.</summary>
    private static RenderSnapshot UndrawnSphereScene(Kit kit)
    {
        RenderSnapshot snapshot = Gpu.Snapshot(Vector3.UnitY);
        Gpu.Star(snapshot: snapshot, angularRadius: 0.1f);
        snapshot.Camera.VerticalFov = 2f * MathF.Atan(UndrawnTanHalfY);
        // No ambient light, so that the star alone lights the ground.
        snapshot.Ambient = default;
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: kit.Plane,
                material: kit.Ground,
                position: new(0, UndrawnGround, -2_000f),
                scale: new(6_000f, 1, 6_000f),
                chainDepth: TestChains.CamerasFrame
            )
        );
        float tanHalfX = UndrawnTanHalfY * UndrawnWidth / UndrawnHeight;
        float radius = ShadowCascades
            .BoundingSphere(
                near: ShadowCascades.BlendStart(2),
                far: ShadowCascades.Split(3),
                tanHalfX: tanHalfX,
                tanHalfY: UndrawnTanHalfY
            )
            .Radius;
        // Fit's half extent: the sphere plus the margin of texels on each side.
        float boxSide = radius * ShadowMap.DefaultSize / (ShadowMap.DefaultSize - 2 * ShadowCascades.MarginTexels);
        snapshot.Instances.Add(
            InvisibleCaster(
                kit: kit,
                position: new(boxSide + 5f + UndrawnSphereRadius, UndrawnGround + 2_000f, -1_900f),
                radius: UndrawnSphereRadius
            )
        );
        return snapshot;
    }

    /// <summary>A sphere that casts shadows and that no view draws.</summary>
    private static RenderInstance InvisibleCaster(Kit kit, Vector3 position, float radius) =>
        RenderInstance.Create(
            mesh: kit.Sphere,
            material: kit.White,
            position: position,
            rotation: Quaternion.Identity,
            scale: new(radius),
            boundingRadius: 0,
            hemisphere: HemisphereUp.Along(Vector3.UnitY),
            chainDepth: TestChains.CamerasFrame,
            flags: Caster,
            entityIndex: 0,
            part: 0
        );

    /// <summary>
    /// Renders the scene of the undrawn sphere and gives the luma of the ground at 1.9 km near the view's right edge,
    /// which the sphere dims, and at the left edge, which it does not. Checks that set 0 does not draw the sphere.
    /// </summary>
    private static (float Dimmed, float Lit) UndrawnSphereLumas(
        VulkanRenderer renderer,
        RenderSnapshot snapshot,
        string name
    )
    {
        Capture image = Gpu.RenderAndCapture(renderer: renderer, snapshot: snapshot, name: name);
        PreparedScene scene = renderer.LastScene;
        PreparedInstance sphere = scene.PlacedSpan.ToArray().Single(each => each.Radius > 0.5f * UndrawnSphereRadius);
        ShadowCascades.TakesCaster(sphere.Distance, sphere.Radius).Should().BeTrue("the sphere comes within 2 km");
        (ShadowPass.CascadeMask(scene, sphere) & 0xF).Should().Be(0, "the sphere is beside every box of set 0");
        float fov = 2f * MathF.Atan(UndrawnTanHalfY);
        float edge = 0.99f * UndrawnTanHalfY * UndrawnWidth / UndrawnHeight * 1_900f;
        Vector2 Pixel(float x) =>
            Gpu.Project(point: new(x, UndrawnGround, -1_900f), width: UndrawnWidth, height: UndrawnHeight, fov: fov);
        return (image.MeanLuma(Pixel(edge), 1), image.MeanLuma(Pixel(-edge), 1));
    }

    [Fact]
    public void AFarShadowInTheMapsStaysTheSameWhenAnotherLightsSetGainsACaster()
    {
        VulkanRenderer renderer = Gpu.Headless(width: UndrawnWidth, height: UndrawnHeight, cascadedLights: 2);
        try
        {
            var kit = Kit.Create(renderer);
            RenderSnapshot snapshot = UndrawnSphereScene(kit);
            // Set 1: a dimmer star behind the camera, below the horizon, which lights none of the ground.
            snapshot.Lights.Add(
                Gpu.StarLight(
                    direction: new(0, -0.1f, 1),
                    irradiance: 1,
                    angularRadius: Gpu.StarAngularRadius,
                    color: Gpu.StarColor,
                    chainDepth: TestChains.Root
                )
            );
            (float dimmed, float lit) = UndrawnSphereLumas(renderer, snapshot, "undrawn-sphere");
            // A small caster 500 m behind the camera, which only set 1 draws.
            snapshot.Instances.Add(InvisibleCaster(kit: kit, position: new(0, -20, 500), radius: 1));
            (float dimmedThen, float litThen) = UndrawnSphereLumas(renderer, snapshot, "undrawn-sphere-other-set");

            renderer.LastScene.ShadowCasters.Should().Be(1, "set 1 draws the small caster");
            dimmed.Should().BeLessThan(0.97f * lit, "the sphere's far shadow dims the ground near the right edge");
            litThen.Should().BeApproximately(lit, 1.5f / 255);
            dimmedThen.Should().BeApproximately(dimmed, 1.5f / 255, "set 0 draws no caster, whatever set 1 draws");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void AFarShadowOfACasterThatTheSetDoesNotDrawStaysTheSameWhenTheSetDrawsAnotherCaster()
    {
        VulkanRenderer renderer = Gpu.Headless(width: UndrawnWidth, height: UndrawnHeight);
        try
        {
            var kit = Kit.Create(renderer);
            RenderSnapshot snapshot = UndrawnSphereScene(kit);
            (float dimmed, float lit) = UndrawnSphereLumas(renderer, snapshot, "undrawn-sphere");
            // A small caster on the ground 100 m ahead, which set 0 draws, far from the dimmed ground.
            snapshot.Instances.Add(InvisibleCaster(kit: kit, position: new(0, UndrawnGround + 1, -100), radius: 1));
            (float dimmedThen, float litThen) = UndrawnSphereLumas(renderer, snapshot, "undrawn-sphere-same-set");

            renderer.LastScene.ShadowCasters.Should().Be(1, "set 0 draws the small caster");
            dimmed.Should().BeLessThan(0.97f * lit, "the sphere's far shadow dims the ground near the right edge");
            litThen.Should().BeApproximately(lit, 1.5f / 255);
            dimmedThen
                .Should()
                .BeApproximately(dimmed, 1.5f / 255, "the set does not draw the sphere, whatever else it draws");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The scene of the 40 m box at <paramref name="box"/> on the ground at <paramref name="ground"/>, both casting, lit
    /// by <paramref name="sun"/> and seen through <paramref name="camera"/> with the view <paramref name="fov"/>.
    /// </summary>
    private static RenderSnapshot FarBoxOnGroundScene(
        Kit kit,
        Vector3 sun,
        Quaternion camera,
        float fov,
        float ground,
        Vector3 box
    )
    {
        RenderSnapshot snapshot = Gpu.Snapshot(sun);
        snapshot.Camera.Rotation = camera;
        snapshot.Camera.PreviousRotation = camera;
        snapshot.Camera.VerticalFov = fov;
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: kit.Plane,
                material: kit.Ground,
                position: new(0, ground, -1_500f),
                scale: new(2_500f, 1, 2_500f),
                flags: Caster,
                chainDepth: TestChains.CamerasFrame
            )
        );
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: kit.Box,
                material: kit.White,
                position: box,
                scale: new(40f),
                flags: Caster,
                chainDepth: TestChains.CamerasFrame
            )
        );
        return snapshot;
    }

    [Fact]
    public void TheLastCascadeStillShadowsAtOnePointFiveKilometres()
    {
        const int width = 960,
            height = 540;
        const float fov = MathF.PI / 6f;
        VulkanRenderer renderer = Gpu.Headless(width: width, height: height);
        try
        {
            var kit = Kit.Create(renderer);
            // The camera looks 20 degrees down at a 40 m box 1.5 km away. The sun is 45 degrees up from +X.
            var sun = new Vector3(1f, 1f, 0f);
            Quaternion camera = Gpu.PitchDown(20f * MathF.PI / 180f);
            float ground = -1_500f * MathF.Tan(20f * MathF.PI / 180f);
            var box = new Vector3(0, ground + 20f, -1_500f);
            RenderSnapshot snapshot = FarBoxOnGroundScene(
                kit: kit,
                sun: sun,
                camera: camera,
                fov: fov,
                ground: ground,
                box: box
            );

            Capture image = Gpu.RenderAndCapture(renderer: renderer, snapshot: snapshot, name: "shadow-1500m");
            renderer.LastFrameStats.ShadowCascades.Should().Be(4);

            // The shadow covers the ground from 20 m to 60 m left of the box center.
            var shadowPoint = new Vector3(-40f, ground, -1_500f);
            var litPoint = new Vector3(40f, ground, -1_500f);
            float depth = Gpu.ViewDepth(shadowPoint, camera);
            depth
                .Should()
                .BeInRange(ShadowCascades.Split(2), ShadowCascades.BlendStart(3), "the sample is in the last cascade");
            float shadowed = image.MeanLuma(
                Gpu.Project(point: shadowPoint, cameraRotation: camera, width: width, height: height, fov: fov),
                2
            );
            float lit = image.MeanLuma(
                Gpu.Project(point: litPoint, cameraRotation: camera, width: width, height: height, fov: fov),
                2
            );
            lit.Should().BeGreaterThan(0.3f, "the ground on the sunward side is lit");
            shadowed.Should().BeLessThan(0.5f * lit, "the last cascade shadows at {0:F0} m", depth);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The scene of the two walls on the ground at <paramref name="ground"/>, lit by <paramref name="sun"/> and seen
    /// through <paramref name="camera"/> with the view <paramref name="fov"/>: a 40 m wall from 1.5 km to 3 km straight
    /// ahead, and a short one beyond 2 km to its left.
    /// </summary>
    private static RenderSnapshot TwoWallsScene(Kit kit, Vector3 sun, Quaternion camera, float fov, float ground)
    {
        RenderSnapshot snapshot = Gpu.Snapshot(sun);
        snapshot.Camera.Rotation = camera;
        snapshot.Camera.PreviousRotation = camera;
        snapshot.Camera.VerticalFov = fov;
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: kit.Plane,
                material: kit.Ground,
                position: new(0, ground, -2_500f),
                scale: new(3_000f, 1, 3_000f),
                flags: Caster,
                chainDepth: TestChains.CamerasFrame
            )
        );
        // Its bounding sphere reaches within 1 km of the camera, so it is a caster.
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: kit.Box,
                material: kit.White,
                position: new(0, ground + 20f, -2_250f),
                scale: new(10f, 40f, 1_500f),
                flags: Caster,
                chainDepth: TestChains.CamerasFrame
            )
        );
        // A second wall entirely beyond 2 km is not in the shadow maps. It casts a far shadow instead: the sphere of its
        // bounding radius, 173 m.
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: kit.Box,
                material: kit.White,
                position: new(-600f, ground + 20f, -2_600f),
                scale: new(10f, 40f, 200f),
                flags: Caster,
                chainDepth: TestChains.CamerasFrame
            )
        );
        return snapshot;
    }

    /// <summary>
    /// Checks, at depths from 2 km to 3 km along the long wall, that nothing is shadowed beyond the maps, while the far
    /// wall's sphere still shadows the ground beside it. <paramref name="luma"/> gives the luma of the ground at a point.
    /// </summary>
    private static void AssertOnlyFarShadowsBeyondTheMaps(Func<Vector3, float> luma, Quaternion camera, float ground)
    {
        foreach (float z in (float[])[2_050f, 2_200f, 2_400f, 2_600f, 2_800f, 2_950f])
        {
            var shadowPoint = new Vector3(-40f, ground, -z);
            float depth = Gpu.ViewDepth(shadowPoint, camera);
            depth.Should().BeGreaterThan(ShadowCascades.Distance, "the sample is beyond the maps");
            float shadowed = luma(shadowPoint),
                lit = luma(new(40f, ground, -z));
            MathF
                .Abs(shadowed - lit)
                .Should()
                .BeLessThan(
                    0.02f,
                    "at {0:F0} m, beyond the maps, nothing is shadowed ({1} vs {2})",
                    depth,
                    shadowed,
                    lit
                );
            // 300 m left of the second wall: outside its bounding sphere, inside that sphere's shadow.
            float beside = luma(new(-900f, ground, -2_600f));
            beside
                .Should()
                .BeLessThan(
                    0.5f * lit,
                    "the far wall shadows the ground beside it as a sphere ({0} vs {1})",
                    beside,
                    lit
                );
        }
    }

    [Fact]
    public void ShadowMapsEndAtTwoKilometres()
    {
        const int width = 960,
            height = 540;
        const float fov = 40f * MathF.PI / 180f;
        const float pitch = 10f * MathF.PI / 180f;
        VulkanRenderer renderer = Gpu.Headless(width: width, height: height);
        try
        {
            var kit = Kit.Create(renderer);
            // A 40 m wall runs straight away from the camera from 1.5 km to 3 km. The sun, 30 degrees up from +X,
            // throws its shadow 69 m to the left over its whole length. The camera is 300 m up, looking 10 degrees down.
            var sun = new Vector3(MathF.Cos(MathF.PI / 6f), MathF.Sin(MathF.PI / 6f), 0f);
            Quaternion camera = Gpu.PitchDown(pitch);
            const float ground = -300f;
            RenderSnapshot snapshot = TwoWallsScene(kit: kit, sun: sun, camera: camera, fov: fov, ground: ground);

            Capture image = Gpu.RenderAndCapture(renderer: renderer, snapshot: snapshot, name: "shadow-2km-cutoff");
            renderer.LastFrameStats.ShadowCasters.Should().Be(2, "the wall beyond 2 km is not in the shadow maps");

            float Luma(Vector3 p) =>
                image.MeanLuma(
                    Gpu.Project(point: p, cameraRotation: camera, width: width, height: height, fov: fov),
                    1
                );

            foreach (float z in (float[])[1_550f, 1_600f, 1_650f, 1_700f, 1_750f])
            {
                var shadowPoint = new Vector3(-40f, ground, -z);
                float depth = Gpu.ViewDepth(shadowPoint, camera);
                depth.Should().BeLessThan(ShadowCascades.BlendStart(3), "the sample is inside the maps");
                float shadowed = Luma(shadowPoint),
                    lit = Luma(new(40f, ground, -z));
                shadowed.Should().BeLessThan(0.5f * lit, "the wall shadows the ground at {0:F0} m", depth);
            }

            AssertOnlyFarShadowsBeyondTheMaps(luma: Luma, camera: camera, ground: ground);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The scene of the acne test: wide ground <paramref name="heightAboveGround"/> below the camera, which casts only
    /// when <paramref name="groundCasts"/> is set, and a box that always casts, so that the cascades are drawn. The
    /// whole scene, the camera included, is turned by <paramref name="turn"/> about the camera.
    /// </summary>
    private static RenderSnapshot AcneScene(
        Kit kit,
        Vector3 sun,
        Quaternion camera,
        float heightAboveGround,
        bool groundCasts,
        Quaternion turn
    )
    {
        RenderSnapshot snapshot = Gpu.Snapshot(sun);
        snapshot.Camera.Rotation = Quaternion.Concatenate(camera, turn);
        snapshot.Camera.PreviousRotation = snapshot.Camera.Rotation;
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: kit.Plane,
                material: kit.Ground,
                position: Vector3.Transform(new(0, -heightAboveGround, -1_000f), turn),
                scale: new(1_500f, 1, 1_500f),
                rotation: turn,
                flags: groundCasts ? Caster : RenderFlags.None,
                chainDepth: TestChains.CamerasFrame
            )
        );
        // Something else casts, so the cascades are drawn in both images.
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: kit.Box,
                material: kit.White,
                position: Vector3.Transform(new(-40f, -heightAboveGround + 1f, -30f), turn),
                scale: new(2f),
                rotation: turn,
                flags: Caster,
                chainDepth: TestChains.CamerasFrame
            )
        );
        return snapshot;
    }

    /// <summary>
    /// Checks that the lit ground of <paramref name="reference"/>, in which the ground casts no shadow, is mostly the
    /// view, and that <paramref name="image"/> differs from it in almost none of those pixels.
    /// </summary>
    private static void AssertLitGroundUnchanged(Capture reference, Capture image, string view)
    {
        int width = image.Width,
            height = image.Height;
        int ground = 0,
            differing = 0;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            float expected = reference.Luma(x, y);
            if (expected < 0.15f)
                continue;
            ground++;
            if (MathF.Abs(image.Luma(x, y) - expected) > 2.5f / 255f)
                differing++;
        }

        ground.Should().BeGreaterThan(width * height / 3, "the {0} view is mostly lit ground", view);
        differing
            .Should()
            .BeLessThanOrEqualTo(
                ground / 1000,
                "in the {0} view, lit ground must not change when it casts shadows itself ({1} pixels)",
                view,
                ground
            );
    }

    /// <summary>Checks that the lit ground of <paramref name="image"/> has a small variance in strips across the screen.</summary>
    private static void AssertLitGroundSmooth(Capture image, string view)
    {
        int width = image.Width,
            height = image.Height;
        for (int row = height / 2 + 10; row < height - 4; row += 40)
        {
            float sum = 0,
                sumSquares = 0;
            int count = 0;
            for (int y = row - 2; y <= row + 2; y++)
            for (int x = width / 2; x < width - 40; x++)
            {
                float luma = image.Luma(x, y);
                sum += luma;
                sumSquares += luma * luma;
                count++;
            }

            float mean = sum / count,
                variance = sumSquares / count - mean * mean;
            mean.Should().BeGreaterThan(0.15f, "row {0} of the {1} view is lit ground", row, view);
            variance.Should().BeLessThan(1e-4f, "lit ground at row {0} of the {1} view is smooth", row, view);
        }
    }

    /// <summary>
    /// Ground that casts shadows does not shadow itself where the sun lights it. Seen from the sun, flat ground slopes
    /// along the light's y axis, one axis of the texel grid. With the whole scene turned by 45 degrees about the sun,
    /// the slope runs diagonally across the grid, where the filter's corner texels lie farthest uphill and the
    /// slope-scaled bias, which Vulkan takes from the steeper texel axis, covers the least. Until #235 the cascades
    /// needed both a caster bias of 2.5 and the normal offset there (ter-kn1d). Since #235 the comparison against the
    /// receiver's plane keeps the ground lit: with the plane's slope clamped at a tangent of 2 or less, it took acne.
    /// </summary>
    [Theory]
    [InlineData(20f, 0f)]
    [InlineData(8f, 0f)]
    [InlineData(20f, 45f)]
    [InlineData(8f, 45f)]
    public void LitGroundHasNoAcne(float sunElevationDegrees, float turnDegrees)
    {
        const int width = 960,
            height = 540;
        VulkanRenderer renderer = Gpu.Headless(width: width, height: height);
        try
        {
            var kit = Kit.Create(renderer);
            float elevation = sunElevationDegrees * MathF.PI / 180f,
                azimuth = 140f * MathF.PI / 180f;
            var sun = new Vector3(
                MathF.Sin(azimuth) * MathF.Cos(elevation),
                MathF.Sin(elevation),
                -MathF.Cos(azimuth) * MathF.Cos(elevation)
            );
            var turn = Quaternion.CreateFromAxisAngle(sun, turnDegrees * MathF.PI / 180f);

            // A low and a high view cover every cascade. In the reference the ground casts no shadow, so its lit
            // pixels cannot have acne; with self-shadowing they must come out the same.
            foreach (
                (string name, float heightAboveGround, float pitch) in (ReadOnlySpan<(
                    string Name,
                    float HeightAboveGround,
                    float Pitch
                )>)
                    [("low", 2f, 0.3f), ("high", 120f, 0.35f)]
            )
            {
                Quaternion camera = Gpu.PitchDown(pitch);
                Capture Render(bool groundCasts, string suffix) =>
                    Gpu.RenderAndCapture(
                        renderer: renderer,
                        snapshot: AcneScene(
                            kit: kit,
                            sun: sun,
                            camera: camera,
                            heightAboveGround: heightAboveGround,
                            groundCasts: groundCasts,
                            turn: turn
                        ),
                        name: $"acne-{sunElevationDegrees:F0}-{turnDegrees:F0}-{name}{suffix}"
                    );
                Capture reference = Render(groundCasts: false, suffix: "-reference");
                Capture image = Render(groundCasts: true, suffix: "");
                renderer.LastFrameStats.ShadowCascades.Should().Be(4);
                AssertLitGroundUnchanged(reference, image, name);
                // And the lit ground is smooth: small variance in strips across the screen at several distances.
                AssertLitGroundSmooth(image, name);
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>The floor of <see cref="WallOnFloorScene"/>, 2 m below the camera.</summary>
    private const float WallFloorY = -2f;

    /// <summary>Where the near face of the wall of <see cref="WallOnFloorScene"/> stands along z, 1 m in front of the camera.</summary>
    private const float WallFace = -1f;

    /// <summary>
    /// The scene of the wall on the floor, lit by <paramref name="sun"/> alone, with no ambient light, and seen through
    /// <paramref name="camera"/>. The floor is a slab 1 m thick, as the wheel's floor is, and ends at the wall's far
    /// face. With <paramref name="wall"/> the wall stands on it and both cast; without it, nothing casts, so the sun
    /// lights the whole floor.
    /// </summary>
    /// <remarks>
    /// The slab matters at a grazing sun. The filter reaches 2.5 texels from the lookup, and the normal offset lifts the
    /// lookup only 1 texel, so the lowest taps look below the floor's top. A floor of no thickness that ends at the wall
    /// lets those taps see the sun under its edge; the slab's end face stops them, as the wheel's floor does.
    /// </remarks>
    private static RenderSnapshot WallOnFloorScene(Kit kit, Vector3 sun, Quaternion camera, bool wall)
    {
        const float thickness = 0.3f,
            wallHeight = 5f,
            floorThickness = 1f,
            floorFar = WallFace - thickness,
            floorNear = 10f;
        RenderSnapshot snapshot = Gpu.Snapshot(sun);
        snapshot.Ambient.Intensity = 0;
        snapshot.Camera.Rotation = camera;
        snapshot.Camera.PreviousRotation = camera;
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: kit.Box,
                material: kit.Ground,
                position: new(0, WallFloorY - floorThickness / 2, (floorFar + floorNear) / 2),
                scale: new(20f, floorThickness, floorNear - floorFar),
                flags: wall ? Caster : RenderFlags.None,
                chainDepth: TestChains.CamerasFrame
            )
        );
        if (wall)
            snapshot.Instances.Add(
                Gpu.Instance(
                    mesh: kit.Box,
                    material: kit.White,
                    position: new(0, WallFloorY + wallHeight / 2, WallFace - thickness / 2),
                    scale: new(20f, wallHeight, thickness),
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame
                )
            );
        return snapshot;
    }

    /// <summary>
    /// A wall like the wheel's side walls, 0.3 m thick and 5 m tall, stands on a floor that ends at its far face, with
    /// the sun behind it. The sun grazes the floor at the cosines of demo-exit's spinward room: 0.134 at the floor's crease
    /// after the sun crossed the floor's plane, and 0.025 at the ceiling's crease before (ter-kn1d). The wall's shadow
    /// covers the floor up to its base. A tap of the filter that compared against the floor's plane extrapolated toward the
    /// light, under the wall, saw past the wall and lit a sliver along the base.
    /// </summary>
    [Theory]
    [InlineData(0.134f)]
    [InlineData(0.025f)]
    public void AShadowReachesTheBaseOfAWallOnAFloorThatTheSunGrazes(float sunCosine)
    {
        const int width = 960,
            height = 540;
        VulkanRenderer renderer = Gpu.Headless(width: width, height: height);
        try
        {
            var kit = Kit.Create(renderer);
            Quaternion camera = Gpu.PitchDown(55f * MathF.PI / 180f);
            var sun = new Vector3(0, sunCosine, -MathF.Sqrt(1 - sunCosine * sunCosine));
            RenderSnapshot Scene(bool wall) => WallOnFloorScene(kit: kit, sun: sun, camera: camera, wall: wall);

            renderer.Render(Scene(wall: false), 1f);
            float[] lit = renderer.ReadHdr();
            renderer.Render(Scene(wall: true), 1f);
            float[] shadowed = renderer.ReadHdr();

            // The share of the sun that reaches the floor at each sample, beside the wall's base and out to 0.4 m from it.
            var shares = new List<string>();
            float worst = 0;
            foreach (float x in (float[])[-0.8f, -0.3f, 0.2f, 0.7f])
            foreach (float distance in (float[])[0.02f, 0.05f, 0.1f, 0.15f, 0.2f, 0.25f, 0.4f])
            {
                Vector2 pixel = Gpu.Project(
                    point: new(x, WallFloorY, WallFace + distance),
                    cameraRotation: camera,
                    width: width,
                    height: height
                );
                int green = ((int)pixel.Y * width + (int)pixel.X) * 4 + 1;
                lit[green].Should().BeGreaterThan(0, "the sun lights the floor there without the wall");
                float share = shadowed[green] / lit[green];
                shares.Add($"{share:F3} at {distance} m, x = {x}");
                worst = MathF.Max(worst, share);
            }

            worst
                .Should()
                .BeLessThan(
                    0.05f,
                    "the wall hides the sun from the floor up to its base ({0})",
                    string.Join("; ", shares)
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The scene of the sheet over the ground, seen through <paramref name="camera"/>: ground around
    /// <paramref name="center"/> that does not cast, under a sun 2 degrees from straight above, with no ambient light.
    /// A sheet that only casts hovers <paramref name="gap"/> above <paramref name="center"/>; without
    /// <paramref name="sheet"/> it lies far off the view, so the cascades are drawn in both scenes.
    /// </summary>
    private static RenderSnapshot SheetOverGroundScene(
        Kit kit,
        Quaternion camera,
        Vector3 center,
        float gap,
        bool sheet
    )
    {
        RenderSnapshot snapshot = Gpu.Snapshot(Vector3.Normalize(new(0.03f, 1f, 0.02f)));
        snapshot.Ambient.Intensity = 0;
        snapshot.Camera.Rotation = camera;
        snapshot.Camera.PreviousRotation = camera;
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: kit.Plane,
                material: kit.Ground,
                position: center,
                scale: new(10f, 1, 10f),
                chainDepth: TestChains.CamerasFrame
            )
        );
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: kit.Plane,
                material: kit.White,
                position: sheet ? center + new Vector3(0, gap, 0) : new(-40f, 0, -30f),
                scale: Vector3.One,
                chainDepth: TestChains.CamerasFrame
            ) with
            {
                Flags = RenderFlags.CastsShadow,
            }
        );
        return snapshot;
    }

    /// <summary>
    /// A sheet that only casts hovers 1.2 texels of the first cascade above the ground, under a sun 2 degrees from
    /// straight above (<see cref="SheetOverGroundScene"/>). The normal offset scales with sin(angle to the light), so a lookup on ground that faces the sun
    /// stays on the ground, and the sheet shadows it past the constant bias of half a texel. A full texel of offset
    /// toward the sun would carry the lookup over the sheet.
    /// </summary>
    [Fact]
    public void GroundJustBelowAThinCasterUnderAHighSunIsInItsShadow()
    {
        const int width = 960,
            height = 540;
        VulkanRenderer renderer = Gpu.Headless(width: width, height: height);
        try
        {
            var kit = Kit.Create(renderer);
            Quaternion camera = Gpu.PitchDown(60f * MathF.PI / 180f);
            var center = new Vector3(0, -2, -2 / MathF.Tan(60f * MathF.PI / 180f));
            float gap = 1.2f * Gpu.FirstCascadeTexel(width: width, height: height);
            RenderSnapshot Scene(bool sheet) =>
                SheetOverGroundScene(kit: kit, camera: camera, center: center, gap: gap, sheet: sheet);

            renderer.Render(Scene(sheet: false), 1f);
            float[] lit = renderer.ReadHdr();
            renderer.Render(Scene(sheet: true), 1f);
            float[] shadowed = renderer.ReadHdr();

            foreach (Vector3 offset in (Vector3[])[new(0, 0, 0), new(0.2f, 0, 0), new(-0.2f, 0, 0.15f)])
            {
                Vector2 pixel = Gpu.Project(
                    point: center + offset,
                    cameraRotation: camera,
                    width: width,
                    height: height
                );
                int green = ((int)pixel.Y * width + (int)pixel.X) * 4 + 1;
                lit[green].Should().BeGreaterThan(0, "the sun lights the ground there without the sheet");
                (shadowed[green] / lit[green])
                    .Should()
                    .BeLessThan(0.05f, "the sheet hides the sun from the ground {0} m below it", gap);
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // ---- The roof over the ground ----------------------------------------------------------------------------------
    // A roof slab hangs 100 texels of the first cascade above ground that does not cast, under a sun 2 degrees from
    // straight above. Its edge on the ground runs at 17 degrees to the world's axes, so that it crosses the texel grid at
    // every sub-texel place. The roof spans the camera, which looks down at the ground below it.

    /// <summary>The view of the roof over the ground.</summary>
    private const int RoofWidth = 960,
        RoofHeight = 540;

    /// <summary>The sun of the roof over the ground: 2 degrees from straight above.</summary>
    private static readonly Vector3 RoofSun = Vector3.Normalize(new(0.03f, 1f, 0.02f));

    /// <summary>The camera of the roof over the ground, 2 m above it, which looks 60 degrees down.</summary>
    private static readonly Quaternion RoofCamera = Gpu.PitchDown(60f * MathF.PI / 180f);

    /// <summary>The ground of the roof's scene, and the point of it where the shadow of the roof's edge passes.</summary>
    private static readonly Vector3 RoofEdgeOnGround = new(0, -2f, -2f / MathF.Tan(60f * MathF.PI / 180f));

    /// <summary>The turn of the roof about the vertical, so that its edge crosses the texel grid at every place.</summary>
    private static readonly Quaternion RoofTurn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 17f * MathF.PI / 180f);

    /// <summary>The ground's unit direction from the roof's edge toward the part under the roof.</summary>
    private static readonly Vector3 UnderTheRoof = Vector3.Transform(-Vector3.UnitX, RoofTurn);

    /// <summary>The ground's unit direction along the roof's edge.</summary>
    private static readonly Vector3 AlongTheRoofsEdge = Vector3.Transform(Vector3.UnitZ, RoofTurn);

    /// <summary>
    /// The scene of the roof over the ground, seen through <see cref="RoofCamera"/> with no ambient light. With
    /// <paramref name="roof"/> a slab that only casts hangs <paramref name="roofHeight"/> above the ground, and the sun casts the
    /// shadow of its edge through <see cref="RoofEdgeOnGround"/>. With a <paramref name="slit"/> above 0, a second such slab
    /// faces it across a sunlit strip of the ground that is <paramref name="slit"/> m wide. Without <paramref name="roof"/>
    /// the slabs lie far off the view, so that the cascades are drawn in both scenes.
    /// </summary>
    private static RenderSnapshot RoofOverGroundScene(Kit kit, float roofHeight, bool roof, float slit = 0)
    {
        RenderSnapshot snapshot = Gpu.Snapshot(RoofSun);
        snapshot.Ambient.Intensity = 0;
        snapshot.Camera.Rotation = RoofCamera;
        snapshot.Camera.PreviousRotation = RoofCamera;
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: kit.Plane,
                material: kit.Ground,
                position: RoofEdgeOnGround,
                scale: new(10f, 1, 10f),
                chainDepth: TestChains.CamerasFrame
            )
        );
        snapshot.Instances.Add(
            RoofSlab(kit: kit, roofHeight: roofHeight, roof: roof, edgeOnGround: RoofEdgeOnGround, under: UnderTheRoof)
        );
        if (slit > 0)
            snapshot.Instances.Add(
                RoofSlab(
                    kit: kit,
                    roofHeight: roofHeight,
                    roof: roof,
                    edgeOnGround: RoofEdgeOnGround - UnderTheRoof * slit,
                    under: -UnderTheRoof
                )
            );
        return snapshot;
    }

    /// <summary>
    /// A slab of the roof's scene that only casts, <paramref name="roofHeight"/> above the ground, whose edge's shadow
    /// falls on <paramref name="edgeOnGround"/> and which spans the ground toward <paramref name="under"/> from there. Without
    /// <paramref name="roof"/> it lies far off the view.
    /// </summary>
    private static RenderInstance RoofSlab(Kit kit, float roofHeight, bool roof, Vector3 edgeOnGround, Vector3 under)
    {
        const float length = 20f,
            thickness = 0.3f;
        // The sun casts the slab's lower edge onto the edge on the ground. So that lower edge lies straight toward the
        // sun from it.
        Vector3 lowerEdge = edgeOnGround + RoofSun * (roofHeight / RoofSun.Y);
        Vector3 center = lowerEdge + under * (length / 2) + new Vector3(0, thickness / 2, 0);
        return Gpu.Instance(
            mesh: kit.Box,
            material: kit.White,
            position: roof ? center : new(-60f, 0, -40f),
            scale: new(length, thickness, length),
            rotation: RoofTurn,
            chainDepth: TestChains.CamerasFrame
        ) with
        {
            Flags = RenderFlags.CastsShadow,
        };
    }

    /// <summary>
    /// The share of the sun that reaches the ground of the roof's scene at each of <paramref name="points"/>, in a view of
    /// <see cref="RoofWidth"/> by <see cref="RoofHeight"/> pixels: the green channel with the roof over the green channel
    /// without it. <paramref name="slit"/> is as in <see cref="RoofOverGroundScene"/>.
    /// </summary>
    private static float[] SunSharesUnderTheRoof(
        VulkanRenderer renderer,
        Kit kit,
        float roofHeight,
        Vector3[] points,
        float slit = 0
    )
    {
        renderer.Render(RoofOverGroundScene(kit: kit, roofHeight: roofHeight, roof: false, slit: slit), 1f);
        float[] lit = renderer.ReadHdr();
        renderer.Render(RoofOverGroundScene(kit: kit, roofHeight: roofHeight, roof: true, slit: slit), 1f);
        float[] shadowed = renderer.ReadHdr();
        float[] shares = new float[points.Length];
        for (int i = 0; i < points.Length; i++)
        {
            Vector2 pixel = Gpu.Project(
                point: points[i],
                cameraRotation: RoofCamera,
                width: RoofWidth,
                height: RoofHeight
            );
            int green = ((int)pixel.Y * RoofWidth + (int)pixel.X) * 4 + 1;
            lit[green].Should().BeGreaterThan(0, "the sun lights the ground at {0} without the roof", points[i]);
            shares[i] = shadowed[green] / lit[green];
        }

        return shares;
    }

    /// <summary>
    /// Ground under a roof 100 texels above it takes no sunlight from half a texel inside the shadow of the roof's edge.
    /// The map's edge lies within half a texel of the geometric edge, and the filter's blur lies on the lit side of the
    /// map's edge, so it puts no light under the roof. A symmetric filter that reached 2.5 texels compared
    /// texels past the roof's edge, where the map holds no caster, and let up to half of the sun onto the ground under the
    /// roof: the strip on rect-lamps' window jambs (t8-rjno).
    /// </summary>
    [Fact]
    public void GroundUnderARoofTakesNoSunlightFromHalfATexelInsideTheShadowOfItsEdge()
    {
        VulkanRenderer renderer = Gpu.Headless(width: RoofWidth, height: RoofHeight);
        try
        {
            var kit = Kit.Create(renderer);
            float texel = Gpu.FirstCascadeTexel(width: RoofWidth, height: RoofHeight);
            var points = new List<Vector3>();
            foreach (float inside in (float[])[0.5f, 1f, 1.5f, 2f, 3f, 5f])
            foreach (float along in (float[])[-0.4f, -0.2f, 0f, 0.2f, 0.4f])
                points.Add(RoofEdgeOnGround + UnderTheRoof * (inside * texel) + AlongTheRoofsEdge * along);

            float[] shares = SunSharesUnderTheRoof(
                renderer: renderer,
                kit: kit,
                roofHeight: 100f * texel,
                points: [.. points]
            );

            shares
                .Max()
                .Should()
                .BeLessThan(
                    0.01f,
                    "the roof hides the sun from the ground under it ({0})",
                    string.Join("; ", shares.Select(share => share.ToString("F3")))
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The shadow of a roof's edge 100 texels above the ground takes the sun away up to the geometric edge, and the sun
    /// lights the ground fully from 3 texels outside it: the filter's reach of 2.5 texels plus the half texel of the map's
    /// edge. The filter's blur lies on the lit side. A symmetric filter gave half the sun at the geometric edge.
    /// </summary>
    [Fact]
    public void TheShadowOfARoofsEdgeTakesTheSunAwayAtTheGeometricEdgeAndLightsTheGroundFullyThreeTexelsOutside()
    {
        VulkanRenderer renderer = Gpu.Headless(width: RoofWidth, height: RoofHeight);
        try
        {
            var kit = Kit.Create(renderer);
            float texel = Gpu.FirstCascadeTexel(width: RoofWidth, height: RoofHeight);
            // 32 points along the edge cross about 14 texels at 17 degrees to the grid, so each sub-texel place counts.
            float[] alongs = [.. Enumerable.Range(0, 32).Select(i => (i - 15.5f) * 0.025f)];
            Vector3 At(float inside, float along) =>
                RoofEdgeOnGround + UnderTheRoof * (inside * texel) + AlongTheRoofsEdge * along;
            Vector3[] points =
            [
                .. alongs.Select(along => At(inside: 0f, along: along)),
                .. alongs.Select(along => At(inside: -3f, along: along)),
            ];

            float[] shares = SunSharesUnderTheRoof(
                renderer: renderer,
                kit: kit,
                roofHeight: 100f * texel,
                points: points
            );

            float atTheEdge = shares.Take(alongs.Length).Average();
            float outside = shares.Skip(alongs.Length).Min();
            atTheEdge.Should().BeLessThan(0.1f, "the roof's shadow takes the sun away up to its geometric edge");
            outside.Should().BeGreaterThan(0.99f, "the sun lights the ground 3 texels outside the roof's shadow");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The sun rises over more than one texel outside the shadow of a roof's edge: 1 texel outside, the ground takes
    /// between a quarter and three quarters of the sun on average along the edge. The filter's taps one texel apart give
    /// about half. One bilinear tap gave the full sun there, and its edge showed the texel grid as stair steps that
    /// crawled with a moving caster 5 m from the camera (t8-rjno).
    /// </summary>
    [Fact]
    public void TheSunRisesOverMoreThanOneTexelOutsideTheShadowOfARoofsEdge()
    {
        VulkanRenderer renderer = Gpu.Headless(width: RoofWidth, height: RoofHeight);
        try
        {
            var kit = Kit.Create(renderer);
            float texel = Gpu.FirstCascadeTexel(width: RoofWidth, height: RoofHeight);
            // 32 points along the edge cross about 14 texels at 17 degrees to the grid, so each sub-texel place counts.
            Vector3[] points =
            [
                .. Enumerable
                    .Range(0, 32)
                    .Select(i => RoofEdgeOnGround - UnderTheRoof * texel + AlongTheRoofsEdge * ((i - 15.5f) * 0.025f)),
            ];

            float[] shares = SunSharesUnderTheRoof(
                renderer: renderer,
                kit: kit,
                roofHeight: 100f * texel,
                points: points
            );

            shares
                .Average()
                .Should()
                .BeInRange(
                    0.25f,
                    0.75f,
                    "the sun rises over the filter's reach outside the edge, not within one texel"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A sunlit strip 8 texels wide between the shadows of two roofs keeps the full sun at its center. The filter's blur
    /// takes light from each side of the strip, but only within its reach of 2.5 texels of each edge.
    /// </summary>
    [Fact]
    public void ASunlitStripEightTexelsWideBetweenTwoRoofsKeepsTheFullSunAtItsCenter()
    {
        VulkanRenderer renderer = Gpu.Headless(width: RoofWidth, height: RoofHeight);
        try
        {
            var kit = Kit.Create(renderer);
            float texel = Gpu.FirstCascadeTexel(width: RoofWidth, height: RoofHeight);
            float slit = 8f * texel;
            Vector3[] centers =
            [
                .. Enumerable
                    .Range(0, 9)
                    .Select(i => RoofEdgeOnGround - UnderTheRoof * (slit / 2) + AlongTheRoofsEdge * ((i - 4) * 0.1f)),
            ];

            float[] shares = SunSharesUnderTheRoof(
                renderer: renderer,
                kit: kit,
                roofHeight: 100f * texel,
                points: centers,
                slit: slit
            );

            shares
                .Min()
                .Should()
                .BeGreaterThan(
                    0.99f,
                    "the sun lights the middle of the strip fully ({0})",
                    string.Join("; ", shares.Select(share => share.ToString("F3")))
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // ---- The jamb under a roof's edge ------------------------------------------------------------------------------
    // A side face of a wall ends right under the edge of a roof, as the jamb of a ship's window ends at the hull's outer
    // face (t1-gout). The sun stands 20 degrees from straight above, toward the face, so the light's x axis is the world's
    // x and the roof's edge runs along the texel grid. The edge stands at a chosen place within its texel. A turn of the
    // whole scene about the sun's direction, through the foot of the edge on the face, turns the edge against the grid and
    // keeps every ray to the sun, so each point keeps its depth inside the roof's shadow.

    /// <summary>The sun of the jamb under a roof's edge: 20 degrees from straight above, toward +Z.</summary>
    private static readonly Vector3 JambSun = new(
        0,
        MathF.Cos(20f * MathF.PI / 180f),
        MathF.Sin(20f * MathF.PI / 180f)
    );

    /// <summary>The heights on the jamb's face where the tests read the sun, which spread along the roof's edge.</summary>
    private static readonly float[] JambHeights = [.. Enumerable.Range(0, 11).Select(i => (i - 5) * 0.05f)];

    /// <summary>
    /// A place of the jamb's scene: <paramref name="point"/> turned by <paramref name="turn"/> about the sun's direction
    /// through the foot of the roof's edge on the face, (<paramref name="edgeX"/>, 0, −1).
    /// </summary>
    private static Vector3 OnTheTurnedJamb(Vector3 point, float edgeX, Quaternion turn)
    {
        var foot = new Vector3(edgeX, 0, -1f);
        return foot + Vector3.Transform(point - foot, turn);
    }

    /// <summary>
    /// The jamb's scene, with no ambient light: a block that does not cast, whose face lies 1 m before the camera and ends
    /// at x = <paramref name="edgeX"/>. With <paramref name="roof"/>, a slab that only casts covers x below
    /// <paramref name="edgeX"/>, 0.8 m to 1 m up, and hides the whole face from the sun. Both turn by
    /// <paramref name="turn"/> (<see cref="OnTheTurnedJamb"/>).
    /// </summary>
    private static RenderSnapshot JambUnderARoofScene(Kit kit, float edgeX, bool roof, Quaternion turn) =>
        JambUnderACasterScene(
            kit: kit,
            edgeX: edgeX,
            casterCenter: roof
                ? OnTheTurnedJamb(point: new(edgeX - 1.5f, 0.9f, -1f), edgeX: edgeX, turn: turn)
                : new(-60f, 0, -40f),
            casterSize: new(3f, 0.2f, 4f),
            turn: turn
        );

    /// <summary>
    /// The jamb's scene of <see cref="JambUnderARoofScene"/> with a slab that only casts at
    /// <paramref name="casterCenter"/>, of <paramref name="casterSize"/>, turned by <paramref name="turn"/>.
    /// </summary>
    private static RenderSnapshot JambUnderACasterScene(
        Kit kit,
        float edgeX,
        Vector3 casterCenter,
        Vector3 casterSize,
        Quaternion turn
    )
    {
        RenderSnapshot snapshot = Gpu.Snapshot(JambSun);
        snapshot.Ambient.Intensity = 0;
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: kit.Box,
                material: kit.White,
                position: OnTheTurnedJamb(point: new(edgeX - 0.25f, 0, -1.05f), edgeX: edgeX, turn: turn),
                scale: new(0.5f, 0.6f, 0.1f),
                rotation: turn,
                chainDepth: TestChains.CamerasFrame
            )
        );
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: kit.Box,
                material: kit.White,
                position: casterCenter,
                scale: casterSize,
                rotation: turn,
                chainDepth: TestChains.CamerasFrame
            ) with
            {
                Flags = RenderFlags.CastsShadow,
            }
        );
        return snapshot;
    }

    /// <summary>
    /// The share of the sun on the jamb's face at each of <paramref name="insides"/>, in texels of the first cascade inside
    /// the roof's edge at <paramref name="edgeX"/>, at each of <see cref="JambHeights"/>, with the scene turned by
    /// <paramref name="turn"/>: the green channel with the roof over the green channel without it.
    /// </summary>
    private static float[] SunSharesOnTheJamb(
        VulkanRenderer renderer,
        Kit kit,
        float edgeX,
        float[] insides,
        Quaternion turn
    )
    {
        float texel = Gpu.FirstCascadeTexel(width: RoofWidth, height: RoofHeight);
        Vector3[] points =
        [
            .. insides.SelectMany(inside =>
                JambHeights.Select(height =>
                    OnTheTurnedJamb(point: new(edgeX - inside * texel, height, -1f), edgeX: edgeX, turn: turn)
                )
            ),
        ];
        return SunSharesOnTheJamb(
            renderer: renderer,
            open: JambUnderARoofScene(kit: kit, edgeX: edgeX, roof: false, turn: turn),
            covered: JambUnderARoofScene(kit: kit, edgeX: edgeX, roof: true, turn: turn),
            points: points
        );
    }

    /// <summary>
    /// The share of the sun on the jamb's face at each of <paramref name="points"/>: the green channel of
    /// <paramref name="covered"/> over the green channel of <paramref name="open"/>, the same scene without its caster.
    /// </summary>
    private static float[] SunSharesOnTheJamb(
        VulkanRenderer renderer,
        RenderSnapshot open,
        RenderSnapshot covered,
        Vector3[] points
    )
    {
        renderer.Render(open, 1f);
        float[] lit = renderer.ReadHdr();
        renderer.Render(covered, 1f);
        float[] shadowed = renderer.ReadHdr();
        return
        [
            .. points.Select(point =>
            {
                Vector2 pixel = Gpu.Project(point: point, width: RoofWidth, height: RoofHeight);
                int green = ((int)pixel.Y * RoofWidth + (int)pixel.X) * 4 + 1;
                lit[green].Should().BeGreaterThan(0, "the sun lights the jamb at {0} without the caster", point);
                return shadowed[green] / lit[green];
            }),
        ];
    }

    /// <summary>
    /// The largest share of the sun on the jamb 0.1 to 0.4 texels inside the roof's edge, at each of ten places of the edge
    /// within its texel, from x = 5 texels to 5.9, with the scene turned by <paramref name="turnDegrees"/> about the sun.
    /// </summary>
    private static (float Most, string Shares) MostSunUnderTheRoofsEdge(float turnDegrees)
    {
        VulkanRenderer renderer = Gpu.Headless(width: RoofWidth, height: RoofHeight);
        try
        {
            var kit = Kit.Create(renderer);
            float texel = Gpu.FirstCascadeTexel(width: RoofWidth, height: RoofHeight);
            var turn = Quaternion.CreateFromAxisAngle(Vector3.Normalize(JambSun), turnDegrees * MathF.PI / 180f);
            var shares = new List<string>();
            float most = 0;
            // The grid passes through the camera, the origin of its frame, so x = (5 + place) texels puts the edge's foot
            // at that place within its texel.
            foreach (float place in Enumerable.Range(0, 10).Select(i => i * 0.1f))
            {
                float[] atPlace = SunSharesOnTheJamb(
                    renderer: renderer,
                    kit: kit,
                    edgeX: (5 + place) * texel,
                    insides: [0.1f, 0.25f, 0.4f],
                    turn: turn
                );
                most = MathF.Max(most, atPlace.Max());
                shares.Add($"{place:F1}: {atPlace.Max():F3}");
            }

            return (most, string.Join("; ", shares));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A wall's side face that ends under a roof's edge takes no sunlight up to that edge, wherever the edge stands within
    /// its texel. The map's edge lay up to half a texel inside the roof's, and the strip between them took up to a quarter
    /// of the sun: the line on the cabin's window jambs at 1800 × 1008 (t1-gout).
    /// </summary>
    [Fact]
    public void AWallsSideFaceUnderARoofsEdgeTakesNoSunlightWhereverTheEdgeStandsWithinItsTexel()
    {
        (float most, string shares) = MostSunUnderTheRoofsEdge(turnDegrees: 0);

        most.Should()
            .BeLessThan(
                0.02f,
                "the roof hides the sun from the jamb under it at every place of its edge ({0})",
                shares
            );
    }

    /// <summary>
    /// A wall's side face under a roof's edge at an angle to the texel grid takes no sunlight up to that edge. Along such
    /// an edge the map's staircase lies inside the real edge by up to half a texel at 45 degrees, as along the grid, and
    /// by less at other angles (t1-gout).
    /// </summary>
    [Theory]
    [InlineData(45f)]
    [InlineData(17f)]
    public void AWallsSideFaceUnderARoofsEdgeAtAnAngleToTheTexelGridTakesNoSunlight(float turnDegrees)
    {
        (float most, string shares) = MostSunUnderTheRoofsEdge(turnDegrees: turnDegrees);

        most.Should()
            .BeLessThan(
                0.02f,
                "the roof hides the sun from the jamb under its edge at {0} degrees to the grid ({1})",
                turnDegrees,
                shares
            );
    }

    /// <summary>
    /// A strip one texel wide along the texel grid lets a third of the sun through under its middle: the limit of the
    /// lit side's rule for a caster that covers the filter only partly (t1-gout, "A stated limit of the rule"). The 4
    /// comparisons per axis see the strip's one texel in 4, so the lookup is lit by 3/4, and the share rises from the lit
    /// fraction 5/8 to 1 over the last 3/8. Under a rule that starts at one half the share was a half. The strip spans
    /// x = 4 to 5 texels, on texel borders, so it holds exactly the one texel whose center lies at 4.5 texels. The light's
    /// x axis is the world's x, so the normal offset, along the face's normal +Z, moves no lookup across the strip.
    /// </summary>
    [Fact]
    public void AStripOneTexelWideLetsAThirdOfTheSunThroughUnderItsMiddle()
    {
        VulkanRenderer renderer = Gpu.Headless(width: RoofWidth, height: RoofHeight);
        try
        {
            var kit = Kit.Create(renderer);
            float texel = Gpu.FirstCascadeTexel(width: RoofWidth, height: RoofHeight);
            float middle = 4.5f * texel,
                edgeX = middle + 0.25f;
            RenderSnapshot Scene(Vector3 casterCenter) =>
                JambUnderACasterScene(
                    kit: kit,
                    edgeX: edgeX,
                    casterCenter: casterCenter,
                    casterSize: new(texel, 0.2f, 4f),
                    turn: Quaternion.Identity
                );
            float[] shares = SunSharesOnTheJamb(
                renderer: renderer,
                open: Scene(casterCenter: new(-60f, 0, -40f)),
                covered: Scene(casterCenter: new(middle, 0.9f, -1f)),
                points: [.. JambHeights.Select(height => new Vector3(middle, height, -1f))]
            );

            shares
                .Should()
                .AllSatisfy(share =>
                    share
                        .Should()
                        .BeApproximately(
                            1f / 3f,
                            0.03f,
                            "the filter sees the strip in one texel of 4 ({0})",
                            string.Join("; ", shares.Select(value => value.ToString("F3")))
                        )
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // ---- The wall along the cascade seams ------------------------------------------------------------------------
    // A wall 16 m tall and 4 m thick runs straight away from 20 m to 440 m. The sun, 30 degrees up from +X, throws a
    // 28 m shadow to its left, through the cascade seams at about 51 m, 109 m and 277 m. Every sample is compared with the
    // same pixel rendered without the wall.

    /// <summary>
    /// The scene of the seams: the ground <paramref name="cameraHeight"/> below a camera looking down by
    /// <paramref name="pitch"/>, under a sun at <paramref name="sunElevation"/> up from +X, and with
    /// <paramref name="wall"/> the wall at <paramref name="wallX"/>, <see cref="SeamsWallHeightUnder"/> tall.
    /// </summary>
    private static RenderSnapshot SeamsScene(
        Kit kit,
        float cameraHeight,
        float pitch,
        float wallX,
        bool wall,
        float sunElevation
    )
    {
        Quaternion camera = Gpu.PitchDown(pitch);
        RenderSnapshot snapshot = Gpu.Snapshot(new Vector3(MathF.Cos(sunElevation), MathF.Sin(sunElevation), 0f));
        float wallHeight = SeamsWallHeightUnder(sunElevation);
        snapshot.Camera.Rotation = camera;
        snapshot.Camera.PreviousRotation = camera;
        snapshot.Camera.VerticalFov = SeamsFov;
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: kit.Plane,
                material: kit.Ground,
                position: new(0, -cameraHeight, -400f),
                scale: new(800f, 1, 800f),
                flags: Caster,
                chainDepth: TestChains.CamerasFrame
            )
        );
        if (wall)
            snapshot.Instances.Add(
                Gpu.Instance(
                    mesh: kit.Box,
                    material: kit.White,
                    position: new(wallX, -cameraHeight + wallHeight / 2, -230f),
                    scale: new(4f, wallHeight, 420f),
                    flags: Caster,
                    chainDepth: TestChains.CamerasFrame
                )
            );
        return snapshot;
    }

    /// <summary>Renders the scene of the seams with the wall, then without it as the reference.</summary>
    private static (Capture Image, Capture Reference) RenderSeams(
        VulkanRenderer renderer,
        Kit kit,
        string name,
        float cameraHeight,
        float pitch,
        float wallX
    ) =>
        (
            Gpu.RenderAndCapture(
                renderer: renderer,
                snapshot: SeamsScene(
                    kit: kit,
                    cameraHeight: cameraHeight,
                    pitch: pitch,
                    wallX: wallX,
                    wall: true,
                    sunElevation: SeamsSunElevation
                ),
                name: name
            ),
            Gpu.RenderAndCapture(
                renderer: renderer,
                snapshot: SeamsScene(
                    kit: kit,
                    cameraHeight: cameraHeight,
                    pitch: pitch,
                    wallX: wallX,
                    wall: false,
                    sunElevation: SeamsSunElevation
                ),
                name: name + "-reference"
            )
        );

    /// <summary>
    /// From 20 m up, looking 12 degrees down, with the wall to the right: checks the shadow side from 30 m to 420 m, and
    /// that the samples cross every seam.
    /// </summary>
    private static void AssertShadowContinuesAcrossSeams(VulkanRenderer renderer, Kit kit)
    {
        Quaternion low = Gpu.PitchDown(12f * MathF.PI / 180f);
        const float rightWall = 8f;
        float shadowCenterX = rightWall - 2f - 0.5f * SeamsWallHeight / MathF.Tan(SeamsSunElevation);
        (Capture image, Capture reference) = RenderSeams(
            renderer: renderer,
            kit: kit,
            name: "shadow-seams",
            cameraHeight: 20f,
            pitch: 12f * MathF.PI / 180f,
            wallX: rightWall
        );
        int seamsCrossed = 0;
        float previousDepth = 0;
        for (float z = 30f; z <= 420f; z += 2.5f)
        {
            var point = new Vector3(shadowCenterX, -20f, -z);
            Vector2 pixel = Gpu.Project(
                point: point,
                cameraRotation: low,
                width: SeamsWidth,
                height: SeamsHeight,
                fov: SeamsFov
            );
            float depth = Gpu.ViewDepth(point, low);
            for (int i = 0; i < ShadowCascades.Count - 1; i++)
                seamsCrossed += previousDepth < ShadowCascades.Split(i) && depth >= ShadowCascades.Split(i) ? 1 : 0;
            previousDepth = depth;
            image
                .Luma(pixel)
                .Should()
                .BeLessThan(0.5f * reference.Luma(pixel), "the wall's shadow continues at view depth {0:F1} m", depth);
        }

        seamsCrossed.Should().Be(3, "the samples cross every seam between cascades");
    }

    /// <summary>
    /// From 60 m up, looking 25 degrees down, with the wall to the left so that its sunlit face looks at the camera:
    /// checks that the ground in front of that face is as bright as without the wall, in the coarse last cascade too.
    /// </summary>
    private static void AssertSunlitSideUnchanged(VulkanRenderer renderer, Kit kit)
    {
        // No bias or filter part may darken lit ground in front of a sunlit face, here in the coarse last cascade too,
        // where a texel spans meters.
        Quaternion high = Gpu.PitchDown(25f * MathF.PI / 180f);
        const float leftWall = -8f;
        (Capture side, Capture sideReference) = RenderSeams(
            renderer: renderer,
            kit: kit,
            name: "shadow-sunlit-side",
            cameraHeight: 60f,
            pitch: 25f * MathF.PI / 180f,
            wallX: leftWall
        );
        foreach (float z in (float[])[80f, 150f, 250f, 320f, 400f])
        foreach (float distance in (float[])[1.5f, 3f, 6f])
        {
            var point = new Vector3(leftWall + 2f + distance, -60f, -z);
            Vector2 pixel = Gpu.Project(
                point: point,
                cameraRotation: high,
                width: SeamsWidth,
                height: SeamsHeight,
                fov: SeamsFov
            );
            float lit = side.Luma(pixel),
                expected = sideReference.Luma(pixel);
            MathF
                .Abs(lit - expected)
                .Should()
                .BeLessThan(
                    0.01f,
                    "{0} m in front of the sunlit face at view depth {1:F0} m the ground is as bright as without the wall ({2} vs {3})",
                    distance,
                    Gpu.ViewDepth(point, high),
                    lit,
                    expected
                );
        }
    }

    [Fact]
    public void ShadowIsContinuousAcrossCascadeSeamsAndDoesNotCreepOntoTheSunlitSide()
    {
        VulkanRenderer renderer = Gpu.Headless(width: SeamsWidth, height: SeamsHeight);
        try
        {
            var kit = Kit.Create(renderer);
            AssertShadowContinuesAcrossSeams(renderer, kit);
            AssertSunlitSideUnchanged(renderer, kit);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The lit fraction of the cascades' filter at which the sun's share starts to rise, DoubtfulLitFraction in
    /// shadows.glsl: one half, plus the half texel by which the map's edge can lie inside a caster's, at the 4 taps' change
    /// of a quarter per texel.
    /// </summary>
    private const float CascadeDoubtfulLitFraction = 0.5f + 0.5f / 4f;

    /// <summary>
    /// The wall's shadow on the ground has its outer edge at nearly the same place on both sides of each seam between two
    /// cascades. Each side's place comes from one cascade alone: the near side ends before the seam's blend band, and the
    /// far side lies past the seam. A lookup u texels past the map's edge is lit by 1/2 + u / 4, so the sun's share,
    /// which rises from the lit fraction D to 1, crosses one half 2 D texels past the map's edge, in each cascade's own
    /// texels. So the place where the share crosses one half moves by about 2 D (b − a) between a finer texel a and a
    /// coarser texel b, plus the rounding of the two maps' edges, up to (a + b) / 2. Texels map to the ground only
    /// roughly: the low sun stretches them along its direction, and the normal offset moves the lookup back. The
    /// bound, 2 D b and a pixel's width on the ground, is the bound of one coarser texel under D = 1/2, grown with the
    /// rule. It holds at this scene's phase of the grids, not at every phase: at seam 2 (a = 0.259 m, b = 1.865 m) the
    /// step was 1.982 m under D = 1/2 against 2.346 m, and is 2.564 m under D = 5/8 against 2.812 m, a margin of
    /// 0.248 m, while the worst rounding could add up to 1.062 m (t1-gout).
    /// It holds under suns 30°, 20° and 12° up. The wall's height follows the sun, so its shadow's edge stays in place.
    /// Under a low sun a texel stretches along the ground, so an offset that moves each lookup across the map moves the
    /// edge far: a normal offset of 3 texels in place of the slope-scaled bias stepped by 0.573 m at the first seam
    /// under a sun 12° up (#235).
    /// </summary>
    [Theory]
    [InlineData(30f)]
    [InlineData(20f)]
    [InlineData(12f)]
    public void TheEdgeOfAShadowDoesNotStepWhereTwoCascadesMeet(float sunElevationDegrees)
    {
        float sunElevation = sunElevationDegrees * MathF.PI / 180f;
        // The shadow of the wall's top on its far side from the sun, at the same place under every sun.
        float edgeX = SeamEdgeWallX - 2f - SeamsWallHeight / MathF.Tan(SeamsSunElevation);
        float pixelAngle = 2f * MathF.Tan(SeamsFov / 2) / SeamsHeight;
        VulkanRenderer renderer = Gpu.Headless(width: SeamsWidth, height: SeamsHeight);
        try
        {
            var kit = Kit.Create(renderer);
            float[] lit = SeamEdgeImage(renderer: renderer, kit: kit, wall: false, sunElevation: sunElevation);
            float[] shadowed = SeamEdgeImage(renderer: renderer, kit: kit, wall: true, sunElevation: sunElevation);
            ShadowCascadeArray cascades = renderer.LastScene.CascadeSets[0];
            float Crossing(float depth, float texel) =>
                SeamsEdgeCrossing(lit: lit, shadowed: shadowed, edgeX: edgeX, depth: depth, texel: texel);

            for (int seam = 0; seam < ShadowCascades.Count - 1; seam++)
            {
                float coarser = cascades[seam + 1].TexelSize;
                float nearDepth = ShadowCascades.BlendStart(seam) - 1f,
                    farDepth = ShadowCascades.Split(seam) + 1f;
                float near = Crossing(nearDepth, coarser),
                    far = Crossing(farDepth, coarser);
                float pixel = farDepth * pixelAngle;

                TestContext.Current.TestOutputHelper?.WriteLine(
                    $"seam {seam}: {near:F3} m before, {far:F3} m past, texel {coarser:F3} m"
                );
                near.Should().NotBe(float.NaN, "the shadow's edge crosses the ground before seam {0}", seam);
                far.Should().NotBe(float.NaN, "the shadow's edge crosses the ground past seam {0}", seam);
                MathF
                    .Abs(far - near)
                    .Should()
                    .BeLessThan(
                        2f * CascadeDoubtfulLitFraction * coarser + pixel,
                        "the edge keeps its place across seam {0}: {1:F3} m before it and {2:F3} m past it, texel {3:F3} m",
                        seam,
                        near,
                        far,
                        coarser
                    );
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>The camera's height over the ground in the seams scene of the shadow's edge, in meters.</summary>
    private const float SeamEdgeCameraHeight = 20f;

    /// <summary>The x of the wall in the seams scene of the shadow's edge, in meters.</summary>
    private const float SeamEdgeWallX = 8f;

    /// <summary>The camera's pitch below the horizon in the seams scene of the shadow's edge, 12 degrees.</summary>
    private static readonly float SeamEdgePitch = 12f * MathF.PI / 180f;

    /// <summary>
    /// The HDR image of the seams scene of the shadow's edge, with or without the <paramref name="wall"/>, under a sun
    /// at <paramref name="sunElevation"/>.
    /// </summary>
    private static float[] SeamEdgeImage(VulkanRenderer renderer, Kit kit, bool wall, float sunElevation)
    {
        renderer.Render(
            SeamsScene(
                kit: kit,
                cameraHeight: SeamEdgeCameraHeight,
                pitch: SeamEdgePitch,
                wallX: SeamEdgeWallX,
                wall: wall,
                sunElevation: sunElevation
            ),
            1f
        );
        return renderer.ReadHdr();
    }

    /// <summary>
    /// Where the sun's share on the ground of the seams scene first reaches one half, searched from 16 texels inside
    /// the shadow's edge at <paramref name="edgeX"/>, or from just outside the wall's shaded face, outward to the lit
    /// side, in steps of a sixteenth of <paramref name="texel"/>, at view depth <paramref name="depth"/>. NaN when the
    /// share never reaches one half.
    /// </summary>
    private static float SeamsEdgeCrossing(float[] lit, float[] shadowed, float edgeX, float depth, float texel)
    {
        const float height = SeamEdgeCameraHeight;
        float step = texel / 16f;
        float start = MathF.Min(edgeX + 16f * texel, SeamEdgeWallX - 2.5f);
        for (float x = start; x > edgeX - 16f * texel; x -= step)
        {
            var ground = new Vector3(
                x,
                -height,
                -(depth - height * MathF.Sin(SeamEdgePitch)) / MathF.Cos(SeamEdgePitch)
            );
            Vector2 pixel = Gpu.Project(
                point: ground,
                cameraRotation: Gpu.PitchDown(SeamEdgePitch),
                width: SeamsWidth,
                height: SeamsHeight,
                fov: SeamsFov
            );
            int green = ((int)pixel.Y * SeamsWidth + (int)pixel.X) * 4 + 1;
            if (shadowed[green] / lit[green] >= 0.5f)
                return x;
        }
        return float.NaN;
    }

    /// <summary>
    /// The scene of the moving pole on the ground at <paramref name="ground"/>, lit by <paramref name="sun"/> and seen
    /// through <paramref name="camera"/>: an invisible caster that moved from x = -3 to x = +3 during the tick.
    /// </summary>
    private static RenderSnapshot MovingPoleScene(Kit kit, Vector3 sun, Quaternion camera, float ground)
    {
        RenderSnapshot snapshot = Gpu.Snapshot(sun);
        snapshot.Camera.Rotation = camera;
        snapshot.Camera.PreviousRotation = camera;
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: kit.Plane,
                material: kit.Ground,
                position: new(0, ground, -10f),
                scale: new(20f, 1, 20f),
                flags: Caster,
                chainDepth: TestChains.CamerasFrame
            )
        );
        // An invisible caster (CastsShadow without Visible): only its shadow shows where it is. It moved from
        // x = -3 to x = +3 during the tick.
        var pole = RenderInstance.Create(
            mesh: kit.Box,
            material: kit.White,
            position: new(3f, ground + 1.5f, -8f),
            rotation: Quaternion.Identity,
            scale: new(1f, 3f, 1f),
            boundingRadius: 0f,
            hemisphere: HemisphereUp.Along(Vector3.UnitY),
            chainDepth: TestChains.CamerasFrame,
            flags: Caster
        );
        pole.PreviousPosition = new(-3f, ground + 1.5f, -8f);
        snapshot.Instances.Add(pole);
        return snapshot;
    }

    [Fact]
    public void CastersAreInterpolatedLikeEverythingElse()
    {
        const int width = 640,
            height = 360;
        VulkanRenderer renderer = Gpu.Headless(width: width, height: height);
        try
        {
            var kit = Kit.Create(renderer);
            var sun = new Vector3(0f, 1f, 0.3f);
            Quaternion camera = Gpu.PitchDown(0.5f);
            const float ground = -4f;
            RenderSnapshot snapshot = MovingPoleScene(kit: kit, sun: sun, camera: camera, ground: ground);

            Capture start = Gpu.RenderAndCapture(
                renderer: renderer,
                snapshot: snapshot,
                name: "shadow-caster-alpha0",
                alpha: 0f
            );
            Capture end = Gpu.RenderAndCapture(
                renderer: renderer,
                snapshot: snapshot,
                name: "shadow-caster-alpha1",
                alpha: 1f
            );
            renderer.LastFrameStats.VisibleInstances.Should().Be(1, "the pole is not Visible");
            renderer.LastFrameStats.ShadowCasters.Should().Be(2, "the pole casts a shadow all the same");

            Vector2 Pixel(float x) =>
                Gpu.Project(
                    point: ShadowOnGround(new(x, ground + 1.5f, -8f), sun, ground),
                    cameraRotation: camera,
                    width: width,
                    height: height
                );

            start
                .Luma(Pixel(-3f))
                .Should()
                .BeLessThan(0.5f * end.Luma(Pixel(-3f)), "at alpha 0 the shadow is at the previous position");
            end.Luma(Pixel(3f))
                .Should()
                .BeLessThan(0.5f * start.Luma(Pixel(3f)), "at alpha 1 the shadow is at the current position");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The boxes of the caster selection, each with what the selection does with it: casters near, behind and far, one
    /// that is not a caster, one beyond 2 km, and casters with nothing to cast.
    /// </summary>
    private static RenderSnapshot CasterSelectionScene(Kit kit)
    {
        RenderSnapshot snapshot = Gpu.Snapshot(new(0.2f, 1f, 0.1f));

        RenderInstance Box(Vector3 position, RenderFlags flags) =>
            RenderInstance.Create(
                mesh: kit.Box,
                material: kit.White,
                position: position,
                rotation: Quaternion.Identity,
                scale: Vector3.One,
                boundingRadius: 0f,
                hemisphere: HemisphereUp.Along(Vector3.UnitY),
                chainDepth: TestChains.CamerasFrame,
                flags: flags
            );

        snapshot.Instances.Add(Box(new(0, 0, -10), RenderFlags.Visible | Caster)); // selected
        snapshot.Instances.Add(Box(new(2, 0, -10), Caster)); // invisible but casting: selected
        snapshot.Instances.Add(Box(new(-2, 0, -10), RenderFlags.Visible)); // not a caster
        snapshot.Instances.Add(Box(new(0, 0, 15), RenderFlags.Visible | Caster)); // behind the camera: selected
        snapshot.Instances.Add(Box(new(0, -50, -1_000), RenderFlags.Visible | Caster)); // 1 km: only the last cascade
        snapshot.Instances.Add(Box(new(0, 0, -2_100), RenderFlags.Visible | Caster)); // beyond 2 km: not selected
        RenderInstance large = Box(new(0, 0, -2_100), RenderFlags.Visible | Caster); // its sphere reaches within 2 km
        large.Scale = new(300f);
        snapshot.Instances.Add(large);
        RenderInstance meshless = Box(new(1, 0, -10), RenderFlags.Visible | Caster); // MeshId.None: nothing to cast
        meshless.Mesh = MeshId.None;
        snapshot.Instances.Add(meshless);
        RenderInstance flat = Box(new(-1, 0, -10), Caster); // no volume: nothing to cast
        flat.Scale = new(1f, 0f, 1f);
        snapshot.Instances.Add(flat);
        return snapshot;
    }

    [Fact]
    public void CastersAreSelectedByDistanceFromTheCameraAndCulledPerCascade()
    {
        VulkanRenderer renderer = Gpu.Headless(width: 320, height: 180);
        try
        {
            var kit = Kit.Create(renderer);
            renderer.Render(CasterSelectionScene(kit), 1f);
            RenderStats stats = renderer.LastFrameStats;
            stats.ShadowCasters.Should().Be(5);
            stats.ShadowCascades.Should().Be(4);
            Enumerable
                .Range(0, ShadowCascades.Count)
                .Sum(i => CountInstances(renderer.LastScene, i))
                .Should()
                .Be(stats.ShadowInstances);

            // Which cascades hold the caster at 1 km: the last one only.
            PreparedScene scene = renderer.LastScene;
            for (int i = 0; i < ShadowCascades.Count; i++)
            {
                bool holds = InstancesOf(scene, i).Any(instance => MathF.Abs(instance.ModelRow2.W + 1_000f) < 1f);
                holds
                    .Should()
                    .Be(
                        i == ShadowCascades.Count - 1,
                        "only the last cascade reaches the caster at 1 km (cascade {0})",
                        i
                    );
            }

            // The near caster is in the first cascade, and the shadow draws are one indirect draw per cascade.
            InstancesOf(scene, 0).Should().Contain(instance => MathF.Abs(instance.ModelRow2.W + 10f) < 0.01f);
            int shadowDraws = Enumerable.Range(0, ShadowCascades.Count).Count(i => scene.ShadowCommands[i].Count > 0);
            int rangeDraws =
                (stats.NearCommands > 0 ? 1 : 0) + (stats.MiddleCommands > 0 ? 1 : 0) + (stats.FarCommands > 0 ? 1 : 0);
            shadowDraws.Should().Be(ShadowCascades.Count);
            stats.IndirectDrawCalls.Should().Be(rangeDraws + shadowDraws);
            stats
                .IndirectCommands.Should()
                .Be(stats.NearCommands + stats.MiddleCommands + stats.FarCommands + stats.ShadowCommands);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void WithoutAStarOrACasterNoShadowMapIsDrawn()
    {
        VulkanRenderer renderer = Gpu.Headless(width: 320, height: 180);
        try
        {
            var kit = Kit.Create(renderer);
            RenderSnapshot snapshot = Gpu.Snapshot(new(0.3f, 1f, 0.2f));
            snapshot.Instances.Add(
                Gpu.Instance(
                    mesh: kit.Box,
                    material: kit.White,
                    position: new(0, 0, -5),
                    scale: Vector3.One,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            renderer.Render(snapshot, 1f);
            renderer.LastFrameStats.ShadowCascades.Should().Be(0, "nothing casts a shadow");
            renderer.LastFrameStats.IndirectDrawCalls.Should().Be(1);
            renderer.LastScene.Constants.Counts.Z.Should().Be(0u);

            snapshot.Instances[0] = Gpu.Instance(
                mesh: kit.Box,
                material: kit.White,
                position: new(0, 0, -5),
                scale: Vector3.One,
                flags: Caster,
                chainDepth: TestChains.CamerasFrame
            );
            renderer.Render(snapshot, 1f);
            renderer.LastFrameStats.ShadowCascades.Should().Be(4);
            renderer.LastScene.Constants.Counts.Z.Should().Be(ShadowCascades.Count);

            // A star of no power, or of a negative power, does not shine, so it has no shadow pass either.
            foreach (float irradiance in (float[])[0f, -2f])
            {
                Gpu.Star(snapshot: snapshot, irradiance: irradiance);
                renderer.Render(snapshot, 1f);
                renderer.LastFrameStats.ShadowCascades.Should().Be(0, "a star of irradiance {0} is off", irradiance);
                renderer.LastFrameStats.ShadowCasters.Should().Be(0);
                renderer.LastFrameStats.IndirectDrawCalls.Should().Be(1);
                renderer.LastScene.LightCount.Should().Be(0);
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>The fraction of a texel at which a camera-relative point falls in one cascade, in [0, 1)².</summary>
    private static Vector2 TexelFraction(in ShadowCascade cascade, Vector3 point, int size)
    {
        var clip = Vector4.Transform(new Vector4(point, 1f), cascade.ViewProjection);
        Vector2 texel = new Vector2(clip.X * 0.5f + 0.5f, clip.Y * 0.5f + 0.5f) * size;
        return new(texel.X - MathF.Floor(texel.X), texel.Y - MathF.Floor(texel.Y));
    }

    /// <summary>How far apart two texel fractions are, on the circle: 0.999 and 0.001 are 0.002 apart.</summary>
    private static float FractionDistance(Vector2 a, Vector2 b)
    {
        float dx = MathF.Abs(a.X - b.X),
            dy = MathF.Abs(a.Y - b.Y);
        return MathF.Max(MathF.Min(dx, 1 - dx), MathF.Min(dy, 1 - dy));
    }

    /// <summary>
    /// Renders one tick seen from a camera at <paramref name="eye"/> in its reference frame, with a caster fixed in
    /// the frame so that the cascades are drawn, and returns the prepared scene (valid until the next render). The
    /// camera's previous position is <paramref name="previousEye"/>, in the same frame: where it was on the tick
    /// before, which the renderer need not have seen. Without a <paramref name="time"/>, every tick is a still, whose
    /// first draw resets every history; at a time that advances, a tick continues the one before unless
    /// <paramref name="cuts"/> changed.
    /// </summary>
    private static PreparedScene RenderTick(
        VulkanRenderer renderer,
        Kit kit,
        long tick,
        long frameId,
        Double3 eye,
        Double3 previousEye,
        Quaternion rotation,
        float alpha,
        Double3 casterInFrame,
        double time = 0,
        long cuts = 0
    )
    {
        RenderSnapshot snapshot = Gpu.Snapshot(new(0.4f, 0.8f, -0.3f));
        snapshot.Tick = tick;
        snapshot.Time = time;
        snapshot.CameraCuts = cuts;
        TestChains.Of(snapshot, (frameId, Quaternion.Identity));
        snapshot.OriginInFrame = eye;
        snapshot.Camera.Rotation = rotation;
        snapshot.Camera.PreviousRotation = rotation;
        snapshot.Camera.PreviousPosition = (previousEye - eye).ToVector3();
        snapshot.Instances.Add(
            Gpu.Instance(
                mesh: kit.Box,
                material: kit.White,
                position: (casterInFrame - eye).ToVector3(),
                scale: Vector3.One,
                flags: Caster,
                chainDepth: TestChains.CamerasFrame
            )
        );
        renderer.Render(snapshot, alpha);
        renderer.LastScene.CascadeSetCount.Should().Be(1, "a caster is in range of the star");
        return renderer.LastScene;
    }

    /// <summary>
    /// The texel fractions, in every cascade of the last frame, of points given in the coordinates of the camera's
    /// frame: [point][cascade].
    /// </summary>
    private static Vector2[][] Fractions(PreparedScene scene, Double3 eye, Double3[] pointsInFrame, int size) =>
        [
            .. pointsInFrame.Select(point =>
            {
                Vector3 relative = (point - eye).ToVector3() - scene.Camera.Offset;
                return Enumerable
                    .Range(0, ShadowCascades.Count)
                    .Select(i => TexelFraction(scene.CascadeSets[0][i], relative, size))
                    .ToArray();
            }),
        ];

    private static void AssertSameFractions(Vector2[][] current, Vector2[][] reference, string context)
    {
        for (int p = 0; p < current.Length; p++)
        for (int i = 0; i < ShadowCascades.Count; i++)
            FractionDistance(current[p][i], reference[p][i])
                .Should()
                .BeLessThan(
                    0.01f,
                    "{0}: point {1} keeps its place among the texels of cascade {2} ({3} vs {4})",
                    context,
                    p,
                    i,
                    current[p][i],
                    reference[p][i]
                );
    }

    [Fact]
    public void CascadesKeepTheirWorldTexelGridWhileTheCameraMovesAndTurns()
    {
        VulkanRenderer renderer = Gpu.Headless(width: 320, height: 180);
        try
        {
            var kit = Kit.Create(renderer);
            int size = renderer.ShadowMap.Size;
            // Positions of the camera in its frame on five ticks, moving by amounts that are not whole texels.
            Double3[] eyes =
            [
                new(0, 0, 0),
                new(0.123, 0.0456, -0.789),
                new(1.2345, -0.0123, -3.4567),
                new(10.01, 0.5, -20.7),
                new(-37.3, 2.25, -61.05),
            ];
            Quaternion[] rotations =
            [
                Quaternion.Identity,
                Quaternion.Identity,
                Quaternion.CreateFromYawPitchRoll(0.4f, -0.2f, 0f),
                Quaternion.CreateFromYawPitchRoll(-1.1f, 0.3f, 0.1f),
                Quaternion.CreateFromYawPitchRoll(2.5f, -0.5f, 0f),
            ];
            Double3[] points = [new(3.3, -1.7, -12.9), new(-25.1, -2, -48.2), new(140.7, -2, -305.3)];
            float[]? texels = null;
            Vector2[][]? reference = null;

            for (int tick = 0; tick < eyes.Length; tick++)
                // Interpolated frames inside the tick must agree too: alpha moves the eye, not the grid.
                foreach (float alpha in (float[])[0.37f, 1f])
                {
                    PreparedScene scene = RenderTick(
                        renderer: renderer,
                        kit: kit,
                        tick: tick + 1,
                        frameId: 1,
                        eye: eyes[tick],
                        previousEye: eyes[Math.Max(tick - 1, 0)],
                        rotation: rotations[tick],
                        alpha: alpha,
                        casterInFrame: new(0, -2, -10)
                    );
                    texels ??=
                    [
                        .. Enumerable.Range(0, ShadowCascades.Count).Select(i => scene.CascadeSets[0][i].TexelSize),
                    ];
                    for (int i = 0; i < ShadowCascades.Count; i++)
                        scene
                            .CascadeSets[0][i]
                            .TexelSize.Should()
                            .Be(texels[i], "turning the camera never changes the texel size");
                    Vector2[][] current = Fractions(scene: scene, eye: eyes[tick], pointsInFrame: points, size: size);
                    reference ??= current;
                    AssertSameFractions(current, reference, $"tick {tick + 1}, alpha {alpha}");
                }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void ASkippedTickDoesNotShiftTheTexelGrid()
    {
        // The render thread draws the latest snapshot, so it can miss ticks. The camera walks on a planet, 6,371 km
        // from its frame's origin, by steps that are not whole texels, and the renderer sees ticks 1, 2, 4 and 7 only.
        // Accumulating the camera's motion from the ticks it sees would lose ticks 3, 5 and 6.
        VulkanRenderer renderer = Gpu.Headless(width: 320, height: 180);
        try
        {
            var kit = Kit.Create(renderer);
            int size = renderer.ShadowMap.Size;
            var surface = new Double3(0, 6_371_000, 0);
            Double3 EyeAt(long tick) => surface + new Double3(0.731 * tick, 0.013 * tick * tick, -1.379 * tick);
            Double3[] points =
            [
                surface + new Double3(3.3, -1.7, -12.9),
                surface + new Double3(-25.1, -2, -48.2),
                surface + new Double3(140.7, -2, -305.3),
            ];
            Vector2[][]? reference = null;
            foreach (long tick in (long[])[1, 2, 4, 7])
            foreach (float alpha in (float[])[0.5f, 1f])
            {
                PreparedScene scene = RenderTick(
                    renderer: renderer,
                    kit: kit,
                    tick: tick,
                    frameId: 1,
                    eye: EyeAt(tick),
                    previousEye: EyeAt(tick - 1),
                    rotation: Quaternion.Identity,
                    alpha: alpha,
                    casterInFrame: surface + new Double3(0, -2, -10)
                );
                Vector2[][] current = Fractions(scene: scene, eye: EyeAt(tick), pointsInFrame: points, size: size);
                reference ??= current;
                AssertSameFractions(current, reference, $"tick {tick}, alpha {alpha}");
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Checks that the grid of every cascade of <paramref name="scene"/>, seen from <paramref name="eye"/> in the camera's
    /// frame, passes through the origin of that frame: the origin falls on a texel corner.
    /// </summary>
    private static void AssertGridThroughFrameOrigin(PreparedScene scene, Double3 eye, int size, long tick, long frame)
    {
        Vector2[] origin = Fractions(scene: scene, eye: eye, pointsInFrame: [Double3.Zero], size: size)[0];
        for (int i = 0; i < ShadowCascades.Count; i++)
            FractionDistance(origin[i], Vector2.Zero)
                .Should()
                .BeLessThan(
                    0.01f,
                    "on tick {0} the grid of cascade {1} passes through the origin of frame {2}",
                    tick,
                    i,
                    frame
                );
    }

    /// <summary>
    /// Checks that the fixed points keep the texel fractions that <paramref name="reference"/> holds for
    /// <paramref name="frame"/>, or records them there on the first visit to the frame.
    /// </summary>
    private static void AssertSameGridInFrame(
        Dictionary<long, Vector2[][]> reference,
        Vector2[][] current,
        long tick,
        long frame
    )
    {
        if (reference.TryGetValue(frame, out Vector2[][]? expected))
            AssertSameFractions(current, expected, $"tick {tick} in frame {frame}");
        else
            reference[frame] = current;
    }

    /// <summary>
    /// Checks that the grid moved on the step into the ship on <paramref name="tick"/>: to the ship's origin, which is not
    /// a whole number of texels from the ground's, so the first point's fractions on the ground and in the ship differ.
    /// </summary>
    private static void AssertGridMovedFrom(Vector2[][] lastOnGround, Vector2[][] current, long tick)
    {
        bool moved = Enumerable
            .Range(0, ShadowCascades.Count)
            .Any(i => FractionDistance(current[0][i], lastOnGround[0][i]) > 0.05f);
        moved.Should().BeTrue("the grid follows the new frame's origin on tick {0}", tick);
    }

    [Fact]
    public void AFrameChangeMovesTheGridToTheNewFrameOriginAndBackCleanly()
    {
        // The camera walks on the ground (frame 1), steps into a ship (frame 2) whose origin is 40 m away, walks in
        // it for a few ticks with one skipped, and steps back out. The frames share their axes, so a camera position
        // in frame 2 is the one in frame 1 minus the ship's origin.
        VulkanRenderer renderer = Gpu.Headless(width: 320, height: 180);
        try
        {
            var kit = Kit.Create(renderer);
            int size = renderer.ShadowMap.Size;
            var ship = new Double3(23.417, 1.093, -31.771);
            Double3 OnGround(long tick) => new(0.611 * tick, 0.2, -0.917 * tick);
            Double3 Eye(long tick, long frame) => frame == 1 ? OnGround(tick) : OnGround(tick) - ship;
            Double3 FrameOrigin(long frame) => frame == 1 ? Double3.Zero : ship;
            // Points fixed on the ground, in ground coordinates.
            Double3[] points = [new(3.3, -1.7, -12.9), new(-25.1, -2, -48.2), new(17.9, -2, -40.3)];
            Double3[] InFrame(long frame) => [.. points.Select(p => p - FrameOrigin(frame))];

            var reference = new Dictionary<long, Vector2[][]>();
            Vector2[][]? lastOnGround = null;
            foreach (
                (long tick, long frame) in ((long Tick, long Frame)[])
                    [(1, 1), (2, 1), (3, 2), (4, 2), (6, 2), (7, 1), (8, 1)]
            )
            {
                PreparedScene scene = RenderTick(
                    renderer: renderer,
                    kit: kit,
                    tick: tick,
                    frameId: frame,
                    eye: Eye(tick, frame),
                    previousEye: Eye(tick - 1, frame),
                    rotation: Quaternion.Identity,
                    alpha: 1f,
                    casterInFrame: new Double3(0, -2, -10) - FrameOrigin(frame)
                );
                AssertGridThroughFrameOrigin(scene: scene, eye: Eye(tick, frame), size: size, tick: tick, frame: frame);

                Vector2[][] current = Fractions(
                    scene: scene,
                    eye: Eye(tick, frame),
                    pointsInFrame: InFrame(frame),
                    size: size
                );
                if (frame == 2 && lastOnGround != null)
                {
                    AssertGridMovedFrom(lastOnGround, current, tick);
                    lastOnGround = null;
                }

                if (frame == 1)
                    lastOnGround = current;
                // Within a frame, and on coming back to it, fixed points keep their texels: nothing carried over.
                AssertSameGridInFrame(reference: reference, current: current, tick: tick, frame: frame);
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void TheReferenceSceneCastsShadowsAwayFromTheSun()
    {
        const int width = 1280,
            height = 720;
        VulkanRenderer renderer = Gpu.Headless(width: width, height: height);
        try
        {
            var scene = TestScene.Create(renderer);
            Capture shadowed = Gpu.RenderAndCapture(renderer: renderer, snapshot: scene.Snapshot(), name: "scene");
            Capture unshadowed = Gpu.RenderAndCapture(
                renderer: renderer,
                snapshot: scene.Snapshot(shadows: false),
                name: "scene-without-shadow-maps"
            );
            // The ground under the middle of the tall box's shadow: from there, the sun is behind the box.
            Vector3 ground =
                TestScene.TallBox + new Vector3(0, -1f, 0) - TestScene.SunDirection * (1f / TestScene.SunDirection.Y);
            Vector2 pixel = Gpu.Project(point: ground, width: width, height: height);
            shadowed
                .MeanLuma(pixel, 2)
                .Should()
                .BeLessThan(0.6f * unshadowed.MeanLuma(pixel, 2), "the ground behind the tall box is in its shadow");
            // On the sunward side of the box the ground is the same with and without shadow maps.
            Vector2 sunward = Gpu.Project(
                point: TestScene.TallBox + new Vector3(1.5f, -1f, -1.2f),
                width: width,
                height: height
            );
            MathF
                .Abs(shadowed.MeanLuma(sunward, 1) - unshadowed.MeanLuma(sunward, 1))
                .Should()
                .BeLessThan(0.01f, "the sunward side is lit");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static int CountInstances(PreparedScene scene, int cascade) => InstancesOf(scene, cascade).Count();

    private static IEnumerable<GpuInstance> InstancesOf(PreparedScene scene, int cascade)
    {
        OpaqueRuns runs = scene.ShadowCommands[cascade];
        foreach (CommandRange range in (CommandRange[])[runs.Solid, runs.Cutout])
            for (int c = range.First; c < range.First + range.Count; c++)
            {
                DrawIndexedIndirectCommand command = scene.Commands[c];
                for (uint k = 0; k < command.InstanceCount; k++)
                    yield return scene.Instances[command.FirstInstance + k];
            }
    }
}
