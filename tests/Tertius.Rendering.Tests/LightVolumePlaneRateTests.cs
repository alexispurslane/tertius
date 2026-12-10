using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// A plane's rate (volume_prep.comp, planeRates; issue #184): along each direction, a plane sends its projected area
/// over the weight of the sweep's taps that see it, by one rate, whichever cell's field takes its light. Its own cell
/// takes the light when the plane sees the cell's field point, and the cells downstream of it take it when the plane
/// does not. Before #184 the downstream cells took it by a second rate over the taps in front of the plane alone, and a
/// hit's light by a third, so a card through a row of cell centers sent 3.5% more light than the same card a quarter
/// cell beside them. A plane's light goes only to the field points in front of it (volume_vis.comp, issue #188).
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumePlaneRateTests
{
    // The red radiance of the glowing card.
    private const float Radiance = 8;

    [Fact]
    public void AGlowingCardSendsTheSameLightWhetherItsCellsFieldPointsLieBesideItOrOnIt()
    {
        // The finest grid's cell centers lie at z = 0.125 + 0.25 k m from the camera. Through a row of centers, the
        // card moves each center's field point off itself (THE FIELD POINT), and the field points of the cells beside
        // it lie in its plane. A quarter cell off the centers, no field point lies in its plane. Where the field points
        // lie moves the card's light between the cells on its two sides, but not how much light it sends.
        (float Ahead, float Behind) beside = CardLight(z: -1.0625f);
        (float Ahead, float Behind) onCenters = CardLight(z: -1.125f);

        VolumeTestReport.Write(
            $"glowing card: beside the field points ahead {beside.Ahead:G5} behind {beside.Behind:G5}; on the centers "
                + $"ahead {onCenters.Ahead:G5} behind {onCenters.Behind:G5}"
        );
        beside.Ahead.Should().BeGreaterThan(1, "the card's light fills the field on its +z side");
        beside.Behind.Should().BeGreaterThan(1, "the card's light fills the field on its -z side");
        // With the separated taps (volume_prep.comp, THE SEPARATED TAP, #191) the card on the centers sends 1.0277 of
        // the card beside them. The card is four cells wide, so the separation test takes it for a wall, and the taps
        // that it closes take its light over their whole closed share. With the field points in its plane, more of the
        // taps' lines cross it, so more of its light goes through filled taps.
        ((onCenters.Ahead + onCenters.Behind) / (beside.Ahead + beside.Behind))
            .Should()
            .BeInRange(0.98f, 1.035f, "each plane sends its projected area by one rate, wherever the field points lie");
    }

    [Fact]
    public void AGlowingWallFillsTheFieldInFrontOfItWithItsRadianceAlongEveryDirectionItFaces()
    {
        // A two-sided glowing wall across the whole finest grid at x = 0.53 m. Each cell in front of it takes the wall's
        // light along every direction that leaves the wall, through the taps that see the wall's plane: the steep
        // directions, whose major axis is x, and the slanted ones. On 2026-12-09 a slanted direction kept 0.60 to 1 of
        // the wall's radiance, 0.91 on average: lost light, which the transport allows, but never more than the wall.
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(Radiance, 0, 0))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: glow,
                    position: new(0.53f, 0, 0),
                    scale: new(0.01f, 8, 8),
                    chainDepth: TestChains.CamerasFrame,
                    entity: 1
                )
            );
            renderer.Render(scene, 1f);
            Vector4[] field = renderer.ReadVolumeField();
            Vector4 grid = renderer.ReadVolumeGrids()[0];
            var steep = new List<float>();
            var slanted = new List<float>();
            for (int d = 0; d < 32; d++)
            {
                (int X, int Y, int Z) step = VolumeSweepLayout.DirectionStep(d);
                if (step.X <= 0)
                    continue;
                for (int z = 4; z < 12; z++)
                for (int y = 4; y < 12; y++)
                for (int x = 0; x < 16; x++)
                {
                    float centerX = grid.X + (x + 0.5f) * grid.W;
                    if (centerX is < (0.53f + 0.25f) or > (0.53f + 1.0f))
                        continue;
                    float red = field[VolumeSweepLayout.FieldIndex(0, d, VolumeSweepLayout.CellIndex(0, (x, y, z)))].X;
                    (step.X == 3 ? steep : slanted).Add(red / Radiance);
                }
            }

            VolumeTestReport.Write(
                $"glowing wall: steep {steep.Min():G4} to {steep.Max():G4}, slanted {slanted.Min():G4} to "
                    + $"{slanted.Average():G4} to {slanted.Max():G4} of its radiance"
            );
            steep.Should().HaveCountGreaterThan(50);
            slanted.Should().HaveCountGreaterThan(500);
            steep.Should().OnlyContain(r => r > 0.95f && r < 1.05f, "the wall covers every steep line out of it");
            slanted.Should().OnlyContain(r => r < 1.05f, "no line out of the wall takes more than the wall's light");
            slanted.Average().Should().BeGreaterThan(0.85f, "the wall covers the slanted lines out of it");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [InlineData(0.25f, 20)]
    [InlineData(0.25f, 30)]
    [InlineData(0.25f, 45)]
    [InlineData(0.5f, 45)]
    [InlineData(1f, 45)]
    public void AGlowingCardTurnedAgainstTheGridSendsNoLightIntoTheSpaceBehindIt(float cell, int degrees)
    {
        // A one-sided glowing card of 6 × 4 cells, upright, turned by `degrees` about z from facing −x, in the grid of
        // `cell`. No light of a face reaches the space behind its plane, its dark side. A plane sees no field point more
        // than 0.05 cell behind it (volume_vis.comp, THE PLANES' VISIBILITY). Without that rule, on 2026-12-09, the field
        // points within half a cell behind the card took up to the card's whole radiance along some directions, and
        // the dark side of a lit panel in the cabin doubled in brightness.
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId plane = renderer.CreateMesh(Primitives.Plane(0.5f));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(Radiance, 0, 0))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            float angle = degrees * MathF.PI / 180;
            Vector3 normal = new(-MathF.Cos(angle), MathF.Sin(angle), 0),
                along = Vector3.Cross(Vector3.UnitZ, normal),
                middle = new Vector3(1.7f, 0, -2.32f) * cell;
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: plane,
                    material: glow,
                    position: middle,
                    scale: new(6 * cell, 1, 4 * cell),
                    chainDepth: TestChains.CamerasFrame,
                    // The plane mesh faces +y; the turn takes +y onto `normal`.
                    rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2 - angle),
                    entity: 1
                )
            );
            renderer.Render(scene, 1f);
            Vector4[] field = renderer.ReadVolumeField();
            Vector3[] fieldPoints = renderer.ReadVolumeFieldPoints();
            int level = Array.IndexOf([0.25f, 0.5f, 1f], cell);
            Vector4 grid = renderer.ReadVolumeGrids()[level];
            int side = VolumeSweepLayout.SideOf(level);
            var behind = new List<float>();
            var front = new List<float>();
            for (int z = 0; z < side; z++)
            for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                Vector3 offset =
                    new Vector3(x, y, z) + new Vector3(0.5f) + fieldPoints[VolumePlanes.CellOf(level, (x, y, z))];
                Vector3 fromMiddle = (new Vector3(grid.X, grid.Y, grid.Z) + offset * grid.W - middle) / cell;
                float ahead = Vector3.Dot(fromMiddle, normal);
                if (MathF.Abs(Vector3.Dot(fromMiddle, along)) > 2.5f || MathF.Abs(fromMiddle.Z) > 1.5f)
                    continue;
                int local = VolumeSweepLayout.CellIndex(level, (x, y, z));
                List<float>? group = ahead switch
                {
                    < -0.05f and > -1.5f => behind,
                    > 0.1f and < 1.1f => front,
                    _ => null,
                };
                for (int d = 0; d < VolumeSweepLayout.Directions; d++)
                    group?.Add(field[VolumeSweepLayout.FieldIndex(level, d, local)].X / Radiance);
            }

            VolumeTestReport.Write(
                $"glowing card turned {degrees} degrees, cell {cell}: behind it at most {behind.Max():G4} of its radiance, in front {front.Average():G4} on average"
            );
            front.Average().Should().BeGreaterThan(0.1f, "the card's light fills the field in front of it");
            behind.Should().HaveCountGreaterThan(100);
            behind.Should().OnlyContain(r => r < 1e-3f, "no light of the card reaches the space behind its plane");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    // The red light of the finest grid's field, summed over its cells and over the directions that run toward +z
    // (ahead) and toward -z (behind), with a two-sided glowing card 1 m square across z at `z` m from the camera.
    private static (float Ahead, float Behind) CardLight(float z)
    {
        VulkanRenderer renderer = Gpu.VolumeRenderer();
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId glow = renderer.CreateMaterial(
                new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(Radiance, 0, 0))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: glow,
                    position: new(0.03f, -0.02f, z),
                    scale: new(1, 1, 0.01f),
                    chainDepth: TestChains.CamerasFrame,
                    entity: 1
                )
            );
            renderer.Render(scene, 1f);
            Vector4[] field = renderer.ReadVolumeField();
            float ahead = 0;
            float behind = 0;
            for (int d = 0; d < 32; d++)
            {
                int stepZ = VolumeSweepLayout.DirectionStep(d).Z;
                for (int local = 0; local < 4096; local++)
                {
                    float red = field[VolumeSweepLayout.FieldIndex(0, d, local)].X;
                    if (stepZ > 0)
                        ahead += red;
                    else
                        behind += red;
                }
            }
            return (ahead, behind);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
