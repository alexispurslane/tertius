using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The light volume's far light by direction (#191, #204, #208): each of the 32 directions holds, for each lobe, the far
/// store's cosine integral over its cone's texels at the eye (volume.glsl, THE FAR LOBES and THE CONES), and the filter
/// (volume_filter.comp) gives each cell's far field that shape. A cone's light then counts by the light that falls into
/// the cone at each texel's own cosine, whichever cone it is.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class FarBorderQuadratureTests
{
    /// <summary>
    /// The far store's texels per face side: fine enough that the border's texel cones lie within 2% of the exact
    /// cones.
    /// </summary>
    private const int FineFaceSize = 256;

    /// <summary>The radiance of a glowing panel.</summary>
    private const float Radiance = 20f;

    /// <summary>
    /// A renderer at <paramref name="faceSize"/> texels per face side. The tests measure the quadrature of whole cones,
    /// so they sweep whole cones, without THE TURNED LINES.
    /// </summary>
    private static VulkanRenderer Renderer(int faceSize) =>
        Gpu.Headless(
            width: 160,
            height: 90,
            environmentMap: SceneEnvironmentMap.Default with
            {
                FaceSize = faceSize,
                FacesPerFrame = CubeFaces.Count,
            },
            lightVolume: true,
            farLightParts: 1
        );

    private static Vector3 SourceOf(int d)
    {
        (int X, int Y, int Z) step = VolumeSweepLayout.DirectionStep(d);
        return -Vector3.Normalize(new(step.X, step.Y, step.Z));
    }

    /// <summary>
    /// The direction whose cone holds <paramref name="unit"/>: the nearest source of its octant (volume_border.comp).
    /// </summary>
    private static int ConeOf(Vector3 unit)
    {
        int nearest = -1;
        for (int d = 0; d < VolumeSweepLayout.Directions; d++)
        {
            Vector3 source = SourceOf(d);
            if (unit.X * source.X < 0 || unit.Y * source.Y < 0 || unit.Z * source.Z < 0)
                continue;
            if (nearest < 0 || Vector3.Dot(unit, source) > Vector3.Dot(unit, SourceOf(nearest)))
                nearest = d;
        }
        return nearest;
    }

    [Fact]
    public void EachConesSolidAngleIsTheShareOfTheSphereNearestItsSource()
    {
        // A Fibonacci sphere: equal solid angle per sample.
        const int Samples = 400_000;
        int[] counts = new int[VolumeSweepLayout.Directions];
        for (int i = 0; i < Samples; i++)
        {
            double y = 1 - 2 * (i + 0.5) / Samples;
            double ring = Math.Sqrt(1 - y * y);
            double turn = i * Math.PI * (3 - Math.Sqrt(5));
            counts[ConeOf(new((float)(ring * Math.Cos(turn)), (float)y, (float)(ring * Math.Sin(turn))))]++;
        }
        for (int d = 0; d < VolumeSweepLayout.Directions; d++)
            VolumeSweepLayout
                .ConeSolidAngle(d)
                .Should()
                .BeApproximately(4 * Math.PI * counts[d] / Samples, 0.002, $"direction {d}'s cone");
        Enumerable
            .Range(0, VolumeSweepLayout.Directions)
            .Sum(VolumeSweepLayout.ConeSolidAngle)
            .Should()
            .BeApproximately(4 * Math.PI, 1e-5, "the cones fill the sphere");
    }

    /// <summary>The diffuse lobe toward +X (side 0) of the finest grid's cell that holds the eye.</summary>
    private static Vector4 EyeLobe(VulkanRenderer renderer, int side)
    {
        Vector4 grid = renderer.ReadVolumeGrids()[0];
        var cell = (
            X: (int)MathF.Floor(-grid.X / grid.W),
            Y: (int)MathF.Floor(-grid.Y / grid.W),
            Z: (int)MathF.Floor(-grid.Z / grid.W)
        );
        int global = VolumeSweepLayout.FirstCellOf(0) + VolumeSweepLayout.CellIndex(0, cell);
        return renderer.ReadVolumeFiltered()[global * 12 + side];
    }

    /// <summary>
    /// The far store's cosine-weighted mean red toward <paramref name="n"/>, by each texel's exact solid angle.
    /// </summary>
    private static float FarCosineMean(VulkanRenderer renderer, Vector3 n)
    {
        double sum = 0,
            total = 0;
        for (int face = 0; face < CubeFaces.Count; face++)
        {
            Half[] data = renderer.ReadFarLightFace((CubeFace)face);
            int size = (int)MathF.Sqrt(data.Length / 4);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float c = Vector3.Dot(CubeFaces.Direction((CubeFace)face, (x + 0.5f) / size, (y + 0.5f) / size), n);
                if (c <= 0)
                    continue;
                double w = c * CubeFaces.TexelSolidAngle(x, y, size);
                sum += w * (float)data[(y * size + x) * 4];
                total += w;
            }
        }
        return (float)(sum / total);
    }

    /// <summary>
    /// The filtered diffuse lobe toward +X at the eye over the far store's cosine mean toward +X, under one small
    /// glowing panel 1 km out along direction <paramref name="d"/>'s source, beyond the box, and black elsewhere.
    /// </summary>
    private static float LobeOverCosineMean(int d)
    {
        VulkanRenderer renderer = Renderer(FineFaceSize);
        try
        {
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
            RenderSnapshot snapshot = EnvironmentScenes.Dark();
            snapshot.Ambient = default;
            // 360 m across at 1 km: about 20° wide, inside the cone, whose nearest edge lies 14.8° from the source.
            snapshot.Instances.Add(
                EnvironmentScenes.Facing(
                    plane: plane,
                    material: EnvironmentScenes.Emissive(renderer, new(Radiance, Radiance, Radiance)),
                    center: 1000 * SourceOf(d),
                    normal: -SourceOf(d),
                    halfSize: 180,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            for (int frame = 0; frame < 6; frame++)
                EnvironmentScenes.Still(renderer, snapshot, time: 1);

            float lobe = EyeLobe(renderer, side: 0).X;
            float cosineMean = FarCosineMean(renderer, Vector3.UnitX);
            VolumeTestReport.Write(
                FormattableString.Invariant(
                    $"panel on direction {d}'s source: +X lobe {lobe:G5}, far cosine mean {cosineMean:G5}, ratio {lobe / cosineMean:F4}"
                )
            );
            cosineMean.Should().BeGreaterThan(0, "the panel lies beyond the box, in the far store");
            return lobe / cosineMean;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A small far panel on a cone's source sends its flux into that cone alone. The cone's far lobe holds the flux's
    /// cosine integral, so the lobe counts the flux whichever cone holds it: the lobe over the exact cosine mean is the
    /// same for a diagonal cone (0.327 sr) and a tilted one (0.415 sr). When each direction held its cone's mean and the
    /// filter did not weigh it by its cone's solid angle, the diagonal cone's light counted 1.24 times the tilted
    /// cone's.
    /// </summary>
    [Fact]
    public void AFarPanelLightsTheLobeByItsCosineIntegralWhetherADiagonalOrATiltedConeHoldsIt()
    {
        // Direction 7 has the diagonal source (1, −1, −1)/√3, and direction 4 the tilted source (3, −1, −1)/√11: both
        // lie toward +X.
        float diagonal = LobeOverCosineMean(7);
        float tilted = LobeOverCosineMean(4);

        (diagonal / tilted)
            .Should()
            .BeInRange(
                0.97f,
                1.03f,
                $"the lobe counts a cone's flux by the cone's solid angle (diagonal {diagonal:F4}, tilted {tilted:F4})"
            );
    }

    /// <summary>
    /// A square 6 m on a side, 17 m away at 45° of elevation toward +Z, beyond the box: it lies across the borders of
    /// several cones. The border sums the far store texel by texel, each texel into the cone of its own direction, at
    /// its exact solid angle and its own cosine to each lobe's axis (THE FAR LOBES). Each direction's twelve lobes then
    /// equal the same sums on the CPU, within 0.5% of the brightest. With each 2 × 2 block of texels put whole into the
    /// cone of the block's center, the two diagonal cones under the square took 0.0001 against their texels' mean 0.156.
    /// </summary>
    [Fact]
    public void EachDirectionsFarLobeIsTheCosineIntegralOverTheTexelsOfItsCone()
    {
        VulkanRenderer renderer = Renderer(EnvironmentScenes.FaceSize);
        try
        {
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
            RenderSnapshot snapshot = EnvironmentScenes.Dark();
            snapshot.Ambient = default;
            snapshot.Instances.Add(
                EnvironmentScenes.Square(
                    plane: plane,
                    material: EnvironmentScenes.Emissive(renderer, new(Radiance, Radiance, Radiance)),
                    center: new(0, 12, 12),
                    halfSize: 3,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            for (int frame = 0; frame < 6; frame++)
                EnvironmentScenes.Still(renderer, snapshot, time: 1);

            double[,] sums = TexelCosineIntegrals(renderer);
            Vector3[] lobes = renderer.ReadVolumeBorderLobes();
            double brightest = sums.Cast<double>().Max();
            var rows = new List<string>();
            for (int d = 0; d < VolumeSweepLayout.Directions; d++)
            for (int lobe = 0; lobe < 12; lobe++)
            {
                float expected = (float)sums[d, lobe];
                float read = lobes[d * 12 + lobe].X;
                if (expected > 0.01 * brightest)
                    rows.Add(FormattableString.Invariant($"{d}/{lobe}: {read:G4}/{expected:G4}"));
                read.Should()
                    .BeApproximately(
                        expected,
                        0.005f * (float)brightest,
                        $"direction {d} takes its texels' cosine integral on lobe {lobe}"
                    );
            }
            VolumeTestReport.Write($"far lobes over their texels' cosine integrals: {string.Join("; ", rows)}");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Each cone's sums over the far store's texels at direction × 12 + lobe, by each texel's exact solid angle, with
    /// the stars' mean on the sky texels as the border adds it: the cosine over π for a diffuse lobe (0 to 5), the
    /// cosine to the fourth power over 2π / 5 for a glossy one (6 to 11).
    /// </summary>
    private static double[,] TexelCosineIntegrals(VulkanRenderer renderer)
    {
        float pixelAngle = 2 * MathF.Tan(Gpu.Fov / 2) / 90;
        double[,] sums = new double[VolumeSweepLayout.Directions, 12];
        for (int face = 0; face < CubeFaces.Count; face++)
        {
            Half[] data = renderer.ReadFarLightFace((CubeFace)face);
            int size = (int)MathF.Sqrt(data.Length / 4);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                Vector3 unit = CubeFaces.Direction((CubeFace)face, (x + 0.5f) / size, (y + 0.5f) / size);
                Vector4 texel = EnvironmentScenes.Texel(face: data, size: size, x: x, y: y);
                double light =
                    CubeFaces.TexelSolidAngle(x, y, size)
                    * (texel.X + (texel.W == 0 ? StarField.MeanRadiance(unit, pixelAngle).X : 0));
                int d = ConeOf(unit);
                for (int lobe = 0; lobe < 6; lobe++)
                {
                    double cosine = MathF.Max(0, unit[lobe / 2] * (lobe % 2 == 0 ? 1 : -1));
                    sums[d, lobe] += light * cosine / Math.PI;
                    sums[d, 6 + lobe] += light * Math.Pow(cosine, 4) / (2 * Math.PI / 5);
                }
            }
        }
        return sums;
    }

    /// <summary>
    /// A far panel straight above the eye sends its light down, so a surface that faces up takes it: the eye's upward
    /// lobe (lobe 2) holds the far store's cosine mean toward +Y within 5%, and its downward lobe (lobe 3) none of it.
    /// The far lobes take each texel at the cosine between the direction from which its light arrives and the lobe's
    /// axis.
    /// </summary>
    [Fact]
    public void AFarPanelAboveTheEyeLightsTheUpwardLobeAndNotTheDownwardOne()
    {
        VulkanRenderer renderer = Renderer(EnvironmentScenes.FaceSize);
        try
        {
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
            RenderSnapshot snapshot = EnvironmentScenes.Dark();
            snapshot.Ambient = default;
            snapshot.Instances.Add(
                EnvironmentScenes.Square(
                    plane: plane,
                    material: EnvironmentScenes.Emissive(renderer, new(Radiance, Radiance, Radiance)),
                    center: new(0, 600, 0),
                    halfSize: 160,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            for (int frame = 0; frame < 6; frame++)
                EnvironmentScenes.Still(renderer, snapshot, time: 1);

            float up = EyeLobe(renderer, side: 2).X;
            float down = EyeLobe(renderer, side: 3).X;
            float cosineMean = FarCosineMean(renderer, Vector3.UnitY);
            VolumeTestReport.Write(
                FormattableString.Invariant(
                    $"far panel above: up lobe {up:G5}, down lobe {down:G5}, E up {cosineMean:G5}"
                )
            );

            (up / cosineMean).Should().BeInRange(0.95f, 1.05f, "a surface that faces up takes the panel above");
            down.Should().BeLessThan(0.01f * up, "a surface that faces down sees nothing of the panel above");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Under a uniform sky the far lobes of each axis sum to the sky, and every line reaches the border: every diffuse
    /// and broad specular lobe of every cell is the sky. The glossy entries' normalization, 2π / 5, makes the glossy
    /// lobes so.
    /// </summary>
    [Fact]
    public void UnderAUniformSkyEveryLobeOfEveryCellIsTheSky()
    {
        var sky = new Vector3(0.6f, 0.4f, 0.25f);
        VulkanRenderer renderer = Renderer(EnvironmentScenes.FaceSize);
        try
        {
            RenderSnapshot snapshot = EnvironmentScenes.Dark();
            snapshot.Ambient = default;
            var medium = new PlanetMedium(
                Radius: 3_389_500,
                SurfaceDensity: 0.02f,
                ScaleHeight: 11_100,
                Drag: 2,
                SkyRadiance: sky
            );
            var airCenter = new Vector3(0, -(float)medium.Radius, 0);
            snapshot.Atmosphere = new(Center: airCenter, PreviousCenter: airCenter, Medium: medium, Sun: 0);
            for (int frame = 0; frame < 4; frame++)
                EnvironmentScenes.Still(renderer, snapshot, time: 1);

            Vector4[] lobes = renderer.ReadVolumeFiltered();
            lobes.Should().HaveCount(VolumeSweepLayout.CellCount * 12);
            float worst = 0;
            for (int i = 0; i < lobes.Length; i++)
                worst = MathF.Max(worst, MathF.Abs(lobes[i].X - sky.X) / sky.X);
            worst.Should().BeLessThanOrEqualTo(0.02f, "every direction holds the sky, so every lobe is the sky");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
