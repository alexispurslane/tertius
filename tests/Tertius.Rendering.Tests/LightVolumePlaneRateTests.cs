using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// A plane's rate (volume_prep.comp, planeRates; issue #184): along each direction, a plane sends its projected area
/// over the weight of the sweep's taps that see it, by one rate, whichever cell's field takes its light. Its own cell
/// takes the light when the plane sees the cell's field point, and the cells downstream of it take it when the plane
/// does not. Before #184 the downstream cells took it by a second rate over the taps in front of the plane alone, and a
/// hit's light by a third, so a card through a row of cell centers sent 3.5% more light than the same card a quarter
/// cell beside them.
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
        ((onCenters.Ahead + onCenters.Behind) / (beside.Ahead + beside.Behind))
            .Should()
            .BeInRange(0.98f, 1.02f, "each plane sends its projected area by one rate, wherever the field points lie");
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
