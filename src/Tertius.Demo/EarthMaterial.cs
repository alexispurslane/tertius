using System.IO.Compression;
using System.Numerics;
using Tertius.Assets;

namespace Tertius.Demo;

/// <summary>The satellite mosaic and topographic normals that the Blue Danube setup cooks for the rotating globe.</summary>
internal static class EarthMaterial
{
    internal static string PathIn(ContentFolders content) =>
        Path.Combine(content.Root, "tertius.demo/bin/assets/blue-danube/earth/material.zip");

    internal static MeshData Globe(float radius, bool mapped)
    {
        MeshData globe = Primitives.Sphere(radius, 256, 128);
        if (mapped)
        {
            // earth.py reflects 1/64 of the image height beyond each pole for the repeating sampler.
            foreach (ref Vertex vertex in globe.Vertices.AsSpan())
                vertex.TexCoord.Y = (1 + 64 * vertex.TexCoord.Y) / 66;
        }

        return globe;
    }

    internal static MaterialId? Load(ContentFolders? content, IRenderResources resources)
    {
        if (content is null || !File.Exists(PathIn(content)))
            return null;

        using ZipArchive archive = ZipFile.OpenRead(PathIn(content));
        byte[] Entry(ZipArchiveEntry entry)
        {
            byte[] bytes = new byte[entry.Length];
            using Stream stream = entry.Open();
            stream.ReadExactly(bytes);
            return bytes;
        }

        // The cooked DDS image of the texture cook, or the PNG source of a zip that an older setup wrote. A map that is
        // missing or does not read leaves the globe without its material, as a missing zip does.
        TextureData? Map(string name, MapRole role)
        {
            if (archive.GetEntry(name + ".dds") is { } cooked)
                return CookedTexture.FromDds(Entry(cooked), role).Ok;
            if (archive.GetEntry(name + ".png") is { } source)
                return CookedTexture.FromImage(Entry(source), role).Ok;
            return null;
        }

        if (
            Map("color", MapRole.BaseColor) is not { } color
            || Map("normal", MapRole.Normal) is not { } normal
            || Map("roughness", MapRole.MetallicRoughness) is not { } roughness
        )
            return null;

        // The ocean covers most of the globe. Its refractive index of 1.33 gives F0 ≈ 0.020.
        return resources.CreateMaterial(
            new(
                BaseColor: Vector4.One,
                Roughness: 1,
                Reflectance: 0.355f,
                BaseColorMap: resources.CreateTexture(color),
                NormalMap: resources.CreateTexture(normal),
                MetallicRoughnessMap: resources.CreateTexture(roughness)
            )
        );
    }
}
