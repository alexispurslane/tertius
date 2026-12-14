using System.Numerics;
using System.Reflection;
using Tertius.Assets;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Materials drawn from block-compressed maps (ARCHITECTURE.md, "Material textures"): a material whose maps the texture
/// cook wrote as BC7 and BC5 draws the image of the same material drawn from the RGBA8 source maps, near, where the
/// renderer samples level 0, and far, where it samples the cooked lower levels. The <c>cart</c> maps are a 128 × 128 crop
/// of the CC0 storage cart of the Blue Danube props. The <c>cart-odd</c> maps are a 100 × 60 crop of those, so that their
/// levels are not square and their sides are not multiples of 4. CookedTextures/*.dds is the output of the real cook:
/// <c>python3 -I tools/blue-danube-assets/textures.py cart-base.png baseColor cart-base.dds</c>, and the same for the
/// normal map (role normal) and the metallic-roughness map (role metallicRoughness).
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class BlockCompressedTextureTests
{
    private const int Width = 480,
        Height = 270;

    internal static byte[] Fixture(string name)
    {
        using Stream stream =
            Assembly.GetExecutingAssembly().GetManifestResourceStream($"Tertius.Rendering.Tests.CookedTextures.{name}")
            ?? throw new InvalidOperationException($"No embedded fixture {name}.");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    /// <summary>The texture that <paramref name="read"/> holds. A fixture always reads.</summary>
    internal static TextureData Read(Result<TextureData, string> read) =>
        read.Ok ?? throw new InvalidOperationException($"A fixture does not read: {read.Problem}");

    /// <summary>The three maps of <paramref name="fixture"/>, from the cooked DDS files or from the source PNGs.</summary>
    private static (TextureData BaseColor, TextureData MetallicRoughness, TextureData Normal) Maps(
        string fixture,
        bool cooked
    ) =>
        cooked
            ? (
                Read(CookedTexture.FromDds(Fixture($"{fixture}-base.dds"), MapRole.BaseColor)),
                Read(CookedTexture.FromDds(Fixture($"{fixture}-mr.dds"), MapRole.MetallicRoughness)),
                Read(CookedTexture.FromDds(Fixture($"{fixture}-normal.dds"), MapRole.Normal))
            )
            : (
                Read(CookedTexture.FromImage(Fixture($"{fixture}-base.png"), MapRole.BaseColor)),
                Read(CookedTexture.FromImage(Fixture($"{fixture}-mr.png"), MapRole.MetallicRoughness)),
                Read(CookedTexture.FromImage(Fixture($"{fixture}-normal.png"), MapRole.Normal))
            );

    /// <summary>
    /// A square of the cart's material that faces the camera from <paramref name="distance"/> m, under a sun that grazes
    /// it from the upper left, so the normal map shows. The square is <paramref name="distance"/> / 1.2 m wide, so it
    /// covers the same pixels at every distance, and the map repeats 4 times per meter, so a farther square samples
    /// lower levels.
    /// </summary>
    private static Capture Square(string fixture, bool cooked, float distance, string name)
    {
        VulkanRenderer renderer = Gpu.Headless(width: Width, height: Height);
        try
        {
            (TextureData baseColor, TextureData metallicRoughness, TextureData normal) = Maps(
                fixture: fixture,
                cooked: cooked
            );
            MaterialId material = renderer.CreateMaterial(
                new(
                    BaseColor: Vector4.One,
                    Roughness: 1,
                    BaseColorMap: renderer.CreateTexture(baseColor),
                    NormalMap: renderer.CreateTexture(normal),
                    MetallicRoughnessMap: renderer.CreateTexture(metallicRoughness),
                    Model: new StandardShading(Metallic: 1)
                )
            );
            MeshData plane = Primitives.Plane(0.5f);
            float width = distance / 1.2f;
            foreach (ref Vertex vertex in plane.Vertices.AsSpan())
                vertex.TexCoord *= 4 * width;
            RenderSnapshot snapshot = Gpu.Snapshot(Vector3.Normalize(new(-1, 1, 0.6f)));
            snapshot.Instances.Add(
                Gpu.Instance(
                    mesh: renderer.CreateMesh(plane),
                    material: material,
                    position: new(0, 0, -distance),
                    scale: new(width),
                    rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2),
                    chainDepth: TestChains.CamerasFrame
                )
            );
            return Gpu.RenderAndCapture(renderer: renderer, snapshot: snapshot, name: name);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    [Theory]
    [InlineData("cart", 1.2f)]
    [InlineData("cart", 12f)]
    [InlineData("cart-odd", 1.2f)]
    [InlineData("cart-odd", 12f)]
    public void AMaterialFromItsCookedMapsDrawsTheImageOfItsSourceMaps(string fixture, float distance)
    {
        Capture source = Square(
            fixture: fixture,
            cooked: false,
            distance: distance,
            name: $"block-compressed-source-{fixture}-{distance}"
        );
        Capture cooked = Square(
            fixture: fixture,
            cooked: true,
            distance: distance,
            name: $"block-compressed-cooked-{fixture}-{distance}"
        );

        FlipMap flip = Flip.Compare(source, cooked);
        TestContext.Current.TestOutputHelper!.WriteLine(
            $"{fixture} at {distance} m: FLIP mean {flip.Mean:F4}, {flip.CountAbove(ReferenceImages.DefaultTolerance)} pixels above {ReferenceImages.DefaultTolerance}"
        );
        // Measured on RADV (2026-12-14): a mean of 0.0021 near and 0.0035 far, and no pixel above the tolerance. With
        // only level 0 of each cooked map, far gave 0.0073 and 5 such pixels, and near 14. A base color read as
        // linear gave 0.17 and 39,194.
        flip.Mean.Should().BeLessThan(0.006f, "BC7 and BC5 keep the maps within the encoders' small errors");
        flip.CountAbove(ReferenceImages.DefaultTolerance)
            .Should()
            .BeLessThan(3, "no part of the square shows another level or another color space");
    }
}
