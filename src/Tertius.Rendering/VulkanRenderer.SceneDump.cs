using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

public sealed partial class VulkanRenderer
{
    /// <summary>The longest side, in texels, of the mip of each texture that the scene dump writes.</summary>
    private const int DumpedTextureSide = 512;

    /// <summary>
    /// Writes the last shown frame into <paramref name="folder"/> for the path tracer of tools/pathtrace, in the files of
    /// tools/README.md, "The dump's files": its placed triangles, the material and light records, the placed instances,
    /// the textures, the camera, the sky, the frame's light images and dump.json. Waits for the device to be idle and
    /// reads each part with its own copy, as the test hooks do, so the frames after it stay as they would be.
    /// </summary>
    internal void WriteSceneDump(string folder, int frame, int rendererNumber)
    {
        PreparedScene scene = LastScene;
        (string Name, int Count)[] counts = WriteDumpedScene(folder: folder, scene: scene);

        WriteDumpedView(folder: folder, scene: scene);
        WriteDumpedImages(folder);

        File.WriteAllText(
            Path.Combine(folder, "dump.json"),
            DumpManifest(frame: frame, rendererNumber: rendererNumber, counts: counts)
        );
    }

    /// <summary>Writes the bytes of <paramref name="data"/> to the file <paramref name="name"/> of <paramref name="folder"/>.</summary>
    private static void WriteDumpFile<T>(string folder, string name, ReadOnlySpan<T> data)
        where T : unmanaged => File.WriteAllBytes(Path.Combine(folder, name), MemoryMarshal.AsBytes(data).ToArray());

    /// <summary>
    /// Writes the geometry, materials, lights, instances and textures of <paramref name="scene"/>, and returns how many
    /// of each it wrote, for dump.json.
    /// </summary>
    private (string Name, int Count)[] WriteDumpedScene(string folder, PreparedScene scene)
    {
        float[] triangles = DumpedTriangles(scene);
        WriteDumpFile(folder, "triangles.f32", triangles);

        ulong materialBytes = (ulong)materials.Count * (ulong)sizeof(GpuMaterial);
        WriteDumpFile(folder, "materials.f32", ReadBufferWords(materials.Buffer, offset: 0, bytes: materialBytes));

        ReadOnlySpan<PreparedLight> placedLights = scene.LightSpan;
        var lights = new GpuLight[placedLights.Length];
        for (int i = 0; i < lights.Length; i++)
            lights[i] = GpuLight.From(placedLights[i]);
        WriteDumpFile(folder, "lights.f32", lights.AsSpan());
        WriteDumpFile(folder, "instances.f32", DumpedInstances(scene));

        (int[] textureIndex, byte[] texels) = DumpedTextures();
        WriteDumpFile(folder, "textures.i32", textureIndex);
        WriteDumpFile(folder, "texels.u8", texels);

        return
        [
            ("triangles", triangles.Length / DumpedTriangleFloats),
            ("materials", materials.Count),
            ("lights", lights.Length),
            ("instances", scene.PlacedCount),
            ("textures", textureIndex.Length / 4),
        ];
    }

    /// <summary>Writes the camera and the sky of the frame of <paramref name="scene"/>.</summary>
    private static void WriteDumpedView(string folder, PreparedScene scene)
    {
        GpuFrameConstants constants = scene.Constants;
        Matrix4x4 m = constants.NearViewProj;
        Vector4[] camera =
        [
            constants.CameraRight,
            constants.CameraUp,
            constants.CameraForward,
            constants.Viewport,
            constants.OutputViewport,
            new(x: m.M11, y: m.M12, z: m.M13, w: m.M14),
            new(x: m.M21, y: m.M22, z: m.M23, w: m.M24),
            new(x: m.M31, y: m.M32, z: m.M33, w: m.M34),
            new(x: m.M41, y: m.M42, z: m.M43, w: m.M44),
        ];
        WriteDumpFile(folder, "camera.f32", camera.AsSpan());

        Vector4[] sky =
        [
            constants.AmbientSky,
            constants.AmbientGround,
            constants.Atmosphere.Sky with
            {
                W = 0,
            },
            new(x: scene.Ambient is MapAmbient ? 1 : 0, y: 0, z: 0, w: 0),
        ];
        WriteDumpFile(folder, "sky.f32", sky.AsSpan());
    }

