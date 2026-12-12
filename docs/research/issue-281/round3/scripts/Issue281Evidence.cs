using System.Numerics;
using System.Runtime.InteropServices;
using Tertius.Testing;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// RESEARCH DUMPS of #281's evidence (not tests of behavior), under R281_EV (the output root; nothing without it).
/// R281_ROUGHNESS255 lists the roughnesses (default 64,97,128), R281_FRAME the walk's pose frame (default 100) and
/// R281_FILM=1 writes every walked frame. All images are RGBA float32, rows from the top.
/// </summary>
public sealed partial class GlossyFloorRenderTests
{
    private static int[] EvidenceRoughnesses() =>
        [.. (Environment.GetEnvironmentVariable("R281_ROUGHNESS255") ?? "64,97,128").Split(',').Select(int.Parse)];

    private static void WriteRaw(string dir, string name, float[] data)
    {
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, name), MemoryMarshal.AsBytes(data.AsSpan()).ToArray());
    }

    /// <summary>The doorway walk to R281_FRAME: walk.raw, then still.raw after 64 still frames, and the film.</summary>
    [Fact]
    public void Probe281Walk()
    {
        if (Environment.GetEnvironmentVariable("R281_EV") is not { Length: > 0 } root)
            return;
        int pose = int.Parse(Environment.GetEnvironmentVariable("R281_FRAME") ?? "100");
        bool film = Environment.GetEnvironmentVariable("R281_FILM") == "1";
        foreach (int r255 in EvidenceRoughnesses())
        {
            string dir = Path.Combine([root, "walk", $"r{r255}", $"f{pose}"]);
            VulkanRenderer renderer = Demo();
            try
            {
                RenderSnapshot scene = DoorwayOverAFloor(renderer, r255 / 255f);
                Vector3 previous = EyeAt(0);
                for (int frame = 0; frame <= pose; frame++)
                {
                    Place(scene, EyeAt(frame), previous);
                    previous = EyeAt(frame);
                    scene.Time += FrameHistoryTesting.FilmStep;
                    renderer.Render(scene, 1f);
                    if (film)
                        WriteRaw(Path.Combine(dir, "film"), $"f{frame:D3}.raw", renderer.ReadHdr());
                }
                WriteRaw(dir, "walk.raw", renderer.ReadHdr());
                for (int still = 0; still < 64; still++)
                {
                    Place(scene, EyeAt(pose), EyeAt(pose));
                    scene.Time += FrameHistoryTesting.FilmStep;
                    renderer.Render(scene, 1f);
                }
                WriteRaw(dir, "still.raw", renderer.ReadHdr());
            }
            finally
            {
                Gpu.DisposeAndAssertClean(renderer);
            }
        }
    }

    /// <summary>The glowing block sliding over the floor (ReflectionLag's scene), every frame to 100: block/r*/f*.raw.</summary>
    [Fact]
    public void Probe281Block()
    {
        if (Environment.GetEnvironmentVariable("R281_EV") is not { Length: > 0 } root)
            return;
        foreach (int r255 in EvidenceRoughnesses())
        {
            VulkanRenderer renderer = Demo();
            try
            {
                RenderSnapshot scene = Dark();
                scene.Instances.Add(Floor(renderer, Mirror(r255 / 255f)));
                scene.Instances.Add(
                    Gpu.Instance(
                        mesh: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                        material: Glow(renderer, new(4, 4, 4)),
                        position: MoverStart,
                        scale: MoverSize,
                        radius: MoverSize.Length() / 2,
                        entity: MoverEntity,
                        chainDepth: TestChains.CamerasFrame
                    )
                );
                for (int frame = 0; frame <= 100; frame++)
                {
                    Move(scene, MoverStart + new Vector3(MoverStep * frame, 0, 0));
                    scene.Time += FrameHistoryTesting.FilmStep;
                    renderer.Render(scene, 1f);
                    WriteRaw(Path.Combine(root, "block", $"r{r255}"), $"f{frame:D3}.raw", renderer.ReadHdr());
                }
            }
            finally
            {
                Gpu.DisposeAndAssertClean(renderer);
            }
        }
    }

    /// <summary>The panel of RoughReflectionEdgeTests, still after 64 frames: panel/r*.raw.</summary>
    [Fact]
    public void Probe281Panel()
    {
        if (Environment.GetEnvironmentVariable("R281_EV") is not { Length: > 0 } root)
            return;
        Quaternion look = Gpu.PitchDown(15 * MathF.PI / 180);
        foreach (int r255 in EvidenceRoughnesses())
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
                scene.Camera.Rotation = look;
                scene.Camera.PreviousRotation = look;
                scene.Instances.Add(Floor(renderer, Mirror(r255 / 255f)));
                scene.Instances.Add(
                    Block(
                        box: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                        material: Glow(renderer, new(4, 4, 4)),
                        center: new(-0.5f + 5, FloorHeight + 1.5f, -5 - 0.05f),
                        size: new(10, 3, 0.1f)
                    )
                );
                for (int still = 0; still < 64; still++)
                {
                    scene.Time += FrameHistoryTesting.FilmStep;
                    renderer.Render(scene, 1f);
                }
                WriteRaw(Path.Combine(root, "panel"), $"r{r255}.raw", renderer.ReadHdr());
            }
            finally
            {
                Gpu.DisposeAndAssertClean(renderer);
            }
        }
    }
}
