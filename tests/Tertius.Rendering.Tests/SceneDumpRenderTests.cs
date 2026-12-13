using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The scene dump (issue #291, tools/README.md, "Path-trace a frame"): after the shown frames that its switch names, the
/// renderer writes the frame's triangles, materials, textures, lights, instances, camera and sky, and its light images,
/// for the CPU path tracer of tools/pathtrace. These tests pin that a dump reads back to the scene that the renderer drew,
/// that it leaves the frames as they are, and that the tracer on a dumped scene gives the light that the scene's
/// physics gives.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class SceneDumpRenderTests
{
    private const int Width = 160;
    private const int Height = 90;

    /// <summary>Where the camera of the read-back scene stands, in the camera's frame, and how it turns about +y.</summary>
    private static readonly Vector3 Eye = new(1, 2, 3);

    private static readonly Quaternion EyeTurn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.4f);

    /// <summary>The two boxes of the read-back scene: their places, sizes and turns.</summary>
    private static readonly (Vector3 Position, Vector3 Scale, Quaternion Rotation)[] Boxes =
    [
        (new(1, 2, -2), new(1, 2, 0.5f), Quaternion.CreateFromAxisAngle(Vector3.Normalize(new(1, 1, 0)), 0.7f)),
        (new(0, 0.5f, -1), new(4, 0.1f, 4), Quaternion.Identity),
    ];

    private static readonly MaterialDesc Painted = new(
        BaseColor: new(x: 0.8f, y: 0.5f, z: 0.2f, w: 1),
        Roughness: 0.3f,
        Reflectance: 0.6f,
        Emissive: new(1, 2, 3),
        Model: new StandardShading(Metallic: 0.25f)
    );

    private static readonly MaterialDesc Plain = new(
        BaseColor: new(x: 0.1f, y: 0.2f, z: 0.3f, w: 1),
        Roughness: 0.9f,
        Reflectance: 0.4f
    );

    /// <summary>
    /// The renderer draws two boxes, each of 12 triangles, and dumps the frame. The dump holds each box's triangles in
    /// the order of the mesh's indices, at the corners that the box's place, size and turn give the mesh's vertices,
    /// relative to the camera, and each names its box and its box's material.
    /// </summary>
    [Fact]
    public void ADumpedFrameHoldsEachInstancesTrianglesWhereTheRendererPlacedThem()
    {
        MeshData mesh = Primitives.Box(new(0.5f));
        SceneDumpFiles dump = DumpOfTwoBoxesAndThreeLights();

        dump.Triangles.Should().HaveCount(2 * mesh.Indices.Length / 3);
        for (int instance = 0; instance < 2; instance++)
        {
            DumpedTriangle[] triangles = [.. dump.Triangles.Where(t => t.Instance == instance)];
            triangles.Should().HaveCount(mesh.Indices.Length / 3, $"box {instance} has the mesh's triangles");
            (Vector3 position, Vector3 scale, Quaternion rotation) = Boxes[instance];
            Vector3 Corner(int index) =>
                position + Vector3.Transform(mesh.Vertices[mesh.Indices[index]].Position * scale, rotation) - Eye;
            for (int t = 0; t < triangles.Length; t++)
            {
                AssertNear(triangles[t].A, Corner(3 * t), $"corner A of triangle {t} of box {instance}");
                AssertNear(triangles[t].B, Corner(3 * t + 1), $"corner B of triangle {t} of box {instance}");
                AssertNear(triangles[t].C, Corner(3 * t + 2), $"corner C of triangle {t} of box {instance}");
                triangles[t].Material.Should().Be(dump.Instances[instance].Material);
                triangles[t].Deforms.Should().BeFalse();
            }
        }
    }

    /// <summary>
    /// The renderer draws a box of a painted, glowing material and a box of a plain one. The dump's material of each box
    /// holds the color, glow, metallic, roughness and reflectance that the scene gave it, and no normal map.
    /// </summary>
    [Fact]
    public void ADumpedFrameHoldsTheMaterialsThatTheSceneGaveItsInstances()
    {
        SceneDumpFiles dump = DumpOfTwoBoxesAndThreeLights();

        dump.Instances.Should().HaveCount(2);
        (int Instance, MaterialDesc Desc)[] expected = [(0, Painted), (1, Plain)];
        foreach ((int instance, MaterialDesc desc) in expected)
        {
            DumpedMaterial material = dump.Materials[dump.Instances[instance].Material];
            material.BaseColor.Should().Be(desc.BaseColor, $"box {instance}'s color");
            material.Emissive.Should().Be(desc.Emissive, $"box {instance}'s glow");
            material.Metallic.Should().Be(desc.Model.TryGetValue(out StandardShading standard) ? standard.Metallic : 0);
            material.Roughness.Should().Be(desc.Roughness);
            material.Reflectance.Should().Be(desc.Reflectance);
            material.NormalMap.Should().Be(uint.MaxValue, "a material without a normal map names none");
            dump.Instances[instance].Alpha.Should().Be(0, "both boxes are opaque");
        }
    }

    /// <summary>
    /// The renderer draws the boxes under a lamp, a spot light and a rectangle light. The dump holds each light once, at
    /// its place relative to the camera, with the lamp's intensity, the spot's axis and cone, and the rectangle's half
    /// sides.
    /// </summary>
    [Fact]
    public void ADumpedFrameHoldsEachLightAtItsPlaceWithItsShape()
    {
        SceneDumpFiles dump = DumpOfTwoBoxesAndThreeLights();

        dump.Lights.Should().HaveCount(3);
        DumpedLight lamp = dump.Lights.Single(l => l.Kind == 0);
        AssertNear(lamp.Position, LampPlace - Eye, "the lamp's place");
        AssertNear(lamp.Intensity, new Vector3(2, 1, 0.5f) * 3, "the lamp's intensity in W/sr");
        DumpedLight spot = dump.Lights.Single(l => l.Kind == 1);
        AssertNear(spot.Position, SpotPlace - Eye, "the spot's place");
        AssertNear(spot.Axis, -Vector3.UnitY, "the spot's axis");
        spot.CosOuter.Should().BeApproximately(MathF.Cos(1), 1e-5f, "the spot's outer half-angle is 1 rad");
        DumpedLight rect = dump.Lights.Single(l => l.Kind == 3);
        AssertNear(rect.Position, RectPlace - Eye, "the rectangle's place");
        rect.Axis.Length().Should().BeApproximately(0.6f, 1e-5f, "the rectangle's half width");
        rect.HalfHeight.Length().Should().BeApproximately(0.2f, 1e-5f, "the rectangle's half height");
    }

    /// <summary>
    /// The renderer draws and dumps a frame. The dump's image is the HDR image that the renderer holds after that frame,
    /// at the frame's size, and the camera's forward axis is the camera's.
    /// </summary>
    [Fact]
    public void ADumpedFrameHoldsTheFramesImageAndCamera()
    {
        VulkanRenderer renderer = Gpu.Headless(width: Width, height: Height, exposure: new FixedExposure(0));
        try
        {
            string root = Directory.CreateTempSubdirectory("tertius-dump-").FullName;
            renderer.SceneDump = new SceneDump(root: root, frames: [1]);
            RenderSnapshot scene = TwoBoxesAndThreeLights(renderer);
            renderer.Render(scene, 1f);
            renderer.Render(scene, 1f);
            var dump = SceneDumpFiles.Read(SceneDump.FolderOf(root: root, renderer: 0, frame: 1));
            (dump.Width, dump.Height).Should().Be((Width, Height));
            dump.Hdr.Should().Equal(renderer.ReadHdr(), "the dump's image is the frame's");
            AssertNear(
                new Vector3(dump.Camera[2].X, dump.Camera[2].Y, dump.Camera[2].Z),
                Vector3.Transform(-Vector3.UnitZ, EyeTurn),
                "the camera's forward axis"
            );
            Directory.Delete(root, recursive: true);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Two renderers draw the same eight frames of the same scene, and one of them dumps frames 2 and 5. Every frame of
    /// both is the same to the bit, so the dump reads the frames and changes nothing that the next frame reads.
    /// </summary>
    [Fact]
    public void DumpingFramesLeavesEveryFrameAsItWouldBe()
    {
        string root = Directory.CreateTempSubdirectory("tertius-dump-").FullName;
        float[][] plain = EightFrames(dump: null);
        float[][] dumped = EightFrames(dump: new SceneDump(root: root, frames: [2, 5]));
        Directory.Exists(SceneDump.FolderOf(root: root, renderer: 0, frame: 5)).Should().BeTrue("frame 5 was dumped");
        for (int frame = 0; frame < plain.Length; frame++)
            dumped[frame].Should().Equal(plain[frame], $"frame {frame} is the same with the dump");
        Directory.Delete(root, recursive: true);
    }

    /// <summary>
    /// A white metal floor that is all but a mirror lies under a sky and a ground of one radiance, with no lamp. The
    /// renderer dumps the frame, and the tracer's camera image of the dumped frame shows the floor at the sky's radiance
    /// within 1 %: a mirror of F0 = 1 reflects every ray that leaves it, and each one reads the sky.
    /// </summary>
    [Fact]
    public void TheTraceOfAWhiteMetalFloorUnderAnEvenSkyShowsTheSkysRadiance()
    {
        const float sky = 0.5f;
        VulkanRenderer renderer = Gpu.Headless(width: Width, height: Height, exposure: new FixedExposure(0));
        string root = Directory.CreateTempSubdirectory("tertius-dump-").FullName;
        try
        {
            renderer.SceneDump = new SceneDump(root: root, frames: [0]);
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId metal = renderer.CreateMaterial(
                new(BaseColor: Vector4.One, Roughness: 0, Reflectance: 0.5f, Model: new StandardShading(Metallic: 1))
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Ambient = new()
            {
                SkyColor = new(sky),
                GroundColor = new(sky),
                Intensity = 1,
            };
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: metal,
                    position: new(0, -1.05f, 0),
                    scale: new(80, 0.1f, 80),
                    chainDepth: TestChains.CamerasFrame
                )
            );
            // The camera looks 30° down, so the lower half of the image shows the floor.
            Quaternion look = Gpu.PitchDown(MathF.PI / 6);
            scene.Camera.Rotation = look;
            scene.Camera.PreviousRotation = look;
            renderer.Render(scene, 1f);
            float[] trace = PathTracer.RunCamera(
                dump: SceneDump.FolderOf(root: root, renderer: 0, frame: 0),
                samples: 64,
                window: $"0,{Height * 3 / 4},{Width},{Height}"
            );
            double sum = 0;
            int pixels = 0;
            for (int y = Height * 3 / 4; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                int at = 4 * (y * Width + x);
                sum += 0.2126 * trace[at] + 0.7152 * trace[at + 1] + 0.0722 * trace[at + 2];
                pixels++;
            }
            (sum / pixels).Should().BeApproximately(sky, 0.01 * sky, "a white mirror shows the even sky");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
            Directory.Delete(root, recursive: true);
        }
    }

    private static readonly Vector3 LampPlace = new(0, 3, 0),
        SpotPlace = new(2, 4, -1),
        RectPlace = new(-1, 2.5f, -2);

    /// <summary>
    /// The read-back scene, drawn once and dumped by a renderer of its own: the two <see cref="Boxes"/>, the first of
    /// <see cref="Painted"/> and the second of <see cref="Plain"/>, under a lamp, a spot and a rectangle light, seen from
    /// <see cref="Eye"/>.
    /// </summary>
    private static SceneDumpFiles DumpOfTwoBoxesAndThreeLights()
    {
        VulkanRenderer renderer = Gpu.Headless(width: Width, height: Height, exposure: new FixedExposure(0));
        string root = Directory.CreateTempSubdirectory("tertius-dump-").FullName;
        try
        {
            renderer.SceneDump = new SceneDump(root: root, frames: [0]);
            renderer.Render(TwoBoxesAndThreeLights(renderer), 1f);
            return SceneDumpFiles.Read(SceneDump.FolderOf(root: root, renderer: 0, frame: 0));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
            Directory.Delete(root, recursive: true);
        }
    }

    private static RenderSnapshot TwoBoxesAndThreeLights(VulkanRenderer renderer)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId[] materials = [renderer.CreateMaterial(Painted), renderer.CreateMaterial(Plain)];
        RenderSnapshot scene = Gpu.DarkSnapshot();
        scene.Camera.Position = Eye;
        scene.Camera.PreviousPosition = Eye;
        scene.Camera.Rotation = EyeTurn;
        scene.Camera.PreviousRotation = EyeTurn;
        for (int i = 0; i < Boxes.Length; i++)
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: materials[i],
                    position: Boxes[i].Position,
                    scale: Boxes[i].Scale,
                    rotation: Boxes[i].Rotation,
                    chainDepth: TestChains.CamerasFrame,
                    entity: (uint)i + 1
                )
            );
        scene.Lights.Add(
            Gpu.Lamp(position: LampPlace, color: new(2, 1, 0.5f), intensity: 3, chainDepth: TestChains.CamerasFrame)
        );
        scene.Lights.Add(
            Gpu.Spot(
                position: SpotPlace,
                direction: -Vector3.UnitY,
                color: Vector3.One,
                intensity: 5,
                innerConeAngle: 0.6f,
                outerConeAngle: 1f,
                chainDepth: TestChains.CamerasFrame
            )
        );
        var facingDown = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2);
        scene.Lights.Add(
            new RectRenderLight(
                EntityIndex: Gpu.LampEntity + 1,
                EntityGeneration: 0,
                Position: RectPlace,
                PreviousPosition: RectPlace,
                Rotation: facingDown,
                PreviousRotation: facingDown,
                Color: Vector3.One,
                Power: 10,
                Width: 1.2f,
                Height: 0.4f,
                CastsShadow: false,
                ChainDepth: TestChains.CamerasFrame
            )
        );
        return scene;
    }

    /// <summary>The HDR images of eight frames of the read-back scene, drawn by a renderer of its own with <paramref name="dump"/>.</summary>
    private static float[][] EightFrames(SceneDump? dump)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenProbes: true
        );
        try
        {
            renderer.SceneDump = dump;
            RenderSnapshot scene = TwoBoxesAndThreeLights(renderer);
            float[][] frames = new float[8][];
            for (int frame = 0; frame < frames.Length; frame++)
            {
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
                frames[frame] = renderer.ReadHdr();
            }
            return frames;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static void AssertNear(Vector3 actual, Vector3 expected, string what) =>
        Vector3.Distance(actual, expected).Should().BeLessThan(1e-4f, $"{what}: {actual} against {expected}");
}
