using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE EMISSION FADE (#191, volume.glsl): a plane sends its whole light while it lies inside the read's reach, 7.5 m from
/// the camera along the farthest axis, and nothing from 8.5 m, where the outer grid's box ends at the nearest. Its weight
/// depends on its place and the camera alone, so a plane that the outer grid holds before and after a snap sends the
/// same light at both placements, and a plane that enters or leaves the box at a snap sends nothing on either side. The
/// snap test needs the snap switch (TERTIUS_DEBUG_VOLUME_SNAP), so the class runs in the process environment's
/// collection.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class LightVolumeEmissionFadeTests
{
    private const string SnapSwitch = "TERTIUS_DEBUG_VOLUME_SNAP";

    private static readonly Vector3 Glow = new(4f, 2f, 1f);

    /// <summary>
    /// A closed room of 14 m a side around the eye, whose walls glow with L and reflect nothing (the furnace of
    /// <see cref="LightVolumeFurnaceTests"/>). Its walls lie up to 7.18 m from the eye, inside the read's reach, so each
    /// sends its whole light: every field entry of every cell inside the room, on every level, carries L within 5%.
    /// </summary>
    [Fact]
    public void AClosedRoomWhoseWallsLieInsideTheReadsReachGivesEveryCellOnEveryLevelTheWallsFullRadiance()
    {
        VulkanRenderer renderer = LightVolumeFurnaceTests.Renderer();
        try
        {
            const float half = 7f;
            LightVolumeFurnaceTests.RenderRoom(renderer, 2 * half);
            Vector4[] field = renderer.ReadVolumeField();
            Vector4[] grids = renderer.ReadVolumeGrids();
            float[] worst = new float[VolumeSweepLayout.Levels];
            for (int level = 0; level < VolumeSweepLayout.Levels; level++)
            {
                Vector4 grid = grids[level];
                int side = VolumeSweepLayout.SideOf(level);
                worst[level] = 1;
                for (int cx = 0; cx < side; cx++)
                for (int cy = 0; cy < side; cy++)
                for (int cz = 0; cz < side; cz++)
                {
                    Vector3 place =
                        new Vector3(grid.X, grid.Y, grid.Z) + (new Vector3(cx, cy, cz) + new Vector3(0.5f)) * grid.W;
                    var inRoom = Vector3.Abs(place - LightVolumeFurnaceTests.Center);
                    if (MathF.Max(inRoom.X, MathF.Max(inRoom.Y, inRoom.Z)) > half - grid.W)
                        continue;
                    int local = VolumeSweepLayout.CellIndex(level, (cx, cy, cz));
                    for (int d = 0; d < VolumeSweepLayout.Directions; d++)
                    {
                        float ratio =
                            field[VolumeSweepLayout.FieldIndex(level, d, local)].X / LightVolumeFurnaceTests.Glow.X;
                        if (MathF.Abs(ratio - 1) > MathF.Abs(worst[level] - 1))
                            worst[level] = ratio;
                    }
                }
            }
            string record = string.Join(", ", worst.Select((w, level) => $"level {level} {w:F3}"));
            VolumeTestReport.Write($"emission fade, 14 m furnace: worst entry per level of L: {record}");

            worst.Should().OnlyContain(w => w >= 0.95f && w <= 1.05f, $"every wall sends its whole light ({record})");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A wide glowing panel 8.75 m from the eye, inside the outer grid's box and past the fade's outer edge, in the dark:
    /// it sends nothing, so no field entry of any level holds light.
    /// </summary>
    [Fact]
    public void AGlowingPanelPastTheFadesOuterEdgeLeavesEveryFieldEntryDark()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            Vector4[] field = FieldWithAPanel(renderer, panel: 8.75f, eye: Vector3.Zero);
            float brightest = field.Max(entry => MathF.Max(entry.X, MathF.Max(entry.Y, entry.Z)));
            VolumeTestReport.Write($"emission fade, panel at 8.75 m: brightest field entry {brightest:G4}");

            brightest.Should().Be(0f, "a plane past the fade's outer edge sends nothing");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The eye stands at z = 0.05 m, so the outer grid's box runs from z = -9 to 9 m. The snap switch moves the 1 m grid's
    /// snap by 0.6 of a cell, and the same eye then has the box of the next snap, from -8 to 10 m: the two placements of
    /// one snap, with the eye held still (the move shifts the box by one cell along x and y as well). A wide glowing panel faces the eye from <paramref name="panel"/> m along +z. At
    /// 7.8 m both boxes hold it, in the fade, in the second and the third layer from the +z face. At 9.3 m only the moved
    /// box holds it, past the fade. Either way it sends the same light at both placements, so every field entry of the
    /// cells that both boxes hold, and of the finer grids, which do not move, is the same within 1% of the brightest.
    /// </summary>
    /// <remarks>
    /// A fade whose weight depended on the plane's layer in the outer grid (the prototype ad79cbbf9) gave the panel at
    /// 7.8 m a different weight at each placement. Without a fade, the panel at 9.3 m sent its whole light from the moved
    /// box and none from the other. The panel stays out of the box's last layer: a plane there sends nothing along a
    /// direction that leaves the grid (planeRates), so its light differs between placements by itself. At 8.45 m, in the
    /// last layer of one box, a cell beside the panel read 0.96 and 1.36 of the panel's faded light.
    /// </remarks>
    [Theory]
    [InlineData(7.8f)]
    [InlineData(9.3f)]
    public void AGlowingPanelSendsTheSameLightAtBothPlacementsOfTheOuterGridsSnap(float panel)
    {
        var eye = new Vector3(0, 0, 0.05f);
        (Vector4[] plain, Vector4[] plainGrids) = WithSnapSwitch(value: null, eye: eye, panel: panel);
        (Vector4[] moved, Vector4[] movedGrids) = WithSnapSwitch(value: "0;0;0.6", eye: eye, panel: panel);
        int outer = VolumeSweepLayout.Levels - 1;
        Vector4 plainOuter = plainGrids[outer],
            movedOuter = movedGrids[outer];
        var shift = Vector3.Round(
            (
                new Vector3(movedOuter.X, movedOuter.Y, movedOuter.Z)
                - new Vector3(plainOuter.X, plainOuter.Y, plainOuter.Z)
            ) / plainOuter.W
        );
        shift.Z.Should().Be(1, "the moved snap puts the outer grid one cell further along +z");

        float brightest = 0,
            largest = 0;
        string at = "";
        for (int level = 0; level < VolumeSweepLayout.Levels; level++)
        {
            int side = VolumeSweepLayout.SideOf(level);
            (int X, int Y, int Z) by = level == outer ? ((int)shift.X, (int)shift.Y, (int)shift.Z) : (0, 0, 0);
            for (int cx = Math.Max(0, by.X); cx < Math.Min(side, side + by.X); cx++)
            for (int cy = Math.Max(0, by.Y); cy < Math.Min(side, side + by.Y); cy++)
            for (int cz = Math.Max(0, by.Z); cz < Math.Min(side, side + by.Z); cz++)
            for (int d = 0; d < VolumeSweepLayout.Directions; d++)
            {
                float a = plain[
                    VolumeSweepLayout.FieldIndex(level, d, VolumeSweepLayout.CellIndex(level, (cx, cy, cz)))
                ].X;
                int movedCell = VolumeSweepLayout.CellIndex(level, (cx - by.X, cy - by.Y, cz - by.Z));
                float b = moved[VolumeSweepLayout.FieldIndex(level, d, movedCell)].X;
                brightest = MathF.Max(brightest, MathF.Max(a, b));
                if (MathF.Abs(a - b) > largest)
                {
                    largest = MathF.Abs(a - b);
                    at = $"level {level} cell ({cx}, {cy}, {cz}) direction {d}: {a:G4} and {b:G4}";
                }
            }
        }
        string record = $"brightest {brightest:G4}, largest difference {largest:G4} at {at}";
        VolumeTestReport.Write($"emission fade, panel at {panel} m across the outer snap: {record}");

        largest
            .Should()
            .BeLessThanOrEqualTo(0.01f * brightest, $"the panel's weight does not depend on the grid ({record})");
    }

    private static (Vector4[] Field, Vector4[] Grids) WithSnapSwitch(string? value, Vector3 eye, float panel)
    {
        string? previous = Environment.GetEnvironmentVariable(SnapSwitch);
        Environment.SetEnvironmentVariable(SnapSwitch, value);
        try
        {
            VulkanRenderer renderer = Gpu.VolumeRenderer();
            try
            {
                Vector4[] field = FieldWithAPanel(renderer, panel: panel, eye: eye);
                return (field, renderer.ReadVolumeGrids());
            }
            finally
            {
                Gpu.DisposeAndAssertClean(renderer);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(SnapSwitch, previous);
        }
    }

    // The volume's field after 8 frames of a dark scene with one panel, 6 m wide and high, that faces the eye from
    // `panel` m along +z and glows with Glow.
    private static Vector4[] FieldWithAPanel(VulkanRenderer renderer, float panel, Vector3 eye)
    {
        MeshId plane = renderer.CreateMesh(Primitives.Plane(1f));
        MaterialId glow = EnvironmentScenes.Emissive(renderer, Glow);
        RenderSnapshot scene = Gpu.DarkSnapshot();
        scene.Camera.Position = eye;
        scene.Camera.PreviousPosition = eye;
        scene.Instances.Add(
            EnvironmentScenes.Facing(
                plane: plane,
                material: glow,
                center: new(0, 0, panel),
                normal: -Vector3.UnitZ,
                halfSize: 3f,
                chainDepth: TestChains.CamerasFrame
            )
        );
        for (int frame = 0; frame < 8; frame++)
            EnvironmentScenes.Still(renderer, scene, time: 1);
        return renderer.ReadVolumeField();
    }
}
