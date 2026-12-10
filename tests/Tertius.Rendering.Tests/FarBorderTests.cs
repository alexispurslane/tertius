using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The light volume's border (volume.glsl, THE BORDER): the far light that enters the outer grid along each direction comes
/// from the far store (<see cref="EnvironmentMap.FarLight"/>), the eye-independent light of the fragments outside the
/// volume's box. In open space under a uniform sky, the volume must carry the sky's light unchanged, so that the volume's
/// diffuse light and the map's irradiance agree where one hands a pixel to the other (#191, criterion 3).
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class FarBorderTests
{
    /// <summary>The sky's radiance in every direction.</summary>
    private static readonly Vector3 Sky = new(0.6f, 0.4f, 0.25f);

    /// <summary>A renderer with the map at the tests' face size, drawing every face in each frame, and the light volume on.</summary>
    private static VulkanRenderer Renderer() =>
        Gpu.Headless(
            width: 160,
            height: 90,
            environmentMap: SceneEnvironmentMap.Default with
            {
                FaceSize = EnvironmentScenes.FaceSize,
                FacesPerFrame = CubeFaces.Count,
            },
            lightVolume: true
        );

    /// <summary>No sun, no ambient light and no surface: an atmosphere whose sky has the radiance <see cref="Sky"/> in every direction.</summary>
    private static RenderSnapshot UniformSky()
    {
        RenderSnapshot snapshot = EnvironmentScenes.Dark();
        snapshot.Ambient = default;
        var medium = new PlanetMedium(
            Radius: 3_389_500,
            SurfaceDensity: 0.02f,
            ScaleHeight: 11_100,
            Drag: 2,
            SkyRadiance: Sky
        );
        var airCenter = new Vector3(0, -(float)medium.Radius, 0);
        snapshot.Atmosphere = new(Center: airCenter, PreviousCenter: airCenter, Medium: medium, Sun: 0);
        return snapshot;
    }

    /// <summary>Renders <paramref name="snapshot"/> frozen for a few frames, so that every history settles.</summary>
    private static void Settle(VulkanRenderer renderer, RenderSnapshot snapshot)
    {
        for (int frame = 0; frame < 4; frame++)
            EnvironmentScenes.Still(renderer, snapshot, time: 1);
    }

    /// <summary>Asserts that <paramref name="actual"/> lies within the fraction <paramref name="relative"/> of <paramref name="expected"/> in every channel.</summary>
    private static void ShouldBeWithin(Vector3 actual, Vector3 expected, float relative, string because)
    {
        Vector3 off = Vector3.Abs(actual - expected) / expected;
        MathF
            .Max(off.X, MathF.Max(off.Y, off.Z))
            .Should()
            .BeLessThanOrEqualTo(relative, $"{because} (read {actual}, expected {expected})");
    }

    [Fact]
    public void UnderAUniformSkyEveryDirectionOfTheBorderTakesTheSkysRadiance()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            Settle(renderer, UniformSky());

            Vector3[] border = renderer.ReadVolumeBorderLight();
            border.Should().HaveCount(32);
            for (int d = 0; d < border.Length; d++)
                ShouldBeWithin(
                    actual: border[d],
                    expected: Sky,
                    relative: 0.01f,
                    because: $"direction {d} sees the sky alone"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Open space with no sky light and no lamp: the eye sees the stars alone. The map adds the stars to its sky in closed
    /// form (environmentSpecular, reflectedStars), and the far store does not hold them, so the border adds their mean
    /// radiance M on the far store's sky (THE BORDER): each direction carries M's solid-angle mean over its cone. Without
    /// them, a broad read inside the read's reach would lose the stars that the map gives beyond it.
    /// </summary>
    [Fact]
    public void InOpenSpaceEveryDirectionOfTheBorderTakesTheStarsMeanOverItsCone()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            RenderSnapshot snapshot = EnvironmentScenes.Dark();
            snapshot.Ambient = default;
            Settle(renderer, snapshot);
            Vector3[] border = renderer.ReadVolumeBorderLight();

            // The cones: the sphere's directions, each with the direction of its octant whose source lies nearest.
            static Vector3 SourceOf(int d)
            {
                (int X, int Y, int Z) step = VolumeSweepLayout.DirectionStep(d);
                return -Vector3.Normalize(new(step.X, step.Y, step.Z));
            }
            float pixelAngle = 2 * MathF.Tan(Gpu.Fov / 2) / 90;
            var sums = new Vector3[VolumeSweepLayout.Directions];
            int[] counts = new int[VolumeSweepLayout.Directions];
            const int Samples = 200_000;
            for (int i = 0; i < Samples; i++)
            {
                // A Fibonacci sphere: equal solid angle per sample.
                float y = 1 - 2 * (i + 0.5f) / Samples;
                float ring = MathF.Sqrt(1 - y * y);
                float turn = i * MathF.PI * (3 - MathF.Sqrt(5));
                var unit = new Vector3(ring * MathF.Cos(turn), y, ring * MathF.Sin(turn));
                int nearest = -1;
                for (int d = 0; d < VolumeSweepLayout.Directions; d++)
                {
                    Vector3 source = SourceOf(d);
                    if (unit.X * source.X < 0 || unit.Y * source.Y < 0 || unit.Z * source.Z < 0)
                        continue;
                    if (nearest < 0 || Vector3.Dot(unit, source) > Vector3.Dot(unit, SourceOf(nearest)))
                        nearest = d;
                }
                sums[nearest] += StarField.MeanRadiance(unit, pixelAngle);
                counts[nearest]++;
            }

            var rows = new List<string>();
            for (int d = 0; d < border.Length; d++)
            {
                Vector3 expected = sums[d] / counts[d];
                rows.Add($"{d}: {border[d].X / expected.X:F3}");
                expected.X.Should().BeGreaterThan(0, "every cone holds stars");
                (border[d].X / expected.X)
                    .Should()
                    .BeInRange(
                        0.95f,
                        1.05f,
                        $"direction {d} carries the stars' mean over its cone (read {border[d]}, expected {expected})"
                    );
            }
            VolumeTestReport.Write($"stars' border over cone mean: {string.Join("; ", rows)}");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void InOpenSpaceUnderAUniformSkyTheVolumesLightInEveryCellAndDirectionIsTheMapsIrradiance()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            Settle(renderer, UniformSky());

            Vector3 irradiance = Vector3.Zero;
            for (int face = 0; face < CubeFaces.Count; face++)
            {
                Half[] texels = renderer.ReadEnvironmentFace(
                    map: 0,
                    face: (CubeFace)face,
                    level: 0,
                    image: EnvironmentImage.Irradiance
                );
                int size = (int)MathF.Sqrt(texels.Length / 4);
                irradiance += EnvironmentScenes.AsColor(
                    EnvironmentScenes.Texel(face: texels, size: size, x: size / 2, y: size / 2)
                );
            }
            irradiance /= CubeFaces.Count;
            ShouldBeWithin(
                actual: irradiance,
                expected: Sky,
                relative: 0.02f,
                because: "the map's irradiance under a uniform sky is the sky"
            );

            Vector4[] field = renderer.ReadVolumeField();
            field.Should().NotBeEmpty();
            for (int i = 0; i < field.Length; i++)
            {
                var light = new Vector3(field[i].X, field[i].Y, field[i].Z);
                ShouldBeWithin(
                    actual: light,
                    expected: irradiance,
                    relative: 0.02f,
                    because: $"entry {i} of the field lies in open space"
                );
                field[i].W.Should().BeApproximately(1f, 0.01f, $"entry {i} of the field sees through open space");
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The filter weighs each direction by its cone's solid angle for all light, near and far (THE CONES, #191), because
    /// the weight is right for any light and the filter cannot tell near light from far. Under a uniform far light every
    /// direction holds the same radiance, so the weights change nothing: the filtered lobes of every cell are the sky,
    /// and a filter with equal weights would give the same lobes. The weights move only light that lies in a few cones.
    /// </summary>
    [Fact]
    public void AUniformFarLightGivesTheSameFieldWhateverTheConesSolidAngles()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            Settle(renderer, UniformSky());
            Vector3 sky = IrradianceAt(renderer, CubeFace.PositiveY);
            Vector4[] field = renderer.ReadVolumeField();
            Vector4[] filtered = renderer.ReadVolumeFiltered();
            for (int level = 0; level < VolumeSweepLayout.Levels; level++)
            {
                int side = VolumeSweepLayout.SideOf(level);
                for (int local = 0; local < side * side * side; local++)
                {
                    int cell = VolumeSweepLayout.FirstCellOf(level) + local;
                    for (int lobe = 0; lobe < 6; lobe++)
                    {
                        Vector3 gpu = AsColor(filtered[cell * 12 + lobe]);
                        Vector3 solidAngles = Lobe(
                            field: field,
                            level: level,
                            local: local,
                            lobe: lobe,
                            cone: VolumeSweepLayout.ConeSolidAngle
                        );
                        Vector3 equal = Lobe(field: field, level: level, local: local, lobe: lobe, cone: _ => 1);
                        ShouldBeWithin(
                            actual: gpu,
                            expected: sky,
                            relative: 0.02f,
                            because: $"cell {cell}'s lobe {lobe} lies in open space"
                        );
                        ShouldBeWithin(
                            actual: equal,
                            expected: solidAngles,
                            relative: 0.005f,
                            because: $"cell {cell}'s lobe {lobe} under equal weights"
                        );
                        ShouldBeWithin(
                            actual: gpu,
                            expected: solidAngles,
                            relative: 0.005f,
                            because: $"cell {cell}'s lobe {lobe} on the CPU"
                        );
                    }
                }
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }

        static Vector3 AsColor(Vector4 v) => new(v.X, v.Y, v.Z);

        // The filter's diffuse lobe toward the axis of side `lobe` (volume_filter.comp), with the cone weight `cone`.
        static Vector3 Lobe(Vector4[] field, int level, int local, int lobe, Func<int, double> cone)
        {
            var n = new Vector3(0);
            n[lobe / 2] = lobe % 2 == 0 ? 1 : -1;
            Vector3 sum = Vector3.Zero;
            double total = 0;
            for (int d = 0; d < VolumeSweepLayout.Directions; d++)
            {
                (int x, int y, int z) = VolumeSweepLayout.DirectionStep(d);
                float cosine = Vector3.Dot(-Vector3.Normalize(new(x, y, z)), n);
                if (cosine <= 0)
                    continue;
                double weight = cone(d) * cosine;
                sum += (float)weight * AsColor(field[VolumeSweepLayout.FieldIndex(level, d, local)]);
                total += weight;
            }
            return sum / (float)total;
        }
    }

    /// <summary>The map's irradiance at the center of face <paramref name="face"/>: the light on a surface whose normal points along the face's axis.</summary>
    private static Vector3 IrradianceAt(VulkanRenderer renderer, CubeFace face)
    {
        Half[] texels = renderer.ReadEnvironmentFace(map: 0, face: face, level: 0, image: EnvironmentImage.Irradiance);
        int size = (int)MathF.Sqrt(texels.Length / 4);
        return EnvironmentScenes.AsColor(EnvironmentScenes.Texel(face: texels, size: size, x: size / 2, y: size / 2));
    }

    /// <summary>
    /// A white matte wall 12 m ahead, outside the light volume's box, under the uniform sky and no lamp. The capture lights
    /// a surface with the lamps alone, so the wall would be black in the far store, and the volume would lose the sky's
    /// light on it, which it gives the same wall inside its box. The far store lights the wall with its surroundings
    /// (face_light.glsl, THE SURROUNDINGS): the diffuse reflection of the map's irradiance at the wall's normal, from the
    /// map's last capture. The first frame of a chain has no capture to read, and the wall stays black.
    /// </summary>
    [Fact]
    public void ASkyLitWallBeyondTheBoxTakesTheLightOfTheEyesSurroundingsInTheFarStore()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
            RenderSnapshot snapshot = UniformSky();
            snapshot.Instances.Add(
                EnvironmentScenes.Square(
                    plane: plane,
                    material: EnvironmentScenes.Matte(renderer),
                    center: new(0, 0, 12),
                    halfSize: 3,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            EnvironmentScenes.Still(renderer, snapshot, time: 1);
            Vector3 first = EnvironmentScenes.Center(renderer.ReadFarLightFace(CubeFace.PositiveZ));
            Settle(renderer, snapshot);
            Vector3 settled = EnvironmentScenes.Center(renderer.ReadFarLightFace(CubeFace.PositiveZ));
            Vector3 toward = IrradianceAt(renderer, CubeFace.NegativeZ);

            first.Should().Be(Vector3.Zero, "the first frame's map holds no capture to light the wall with");
            // The wall's white matte paint (0.8) reflects most of the light that arrives on it, and its highlight is no
            // part of the eye-independent light.
            (settled.X / toward.X)
                .Should()
                .BeInRange(
                    0.5f,
                    0.85f,
                    $"the wall reflects its surroundings' light (read {settled}, irradiance {toward})"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A closed hall of white matte walls 12 m from the eye on every side, all outside the light volume's box, under a
    /// bright sky and no lamp. The eye sees no sky, so the map's irradiance is dark, and the surroundings give the walls
    /// no light (face_light.glsl, THE SURROUNDINGS): the far store adds no sky to a closed room around the eye. A flat sky
    /// term would light the walls through the roof.
    /// </summary>
    [Fact]
    public void TheWallsOfAClosedHallAroundTheEyeTakeNoSkyLightInTheFarStore()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
            MaterialId matte = EnvironmentScenes.Matte(renderer);
            RenderSnapshot snapshot = UniformSky();
            Settle(renderer, snapshot);
            IrradianceAt(renderer, CubeFace.PositiveY).X.Should().BeGreaterThan(0.5f, "the sky lights the open eye");
            foreach (Vector3 axis in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
            foreach (float side in new[] { -12f, 12f })
                snapshot.Instances.Add(
                    EnvironmentScenes.Square(
                        plane: plane,
                        material: matte,
                        center: side * axis,
                        halfSize: 12.5f,
                        chainDepth: TestChains.CamerasFrame
                    )
                );
            Settle(renderer, snapshot);

            for (int face = 0; face < CubeFaces.Count; face++)
            {
                Half[] far = renderer.ReadFarLightFace((CubeFace)face);
                float brightest = 0;
                for (int i = 0; i < far.Length; i += 4)
                    brightest = MathF.Max(
                        brightest,
                        MathF.Max((float)far[i], MathF.Max((float)far[i + 1], (float)far[i + 2]))
                    );
                brightest.Should().BeLessThan(1e-3f, $"face {face} of the far store shows the hall's unlit walls");
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A closed cube room of white matte walls, 5 m on a side, from <paramref name="near"/> to <paramref name="near"/> + 5 m
    /// along +X and 2.5 m to each side of the eye's level, under the uniform sky. The eye stands in the open and sees the sky
    /// around the room. The room's floor inside the box takes the light of the outer grid's cells in the room, read as the
    /// filter reads a floor's lobe: no cell in a closed room may hold the sky's light. At 2 m the room lies wholly inside
    /// the box. A room that straddles a face of the box still fails, because its border cells take, along each direction,
    /// the light that the eye sees past the room (THE FAR MASK, the parallax residual). The straddling case at 7 m belongs
    /// to that bug's issue.
    /// </summary>
    [Theory]
    [InlineData(2f)]
    public void AClosedRoomTakesNoSkyLightOnItsFloorInsideTheBox(float near)
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
            MaterialId matte = EnvironmentScenes.Matte(renderer);
            RenderSnapshot snapshot = UniformSky();
            var center = new Vector3(near + 2.5f, 0, 0);
            foreach (Vector3 axis in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
            foreach (float side in new[] { -1f, 1f })
                snapshot.Instances.Add(
                    EnvironmentScenes.Facing(
                        plane: plane,
                        material: matte,
                        center: center + 2.5f * side * axis,
                        normal: side * axis,
                        halfSize: 2.55f,
                        chainDepth: TestChains.CamerasFrame
                    )
                );
            Settle(renderer, snapshot);

            Vector4[] field = renderer.ReadVolumeField();
            Vector4 grid = renderer.ReadVolumeGrids()[VolumeSweepLayout.Levels - 1];
            int level = VolumeSweepLayout.Levels - 1;
            int cells = VolumeSweepLayout.SideOf(level);
            float brightest = 0;
            var rows = new List<(float Y, string Text)>();
            for (int cx = 0; cx < cells; cx++)
            for (int cz = 0; cz < cells; cz++)
            for (int cy = 0; cy < cells; cy++)
            {
                Vector3 place =
                    new Vector3(grid.X, grid.Y, grid.Z) + (new Vector3(cx, cy, cz) + new Vector3(0.5f)) * grid.W;
                var inRoom = Vector3.Abs(place - center);
                // Only the cells wholly inside the room: a cell that holds a wall holds the light of its outer face.
                if (MathF.Max(inRoom.X, MathF.Max(inRoom.Y, inRoom.Z)) > 2.5f - grid.W)
                    continue;
                // The floor's lobe: the cosine-weighted mean over the directions whose light comes from above.
                float sum = 0,
                    weights = 0;
                int local = VolumeSweepLayout.CellIndex(level, (cx, cy, cz));
                for (int d = 0; d < VolumeSweepLayout.Directions; d++)
                {
                    (int X, int Y, int Z) step = VolumeSweepLayout.DirectionStep(d);
                    float cosine = -step.Y / new Vector3(step.X, step.Y, step.Z).Length();
                    if (cosine <= 0)
                        continue;
                    sum += cosine * field[VolumeSweepLayout.FieldIndex(level, d, local)].X;
                    weights += cosine;
                }
                float floor = sum / weights / Sky.X;
                brightest = MathF.Max(brightest, floor);
                rows.Add((place.Y, $"({place.X:F1}, {place.Y:F1}, {place.Z:F1}) {floor:G3}"));
            }

            VolumeTestReport.Write(
                $"closed room from {near} m: brightest floor lobe {brightest:G4} of the sky; cells "
                    + string.Join("; ", rows.OrderBy(r => r.Y).Select(r => r.Text))
            );
            brightest.Should().BeLessThan(1e-3f, "no line from the sky reaches a cell inside the closed room");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// An open floor <paramref name="below"/> under the eye and the uniform sky, seen at <paramref name="distance"/> along
    /// the view. With the light volume, the floor's pixel takes the light that it takes from the map alone, within 2%:
    /// inside the read's reach the field carries the sky through the border and the map lights nothing
    /// (volume_receive.glsl, THE READ), and beyond it the map lights the weight that no level reads. Before the read, the
    /// pixel took the field's sky and the map's sky through the transmission, twice the light inside the reach (0.956
    /// against 0.491 at 2 m). A glossy floor checks that the broad glossy read counts the sky once too, within 3%: its
    /// reflected direction rises 14 degrees at 7 m, and the field's cones of about 0.4 sr around it take in some of the
    /// floor below the horizon (2.5% at 7 m). A floor on a line of the 0.5 m grid, 2.5 m below, loses up to 2.6% where that
    /// grid reads it, and nothing beyond 4 m.
    /// </summary>
    [Theory]
    [InlineData(1.7f, 1f, 0.9f, 0.02f)]
    [InlineData(1.7f, 2f, 0.9f, 0.02f)]
    [InlineData(1.7f, 5f, 0.9f, 0.02f)]
    [InlineData(1.7f, 6.25f, 0.9f, 0.02f)]
    [InlineData(1.7f, 7f, 0.9f, 0.02f)]
    [InlineData(1.7f, 8.25f, 0.9f, 0.02f)]
    [InlineData(1.7f, 2f, 0.35f, 0.03f)]
    [InlineData(1.7f, 7f, 0.35f, 0.03f)]
    [InlineData(2.5f, 3f, 0.9f, 0.03f)]
    [InlineData(2.5f, 6.25f, 0.9f, 0.02f)]
    public void AnOpenFloorTakesTheSkysLightOnceAtEveryDistance(
        float below,
        float distance,
        float roughness,
        float tolerance
    )
    {
        float alone = OpenFloorRed(below: below, distance: distance, roughness: roughness, lightVolume: false);
        float volume = OpenFloorRed(below: below, distance: distance, roughness: roughness, lightVolume: true);

        VolumeTestReport.Write(
            $"open floor {below} m below, {distance} m ahead, roughness {roughness}: red {volume:G4} with the volume, {alone:G4} with the map alone"
        );
        alone.Should().BeGreaterThan(0.05f, "the sky lights the open floor");
        (volume / alone)
            .Should()
            .BeInRange(1 - tolerance, 1 + tolerance, "the volume's sky and the map's sky are the same light");
    }

    /// <summary>The mean red of the 4 × 4 center pixels of a settled view of an open white floor <paramref name="below"/> under the eye and <paramref name="distance"/> ahead, under the uniform sky.</summary>
    private static float OpenFloorRed(float below, float distance, float roughness, bool lightVolume)
    {
        VulkanRenderer renderer = Gpu.CreateHeadless(
            new RendererOptions
            {
                Width = 64,
                Height = 64,
                WarmUpFrames = 0,
                Validation = true,
                Impostors = false,
                Upscaling = new NoUpscaling(),
                Exposure = new FixedExposure(0),
                EnvironmentMap = SceneEnvironmentMap.Default with
                {
                    FaceSize = EnvironmentScenes.FaceSize,
                    FacesPerFrame = CubeFaces.Count,
                },
                ScreenTrace = new NoScreenTrace(),
                LightVolume = lightVolume,
                ContactOcclusion = false,
            }
        );
        try
        {
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
            MaterialId white = renderer.CreateMaterial(
                MaterialDesc.Color(new(x: 0.8f, y: 0.8f, z: 0.8f, w: 1), roughness)
            );
            RenderSnapshot snapshot = UniformSky();
            snapshot.Camera.Rotation = Gpu.PitchDown(MathF.Atan2(below, distance));
            snapshot.Camera.PreviousRotation = snapshot.Camera.Rotation;
            snapshot.Instances.Add(
                EnvironmentScenes.Facing(
                    plane: plane,
                    material: white,
                    center: new(0, -below, 0),
                    normal: Vector3.UnitY,
                    halfSize: 40,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            for (int frame = 0; frame < 8; frame++)
                EnvironmentScenes.Still(renderer, snapshot, time: 1);

            float[] hdr = renderer.ReadHdr();
            float red = 0;
            for (int row = 30; row < 34; row++)
            for (int col = 30; col < 34; col++)
                red += hdr[4 * (row * 64 + col)];
            return red / 16;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