    /// <summary>
    /// Writes the frame's light images: its HDR color, its direct light, its emission, normals and distances. Each is the
    /// corner of its render target that the frame drew, at the render size of dump.json, which is smaller than the target
    /// while a dynamic render scale draws below its largest scale.
    /// </summary>
    private void WriteDumpedImages(string folder)
    {
        Vector4 viewport = LastScene.Constants.Viewport;
        float[] Drawn(float[] values) =>
            DrawnCorner(
                values: values,
                target: targets.Hdr.Extent,
                drawn: new Extent2D((uint)viewport.X, (uint)viewport.Y)
            );

        WriteDumpFile(folder, "hdr.f32", Drawn(ReadHdr()));

        (float[] emission, float[] diffuse, float[] specular) = ReadSourceLight();
        WriteDumpFile(folder, "direct-diffuse.f32", Drawn(diffuse));
        WriteDumpFile(folder, "direct-specular.f32", Drawn(specular));
        WriteDumpFile(folder, "emission.f32", Drawn(emission));

        WriteDumpFile(folder, "normal.f32", Drawn(ReadNormals()));
        WriteDumpFile(folder, "distance.f32", Drawn(ReadDistance()));
    }

    /// <summary>
    /// The <paramref name="drawn"/> corner, from the top left, of <paramref name="values"/>: an image of
    /// <paramref name="target"/> pixels with rows from the top and any number of channels per pixel.
    /// </summary>
    private static float[] DrawnCorner(float[] values, Extent2D target, Extent2D drawn)
    {
        int targetWidth = (int)target.Width,
            width = (int)drawn.Width,
            height = (int)drawn.Height;
        int channels = values.Length / (targetWidth * (int)target.Height);
        if (width == targetWidth && height == (int)target.Height)
            return values;

        float[] corner = new float[width * height * channels];
        for (int row = 0; row < height; row++)
            Array.Copy(
                sourceArray: values,
                sourceIndex: row * targetWidth * channels,
                destinationArray: corner,
                destinationIndex: row * width * channels,
                length: width * channels
            );
        return corner;
    }

    /// <summary>The floats of one triangle in triangles.f32.</summary>
    private const int DumpedTriangleFloats = 27;

    /// <summary>The floats of one placed instance in instances.f32.</summary>
    private const int DumpedInstanceFloats = 16;

    /// <summary>
    /// Every triangle of the placed instances of <paramref name="scene"/>, in the order of the instances and of each
    /// mesh's indices, as <see cref="DumpedTriangleFloats"/> floats: the three corners relative to the camera, each
    /// corner's normal and texture coordinates, the instance's index, its material slot, and 1 if its mesh deforms.
    /// </summary>
    private float[] DumpedTriangles(PreparedScene scene)
    {
        uint[] indices = ReadBufferWords(geometry.IndexBuffer, offset: 0, bytes: geometry.IndexCount * sizeof(uint));
        ulong stride = (ulong)sizeof(GpuVertex);
        uint[] vertexWords = ReadBufferWords(
            geometry.VertexBuffer,
            offset: 0,
            bytes: geometry.VertexBuffer.Size / stride * stride
        );
        ReadOnlySpan<GpuVertex> vertices = MemoryMarshal.Cast<uint, GpuVertex>(vertexWords);
        ReadOnlySpan<MeshInfo> meshes = scene.Meshes;
        var output = new List<float>();
        for (int i = 0; i < scene.PlacedCount; i++)
        {
            PreparedInstance instance = scene.Placed[i];
            MeshInfo mesh = meshes[instance.Mesh];
            for (uint t = 0; t + 2 < mesh.IndexCount; t += 3)
            {
                var corners = new GpuVertex[3];
                for (uint c = 0; c < 3; c++)
                    corners[c] = vertices[(int)(mesh.VertexOffset + indices[mesh.FirstIndex + t + c])];
                foreach (GpuVertex corner in corners)
                {
                    Vector3 place =
                        instance.Position + Vector3.Transform(corner.Position * instance.Scale, instance.Rotation);
                    output.AddRange([place.X, place.Y, place.Z]);
                }
                foreach (GpuVertex corner in corners)
                {
                    var normal = Vector3.Transform(corner.Normal / instance.Scale, instance.Rotation);
                    output.AddRange([normal.X, normal.Y, normal.Z, corner.TexCoord.X, corner.TexCoord.Y]);
                }
                output.AddRange([i, instance.Material, scene.IsDeformed(instance.Mesh) ? 1 : 0]);
            }
        }
        return [.. output];
    }

