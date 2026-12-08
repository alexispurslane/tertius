using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// A missed reflection ray takes its environment transmission through the light volume's corners that the leaving light
/// pass stored at its pixel, instead of testing the corner lines again (#137, ARCHITECTURE.md, "Cell-center light
/// field", step 8).
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeMissCornersTests
{
    private const int Width = 128;
    private const int Height = 96;

    /// <summary>
    /// The pixels of the corridor whose own corner lines close a corner on each level must be many, so that a miss that
    /// took every corner open, or another level's corners, would differ from its own lines somewhere. The corridor gives
    /// 146, 1,858 and 1,006 such pixels on the three levels at 128 × 96 on aleph's RX 9060 XT.
    /// </summary>
    private const int LeastClosedPixelsPerLevel = 40;

    /// <summary>
    /// The pixels where some corner's share lies strictly between 0 and 1 must be some, so that the test also sees the
    /// one place where the stored bits may differ from the pixel's own read. The turned pillars give 123 such pixels,
    /// which differ by up to 0.0011, at 128 × 96 on aleph's RX 9060 XT.
    /// </summary>
    private const int LeastPartSharePixels = 20;

    /// <summary>
    /// The probe's flag of a pixel where a corner's share on a level that its read takes lies strictly between 0 and 1
    /// (volume_miss_corners_probe.comp): there the stored corner counts whole, and the miss may differ from the read.
    /// </summary>
    private const int PartShareFlag = 16;

    /// <summary>
    /// How far a miss may differ from its own read through float rounding alone. The miss and the probe's reference sum
    /// the own and handed-down parts of a hand-down by different expressions, and the driver contracts them differently:
    /// 5 pixels of the corridor differ by up to 1.1e-8 on aleph's RX 9060 XT.
    /// </summary>
    private const float RoundingTolerance = 1e-6f;

    /// <summary>
    /// The probe's flag of a pixel where a level reads both its own weight and handed-down weight, by lines that keep
    /// different corners (THE HAND-DOWN, volume_miss_corners_probe.comp): the leaving light pass keeps the handed-down
    /// lines' corners for both reads, and the miss may differ from the read.
    /// </summary>
    private const int TwoLinesFlag = 32;

    [Fact]
    public void AMissTakesTheSameTransmissionFromTheLeavingLightPassCornersAsFromItsOwnReadWhereNoShareIsPartial()
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            screenTrace: ScreenTrace.Default,
            warmUpFrames: 0,
            lightVolume: true
        );
        try
        {
            var probe = ScreenTraceProbe.On(renderer, "volume_miss_corners_probe.comp");
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId gray = renderer.CreateMaterial(
                new(BaseColor: new Vector4(value: 0.5f) with { W = 1 }, Roughness: 0.5f)
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.CameraCuts++;
            // A miss brings the ambient light times its transmission: the same light from every direction.
            scene.Ambient = new AmbientLight
            {
                SkyColor = new(1),
                GroundColor = new(1),
                Intensity = 1,
            };
            // A corridor down −z from the camera: a floor, two walls and a roof from 1 m on. The open air beside the
            // walls passes the environment, and the roof shades the corridor, so a floor or wall pixel near a wall
            // reads corners on both sides of it, and its lines close the ones outside. Its places reach from the
            // 0.25 m grid into the 1 m grid. Two pillars turned about y stand in the corridor: their edges lie inside
            // cells, so a line that passes near an edge passes it by a part share.
            uint entity = 1;
            void Add(Vector3 position, Vector3 scale, float turn = 0) =>
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: box,
                        material: gray,
                        position: position,
                        scale: scale,
                        chainDepth: TestChains.CamerasFrame,
                        rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn),
                        entity: entity++
                    )
                );
            Add(new(0, -0.6f, -3.75f), new(6, 0.08f, 8.5f));
            Add(new(-0.5f, 0.3f, -3.75f), new(0.08f, 1.8f, 8.5f));
            Add(new(1.0f, 0.3f, -3.75f), new(0.08f, 1.8f, 8.5f));
            Add(new(0.25f, 1.2f, -4.5f), new(1.5f, 0.08f, 7));
            Add(new(0.1f, -0.2f, -2.2f), new(0.2f, 0.8f, 0.2f), turn: 0.5f);
            Add(new(0.5f, 0.0f, -4.5f), new(0.3f, 1.2f, 0.3f), turn: 0.8f);
            for (int frame = 0; frame < 3; frame++)
            {
                scene.Time += 1.0 / 60;
                renderer.Render(scene, 1f);
            }

            float[] texels = probe.Read();
            int traced = 0;
            int differing = 0;
            int partSharePixels = 0;
            int twoLinesPixels = 0;
            float largestOtherDifference = 0;
            float largestPartShareDifference = 0;
            int changedByLines = 0;
            float leastLightShare = float.MaxValue;
            float mostLightShare = 0;
            int[] closedPixels = new int[3];
            for (int i = 0; i < Width * Height; i++)
            {
                float own = texels[4 * i];
                if (own < 0)
                    continue;
                traced++;
                int closedLevels = (int)texels[4 * i + 3];
                float difference = texels[4 * i + 1];
                if ((closedLevels & TwoLinesFlag) != 0)
                {
                    twoLinesPixels++;
                    continue;
                }
                if ((closedLevels & PartShareFlag) != 0)
                {
                    partSharePixels++;
                    largestPartShareDifference = MathF.Max(largestPartShareDifference, difference);
                    continue;
                }
                if (difference > RoundingTolerance)
                    differing++;
                largestOtherDifference = MathF.Max(largestOtherDifference, difference);
                if ((closedLevels >> 3 & 1) != 0)
                    changedByLines++;
                if (own > 0.05f)
                {
                    float share = texels[4 * i + 2] / own;
                    leastLightShare = MathF.Min(leastLightShare, share);
                    mostLightShare = MathF.Max(mostLightShare, share);
                }
                for (int level = 0; level < closedPixels.Length; level++)
                    if ((closedLevels >> level & 1) != 0)
                        closedPixels[level]++;
            }

            VolumeTestReport.Write(
                $"Miss corners: {traced} traced pixels, {partSharePixels} with a part share, which differ by up to "
                    + $"{largestPartShareDifference:G4}, {twoLinesPixels} with two kinds of line, {differing} others differ from their own read, "
                    + $"by up to {largestOtherDifference:G4}, {changedByLines} "
                    + "change by more than 0.05 with every corner open, closed corners on levels 0, 1 and 2 at "
                    + $"{closedPixels[0]}, {closedPixels[1]} and {closedPixels[2]} pixels, "
                    + $"miss light per transmission from {leastLightShare:G5} to {mostLightShare:G5}"
            );
            differing
                .Should()
                .Be(
                    0,
                    "a corner's line does not depend on the direction of the ray that misses, and a stored corner counts "
                        + "whole, as a share of 0 or 1 does"
                );
            closedPixels[0]
                .Should()
                .BeGreaterThanOrEqualTo(LeastClosedPixelsPerLevel, "the corridor closes corners in the 0.25 m grid");
            closedPixels[1]
                .Should()
                .BeGreaterThanOrEqualTo(LeastClosedPixelsPerLevel, "the corridor closes corners in the 0.5 m grid");
            closedPixels[2]
                .Should()
                .BeGreaterThanOrEqualTo(LeastClosedPixelsPerLevel, "the corridor closes corners in the 1 m grid");
            partSharePixels
                .Should()
                .BeGreaterThanOrEqualTo(LeastPartSharePixels, "the turned pillars' edges lie inside cells");
            changedByLines.Should().BeGreaterThan(0, "the closed corners change the transmission of a miss");
            mostLightShare
                .Should()
                .BeLessThanOrEqualTo(
                    leastLightShare * 1.01f,
                    "a miss brings the ambient light through the transmission of the stored corners"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
