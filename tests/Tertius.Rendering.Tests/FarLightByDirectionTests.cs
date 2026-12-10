using System.Globalization;
using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The far light by direction (#191, #204, #208): each cell's lobe toward an axis takes the far field of each direction
/// in the shape that the cone's light has at the eye, by the far store's exact cosine integrals (volume.glsl, THE FAR
/// LOBES). An eye in open space sees every direction's line reach the border, so its lobe for each axis normal is the
/// far store's cosine-weighted mean radiance for that normal, wherever the far light lies inside the cones. The far
/// field comes from thin lines on 64 arcs per place of the border (far_light.glsl), so a far light that fills a small
/// part of a cone has their sampling error. #204 measured the 32-cone quadrature under far light that lies unevenly in
/// the cones: an upward normal read 3.45 times the truth under a ring at the horizon, and 0.83 of it under one panel at
/// 45°.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class FarLightByDirectionTests
{
    /// <summary>The radiance of a glowing panel.</summary>
    private const float Radiance = 20f;

    /// <summary>
    /// How many times as far out as in #204 a layout can stand, and as large, so that the eye sees the same light.
    /// #204's walls stand 14 m out, 5 m past the border. From the border's places, 9 m nearer, they lie in other
    /// directions and look larger than from the eye. From 560 m out, both see the same.
    /// </summary>
    private const float FarOut = 40;

    /// <summary>The normals that #204 measured, by name.</summary>
    private static readonly (string Name, Vector3 N)[] Normals =
    [
        ("up", Vector3.UnitY),
        ("tilt39", Vector3.Normalize(new(0.8f, 1, 0))),
        ("+x", Vector3.UnitX),
        ("+z", Vector3.UnitZ),
        ("down", -Vector3.UnitY),
    ];

    private static VulkanRenderer Renderer(int? parts = null) =>
        Gpu.Headless(
            width: 160,
            height: 90,
            environmentMap: SceneEnvironmentMap.Default with
            {
                FaceSize = EnvironmentScenes.FaceSize,
                FacesPerFrame = CubeFaces.Count,
            },
            lightVolume: true,
            farLightParts: parts
        );

    /// <summary>
    /// A rectangle of the plane mesh (half size 1) whose front faces <paramref name="normal"/>,
    /// <paramref name="halfUp"/> along world Y and <paramref name="halfSide"/> across.
    /// </summary>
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
        var localX = Vector3.Transform(Vector3.UnitX, rotation);
        var localZ = Vector3.Transform(Vector3.UnitZ, rotation);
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

    /// <summary>
    /// Four glowing walls 14 m out on ±X and ±Z, facing the eye, from <paramref name="low"/> to <paramref name="high"/>
    /// m in Y, all times <paramref name="scale"/>.
    /// </summary>
    private static void AddRing(
        RenderSnapshot snapshot,
        MeshId plane,
        MaterialId glow,
        float low,
        float high,
        float scale
    )
    {
        foreach (Vector3 axis in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitZ })
            snapshot.Instances.Add(
                Panel(
                    plane: plane,
                    material: glow,
                    center: scale * (14 * axis + new Vector3(0, (low + high) / 2, 0)),
                    normal: -axis,
                    halfUp: scale * (high - low) / 2,
                    halfSide: scale * 14
                )
            );
    }

    /// <summary>
    /// #204's layouts of far light beyond the box, <paramref name="scale"/> times as far out and as large, black
    /// elsewhere: "ring" from −4° to 12° of elevation, "low band" from 2° to 9.7°, "high band" from 10° to 30°,
    /// "overhead" one square 6 m on a side 17 m away at 45° toward +Z. A layout that ends in " over floor" adds a black
    /// floor 1.7 m below the eye, and "under roof h" a black roof h m above it that reaches 10 m out on every side.
    /// "dark" has no far light.
    /// </summary>
    internal static RenderSnapshot Layout(VulkanRenderer renderer, string layout, float scale)
    {
        MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
        MaterialId glow = EnvironmentScenes.Emissive(renderer, new(Radiance, Radiance, Radiance));
        MaterialId black = EnvironmentScenes.Emissive(renderer, Vector3.Zero);
        RenderSnapshot snapshot = EnvironmentScenes.Dark();
        snapshot.Ambient = default;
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
        string[] words = layout.Replace(" over floor", "", StringComparison.Ordinal).Split(" under roof ");
        if (words.Length == 2)
            snapshot.Instances.Add(
                EnvironmentScenes.Facing(
                    plane: plane,
                    material: black,
                    center: new(0, float.Parse(words[1], CultureInfo.InvariantCulture), 0),
                    normal: -Vector3.UnitY,
                    halfSize: 10,
                    chainDepth: TestChains.CamerasFrame
                )
            );
        switch (words[0])
        {
            case "ring":
                AddRing(snapshot: snapshot, plane: plane, glow: glow, low: -1, high: 3, scale: scale);
                break;
            case "low band":
                AddRing(snapshot: snapshot, plane: plane, glow: glow, low: 0.5f, high: 2.4f, scale: scale);
                break;
            case "high band":
                AddRing(snapshot: snapshot, plane: plane, glow: glow, low: 2.47f, high: 8.08f, scale: scale);
                break;
            case "dark":
                break;
            case "overhead":
                snapshot.Instances.Add(
                    EnvironmentScenes.Square(
                        plane: plane,
                        material: glow,
                        center: scale * new Vector3(0, 12, 12),
                        halfSize: scale * 3,
                        chainDepth: TestChains.CamerasFrame
                    )
                );
                break;
            default:
                throw new ArgumentException($"no layout {layout}", nameof(layout));
        }
        return snapshot;
    }

    /// <summary>The six diffuse lobes of the finest grid's cell that holds the eye.</summary>
    internal static Vector4[] EyeLobes(VulkanRenderer renderer)
    {
        Vector4 grid = renderer.ReadVolumeGrids()[0];
        var cell = (
            X: (int)MathF.Floor(-grid.X / grid.W),
            Y: (int)MathF.Floor(-grid.Y / grid.W),
            Z: (int)MathF.Floor(-grid.Z / grid.W)
        );
        int global = VolumeSweepLayout.FirstCellOf(0) + VolumeSweepLayout.CellIndex(0, cell);
        return renderer.ReadVolumeFiltered()[(global * 12)..(global * 12 + 6)];
    }

    /// <summary>
    /// The reader's diffuse light for <paramref name="n"/> from a cell's six lobes: volumeLobes' n² blend of the three
    /// axes toward n.
    /// </summary>
    internal static float ReaderRed(Vector4[] lobes, Vector3 n) =>
        n.X * n.X * lobes[n.X < 0 ? 1 : 0].X
        + n.Y * n.Y * lobes[n.Y < 0 ? 3 : 2].X
        + n.Z * n.Z * lobes[n.Z < 0 ? 5 : 4].X;

    /// <summary>
    /// The far store's cosine-weighted mean red toward <paramref name="n"/>, by each texel's exact solid angle, with
    /// the stars' mean on its sky texels as the border adds it: the irradiance over π that the far light gives a
    /// surface facing <paramref name="n"/>.
    /// </summary>
    private static float FarCosineMean(VulkanRenderer renderer, Vector3 n)
    {
        float pixelAngle = 2 * MathF.Tan(Gpu.Fov / 2) / 90;
        double sum = 0,
            total = 0;
        for (int face = 0; face < CubeFaces.Count; face++)
        {
            Half[] data = renderer.ReadFarLightFace((CubeFace)face);
            int size = (int)MathF.Sqrt(data.Length / 4);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                Vector3 unit = CubeFaces.Direction((CubeFace)face, (x + 0.5f) / size, (y + 0.5f) / size);
                float c = Vector3.Dot(unit, n);
                if (c <= 0)
                    continue;
                Vector4 texel = EnvironmentScenes.Texel(face: data, size: size, x: x, y: y);
                double w = c * CubeFaces.TexelSolidAngle(x, y, size);
                sum += w * (texel.X + (texel.W == 0 ? StarField.MeanRadiance(unit, pixelAngle).X : 0));
                total += w;
            }
        }
        return (float)(sum / total);
    }

    /// <summary>
    /// Renders <paramref name="layout"/> until it settles and returns, per normal of <see cref="Normals"/>, the eye
    /// cell's reader light and the far store's cosine mean E.
    /// </summary>
    private static (float Lobe, float E)[] LobesAndCosineMeans(string layout, float scale, int? parts = null)
    {
        VulkanRenderer renderer = Renderer(parts);
        try
        {
            RenderSnapshot snapshot = Layout(renderer: renderer, layout: layout, scale: scale);
            for (int frame = 0; frame < 6; frame++)
                EnvironmentScenes.Still(renderer, snapshot, time: 1);
            Vector4[] lobes = EyeLobes(renderer);
            (float Lobe, float E)[] rows =
            [
                .. Normals.Select(normal => (ReaderRed(lobes, normal.N), FarCosineMean(renderer, normal.N))),
            ];
            VolumeTestReport.Write(
                $"[{layout}, {scale} times as far, {parts?.ToString(CultureInfo.InvariantCulture) ?? "default"} parts per axis] eye lobe over the far store's cosine mean E: "
                    + string.Join(
                        "; ",
                        Normals.Select(
                            (normal, i) =>
                                FormattableString.Invariant(
                                    $"{normal.Name} {rows[i].Lobe:G4}/{rows[i].E:G4} = {rows[i].Lobe / rows[i].E:F3}"
                                )
                        )
                    )
            );
            return rows;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A white matte wall 3 m ahead of the eye in open space, under a uniform sky. The planes' gather
    /// (volume_bounce.comp) reads the bounce-0 filter's lobes, which hold the far lobes (THE FAR LOBES), so the wall
    /// reflects the sky. The field holds the near light, so its directions whose lines from the eye end on the wall
    /// carry the wall's radiance: the paint's reflectance 0.8 times the sky, which lights the wall's whole front
    /// hemisphere.
    /// </summary>
    [Fact]
    public void AMatteWallInOpenSpaceBouncesTheSkysLightIntoTheField()
    {
        var sky = new Vector3(0.6f, 0.4f, 0.25f);
        VulkanRenderer renderer = Renderer();
        try
        {
            MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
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
            snapshot.Instances.Add(
                EnvironmentScenes.Square(
                    plane: plane,
                    material: EnvironmentScenes.Matte(renderer),
                    center: new(0, 0, 3),
                    halfSize: 2,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            for (int frame = 0; frame < 6; frame++)
                EnvironmentScenes.Still(renderer, snapshot, time: 1);

            Vector4 grid = renderer.ReadVolumeGrids()[0];
            var cell = (
                X: (int)MathF.Floor(-grid.X / grid.W),
                Y: (int)MathF.Floor(-grid.Y / grid.W),
                Z: (int)MathF.Floor(-grid.Z / grid.W)
            );
            int local = VolumeSweepLayout.CellIndex(0, cell);
            Vector4[] field = renderer.ReadVolumeField();
            var rows = new List<string>();
            for (int d = 0; d < VolumeSweepLayout.Directions; d++)
            {
                // The directions tilted toward +Z whose light comes from +Z: their lines from the eye meet the wall
                // within 1 m of its center.
                (int X, int Y, int Z) step = VolumeSweepLayout.DirectionStep(d);
                if (step.Z != -3)
                    continue;
                Vector4 light = field[VolumeSweepLayout.FieldIndex(0, d, local)];
                rows.Add(
                    FormattableString.Invariant($"{d}: {light.X / sky.X:F3} of the sky, transmission {light.W:F3}")
                );
                (light.X / sky.X)
                    .Should()
                    .BeInRange(0.7f, 0.9f, $"direction {d}'s line ends on the wall, which reflects 0.8 of the sky");
            }
            VolumeTestReport.Write($"matte wall's bounce of the sky at the eye: {string.Join("; ", rows)}");
            rows.Should().HaveCount(4);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// In open space the eye's lobe for each axis normal is the far store's cosine mean, within 6% for a light far out.
    /// With the cosine of each cone's source in place of the cone's shape at the eye, the upward normal read 3.45 times
    /// the truth under the ring. From #204's own 14 m the high band reads 1.57 of the truth: its light enters at places
    /// that stand nearer to it, and the sweeps spread it less on the way to the eye than its distance does. The tilted
    /// normal reads the n² blend of three axes, which no table makes exact, so the report holds it and the test does
    /// not. A normal whose E is below 5% of the layout's largest E sees almost no far light, and the bound skips it.
    /// Whole cones read 0.94 to 0.98 of E far out. With THE TURNED LINES of 3 × 3 parts the ring read 0.93 to 0.96: a
    /// place samples its part's light along arcs, and light near a part's edge can fall in the next part, whose shape at
    /// the eye differs. So 3 × 3 parts keep 8%.
    /// </summary>
    [Theory]
    [InlineData("ring", FarOut, 0.06f, 1)]
    [InlineData("low band", FarOut, 0.06f, 1)]
    [InlineData("high band", FarOut, 0.06f, 1)]
    [InlineData("overhead", FarOut, 0.06f, 1)]
    [InlineData("ring", 1f, 0.6f, 1)]
    [InlineData("low band", 1f, 0.6f, 1)]
    [InlineData("high band", 1f, 0.6f, 1)]
    [InlineData("overhead", 1f, 0.6f, 1)]
    [InlineData("ring", FarOut, 0.08f, 3)]
    [InlineData("low band", FarOut, 0.08f, 3)]
    [InlineData("high band", FarOut, 0.08f, 3)]
    [InlineData("overhead", FarOut, 0.08f, 3)]
    public void InOpenSpaceTheEyesLobeForEachAxisIsTheFarStoresCosineMeanWhereverTheFarLightLiesInTheCones(
        string layout,
        float scale,
        float tolerance,
        int parts
    )
    {
        (float Lobe, float E)[] rows = LobesAndCosineMeans(layout, scale, parts);

        float largest = rows.Max(row => row.E);
        largest.Should().BeGreaterThan(0, "the far light lies beyond the box, in the far store");
        for (int i = 0; i < Normals.Length; i++)
        {
            if (Normals[i].Name == "tilt39" || rows[i].E < 0.05f * largest)
                continue;
            (rows[i].Lobe / rows[i].E)
                .Should()
                .BeInRange(
                    1 - tolerance,
                    1 + tolerance,
                    $"the {Normals[i].Name} lobe takes the far light by its own cosine (lobe {rows[i].Lobe}, E {rows[i].E})"
                );
        }
    }

    /// <summary>
    /// Over a black floor 1.7 m below the eye, and under a black roof too, some lines from the eye end on the floor or
    /// the roof inside the box. The far store holds what the eye sees beyond the box, so its cosine mean E is the most
    /// far light that a lobe can take. The sweeps only take light away on the way from the border, so no axis lobe
    /// exceeds E by more than the lines' error: the 32-cone quadrature gave an upward normal 2.4 times E under the low
    /// band and a roof 5 m up. A lobe can fall short of E. The sweeps carry a cone's light along the one line of its
    /// source. Under the roof 2.5 m up the band from 2° to 9.7° shows below the roof's edge, but the nearest lines rise
    /// or fall 17.5°, and the roof and the floor close them: the lobes take 0.15 of E (VolumeTestReport).
    /// </summary>
    [Theory]
    [InlineData("ring over floor")]
    [InlineData("high band over floor")]
    [InlineData("overhead over floor")]
    [InlineData("low band under roof 2.5 over floor")]
    [InlineData("low band under roof 3.5 over floor")]
    [InlineData("low band under roof 5 over floor")]
    public void OverAFloorAndUnderARoofTheEyesLobeForEachAxisTakesNoMoreThanTheFarStoresCosineMean(string layout)
    {
        (float Lobe, float E)[] rows = LobesAndCosineMeans(layout, FarOut);

        float largest = rows.Max(row => row.E);
        largest.Should().BeGreaterThan(0, "the far light lies beyond the box, in the far store");
        for (int i = 0; i < Normals.Length; i++)
        {
            if (Normals[i].Name == "tilt39" || rows[i].E < 0.05f * largest)
                continue;
            (rows[i].Lobe / rows[i].E)
                .Should()
                .BeLessThanOrEqualTo(
                    1.06f,
                    $"the {Normals[i].Name} lobe takes at most the far light that the eye sees (lobe {rows[i].Lobe}, E {rows[i].E})"
                );
        }
    }

    /// <summary>
    /// THE TURNED LINES (volume.glsl): under a black roof that reaches 10 m out, the eye sees the low band below the
    /// roof's edge, from 2° to 9.7° of elevation. The cones that hold the band have sources 17.5° and 35.3° up, and their
    /// lines from the eye meet the roof before the border, so the whole cone along its source gave the lobes 0.15 to 0.91
    /// of E (#205). A cone's lowest parts travel a few degrees above the horizon and pass under the roof's edge. So with
    /// 3 × 3 parts the lobe for each axis takes at least four fifths of E, and still no more than the far light that the
    /// eye sees. A part of 2 × 2 spans half its cone, and its line rises higher: under the roof 2.5 m up it took 0.68 of E,
    /// so 2 × 2 must take at least three fifths.
    /// </summary>
    [Theory]
    [InlineData("low band under roof 2.5 over floor", 2)]
    [InlineData("low band under roof 3.5 over floor", 2)]
    [InlineData("low band under roof 5 over floor", 2)]
    [InlineData("low band under roof 2.5 over floor", 3)]
    [InlineData("low band under roof 3.5 over floor", 3)]
    [InlineData("low band under roof 5 over floor", 3)]
    public void UnderALowRoofTheTurnedLinesBringTheEyeTheBandThatShowsBelowTheRoofsEdge(string layout, int parts)
    {
        (float Lobe, float E)[] rows = LobesAndCosineMeans(layout, FarOut, parts);

        float largest = rows.Max(row => row.E);
        largest.Should().BeGreaterThan(0, "the far light lies beyond the box, in the far store");
        for (int i = 0; i < Normals.Length; i++)
        {
            if (Normals[i].Name == "tilt39" || rows[i].E < 0.05f * largest)
                continue;
            (rows[i].Lobe / rows[i].E)
                .Should()
                .BeInRange(
                    parts == 2 ? 0.6f : 0.8f,
                    1.06f,
                    $"the {Normals[i].Name} lobe takes the band below the roof's edge (lobe {rows[i].Lobe}, E {rows[i].E})"
                );
        }
    }
}
