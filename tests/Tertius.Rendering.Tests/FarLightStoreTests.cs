using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The two stores of the camera's frame's environment map (https://github.com/alexispurslane/tertius/wiki/environment-map,
/// "The capture"). The far store holds the eye-independent light of the fragments outside the light volume's box, so it
/// shows what lies behind a near surface. The full store is the map as before: the radiance cube and the eye-independent
/// light cube of every fragment.
/// <para>
/// The camera sits at the origin. The light volume's box is its outer grid's box: 18 cells of 1 m on each axis, from −9 m
/// to 9 m, because the grids' lattice runs through the 1 m point nearest the eye.
/// </para>
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class FarLightStoreTests
{
    /// <summary>The far glow's radiance, far brighter than the near wall's.</summary>
    private static readonly Vector3 FarGlow = new(4, 2, 1);

    /// <summary>The near wall's glow.</summary>
    private static readonly Vector3 NearGlow = new(0.1f, 0.2f, 0.3f);

    /// <summary>A renderer with the map at the tests' face size, drawing every face in each frame, and the light volume on.</summary>
    private static VulkanRenderer Renderer(bool lightVolume = true) =>
        Gpu.Headless(
            width: 160,
            height: 90,
            environmentMap: SceneEnvironmentMap.Default with
            {
                FaceSize = EnvironmentScenes.FaceSize,
                FacesPerFrame = CubeFaces.Count,
            },
            lightVolume: lightVolume
        );

    /// <summary>The RGB of every texel of one face, as read back.</summary>
    private static Vector3 At(Half[] face, int x, int y) =>
        EnvironmentScenes.AsColor(EnvironmentScenes.Texel(face: face, size: EnvironmentScenes.FaceSize, x: x, y: y));

    /// <summary>Asserts that <paramref name="actual"/> lies within <paramref name="tolerance"/> of <paramref name="expected"/> in every channel.</summary>
    private static void ShouldBeNear(Vector3 actual, Vector3 expected, float tolerance, string because)
    {
        var off = Vector3.Abs(actual - expected);
        MathF.Max(off.X, MathF.Max(off.Y, off.Z)).Should().BeLessThanOrEqualTo(tolerance, $"{because} (read {actual})");
    }

    [Fact]
    public void BehindANearWallTheFarStoreShowsTheFarObjectAndTheFullStoreShowsTheWall()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
            RenderSnapshot snapshot = EnvironmentScenes.Dark();
            // A wall 3 m along +Z, inside the box, and a glow 40 m along +Z, outside it, that fills face +Z behind the wall.
            snapshot.Instances.Add(
                EnvironmentScenes.Square(
                    plane: plane,
                    material: EnvironmentScenes.Emissive(renderer, NearGlow),
                    center: new(0, 0, 3),
                    halfSize: 2,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            snapshot.Instances.Add(
                EnvironmentScenes.Square(
                    plane: plane,
                    material: EnvironmentScenes.Emissive(renderer, FarGlow),
                    center: new(0, 0, 40),
                    halfSize: 60,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            EnvironmentScenes.Still(renderer, snapshot, time: 1);

            Vector3 far = EnvironmentScenes.Center(renderer.ReadFarLightFace(CubeFace.PositiveZ));
            Vector3 full = EnvironmentScenes.Center(
                renderer.ReadEnvironmentFace(
                    map: 0,
                    face: CubeFace.PositiveZ,
                    level: 0,
                    image: EnvironmentImage.EyeIndependentLight
                )
            );
            Vector3 radiance = EnvironmentScenes.Center(EnvironmentScenes.Face(renderer, CubeFace.PositiveZ));

            ShouldBeNear(
                actual: far,
                expected: FarGlow,
                tolerance: 0.02f,
                because: "the far store leaves out the wall inside the box"
            );
            ShouldBeNear(
                actual: full,
                expected: NearGlow,
                tolerance: 0.002f,
                because: "the full store holds the wall in front of the glow"
            );
            ShouldBeNear(
                actual: radiance,
                expected: NearGlow,
                tolerance: 0.002f,
                because: "the radiance cube holds the wall too"
            );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void AGroundThatCrossesTheBoxShowsInTheFarStoreOnlyBeyondTheBox()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
            RenderSnapshot snapshot = EnvironmentScenes.Dark();
            // A glowing ground 2 m below the eye, 120 m wide: face +X sees it at 2 / t m along +X in the direction
            // (1, −t, 0), so the rows just below the face's middle see it beyond the box's side at 9 m, and the bottom rows
            // see it inside the box.
            snapshot.Instances.Add(
                EnvironmentScenes.Facing(
                    plane: plane,
                    material: EnvironmentScenes.Emissive(renderer, FarGlow),
                    center: new(0, -2, 0),
                    normal: Vector3.UnitY,
                    halfSize: 60,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            EnvironmentScenes.Still(renderer, snapshot, time: 1);

            const int size = EnvironmentScenes.FaceSize;
            Half[] far = renderer.ReadFarLightFace(CubeFace.PositiveX);
            Half[] full = renderer.ReadEnvironmentFace(
                map: 0,
                face: CubeFace.PositiveX,
                level: 0,
                image: EnvironmentImage.EyeIndependentLight
            );
            // Row 17's direction falls by t = 1 − 2 · 17.5 / 32 ≈ −0.094, so it meets the ground about 21 m out. Row 30's
            // falls by 0.84, so it meets the ground 2.4 m out.
            ShouldBeNear(
                actual: At(far, x: size / 2, y: 17),
                expected: FarGlow,
                tolerance: 0.02f,
                because: "the ground 21 m out lies beyond the box"
            );
            ShouldBeNear(
                actual: At(far, x: size / 2, y: 30),
                expected: Vector3.Zero,
                tolerance: 0.002f,
                because: "the ground 2.4 m out lies inside it"
            );
            ShouldBeNear(
                actual: At(full, x: size / 2, y: 30),
                expected: FarGlow,
                tolerance: 0.02f,
                because: "the full store keeps every fragment"
            );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void TheFullStoreAndTheMapsDiffuseLightAreTheSameWithTheFarStoreAsWithout()
    {
        (Half[] Radiance, Half[] EyeIndependent, Half[] Irradiance)[] with = Faces(lightVolume: true);
        (Half[] Radiance, Half[] EyeIndependent, Half[] Irradiance)[] without = Faces(lightVolume: false);

        for (int face = 0; face < CubeFaces.Count; face++)
        {
            with[face].Radiance.Should().Equal(without[face].Radiance, $"face {face} of the radiance cube is today's");
            with[face]
                .EyeIndependent.Should()
                .Equal(without[face].EyeIndependent, $"face {face} of the eye-independent light cube is today's");
            with[face].Irradiance.Should().Equal(without[face].Irradiance, $"face {face} of the irradiance is today's");
        }
    }

    /// <summary>
    /// Level 0 of each face of the radiance cube, the eye-independent light cube and the irradiance cube, for
    /// <see cref="MixedScene"/>, with the light volume on or off. The light volume lights no face, so it changes no texel of
    /// them. With it on, each face of the camera's frame's map draws in two renderings and writes the far store as well.
    /// </summary>
    private static (Half[] Radiance, Half[] EyeIndependent, Half[] Irradiance)[] Faces(bool lightVolume)
    {
        VulkanRenderer renderer = Renderer(lightVolume);
        try
        {
            EnvironmentScenes.Still(renderer, MixedScene(renderer), time: 1);
            var faces = new (Half[] Radiance, Half[] EyeIndependent, Half[] Irradiance)[CubeFaces.Count];
            for (int face = 0; face < CubeFaces.Count; face++)
                faces[face] = (
                    renderer.ReadEnvironmentFace(
                        map: 0,
                        face: (CubeFace)face,
                        level: 0,
                        image: EnvironmentImage.Radiance
                    ),
                    renderer.ReadEnvironmentFace(
                        map: 0,
                        face: (CubeFace)face,
                        level: 0,
                        image: EnvironmentImage.EyeIndependentLight
                    ),
                    renderer.ReadEnvironmentFace(
                        map: 0,
                        face: (CubeFace)face,
                        level: 0,
                        image: EnvironmentImage.Irradiance
                    )
                );
            return faces;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A scene under a sun with surfaces inside the light volume's box, outside it and across it, solid and cutout: the
    /// ground crosses the box, a wall stands inside it, a cutout card stands across its +X side, and a tower stands
    /// outside it.
    /// </summary>
    private static RenderSnapshot MixedScene(VulkanRenderer renderer)
    {
        MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
        MaterialId matte = EnvironmentScenes.Matte(renderer);
        MaterialId leaves = renderer.CreateMaterial(
            MaterialDesc.Color(new(x: 0.3f, y: 0.7f, z: 0.2f, w: 1), roughness: 0.6f) with
            {
                BaseColorMap = renderer.CreateTexture(Checker()),
                Alpha = new CutoutAlpha(0.5f),
            }
        );
        RenderSnapshot snapshot = Gpu.Snapshot(starDirection: Vector3.Normalize(new(0.3f, 1, 0.2f)));
        snapshot.Instances.Add(
            EnvironmentScenes.Facing(
                plane: plane,
                material: matte,
                center: new(0, -1.5f, 0),
                normal: Vector3.UnitY,
                halfSize: 50,
                chainDepth: TestChains.CamerasFrame
            )
        );
        snapshot.Instances.Add(
            EnvironmentScenes.Square(
                plane: plane,
                material: matte,
                center: new(0, 0, 4),
                halfSize: 1.5f,
                chainDepth: TestChains.CamerasFrame
            )
        );
        snapshot.Instances.Add(
            EnvironmentScenes.Square(
                plane: plane,
                material: leaves,
                center: new(9, 0, 0),
                halfSize: 3,
                chainDepth: TestChains.CamerasFrame
            )
        );
        snapshot.Instances.Add(
            EnvironmentScenes.Square(
                plane: plane,
                material: matte,
                center: new(0, 2, -25),
                halfSize: 6,
                chainDepth: TestChains.CamerasFrame
            )
        );
        return snapshot;
    }

    /// <summary>A checker of 8 × 8 texels whose alpha is 0 and 1 in turn, so a cutout card has holes in it.</summary>
    private static TextureData Checker()
    {
        byte[] rgba = new byte[8 * 8 * 4];
        for (int texel = 0; texel < 64; texel++)
        {
            rgba[texel * 4] = rgba[texel * 4 + 1] = rgba[texel * 4 + 2] = 255;
            rgba[texel * 4 + 3] = (byte)(((texel % 8) + (texel / 8)) % 2 == 0 ? 255 : 0);
        }

        return new(Width: 8, Height: 8, Rgba: rgba);
    }
}
