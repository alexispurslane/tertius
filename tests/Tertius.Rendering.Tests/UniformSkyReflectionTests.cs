using System.Numerics;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// A white metal floor under a uniform sky (#286): every direction brings the sky's light, so a metal whose compensated
/// albedo is 1 reflects exactly the sky's light at every view angle, at every roughness. The eye stands pitched 15°
/// down, and the floor's rows from just below the horizon to the bottom are read in bands of <see cref="BandRows"/>.
/// The probes serve the floor's reflection from roughness 0.25 up. Two sky levels, one far below the display level of 1
/// at which the probes' sparkle weight takes light and one at it, check that neither the cells' directions nor their
/// weights lose light under a sky with an exact answer.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class UniformSkyReflectionTests(ITestOutputHelper output)
{
    /// <summary>
    /// The floor's first row, just below the horizon of the eye pitched 15° down, and the rows of one band.
    /// </summary>
    private const int FirstRow = 110,
        BandRows = 20;

    /// <summary>The frames before the read: the probes' histories and cache settle.</summary>
    private const int SettlingFrames = 64;

    /// <summary>
    /// The most that any band's light may differ from the sky's, as a share of the sky's: #286's acceptance. The level
    /// floor's worst band, just below the horizon at roughness 0.25, read 0.972 of a sky of 1 and 0.985 of a sky of
    /// 0.05 on aleph at #286, and the floor turned by 20° read 0.896 of a sky of 1: the sparkle weight read a merged
    /// block's cell, which held 4 times the block's light, as a sparkle (#298). With #298, the level floor's worst band
    /// read 0.983, at roughness 0.5, and the turned floor's 0.976, at roughness 0.25, both under a sky of 1. Since #292
    /// the probes trace no ray below their surface, and the worst band of either floor reads 0.983, at roughness 0.25
    /// under a sky of 0.05. Images repeat only on the same computer, so another GPU can read these bands a little
    /// differently.
    /// </summary>
    private const float SkyShare = 0.03f;

    /// <summary>
    /// Under a uniform sky of <paramref name="sky"/>, a white metal floor of roughness
    /// <paramref name="roughness255"/>/255 reflects the sky's light within <see cref="SkyShare"/> in every band of
    /// rows. With <paramref name="rollDegrees"/>, the floor and the eye turn together about the eye's forward axis, so
    /// that the image stays the same but the floor's plane cuts the probes' cells, whose map lies in world axes, at a
    /// slant. Level, the plane runs along the cells' edges, and every cell lies wholly above or below it.
    /// </summary>
    [Theory]
    [InlineData(0.05f, 64, 0)]
    [InlineData(0.05f, 128, 0)]
    [InlineData(0.05f, 204, 0)]
    [InlineData(1f, 64, 0)]
    [InlineData(1f, 128, 0)]
    [InlineData(1f, 204, 0)]
    [InlineData(0.05f, 64, 20)]
    [InlineData(0.05f, 128, 20)]
    [InlineData(0.05f, 204, 20)]
    [InlineData(1f, 64, 20)]
    [InlineData(1f, 128, 20)]
    [InlineData(1f, 204, 20)]
    public void AWhiteMetalFloorUnderAUniformSkyReflectsTheSkysLightInEveryBand(
        float sky,
        int roughness255,
        int rollDegrees
    ) =>
        BandsOfTheSky(sky: sky, roughness255: roughness255, rollDegrees: rollDegrees)
            .Should()
            .OnlyContain(
                s => s >= 1 - SkyShare && s <= 1 + SkyShare,
                "a white metal reflects a uniform sky's own light in every direction"
            );

    /// <summary>
    /// The share of the sky's light in each band of the floor of
    /// <see cref="AWhiteMetalFloorUnderAUniformSkyReflectsTheSkysLightInEveryBand"/>.
    /// </summary>
    private List<float> BandsOfTheSky(float sky, int roughness255, int rollDegrees)
    {
        float[] rgba = FloorUnderAUniformSky(sky: sky, material: Mirror(roughness255 / 255f), rollDegrees: rollDegrees);
        var shares = new List<float>();
        for (int top = FirstRow; top + BandRows <= Height; top += BandRows)
        {
            float share = BandMean(rgba, top) / sky;
            shares.Add(share);
            output.WriteLine(
                $"sky {sky}, roughness {roughness255 / 255f:F2}, roll {rollDegrees}°, rows {top}-{top + BandRows - 1}: "
                    + $"{share:F4} of the sky"
            );
        }
        return shares;
    }

    /// <summary>
    /// Under a uniform sky of <paramref name="sky"/>, a white non-metal floor of roughness
    /// <paramref name="roughness255"/>/255 reads, in every band of rows, within <see cref="SkyShare"/> of the same floor
    /// that the shading model's closed form lights, with the screen tracer and its probes off. The floor hides nothing of
    /// the sky from itself, so the closed form, which takes every direction as open, is the exact answer. The probes'
    /// rays below the floor's plane meet the floor itself, and their light must not enter the reflection (#292).
    /// Main e9613f551 reads 1.084 of the closed form just below the horizon at roughness 0.25, and #292's fix 0.999.
    /// </summary>
    [Theory]
    [InlineData(0.05f, 64)]
    [InlineData(0.05f, 128)]
    [InlineData(1f, 64)]
    [InlineData(1f, 128)]
    public void AWhiteNonMetalFloorUnderAUniformSkyReadsTheShadingModelsLightInEveryBand(float sky, int roughness255)
    {
        var material = new MaterialDesc(
            BaseColor: Vector4.One,
            Roughness: roughness255 / 255f,
            Model: new StandardShading(Metallic: 0)
        );
        float[] probes = FloorUnderAUniformSky(sky: sky, material: material, rollDegrees: 0);
        float[] model = FloorUnderAUniformSky(sky: sky, material: material, rollDegrees: 0, probes: false);
        var shares = new List<float>();
        for (int top = FirstRow; top + BandRows <= Height; top += BandRows)
        {
            float share = BandMean(probes, top) / BandMean(model, top);
            shares.Add(share);
            output.WriteLine(
                $"non-metal, sky {sky}, roughness {roughness255 / 255f:F2}, rows {top}-{top + BandRows - 1}: "
                    + $"{share:F4} of the closed form"
            );
        }
        shares
            .Should()
            .OnlyContain(
                s => s >= 1 - SkyShare && s <= 1 + SkyShare,
                "a floor under a uniform sky sees only the sky above its plane"
            );
    }

    /// <summary>
    /// The most that a band of the floor with <see cref="LeaningNormalMap"/> may read above the same band with a flat
    /// map, as a share of the flat one's. Main d702b4210 reads at most 0.050 above, and the division by the share above
    /// the plane, with the least share of 0.5, at most 0.196 above (rows 190 to 209 at roughness 0.25). With a least
    /// share of 0.05, the band below the horizon read 4.71 against 1.49, 2.17 above. #298's fix read 0.369 above (rows
    /// 170 to 189 at roughness 0.25), because the cells below the plane held the floor's own light. #292's fix, whose
    /// probes trace no ray below their surface, reads 0.129 above (rows 190 to 209 at roughness 0.25).
    /// </summary>
    private const float LeaningExcess = 0.20f;

    /// <summary>
    /// A white non-metal floor of roughness <paramref name="roughness255"/>/255 under a uniform sky of 1, whose normal
    /// map leans its shading normal <see cref="TiltDegrees"/>° away from the eye, reads in no band more than
    /// <see cref="LeaningExcess"/> above the same floor with a flat map. The lean sends the reflection's dominant
    /// direction below the floor's plane in the rows that the eye sees at under twice that angle, where the probes'
    /// cells hold no light below the plane (#292). The reflection's division by the share above the plane lifts that light
    /// at most 2 times.
    /// </summary>
    [Theory]
    [InlineData(64)]
    [InlineData(128)]
    public void ANonMetalFloorWithALeaningNormalMapReadsLittleBrighterThanAFlatOne(int roughness255)
    {
        var material = new MaterialDesc(
            BaseColor: Vector4.One,
            Roughness: roughness255 / 255f,
            Model: new StandardShading(Metallic: 0)
        );
        float[] flat = FloorUnderAUniformSky(sky: 1, material: material, rollDegrees: 0);
        float[] leaning = FloorUnderAUniformSky(
            sky: 1,
            material: material,
            rollDegrees: 0,
            normalMap: LeaningNormalMap
        );
        var excesses = new List<float>();
        for (int top = FirstRow; top + BandRows <= Height; top += BandRows)
        {
            float excess = BandMean(leaning, top) / BandMean(flat, top) - 1;
            excesses.Add(excess);
            output.WriteLine(
                $"roughness {roughness255 / 255f:F2}, rows {top}-{top + BandRows - 1}: flat {BandMean(flat, top):F4}, "
                    + $"leaning {BandMean(leaning, top):F4}"
            );
        }
        excesses
            .Should()
            .OnlyContain(e => e <= LeaningExcess, "the reflection's division lifts the light at most 2 times");
    }

    /// <summary>
    /// The angle, in degrees, by which <see cref="LeaningNormalMap"/> leans the floor's normal away from the eye.
    /// </summary>
    private const float TiltDegrees = 10;

    /// <summary>
    /// A normal map of one texel whose normal leans <see cref="TiltDegrees"/>° along the floor's bitangent, −Z, away
    /// from the eye: (0, sin, cos) in tangent space, coded as 8 bits.
    /// </summary>
    private static TextureId LeaningNormalMap(VulkanRenderer renderer)
    {
        float angle = TiltDegrees * MathF.PI / 180;
        static byte Code(float v) => (byte)MathF.Round((v + 1) / 2 * 255);
        return renderer.CreateTexture(
            new(Width: 1, Height: 1, Rgba: [128, Code(MathF.Sin(angle)), Code(MathF.Cos(angle)), 255], Srgb: false)
        );
    }

    private static float[] FloorUnderAUniformSky(
        float sky,
        MaterialDesc material,
        int rollDegrees,
        Func<VulkanRenderer, TextureId>? normalMap = null,
        bool probes = true
    )
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: probes ? ScreenTrace.Default : new NoScreenTrace(),
            screenProbes: probes,
            upscaling: new NoUpscaling()
        );
        try
        {
            RenderSnapshot scene = Gray(sky);
            var roll = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, rollDegrees * MathF.PI / 180);
            scene.Camera.Rotation = Quaternion.Concatenate(Gpu.PitchDown(15 * MathF.PI / 180), roll);
            scene.Camera.PreviousRotation = scene.Camera.Rotation;
            scene.Instances.Add(
                TurnedFloor(
                    renderer: renderer,
                    material: material,
                    turn: roll,
                    normalMap: normalMap?.Invoke(renderer) ?? FlatNormalMap(renderer)
                )
            );
            for (int frame = 0; frame < SettlingFrames; frame++)
            {
                scene.Time += FrameHistoryTesting.FilmStep;
                renderer.Render(scene, 1f);
            }
            return renderer.ReadHdr();
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    private static float BandMean(float[] rgba, int top)
    {
        float sum = 0;
        for (int y = top; y < top + BandRows; y++)
        for (int x = 0; x < Width; x++)
            sum += At(rgba, (x, y)).Y;
        return sum / (BandRows * Width);
    }
}
