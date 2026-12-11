using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The light volume's border (volume.glsl, THE BORDER): the far light that enters the outer grid along each direction
/// comes from the far store (<see cref="EnvironmentMap.FarLight"/>), the eye-independent light of the fragments outside
/// the volume's box. In open space under a uniform sky, the volume must carry the sky's light unchanged, so that the
/// volume's diffuse light and the map's irradiance agree where one hands a pixel to the other (#191, criterion 3).
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class FarBorderTests
{
    /// <summary>The sky's radiance in every direction.</summary>
    private static readonly Vector3 Sky = new(0.6f, 0.4f, 0.25f);

    /// <summary>
    /// A renderer with the map at the tests' face size, drawing every face in each frame, and the light volume on.
    /// </summary>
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

    /// <summary>
    /// No sun, no ambient light and no surface: an atmosphere whose sky has the radiance <see cref="Sky"/> in every
    /// direction.
    /// </summary>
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

    /// <summary>
    /// Asserts that <paramref name="actual"/> lies within the fraction <paramref name="relative"/> of
    /// <paramref name="expected"/> in every channel.
    /// </summary>
    private static void ShouldBeWithin(Vector3 actual, Vector3 expected, float relative, string because)
    {
        Vector3 off = Vector3.Abs(actual - expected) / expected;
        MathF
            .Max(off.X, MathF.Max(off.Y, off.Z))
            .Should()
            .BeLessThanOrEqualTo(relative, $"{because} (read {actual}, expected {expected})");
    }

    /// <summary>
    /// Under a uniform sky the far lobes of one lobe's axis, summed over the directions, give the sky (THE FAR LOBES): the
    /// entries sum the cosine over π over the hemisphere toward the axis. Before the far lobes, each direction carried the sky's radiance itself.
    /// </summary>
    [Fact]
    public void UnderAUniformSkyTheFarLobesOfEachAxisSumToTheSkysRadiance()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            Settle(renderer, UniformSky());

            Vector3[] lobes = renderer.ReadVolumeBorderLobes();
            lobes.Should().HaveCount(VolumeSweepLayout.Directions * 6);
            for (int lobe = 0; lobe < 6; lobe++)
            {
                Vector3 sum = Vector3.Zero;
                for (int d = 0; d < VolumeSweepLayout.Directions; d++)
                    sum += lobes[d * 6 + lobe];
                ShouldBeWithin(actual: sum, expected: Sky, relative: 0.01f, because: $"lobe {lobe} sees the sky alone");
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Without the environment map the border is dark (THE FAR LOBES): the pass clears every far lobe, its w too, so the
    /// filter adds no far light, and the read lights a pixel with the map by the transmission. In open space every lobe
    /// of every cell then holds no light and the transmission 1.
    /// </summary>
    [Fact]
    public void WithoutTheEnvironmentMapTheBorderGivesNoFarLightAndEveryOpenLobeKeepsItsTransmission()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer(environmentMap: false);
        try
        {
            Settle(renderer, UniformSky());

            renderer
                .ReadVolumeBorderLobes()
                .Should()
                .OnlyContain(light => light == Vector3.Zero, "the border is dark without a far store");
            Vector4[] lobes = renderer.ReadVolumeFiltered();
            renderer
                .ReadVolumeGlossyOpen()
                .Should()
                .HaveCount(lobes.Length)
                .And.OnlyContain(open => MathF.Abs(open - 1) < 1e-5f, "every glossy lobe sees the open sky");
            for (int i = 0; i < lobes.Length; i++)
            {
                new Vector3(lobes[i].X, lobes[i].Y, lobes[i].Z)
                    .Should()
                    .Be(Vector3.Zero, $"lobe {i % 6} of cell {i / 6} lies in open space with no near light");
                lobes[i].W.Should().BeApproximately(1f, 1e-5f, $"lobe {i % 6} of cell {i / 6} sees the open sky");
            }
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Open space with no sky light and no lamp: the eye sees the stars alone. The map adds the stars to its sky in
    /// closed form (environmentSpecular, reflectedStars), and the far store does not hold them, so the border adds their
    /// mean radiance M on the far store's sky (THE FAR LOBES): each direction's diffuse lobe of an axis n carries M's
    /// cosine integral over its cone, over π. The expected value sums the far store's texels of the cone, each at its
    /// center's direction and its exact solid angle. Without the stars, a broad read inside the read's reach would lose
    /// the stars that the map gives beyond it.
    /// </summary>
    [Fact]
    public void InOpenSpaceEachDirectionsFarLobeTakesTheStarsCosineIntegralOverItsCone()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            RenderSnapshot snapshot = EnvironmentScenes.Dark();
            snapshot.Ambient = default;
            Settle(renderer, snapshot);
            Vector3[] lobes = renderer.ReadVolumeBorderLobes();
            double[,] sums = StarsCosineIntegrals(renderer);

            var rows = new List<string>();
            for (int d = 0; d < VolumeSweepLayout.Directions; d++)
            for (int lobe = 0; lobe < 6; lobe++)
            {
                float expected = (float)sums[d, lobe];
                float read = lobes[d * 6 + lobe].X;
                if (expected == 0)
                {
                    read.Should().Be(0, $"direction {d}'s cone lies behind lobe {lobe}");
                    continue;
                }
                rows.Add(FormattableString.Invariant($"{d}/{lobe}: {read / expected:F3}"));
                (read / expected)
                    .Should()
                    .BeInRange(
                        0.95f,
                        1.05f,
                        $"direction {d} carries the stars' cosine integral on lobe {lobe} (read {read}, expected {expected})"
                    );
            }
            VolumeTestReport.Write($"stars' far lobes over their cosine integrals: {string.Join("; ", rows)}");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The stars' cosine integral over π of each direction's cone toward each diffuse lobe's axis, at direction × 6 +
    /// lobe: the sum over the far store's texels of the cone, each at its center's direction and its exact solid angle.
    /// Each texel goes into the cone whose source of its octant lies nearest the texel's center.
    /// </summary>
    private static double[,] StarsCosineIntegrals(VulkanRenderer renderer)
    {
        static Vector3 SourceOf(int d)
        {
            (int X, int Y, int Z) step = VolumeSweepLayout.DirectionStep(d);
            return -Vector3.Normalize(new(step.X, step.Y, step.Z));
        }
        float pixelAngle = 2 * MathF.Tan(Gpu.Fov / 2) / 90;
        double[,] sums = new double[VolumeSweepLayout.Directions, 6];
        int size = (int)MathF.Sqrt(renderer.ReadFarLightFace(CubeFace.PositiveX).Length / 4);
        for (int face = 0; face < CubeFaces.Count; face++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            Vector3 unit = CubeFaces.Direction((CubeFace)face, (x + 0.5f) / size, (y + 0.5f) / size);
            int nearest = -1;
            for (int d = 0; d < VolumeSweepLayout.Directions; d++)
            {
                Vector3 source = SourceOf(d);
                if (unit.X * source.X < 0 || unit.Y * source.Y < 0 || unit.Z * source.Z < 0)
                    continue;
                if (nearest < 0 || Vector3.Dot(unit, source) > Vector3.Dot(unit, SourceOf(nearest)))
                    nearest = d;
            }
            double light = CubeFaces.TexelSolidAngle(x, y, size) * StarField.MeanRadiance(unit, pixelAngle).X;
            for (int lobe = 0; lobe < 6; lobe++)
                sums[nearest, lobe] += light * MathF.Max(0, unit[lobe / 2] * (lobe % 2 == 0 ? 1 : -1)) / Math.PI;
        }
        return sums;
    }

    /// <summary>
    /// In open space under a uniform sky every lobe of every cell is the map's irradiance, within 2%. The field holds
    /// the near light alone, none here, and every line of it reaches the border: the far light enters the lobes by
    /// direction (THE FAR LOBES), not through the field. Before the far lobes, the field's every entry carried the sky.
    /// </summary>
    [Fact]
    public void InOpenSpaceUnderAUniformSkyEveryLobeOfEveryCellIsTheMapsIrradianceAndTheFieldCarriesNoFarLight()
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
                MathF
                    .Max(field[i].X, MathF.Max(field[i].Y, field[i].Z))
                    .Should()
                    .Be(0, $"entry {i} of the field holds the near light, and open space has none");
                field[i].W.Should().BeApproximately(1f, 0.01f, $"entry {i} of the field sees through open space");
            }
            Vector4[] lobes = renderer.ReadVolumeFiltered();
            for (int i = 0; i < lobes.Length; i++)
                ShouldBeWithin(
                    actual: new(lobes[i].X, lobes[i].Y, lobes[i].Z),
                    expected: irradiance,
                    relative: 0.02f,
                    because: $"lobe {i % 6} of cell {i / 6} lies in open space"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The filter (volume_filter.comp) sums the field's near light by its cones' solid angles times the cosine of each
    /// source, and adds each direction's far light in the shape that the far light has at the eye (THE FAR FIELD). A
    /// white matte wall 3 m ahead under the uniform sky gives the field near light, its bounce of the sky, and closes
    /// some directions' lines. A replica of the filter on the CPU from the two fields and the far lobes gives every lobe
    /// of every cell within 0.5% of the sky. The same replica with equal weights for the near light misses some lobe:
    /// the near light counts by its cones' solid angles.
    /// </summary>
    [Fact]
    public void TheFilterAddsEachDirectionsFarLightInTheEyesShapeToTheSolidAngleWeightedNearLight()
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
                    center: new(0, 0, 3),
                    halfSize: 2,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            Settle(renderer, snapshot);
            Vector4[] field = renderer.ReadVolumeField();
            Vector4[] filtered = renderer.ReadVolumeFiltered();
            Vector3[] far = FarLobesOfEachCell(renderer);

            float worst = ReplicaError(
                field: field,
                filtered: filtered,
                far: far,
                cone: VolumeSweepLayout.ConeSolidAngle
            );
            float worstEqual = ReplicaError(field: field, filtered: filtered, far: far, cone: _ => 1);
            float nearest = field.Max(light => light.X) / Sky.X;

            VolumeTestReport.Write(
                $"filter replica: worst {worst:G4} of the sky, with equal near weights {worstEqual:G4}, brightest near light {nearest:G4}"
            );
            nearest.Should().BeGreaterThan(0.1f, "the wall bounces the sky into the field");
            worst
                .Should()
                .BeLessThanOrEqualTo(0.005f, "the replica sums the near and the far light as the filter does");
            worstEqual.Should().BeGreaterThan(0.005f, "equal weights count the near light of a diagonal cone too high");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A glossy lobe holds the transmission of the field's directions by their cones' solid angles times the cosine to the
    /// fourth power (volume.glsl, THE GLOSSY LOBES). A wall 3 m ahead closes some directions' lines, and a replica on the
    /// CPU from the field gives every glossy lobe of every cell.
    /// </summary>
    [Fact]
    public void AGlossyLobeHoldsTheTransmissionAroundItsAxisByTheCosineToTheFourthPower()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            RenderSnapshot snapshot = UniformSky();
            snapshot.Instances.Add(
                EnvironmentScenes.Square(
                    plane: renderer.CreateMesh(Primitives.Plane(1f)),
                    material: EnvironmentScenes.Matte(renderer),
                    center: new(0, 0, 3),
                    halfSize: 2,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            Settle(renderer, snapshot);
            Vector4[] field = renderer.ReadVolumeField();
            float[] open = renderer.ReadVolumeGlossyOpen();

            float worst = 0;
            for (int level = 0; level < VolumeSweepLayout.Levels; level++)
            for (int local = 0; local < (int)Math.Pow(VolumeSweepLayout.SideOf(level), 3); local++)
            for (int lobe = 0; lobe < 6; lobe++)
            {
                double sum = 0,
                    total = 0;
                for (int d = 0; d < VolumeSweepLayout.Directions; d++)
                {
                    (int x, int y, int z) = VolumeSweepLayout.DirectionStep(d);
                    float along = -Vector3.Normalize(new(x, y, z))[lobe / 2];
                    double cosine = Math.Max(0, lobe % 2 == 0 ? along : -along);
                    double weight = VolumeSweepLayout.ConeSolidAngle(d) * Math.Pow(cosine, 4);
                    sum += weight * field[VolumeSweepLayout.FieldIndex(level, d, local)].W;
                    total += weight;
                }
                float read = open[(VolumeSweepLayout.FirstCellOf(level) + local) * 6 + lobe];
                worst = MathF.Max(worst, MathF.Abs(read - (float)(sum / total)));
            }

            open.Min().Should().BeLessThan(0.5f, "the wall closes the lines of the cells in front of it");
            worst.Should().BeLessThan(1e-4f);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The largest difference, in shares of the sky, between the GPU's lobes <paramref name="filtered"/> and the filter's
    /// replica (<see cref="FilterReplica"/>) with the near light's cone weight <paramref name="cone"/>, over every lobe of
    /// every cell.
    /// </summary>
    private static float ReplicaError(Vector4[] field, Vector4[] filtered, Vector3[] far, Func<int, double> cone)
    {
        float worst = 0;
        for (int level = 0; level < VolumeSweepLayout.Levels; level++)
        {
            int side = VolumeSweepLayout.SideOf(level);
            for (int local = 0; local < side * side * side; local++)
            {
                int cell = VolumeSweepLayout.FirstCellOf(level) + local;
                for (int lobe = 0; lobe < 6; lobe++)
                {
                    Vector4 gpu = filtered[cell * 6 + lobe];
                    Vector3 replica = FilterReplica(
                        field: field,
                        far: far,
                        level: level,
                        local: local,
                        lobe: lobe,
                        cone: cone
                    );
                    Vector3 off = Vector3.Abs(new Vector3(gpu.X, gpu.Y, gpu.Z) - replica) / Sky;
                    worst = MathF.Max(worst, MathF.Max(off.X, MathF.Max(off.Y, off.Z)));
                }
            }
        }
        return worst;
    }

    /// <summary>
    /// The filter's lobe <paramref name="lobe"/> of one cell on the CPU
    /// (volume_filter.comp): the field's near light by <paramref name="cone"/> times the source's cosine, normalized,
    /// plus the cell's far lobe.
    /// </summary>
    private static Vector3 FilterReplica(
        Vector4[] field,
        Vector3[] far,
        int level,
        int local,
        int lobe,
        Func<int, double> cone
    )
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
            Vector4 light = field[VolumeSweepLayout.FieldIndex(level, d, local)];
            sum += (float)weight * new Vector3(light.X, light.Y, light.Z);
            total += weight;
        }
        return sum / (float)total + far[(VolumeSweepLayout.FirstCellOf(level) + local) * 6 + lobe];
    }

    /// <summary>
    /// The far light of each lobe of each cell on the CPU (volume_filter.comp), at cell × 6 + lobe: each direction's
    /// far field times the far lobe of its cone at the eye, over the cone's mean light at the eye.
    /// </summary>
    private static Vector3[] FarLobesOfEachCell(VulkanRenderer renderer)
    {
        Vector4[] field = renderer.ReadVolumeFarField();
        Vector3[] eye = renderer.ReadVolumeBorderLobes();
        Vector3[] mean = renderer.ReadVolumeConeLight();
        var lobes = new Vector3[VolumeSweepLayout.CellCount * 6];
        for (int cell = 0; cell < VolumeSweepLayout.CellCount; cell++)
        {
            int level = Math.Min(cell / VolumeSweepLayout.FirstCellOf(1), VolumeSweepLayout.Levels - 1);
            int local = cell - VolumeSweepLayout.FirstCellOf(level);
            for (int d = 0; d < VolumeSweepLayout.Directions; d++)
            {
                Vector3 light = EnvironmentScenes.AsColor(field[VolumeSweepLayout.FieldIndex(level, d, local)]);
                for (int lobe = 0; lobe < 6; lobe++)
                    lobes[cell * 6 + lobe] += light * eye[d * 6 + lobe] / mean[d];
            }
        }
        return lobes;
    }

    /// <summary>
    /// The map's irradiance at the center of face <paramref name="face"/>: the light on a surface whose normal points
    /// along the face's axis.
    /// </summary>
    private static Vector3 IrradianceAt(VulkanRenderer renderer, CubeFace face)
    {
        Half[] texels = renderer.ReadEnvironmentFace(map: 0, face: face, level: 0, image: EnvironmentImage.Irradiance);
        int size = (int)MathF.Sqrt(texels.Length / 4);
        return EnvironmentScenes.AsColor(EnvironmentScenes.Texel(face: texels, size: size, x: size / 2, y: size / 2));
    }

    /// <summary>
    /// A white matte wall 12 m ahead, outside the light volume's box, under the uniform sky and no lamp. The capture
    /// lights a surface with the lamps alone, so the wall would be black in the far store, and the volume would lose the
    /// sky's light on it, which it gives the same wall inside its box. The far store lights the wall with its
    /// surroundings (face_light.glsl, THE SURROUNDINGS): the diffuse reflection of the map's irradiance at the wall's
    /// normal, from the map's last capture. The first frame of a chain has no capture to read, and the wall stays black.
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
    /// no light (face_light.glsl, THE SURROUNDINGS): the far store adds no sky to a closed room around the eye. A flat
    /// sky term would light the walls through the roof.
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
    /// A closed cube room of solid walls, 5 m on a side, from <paramref name="near"/> to <paramref name="near"/> + 5 m along
    /// +X and 2.5 m to each side of the eye's level, under the uniform sky. The eye stands in the open and sees the sky
    /// around the room. The room's floor inside the box takes the upward lobe of the outer grid's cells in the room, which
    /// takes the far light that the sweeps carry in from the border (THE FAR FIELD): no cell in a closed room may hold the
    /// sky's light. At 2 m the room lies wholly inside the box, with white walls. At 7 m it straddles a face of the box, and
    /// the lines from the border's places in the room end on its walls outside the box. Until #208 those places took the sky
    /// that the eye sees past the room.
    /// <para>
    /// The room at 7 m has black walls. White walls there still take the light of the eye's surroundings (face_light.glsl,
    /// THE SURROUNDINGS), though the near wall hides them from the eye, and they send 0.43 of the sky's light to the floor.
    /// Before #208 the floor took 0.61.
    /// </para>
    /// </summary>
    [Theory]
    [InlineData(2f, true)]
    [InlineData(7f, false)]
    public void AClosedRoomTakesNoSkyLightOnItsFloorInsideTheBox(float near, bool white)
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new Vector3(0.5f)));
            MaterialId walls = white
                ? EnvironmentScenes.Matte(renderer)
                : renderer.CreateMaterial(new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0));
            RenderSnapshot snapshot = UniformSky();
            var center = new Vector3(near + 2.5f, 0, 0);
            foreach (Vector3 axis in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
            foreach (float side in new[] { -1f, 1f })
                snapshot.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: walls,
                        position: center + 2.55f * side * axis,
                        scale: new Vector3(5.2f) - 5.1f * axis,
                        chainDepth: TestChains.CamerasFrame,
                        radius: 3.7f
                    )
                );
            Settle(renderer, snapshot);

            Vector4[] filtered = renderer.ReadVolumeFiltered();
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
                // The floor's lobe, toward +Y (lobe 2): the field's near light and the far lobes through each line's
                // transmission. The field alone holds no far light (THE FAR LOBES).
                int local = VolumeSweepLayout.CellIndex(level, (cx, cy, cz));
                int cell = VolumeSweepLayout.FirstCellOf(level) + local;
                float floor = filtered[cell * 6 + 2].X / Sky.X;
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
    /// against 0.491 at 2 m). A glossy floor checks that the local reflection counts the sky once too, within 3%: its
    /// reflected direction rises 14 degrees at 7 m, so the light around it takes in some of the floor below the horizon. A floor on a line of the 0.5 m grid, 2.5 m below, loses up to 2.6% where that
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

    /// <summary>
    /// The mean red of the 4 × 4 center pixels of a settled view of an open white floor <paramref name="below"/> under
    /// the eye and <paramref name="distance"/> ahead, under the uniform sky.
    /// </summary>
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
