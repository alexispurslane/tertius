using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// Contact occlusion at a concave junction that the screen probes see (#308): a long side wall that meets the floor,
/// seen at a grazing angle along the wall, as the orbit cabin's wall meets its floor under the large side window.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ContactOcclusionJunctionRenderTests
{
    private const int Width = 640;
    private const int Height = 360;

    /// <summary>The top of the floor, in m along y.</summary>
    private const float FloorTop = -1.5f;

    /// <summary>The wall's face toward the eye, in m along x: the wall runs along z at the right of the view.</summary>
    private const float WallFace = 1.5f;

    /// <summary>The end wall's face toward the eye, in m along z, where it meets the side wall in a corner.</summary>
    private const float EndFace = -4.5f;

    /// <summary>The eye, turned down by 12° and right by 20°, so the junction crosses the view's lower right.</summary>
    private static readonly Quaternion Look =
        Quaternion.CreateFromAxisAngle(Vector3.UnitY, -20 * MathF.PI / 180) * Gpu.PitchDown(12 * MathF.PI / 180);

    /// <summary>The frames that the probes' histories and the contact occlusion's history settle over.</summary>
    private const int SettlingFrames = 90;

    /// <summary>The frames after the settling frames over which a still view's change per frame is measured.</summary>
    private const int ChangeFrames = 16;

    private static readonly Vector4 White = Vector4.One;
    private static readonly Vector4 Gray = new(new Vector3(0.3f), 1);
    private static readonly Vector4 Red = new(new Vector3(0.8f, 0.1f, 0.1f), 1);
    private static readonly Vector4 Blue = new(new Vector3(0.1f, 0.1f, 0.8f), 1);

    /// <summary>The base colors of the floor, the side wall and, where it stands, the end wall.</summary>
    private sealed record Colors(Vector4 Floor, Vector4 Wall, Vector4? EndWall = null);

    /// <summary>
    /// What a settled run shows: the HDR image, the light that leaves each pixel toward a ray (the screen tracer's hit
    /// light) and the mean change of each pixel's light from one frame to the next, summed over its three colors.
    /// </summary>
    private sealed record Run(float[] Hdr, float[] HitLight, float[] Change);

    private static VulkanRenderer Renderer(bool contactOcclusion) =>
        Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenTrace: ScreenTrace.Default,
            screenProbes: true,
            contactOcclusion: contactOcclusion
        );

    private static RenderInstance Slab(MeshId box, MaterialId material, Vector3 min, Vector3 max, uint entity) =>
        Gpu.Instance(
            mesh: box,
            material: material,
            position: (min + max) / 2,
            scale: max - min,
            chainDepth: TestChains.CamerasFrame,
            entity: entity
        );

    private static MaterialId Matte(VulkanRenderer renderer, Vector4 color) =>
        renderer.CreateMaterial(new(BaseColor: color, Roughness: 1, Reflectance: 0));

    /// <summary>
    /// The junction scene: a floor, a wall 3 m tall along z whose face lies at x = <see cref="WallFace"/>, where asked
    /// an end wall whose face lies at z = <see cref="EndFace"/>, and an emitter 6 m by 12 m that faces down 2.8 m above
    /// the floor, outside the view, whose light the probes carry.
    /// </summary>
    private static RenderSnapshot Junction(VulkanRenderer renderer, Colors colors)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MeshId plane = renderer.CreateMesh(Primitives.Plane(0.5f));
        MaterialId glow = renderer.CreateMaterial(
            new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(4, 4, 4))
        );
        RenderSnapshot scene = Gpu.DarkSnapshot();
        scene.Lights.Clear();
        scene.Instances.Add(
            Slab(
                box: box,
                material: Matte(renderer, colors.Floor),
                min: new(-10, FloorTop - 0.2f, -30),
                max: new(10, FloorTop, 4),
                entity: 1
            )
        );
        scene.Instances.Add(
            Slab(
                box: box,
                material: Matte(renderer, colors.Wall),
                min: new(WallFace, FloorTop, -30),
                max: new(WallFace + 0.2f, FloorTop + 3, 4),
                entity: 2
            )
        );
        if (colors.EndWall is { } endColor)
            scene.Instances.Add(
                Slab(
                    box: box,
                    material: Matte(renderer, endColor),
                    min: new(-10, FloorTop, EndFace - 0.2f),
                    max: new(WallFace, FloorTop + 3, EndFace),
                    entity: 4
                )
            );
        scene.Instances.Add(
            Gpu.Instance(
                mesh: plane,
                material: glow,
                position: new(-1.5f, FloorTop + 2.8f, -8),
                scale: new(6, 1, 12),
                chainDepth: TestChains.CamerasFrame,
                rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI),
                entity: 3
            )
        );
        scene.Camera.Rotation = Look;
        scene.Camera.PreviousRotation = Look;
        return scene;
    }

    /// <summary>
    /// The images after the settling frames, with or without contact occlusion, and the mean change of each pixel's
    /// light, summed over its three colors, over the <see cref="ChangeFrames"/> frames after them.
    /// </summary>
    private static Run Settled(Colors colors, bool contactOcclusion)
    {
        VulkanRenderer renderer = Renderer(contactOcclusion);
        try
        {
            RenderSnapshot scene = Junction(renderer, colors);
            for (int frame = 0; frame < SettlingFrames; frame++)
            {
                scene.Time += 1.0 / 60;
                renderer.Render(scene, 1f);
            }
            float[] hdr = renderer.ReadHdr();
            float[] hitLight = renderer.ReadImage(renderer.ScreenTraceImages.HitLight);
            float[] change = new float[Width * Height];
            float[] last = hdr;
            for (int frame = 0; frame < ChangeFrames; frame++)
            {
                scene.Time += 1.0 / 60;
                renderer.Render(scene, 1f);
                float[] next = renderer.ReadHdr();
                for (int i = 0; i < change.Length; i++)
                    for (int channel = 0; channel < 3; channel++)
                        change[i] += MathF.Abs(next[4 * i + channel] - last[4 * i + channel]) / ChangeFrames;
                last = next;
            }
            return new(hdr, hitLight, change);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The least share of its light that a junction pixel keeps under contact occlusion, in each color.
    /// </summary>
    private const float LeastKeptShare = 0.92f;

    /// <summary>The rows above and below the junction's projected pixel that the dark foot of #308 covered.</summary>
    private const int FootRows = 4;

    /// <summary>
    /// The junction's pixels: the floor-wall edge at x = <see cref="WallFace"/>, y = <see cref="FloorTop"/>, from
    /// 1.5 m to 4 m ahead of the eye along −z, every 0.25 m, and the <see cref="FootRows"/> rows above and below each:
    /// the part that crosses the view's lower right before the end wall's corner.
    /// </summary>
    private static IEnumerable<(int X, int Y)> JunctionPixels()
    {
        for (float ahead = 1.5f; ahead <= 4; ahead += 0.25f)
        {
            Vector2 pixel = Gpu.Project(
                point: new(WallFace, FloorTop, -ahead),
                cameraRotation: Look,
                width: Width,
                height: Height
            );
            for (int y = (int)pixel.Y - FootRows; y <= (int)pixel.Y + FootRows; y++)
                yield return ((int)pixel.X, y);
        }
    }

    private static float Luminance(float[] image, int pixel) =>
        0.2126f * image[4 * pixel] + 0.7152f * image[4 * pixel + 1] + 0.0722f * image[4 * pixel + 2];

    /// <summary>
    /// The screen probes see the wall and the floor from their own points, so their light already leaves out what the
    /// junction blocks. Contact occlusion must take away only what the probes could not see blocked, so at a white
    /// junction, whose blockers give back all of the light that they block, it keeps nearly all of the probes' light
    /// at every pixel, where the path trace draws a clean edge without a dark foot.
    /// </summary>
    [Fact]
    public void JunctionThatTheProbesSeeKeepsItsLight()
    {
        Colors colors = new(Floor: White, Wall: White);
        float[] on = Settled(colors, contactOcclusion: true).Hdr;
        float[] off = Settled(colors, contactOcclusion: false).Hdr;
        List<string> dark = [];
        foreach ((int x, int y) in JunctionPixels())
            for (int channel = 0; channel < 3; channel++)
            {
                int at = 4 * (y * Width + x) + channel;
                if (on[at] < LeastKeptShare * off[at])
                    dark.Add($"({x}, {y}) channel {channel} keeps {on[at] / off[at]:F3}");
            }
        Assert.True(
            dark.Count == 0,
            $"junction pixels below {LeastKeptShare} of the light without contact occlusion: {string.Join(", ", dark)}"
        );
    }

    /// <summary>
    /// At a gray junction and in the green and blue of a red wall's foot, the blockers give back little of the light
    /// that they block, so only the division by the probes' kept share keeps the light that the probes saw blocked. The
    /// mean share of its light that the junction keeps in each color, over the junction's pixels, must lie above
    /// <paramref name="leastMean"/>. Without the division, the gray junction kept 0.73 and the red wall's green and
    /// blue 0.82 on average, and with it 0.85 and 0.86. The probes' kept share counts only blockers within
    /// 0.25 m of the probe's pixel, so these junctions keep less than the white one (#332).
    /// </summary>
    [Theory]
    [InlineData("gray", 0.80f)]
    [InlineData("red wall", 0.845f)]
    public void ADarkOrColoredJunctionKeepsTheLightThatTheProbesSawBlocked(string junction, float leastMean)
    {
        Colors colors = junction == "gray" ? new(Floor: Gray, Wall: Gray) : new(Floor: White, Wall: Red);
        float[] on = Settled(colors, contactOcclusion: true).Hdr;
        float[] off = Settled(colors, contactOcclusion: false).Hdr;
        Vector3 sum = Vector3.Zero;
        int count = 0;
        foreach ((int x, int y) in JunctionPixels())
        {
            int at = 4 * (y * Width + x);
            sum += new Vector3(on[at], on[at + 1], on[at + 2]) / new Vector3(off[at], off[at + 1], off[at + 2]);
            count++;
        }
        Vector3 mean = sum / count;
        TestReport.Write($"{junction} junction, mean kept share per color: {mean}");
        Math.Min(mean.X, Math.Min(mean.Y, mean.Z)).Should().BeGreaterThan(leastMean, "the probes saw the wall");
    }

    /// <summary>
    /// The most that contact occlusion may change the light that leaves a junction pixel toward a ray apart from the
    /// light that the pixel shows, both as shares of their light without contact occlusion.
    /// </summary>
    private const float MostLeavingApart = 0.03f;

    /// <summary>
    /// A reflected surface shows the light that the surface itself shows: the screen tracer's rays read the light that
    /// leaves each pixel (the hit light), which takes the probes' diffuse light as the composite does. So contact
    /// occlusion changes the light that leaves a gray junction toward a ray as it changes the light that the junction
    /// shows, and a mirror does not show the junction brighter than it is.
    /// </summary>
    [Fact]
    public void TheLightThatLeavesAJunctionTowardARayChangesWithContactOcclusionAsTheLightThatItShows()
    {
        Colors colors = new(Floor: Gray, Wall: Gray);
        Run on = Settled(colors, contactOcclusion: true);
        Run off = Settled(colors, contactOcclusion: false);
        List<string> apart = [];
        foreach ((int x, int y) in JunctionPixels())
        {
            int pixel = y * Width + x;
            float shown = Luminance(on.Hdr, pixel) / Luminance(off.Hdr, pixel);
            float leaving = Luminance(on.HitLight, pixel) / Luminance(off.HitLight, pixel);
            if (MathF.Abs(leaving - shown) > MostLeavingApart)
                apart.Add($"({x}, {y}) shows {shown:F3}, leaves {leaving:F3}");
        }
        Assert.True(
            apart.Count == 0,
            $"junction pixels whose leaving light changes apart from their shown light: {string.Join(", ", apart)}"
        );
    }

    /// <summary>
    /// How much more a still corner may change from frame to frame with contact occlusion than without.
    /// </summary>
    private const float MostChangeRatio = 1.25f;

    /// <summary>
    /// The floor in a still corner of the side wall and the end wall: points from 0.05 m to 0.3 m from both walls,
    /// every 0.05 m.
    /// </summary>
    private static IEnumerable<int> CornerPixels()
    {
        for (float x = 0.05f; x <= 0.3f; x += 0.05f)
            for (float z = 0.05f; z <= 0.3f; z += 0.05f)
            {
                Vector2 pixel = Gpu.Project(
                    point: new(WallFace - x, FloorTop, EndFace + z),
                    cameraRotation: Look,
                    width: Width,
                    height: Height
                );
                yield return (int)pixel.Y * Width + (int)pixel.X;
            }
    }

    /// <summary>
    /// Each draw turns contact occlusion's slices by the blue noise, so in a corner of a red and a blue wall one draw's
    /// slices can find the red wall the larger blocker and the next draw's the blue one. The floor there must not
    /// flicker between the two hues: its light changes from frame to frame little more with contact occlusion than
    /// without it.
    /// </summary>
    [Fact]
    public void AStillCornerOfTwoColoredWallsFlickersLittleMoreWithContactOcclusionThanWithout()
    {
        Colors colors = new(Floor: White, Wall: Red, EndWall: Blue);
        Run on = Settled(colors, contactOcclusion: true);
        Run off = Settled(colors, contactOcclusion: false);
        float changeOn = 0,
            changeOff = 0,
            lightOff = 0;
        foreach (int pixel in CornerPixels())
        {
            changeOn += on.Change[pixel];
            changeOff += off.Change[pixel];
            lightOff += off.Hdr[4 * pixel] + off.Hdr[4 * pixel + 1] + off.Hdr[4 * pixel + 2];
        }
        TestReport.Write(
            $"corner change per frame, share of the light: on {changeOn / lightOff:G4}, off {changeOff / lightOff:G4}"
        );
        changeOn.Should().BeLessThan(MostChangeRatio * changeOff, "the corner's hue must not flicker");
    }
}
