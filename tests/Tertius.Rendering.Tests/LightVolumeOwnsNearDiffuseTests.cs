using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Who gives a surface its diffuse reflected light (#74): inside the light volume's grids the volume owns it, and the
/// environment map gives diffuse light only to the part of a pixel that no grid gives (`remaining` in
/// volume_receive.glsl). So a surface near the eye does not show the map's lag when the eye walks, and the two shares
/// add to one across the outer grid's read ramp.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeOwnsNearDiffuseTests
{
    private const int Width = 160;
    private const int Height = 90;

    /// <summary>
    /// The camera stands at the frame's origin, on the lattice of every grid, so each grid is centered on it: the outer
    /// grid's 18 cells of 1 m span 9 m each way, and its read share falls from 1 at 6.5 m to 0 at 7.5 m.
    /// </summary>
    private static RenderSnapshot Scene() => EnvironmentScenes.Dark();

    [Fact]
    public void ASurfaceInsideTheGridsKeepsItsDiffuseLightWhenOnlyTheMapsContentChanges()
    {
        VulkanRenderer renderer = Renderer(lightVolume: true);
        try
        {
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
            MaterialId wall = Matte(renderer);
            // A saturated panel inside the fine grid, behind the camera: the volume carries its light to the near wall.
            MaterialId panel = EnvironmentScenes.Emissive(renderer, new Vector3(0f, 2f, 0f));
            Vector2 near = new(Width / 2f, Height / 2f);
            Vector2 far = new(8, 8);

            (float[] dim, float[] bright) = (Draw(1f), Draw(4f));

            Luma(bright, far)
                .Should()
                .BeGreaterThan(1.5f * Luma(dim, far), "the map's content changed: the far wall takes the map's light");
            Luma(dim, near).Should().BeGreaterThan(0, "the volume carries the panel's light to the near wall");
            // The near wall's specular term still takes the map (Fresnel at grazing angles is not 0 at a reflectance of 0):
            // 0.07 % here. With the map's diffuse light inside the grids, the wall's light rose by 109 %.
            Luma(bright, near)
                .Should()
                .BeApproximately(
                    Luma(dim, near),
                    0.002f * Luma(dim, near),
                    "inside the grids the volume owns the diffuse light, so the map's content does not reach the near wall"
                );

            float[] Draw(float farRadiance)
            {
                MaterialId emitter = EnvironmentScenes.Emissive(renderer, new Vector3(farRadiance));
                RenderSnapshot snapshot = Scene();
                // The near wall, 2 m ahead in the fine grid, faces the camera and what lies behind it.
                Add(
                    snapshot: snapshot,
                    plane: plane,
                    material: wall,
                    center: new(0, 0, -2),
                    normal: Vector3.UnitZ,
                    halfSize: 0.4f
                );
                // The far wall, 12 m ahead and beyond the outer grid, fills the rest of the view.
                Add(
                    snapshot: snapshot,
                    plane: plane,
                    material: wall,
                    center: new(0, 0, -12),
                    normal: Vector3.UnitZ,
                    halfSize: 30f
                );
                Add(
                    snapshot: snapshot,
                    plane: plane,
                    material: panel,
                    center: new(0, 0, 1),
                    normal: -Vector3.UnitZ,
                    halfSize: 0.5f
                );
                // The emitter that only the map sees: 30 m behind the camera, beyond every grid.
                Add(
                    snapshot: snapshot,
                    plane: plane,
                    material: emitter,
                    center: new(0, 0, 30),
                    normal: -Vector3.UnitZ,
                    halfSize: 25f
                );
                for (int draw = 1; draw <= 3; draw++)
                {
                    snapshot.Time = draw / 60.0;
                    renderer.Render(snapshot, 1f);
                }

                return renderer.ReadHdr();
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void InTheOuterGridsReadRampTheMapGivesADiffuseShareOfExactlyThePartThatNoGridGives()
    {
        // A wall 7 m ahead lies where the outer grid's read share is 0.5 and no finer grid reads, so `remaining` is 0.5.
        // Nothing inside the grids is lit, so the volume adds no light of its own there.
        float withVolume = WallLight(lightVolume: true);
        float withoutVolume = WallLight(lightVolume: false);

        withoutVolume.Should().BeGreaterThan(0, "the map holds the emitter behind the camera");
        withVolume
            .Should()
            .BeApproximately(
                0.5f * withoutVolume,
                0.005f * withoutVolume,
                "the map's diffuse light counts at `remaining` and the volume's at 1 - `remaining`"
            );

        static float WallLight(bool lightVolume)
        {
            VulkanRenderer renderer = Renderer(lightVolume);
            try
            {
                MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
                RenderSnapshot snapshot = Scene();
                Add(
                    snapshot: snapshot,
                    plane: plane,
                    material: Matte(renderer),
                    center: new(0, 0, -7),
                    normal: Vector3.UnitZ,
                    halfSize: 3f
                );
                MaterialId emitter = EnvironmentScenes.Emissive(renderer, new Vector3(1f));
                Add(
                    snapshot: snapshot,
                    plane: plane,
                    material: emitter,
                    center: new(0, 0, 30),
                    normal: -Vector3.UnitZ,
                    halfSize: 25f
                );
                for (int draw = 1; draw <= 3; draw++)
                {
                    snapshot.Time = draw / 60.0;
                    renderer.Render(snapshot, 1f);
                }

                return Luma(renderer.ReadHdr(), new(Width / 2f, Height / 2f));
            }
            finally
            {
                Gpu.DisposeAndAssertClean(renderer);
            }
        }
    }

    /// <summary>A renderer with the map on and every face drawn on every draw, at a fixed exposure of 0 stops.</summary>
    private static VulkanRenderer Renderer(bool lightVolume) =>
        Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            environmentMap: SceneEnvironmentMap.Default with
            {
                FaceSize = EnvironmentScenes.FaceSize,
                FacesPerFrame = 6,
            },
            warmUpFrames: 0,
            outputDither: false,
            lightVolume: lightVolume
        );

    /// <summary>A white matte material that reflects no specular light, so its light is the diffuse term alone.</summary>
    private static MaterialId Matte(VulkanRenderer renderer) =>
        renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, roughness: 1f) with { Reflectance = 0 });

    private static void Add(
        RenderSnapshot snapshot,
        MeshId plane,
        MaterialId material,
        Vector3 center,
        Vector3 normal,
        float halfSize
    ) =>
        snapshot.Instances.Add(
            EnvironmentScenes.Facing(
                plane: plane,
                material: material,
                center: center,
                normal: normal,
                halfSize: halfSize,
                chainDepth: TestChains.CamerasFrame
            )
        );

    /// <summary>The Rec. 709 luminance of the HDR image's mean over the 5 × 5 pixels around <paramref name="pixel"/>.</summary>
    private static float Luma(float[] hdr, Vector2 pixel)
    {
        float sum = 0;
        for (int y = (int)pixel.Y - 2; y <= (int)pixel.Y + 2; y++)
        for (int x = (int)pixel.X - 2; x <= (int)pixel.X + 2; x++)
        {
            int i = (y * Width + x) * 4;
            sum += 0.2126f * hdr[i] + 0.7152f * hdr[i + 1] + 0.0722f * hdr[i + 2];
        }

        return sum / 25;
    }
}
