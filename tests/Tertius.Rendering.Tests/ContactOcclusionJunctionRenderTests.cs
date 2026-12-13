using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Contact occlusion at a concave junction that the screen probes see (#308): a long side wall that meets the floor,
/// seen at a grazing angle along the wall, as the orbit cabin's wall meets its floor under the large side window.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ContactOcclusionJunctionRenderTests
{
    private const int Width = 640;
    private const int Height = 360;

    /// <summary>The top of the floor, in m along y.</summary>
    private const float FloorTop = -1.5f;

    /// <summary>The wall's face toward the eye, in m along x: the wall runs along z at the right of the view.</summary>
    private const float WallFace = 1.5f;

    /// <summary>The eye, turned down by 12° and right by 20°, so the junction crosses the view's lower right.</summary>
    private static readonly Quaternion Look =
        Quaternion.CreateFromAxisAngle(Vector3.UnitY, -20 * MathF.PI / 180) * Gpu.PitchDown(12 * MathF.PI / 180);

    /// <summary>The frames that the probes' histories and the contact occlusion's history settle over.</summary>
    private const int SettlingFrames = 90;

    private static readonly MaterialDesc White = new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0);

    private static VulkanRenderer Renderer(bool contactOcclusion) =>
        Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: true,
            contactOcclusion: contactOcclusion
        );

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
    /// The junction scene: a white floor, a white wall 3 m tall along z whose face lies at x =
    /// <see cref="WallFace"/>, and an emitter 6 m by 12 m that faces down 2.8 m above the floor, outside the view,
    /// whose light the probes carry.
    /// </summary>
    private static RenderSnapshot Junction(VulkanRenderer renderer)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MeshId plane = renderer.CreateMesh(Primitives.Plane(0.5f));
        MaterialId white = renderer.CreateMaterial(White);
        MaterialId glow = renderer.CreateMaterial(
            new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(4, 4, 4))
        );
        RenderSnapshot scene = Gpu.DarkSnapshot();
        scene.Lights.Clear();
        scene.Instances.Add(
            Slab(box: box, material: white, min: new(-10, FloorTop - 0.2f, -30), max: new(10, FloorTop, 4), entity: 1)
        );
        scene.Instances.Add(
            Slab(
                box: box,
                material: white,
                min: new(WallFace, FloorTop, -30),
                max: new(WallFace + 0.2f, FloorTop + 3, 4),
                entity: 2
            )
        );
        scene.Instances.Add(
            Gpu.Instance(
                mesh: plane,
                material: glow,
                position: new(-1.5f, FloorTop + 2.8f, -8),
                scale: new(6, 1, 12),
                chainDepth: TestChains.CamerasFrame,
                rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI),
                entity: 3
            )
        );
        scene.Camera.Rotation = Look;
        scene.Camera.PreviousRotation = Look;
        return scene;
    }

    /// <summary>The HDR image after the settling frames, with or without contact occlusion.</summary>
    private static float[] Settled(bool contactOcclusion)
    {
        VulkanRenderer renderer = Renderer(contactOcclusion);
        try
        {
            RenderSnapshot scene = Junction(renderer);
            for (int frame = 0; frame < SettlingFrames; frame++)
            {
                scene.Time += 1.0 / 60;
                renderer.Render(scene, 1f);
            }
            return renderer.ReadHdr();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>The least share of its light that a junction pixel keeps under contact occlusion.</summary>
    private const float LeastKeptShare = 0.92f;

    /// <summary>The rows above and below the junction's projected pixel that the dark foot of #308 covered.</summary>
    private const int FootRows = 4;

    /// <summary>
    /// The junction's pixels: the floor-wall edge at x = <see cref="WallFace"/>, y = <see cref="FloorTop"/>, from
    /// 1.5 m to 6 m ahead of the eye along −z, every 0.25 m: the part that crosses the view's lower right.
    /// </summary>
    private static IEnumerable<Vector2> JunctionPixels()
    {
        for (float ahead = 1.5f; ahead <= 6; ahead += 0.25f)
            yield return Gpu.Project(
                point: new(WallFace, FloorTop, -ahead),
                cameraRotation: Look,
                width: Width,
                height: Height
            );
    }

    private static float Luminance(float[] hdr, int x, int y)
    {
        int i = (y * Width + x) * 4;
        return 0.2126f * hdr[i] + 0.7152f * hdr[i + 1] + 0.0722f * hdr[i + 2];
    }

    /// <summary>
    /// The screen probes see the wall and the floor from their own points, so their light already leaves out what the
    /// junction blocks. Contact occlusion must take away only what the probes could not see blocked, so at the junction
    /// it keeps nearly all of the probes' light, where the path trace draws a clean edge without a dark foot.
    /// </summary>
    [Fact]
    public void JunctionThatTheProbesSeeKeepsItsLight()
    {
        float[] on = Settled(contactOcclusion: true);
        float[] off = Settled(contactOcclusion: false);
        List<string> dark = [];
        foreach (Vector2 pixel in JunctionPixels())
        {
            int x = (int)pixel.X;
            float least = float.MaxValue;
            for (int y = (int)pixel.Y - FootRows; y <= (int)pixel.Y + FootRows; y++)
                least = MathF.Min(least, Luminance(hdr: on, x: x, y: y) / Luminance(hdr: off, x: x, y: y));
            if (least < LeastKeptShare)
                dark.Add($"({x}, {(int)pixel.Y}) keeps {least:F3}");
        }
        Assert.True(
            dark.Count == 0,
            $"junction pixels below {LeastKeptShare} of the light without contact occlusion: {string.Join(", ", dark)}"
        );
    }
}
