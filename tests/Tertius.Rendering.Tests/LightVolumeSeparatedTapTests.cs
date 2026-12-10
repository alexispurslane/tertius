using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The separated tap (#191, THE SEPARATED TAP in volume_separation.comp). A tap of a cell C takes the light of the cell
/// S one cell upstream, and the line between their field points passes it or closes it. A closed tap is separated when
/// no cell N beside both C and S has a tap from C and a tap to S that both pass. A separated tap ends on surfaces that
/// span its whole cone, such as a room's walls, so the planes that close it give their light over the whole share that
/// the line does not pass. A closed tap with a way around its occluder gives only the occluder's projected area,
/// because the rest of its cone passes the occluder. The tests read the pure diagonal directions, whose sweep has one
/// tap of weight 1, so an entry whose tap is closed holds only the light of the planes that close it.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeSeparatedTapTests
{
    /// <summary>
    /// In a closed room of glowing walls 5 m a side, every diagonal entry of the 0.5 m grid inside the room whose tap
    /// the walls close carries the walls' radiance. Without the fill, the tap into the room's corner cell took only the
    /// corner's small wall patches, 0.33 of the walls' light, and passed it down the room's diagonal.
    /// </summary>
    [Fact]
    public void ATapThatARoomsWallsSeparateTakesTheWallsLightOverItsWholeClosedShare()
    {
        VulkanRenderer renderer = LightVolumeFurnaceTests.Renderer();
        try
        {
            LightVolumeFurnaceTests.RenderRoom(renderer, size: 5);
            const int level = 1;
            Vector4 grid = renderer.ReadVolumeGrids()[level];
            ClosedDiagonalEntries entries = ReadClosedDiagonalEntries(
                renderer: renderer,
                level: level,
                grid: grid,
                inside: place =>
                {
                    var offset = Vector3.Abs(place - LightVolumeFurnaceTests.Center);
                    return MathF.Max(offset.X, MathF.Max(offset.Y, offset.Z)) <= 2.5f - grid.W / 2;
                },
                radiance: LightVolumeFurnaceTests.Glow.X
            );

            VolumeTestReport.Write(
                $"separated taps in a glowing room: {entries.Count} closed diagonal entries, light from "
                    + $"{entries.Lowest:F3} to {entries.Highest:F3} of the walls'"
            );
            entries.Count.Should().BeGreaterThan(0, "the walls close the diagonal taps of the cells beside them");
            entries
                .Lowest.Should()
                .BeGreaterThan(0.95f, "a tap that walls separate ends on the walls over its whole cone");
            entries.Highest.Should().BeLessThan(1.05f, "the walls give their light once");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A glowing card 0.15 m square in open air, 0.6 of a 0.25 m cell, closes some diagonal taps of the cells around
    /// it, but each closed tap has a way around the card. So the closed taps take the card's light by its projected
    /// area only. If the card filled each tap that it closes, its light would grow by the inverse of that area.
    /// </summary>
    [Fact]
    public void ATapWithAWayAroundASmallCardTakesOnlyTheCardsProjectedArea()
    {
        const float radiance = 8;
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(radiance, 0, 0))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: glow,
                    position: new(0.03f, -0.02f, -1.06f),
                    scale: new(0.15f, 0.15f, 0.01f),
                    chainDepth: TestChains.CamerasFrame,
                    entity: 1
                )
            );
            renderer.Render(scene, 1f);
            const int level = 0;
            Vector4 grid = renderer.ReadVolumeGrids()[level];
            ClosedDiagonalEntries entries = ReadClosedDiagonalEntries(
                renderer: renderer,
                level: level,
                grid: grid,
                inside: _ => true,
                radiance: radiance
            );

            VolumeTestReport.Write(
                $"a small card's closed taps: {entries.Count} closed diagonal entries, light from "
                    + $"{entries.Lowest:F3} to {entries.Highest:F3} of the card's"
            );
            entries.Count.Should().BeGreaterThan(0, "the card closes the diagonal taps whose lines cross it");
            entries
                .Highest.Should()
                .BeLessThan(0.5f, "light passes around a card smaller than a cell, so the card covers only its area");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The count of the diagonal entries whose one tap is closed and takes some light, and the lowest and highest of
    /// their emission over
    /// <c>radiance</c>.
    /// </summary>
    private readonly record struct ClosedDiagonalEntries(int Count, float Lowest, float Highest);

    /// <summary>
    /// Reads the sweep preparation's emission of every entry of <paramref name="level"/> along a pure diagonal
    /// direction whose cell lies wholly in its grid's share, is <paramref name="inside"/> at its center, and whose one
    /// tap, to a source cell inside the grid, is closed and takes some light.
    /// </summary>
    private static ClosedDiagonalEntries ReadClosedDiagonalEntries(
        VulkanRenderer renderer,
        int level,
        Vector4 grid,
        Func<Vector3, bool> inside,
        float radiance
    )
    {
        uint[] taps = renderer.ReadVolumeTaps();
        uint[] prep = renderer.ReadVolumeSweepPrep();
        int side = VolumeSweepLayout.SideOf(level);
        int count = 0;
        float lowest = float.MaxValue;
        float highest = 0;
        for (int z = 0; z < side; z++)
        for (int y = 0; y < side; y++)
        for (int x = 0; x < side; x++)
        {
            Vector3 place = new Vector3(grid.X, grid.Y, grid.Z) + (new Vector3(x, y, z) + new Vector3(0.5f)) * grid.W;
            if (VolumeSweepLayout.CellShare(level, grid, (x, y, z)) < 1 || !inside(place))
                continue;
            int local = VolumeSweepLayout.CellIndex(level, (x, y, z));
            int global = VolumeSweepLayout.FirstCellOf(level) + local;
            for (int d = 3; d < VolumeSweepLayout.Directions; d += 4)
            {
                (int X, int Y, int Z) step = VolumeSweepLayout.DirectionStep(d);
                (int X, int Y, int Z) sign = (Math.Sign(step.X), Math.Sign(step.Y), Math.Sign(step.Z));
                (int X, int Y, int Z) source = (x - sign.X, y - sign.Y, z - sign.Z);
                if (
                    Math.Min(source.X, Math.Min(source.Y, source.Z)) < 0
                    || Math.Max(source.X, Math.Max(source.Y, source.Z)) >= side
                )
                    continue;
                uint tap = taps[2 * (VolumeSweepLayout.TapSlot(sign) * VolumeSweepLayout.CellCount + global)];
                if ((tap & 0xffff) != 0)
                    continue;
                uint emission = prep[4 * VolumeSweepLayout.FieldIndex(level, d, local)];
                float share = (float)BitConverter.UInt16BitsToHalf((ushort)(emission & 0xffff)) / radiance;
                if (share <= 0)
                    continue;
                count++;
                lowest = MathF.Min(lowest, share);
                highest = MathF.Max(highest, share);
            }
        }
        return new(count, count == 0 ? 0 : lowest, highest);
    }
}
