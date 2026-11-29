using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// PROTOTYPE of #47: the pictures of the prototype report, written only when TERTIUS_WALL_PICTURES names a folder. Each
/// file name carries the state of the switch TERTIUS_LIGHT_VOLUME_WALLS. The world is frozen (one frame) and the exposure
/// fixed. A faint white star shows the shapes: the volume restrains its neutral bounce to 2%, so the red light of the
/// scenes' emitters is the volume's light.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class VolumeWallPictures
{
    private static string? Folder => Environment.GetEnvironmentVariable("TERTIUS_WALL_PICTURES");

    private static string Switch =>
        Environment.GetEnvironmentVariable("TERTIUS_LIGHT_VOLUME_WALLS") == "1" ? "on" : "off";

    internal static Quaternion LookAt(Vector3 eye, Vector3 target)
    {
        var forward = Vector3.Normalize(target - eye);
        var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        var up = Vector3.Cross(right, forward);
        var axes = new Matrix4x4(
            m11: right.X,
            m12: right.Y,
            m13: right.Z,
            m14: 0,
            m21: up.X,
            m22: up.Y,
            m23: up.Z,
            m24: 0,
            m31: -forward.X,
            m32: -forward.Y,
            m33: -forward.Z,
            m34: 0,
            m41: 0,
            m42: 0,
            m43: 0,
            m44: 1
        );
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(axes));
    }

    private static void Picture(
        string name,
        Vector3 eye,
        Vector3 target,
        float stops,
        Action<VulkanRenderer, RenderSnapshot> build,
        bool lightVolume = true
    )
    {
        Assert.SkipUnless(Folder is not null, "TERTIUS_WALL_PICTURES names no folder");
        VulkanRenderer renderer = Gpu.Headless(
            width: 960,
            height: 540,
            exposure: new FixedExposure(stops),
            screenTrace: new NoScreenTrace(),
            warmUpFrames: 0,
            environmentMap: new NoEnvironmentMap(),
            lightVolume: lightVolume
        );
        try
        {
            RenderSnapshot scene = Gpu.Snapshot(new(0.4f, 1, 0.7f), starIrradiance: 0.4f);
            scene.Ambient = default;
            scene.Camera.Position = eye;
            scene.Camera.PreviousPosition = eye;
            scene.Camera.Rotation = LookAt(eye, target);
            scene.Camera.PreviousRotation = scene.Camera.Rotation;
            build(renderer, scene);
            Directory.CreateDirectory(Folder);
            Gpu.RenderAndCapture(renderer: renderer, snapshot: scene, name: name)
                .Save(Path.Combine(Folder, $"{name}-{Switch}.png"));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static RenderInstance Slab(MeshId box, MaterialId material, Vector3 min, Vector3 max) =>
        Gpu.Instance(
            mesh: box,
            material: material,
            position: (min + max) / 2,
            scale: max - min,
            chainDepth: TestChains.CamerasFrame,
            entity: 1
        );

    private static (MeshId Box, MeshId Plane, MaterialId White, MaterialId Glow) Kit(VulkanRenderer renderer) =>
        (
            renderer.CreateMesh(Primitives.Box(new(0.5f))),
            renderer.CreateMesh(Primitives.Plane(0.5f)),
            renderer.CreateMaterial(new(BaseColor: new(x: 0.8f, y: 0.8f, z: 0.8f, w: 1), Roughness: 1, Reflectance: 0)),
            renderer.CreateMaterial(new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(8, 0, 0)))
        );

    [Theory]
    [InlineData(0.5f, "")]
    [InlineData(1.6f, "")]
    [InlineData(1.6f, "-far")]
    [InlineData(1.6f, "-far-novolume")]
    [InlineData(1.6f, "-far-up")]
    public void TheClosedBoxSeenFromOutside(float floorGap, string view)
    {
        // The box of AClosedBoxWhoseWallsLieInsideCellsSendsNoLightOut in 0.5 m cells, on a gray floor, with its emitter on
        // the inside of the far wall, seen from above one front corner. The near view puts the box across the border of
        // the 0.25 m grid. The far view puts the whole box more than 2 m from the camera along z, so only the 0.5 m grid
        // holds it. The view "-far-up" raises the box and the floor by 0.4 cells, so the bottom wall lies at 0.1 to 0.26 of its
        // cell and the cell's reference point lies inside the box, not below it.
        const float c = 0.5f;
        float up = view.EndsWith("-up") ? 0.4f * c : 0;
        Picture(
            name: $"closed-box-gap{floorGap}{view}",
            eye: view == "" ? new(2.2f, 1.6f, -1.2f) : new(2.5f, 2.0f, 0.5f),
            target: new(0.28f * c, 0.28f * c, -5.27f * c),
            stops: 1,
            lightVolume: !view.EndsWith("novolume"),
            build: (renderer, scene) =>
            {
                (MeshId Box, MeshId Plane, MaterialId White, MaterialId Glow) kit = Kit(renderer);
                Vector3 lo = new Vector3(-1.3f, -1.3f, -6.4f) * c + new Vector3(0, up, 0),
                    hi = new Vector3(1.86f, 1.86f, -4.14f) * c + new Vector3(0, up, 0),
                    t = new(0.16f * c);
                scene.Instances.Add(Slab(box: kit.Box, material: kit.White, min: lo, max: hi with { X = lo.X + t.X }));
                scene.Instances.Add(Slab(box: kit.Box, material: kit.White, min: lo with { X = hi.X - t.X }, max: hi));
                scene.Instances.Add(Slab(box: kit.Box, material: kit.White, min: lo, max: hi with { Y = lo.Y + t.Y }));
                scene.Instances.Add(Slab(box: kit.Box, material: kit.White, min: lo with { Y = hi.Y - t.Y }, max: hi));
                scene.Instances.Add(Slab(box: kit.Box, material: kit.White, min: lo, max: hi with { Z = lo.Z + t.Z }));
                scene.Instances.Add(Slab(box: kit.Box, material: kit.White, min: lo with { Z = hi.Z - t.Z }, max: hi));
                scene.Instances.Add(
                    Slab(
                        box: kit.Box,
                        material: kit.White,
                        min: new(-6, lo.Y - (floorGap + 0.1f) * c, -8),
                        max: new(6, lo.Y - floorGap * c, 2)
                    )
                );
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: kit.Plane,
                        material: kit.Glow,
                        position: new(0.28f * c, 0.28f * c + up, lo.Z + t.Z + 0.02f * c),
                        scale: new(2 * c, 1, 2 * c),
                        chainDepth: TestChains.CamerasFrame,
                        rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2),
                        entity: 2
                    )
                );
            }
        );
    }

    [Fact]
    public void TheWashAlongAWall()
    {
        // The wall of AWashAlongAWallKeepsTheLightThatArithmeticGives in 0.25 m cells, at x = 1.7 cells, beside a floor.
        const float c = 0.25f;
        Picture(
            name: "wall-wash",
            eye: new(-1.2f, 0.7f, 0.6f),
            target: new(1.0f * c, -1.5f * c, -3.5f * c),
            stops: -2.5f,
            build: (renderer, scene) =>
            {
                (MeshId Box, MeshId Plane, MaterialId White, MaterialId Glow) kit = Kit(renderer);
                scene.Instances.Add(
                    Slab(
                        box: kit.Box,
                        material: kit.White,
                        min: new(-4, -1.66f * c, -4),
                        max: new(1.7f * c, -1.5f * c, 2)
                    )
                );
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: kit.Plane,
                        material: kit.Glow,
                        position: new(1.7f * c, 1.5f * c, -1.5f * c),
                        scale: new(6 * c, 1, 8 * c),
                        chainDepth: TestChains.CamerasFrame,
                        rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2),
                        entity: 2
                    )
                );
            }
        );
    }
}
