using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The sweep's rounded taps (volume_prep.comp, PR #129 package P): a tap's pass is the share of its 16 parallel rays
/// that cross no mark, and the sweep takes a tap with a pass of at least 0.5 as clear and a tap below 0.5 as closed. A
/// mark that a bundle only grazes so does not dim the light that passes it, and a cell that a bundle mostly misses
/// sends no light through.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeRoundedTapsTests
{
    /// <summary>One unorm16 step of the prepared weights, with room for the product's rounding.</summary>
    private const float WeightTolerance = 2f / 65535;

    private readonly record struct Tap(float Pass, float Weight, float Fraction, bool Covered);

    /// <summary>
    /// Every sweep tap of the finest grid's cells that lie wholly in it (share 1), in a frame with three thin slanted
    /// panels: the tap's pass, the weight that the prep gave it, its stencil weight, and whether it can hold light from
    /// a surface (a cover) or the cell keeps less than its whole light.
    /// </summary>
    private static List<Tap> TapsOfSlantedPanels()
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId matte = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            RenderSnapshot scene = Gpu.DarkSnapshot();
            (Vector3 Position, Quaternion Turn)[] panels =
            [
                (new(0.2f, -0.3f, -1.0f), Quaternion.CreateFromYawPitchRoll(0.5f, 0.35f, 0.1f)),
                (new(-0.6f, 0.4f, -0.7f), Quaternion.CreateFromYawPitchRoll(1.2f, -0.6f, 0.3f)),
                (new(0.7f, 0.6f, 0.5f), Quaternion.CreateFromYawPitchRoll(-0.3f, 1.1f, -0.4f)),
            ];
            uint entity = 1;
            foreach ((Vector3 position, Quaternion turn) in panels)
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: matte,
                        position: position,
                        scale: new(1.2f, 0.02f, 1.2f),
                        chainDepth: TestChains.CamerasFrame,
                        rotation: turn,
                        entity: entity++
                    )
                );
            renderer.Render(scene, 1f);
            Vector4 grid = renderer.ReadVolumeGrids()[0];
            uint[] taps = renderer.ReadVolumeTaps();
            uint[] prep = renderer.ReadVolumeSweepPrep();

            var found = new List<Tap>();
            for (int z = 0; z < 16; z++)
            for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
            {
                if (VolumeSweepLayout.CellShare(level: 0, grid, (x, y, z)) < 1)
                    continue;
                int cell = VolumeSweepLayout.CellIndex(level: 0, (x, y, z));
                uint self = taps[2 * (VolumeSweepLayout.HandOffSlot * VolumeSweepLayout.CellCount + cell)];
                bool keepsAll = ((self >> 16) & 0x3f) == 0;
                for (int d = 0; d < VolumeSweepLayout.Directions; d++)
                {
                    int index = VolumeSweepLayout.FieldIndex(level: 0, d, cell);
                    for (int i = 0; i < 4; i++)
                    {
                        (float fraction, (int X, int Y, int Z) offset) = VolumeSweepLayout.SweepTap(
                            VolumeSweepLayout.DirectionStep(d),
                            i
                        );
                        if (fraction == 0)
                            continue;
                        int slot = VolumeSweepLayout.TapSlot((-offset.X, -offset.Y, -offset.Z));
                        int tapIndex = slot * VolumeSweepLayout.CellCount + cell;
                        uint word0 = taps[2 * tapIndex];
                        uint word1 = taps[2 * tapIndex + 1];
                        bool covered = ((word0 >> 16) & 0x3f) != 0 || (word1 & 0xff) < 162;
                        uint packed = prep[4 * index + 2 + i / 2];
                        float weight = (i % 2 == 0 ? packed & 0xffff : packed >> 16) / 65535f;
                        found.Add(
                            new(
                                Pass: (word0 & 0xffff) / 65535f,
                                Weight: weight,
                                Fraction: fraction,
                                Covered: covered || !keepsAll
                            )
                        );
                    }
                }
            }
            return found;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Fact]
    public void ATapThatPassesFewerThanHalfOfItsRaysCarriesNoLight()
    {
        List<Tap> taps = TapsOfSlantedPanels();
        Tap[] mostlyBlocked = [.. taps.Where(tap => tap.Pass > 0 && tap.Pass < 0.5f)];
        Tap[] carrying = [.. mostlyBlocked.Where(tap => tap.Weight > 0)];

        VolumeTestReport.Write(
            $"Rounded taps: {mostlyBlocked.Length} taps pass between 0 and half of their rays, {carrying.Length} carry light"
        );
        mostlyBlocked.Should().HaveCountGreaterThan(100, "thin slanted panels split many bundles");
        carrying.Should().BeEmpty("the sweep closes a tap whose pass is below 0.5");
    }

    [Fact]
    public void AnUncoveredTapThatPassesAtLeastHalfOfItsRaysCarriesItsWholeStencilWeight()
    {
        List<Tap> taps = TapsOfSlantedPanels();
        Tap[] mostlyClear = [.. taps.Where(tap => tap.Pass >= 0.5f && tap.Pass < 1 && !tap.Covered)];
        Tap[] dimmed = [.. mostlyClear.Where(tap => MathF.Abs(tap.Weight - tap.Fraction) > WeightTolerance)];

        VolumeTestReport.Write(
            $"Rounded taps: {mostlyClear.Length} uncovered taps pass half or more of their rays, {dimmed.Length} are dimmed"
        );
        mostlyClear.Should().HaveCountGreaterThan(20, "thin slanted panels graze many bundles");
        dimmed.Should().BeEmpty("the sweep takes a tap whose pass is at least 0.5 as clear");
    }
}
