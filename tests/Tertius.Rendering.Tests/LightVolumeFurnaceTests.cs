using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The furnace (#191): a closed cube room around the eye, inside the light volume's box, whose walls glow with one
/// radiance L and reflect nothing. Every line from a place inside the room ends on a wall, so the light that arrives
/// at every place, from every direction, is L: a surface there takes the irradiance πL, and the diffuse radiance that
/// the readers compare (the map's irradiance, the field's lobes) is L. The walls' light reaches the field through
/// their planes alone, because the far store is black inside the box (face_light.glsl, THE FAR MASK). So the room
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
    internal static void RenderRoom(VulkanRenderer renderer, float size)
    {
        MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
        MaterialId glow = EnvironmentScenes.Emissive(renderer, Glow);
        RenderSnapshot snapshot = EnvironmentScenes.Dark();
        snapshot.Ambient = default;
        float half = size / 2;
        foreach (Vector3 axis in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
        foreach (float side in new[] { -1f, 1f })
            snapshot.Instances.Add(
                EnvironmentScenes.Facing(
                    plane: plane,
                    material: glow,
                    center: Center + half * side * axis,
                    normal: -side * axis,
                    halfSize: half + 0.05f,
                    chainDepth: TestChains.CamerasFrame
                )
            );
        for (int frame = 0; frame < 8; frame++)
            EnvironmentScenes.Still(renderer, snapshot, time: 1);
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
                    // Only the cells wholly inside the room: a cell that holds a wall holds the wall's planes.
                    if (MathF.Max(inRoom.X, MathF.Max(inRoom.Y, inRoom.Z)) > half - grid.W)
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
}
