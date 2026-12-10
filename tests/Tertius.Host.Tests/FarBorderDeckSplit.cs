using System.Globalization;
using System.Numerics;
using Tertius.Assets;
using Tertius.Demo;
using Tertius.Host.Scripting;
using Tertius.Physics;
using Tertius.Rendering;
using Tertius.Simulation;
using static Tertius.Host.Tests.HostTesting;

namespace Tertius.Host.Tests;

/// <summary>
/// RESEARCH #191: the far light's loss in a demo scene, split as FarBorderLossTests splits it in an empty box. It runs the
/// script that <see cref="ScriptVariable"/> names with the light volume on and appends lines to the file that
/// <see cref="ReportVariable"/> names. All the terms are cosine-weighted mean radiance (red), the unit of the map's
/// irradiance image:
/// <list type="bullet">
/// <item>M, the camera's frame's map's irradiance image along the normal (captured at the eye);</item>
/// <item>E, the cosine integral of the far store on the CPU, with the stars' mean on its sky texels;</item>
/// <item>Q, the reader's quadrature (volume_filter.comp's weights, then the n² blend) of the far store's cone means;</item>
/// <item>B, the same quadrature of volume.borderLight;</item>
/// <item>F, the same quadrature of the field at a cell.</item>
/// </list>
/// An explicit test:
/// <c>TERTIUS_DECK_SPLIT_SCRIPT=x.json TERTIUS_DECK_SPLIT_REPORT=out.txt dotnet run --project tests/Tertius.Host.Tests -- -method "*FarBorderDeckSplit*" --explicit only</c>.
/// </summary>
[Collection(MeasurementCollection.Name)]
public sealed class FarBorderDeckSplit
{
    public const string ScriptVariable = "TERTIUS_DECK_SPLIT_SCRIPT";
    public const string ReportVariable = "TERTIUS_DECK_SPLIT_REPORT";
    private const int Directions = 32;
    private const int Levels = 3;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [Fact(Explicit = true)]
    public void SplitsTheDecksFarLightLoss()
    {
        string scriptPath = Environment.GetEnvironmentVariable(ScriptVariable) is { Length: > 0 } s
            ? s
            : throw new InvalidOperationException($"Set {ScriptVariable}.");
        string report = Environment.GetEnvironmentVariable(ReportVariable) is { Length: > 0 } r
            ? r
            : throw new InvalidOperationException($"Set {ReportVariable}.");
        string folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(report))!, "frames");
        Directory.CreateDirectory(folder);
        var script = Script.Load(Path.GetFullPath(scriptPath, RepositoryRoot()));
        using var world = new World(new() { DisposePhysics = true }, new JoltPhysicsBackend());
        using var vulkan = VulkanRenderer.CreateHeadless(
            new()
            {
                Width = script.Window.Width,
                Height = script.Window.Height,
                Impostors = false,
                Validation = false,
                LightVolume = true,
            }
        );
        // The scene with its art, from the content root (ContentFolders.Find); DemoScenes.All builds the gray box.
        SceneInstance scene = DemoScenes
            .For(ContentFolders.Find())
            .Single(candidate => candidate.Name == script.Scene)
            .Build(world, vulkan);
        using (var playback = new HeadlessPlayback(vulkan, script.Window, new PngFolder(folder)))
            ScriptRunner.Run(script: script, world: world, scene: scene, outputFolder: folder, playback: playback);

        Measure(vulkan, line => File.AppendAllLines(report, [line]));
    }

    private static (int X, int Y, int Z) DirectionStep(int d)
    {
        int octant = d / 4;
        int major = d % 4;
        int[] v = [1, 1, 1];
        if (major < 3)
            v[major] = 3;
        return (v[0] * (1 - 2 * (octant & 1)), v[1] * (1 - 2 * ((octant >> 1) & 1)), v[2] * (1 - 2 * (octant >> 2)));
    }

    private static Vector3 SourceOf(int d)
    {
        (int X, int Y, int Z) step = DirectionStep(d);
        return -Vector3.Normalize(new(step.X, step.Y, step.Z));
    }

    private static int SideOf(int level) => level == Levels - 1 ? 18 : 16;

    private static int FirstCellOf(int level) => level * 4096;

    private static int FieldIndex(int level, int d, int local) =>
        Directions * FirstCellOf(level) + d * SideOf(level) * SideOf(level) * SideOf(level) + local;

    private static int ConeOf(Vector3 unit)
    {
        int nearest = -1;
        for (int d = 0; d < Directions; d++)
        {
            Vector3 source = SourceOf(d);
            if (unit.X * source.X < 0 || unit.Y * source.Y < 0 || unit.Z * source.Z < 0)
                continue;
            if (nearest < 0 || Vector3.Dot(unit, source) > Vector3.Dot(unit, SourceOf(nearest)))
                nearest = d;
        }
        return nearest;
    }

    /// <summary>The reader's lobe: per axis normal the mean over the directions at <paramref name="weight"/>, then the n² blend.</summary>
    private static float ReaderLobe(Func<int, float> value, Vector3 n, Func<int, Vector3, float> weight)
    {
        float Axis(Vector3 axis)
        {
            float sum = 0,
                total = 0;
            for (int d = 0; d < Directions; d++)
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
                int i = (y * size + x) * 4;
                texels.Add(
                    new(
                        Direction: CubeFaces.Direction((CubeFace)face, (x + 0.5f) / size, (y + 0.5f) / size),
                        SolidAngle: (float)CubeFaces.TexelSolidAngle(x, y, size),
                        Red: (float)data[i],
                        Alpha: (float)data[i + 3]
                    )
                );
            }
        }
        return texels;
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

    private static float IrradianceImage(VulkanRenderer renderer, int map, Vector3 n)
    {
        (CubeFace face, float s, float t) = CubeFaces.Locate(n);
        Half[] data = renderer.ReadEnvironmentFace(map: map, face: face, level: 0, image: EnvironmentImage.Irradiance);
        int size = (int)MathF.Sqrt(data.Length / 4);
        float fx = Math.Clamp(s * size - 0.5f, 0, size - 1),
            fy = Math.Clamp(t * size - 0.5f, 0, size - 1);
        int x0 = (int)fx,
            y0 = (int)fy,
            x1 = Math.Min(x0 + 1, size - 1),
            y1 = Math.Min(y0 + 1, size - 1);
        float ax = fx - x0,
            ay = fy - y0;
        float R(int x, int y) => (float)data[(y * size + x) * 4];
        return (1 - ay) * ((1 - ax) * R(x0, y0) + ax * R(x1, y0)) + ay * ((1 - ax) * R(x0, y1) + ax * R(x1, y1));
    }

    private static string F(FormattableString s) => s.ToString(Invariant);

    private static void Measure(VulkanRenderer renderer, Action<string> write)
    {
        int map = renderer.LastScene.MapCount - 1;
        float pixelAngle = renderer.LastScene.Constants.Params.Z;
        Vector4 root = renderer.LastScene.Constants.RootRotation;
        // sky.glsl, rootAxesOf: the direction in the root frame's axes.
        Vector3 RootAxesOf(Vector3 d)
        {
            Vector3 u = -new Vector3(root.X, root.Y, root.Z);
            return d + 2 * Vector3.Cross(u, Vector3.Cross(u, d) + root.W * d);
        }
        float Stars(Vector3 d) => StarField.MeanRadiance(RootAxesOf(d), pixelAngle).X;
        List<Texel> far = Texels(renderer.ReadFarLightFace);
        float FarRed(Texel t) => t.Red + t.Alpha * Stars(t.Direction);

        var coneSum = new double[Directions];
        var coneAngle = new double[Directions];
        double skyAngle = 0;
        foreach (Texel t in far)
        {
            int d = ConeOf(t.Direction);
            coneSum[d] += t.SolidAngle * FarRed(t);
            coneAngle[d] += t.SolidAngle;
            skyAngle += t.SolidAngle * t.Alpha;
        }
        float[] cones = new float[Directions];
        for (int d = 0; d < Directions; d++)
            cones[d] = (float)(coneSum[d] / coneAngle[d]);
        float OmegaCosine(int d, Vector3 axis) => (float)coneAngle[d] * SourceCosine(d, axis);

        Vector3[] border = renderer.ReadVolumeBorderLight();
        Vector4[] field = renderer.ReadVolumeField();
        Vector4[] grids = renderer.ReadVolumeGrids();
        // The filter's own lobes (volume_filter.comp), twelve per cell: the diffuse lobe toward +X is side 0.
        Vector4[] filtered = renderer.ReadVolumeFiltered();
        write(F($"pixelAngle {pixelAngle:G4} root ({root.X:F3},{root.Y:F3},{root.Z:F3},{root.W:F3}) sky solid angle {skyAngle:F3} sr"));
        for (int level = 0; level < Levels; level++)
            write(F($"grid L{level}: corner ({grids[level].X:F2},{grids[level].Y:F2},{grids[level].Z:F2}) width {grids[level].W:F3}"));
        write(
            "cone: border / far-store cone mean / source: "
                + string.Join(
                    " ",
                    Enumerable
                        .Range(0, Directions)
                        .Select(d =>
                            F($"{d}({SourceOf(d).X:F2},{SourceOf(d).Y:F2},{SourceOf(d).Z:F2}):{border[d].X:G4}/{cones[d]:G4}")
                        )
                )
        );

        // The floor under the eye: the planes within 1.5 m of the eye across, below it, whose normals lean the most toward
        // the eye's up. The camera's frame's up on the deck is unknown here, so take the planes' summed normal below the eye.
        (Vector4[] areaNormals, Vector3[] places, int[] facings, _) = renderer.ReadVolumePlaneVisibility();
        Vector3 PlaceOf(int k, out int level)
        {
            int cell = k / 6;
            level = Math.Min(cell / 4096, Levels - 1);
            int local = cell - FirstCellOf(level);
            int side = SideOf(level);
            var c = new Vector3(local % side, local / side % side, local / (side * side));
            Vector4 g = grids[level];
            return new Vector3(g.X, g.Y, g.Z) + (c + Vector3.Clamp(places[k], Vector3.Zero, Vector3.One)) * g.W;
        }
        // The up guess: the station's +X (the deck is the bay's -X wall's inner face); checked against the planes.
        Vector3 up = Vector3.UnitX;
        Vector3 upSum = Vector3.Zero;
        float floorHeight = float.NegativeInfinity;
        for (int k = 0; k < areaNormals.Length; k++)
        {
            if (facings[k] < 0 || areaNormals[k].W <= 0)
                continue;
            Vector3 p = PlaceOf(k, out int level);
            Vector3 n = Vector3.Normalize(new(areaNormals[k].X, areaNormals[k].Y, areaNormals[k].Z));
            float height = Vector3.Dot(p, up);
            Vector3 across = p - height * up;
            if (height >= -0.5f || across.Length() > 2.5f || Vector3.Dot(n, up) < 0.9f)
                continue;
            upSum += new Vector3(areaNormals[k].X, areaNormals[k].Y, areaNormals[k].Z);
            floorHeight = MathF.Max(floorHeight, height);
        }
        Vector3 floorNormal = upSum == Vector3.Zero ? up : Vector3.Normalize(upSum);
        write(F($"floor under the eye: height {floorHeight:F3} m along +X, summed normal ({floorNormal.X:F3},{floorNormal.Y:F3},{floorNormal.Z:F3})"));

        var normals = new (string Name, Vector3 N)[]
        {
            ("up", floorNormal),
            ("+x", Vector3.UnitX),
            ("-x", -Vector3.UnitX),
            ("+y", Vector3.UnitY),
            ("+z", Vector3.UnitZ),
            ("-z", -Vector3.UnitZ),
        };
        // The eye, and points on the floor (cell center heights just above it) under the eye and 3, 6 and 9 m out along ±Z.
        var placesToRead = new List<(string Name, Func<float, Vector3> P)> { ("eye", _ => new(0.01f, 0.01f, 0.01f)) };
        foreach (float out_ in new[] { 0f, 3f, 6f, 9f, -3f, -6f })
            placesToRead.Add((F($"floor z{out_:+0;-0;0}"), w => up * (floorHeight + 0.5f * w + 0.01f) + new Vector3(0, 0.01f, out_ + 0.01f)));
        foreach ((string name, Vector3 n) in normals)
        {
            float m = IrradianceImage(renderer, map, n);
            float e = CosineMean(far, n, FarRed);
            float eNoStars = CosineMean(far, n, t => t.Red);
            float q = ReaderLobe(d => cones[d], n, SourceCosine);
            float qOmega = ReaderLobe(d => cones[d], n, OmegaCosine);
            float b = ReaderLobe(d => border[d].X, n, SourceCosine);
            float bOmega = ReaderLobe(d => border[d].X, n, OmegaCosine);
            write(
                F(
                    $"n={name}: M={m:G4} E={e:G4} E(no stars)={eNoStars:G4} Q={q:G4} QOmega={qOmega:G4} B={b:G4} BOmega={bOmega:G4} | E/M={e / m:F3} Q/E={q / e:F3} QOmega/E={qOmega / e:F3} B/Q={b / q:F3}"
                )
            );
            foreach ((string placeName, Func<float, Vector3> placeAt) in placesToRead)
            for (int level = 0; level < Levels; level++)
            {
                Vector4 grid = grids[level];
                Vector3 place = placeAt(grid.W);
                Vector3 c = (place - new Vector3(grid.X, grid.Y, grid.Z)) / grid.W;
                int side = SideOf(level);
                (int X, int Y, int Z) cell = ((int)MathF.Floor(c.X), (int)MathF.Floor(c.Y), (int)MathF.Floor(c.Z));
                if (cell.X < 0 || cell.Y < 0 || cell.Z < 0 || cell.X >= side || cell.Y >= side || cell.Z >= side)
                    continue;
                int local = cell.X + side * (cell.Y + side * cell.Z);
                float f = ReaderLobe(d => field[FieldIndex(level, d, local)].X, n, SourceCosine);
                Vector3 center = new Vector3(grid.X, grid.Y, grid.Z) + (new Vector3(cell.X, cell.Y, cell.Z) + new Vector3(0.5f)) * grid.W;
                // The GPU lobe exists only along the six axes; the up normal is +X here.
                string lobe = n == Vector3.UnitX
                    ? F($" lobe={filtered[(FirstCellOf(level) + local) * 12].X:G4} lobe/M={filtered[(FirstCellOf(level) + local) * 12].X / m:F3}")
                    : "";
                write(F($"  n={name} {placeName} L{level} cell center up {Vector3.Dot(center, up):F2} m: F={f:G4} F/B={f / b:F3} F/M={f / m:F3}") + lobe);
            }
        }

        // Per direction at the floor cell under the eye and at the eye, every level: F_d / B_d, with the source's
        // elevation above the floor's plane.
        foreach ((string placeName, Func<float, Vector3> placeAt) in placesToRead.Take(4))
        for (int level = 0; level < Levels; level++)
        {
            Vector4 grid = grids[level];
            Vector3 place = placeAt(grid.W);
            Vector3 c = (place - new Vector3(grid.X, grid.Y, grid.Z)) / grid.W;
            (int X, int Y, int Z) cell = ((int)MathF.Floor(c.X), (int)MathF.Floor(c.Y), (int)MathF.Floor(c.Z));
            int side = SideOf(level);
            if (cell.X < 0 || cell.Y < 0 || cell.Z < 0 || cell.X >= side || cell.Y >= side || cell.Z >= side)
                continue;
            int local = cell.X + side * (cell.Y + side * cell.Z);
            write(
                F($"F_d/B_d {placeName} L{level}: ")
                    + string.Join(
                        " ",
                        Enumerable
                            .Range(0, Directions)
                            .Where(d => border[d].X > 1e-3f)
                            .OrderByDescending(d => Vector3.Dot(SourceOf(d), floorNormal))
                            .Select(d =>
                                F(
                                    $"{d}[el {MathF.Asin(Math.Clamp(Vector3.Dot(SourceOf(d), floorNormal), -1, 1)) * 180 / MathF.PI:F0}° B {border[d].X:G3}]:{field[FieldIndex(level, d, local)].X / border[d].X:F3}"
                                )
                            )
                    )
            );
        }
    }
}
