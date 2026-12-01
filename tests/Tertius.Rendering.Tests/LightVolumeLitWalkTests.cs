using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The lit walk (#101): what a person sees of a floor on a lattice plane while the camera walks. The floor is a white
/// slab whose top lies on y = -1 m, a plane of every grid's lattice, and a white wall stands on it about 3 m ahead. The test
/// star lights both. The camera walks 16 places about 5 cm apart toward the wall, and the light volume's part of the
/// floor's light near the camera, the wall's bounce among it, changes smoothly from place to place.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class LightVolumeLitWalkTests
{
    private const int Width = 512;
    private const int Height = 168;
    private const int Places = 16;

    // The floor box: the rows of the picture's lower edge, near the camera, between the wall's sides.
    private const int Top = 150;
    private const int Bottom = 165;
    private const int Left = 150;
    private const int Right = 360;

    /// <summary>
    /// On the lit walk, the light volume's part of the floor box's mean (the box with the volume less the box without
    /// it) changes by less than 1 level of 255 from one camera place to the next. The bound stands between the two
    /// behaviors that #101 measured on this walk: where the capture put the floor in the cell above or below it by
    /// rounding, as main did, the volume's part stepped by -2.04 and +1.75 levels between places 5 cm apart; with the
    /// floor in the cell in front of it at every place, the largest step was 0.34 levels. The whole box also steps by
    /// -2.43 levels at the last place without the volume, a change of the picture that is not the volume's, so the test
    /// takes the volume's part alone.
    ///
    /// Each place renders one frame. The test renders no environment map, and the light volume is captured anew in
    /// each frame; a research run that rendered 8 frames with the camera standing still at each place gave the same
    /// means to 0.01 level, so the renderer's history from the places before does not enter.
    /// </summary>
    [Fact]
    public void TheVolumesLightOnTheLitFloorChangesByLessThanOneLevelFromOneCameraPlaceToTheNext()
    {
        float[] lit = FloorMeans(lightVolume: true);
        float[] unlit = FloorMeans(lightVolume: false);

        float[] volume = [.. lit.Zip(unlit, (with, without) => with - without)];
        float[] steps = [.. volume.Skip(1).Zip(volume, (after, before) => after - before)];
        string all = string.Join(", ", steps.Select(step => step.ToString("+0.00;-0.00")));
        steps.Should().AllSatisfy(step => MathF.Abs(step).Should().BeLessThan(1, "the volume's steps: {0}", all));
    }

    // The camera's place at a step of the walk: about 5 cm along -Z per step, with a small drift on x and y so that the
    // camera-relative places round in both directions.
    private static Vector3 CameraAt(int step) => new(0.003f * step, 0.01f * MathF.Sin(0.7f * step), -0.0492f * step);

    /// <summary>The floor box's mean luminance (Rec. 709 weights on the displayed 8-bit values) at each place.</summary>
    private static float[] FloorMeans(bool lightVolume)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(-1f),
            screenTrace: ScreenTrace.Default,
            warmUpFrames: 0,
            lightVolume: lightVolume,
            outputDither: false
        );
        try
        {
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, 1));
            RenderSnapshot scene = Gpu.Snapshot(new Vector3(0.4f, 1f, 0.6f));
            scene.Instances.Add(
                Slab(box: box, white: white, center: new(0, -1.03125f, -0.5f), size: new(6, 0.0625f, 6), entity: 1u)
            );
            scene.Instances.Add(
                Slab(box: box, white: white, center: new(0, 0, -3), size: new(6, 2, 0.25f), entity: 2u)
            );
            float[] means = new float[Places];
            for (int step = 0; step < Places; step++)
            {
                var sink = new MemorySink();
                scene.Camera.PreviousPosition = scene.Camera.Position;
                scene.Camera.Position = CameraAt(step);
                scene.Time += 1.0 / 60;
                renderer.CaptureNextFrame(sink);
                renderer.Render(scene, 1f);
                renderer.FinishCaptures();
                means[step] = BoxMean(sink.Image!.Rgba);
            }
            return means;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static RenderInstance Slab(MeshId box, MaterialId white, Vector3 center, Vector3 size, uint entity) =>
        Gpu.Instance(
            mesh: box,
            material: white,
            position: center,
            scale: size,
            chainDepth: TestChains.CamerasFrame,
            entity: entity
        );

    private static float BoxMean(byte[] rgba)
    {
        double sum = 0;
        for (int y = Top; y < Bottom; y++)
        {
            for (int x = Left; x < Right; x++)
            {
                int i = 4 * (y * Width + x);
                sum += 0.2126 * rgba[i] + 0.7152 * rgba[i + 1] + 0.0722 * rgba[i + 2];
            }
        }
        return (float)(sum / ((Bottom - Top) * (Right - Left)));
    }
}
