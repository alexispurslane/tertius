using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The map's diffuse light sums only the eye-independent light of its faces (https://github.com/alexispurslane/tertius/wiki/environment-map,
/// "The irradiance"). The map's diffuse light answers what light arrives at a surface from all around. A highlight is light
/// toward one eye, so the irradiance leaves it out, and the reflections, which do look toward one eye, keep it.
/// <para>
/// The scene: a wall 5 m along +X faces the eye, under a sun straight behind the eye, so the wall's highlight points at the
/// eye. Two renders differ only in the wall's roughness and reflectance. The diffuse part of the standard model is
/// <c>baseColor (1 - metallic) / π · N·L</c>, so the two walls send the same diffuse light and different highlights.
/// </para>
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class EyeIndependentLightTests
{
    /// <summary>A wall that sends a highlight toward the eye: smooth, with the largest reflectance.</summary>
    private const float GlossyRoughness = 0.2f;

    /// <summary>Renders one frame of the wall of <paramref name="roughness"/> and <paramref name="reflectance"/> under the sun.</summary>
    private static void RenderWall(VulkanRenderer renderer, float roughness, float reflectance)
    {
        MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
        MaterialId wall = renderer.CreateMaterial(
            new(
                BaseColor: new(x: 0.8f, y: 0.6f, z: 0.4f, w: 1),
                Roughness: roughness,
                Reflectance: reflectance,
                Model: new StandardShading(0)
            )
        );
        RenderSnapshot snapshot = Gpu.Snapshot(starDirection: -Vector3.UnitX, starIrradiance: 2f);
        snapshot.Ambient.Intensity = 0;
        snapshot.Instances.Add(
            EnvironmentScenes.Facing(
                plane: plane,
                material: wall,
                center: new(5, 0, 0),
                normal: -Vector3.UnitX,
                halfSize: 3,
                chainDepth: TestChains.CamerasFrame
            )
        );
        renderer.Render(snapshot, 1f);
    }

    /// <summary>
    /// Level 0 of face +X of the irradiance cube and of the specular map, after one frame that draws every face, for a
    /// wall of <paramref name="roughness"/> and <paramref name="reflectance"/>.
    /// </summary>
    private static (Vector3 Diffuse, Vector3 Reflection) WallSeenAlongPlusX(float roughness, float reflectance)
    {
        VulkanRenderer renderer = EnvironmentScenes.Renderer(facesPerFrame: CubeFaces.Count);
        try
        {
            RenderWall(renderer, roughness, reflectance);
            Half[] irradiance = renderer.ReadEnvironmentFace(
                map: 0,
                face: CubeFace.PositiveX,
                level: 0,
                image: EnvironmentImage.Irradiance
            );
            Half[] specular = renderer.ReadEnvironmentFace(
                map: 0,
                face: CubeFace.PositiveX,
                level: 0,
                image: EnvironmentImage.Specular
            );
            return (
                EnvironmentScenes.AsColor(
                    EnvironmentScenes.Texel(
                        face: irradiance,
                        size: IrradianceCube.FaceSize,
                        x: IrradianceCube.FaceSize / 2,
                        y: IrradianceCube.FaceSize / 2
                    )
                ),
                EnvironmentScenes.Center(specular)
            );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>The center of level 0 of face +X of the radiance map and of the eye-independent light cube, for the wall.</summary>
    private static (Vector3 Radiance, Vector3 EyeIndependent) FaceCenters(float roughness, float reflectance)
    {
        VulkanRenderer renderer = EnvironmentScenes.Renderer(facesPerFrame: CubeFaces.Count);
        try
        {
            RenderWall(renderer, roughness, reflectance);
            return (
                EnvironmentScenes.Center(EnvironmentScenes.Face(renderer, CubeFace.PositiveX)),
                EnvironmentScenes.Center(
                    renderer.ReadEnvironmentFace(
                        map: 0,
                        face: CubeFace.PositiveX,
                        level: 0,
                        image: EnvironmentImage.EyeIndependentLight
                    )
                )
            );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void TheMapsDiffuseLightDoesNotChangeWhenOnlyAHighlightInAFaceChanges()
    {
        (Vector3 matte, _) = WallSeenAlongPlusX(roughness: 1, reflectance: 0);
        (Vector3 glossy, _) = WallSeenAlongPlusX(roughness: GlossyRoughness, reflectance: 1);

        matte.X.Should().BeGreaterThan(0.05f, "the wall's diffuse light reaches the irradiance, so the test can fail");
        Vector3
            .Distance(glossy, matte)
            .Should()
            .BeLessThan(
                0.02f * matte.Length(),
                "the walls send the same diffuse light, and a highlight toward the eye reaches no surface from all "
                    + "around: matte {0}, glossy {1}",
                matte,
                glossy
            );
    }

    [Fact]
    public void AFaceWritesTheDiffuseReflectionWithoutTheHighlightAsItsEyeIndependentLight()
    {
        (Vector3 radiance, Vector3 eyeIndependent) = FaceCenters(roughness: GlossyRoughness, reflectance: 1);
        (Vector3 matteRadiance, Vector3 matteEyeIndependent) = FaceCenters(roughness: 1, reflectance: 0);

        Vector3
            .Distance(matteEyeIndependent, matteRadiance)
            .Should()
            .BeLessThan(
                0.01f * matteRadiance.Length(),
                "a wall without a highlight sends only eye-independent light: radiance {0}, eye-independent {1}",
                matteRadiance,
                matteEyeIndependent
            );
        Vector3
            .Distance(eyeIndependent, matteEyeIndependent)
            .Should()
            .BeLessThan(
                0.01f * matteEyeIndependent.Length(),
                "both walls send the same diffuse light: glossy {0}, matte {1}",
                eyeIndependent,
                matteEyeIndependent
            );
        radiance.X.Should().BeGreaterThan(2 * eyeIndependent.X, "the radiance map keeps the glossy wall's highlight");
    }

    /// <summary>
    /// A glow at the cap of a face's light, MaxRadiance's 32,256 less a margin, lies within the eye-independent light's
    /// range, a half float's 65,504: an enclosure that glows 30,000 everywhere gives an irradiance of 30,000.
    /// </summary>
    [Fact]
    public void AGlowNearTheCapOfAFacesLightKeepsItsValueInTheIrradiance()
    {
        VulkanRenderer renderer = EnvironmentScenes.Renderer(facesPerFrame: CubeFaces.Count);
        try
        {
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
            RenderSnapshot snapshot = EnvironmentScenes.Dark();
            EnvironmentScenes.AddEnclosure(
                snapshot: snapshot,
                plane: plane,
                material: EnvironmentScenes.Emissive(renderer, new(30000)),
                distance: 5,
                chainDepth: TestChains.CamerasFrame
            );
            renderer.Render(snapshot, 1f);

            Half[] irradiance = renderer.ReadEnvironmentFace(
                map: 0,
                face: CubeFace.PositiveY,
                level: 0,
                image: EnvironmentImage.Irradiance
            );
            Vector3 center = EnvironmentScenes.AsColor(
                EnvironmentScenes.Texel(
                    face: irradiance,
                    size: IrradianceCube.FaceSize,
                    x: IrradianceCube.FaceSize / 2,
                    y: IrradianceCube.FaceSize / 2
                )
            );

            Vector3
                .Distance(center, new Vector3(30000))
                .Should()
                .BeLessThan(
                    0.01f * 30000 * MathF.Sqrt(3),
                    "the glow is uniform and within the store's range: {0}",
                    center
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void AReflectionOfTheSameSurfaceKeepsItsHighlight()
    {
        (_, Vector3 matte) = WallSeenAlongPlusX(roughness: 1, reflectance: 0);
        (_, Vector3 glossy) = WallSeenAlongPlusX(roughness: GlossyRoughness, reflectance: 1);

        glossy
            .X.Should()
            .BeGreaterThan(
                2 * matte.X,
                "the reflection of the wall looks toward the eye, so it shows the highlight: matte {0}, glossy {1}",
                matte,
                glossy
            );
    }
}
