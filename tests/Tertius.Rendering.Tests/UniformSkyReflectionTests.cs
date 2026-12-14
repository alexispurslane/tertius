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
    [InlineData(0.05f, 97, 0)]
    [InlineData(0.05f, 128, 0)]
    [InlineData(0.05f, 204, 0)]
    [InlineData(1f, 64, 0)]
    [InlineData(1f, 97, 0)]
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
    /// Under a uniform sky of 1, a white non-metal wall that stands on a white non-metal floor of roughness
    /// <paramref name="roughness255"/>/255, and a low box on that floor, read within <see cref="SkyShare"/> of the
    /// shading model's closed form in every band near the corner and near the box's top edge. Under a uniform sky every
    /// white surface sends about the sky's light, so the closed form is the exact answer there too. A probe knows the
    /// light only above its own plane, so a pixel on another plane, as the wall's foot beside the floor's probes, must
    /// not read the probe's cells below that plane as dark (#292). When it did, the wall read 0.855 of main's light just
    /// above the floor, and the box's top 0.726 of it just behind the edge.
    /// </summary>
    [Theory]
    [InlineData(128)]
    [InlineData(255)]
    public void AWhiteNonMetalCornerAndEdgeUnderAUniformSkyReadTheShadingModelsLight(int roughness255)
    {
        var material = new MaterialDesc(
            BaseColor: Vector4.One,
            Roughness: roughness255 / 255f,
            Model: new StandardShading(Metallic: 0)
        );
        float[] probes = CornerUnderAUniformSky(material: material, probes: true);
        float[] model = CornerUnderAUniformSky(material: material, probes: false);
        int corner = PixelOf(CornerPoint).Y;
        int left = PixelOf(CornerPoint + new Vector3(-1.5f, 0, 0)).X,
            right = PixelOf(CornerPoint + new Vector3(1.5f, 0, 0)).X;
        (int edgeLeft, int edge) = PixelOf(EdgePoint + new Vector3(-0.3f, 0, 0));
        int edgeRight = PixelOf(EdgePoint + new Vector3(0.3f, 0, 0)).X;
        var shares = new List<float>();
        void Band(string place, int top, int bottom, int x0, int x1)
        {
            float share =
                AreaMean(rgba: probes, top: top, bottom: bottom, x0: x0, x1: x1)
                / AreaMean(rgba: model, top: top, bottom: bottom, x0: x0, x1: x1);
            shares.Add(share);
            output.WriteLine(
                $"roughness {roughness255 / 255f:F2}, {place}, rows {top}-{bottom - 1}: {share:F4} of the closed form"
            );
        }
        for (int top = corner - CornerRows; top < corner; top += CornerBand)
            Band(place: "wall", top: top, bottom: top + CornerBand, x0: left, x1: right);
        for (int top = corner; top < corner + CornerRows; top += CornerBand)
            Band(place: "floor", top: top, bottom: top + CornerBand, x0: left, x1: right);
        for (int top = edge - EdgeRows; top < edge + EdgeRows; top += EdgeBand)
            Band(place: "box", top: top, bottom: top + EdgeBand, x0: edgeLeft, x1: edgeRight);
        shares
            .Should()
            .OnlyContain(
                s => s >= 1 - SkyShare && s <= 1 + SkyShare,
                "a probe's cells below its own plane are unknown to a pixel on another plane, not dark"
            );
    }

    /// <summary>
    /// Under a uniform sky of 1, a white non-metal wall of roughness 1 stands on a black floor that sends no light. The
    /// floor runs 14 m out from the wall, so the wall sees the sky in its upper half and the black floor in its lower
    /// half at every height up to <see cref="WallReferenceHeight"/>, and its foot reads within <see cref="SkyShare"/> of
    /// its light at that height. A probe on the floor knows only the sky above the floor, so a pixel at the wall's foot
    /// takes the light below the floor's plane from the wall's probes, whose rays meet the floor (THE KNOWN SHARE in
    /// screen_probe.glsl). Had that pixel taken the floor probes' light below their plane to be like their light above
    /// it, the foot would read up to a third more (#292).
    /// </summary>
    [Fact]
    public void AWhiteWallOnABlackFloorReadsAtItsFootTheLightThatItReadsAboveIt()
    {
        var wall = new MaterialDesc(BaseColor: Vector4.One, Roughness: 1, Model: new StandardShading(Metallic: 0));
        var black = new MaterialDesc(
            BaseColor: Vector4.UnitW,
            Roughness: 1,
            Reflectance: 0,
            Model: new StandardShading(Metallic: 0)
        );
        float[] rgba = CornerUnderAUniformSky(material: wall, probes: true, floor: black);
        int corner = PixelOf(CornerPoint).Y;
        int left = PixelOf(CornerPoint + new Vector3(-1.5f, 0, 0)).X,
            right = PixelOf(CornerPoint + new Vector3(1.5f, 0, 0)).X;
        int reference = PixelOf(CornerPoint + new Vector3(0, WallReferenceHeight, 0)).Y;
        int foot = PixelOf(CornerPoint + new Vector3(0, WallFootHeight, 0)).Y;
        float above = AreaMean(rgba: rgba, top: reference - 4, bottom: reference + 4, x0: left, x1: right);
        var shares = new List<float>();
        for (int top = foot; top + 4 <= corner; top += 4)
        {
            float share = AreaMean(rgba: rgba, top: top, bottom: top + 4, x0: left, x1: right) / above;
            shares.Add(share);
            output.WriteLine(
                $"wall on a black floor, rows {top}-{top + 3}: {share:F4} of its light at row {reference}"
            );
        }
        shares
            .Should()
            .OnlyContain(
                s => s >= 1 - SkyShare && s <= 1 + SkyShare,
                "below the floor's plane a floor probe sees the black floor, not more sky"
            );
    }

    /// <summary>
    /// Under a uniform sky of 1, a white non-metal box of roughness 1 stands on a black floor that sends no light. Its
    /// top sees only the sky, so within two probe tiles behind its front edge the top reads within
    /// <see cref="SkyShare"/> of the shading model's closed form. Its front face sees the sky above and the black floor
    /// below, as the face of a tall pillar does at the same height, so within two probe tiles below the edge the face
    /// reads within <see cref="SkyShare"/> of the pillar's face. A front-face probe does not know the sky past the edge
    /// above the top, and a top probe does not know the black floor below the face, so each pixel takes those
    /// directions from the probes on its own plane, which outweigh the others (KnownSharePower in
    /// screen_probe_integrate.comp, #292). Counted by its known share alone, a top probe took the floor below the face
    /// to hold sky, and the face read 1.148 times the pillar's just below the edge.
    /// </summary>
    [Fact]
    public void AWhiteBoxOnABlackFloorReadsAtItsTopEdgeTheLightOfFacesWithoutAnEdge()
    {
        float boxHeight = EdgePoint.Y - FloorHeight;
        float[] box = BoxOnAFloor(height: boxHeight, probes: true);
        float[] model = BoxOnAFloor(height: boxHeight, probes: false);
        float[] pillar = BoxOnAFloor(height: PillarHeight, probes: true);
        (int x0, int edge) = PixelOf(EdgePoint + new Vector3(-0.3f, 0, 0));
        int x1 = PixelOf(EdgePoint + new Vector3(0.3f, 0, 0)).X;
        int back = PixelOf(EdgePoint + new Vector3(0, 0, -1)).Y;
        int reach = 2 * (int)ProbeTile;
        var shares = new List<float>();
        void Band(string place, float[] reference, int top)
        {
            float share =
                AreaMean(rgba: box, top: top, bottom: top + EdgeBand, x0: x0, x1: x1)
                / AreaMean(rgba: reference, top: top, bottom: top + EdgeBand, x0: x0, x1: x1);
            shares.Add(share);
            output.WriteLine($"box on a black floor, {place}, rows {top}-{top + EdgeBand - 1}: {share:F4}");
        }
        for (int top = edge - EdgeBand; top > back + 1 && top >= edge - reach; top -= EdgeBand)
            Band(place: "top against the closed form", reference: model, top: top);
        for (int top = edge + 1; top + EdgeBand <= edge + 1 + reach; top += EdgeBand)
            Band(place: "front face against the pillar's face", reference: pillar, top: top);
        shares
            .Should()
            .OnlyContain(
                s => s >= 1 - SkyShare && s <= 1 + SkyShare,
                "behind a probe's plane the probe's own surface does not extend"
            );
    }

    /// <summary>
    /// Under a uniform sky of 1, the face of a white non-metal pillar of roughness 1 that stands on a white floor reads
    /// within <see cref="SkyShare"/> of the shading model's closed form, from the box's height of
    /// <see cref="EdgePoint"/> down to the frame's bottom. The frame shows no floor in front of the pillar, so no
    /// probe's ray but those of the face's own probes meets the face. Those probes read the cache at their own point,
    /// which makes and keeps the cache's cell of the face (THE OWN CELL in screen_probe_trace.comp). Without that read,
    /// the face had no cell, the cache's rays from the floor read no bounce from it, and the face read 0.93 of the
    /// closed form, against 0.995 on main (#292).
    /// </summary>
    [Fact]
    public void AWhitePillarOnAWhiteFloorReadsTheShadingModelsLightOnItsFace()
    {
        var white = new MaterialDesc(BaseColor: Vector4.One, Roughness: 1, Model: new StandardShading(Metallic: 0));
        float[] probes = BoxOnAFloor(height: PillarHeight, probes: true, floor: white);
        float[] model = BoxOnAFloor(height: PillarHeight, probes: false, floor: white);
        (int x0, int top) = PixelOf(EdgePoint + new Vector3(-0.3f, 0, 0));
        int x1 = PixelOf(EdgePoint + new Vector3(0.3f, 0, 0)).X;
        var shares = new List<float>();
        for (; top + CornerBand <= Height; top += CornerBand)
        {
            float share =
                AreaMean(rgba: probes, top: top, bottom: top + CornerBand, x0: x0, x1: x1)
                / AreaMean(rgba: model, top: top, bottom: top + CornerBand, x0: x0, x1: x1);
            shares.Add(share);
            output.WriteLine(
                $"pillar on a white floor, rows {top}-{top + CornerBand - 1}: {share:F4} of the closed form"
            );
        }
        shares
            .Should()
            .OnlyContain(
                s => s >= 1 - SkyShare && s <= 1 + SkyShare,
                "the face's probes keep the cache's cell of the face, whose bounce lights the floor before it"
            );
    }

    /// <summary>
    /// The height in m of the pillar of <see cref="AWhiteBoxOnABlackFloorReadsAtItsTopEdgeTheLightOfFacesWithoutAnEdge"/>,
    /// whose top lies above the eye, far from the rows read.
    /// </summary>
    private const float PillarHeight = 3;

    /// <summary>The render pixels on a side of a screen probe's tile.</summary>
    private const uint ProbeTile = 16;

    /// <summary>
    /// The height in m of the wall's band of <see cref="AWhiteWallOnABlackFloorReadsAtItsFootTheLightThatItReadsAboveIt"/>
    /// that the foot reads against, and the top of the foot. From 0.4 m up the floor's far edge, 14 m out, lies 1.6°
    /// below the horizon, so the sky below the horizon adds about 1.8% there.
    /// </summary>
    private const float WallReferenceHeight = 0.4f,
        WallFootHeight = 0.25f;

    /// <summary>The middle of the wall's foot: the wall's face stands at z = −4 on the floor.</summary>
    private static readonly Vector3 CornerPoint = new(-2, FloorHeight, -4);

    /// <summary>The middle of the low box's top front edge, 0.5 m above the floor.</summary>
    private static readonly Vector3 EdgePoint = new(1.5f, FloorHeight + 0.5f, -2.5f);

    /// <summary>The rows read on each side of the corner's line, in bands of <see cref="CornerBand"/> rows.</summary>
    private const int CornerRows = 48,
        CornerBand = 8;

    /// <summary>The rows read on each side of the box's edge, in bands of <see cref="EdgeBand"/> rows.</summary>
    private const int EdgeRows = 12,
        EdgeBand = 4;

    /// <summary>
    /// The floor of <see cref="FloorUnderAUniformSky"/> with a wall 20 m wide, 4 m tall and 0.2 m thick whose face
    /// stands at <see cref="CornerPoint"/>, and a box of 1 m by 0.5 m by 1 m whose top front edge runs through
    /// <see cref="EdgePoint"/>, all of <paramref name="material"/> except the floor, of <paramref name="floor"/> where
    /// given, seen by a level eye.
    /// </summary>
    private static float[] CornerUnderAUniformSky(MaterialDesc material, bool probes, MaterialDesc? floor = null) =>
        UnderAUniformSky(
            probes: probes,
            build: (renderer, scene) =>
            {
                scene.Instances.Add(Floor(renderer, floor ?? material));
                MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
                MaterialId white = renderer.CreateMaterial(material with { NormalMap = FlatNormalMap(renderer) });
                scene.Instances.Add(
                    Block(
                        box: box,
                        material: white,
                        center: new(0, FloorHeight + 2, CornerPoint.Z - 0.1f),
                        size: new(20, 4, 0.2f)
                    )
                );
                scene.Instances.Add(
                    Block(
                        box: box,
                        material: white,
                        center: new(EdgePoint.X, FloorHeight + 0.25f, EdgePoint.Z - 0.5f),
                        size: new(1, 0.5f, 1)
                    )
                );
            }
        );

    /// <summary>A black floor of roughness 1 and no reflectance.</summary>
    private static readonly MaterialDesc BlackFloor = new(
        BaseColor: Vector4.UnitW,
        Roughness: 1,
        Reflectance: 0,
        Model: new StandardShading(Metallic: 0)
    );

    /// <summary>
    /// A white non-metal box of roughness 1, 1 m wide and deep and <paramref name="height"/> m tall, whose front face
    /// stands under <see cref="EdgePoint"/>, on a floor of <paramref name="floor"/>, black where not given, seen by a
    /// level eye.
    /// </summary>
    private static float[] BoxOnAFloor(float height, bool probes, MaterialDesc? floor = null) =>
        UnderAUniformSky(
            probes: probes,
            build: (renderer, scene) =>
            {
                scene.Instances.Add(Floor(renderer, floor ?? BlackFloor));
                MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
                MaterialId white = renderer.CreateMaterial(
                    new MaterialDesc(BaseColor: Vector4.One, Roughness: 1, NormalMap: FlatNormalMap(renderer))
                );
                scene.Instances.Add(
                    Block(
                        box: box,
                        material: white,
                        center: new(EdgePoint.X, FloorHeight + height / 2, EdgePoint.Z - 0.5f),
                        size: new(1, height, 1)
                    )
                );
            }
        );

    /// <summary>
    /// The scene that <paramref name="build"/> adds under a uniform sky of 1, settled and read, with the screen probes
    /// where <paramref name="probes"/> holds and with the shading model's sky light alone where it does not.
    /// </summary>
    private static float[] UnderAUniformSky(bool probes, Action<VulkanRenderer, RenderSnapshot> build)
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
            RenderSnapshot scene = Gray(1);
            build(renderer, scene);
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

    private static float AreaMean(float[] rgba, int top, int bottom, int x0, int x1)
    {
        float sum = 0;
        for (int y = top; y < bottom; y++)
        for (int x = x0; x < x1; x++)
            sum += At(rgba, (x, y)).Y;
        return sum / ((bottom - top) * (x1 - x0));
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
            new(
                Width: 1,
                Height: 1,
                Texels: [128, Code(MathF.Sin(angle)), Code(MathF.Cos(angle)), 255],
                Format: TextureFormat.Rgba8Unorm
            )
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
