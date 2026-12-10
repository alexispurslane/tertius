using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Research for #191: where the light volume loses far light that is not uniform. An empty light-volume box under a far
/// light of emissive panels beyond the box, black elsewhere. For a few normals it reports, as cosine-weighted mean
/// radiance (the unit of the map's irradiance image):
/// <list type="bullet">
/// <item>M, the map's irradiance image at the normal, and Mr, the cosine integral of the map's radiance image on the CPU;</item>
/// <item>E, the cosine integral of the far store on the CPU (with the stars' mean on its sky texels, as the border adds);</item>
/// <item>Ex, the axial blend that the reader uses (n² weights) of E at the three axes, the reader's best case;</item>
/// <item>Q, the reader's 32-direction quadrature (volume_filter.comp weights, then the n² blend) of the cone means of
/// the far store computed on the CPU;</item>
/// <item>B, the same quadrature of the border's 32 values (volume.borderLight);</item>
/// <item>F, the same quadrature of the field at a cell, per level that holds the place.</item>
/// </list>
/// Every line goes to <see cref="VolumeTestReport"/>; the tests assert nothing but that the scene is lit.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class FarBorderLossTests
{
    private const float Radiance = 20f;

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

    /// <summary>A rectangle of the plane mesh (half size 1) whose front faces <paramref name="normal"/>, <paramref name="halfUp"/> along world Y (or the in-plane axis nearest it) and <paramref name="halfSide"/> across.</summary>
    private static RenderInstance Panel(
        MeshId plane,
        MaterialId material,
        Vector3 center,
        Vector3 normal,
        float halfUp,
        float halfSide
    )
    {
        Quaternion rotation = EnvironmentScenes.FrontToward(normal);
        Vector3 localX = Vector3.Transform(Vector3.UnitX, rotation);
        Vector3 localZ = Vector3.Transform(Vector3.UnitZ, rotation);
        bool xIsUp = MathF.Abs(localX.Y) >= MathF.Abs(localZ.Y);
        return Gpu.Instance(
            mesh: plane,
            material: material,
            position: center,
            scale: xIsUp ? new(halfUp, 1, halfSide) : new(halfSide, 1, halfUp),
            rotation: rotation,
            chainDepth: TestChains.CamerasFrame
        );
    }

    /// <summary>Four walls at <paramref name="distance"/> on ±X and ±Z, facing the eye, from <paramref name="low"/> to <paramref name="high"/> m in Y.</summary>
    private static void AddRing(
        RenderSnapshot snapshot,
        MeshId plane,
        MaterialId material,
        float distance,
        float low,
        float high
    )
    {
        foreach (Vector3 axis in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitZ })
            snapshot.Instances.Add(
                Panel(
                    plane: plane,
                    material: material,
                    center: distance * axis + new Vector3(0, (low + high) / 2, 0),
                    normal: -axis,
                    halfUp: (high - low) / 2,
                    halfSide: distance
                )
            );
    }

    public static TheoryData<string> Layouts =>
        new()
        {
            "stars",
            "ring",
            "high band",
            "overhead",
            "ring over floor",
            "high band over floor",
            "overhead over floor",
            "low band under roof 2.5 over floor",
            "low band under roof 3.5 over floor",
            "low band under roof 5 over floor",
        };

    [Theory]
    [MemberData(nameof(Layouts))]
    public void TheFarLightsLossSplitsIntoTheConeMeansAndTheTransport(string layout)
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
            MaterialId glow = EnvironmentScenes.Emissive(renderer, new(Radiance, Radiance, Radiance));
            MaterialId black = EnvironmentScenes.Emissive(renderer, Vector3.Zero);
            RenderSnapshot snapshot = EnvironmentScenes.Dark();
            snapshot.Ambient = default;
            // A black floor 1.7 m below the eye, 80 m on a side, under the "… over floor" layouts.
            if (layout.EndsWith(" over floor", StringComparison.Ordinal))
                snapshot.Instances.Add(
                    EnvironmentScenes.Facing(
                        plane: plane,
                        material: black,
                        center: new(0, -1.7f, 0),
                        normal: Vector3.UnitY,
                        halfSize: 40,
                        chainDepth: TestChains.CamerasFrame
                    )
                );
            float roof = layout.Contains("roof", StringComparison.Ordinal)
                ? float.Parse(layout.Split(" ")[4], System.Globalization.CultureInfo.InvariantCulture)
                : 0;
            switch (layout.Replace(" over floor", "", StringComparison.Ordinal).Split(" roof")[0])
            {
                case "ring":
                    // A band from −4 to 12 degrees at the walls' centers, 14 m away.
                    AddRing(snapshot: snapshot, plane: plane, material: glow, distance: 14, low: -1, high: 3);
                    break;
                case "low band under":
                    // A band from 2 to 9.7 degrees, 14 m away, under a black roof `roof` m above the eye that reaches 10 m
                    // out on every side: the eye sees the whole band under the roof's edge.
                    AddRing(snapshot: snapshot, plane: plane, material: glow, distance: 14, low: 0.5f, high: 2.4f);
                    snapshot.Instances.Add(
                        EnvironmentScenes.Facing(
                            plane: plane,
                            material: black,
                            center: new(0, roof, 0),
                            normal: -Vector3.UnitY,
                            halfSize: 10,
                            chainDepth: TestChains.CamerasFrame
                        )
                    );
                    break;
                case "high band":
                    // 10 to 30 degrees above the horizon at the walls' centers.
                    AddRing(snapshot: snapshot, plane: plane, material: glow, distance: 14, low: 2.47f, high: 8.08f);
                    break;
                case "overhead":
                    // One square 17 m away at 45 degrees of elevation, toward +Z, 6 m on a side.
                    snapshot.Instances.Add(
                        EnvironmentScenes.Square(
                            plane: plane,
                            material: glow,
                            center: new(0, 12, 12),
                            halfSize: 3,
                            chainDepth: TestChains.CamerasFrame
                        )
                    );
                    break;
                default:
                    // "stars": no panel, the stars alone.
                    break;
            }
            for (int frame = 0; frame < 6; frame++)
                EnvironmentScenes.Still(renderer, snapshot, time: 1);

            Measure(renderer, layout);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static Vector3 SourceOf(int d)
    {
        (int X, int Y, int Z) step = VolumeSweepLayout.DirectionStep(d);
        return -Vector3.Normalize(new(step.X, step.Y, step.Z));
    }

    /// <summary>The direction whose cone holds <paramref name="unit"/>: the nearest source of its octant (volume_border.comp).</summary>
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

    /// <summary>
    /// The reader's lobe of <paramref name="value"/> for the normal <paramref name="n"/>: per axis normal the weighted
    /// mean over the directions with <paramref name="weight"/> (volume_filter.comp uses the cosine of the source), then
    /// volumeLobes' n² blend.
    /// </summary>
    private static float ReaderLobe(Func<int, float> value, Vector3 n, Func<int, Vector3, float> weight)
    {
        float Axis(Vector3 axis)
        {
            float sum = 0,
                total = 0;
            for (int d = 0; d < VolumeSweepLayout.Directions; d++)
            {
                float w = weight(d, axis);
                if (w <= 0)
                    continue;
                sum += w * value(d);
                total += w;
            }
            return sum / total;
        }
        return n.X * n.X * Axis(new(n.X >= 0 ? 1 : -1, 0, 0))
            + n.Y * n.Y * Axis(new(0, n.Y >= 0 ? 1 : -1, 0))
            + n.Z * n.Z * Axis(new(0, 0, n.Z >= 0 ? 1 : -1));
    }

    private static float SourceCosine(int d, Vector3 axis) => MathF.Max(0, Vector3.Dot(SourceOf(d), axis));

    /// <summary>One texel of a cube: its unit direction, its solid angle and its red radiance.</summary>
    private readonly record struct Texel(Vector3 Direction, float SolidAngle, float Red, float Alpha);

    private static List<Texel> Texels(Func<CubeFace, Half[]> read)
    {
        var texels = new List<Texel>();
        for (int face = 0; face < CubeFaces.Count; face++)
        {
            Half[] data = read((CubeFace)face);
            int size = (int)MathF.Sqrt(data.Length / 4);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                Vector4 t = EnvironmentScenes.Texel(face: data, size: size, x: x, y: y);
                texels.Add(
                    new(
                        Direction: CubeFaces.Direction((CubeFace)face, (x + 0.5f) / size, (y + 0.5f) / size),
                        SolidAngle: (float)CubeFaces.TexelSolidAngle(x, y, size),
                        Red: t.X,
                        Alpha: t.W
                    )
                );
            }
        }
        return texels;
    }

    /// <summary>
    /// The border pass's own sum on the CPU (volume_border.comp): 2 × 2 blocks of the far store's faces, each the mean of
    /// its four texels at the weight 1/r³ of its center, put whole into the cone of its center. Returns each cone's mean
    /// and its solid angle by those weights.
    /// </summary>
    private static (float[] Means, double[] SolidAngles) BorderReplica(VulkanRenderer renderer, float pixelAngle)
    {
        var sums = new double[VolumeSweepLayout.Directions];
        var weights = new double[VolumeSweepLayout.Directions];
        for (int face = 0; face < CubeFaces.Count; face++)
        {
            Half[] data = renderer.ReadFarLightFace((CubeFace)face);
            int size = (int)MathF.Sqrt(data.Length / 4);
            int blocks = size / 2;
            FaceBasis basis = CubeFaces.Basis((CubeFace)face);
            for (int by = 0; by < blocks; by++)
            for (int bx = 0; bx < blocks; bx++)
            {
                float s = (2f * bx + 1) / blocks / 2,
                    t = (2f * by + 1) / blocks / 2;
                Vector3 ray = basis.Forward + (2 * s - 1) * basis.Right + (1 - 2 * t) * basis.Up;
                Vector3 unit = Vector3.Normalize(ray);
                float r = ray.Length();
                float red = 0,
                    alpha = 0;
                for (int j = 0; j < 4; j++)
                {
                    Vector4 texel = EnvironmentScenes.Texel(face: data, size: size, x: 2 * bx + j % 2, y: 2 * by + j / 2);
                    red += texel.X / 4;
                    alpha += texel.W / 4;
                }
                int d = ConeOf(unit);
                // The block's area on the face's plane, (2/blocks)², over r³: its solid angle.
                double w = 4.0 / (blocks * blocks) / (r * r * r);
                sums[d] += w * (red + alpha * StarField.MeanRadiance(unit, pixelAngle).X);
                weights[d] += w;
            }
        }
        var means = new float[VolumeSweepLayout.Directions];
        for (int d = 0; d < means.Length; d++)
            means[d] = (float)(sums[d] / weights[d]);
        return (means, weights);
    }

    private static float CosineMean(List<Texel> texels, Vector3 n, Func<Texel, float> radiance)
    {
        double sum = 0,
            total = 0;
        foreach (Texel t in texels)
        {
            float c = Vector3.Dot(t.Direction, n);
            if (c <= 0)
                continue;
            sum += c * t.SolidAngle * radiance(t);
            total += c * t.SolidAngle;
        }
        return (float)(sum / total);
    }

    /// <summary>The red of the map's irradiance image along <paramref name="n"/>, bilinear inside the face.</summary>
    private static float IrradianceImage(VulkanRenderer renderer, Vector3 n)
    {
        (CubeFace face, float s, float t) = CubeFaces.Locate(n);
        Half[] data = renderer.ReadEnvironmentFace(map: 0, face: face, level: 0, image: EnvironmentImage.Irradiance);
        int size = (int)MathF.Sqrt(data.Length / 4);
        float fx = Math.Clamp(s * size - 0.5f, 0, size - 1),
            fy = Math.Clamp(t * size - 0.5f, 0, size - 1);
        int x0 = (int)fx,
            y0 = (int)fy,
            x1 = Math.Min(x0 + 1, size - 1),
            y1 = Math.Min(y0 + 1, size - 1);
        float ax = fx - x0,
            ay = fy - y0;
        float R(int x, int y) => EnvironmentScenes.Texel(face: data, size: size, x: x, y: y).X;
        return (1 - ay) * ((1 - ax) * R(x0, y0) + ax * R(x1, y0)) + ay * ((1 - ax) * R(x0, y1) + ax * R(x1, y1));
    }

    private static void Measure(VulkanRenderer renderer, string layout)
    {
        float pixelAngle = 2 * MathF.Tan(Gpu.Fov / 2) / 90;
        List<Texel> far = Texels(renderer.ReadFarLightFace);
        List<Texel> map = Texels(face =>
            renderer.ReadEnvironmentFace(map: 0, face: face, level: 0, image: EnvironmentImage.Radiance)
        );
        float FarRed(Texel t) => t.Red + t.Alpha * StarField.MeanRadiance(t.Direction, pixelAngle).X;

        // The cone means of the far store per texel, each cone's solid angle, and each cone's own cosine integral toward
        // each of the six axis normals (the weights that make a cone's mean exact when the light is even inside the cone).
        int directions = VolumeSweepLayout.Directions;
        var coneSum = new double[directions];
        var coneAngle = new double[directions];
        var coneCosine = new double[directions, 6];
        Vector3[] axes = [Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ];
        static int AxisIndex(Vector3 axis)
        {
            if (axis.X != 0)
                return axis.X > 0 ? 0 : 1;
            if (axis.Y != 0)
                return axis.Y > 0 ? 2 : 3;
            return axis.Z > 0 ? 4 : 5;
        }
        foreach (Texel t in far)
        {
            int d = ConeOf(t.Direction);
            coneSum[d] += t.SolidAngle * FarRed(t);
            coneAngle[d] += t.SolidAngle;
            for (int a = 0; a < 6; a++)
                coneCosine[d, a] += t.SolidAngle * MathF.Max(0, Vector3.Dot(t.Direction, axes[a]));
        }
        float[] cones = new float[directions];
        for (int d = 0; d < directions; d++)
            cones[d] = (float)(coneSum[d] / coneAngle[d]);
        (float[] replica, double[] replicaAngle) = BorderReplica(renderer, pixelAngle);
        float OmegaCosine(int d, Vector3 axis) => (float)coneAngle[d] * SourceCosine(d, axis);
        float ConeCosine(int d, Vector3 axis) => (float)coneCosine[d, AxisIndex(axis)];

        Vector3[] border = renderer.ReadVolumeBorderLight();
        Vector4[] field = renderer.ReadVolumeField();
        Vector4[] grids = renderer.ReadVolumeGrids();

        if (layout == "stars")
            VolumeTestReport.Write(
                "cone solid angles (texel / block replica): "
                    + string.Join(
                        " ",
                        Enumerable
                            .Range(0, directions)
                            .Select(d => FormattableString.Invariant($"{d}:{coneAngle[d]:F4}/{replicaAngle[d]:F4}"))
                    )
            );
        VolumeTestReport.Write(
            $"[{layout}] border / replica / texel cone mean per direction: "
                + string.Join(
                    " ",
                    Enumerable
                        .Range(0, directions)
                        .Where(d => cones[d] > 0.01f || border[d].X > 0.01f)
                        .Select(d => FormattableString.Invariant($"{d}:{border[d].X:G4}/{replica[d]:G4}/{cones[d]:G4}"))
                )
        );

        var normals = new (string Name, Vector3 N)[]
        {
            ("up", Vector3.UnitY),
            ("tilt39", Vector3.Normalize(new(0.8f, 1, 0))),
            ("+x", Vector3.UnitX),
            ("+z", Vector3.UnitZ),
            ("down", -Vector3.UnitY),
        };
        var places = new Vector3[]
        {
            new(0.01f, 0.01f, 0.01f),
            new(2, 0.01f, 0.01f),
            new(4, 0.01f, 0.01f),
            new(6, 0.01f, 0.01f),
            new(0.01f, -1.55f, 0.01f),
            new(0.01f, -1.3f, 0.01f),
            new(4, -1.55f, 0.01f),
            new(-4, -1.55f, 0.01f),
            new(-6, -1.55f, 0.01f),
        };
        foreach ((string name, Vector3 n) in normals)
        {
            float m = IrradianceImage(renderer, n);
            float mr = CosineMean(map, n, t => t.Red);
            float e = CosineMean(far, n, FarRed);
            float ex =
                n.X * n.X * CosineMean(far, new(n.X >= 0 ? 1 : -1, 0, 0), FarRed)
                + n.Y * n.Y * CosineMean(far, new(0, n.Y >= 0 ? 1 : -1, 0), FarRed)
                + n.Z * n.Z * CosineMean(far, new(0, 0, n.Z >= 0 ? 1 : -1), FarRed);
            float q = ReaderLobe(d => cones[d], n, SourceCosine);
            float qOmega = ReaderLobe(d => cones[d], n, OmegaCosine);
            float qCone = ReaderLobe(d => cones[d], n, ConeCosine);
            float b = ReaderLobe(d => border[d].X, n, SourceCosine);
            float bCone = ReaderLobe(d => border[d].X, n, ConeCosine);
            var cells = new List<string>();
            foreach (Vector3 place in places)
            for (int level = 0; level < VolumeSweepLayout.Levels; level++)
            {
                Vector4 grid = grids[level];
                Vector3 c = (place - new Vector3(grid.X, grid.Y, grid.Z)) / grid.W;
                int side = VolumeSweepLayout.SideOf(level);
                (int X, int Y, int Z) cell = ((int)MathF.Floor(c.X), (int)MathF.Floor(c.Y), (int)MathF.Floor(c.Z));
                if (cell.X < 0 || cell.Y < 0 || cell.Z < 0 || cell.X >= side || cell.Y >= side || cell.Z >= side)
                    continue;
                int local = VolumeSweepLayout.CellIndex(level, cell);
                float f = ReaderLobe(d => field[VolumeSweepLayout.FieldIndex(level, d, local)].X, n, SourceCosine);
                float cellY = grid.Y + (cell.Y + 0.5f) * grid.W;
                cells.Add(
                    FormattableString.Invariant(
                        $"({place.X:F2},{place.Y:F2},{place.Z:F2})L{level}[cy {cellY:F3}]:F={f:G4} F/B={f / b:F3}"
                    )
                );
            }
            VolumeTestReport.Write(
                FormattableString.Invariant(
                    $"[{layout}] n={name}: M={m:G4} Mr={mr:G4} E={e:G4} Ex={ex:G4} Q={q:G4} QOmega={qOmega:G4} QCone={qCone:G4} B={b:G4} BCone={bCone:G4} | Mr/M={mr / m:F3} E/Mr={e / mr:F3} Ex/E={ex / e:F3} Q/Ex={q / ex:F3} QOmega/Ex={qOmega / ex:F3} QCone/Ex={qCone / ex:F3} B/Q={b / q:F3} B/E={b / e:F3} B/Mr={b / mr:F3} B/M={b / m:F3} BCone/Ex={bCone / ex:F3} | {string.Join(" ", cells)}"
                )
            );
        }

        // Per direction, the field over the border at the cells near the floor and at the eye, finest level.
        foreach (Vector3 place in new Vector3[] { new(0.01f, 0.01f, 0.01f), new(0.01f, -1.55f, 0.01f) })
        for (int level = 0; level < VolumeSweepLayout.Levels; level++)
        {
            Vector4 grid = grids[level];
            Vector3 c = (place - new Vector3(grid.X, grid.Y, grid.Z)) / grid.W;
            (int X, int Y, int Z) cell = ((int)MathF.Floor(c.X), (int)MathF.Floor(c.Y), (int)MathF.Floor(c.Z));
            int local = VolumeSweepLayout.CellIndex(level, cell);
            VolumeTestReport.Write(
                FormattableString.Invariant($"[{layout}] F_d/B_d at ({place.X:F2},{place.Y:F2})L{level}: ")
                    + string.Join(
                        " ",
                        Enumerable
                            .Range(0, directions)
                            .Where(d => border[d].X > 0.01f)
                            .Select(d =>
                                FormattableString.Invariant(
                                    $"{d}{FormatStep(d)}:{field[VolumeSweepLayout.FieldIndex(level, d, local)].X / border[d].X:F3}"
                                )
                            )
                    )
            );
        }
        border.Max(v => v.X).Should().BeGreaterThan(0, "the far light reaches the border");
    }

    private static string FormatStep(int d)
    {
        (int X, int Y, int Z) s = VolumeSweepLayout.DirectionStep(d);
        return FormattableString.Invariant($"({s.X},{s.Y},{s.Z})");
    }
}