    /// <summary>
    /// The placed instances of <paramref name="scene"/>, as <see cref="DumpedInstanceFloats"/> floats each: the place
    /// relative to the camera, the bounding radius, the mesh, the material slot, the render flags, the alpha code (0
    /// opaque, 1 glass, 2 cutout, 3 fringed), 1 if its entity holds a light, its map, its hemisphere as the shaders read
    /// it, its placed index, and 1 if it is two-sided.
    /// </summary>
    private static float[] DumpedInstances(PreparedScene scene)
    {
        float[] output = new float[scene.PlacedCount * DumpedInstanceFloats];
        for (int i = 0; i < scene.PlacedCount; i++)
        {
            PreparedInstance instance = scene.Placed[i];
            Vector4 hemisphere = GpuInstance.HemisphereOf(instance.Position, instance.Hemisphere);
            float alpha = instance.Alpha switch
            {
                OpaqueAlpha => 0,
                GlassAlpha => 1,
                CutoutAlpha => 2,
                FringedAlpha => 3,
            };
            float[] record =
            [
                instance.Position.X,
                instance.Position.Y,
                instance.Position.Z,
                instance.Radius,
                instance.Mesh,
                instance.Material,
                (uint)instance.Flags,
                alpha,
                instance.HoldsLight ? 1 : 0,
                instance.Map,
                hemisphere.X,
                hemisphere.Y,
                hemisphere.Z,
                hemisphere.W,
                instance.PlacedIndex,
                instance.TwoSided ? 1 : 0,
            ];
            record.CopyTo(output, i * DumpedInstanceFloats);
        }
        return output;
    }

    /// <summary>
    /// Every texture by its slot, at its first mip whose longest side is at most <see cref="DumpedTextureSide"/>: per
    /// texture 4 ints (its first texel's byte in the texels, its width, its height, 1 for sRGB), and the RGBA8 texels.
    /// </summary>
    private (int[] Index, byte[] Texels) DumpedTextures()
    {
        var index = new List<int>();
        var texels = new List<byte>();
        for (int slot = 0; slot < textures.Count; slot++)
        {
            GpuImage image = textures[slot];
            int mip = 0;
            while (Math.Max(image.Extent.Width, image.Extent.Height) >> mip > DumpedTextureSide)
                mip++;
            (float[] values, int width, int height) = DumpedLevel(image: image, mip: mip);
            bool srgb = image.Format is Format.R8G8B8A8Srgb or Format.BC7SrgbBlock;
            index.AddRange([texels.Count, width, height, srgb ? 1 : 0]);
            foreach (float value in values)
                texels.Add((byte)value);
        }
        return ([.. index], [.. texels]);
    }

