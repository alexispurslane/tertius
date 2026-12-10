using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The furnace (#191): a closed cube room around the eye, inside the light volume's box, whose walls glow with one
/// radiance L and reflect nothing. Every line from a place inside the room ends on a wall, so the light that arrives
/// at every place, from every direction, is L: a surface there takes the irradiance πL, and the diffuse radiance that
/// the readers compare (the map's irradiance, the field's lobes) is L. The walls' light reaches the field through
/// their planes alone, because the far store holds no surface inside the far box (volume_layout.glsl). So the room
/// checks that the planes' glow crosses the volume's cells and levels without loss, at sizes that one level, two
/// levels and all three levels hold.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeFurnaceTests
{
    /// <summary>The walls' radiance.</summary>
    internal static readonly Vector3 Glow = new(2f, 1f, 0.5f);

    /// <summary>
    /// A renderer with the map at the tests' face size, drawing every face in each frame, and the light volume on.
    /// </summary>
    internal static VulkanRenderer Renderer() =>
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
    /// The room's center. It stands off the eye by a little, so that no wall lies on a line of any grid.
    /// </summary>
    internal static readonly Vector3 Center = new(0.13f, 0.07f, 0.11f);

    /// <summary>
    /// Renders 8 frames of a closed cube room of <paramref name="size"/> m a side around <see cref="Center"/>, whose
    /// walls glow with <see cref="Glow"/> and reflect nothing, in the dark.
    /// </summary>
    internal static void RenderRoom(VulkanRenderer renderer, float size) => RenderRooms(renderer, (size, Glow));

    /// <summary>
    /// Renders 8 frames, in the dark, of closed cube rooms around <see cref="Center"/>, one inside the other. The walls
    /// of each face inward, emit its radiance and reflect nothing. A size is in m a side.
    /// </summary>
    internal static void RenderRooms(VulkanRenderer renderer, params (float Size, Vector3 Radiance)[] rooms)
    {
        MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
        RenderSnapshot snapshot = EnvironmentScenes.Dark();
        snapshot.Ambient = default;
        foreach ((float size, Vector3 radiance) in rooms)
            AddRoom(
                snapshot: snapshot,
                plane: plane,
                walls: EnvironmentScenes.Emissive(renderer, radiance),
                half: size / 2
            );
        for (int frame = 0; frame < 8; frame++)
            EnvironmentScenes.Still(renderer, snapshot, time: 1);
    }

    internal static void AddRoom(RenderSnapshot snapshot, MeshId plane, MaterialId walls, float half)
    {
        foreach (Vector3 axis in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
        foreach (float side in new[] { -1f, 1f })
            snapshot.Instances.Add(
                EnvironmentScenes.Facing(
                    plane: plane,
                    material: walls,
                    center: Center + half * side * axis,
                    normal: -side * axis,
                    halfSize: half + 0.05f,
                    chainDepth: TestChains.CamerasFrame
                )
            );
    }

    /// <summary>
    /// A closed room of <paramref name="size"/> m a side around the eye: the field in every cell that lies wholly
    /// inside the room carries the walls' radiance from every direction, within 5%, and so does the map's irradiance
    /// at the eye.
    /// </summary>
    [Theory]
    [InlineData(2f)]
    [InlineData(5f)]
    [InlineData(10f)]
    public void InsideAClosedRoomOfGlowingWallsEveryCellTakesTheWallsRadianceFromEveryDirection(float size)
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            float half = size / 2;
            RenderRoom(renderer, size);

            Vector3 irradiance = Vector3.Zero;
            for (int face = 0; face < CubeFaces.Count; face++)
            {
                Half[] texels = renderer.ReadEnvironmentFace(
                    map: 0,
                    face: (CubeFace)face,
                    level: 0,
                    image: EnvironmentImage.Irradiance
                );
                int texelSide = (int)MathF.Sqrt(texels.Length / 4);
                irradiance += EnvironmentScenes.AsColor(
                    EnvironmentScenes.Texel(face: texels, size: texelSide, x: texelSide / 2, y: texelSide / 2)
                );
            }
            irradiance /= CubeFaces.Count;

            Vector4[] field = renderer.ReadVolumeField();
            Vector4[] grids = renderer.ReadVolumeGrids();
            var rows = new List<string>();
            float worst = 1;
            string worstAt = "";
            for (int level = 0; level < VolumeSweepLayout.Levels; level++)
            {
                Vector4 grid = grids[level];
                int cells = VolumeSweepLayout.SideOf(level);
                var ratios = new List<float>();
                var off = new List<(float Ratio, string At)>();
                for (int cx = 0; cx < cells; cx++)
                for (int cy = 0; cy < cells; cy++)
                for (int cz = 0; cz < cells; cz++)
                {
                    Vector3 place =
                        new Vector3(grid.X, grid.Y, grid.Z) + (new Vector3(cx, cy, cz) + new Vector3(0.5f)) * grid.W;
                    var inRoom = Vector3.Abs(place - Center);
                    // Only the cells wholly inside the room, those along its walls too: a cell that holds a wall holds the
                    // wall's planes. The 2 mm cover the rounding of a place.
                    if (MathF.Max(inRoom.X, MathF.Max(inRoom.Y, inRoom.Z)) > half - grid.W / 2 - 0.002f)
                        continue;
                    int local = VolumeSweepLayout.CellIndex(level, (cx, cy, cz));
                    for (int d = 0; d < VolumeSweepLayout.Directions; d++)
                    {
                        float ratio = field[VolumeSweepLayout.FieldIndex(level, d, local)].X / Glow.X;
                        ratios.Add(ratio);
                        if (MathF.Abs(ratio - 1) > 0.05f)
                        {
                            Vector3 offset = place - Center;
                            off.Add((ratio, $"({offset.X:F2}, {offset.Y:F2}, {offset.Z:F2}) d{d} {ratio:F2}"));
                        }
                        if (MathF.Abs(ratio - 1) > MathF.Abs(worst - 1))
                        {
                            worst = ratio;
                            worstAt = $"level {level} cell ({cx}, {cy}, {cz}) direction {d}";
                        }
                    }
                }
                if (ratios.Count == 0)
                {
                    rows.Add($"level {level}: no cell inside");
                    continue;
                }
                ratios.Sort();
                rows.Add(
                    $"level {level}: {ratios.Count} entries, {off.Count} off by more than 5%, min {ratios[0]:F3} median {ratios[ratios.Count / 2]:F3} max {ratios[^1]:F3}, worst: "
                        + string.Join(
                            ", ",
                            off.OrderBy(o => MathF.Abs(o.Ratio - 1)).Reverse().Take(6).Select(o => o.At)
                        )
                );
            }
            VolumeTestReport.Write(
                $"furnace {size} m: map irradiance {irradiance.X / Glow.X:F3} of L; {string.Join("; ", rows)}; worst {worst:F3} at {worstAt}"
            );

            (irradiance.X / Glow.X)
                .Should()
                .BeInRange(0.95f, 1.05f, "the map at the eye sees the glowing walls in every direction");
            worst
                .Should()
                .BeInRange(
                    0.95f,
                    1.05f,
                    $"every line from a cell inside the room ends on a wall that glows with L ({string.Join("; ", rows)}; worst at {worstAt})"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A glowing corridor 2.2 m wide and high, 12 m long along z, around the eye: its walls run through the finest
    /// grid's fading layer at its z faces. The eye stands 0.115 m along +z from a lattice point of the grid, so a cell of
    /// the layer at the -z face has a share of 0.04 and hands 0.96 of its light over to the coarser grid. The coarser
    /// cell that holds a wall cell's place has its center behind the wall, so the wall closes the hand-over's line, and
    /// the light of the wall fills that part (THE HAND-OVER'S FILL in volume_prep.comp). A field point in
    /// the corridor sees the walls in every direction, so every field entry of such a wall cell carries the walls'
    /// radiance within 5%. The cells where two walls meet are left out: their entries along the edge fall short for other
    /// reasons, at a share of 1 too.
    /// </summary>
    /// <remarks>
    /// Without the fill, these entries read as low as 0.023 of L: the wall closed the hand-over, and that
    /// part of the cell's light was lost. With it, the lowest reads 0.966.
    /// </remarks>
    [Fact]
    public void AWallCellInTheFinestGridsFadingLayerTakesTheWallsRadianceFromEveryDirection()
    {
        VulkanRenderer renderer = Renderer();
        try
        {
            RenderCorridor(renderer);
            Vector4[] field = renderer.ReadVolumeField();
            Vector4 grid = renderer.ReadVolumeGrids()[0];
            Vector3[] fieldPoints = renderer.ReadVolumeFieldPoints();
            var ratios = new List<(float Ratio, string At)>();
            int side = VolumeSweepLayout.SideOf(0);
            const int cz = 0;
            for (int cy = 0; cy < side; cy++)
            for (int cx = 0; cx < side; cx++)
            {
                int local = VolumeSweepLayout.CellIndex(0, (cx, cy, cz));
                Vector3 center =
                    new Vector3(grid.X, grid.Y, grid.Z) + (new Vector3(cx, cy, cz) + new Vector3(0.5f)) * grid.W;
                Vector3 point = center + fieldPoints[VolumeSweepLayout.FirstCellOf(0) + local] * grid.W;
                bool nearX = MathF.Abs(center.X) > CorridorInside - grid.W,
                    nearY = MathF.Abs(center.Y) > CorridorInside - grid.W;
                if (nearX == nearY || MathF.Abs(point.X) >= CorridorInside || MathF.Abs(point.Y) >= CorridorInside)
                    continue;
                for (int d = 0; d < VolumeSweepLayout.Directions; d++)
                {
                    // Two faults of the grid's last layer, not of the hand-over, leave out two kinds of direction. Along a
                    // direction that leaves the grid through the cell's own face, the cell's plane sees no tap downstream
                    // and sends nothing (planeRates). Along a direction toward the cell's wall, a border tap's line ends at
                    // the source cell's center, which lies in the wall, and the wall closes it (THE BORDER TAPS).
                    (int X, int Y, int Z) step = VolumeSweepLayout.DirectionStep(d);
                    float towardWall = nearX ? step.X * center.X : step.Y * center.Y;
                    if (step.Z < 0 || towardWall > 0)
                        continue;
                    ratios.Add(
                        (field[VolumeSweepLayout.FieldIndex(0, d, local)].X / Glow.X, $"({cx}, {cy}, {cz}) d{d}")
                    );
                }
            }
            List<(float Ratio, string At)> sorted = [.. ratios.OrderBy(r => r.Ratio)];
            string record =
                $"{sorted.Count} entries, min {sorted[0].Ratio:F3} median {sorted[sorted.Count / 2].Ratio:F3} max {sorted[^1].Ratio:F3}, lowest: "
                + string.Join(", ", sorted.Take(4).Select(r => $"{r.At} {r.Ratio:F2}"));
            VolumeTestReport.Write($"glowing corridor, wall cells of the fading layer: {record}");

            sorted.Should().NotBeEmpty("the corridor's walls cross the fading layer at the -z face");
            sorted[0]
                .Ratio.Should()
                .BeGreaterThanOrEqualTo(0.95f, $"every line from the corridor ends on a wall ({record})");
            sorted[^1].Ratio.Should().BeLessThanOrEqualTo(1.05f, $"no wall glows brighter than L ({record})");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // The eye of the corridor: 0.46 of a 0.25 m cell along +z from the lattice point at the origin.
    private static readonly Vector3 Eye = new(0, 0, 0.115f);

    // The distance of the corridor's inner faces from its axis, in m.
    private const float CorridorInside = 1.1f;

    // Renders 8 frames, from Eye, of a closed corridor around the origin, 2.2 m wide and high inside and 12 m long along z, whose
    // walls and end caps are boxes 0.08 m thick that glow with Glow and reflect nothing, in the dark.
    private static void RenderCorridor(VulkanRenderer renderer)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId glow = EnvironmentScenes.Emissive(renderer, Glow);
        RenderSnapshot snapshot = EnvironmentScenes.Dark();
        snapshot.Ambient = default;
        snapshot.Camera.Position = snapshot.Camera.PreviousPosition = Eye;
        const float wall = CorridorInside + 0.04f,
            span = 2 * CorridorInside + 0.16f;
        Vector3[] places =
        [
            new(-wall, 0, 0),
            new(wall, 0, 0),
            new(0, -wall, 0),
            new(0, wall, 0),
            new(0, 0, -6.04f),
            new(0, 0, 6.04f),
        ];
        Vector3[] sizes =
        [
            new(0.08f, span, 12),
            new(0.08f, span, 12),
            new(span, 0.08f, 12),
            new(span, 0.08f, 12),
            new(span, span, 0.08f),
            new(span, span, 0.08f),
        ];
        for (int i = 0; i < places.Length; i++)
            snapshot.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: glow,
                    position: places[i],
                    scale: sizes[i],
                    chainDepth: TestChains.CamerasFrame,
                    entity: (uint)i + 1
                )
            );
        for (int frame = 0; frame < 8; frame++)
            EnvironmentScenes.Still(renderer, snapshot, time: 1);
    }
}
