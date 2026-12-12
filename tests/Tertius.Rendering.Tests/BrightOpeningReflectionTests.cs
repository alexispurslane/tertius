using System.Numerics;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// A small bright opening in a dark scene, seen in a white metal floor (#298): a glowing panel of
/// <see cref="PanelSize"/> stands ahead of the eye, with nothing else lit, so that the probes on the floor see it in a
/// few of their 64 cells and the rest dark. The renderer's light is linear in the panel's radiance, so the floor's
/// reflection of a panel of radiance L must be L / <see cref="DimRadiance"/> times its reflection of a dim panel, far
/// below the display level of 1 at which the probes' sparkle weight takes light. That ratio is an exact answer.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class BrightOpeningReflectionTests(ITestOutputHelper output)
{
    /// <summary>The panel's width, height and depth, in m.</summary>
    private static readonly Vector3 PanelSize = new(4, 2.5f, 0.1f);

    /// <summary>The panel's middle, camera-relative, in m: its foot stands 1 m above the floor, 8 m ahead.</summary>
    private static readonly Vector3 PanelCenter = new(0, FloorHeight + 1 + 1.25f, -8);

    /// <summary>The dim panel's radiance, far below the display level of 1 at the fixed exposure of 0 stops.</summary>
    private const float DimRadiance = 0.05f;

    /// <summary>The frames before the read: the probes' histories and cache settle.</summary>
    private const int SettlingFrames = 64;

    /// <summary>
    /// The most that the bright panel's reflection may differ from the dim one's, scaled, as a share. On main e0cf1a686
    /// a panel of radiance 4 read 0.929 at roughness 0.25 and 0.946 at 0.5: the sparkle room took its cells' light, since
    /// a few lit cells barely raise the probe's mean. With #298's beside room, 0.994 and 0.999.
    /// </summary>
    private const float OpeningShare = 0.03f;

    /// <summary>
    /// A white metal floor of roughness <paramref name="roughness255"/>/255 reflects a panel of radiance
    /// <paramref name="radiance"/> as <paramref name="radiance"/> / <see cref="DimRadiance"/> times the dim panel,
    /// within <see cref="OpeningShare"/>, over the floor's pixels that show the panel's mirror image.
    /// </summary>
    [Theory]
    [InlineData(1f, 64)]
    [InlineData(1f, 128)]
    [InlineData(4f, 64)]
    [InlineData(4f, 128)]
    public void AMetalFloorReflectsASmallBrightOpeningInProportionToItsLight(float radiance, int roughness255)
    {
        MaterialDesc floor = Mirror(roughness255 / 255f);
        float dim = MirrorImageMean(FloorBeforeAPanel(radiance: DimRadiance, floor: floor));
        float bright = MirrorImageMean(FloorBeforeAPanel(radiance: radiance, floor: floor));
        float share = bright / radiance / (dim / DimRadiance);
        output.WriteLine(
            $"radiance {radiance}, roughness {roughness255 / 255f:F2}: dim {dim / DimRadiance:F4}, "
                + $"bright {bright / radiance:F4} per unit of radiance, share {share:F4}"
        );
        share.Should().BeInRange(1 - OpeningShare, 1 + OpeningShare, "the renderer's light is linear in the panel's");
    }

    /// <summary>
    /// The mean luminance of the floor's pixels between the mirror images of the panel's lower corners and of its top
    /// edge's middle, with a margin of a quarter of the image's width and height on each side.
    /// </summary>
    private static float MirrorImageMean(float[] rgba)
    {
        Vector3 half = PanelSize / 2;
        (int left, int bottom) = MirrorPixel(PanelCenter + new Vector3(-half.X, -half.Y, half.Z));
        (int right, _) = MirrorPixel(PanelCenter + new Vector3(half.X, -half.Y, half.Z));
        (_, int top) = MirrorPixel(PanelCenter + new Vector3(0, half.Y, half.Z));
        (top, bottom) = (Math.Min(top, bottom), Math.Max(top, bottom));
        int marginX = (right - left) / 4,
            marginY = (bottom - top) / 4;
        float sum = 0;
        int count = 0;
        for (int y = top + marginY; y < bottom - marginY; y++)
        for (int x = left + marginX; x < right - marginX; x++)
        {
            sum += At(rgba, (x, y)).Y;
            count++;
        }
        return sum / count;
    }

    private static float[] FloorBeforeAPanel(float radiance, MaterialDesc floor)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: true,
            upscaling: new NoUpscaling()
        );
        try
        {
            RenderSnapshot scene = Dark();
            scene.Camera.Rotation = Gpu.PitchDown(15 * MathF.PI / 180);
            scene.Camera.PreviousRotation = scene.Camera.Rotation;
            scene.Instances.Add(Floor(renderer: renderer, material: floor));
            scene.Instances.Add(
                Block(
                    box: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                    material: Glow(renderer, new(radiance)),
                    center: PanelCenter,
                    size: PanelSize
                )
            );
            for (int frame = 0; frame < SettlingFrames; frame++)
            {
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
            }
            return renderer.ReadHdr();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