    /// <summary>
    /// The texels of level <paramref name="mip"/> of a texture as RGBA8. No copy reads the texels of a block-compressed
    /// texture, so a blit decodes that level into an RGBA8 image of its size first, in the texture's color space. A BC5
    /// map comes back with 0 in B and 1 in A.
    /// </summary>
    private (float[] Values, int Width, int Height) DumpedLevel(GpuImage image, int mip)
    {
        Format? decoded = image.Format switch
        {
            Format.BC7SrgbBlock => Format.R8G8B8A8Srgb,
            Format.BC7UnormBlock or Format.BC5UnormBlock => Format.R8G8B8A8Unorm,
            _ => null,
        };
        if (decoded is not { } format)
            return ReadLevel(image: image, layer: 0, mip: mip);
        var extent = new Extent2D(Math.Max(image.Extent.Width >> mip, 1), Math.Max(image.Extent.Height >> mip, 1));
        using var rgba = GpuImage.Create(
            device: device,
            allocator: Allocator,
            extent: extent,
            format: format,
            // GpuImage makes a view of every image, and a view needs a usage such as sampling.
            usage: ImageUsageFlags.TransferSrcBit | ImageUsageFlags.TransferDstBit | ImageUsageFlags.SampledBit,
            mipLevels: 1,
            name: $"{image.Name} decoded"
        );
        SubmitAndWait(commandBuffer => BlitLevel(commandBuffer: commandBuffer, source: image, mip: mip, target: rgba));
        return ReadLevel(image: rgba, layer: 0, mip: 0);
    }

    /// <summary>Blits level <paramref name="mip"/> of <paramref name="source"/> onto all of <paramref name="target"/>, texel for texel, and returns the source to its layout.</summary>
    private unsafe void BlitLevel(CommandBuffer commandBuffer, GpuImage source, int mip, GpuImage target)
    {
        Vk vk = device.Vk;
        ResourceState state = source.State;
        var barriers = new BarrierBatch();
        barriers.Image(source, ImageUse.TransferSource);
        barriers.Image(target, ImageUse.TransferDestination);
        barriers.Flush(vk, commandBuffer);
        var corner = new Offset3D((int)target.Extent.Width, (int)target.Extent.Height, 1);
        var blit = new ImageBlit
        {
            SrcSubresource = new(
                aspectMask: ImageAspectFlags.ColorBit,
                mipLevel: (uint)mip,
                baseArrayLayer: 0,
                layerCount: 1
            ),
            DstSubresource = new(aspectMask: ImageAspectFlags.ColorBit, mipLevel: 0, baseArrayLayer: 0, layerCount: 1),
        };
        blit.SrcOffsets[1] = corner;
        blit.DstOffsets[1] = corner;
        vk.CmdBlitImage(
            commandBuffer: commandBuffer,
            srcImage: source.Handle,
            srcImageLayout: ImageLayout.TransferSrcOptimal,
            dstImage: target.Handle,
            dstImageLayout: ImageLayout.TransferDstOptimal,
            regionCount: 1,
            pRegions: &blit,
            filter: Filter.Nearest
        );
        barriers.ImageLevels(
            image: source,
            baseMip: 0,
            mipCount: source.MipLevels,
            oldLayout: ImageLayout.TransferSrcOptimal,
            newLayout: state.Layout,
            srcStages: PipelineStageFlags2.AllTransferBit,
            srcAccess: AccessFlags2.None,
            dstStages: PipelineStageFlags2.AllCommandsBit,
            dstAccess: AccessFlags2.None
        );
        source.State = state;
        barriers.Flush(vk, commandBuffer);
    }

    /// <summary>dump.json: the format's version, the frame, the renderer's number, the render size and the record counts.</summary>
    private string DumpManifest(int frame, int rendererNumber, (string Name, int Count)[] counts)
    {
        Vector4 viewport = LastScene.Constants.Viewport;
        var json = new StringBuilder();
        json.Append(CultureInfo.InvariantCulture, $"{{\n  \"format\": {SceneDump.FormatVersion},\n");
        json.Append(CultureInfo.InvariantCulture, $"  \"frame\": {frame},\n  \"renderer\": {rendererNumber},\n");
        json.Append(
            CultureInfo.InvariantCulture,
            $"  \"width\": {(int)viewport.X},\n  \"height\": {(int)viewport.Y},\n"
        );
        json.Append(
            CultureInfo.InvariantCulture,
            $"  \"counts\": {{ {string.Join(", ", counts.Select(c => $"\"{c.Name}\": {c.Count}"))} }}\n}}\n"
        );
        return json.ToString();
    }
}
