using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE FAR LIGHT AT A PLACE (#208, far_light.glsl): the light volume takes the far light at each place of its border,
/// and the sweeps carry it inward (volume.glsl, THE BORDER'S PLACES and THE FAR FIELD). The far store looks out from the
/// eye, and a cell away from the eye sees other surfaces in the same direction. The sweeps spread the light over
/// neighboring cells, so the tests allow a cell more or less light than the exact value.
/// <para>
/// The eye stands at the origin, in the dark. The light volume's box runs from −9 m to 9 m along each axis, and the
/// glowing panels stand outside it.
/// </para>
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class FarLightAtAPlaceTests
{
    /// <summary>The radiance of a glowing panel.</summary>
    private const float Radiance = 20f;

    /// <summary>
    /// The far store at the size that the demo uses: a line ends on its surface within a texel, 0.7° here.
    /// </summary>
    private static VulkanRenderer Renderer() =>
        Gpu.Headless(
            width: 160,
            height: 90,
            environmentMap: SceneEnvironmentMap.Default with
            {
                FacesPerFrame = CubeFaces.Count,
            },
            lightVolume: true
        );

    private readonly record struct Panel(float Glow, Vector3 Center, Vector3 Normal, float HalfSize);

    /// <summary>
    /// Settles a scene of <paramref name="panels"/> alone and returns the filtered lobes of every cell.
    /// </summary>
    private static Vector4[] LobesOf(VulkanRenderer renderer, params ReadOnlySpan<Panel> panels)
    {
        MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
        RenderSnapshot snapshot = EnvironmentScenes.Dark();
        snapshot.Ambient = default;
        foreach (Panel panel in panels)
            snapshot.Instances.Add(
                EnvironmentScenes.Facing(
                    plane: plane,
                    material: EnvironmentScenes.Emissive(renderer, new(panel.Glow)),
                    center: panel.Center,
                    normal: panel.Normal,
                    halfSize: panel.HalfSize,
                    chainDepth: TestChains.CamerasFrame
                )
            );
        for (int frame = 0; frame < 4; frame++)
            EnvironmentScenes.Still(renderer, snapshot, time: 1);
        return renderer.ReadVolumeFiltered();
    }

    /// <summary>
    /// The red of the diffuse lobe toward +Z of the outer grid's cell that holds <paramref name="place"/>.
    /// </summary>
    private static float LobeTowardZ(Vector4[] lobes, Vector3 place)
    {
        int level = VolumeSweepLayout.Levels - 1;
        (int X, int Y, int Z) cell = (
            (int)MathF.Floor(place.X + 9),
            (int)MathF.Floor(place.Y + 9),
            (int)MathF.Floor(place.Z + 9)
        );
        return lobes[(VolumeSweepLayout.FirstCellOf(level) + VolumeSweepLayout.CellIndex(level, cell)) * 12 + 4].X;
    }

    /// <summary>
    /// The diffuse light that a panel square to Z at <paramref name="panel"/> gives a surface at
    /// <paramref name="place"/> that faces +Z, as a radiance: the panel's radiance times the mean of cos⁴ / (π
    /// distance²) over its face.
    /// </summary>
    private static float LightOf(Panel panel, Vector3 place)
    {
        const int Steps = 64;
        double sum = 0;
        for (int i = 0; i < Steps; i++)
        for (int j = 0; j < Steps; j++)
        {
            Vector3 to =
                panel.Center
                + panel.HalfSize * new Vector3((2 * i + 1f) / Steps - 1, (2 * j + 1f) / Steps - 1, 0)
                - place;
            double squared = to.LengthSquared();
            double cosine = to.Z / Math.Sqrt(squared);
            sum += cosine * cosine / (Math.PI * squared);
        }
        double area = 4 * panel.HalfSize * panel.HalfSize;
        return (float)(panel.Glow * area * sum / (Steps * Steps));
    }

    /// <summary>
    /// A dark wall <paramref name="wallAhead"/> m ahead hides a glowing panel 20 m ahead from the eye. A cell behind the
    /// wall, <paramref name="cellAhead"/> m ahead, sees the whole panel and takes its light. Until #208 the far store was
    /// black behind the near wall, and the cell took nothing. The wall at 6 m stands for a window's frame: with it in the far
    /// store, the cells behind it stay dark.
    /// </summary>
    [Theory]
    [InlineData(2f, 1f, 6.5f)]
    [InlineData(6f, 3f, 7.5f)]
    public void ACellTakesTheLightOfAFarPanelThatANearWallHidesFromTheEye(
        float wallAhead,
        float wallHalf,
        float cellAhead
    )
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            var panel = new Panel(Glow: Radiance, Center: new(0, 0, 20), Normal: -Vector3.UnitZ, HalfSize: 4);
            var wall = new Panel(
                Glow: 0,
                Center: new(0, 0, wallAhead),
                Normal: -Vector3.UnitZ,
                HalfSize: wallHalf
            );
            var place = new Vector3(0.5f, 0.5f, cellAhead);

            float lobe = LobeTowardZ(LobesOf(renderer, panel, wall), place);
            float expected = LightOf(panel, place);

            VolumeTestReport.Write($"panel behind a wall {wallAhead} m ahead: lobe {lobe:G4}, exact {expected:G4}");
            (lobe / expected).Should().BeInRange(0.6f, 1.4f, "nothing stands between the cell and the panel");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A dark wall 11 m ahead reaches from 1.5 m to 21.5 m along X, and a glowing panel 30 m ahead from −5 to 5 m. The
    /// eye sees the panel past the wall's edge. A cell 6.5 m along X and Z stands before the wall, which hides the whole
    /// panel from it. Until #208 the cell took the light that the eye saw in the cell's directions.
    /// </summary>
    [Fact]
    public void ACellBeforeADarkWallBeyondTheBoxTakesNoLightOfAPanelThatTheEyeSeesPastTheWall()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            var panel = new Panel(Glow: Radiance, Center: new(0, 0, 30), Normal: -Vector3.UnitZ, HalfSize: 5);
            var wall = new Panel(Glow: 0, Center: new(11.5f, 0, 11), Normal: -Vector3.UnitZ, HalfSize: 10);

            Vector4[] lobes = LobesOf(renderer, panel, wall);
            float hidden = LobeTowardZ(lobes, new(6.5f, 0.5f, 6.5f));
            float open = LobeTowardZ(lobes, new(-0.5f, 0.5f, 6.5f));
            float expected = LightOf(panel, new(-0.5f, 0.5f, 6.5f));

            VolumeTestReport.Write(
                $"dark wall beyond the box: the cell before it {hidden:G4}, the cell that sees the panel {open:G4}, exact {expected:G4}"
            );
            (open / expected).Should().BeInRange(0.6f, 1.4f, "the cell on the eye's side of the edge sees the panel");
            hidden.Should().BeLessThan(0.1f * open, "the wall stands between the cell and the panel");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A glowing panel stands 13 m ahead and 3.5 m to the side, so a cell 7.5 m to that side takes 5.8 times the light
    /// of a cell 7.5 m to the other side. The sweeps spread the light, so the cells take a part of that contrast, at
    /// least 1.6 times. With the light that the eye sees, every cell took the same.
    /// </summary>
    [Fact]
    public void ACellOnAPanelsSideOfTheBoxTakesMoreOfItsLightThanACellAcrossTheBox()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            var panel = new Panel(Glow: Radiance, Center: new(3.5f, 0, 13), Normal: -Vector3.UnitZ, HalfSize: 1.5f);
            Vector4[] lobes = LobesOf(renderer, panel);

            var rows = new List<(float X, float Lobe, float Expected)>();
            for (float x = -7.5f; x <= 7.5f; x++)
            {
                var place = new Vector3(x, 0.5f, 5.5f);
                rows.Add((x, LobeTowardZ(lobes, place), LightOf(panel, place)));
            }

            VolumeTestReport.Write(
                "a nearby panel by place: "
                    + string.Join("; ", rows.Select(row => $"{row.X}: {row.Lobe:G4}/{row.Expected:G4}"))
            );
            (rows[^1].Lobe / rows[0].Lobe)
                .Should()
                .BeGreaterThan(1.6f, "the last cell stands on the panel's side, and the first one across the box");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A closed hall of black walls, 4 m high and <paramref name="half"/> m from its middle to each side wall, stands
    /// <paramref name="gap"/> m above a glowing ground. The eye stands in the hall, at <paramref name="eyeX"/>, <paramref name="eyeY"/> and
    /// <paramref name="eyeZ"/> m from its middle. No lobe of any cell in the hall may take the ground's light. The side
    /// walls lie inside the far box, just outside it, just inside and just outside the light volume's box, and far beyond it.
    /// In the first build of #208 a cell took the light of a cone by one transmission, and the ground lit a hall of 15 m from
    /// below at 5 times the light of its lamp.
    /// <para>
    /// In the last cases the eye stands 0.3 m from the floor, from a wall and from both. It then sees the part of that
    /// surface between the far box and the volume's box as a thin strip, and beside the strip the ground. A line that
    /// leaves the volume's box and crosses the surface just outside it goes behind the strip alone, so a step of the
    /// read must not pass over the strip (volume_layout.glsl, THE FAR BOX). There the ground lies 30 m below, outside the
    /// light volume's box, so that its light reaches the hall only as far light.
    /// </para>
    /// </summary>
    [Theory]
    [InlineData(4.05f, 0.1f, 0f, 0f, 0f)]
    [InlineData(7.05f, 0.1f, 0f, 0f, 0f)]
    [InlineData(8.05f, 0.1f, 0f, 0f, 0f)]
    [InlineData(8.95f, 0.1f, 0f, 0f, 0f)]
    [InlineData(9.05f, 0.1f, 0f, 0f, 0f)]
    [InlineData(15f, 0.1f, 0f, 0f, 0f)]
    [InlineData(15f, 0.1f, 0.45f, 0f, 0.45f)]
    [InlineData(20f, 0.1f, -0.3f, 0f, -0.3f)]
    [InlineData(15f, 30f, 0f, -1.7f, 0f)]
    [InlineData(20f, 30f, 0.45f, -1.7f, -0.45f)]
    [InlineData(15f, 30f, 14.7f, 0f, 0f)]
    [InlineData(15f, 30f, 14.7f, -1.7f, 0.45f)]
    public void NoCellInAClosedHallTakesTheLightOfAGlowingGroundBelowIt(
        float half,
        float gap,
        float eyeX,
        float eyeY,
        float eyeZ
    )
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            var inner = new Vector3(half, 2, half);
            var off = new Vector3(eyeX, eyeY, eyeZ);
            MeshId box = renderer.CreateMesh(Primitives.Box(new Vector3(0.5f)));
            MaterialId black = EnvironmentScenes.Emissive(renderer, Vector3.Zero);
            MaterialId glow = EnvironmentScenes.Emissive(renderer, new(Radiance));
            RenderSnapshot snapshot = EnvironmentScenes.Dark();
            snapshot.Ambient = default;
            for (int axis = 0; axis < 3; axis++)
            {
                // Each wall runs 0.5 m past the next one's outer face.
                Vector3 size = 2 * inner + new Vector3(1.2f);
                size[axis] = 0.1f;
                Vector3 place = Vector3.Zero;
                place[axis] = inner[axis] + 0.05f;
                Add(place, size, black);
                Add(-place, size, black);
            }
            Add(new(0, -2.6f - gap, 0), new(400, 1, 400), glow);
            for (int frame = 0; frame < 4; frame++)
                EnvironmentScenes.Still(renderer, snapshot, time: 1);

            Vector4[] lobes = renderer.ReadVolumeFiltered();
            Vector4[] grids = renderer.ReadVolumeGrids();
            float most = 0;
            int inside = 0;
            for (int level = 0; level < VolumeSweepLayout.Levels; level++)
            {
                int side = VolumeSweepLayout.SideOf(level);
                Vector4 grid = grids[level];
                for (int local = 0; local < side * side * side; local++)
                {
                    var c = new Vector3(local % side, local / side % side, local / (side * side));
                    // Only the cells wholly inside the hall: a cell that holds a wall can hold the light of its outer
                    // face.
                    Vector3 reach =
                        Vector3.Abs(new Vector3(grid.X, grid.Y, grid.Z) + (c + new Vector3(0.5f)) * grid.W + off)
                        + new Vector3(0.5f * grid.W);
                    if (!Vector3.LessThanOrEqualAll(reach, inner))
                        continue;
                    inside++;
                    for (int lobe = 0; lobe < 12; lobe++)
                        most = MathF.Max(most, lobes[(VolumeSweepLayout.FirstCellOf(level) + local) * 12 + lobe].X);
                }
            }

            VolumeTestReport.Write($"closed hall {half} m, {gap} m above the ground, eye {off}: most {most:G4} in {inside} cells");
            inside.Should().BeGreaterThan(2500, "the hall holds a good part of the finer grids");
            most.Should().BeLessThan(0.001f * Radiance, "the hall's walls are closed");

            void Add(Vector3 place, Vector3 size, MaterialId material) =>
                snapshot.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: material,
                        position: place - off,
                        scale: size,
                        chainDepth: TestChains.CamerasFrame,
                        radius: 0.5f * size.Length()
                    )
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
