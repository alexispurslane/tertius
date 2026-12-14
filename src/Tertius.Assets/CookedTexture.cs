using System.Buffers.Binary;
using StbImageSharp;

namespace Tertius.Assets;

/// <summary>
/// The role of a map in a material. It names the map's color space and the block format that the texture cook writes for
/// it (ARCHITECTURE.md, "Material textures").
/// </summary>
public enum MapRole
{
    /// <summary>The base color and coverage, in sRGB: BC7 sRGB.</summary>
    BaseColor,

    /// <summary>Roughness in G and metallic in B, linear: BC7.</summary>
    MetallicRoughness,

    /// <summary>The unit tangent-space normal, whose x and y the shader reads: BC5.</summary>
    Normal,
}

/// <summary>
/// Reads a material map (ARCHITECTURE.md, "Material textures"): the DDS image that the texture cook wrote, with every mip
/// level in the block format of the map's role, or a source PNG or JPEG image, as RGBA8 of one level. A file that does not
/// read is an expected failure (STYLE.md, "Expected failures"): the result holds the reason.
/// </summary>
public static class CookedTexture
{
    /// <summary>The glTF extension through which a texture names its cooked DDS image.</summary>
    public const string Extension = "MSFT_texture_dds";

    private const int Bc5Unorm = 83,
        Bc7Unorm = 98,
        Bc7UnormSrgb = 99;

    // "DDS ", the 124-byte header and the 20-byte DX10 header.
    private const int HeaderBytes = 4 + 124 + 20;

    /// <summary>
    /// The levels of a DDS image of the texture cook for a map of <paramref name="role"/>, or why the file does not read.
    /// Its format must be its role's: BC7 sRGB for a base color, BC7 for a metallic-roughness map and BC5 for a normal map.
    /// </summary>
    public static Result<TextureData, string> FromDds(ReadOnlySpan<byte> dds, MapRole role)
    {
        if (Header(dds) is not (int width, int height, int levels, uint format))
            return "the image is not a DDS file with the DX10 header";
        if (width <= 0 || height <= 0 || levels <= 0 || levels > TextureData.FullChain(width, height))
            return $"the DDS file of {width} × {height} texels names {levels} levels";
        if (format != DxgiFormatOf(role))
            return $"a {role} map is DXGI format {DxgiFormatOf(role)}, and the DDS file has format {format}";

        var texture = new TextureData(Width: width, Height: height, Texels: [], Format: FormatOf(role), Levels: levels);
        long bytes = texture.ExpectedBytes();
        if (dds.Length - HeaderBytes != bytes)
            return $"{levels} levels of {width} × {height} texels take {bytes} bytes, and the DDS file holds {dds.Length - HeaderBytes}";
        return texture with { Texels = dds[HeaderBytes..].ToArray() };
    }

    /// <summary>The size, level count and DXGI format of a DDS file with the DX10 header, or null for another file.</summary>
    private static (int Width, int Height, int Levels, uint Format)? Header(ReadOnlySpan<byte> dds) =>
        dds.Length >= HeaderBytes && dds[..4].SequenceEqual("DDS "u8) && dds.Slice(84, 4).SequenceEqual("DX10"u8)
            ? (
                (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(dds[16..]), int.MaxValue),
                (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(dds[12..]), int.MaxValue),
                (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(dds[28..]), int.MaxValue),
                BinaryPrimitives.ReadUInt32LittleEndian(dds[128..])
            )
            : null;

    /// <summary>The DXGI format that the texture cook writes for a map of <paramref name="role"/>.</summary>
    private static uint DxgiFormatOf(MapRole role) =>
        role switch
        {
            MapRole.BaseColor => Bc7UnormSrgb,
            MapRole.MetallicRoughness => Bc7Unorm,
            MapRole.Normal => Bc5Unorm,
        };

    /// <summary>The texture format of the cooked map of <paramref name="role"/>.</summary>
    private static TextureFormat FormatOf(MapRole role) =>
        role switch
        {
            MapRole.BaseColor => TextureFormat.Bc7Srgb,
            MapRole.MetallicRoughness => TextureFormat.Bc7Unorm,
            MapRole.Normal => TextureFormat.Bc5Unorm,
        };

    /// <summary>
    /// The RGBA8 texels of a PNG or JPEG source image for a map of <paramref name="role"/>, or why the file does not
    /// decode. A normal map's texels become unit normals, because the shader rebuilds z from x and y.
    /// </summary>
    public static Result<TextureData, string> FromImage(byte[] encoded, MapRole role)
    {
        ImageResult result;
        try
        {
            result = ImageResult.FromMemory(encoded, ColorComponents.RedGreenBlueAlpha);
        }
#pragma warning disable CA1031 // StbImageSharp throws the base Exception for every file that it cannot decode.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            return ex.Message;
        }

        if (role == MapRole.Normal)
            ToUnitNormals(result.Data);
        return new TextureData(
            Width: result.Width,
            Height: result.Height,
            Texels: result.Data,
            Format: role == MapRole.BaseColor ? TextureFormat.Rgba8Srgb : TextureFormat.Rgba8Unorm
        );
    }

    /// <summary>
    /// Rewrites each RGB texel of <paramref name="rgba"/>, a normal in glTF's encoding 2 × code / 255 − 1, as the unit
    /// normal of its direction, as the texture cook does. A texel without a direction faces straight out.
    /// </summary>
    private static void ToUnitNormals(Span<byte> rgba)
    {
        for (int i = 0; i < rgba.Length; i += 4)
        {
            float x = rgba[i] / 255f * 2 - 1,
                y = rgba[i + 1] / 255f * 2 - 1,
                z = rgba[i + 2] / 255f * 2 - 1;
            float length = MathF.Sqrt(x * x + y * y + z * z);
            (x, y, z) = length > 1e-6f ? (x / length, y / length, z / length) : (0, 0, 1);
            rgba[i] = Code(x);
            rgba[i + 1] = Code(y);
            rgba[i + 2] = Code(z);
        }
    }

    private static byte Code(float value) => (byte)MathF.Round((value * 0.5f + 0.5f) * 255);
}
