using StbImageWriteSharp;
using Tertius.Demo;
using Tertius.Host.Scripting;
using Tertius.Physics;
using Tertius.Rendering;
using Tertius.Simulation;
using static Tertius.Host.Tests.HostTesting;

namespace Tertius.Host.Tests;

/// <summary>
/// Tool code: pictures of the two stores of the camera's frame's environment map (#190,
/// https://github.com/alexispurslane/tertius/wiki/environment-map, "The capture"). It runs the script that
/// <see cref="ScriptVariable"/> names to its end, with the screen probes off and the light volume on, and writes one PNG
/// into the folder that <see cref="FolderVariable"/> names: the far store's six faces on the left and the full store's
/// eye-independent light on the right, each as a cross of faces, under one exposure. It is an explicit test, so a normal
/// run reports it as not run:
/// <c>TERTIUS_FAR_PICTURES_SCRIPT=scripts/x.json TERTIUS_FAR_PICTURES=out dotnet test --project tests/Tertius.Host.Tests -- --filter-class "*FarLightStorePictures" --explicit only</c>
/// .
/// </summary>
[Collection(MeasurementCollection.Name)]
public sealed class FarLightStorePictures
{
    public const string ScriptVariable = "TERTIUS_FAR_PICTURES_SCRIPT";
    public const string FolderVariable = "TERTIUS_FAR_PICTURES";

    // The cross of faces: each face's column and row in a grid of 4 × 3 faces, in layer order +X, −X, +Y, −Y, +Z, −Z.
    private static readonly (int Column, int Row)[] Cross = [(2, 1), (0, 1), (1, 0), (1, 2), (1, 1), (3, 1)];

    [Fact(Explicit = true)]
    public void WritesTheFarAndTheFullStoreOfTheScriptsLastDraw()
    {
        string scriptPath = Environment.GetEnvironmentVariable(ScriptVariable) is { Length: > 0 } s
            ? s
            : throw new InvalidOperationException($"Set {ScriptVariable} to the script.");
        string folder = Environment.GetEnvironmentVariable(FolderVariable) is { Length: > 0 } f
            ? f
            : throw new InvalidOperationException($"Set {FolderVariable} to the output folder.");
        Directory.CreateDirectory(folder);
        var script = Script.Load(Path.GetFullPath(scriptPath, RepositoryRoot()));
        using var world = new World(new() { DisposePhysics = true }, new JoltPhysicsBackend());
        using var vulkan = VulkanRenderer.CreateHeadless(
            new()
            {
                Width = script.Window.Width,
                Height = script.Window.Height,
                Impostors = false,
                Validation = false,
                LightVolume = true,
                ScreenProbes = false,
            }
        );
        SceneInstance scene = DemoScenes.All.Single(candidate => candidate.Name == script.Scene).Build(world, vulkan);
        using (var playback = new HeadlessPlayback(vulkan, script.Window, new PngFolder(folder)))
            ScriptRunner.Run(script: script, world: world, scene: scene, outputFolder: folder, playback: playback);

        int map = vulkan.LastScene.MapCount - 1;
        var far = new Half[CubeFaces.Count][];
        var full = new Half[CubeFaces.Count][];
        for (int face = 0; face < CubeFaces.Count; face++)
        {
            far[face] = vulkan.ReadFarLightFace((CubeFace)face);
            full[face] = vulkan.ReadEnvironmentFace(
                map: map,
                face: (CubeFace)face,
                level: 0,
                image: EnvironmentImage.EyeIndependentLight
            );
        }

        WritePair(
            path: Path.Combine(folder, Path.GetFileNameWithoutExtension(scriptPath) + "-far-full.png"),
            far: far,
            full: full
        );
    }

    // Writes the two crosses side by side, a gap of one face between them, under one exposure: the one that puts the full
    // store's mean luminance at 0.18, with x / (1 + x) and the sRGB curve.
    private static void WritePair(string path, Half[][] far, Half[][] full)
    {
        int size = (int)Math.Sqrt(far[0].Length / 4);
        int width = 9 * size;
        int height = 3 * size;
        double sum = 0;
        foreach (Half[] face in full)
            for (int i = 0; i < face.Length; i += 4)
                sum += Luminance(face, i);
        float scale = (float)(0.18 / Math.Max(sum / (full.Length * size * size), 1e-9));
        // The cells that no face fills are dark gray.
        byte[] rgba = new byte[width * height * 4];
        for (int i = 0; i < rgba.Length; i += 4)
            (rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]) = ((byte)40, (byte)40, (byte)40, (byte)255);
        for (int face = 0; face < CubeFaces.Count; face++)
        {
            Place(
                rgba: rgba,
                width: width,
                face: far[face],
                x0: Cross[face].Column * size,
                y0: Cross[face].Row * size,
                size: size,
                scale: scale
            );
            Place(
                rgba: rgba,
                width: width,
                face: full[face],
                x0: (5 + Cross[face].Column) * size,
                y0: Cross[face].Row * size,
                size: size,
                scale: scale
            );
        }

        using FileStream stream = File.Create(path);
        new ImageWriter().WritePng(
            data: rgba,
            width: width,
            height: height,
            components: ColorComponents.RedGreenBlueAlpha,
            dest: stream
        );
    }

    private static double Luminance(Half[] face, int i) =>
        0.2126 * (float)face[i] + 0.7152 * (float)face[i + 1] + 0.0722 * (float)face[i + 2];

    // Copies one face into the image at (x0, y0), tone-mapped.
    private static void Place(byte[] rgba, int width, Half[] face, int x0, int y0, int size, float scale)
    {
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            int i = (y * size + x) * 4;
            int o = ((y0 + y) * width + x0 + x) * 4;
            for (int c = 0; c < 3; c++)
            {
                float v = MathF.Max((float)face[i + c] * scale, 0);
                v /= 1 + v;
                v = v <= 0.0031308f ? 12.92f * v : 1.055f * MathF.Pow(v, 1 / 2.4f) - 0.055f;
                rgba[o + c] = (byte)Math.Clamp((int)MathF.Round(v * 255), 0, 255);
            }

            rgba[o + 3] = 255;
        }
    }
}
