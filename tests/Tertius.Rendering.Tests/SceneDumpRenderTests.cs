using System.Numerics;
using Tertius.Assets;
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
    /// The painted box's color map is an sRGB image of 1024 × 512 texels in blocks of 2 × 2 of one color each. The dump
    /// holds the map at its first mip of at most 512 texels a side, 512 × 256, marked sRGB, and each texel of that mip
    /// has its block's color.
    /// </summary>
    [Fact]
    public void ADumpedFrameHoldsEachTextureAtItsFirstMipOfAtMost512TexelsASide()
    {
        SceneDumpFiles dump = DumpOfTwoBoxesAndThreeLights();

        uint slot = dump.Materials[dump.Instances[0].Material].BaseColorMap;
        DumpedTexture map = dump.Textures[slot];
        (map.Width, map.Height, map.Srgb).Should().Be((512, 256, true), "the map's first mip of at most 512 texels");
        foreach ((int x, int y) in new[] { (0, 0), (37, 200), (300, 5), (511, 255) })
        {
            int at = map.Offset + 4 * (y * map.Width + x);
            byte[] texel = dump.Texels[at..(at + 4)];
            byte[] block = BlockColor(blockX: x, blockY: y);
            for (int channel = 0; channel < 4; channel++)
                ((int)texel[channel]).Should().BeCloseTo(block[channel], 1, $"channel {channel} of texel ({x}, {y})");
        }
    }

    /// <summary>
    /// The renderer draws a box whose base color map is BC7 in sRGB and whose normal map is BC5, the cooked cart maps of
    /// <see cref="BlockCompressedTextureTests"/>, and dumps the frame. The dump holds both maps decoded to RGBA8, the
    /// base color marked sRGB and the normal map not, and their texels are the source maps' within the blocks' error.
    /// The normal map holds x and y in R and G, and 0 in B, which the tracer never reads (#360).
    /// </summary>
    [Fact]
    public void ADumpedFrameHoldsEachBlockCompressedTextureDecodedToRgba8()
    {
        VulkanRenderer renderer = Gpu.Headless(width: Width, height: Height, exposure: new FixedExposure(0));
        string root = Directory.CreateTempSubdirectory("tertius-dump-").FullName;
        SceneDumpFiles dump;
        try
        {
            renderer.SceneDump = new SceneDump(root: root, frames: [0]);
            MaterialId material = renderer.CreateMaterial(
                Plain with
                {
                    BaseColorMap = renderer.CreateTexture(
                        BlockCompressedTextureTests.Read(
                            CookedTexture.FromDds(
                                BlockCompressedTextureTests.Fixture("cart-base.dds"),
                                MapRole.BaseColor
                            )
                        )
                    ),
                    NormalMap = renderer.CreateTexture(
                        BlockCompressedTextureTests.Read(
                            CookedTexture.FromDds(
                                BlockCompressedTextureTests.Fixture("cart-normal.dds"),
                                MapRole.Normal
                            )
                        )
                    ),
                }
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                    material: material,
                    position: new(0, 0, -3),
                    scale: Vector3.One,
                    rotation: Quaternion.Identity,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            renderer.Render(scene, 1f);
            dump = SceneDumpFiles.Read(SceneDump.FolderOf(root: root, renderer: 0, frame: 0));
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
            Directory.Delete(root, recursive: true);
        }

        DumpedMaterial dumped = dump.Materials[dump.Instances[0].Material];
        AssertDecoded(
            dump: dump,
            slot: dumped.BaseColorMap,
            png: "cart-base.png",
            role: MapRole.BaseColor,
            channels: 3
        );
        AssertDecoded(dump: dump, slot: dumped.NormalMap, png: "cart-normal.png", role: MapRole.Normal, channels: 2);
        DumpedTexture normal = dump.Textures[dumped.NormalMap];
        dump.Texels[(normal.Offset + 2)..(normal.Offset + 4 * normal.Width * normal.Height)]
            .Where((_, i) => i % 4 == 0)
            .Should()
            .OnlyContain(b => b == 0, "BC5 has no blue channel");
    }

    /// <summary>
    /// The dumped texture in <paramref name="slot"/> is the 128 × 128 source <paramref name="png"/>, in its role's color
    /// space: its first <paramref name="channels"/> channels differ from the source's by at most 4 codes on average.
    /// </summary>
    private static void AssertDecoded(SceneDumpFiles dump, uint slot, string png, MapRole role, int channels)
    {
        DumpedTexture map = dump.Textures[slot];
        TextureData source = BlockCompressedTextureTests.Read(
            CookedTexture.FromImage(BlockCompressedTextureTests.Fixture(png), role)
        );
        (map.Width, map.Height, map.Srgb).Should().Be((128, 128, source.Srgb), $"{png} at its full size");
        double difference = 0;
        for (int texel = 0; texel < 128 * 128; texel++)
        for (int channel = 0; channel < channels; channel++)
            difference += Math.Abs(dump.Texels[map.Offset + 4 * texel + channel] - source.Texels[4 * texel + channel]);
        (difference / (128 * 128 * channels)).Should().BeLessThan(4, $"{png} decodes to its source within BC's error");
    }

    /// <summary>
    /// The renderer draws a morphing box that its pose stretches and leans, and dumps the frame. Every triangle of the
    /// box says that its mesh deforms, and its corners are the posed corners that the deformation wrote, not the corners
    /// of the mesh at rest.
    /// </summary>
    [Fact]
    public void ADumpedFrameHoldsADeformedMeshAtItsPoseAndMarksItsTriangles()
    {
        MeshData box = Primitives.MorphingBox(new(0.5f, 0.3f, 0.4f));
        RigPose pose = box.Rigging!.Rig.Rest with { Weights = [0.5f, -0.75f] };
        Vector3 stand = new(0, -1, -6);
        VulkanRenderer renderer = Gpu.Headless(width: Width, height: Height, exposure: new FixedExposure(0));
        string root = Directory.CreateTempSubdirectory("tertius-dump-").FullName;
        try
        {
            renderer.SceneDump = new SceneDump(root: root, frames: [0]);
            MaterialId white = renderer.CreateMaterial(MaterialDesc.Color(Vector4.One, roughness: 0.5f));
            RenderSnapshot scene = Gpu.Snapshot(new(0.3f, 1f, 0.2f));
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: renderer.CreateMesh(box),
                    material: white,
                    position: stand,
                    scale: Vector3.One,
                    chainDepth: TestChains.CamerasFrame
                )
            );
            scene.AddRigPose(
                instance: 0,
                joints: pose.Joints.AsSpan(),
                previousJoints: pose.Joints.AsSpan(),
                weights: pose.Weights.AsSpan(),
                previousWeights: pose.Weights.AsSpan()
            );
            renderer.Render(scene, 1f);
            renderer.LastFrameStats.DeformedInstances.Should().Be(1, "the posed box fits its mesh");
            Vector3[] posed = [.. renderer.ReadDeformedVertices().Select(v => stand + v.Position)];
            var dump = SceneDumpFiles.Read(SceneDump.FolderOf(root: root, renderer: 0, frame: 0));

            dump.Triangles.Should().NotBeEmpty().And.OnlyContain(t => t.Deforms, "the box's mesh deforms");
            foreach (Vector3 corner in dump.Triangles.SelectMany(t => new[] { t.A, t.B, t.C }))
                posed.Min(p => Vector3.Distance(p, corner)).Should().BeLessThan(1e-4f, $"{corner} is a posed corner");
            Vector3[] rest = [.. box.Vertices.Select(v => stand + v.Position)];
            dump.Triangles.Should()
                .Contain(
                    t => rest.Min(p => Vector3.Distance(p, t.A)) > 1e-2f,
                    "the pose moves corners from their places at rest"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// A window renderer of 640 × 360 under a dynamic render scale from 0.5 to 1 is told that its draws take 100 ms, so
    /// it draws below the size of its render targets, which hold the largest scale. The frame that it then dumps has
    /// its images at the render size that dump.json gives, and each row of the dumped image is the start of the same row
    /// of the HDR target.
    /// </summary>
    [Fact]
    public void AFrameDrawnBelowItsTargetsSizeDumpsItsImagesAtItsRenderSize()
    {
        const int targetWidth = 640,
            targetHeight = 360;
        VulkanRenderer renderer = Gpu.CreateOffscreen(
            options: new()
            {
                Width = targetWidth,
                Height = targetHeight,
                FramesInFlight = 1,
                Validation = true,
                Exposure = new FixedExposure(0),
                Upscaling = new Fsr3Upscaling(new FrameTimeTarget(Milliseconds: 16, MinScale: 0.5f, MaxScale: 1), 0),
                WarmUpFrames = 0,
            },
            createOutput: (device, allocator, extent) =>
                new HeadlessTarget(device: device, allocator: allocator, extent: extent, bgra: false),
            headless: false
        );
        string root = Directory.CreateTempSubdirectory("tertius-dump-").FullName;
        try
        {
            RenderSnapshot scene = TwoBoxesAndThreeLights(renderer);
            renderer.Render(scene, 1f);
            for (int frame = 0; frame < 40; frame++)
            {
                renderer.ScaleController!.Measure(
                    new(
                        renderer.DrawnFrames - 1,
                        new PassTiming[]
                        {
                            new("G-buffer", 100) { Stage = FrameGraph.Stage.GBuffer },
                            new("tone map", 0) { Stage = FrameGraph.Stage.ToneMap },
                        },
                        100
                    )
                );
                scene.Time += 1.0 / 60;
                renderer.Render(scene, 1f);
            }
            renderer.SceneDump = new SceneDump(root: root, frames: [0]);
            scene.Time += 1.0 / 60;
            renderer.Render(scene, 1f);

            var dump = SceneDumpFiles.Read(SceneDump.FolderOf(root: root, renderer: 0, frame: 0));
            float[] target = renderer.ReadHdr();
            target.Should().HaveCount(targetWidth * targetHeight * 4, "the HDR target holds the largest scale");
            (dump.Width, dump.Height).Should().Be((renderer.LastScene.Camera.Width, renderer.LastScene.Camera.Height));
            dump.Width.Should().BeLessThan(targetWidth, "the slow draws shrank the render size");
            dump.Hdr.Should().HaveCount(dump.Width * dump.Height * 4, "the dumped image has the render size");
            int row = dump.Height / 2;
            dump.Hdr.AsSpan(row * dump.Width * 4, dump.Width * 4)
                .ToArray()
                .Should()
                .Equal(
                    target.AsSpan(row * targetWidth * 4, dump.Width * 4).ToArray(),
                    "the middle row is the target's"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// The renderer draws and dumps a frame. The dump's image is the HDR image that the renderer holds after that frame,
    /// at the frame's size, and the camera's axes are the camera's: right and up scaled by the tangents of half the field
    /// of view across and up, and forward.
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
            float tanHalfY = MathF.Tan(scene.Camera.VerticalFov / 2);
            AssertNear(
                new Vector3(dump.Camera[0].X, dump.Camera[0].Y, dump.Camera[0].Z),
                Vector3.Transform(Vector3.UnitX, EyeTurn) * tanHalfY * Width / Height,
                "the camera's right axis times the tangent of half the field of view across"
            );
            AssertNear(
                new Vector3(dump.Camera[1].X, dump.Camera[1].Y, dump.Camera[1].Z),
                Vector3.Transform(Vector3.UnitY, EyeTurn) * tanHalfY,
                "the camera's up axis times the tangent of half the field of view up"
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

    /// <summary>
    /// A floor 8 m wide lies under the Sun, 30° above the horizon, with no sky light. Its color map is 64 × 64 sRGB
    /// texels, white where world x is below 0 and black where it is above, and two small plates hang 0.3 m over the
    /// floor at x = -0.5 m and x = +0.5 m, one over each half. The tracer's mode <c>irr</c> gives the light of the
    /// floor that reaches each plate's underside (field 2). With nearest texels, the plate over the white half takes more
    /// than 5 times the light of the plate over the black half. With <c>CONE</c> so wide that every hit reads the map's
    /// coarsest level of 1 × 1 texels, the two plates take the same light, and it is the mean of the two plates' light
    /// with nearest texels, because the plates are mirror images over the line where the halves meet (#248).
    /// </summary>
    [Fact]
    public void AWideConeReadsTheFloorsColorMapAtItsCoarsestLevel()
    {
        VulkanRenderer renderer = Gpu.Headless(width: Width, height: Height, exposure: new FixedExposure(0));
        string root = Directory.CreateTempSubdirectory("tertius-dump-").FullName;
        try
        {
            renderer.SceneDump = new SceneDump(root: root, frames: [0]);
            renderer.Render(PlatesOverHalves(renderer), 1f);
            string folder = SceneDump.FolderOf(root: root, renderer: 0, frame: 0);
            (double Light, double Error)[] nearest = TraceThePlates(folder: folder, environment: null);
            (double Light, double Error)[] cone = TraceThePlates(
                folder: folder,
                environment: new() { ["CONE"] = "1000" }
            );

            nearest[0].Light.Should().BeGreaterThan(5 * nearest[1].Light, "the white half lights the first plate");
            double coneError = Math.Sqrt(cone[0].Error * cone[0].Error + cone[1].Error * cone[1].Error);
            cone[0]
                .Light.Should()
                .BeApproximately(cone[1].Light, 3 * coneError, "both plates see a floor of the map's mean color");
            double mean = (nearest[0].Light + nearest[1].Light) / 2;
            double meanError = Math.Sqrt(nearest[0].Error * nearest[0].Error + nearest[1].Error * nearest[1].Error) / 2;
            ((cone[0].Light + cone[1].Light) / 2)
                .Should()
                .BeApproximately(
                    mean,
                    3 * Math.Sqrt(meanError * meanError + coneError * coneError / 4),
                    "the coarsest level holds the map's mean, and the plates are mirror images"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// The scene of <see cref="AWideConeReadsTheFloorsColorMapAtItsCoarsestLevel"/>: the floor of <see cref="Halves"/>
    /// 1 m below the eye, under the Sun 30° above the horizon, and a small white plate 0.3 m over it at each of
    /// <see cref="PlateXs"/>.
    /// </summary>
    private static RenderSnapshot PlatesOverHalves(VulkanRenderer renderer)
    {
        var toSun = Vector3.Normalize(new(0, 0.5f, -MathF.Sqrt(3) / 2));
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId halves = renderer.CreateMaterial(
            new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0, BaseColorMap: renderer.CreateTexture(Halves()))
        );
        MaterialId white = renderer.CreateMaterial(new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0));
        RenderSnapshot scene = Gpu.Snapshot(toSun, starIrradiance: 1);
        scene.Ambient.Intensity = 0;
        scene.Instances.Add(
            Gpu.Instance(
                mesh: box,
                material: halves,
                position: new(0, -1.05f, 0),
                scale: new(8, 0.1f, 8),
                chainDepth: TestChains.CamerasFrame
            )
        );
        foreach (float x in PlateXs)
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: white,
                    position: new(x, -0.695f, 0),
                    scale: new(0.1f, 0.01f, 0.1f),
                    chainDepth: TestChains.CamerasFrame
                )
            );
        return scene;
    }

    /// <summary>
    /// The tracer's light of the floor at each plate's underside in the dumped frame in <paramref name="folder"/> (mode
    /// <c>irr</c>, field 2, from a point 5 cm over the floor straight up), and its standard error (field 4), with the
    /// tracer's switches in <paramref name="environment"/>.
    /// </summary>
    private static (double Light, double Error)[] TraceThePlates(string folder, Dictionary<string, string>? environment)
    {
        double[] rays = [.. PlateXs.SelectMany(x => new double[] { x, -0.95, 0, 0, 1, 0 })];
        double[] trace = PathTracer.RunDoubles(
            dump: folder,
            mode: "irr",
            input: rays,
            samples: 65536,
            environment: environment
        );
        return [.. PlateXs.Select((_, p) => (trace[p * 16 + 2], trace[p * 16 + 4]))];
    }

    /// <summary>Where the two plates of <see cref="AWideConeReadsTheFloorsColorMapAtItsCoarsestLevel"/> hang, in world x.</summary>
    private static readonly float[] PlateXs = [-0.5f, 0.5f];

    /// <summary>
    /// A color map of 64 × 64 sRGB texels: black in rows 0 to 31 and white in rows 32 to 63. On a box's top face the
    /// rows run along world x from +x to -x, so the white half lies at x below the face's center.
    /// </summary>
    private static TextureData Halves()
    {
        const int size = 64;
        byte[] rgba = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            byte level = y < size / 2 ? (byte)0 : (byte)255;
            rgba[4 * (y * size + x)] = level;
            rgba[4 * (y * size + x) + 1] = level;
            rgba[4 * (y * size + x) + 2] = level;
            rgba[4 * (y * size + x) + 3] = 255;
        }
        return new(Width: size, Height: size, Texels: rgba);
    }

    /// <summary>The roughness of the sunlit metal floor, whose highlight spreads over the lower half of the image.</summary>
    private const float SunlitFloorRoughness = 0.5f;

    /// <summary>
    /// A white metal floor of roughness 0.5 lies under the Sun, 30° above the view's direction, with no sky light. The
    /// tracer's camera image of the dumped frame shows the floor at the Sun's GGX reflection within 2 %: the Sun's
    /// irradiance times D · V · (n · l) at each pixel, in the tracer's model, with F0 = 1. The tracer once lit only
    /// diffuse surfaces with the Sun, and its reflection rays read the sky, so a sunlit metal showed no highlight.
    /// </summary>
    [Fact]
    public void TheTraceOfASunlitMetalFloorShowsTheSunsReflection()
    {
        var toSun = Vector3.Normalize(new(0, 0.5f, -MathF.Sqrt(3) / 2));
        VulkanRenderer renderer = Gpu.Headless(width: Width, height: Height, exposure: new FixedExposure(0));
        string root = Directory.CreateTempSubdirectory("tertius-dump-").FullName;
        try
        {
            renderer.SceneDump = new SceneDump(root: root, frames: [0]);
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId metal = renderer.CreateMaterial(
                new(
                    BaseColor: Vector4.One,
                    Roughness: SunlitFloorRoughness,
                    Reflectance: 0.5f,
                    Model: new StandardShading(Metallic: 1)
                )
            );
            RenderSnapshot scene = Gpu.Snapshot(toSun, starIrradiance: 1);
            scene.Ambient.Intensity = 0;
            scene.Instances.Add(
                Gpu.Instance(
                    mesh: box,
                    material: metal,
                    position: new(0, -1.05f, 0),
                    scale: new(80, 0.1f, 80),
                    chainDepth: TestChains.CamerasFrame
                )
            );
            Quaternion look = Gpu.PitchDown(MathF.PI / 6);
            scene.Camera.Rotation = look;
            scene.Camera.PreviousRotation = look;
            renderer.Render(scene, 1f);
            string folder = SceneDump.FolderOf(root: root, renderer: 0, frame: 0);
            float[] trace = PathTracer.RunCamera(
                dump: folder,
                samples: 256,
                window: $"0,{Height / 2},{Width},{Height}"
            );
            (double traced, double expected) = SunReflectionSums(dump: SceneDumpFiles.Read(folder), trace: trace);
            traced.Should().BeApproximately(expected, 0.02 * expected, "the floor reflects the Sun by its GGX lobe");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// The traced luminance of the lower half of <paramref name="trace"/>, and the Sun's GGX reflection there: the Sun's
    /// irradiance times D · V · (n · l) for a floor of normal +Y 1 m below the eye, with F0 = 1.
    /// </summary>
    private static (double Traced, double Expected) SunReflectionSums(SceneDumpFiles dump, float[] trace)
    {
        DumpedLight sun = dump.Lights.MaxBy(light => light.Reach);
        var toSun = Vector3.Normalize(sun.Position);
        double irradiance = Luminance(sun.Intensity) / sun.Position.LengthSquared();
        Vector3 right = Xyz(dump.Camera[0]),
            up = Xyz(dump.Camera[1]),
            forward = Xyz(dump.Camera[2]);
        double alpha = Math.Pow(Math.Max(SunlitFloorRoughness, 0.045), 2);
        GgxLobe lobe = new(Math.Sqrt(alpha));
        double traced = 0,
            expected = 0;
        for (int y = Height / 2; y < Height; y++)
        for (int x = 0; x < Width; x++)
        {
            int at = 4 * (y * Width + x);
            traced += Luminance(new(trace[at], trace[at + 1], trace[at + 2]));
            float nx = (x + 0.5f) * 2f / Width - 1,
                ny = (y + 0.5f) * 2f / Height - 1;
            Vector3 toView = -Vector3.Normalize(forward + right * nx - up * ny);
            var half = Vector3.Normalize(toView + toSun);
            double nDotL = toSun.Y;
            expected += irradiance * lobe.Distribution(half.Y) * lobe.Visibility(nDotL: nDotL, nDotV: toView.Y) * nDotL;
        }
        return (traced, expected);
    }

    private static Vector3 Xyz(Vector4 v) => new(v.X, v.Y, v.Z);

    private static double Luminance(Vector3 c) => 0.2126 * c.X + 0.7152 * c.Y + 0.0722 * c.Z;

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
        MaterialId[] materials =
        [
            renderer.CreateMaterial(Painted with { BaseColorMap = renderer.CreateTexture(Blocks()) }),
            renderer.CreateMaterial(Plain),
        ];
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

    /// <summary>The painted box's color map: 1024 × 512 sRGB texels in blocks of 2 × 2 of the color <see cref="BlockColor"/>.</summary>
    private static TextureData Blocks()
    {
        const int width = 1024,
            height = 512;
        byte[] rgba = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
            BlockColor(blockX: x / 2, blockY: y / 2).CopyTo(rgba, 4 * (y * width + x));
        return new(Width: width, Height: height, Texels: rgba);
    }

    /// <summary>The color of the block of 2 × 2 texels at (<paramref name="blockX"/>, <paramref name="blockY"/>) of <see cref="Blocks"/>.</summary>
    private static byte[] BlockColor(int blockX, int blockY) => [(byte)blockX, (byte)blockY, 17, 255];

    private static void AssertNear(Vector3 actual, Vector3 expected, string what) =>
        Vector3.Distance(actual, expected).Should().BeLessThan(1e-4f, $"{what}: {actual} against {expected}");
}
