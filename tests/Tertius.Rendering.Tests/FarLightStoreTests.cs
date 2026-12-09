using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The two stores of the camera's frame's environment map (https://github.com/alexispurslane/tertius/wiki/environment-map,
/// "The capture"). The far store is the eye-independent light of the full store, masked: black where the eye's first
/// surface lies inside the light volume's box (#191). The full store is the map as before: the radiance cube and the
/// eye-independent light cube of every fragment.
/// <para>
/// The camera sits at the origin unless a test says otherwise. The light volume's box is its outer grid's box: 18 cells
/// of 1 m on each axis around the 1 m lattice point nearest the eye, so from −9 m to 9 m around an eye at the origin.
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
    public void BehindANearWallTheFarStoreIsBlackAndTheFullStoreShowsTheWall()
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
                expected: Vector3.Zero,
                tolerance: 0.002f,
                because: "the eye's first surface, the wall, lies inside the box, so the far store gives no light there"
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

    [Theory]
    [InlineData(8.5f, false)]
    [InlineData(9.5f, true)]
    public void AWallShowsInTheFarStoreOnlyBeyondNineMetresAlongEveryAxis(float distance, bool shows)
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
            MaterialId near = EnvironmentScenes.Emissive(renderer, NearGlow);
            MaterialId far = EnvironmentScenes.Emissive(renderer, FarGlow);
            RenderSnapshot snapshot = EnvironmentScenes.Dark();
            // Along each face's axis: a wall at the distance, facing the eye, and a glow 40 m out behind it. The box runs
            // from −9 m to 9 m on each axis, so a wall at 8.5 m lies inside it and a wall at 9.5 m outside it.
            for (int face = 0; face < CubeFaces.Count; face++)
            {
                Vector3 axis = CubeFaces.Basis((CubeFace)face).Forward;
                snapshot.Instances.Add(
                    EnvironmentScenes.Facing(
                        plane: plane,
                        material: near,
                        center: axis * distance,
                        normal: -axis,
                        halfSize: 1,
                        chainDepth: TestChains.CamerasFrame
                    )
                );
                snapshot.Instances.Add(
                    EnvironmentScenes.Facing(
                        plane: plane,
                        material: far,
                        center: axis * 40,
                        normal: -axis,
                        halfSize: 30,
                        chainDepth: TestChains.CamerasFrame
                    )
                );
            }

            EnvironmentScenes.Still(renderer, snapshot, time: 1);

            for (int face = 0; face < CubeFaces.Count; face++)
                ShouldBeNear(
                    actual: EnvironmentScenes.Center(renderer.ReadFarLightFace((CubeFace)face)),
                    expected: shows ? NearGlow : Vector3.Zero,
                    tolerance: 0.02f,
                    because: $"face {face}'s wall at {distance} m lies {(shows ? "outside" : "inside")} the box"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void TheBoxStandsWhereTheEyesCellPutsIt()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
            MaterialId near = EnvironmentScenes.Emissive(renderer, NearGlow);
            MaterialId far = EnvironmentScenes.Emissive(renderer, FarGlow);
            RenderSnapshot snapshot = EnvironmentScenes.Dark();
            // The eye 0.4 m along +X from the lattice point at the origin, whose 1 m cells the outer grid keeps: the box runs
            // from −9 m to 9 m around that point, so from −9.4 m to 8.6 m around the eye. A wall 8.8 m from the eye along
            // +X lies outside it, and a wall 9.2 m from the eye along −X inside it, the other way round from a box
            // centered on the eye.
            var eye = new Vector3(0.4f, 0, 0);
            snapshot.Camera.Position = eye;
            snapshot.Camera.PreviousPosition = eye;
            foreach (
                (Vector3 axis, float distance) in (ReadOnlySpan<(Vector3 Axis, float Distance)>)
                    [(Vector3.UnitX, 8.8f), (-Vector3.UnitX, 9.2f)]
            )
            {
                snapshot.Instances.Add(
                    EnvironmentScenes.Facing(
                        plane: plane,
                        material: near,
                        center: eye + axis * distance,
                        normal: -axis,
                        halfSize: 1,
                        chainDepth: TestChains.CamerasFrame
                    )
                );
                snapshot.Instances.Add(
                    EnvironmentScenes.Facing(
                        plane: plane,
                        material: far,
                        center: eye + axis * 40,
                        normal: -axis,
                        halfSize: 30,
                        chainDepth: TestChains.CamerasFrame
                    )
                );
            }

            EnvironmentScenes.Still(renderer, snapshot, time: 1);

            ShouldBeNear(
                actual: EnvironmentScenes.Center(renderer.ReadFarLightFace(CubeFace.PositiveX)),
                expected: NearGlow,
                tolerance: 0.02f,
                because: "the wall 8.8 m along +X lies beyond the box's side at 8.6 m"
            );
            ShouldBeNear(
                actual: EnvironmentScenes.Center(renderer.ReadFarLightFace(CubeFace.NegativeX)),
                expected: Vector3.Zero,
                tolerance: 0.002f,
                because: "the wall 9.2 m along −X lies within the box's side at 9.4 m"
            );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void OnlyTheCameraFramesMapWritesTheFarStore()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
            RenderSnapshot snapshot = EnvironmentScenes.Dark();
            // The camera's frame under the root: two maps, whose six faces each take one frame of the schedule. A wall of
            // the camera's frame 20 m along +Z, outside the box, stands in front of a glow of the root 40 m out. The root's
            // map leaves out the camera's frame, so its face +Z would show the glow.
            TestChains.Of(snapshot, (1, Quaternion.Identity), (0, Quaternion.Identity));
            snapshot.Instances.Add(
                EnvironmentScenes.Square(
                    plane: plane,
                    material: EnvironmentScenes.Emissive(renderer, NearGlow),
                    center: new(0, 0, 20),
                    halfSize: 5,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            snapshot.Instances.Add(
                EnvironmentScenes.Square(
                    plane: plane,
                    material: EnvironmentScenes.Emissive(renderer, FarGlow),
                    center: new(0, 0, 40),
                    halfSize: 60,
                    chainDepth: TestChains.Root
                )
            );

            // The first frame refreshes both maps. Each later frame draws the six faces of one map in turn.
            for (int frame = 0; frame < 3; frame++)
            {
                EnvironmentScenes.Still(renderer, snapshot, time: 1 + frame / 60.0);
                ShouldBeNear(
                    actual: EnvironmentScenes.Center(renderer.ReadFarLightFace(CubeFace.PositiveZ)),
                    expected: NearGlow,
                    tolerance: 0.002f,
                    because: $"after frame {frame}, the far store holds the camera's frame's map, which draws the wall"
                );
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void WithNothingInsideTheBoxTheFarStoreIsTheFullStoresEyeIndependentLight()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
            // A sky under a low sun, a sunlit ground that starts beyond the box, and a lit tower outside it.
            RenderSnapshot snapshot = Gpu.Snapshot(starDirection: Vector3.Normalize(new(1, 0.2f, 0.3f)));
            var medium = new PlanetMedium(
                Radius: 3_389_500,
                SurfaceDensity: 0.02f,
                ScaleHeight: 11_100,
                Drag: 2,
                SkyRadiance: new(0.6f, 0.4f, 0.25f)
            );
            var airCenter = new Vector3(0, -(float)medium.Radius, 0);
            snapshot.Atmosphere = new(Center: airCenter, PreviousCenter: airCenter, Medium: medium, Sun: 0);
            snapshot.Instances.Add(
                EnvironmentScenes.Facing(
                    plane: plane,
                    material: EnvironmentScenes.Matte(renderer),
                    center: new(0, -2, -45),
                    normal: Vector3.UnitY,
                    halfSize: 30,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            snapshot.Instances.Add(
                EnvironmentScenes.Square(
                    plane: plane,
                    material: EnvironmentScenes.Matte(renderer),
                    center: new(0, 2, -25),
                    halfSize: 6,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            EnvironmentScenes.Still(renderer, snapshot, time: 1);

            for (int face = 0; face < CubeFaces.Count; face++)
            {
                Half[] full = renderer.ReadEnvironmentFace(
                    map: 0,
                    face: (CubeFace)face,
                    level: 0,
                    image: EnvironmentImage.EyeIndependentLight
                );
                renderer
                    .ReadFarLightFace((CubeFace)face)
                    .Should()
                    .Equal(full, $"face {face} of the far store lights the same texels in the same directions");
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void WithoutTheLightVolumeTheMapHasNoFarStore()
    {
        VulkanRenderer renderer = Renderer(lightVolume: false);
        try
        {
            EnvironmentScenes.Still(renderer, EnvironmentScenes.Dark(), time: 1);

            Action read = () => renderer.ReadFarLightFace(CubeFace.PositiveZ);

            read.Should()
                .Throw<InvalidOperationException>("only the light volume reads the far store, so only it makes one");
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
