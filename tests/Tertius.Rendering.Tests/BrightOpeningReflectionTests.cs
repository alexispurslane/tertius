using System.Numerics;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// A small bright opening in a dark scene, seen in a white metal floor (#298), in two forms: a glowing panel that
/// stands ahead of the eye with nothing else lit, and a window onto a uniform sky in the wall of a dark box around the
/// eye. The probes on the floor see the opening in a few of their 64 cells and the rest dark. The panel's light reaches
/// them as hits, and the window's as rays that leave the scene and read the sky. The renderer's light is linear in the
/// opening's radiance, so the floor's reflection of an opening of radiance L must be L / <see cref="DimRadiance"/>
/// times its reflection of a dim opening, far below the display level of 1 at which the probes' sparkle weight takes
/// light. That ratio is an exact answer.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class BrightOpeningReflectionTests(ITestOutputHelper output)
{
    /// <summary>The panel's width, height and depth, in m.</summary>
    private static readonly Vector3 PanelSize = new(4, 2.5f, 0.1f);

    /// <summary>The panel's middle, camera-relative, in m: its foot stands 1 m above the floor, 8 m ahead.</summary>
    private static readonly Vector3 PanelCenter = new(0, FloorHeight + 1 + 1.25f, -8);

    /// <summary>The dim opening's radiance, far below the display level of 1 at the fixed exposure of 0 stops.</summary>
    private const float DimRadiance = 0.05f;

    /// <summary>The frames before the read: the probes' histories and cache settle.</summary>
    private const int SettlingFrames = 64;

    /// <summary>
    /// The most that the bright opening's reflection may differ from the dim one's, scaled, as a share. On main
    /// e0cf1a686 a panel of radiance 4 read 0.929 at roughness 0.25 and 0.946 at 0.5, and a window onto a sky of 4 read
    /// 0.937 and 0.956: the sparkle room took its cells' light, since a few lit cells barely raise the probe's mean.
    /// With #298's beside room, the panel reads 0.994 and 0.999, and the window 0.993 and 0.999.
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
        float dim = MirrorImageMean(FloorBeforeAPanel(radiance: DimRadiance, floor: floor), PanelCenter, PanelSize);
        float bright = MirrorImageMean(FloorBeforeAPanel(radiance: radiance, floor: floor), PanelCenter, PanelSize);
        float share = bright / radiance / (dim / DimRadiance);
        output.WriteLine(
            $"radiance {radiance}, roughness {roughness255 / 255f:F2}: dim {dim / DimRadiance:F4}, "
                + $"bright {bright / radiance:F4} per unit of radiance, share {share:F4}"
        );
        share.Should().BeInRange(1 - OpeningShare, 1 + OpeningShare, "the renderer's light is linear in the panel's");
    }

    /// <summary>
    /// A white metal floor of roughness <paramref name="roughness255"/>/255 in a dark box reflects a window onto a
    /// uniform sky of radiance <paramref name="sky"/> as <paramref name="sky"/> / <see cref="DimRadiance"/> times the
    /// window onto a dim sky, within <see cref="OpeningShare"/>, over the floor's pixels that show the window's mirror
    /// image.
    /// </summary>
    [Theory]
    [InlineData(1f, 64)]
    [InlineData(1f, 128)]
    [InlineData(4f, 64)]
    [InlineData(4f, 128)]
    public void AMetalFloorInADarkBoxReflectsAWindowOntoTheSkyInProportionToItsLight(float sky, int roughness255)
    {
        MaterialDesc floor = Mirror(roughness255 / 255f);
        float dim = MirrorImageMean(FloorInADarkBox(sky: DimRadiance, floor: floor), WindowCenter, WindowSize);
        float bright = MirrorImageMean(FloorInADarkBox(sky: sky, floor: floor), WindowCenter, WindowSize);
        float share = bright / sky / (dim / DimRadiance);
        output.WriteLine(
            $"sky {sky}, roughness {roughness255 / 255f:F2}: dim {dim / DimRadiance:F4}, "
                + $"bright {bright / sky:F4} per unit of radiance, share {share:F4}"
        );
        share.Should().BeInRange(1 - OpeningShare, 1 + OpeningShare, "the renderer's light is linear in the sky's");
    }

    /// <summary>
    /// The box's inside, in m, camera-relative: 12 m wide, 5 m high from the floor, from 4 m behind the eye to 8 m
    /// ahead.
    /// </summary>
    private static readonly (Vector3 Low, Vector3 High) BoxInside = (
        new(-6, FloorHeight, -8),
        new(6, FloorHeight + 5, 4)
    );

    /// <summary>
    /// The window's middle, on the inside face of the box's front wall, camera-relative, in m: its foot stands 1 m
    /// above the floor, as the panel's does, so that the floor's mirror image of its top lies on the screen.
    /// </summary>
    private static readonly Vector3 WindowCenter = new(0, FloorHeight + 1 + 1.25f, -8);

    /// <summary>The window's width and height, in m: about 50° by 28° from the floor 5 m ahead of the eye.</summary>
    private static readonly Vector3 WindowSize = new(5, 2.5f, 0);

    /// <summary>The thickness of the box's walls, in m.</summary>
    private const float WallThickness = 0.2f;

    /// <summary>
    /// The mean luminance of the floor's pixels between the mirror images of the lower corners and of the top edge's
    /// middle of the opening of <paramref name="size"/> around <paramref name="center"/>, whose face toward the eye
    /// lies at <paramref name="center"/>'s z plus half the size's, with a margin of a quarter of the image's width and
    /// height on each side.
    /// </summary>
    private static float MirrorImageMean(float[] rgba, Vector3 center, Vector3 size)
    {
        Vector3 half = size / 2;
        (int left, int bottom) = MirrorPixel(center + new Vector3(-half.X, -half.Y, half.Z));
        (int right, _) = MirrorPixel(center + new Vector3(half.X, -half.Y, half.Z));
        (_, int top) = MirrorPixel(center + new Vector3(0, half.Y, half.Z));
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

    /// <summary>
    /// The HDR image of the floor in a box of black walls (<see cref="BoxInside"/>) under a uniform sky of
    /// <paramref name="sky"/>, which the eye's place inside the box sees only through the window in the front wall.
    /// </summary>
    private static float[] FloorInADarkBox(float sky, MaterialDesc floor)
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
            RenderSnapshot scene = Gray(sky);
            scene.Camera.Rotation = Gpu.PitchDown(15 * MathF.PI / 180);
            scene.Camera.PreviousRotation = scene.Camera.Rotation;
            scene.Instances.Add(Floor(renderer: renderer, material: floor));
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId black = Glow(renderer, Vector3.Zero);
            (Vector3 low, Vector3 high) = BoxInside;
            Vector3 window = WindowSize / 2;
            void Wall(Vector3 from, Vector3 to) =>
                scene.Instances.Add(Block(box: box, material: black, center: (from + to) / 2, size: to - from));
            float t = WallThickness;
            Wall(new(low.X - t, low.Y, low.Z - t), new(low.X, high.Y + t, high.Z + t));
            Wall(new(high.X, low.Y, low.Z - t), new(high.X + t, high.Y + t, high.Z + t));
            Wall(new(low.X, high.Y, low.Z - t), new(high.X, high.Y + t, high.Z + t));
            Wall(new(low.X, low.Y, high.Z), new(high.X, high.Y, high.Z + t));
            Wall(new(low.X, low.Y, low.Z - t), new(WindowCenter.X - window.X, high.Y, low.Z));
            Wall(new(WindowCenter.X + window.X, low.Y, low.Z - t), new(high.X, high.Y, low.Z));
            Wall(
                new(WindowCenter.X - window.X, low.Y, low.Z - t),
                new(WindowCenter.X + window.X, WindowCenter.Y - window.Y, low.Z)
            );
            Wall(
                new(WindowCenter.X - window.X, WindowCenter.Y + window.Y, low.Z - t),
                new(WindowCenter.X + window.X, high.Y, low.Z)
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
