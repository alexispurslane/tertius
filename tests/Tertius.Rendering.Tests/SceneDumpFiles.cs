using System.Numerics;
using System.Runtime.InteropServices;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The files of one dumped frame (tools/README.md, "Path-trace a frame"), read by the offsets that the README documents
/// and not by the renderer's own structs, so that a change of a GPU record that the dump writes as it is fails the tests
/// that read it back.
/// </summary>
internal sealed record SceneDumpFiles(
    string Folder,
    int Width,
    int Height,
    DumpedTriangle[] Triangles,
    DumpedMaterial[] Materials,
    DumpedLight[] Lights,
    DumpedInstance[] Instances,
    Vector4[] Camera,
    float[] Sky,
    float[] Hdr,
    DumpedTexture[] Textures,
    byte[] Texels
)
{
    /// <summary>The floats per triangle in triangles.f32.</summary>
    private const int TriangleFloats = 27;

    /// <summary>The 32-bit words per material in materials.f32: the GPU's material record of 64 bytes.</summary>
    private const int MaterialWords = 16;

    /// <summary>The 32-bit words per light in lights.f32: the GPU's light record of 128 bytes.</summary>
    private const int LightWords = 32;

    /// <summary>The floats per placed instance in instances.f32.</summary>
    private const int InstanceFloats = 16;

    /// <summary>Reads the dump in <paramref name="folder"/>, one frame's folder.</summary>
    public static SceneDumpFiles Read(string folder)
    {
        float[] Floats(string name) =>
            MemoryMarshal.Cast<byte, float>(File.ReadAllBytes(Path.Combine(folder, name))).ToArray();
        uint[] Words(string name) =>
            MemoryMarshal.Cast<byte, uint>(File.ReadAllBytes(Path.Combine(folder, name))).ToArray();
        float[] triangles = Floats("triangles.f32");
        uint[] materials = Words("materials.f32");
        uint[] lights = Words("lights.f32");
        float[] instances = Floats("instances.f32");
        int[] textures = MemoryMarshal
            .Cast<byte, int>(File.ReadAllBytes(Path.Combine(folder, "textures.i32")))
            .ToArray();
        Vector4[] camera = MemoryMarshal.Cast<float, Vector4>(Floats("camera.f32")).ToArray();
        // The camera's fourth row holds the render size's reciprocals in zw.
        int width = (int)MathF.Round(1 / camera[3].Z),
            height = (int)MathF.Round(1 / camera[3].W);
        return new(
            Folder: folder,
            Width: width,
            Height: height,
            Triangles:
            [
                .. Enumerable.Range(0, triangles.Length / TriangleFloats).Select(i => TriangleAt(triangles, i)),
            ],
            Materials: [.. Enumerable.Range(0, materials.Length / MaterialWords).Select(i => MaterialAt(materials, i))],
            Lights: [.. Enumerable.Range(0, lights.Length / LightWords).Select(i => LightAt(lights, i))],
            Instances:
            [
                .. Enumerable.Range(0, instances.Length / InstanceFloats).Select(i => InstanceAt(instances, i)),
            ],
            Camera: camera,
            Sky: Floats("sky.f32"),
            Hdr: Floats("hdr.f32"),
            Textures:
            [
                .. Enumerable
                    .Range(0, textures.Length / 4)
                    .Select(i => new DumpedTexture(
                        Offset: textures[4 * i],
                        Width: textures[4 * i + 1],
                        Height: textures[4 * i + 2],
                        Srgb: textures[4 * i + 3] != 0
                    )),
            ],
            Texels: File.ReadAllBytes(Path.Combine(folder, "texels.u8"))
        );
    }

    private static DumpedTriangle TriangleAt(float[] floats, int index)
    {
        ReadOnlySpan<float> t = floats.AsSpan(index * TriangleFloats, TriangleFloats);
        return new(
            A: new(t[0], t[1], t[2]),
            B: new(t[3], t[4], t[5]),
            C: new(t[6], t[7], t[8]),
            Instance: (int)t[24],
            Material: (int)t[25],
            Deforms: t[26] != 0
        );
    }

    private static DumpedMaterial MaterialAt(uint[] words, int index)
    {
        ReadOnlySpan<float> m = MemoryMarshal.Cast<uint, float>(words.AsSpan(index * MaterialWords, MaterialWords));
        return new(
            BaseColor: new(x: m[0], y: m[1], z: m[2], w: m[3]),
            Emissive: new(m[4], m[5], m[6]),
            Metallic: m[7],
            Roughness: m[8],
            Reflectance: m[9],
            BaseColorMap: words[index * MaterialWords + 10],
            NormalMap: words[index * MaterialWords + 11],
            MetallicRoughnessMap: words[index * MaterialWords + 12]
        );
    }

    private static DumpedLight LightAt(uint[] words, int index)
    {
        ReadOnlySpan<float> l = MemoryMarshal.Cast<uint, float>(words.AsSpan(index * LightWords, LightWords));
        return new(
            Position: new(l[0], l[1], l[2]),
            Reach: l[3],
            Intensity: new(l[4], l[5], l[6]),
            Kind: (int)l[7],
            Axis: new(l[8], l[9], l[10]),
            CosOuter: l[11],
            CosInner: l[12],
            Radius: l[13],
            HalfHeight: new(l[16], l[17], l[18]),
            ShadowSlot: words[index * LightWords + 20]
        );
    }

    private static DumpedInstance InstanceAt(float[] floats, int index)
    {
        ReadOnlySpan<float> i = floats.AsSpan(index * InstanceFloats, InstanceFloats);
        return new(
            Position: new(i[0], i[1], i[2]),
            Radius: i[3],
            Mesh: (int)i[4],
            Material: (int)i[5],
            Alpha: (int)i[7],
            HoldsLight: i[8] != 0,
            Hemisphere: new(x: i[10], y: i[11], z: i[12], w: i[13])
        );
    }
}

/// <summary>One dumped triangle: its corners, camera-relative in m, its placed instance, its material slot, and whether its mesh deforms.</summary>
internal readonly record struct DumpedTriangle(
    Vector3 A,
    Vector3 B,
    Vector3 C,
    int Instance,
    int Material,
    bool Deforms
);

/// <summary>One dumped material, in the shaders' units.</summary>
internal readonly record struct DumpedMaterial(
    Vector4 BaseColor,
    Vector3 Emissive,
    float Metallic,
    float Roughness,
    float Reflectance,
    uint BaseColorMap,
    uint NormalMap,
    uint MetallicRoughnessMap
);

/// <summary>One dumped light: camera-relative place, reach and intensity in the shaders' units, and its shape.</summary>
internal readonly record struct DumpedLight(
    Vector3 Position,
    float Reach,
    Vector3 Intensity,
    int Kind,
    Vector3 Axis,
    float CosOuter,
    float CosInner,
    float Radius,
    Vector3 HalfHeight,
    uint ShadowSlot
);

/// <summary>One dumped placed instance: camera-relative place, its mesh and material, its alpha code and its hemisphere.</summary>
internal readonly record struct DumpedInstance(
    Vector3 Position,
    float Radius,
    int Mesh,
    int Material,
    int Alpha,
    bool HoldsLight,
    Vector4 Hemisphere
);

/// <summary>One texture slot of textures.i32: its first byte in texels.u8, its size in texels, and whether it is sRGB.</summary>
internal readonly record struct DumpedTexture(int Offset, int Width, int Height, bool Srgb);
