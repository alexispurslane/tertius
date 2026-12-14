using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The level of the screen probes' light against scenes with an exact answer (issue #242). A fair estimate of the light
/// that reaches a surface has the right mean whatever way the probes spread their rays. So in these scenes the probes'
/// light, averaged over many frames, must match the exact value within the noise of that average. The hash grid cache is
/// off, so only the light that the probes' rays meet counts: a white surface then shows E / π, where E is the irradiance
/// that the rays bring.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed partial class ProbeLevelRenderTests
{
    private const int Width = 320;
    private const int Height = 180;

    /// <summary>The half side of the square of pixels at the image's center that a test reads, in pixels.</summary>
    private const int Patch = 8;

    private static readonly MaterialDesc White = new(BaseColor: Vector4.One, Roughness: 1, Reflectance: 0);

    /// <summary>The radiance of the glowing floor outside the room, in W/(sr m²).</summary>
    private const float OutsideGlow = 40;

    /// <summary>The inner corners of the room, in m, and the thickness of its walls.</summary>
    private static readonly Vector3 RoomLow = new(-2, -1, -3),
        RoomHigh = new(2, 1.5f, 1);

    private const float Wall = 0.1f;

    /// <summary>The opening through the +x wall: its center and its half sides along z and y, in m.</summary>
    private static readonly Vector3 OpeningCenter = new(RoomHigh.X, 0, -1);

    private const float OpeningHalfZ = 0.4f;
    private const float OpeningHalfY = 0.25f;

    /// <summary>The top of the glowing floor outside, in m, and its extent along x and z.</summary>
    private const float GlowY = -3;

    private static readonly float GlowX0 = RoomHigh.X + Wall + 0.5f;
    private const float GlowX1 = 40;
    private const float GlowHalfZ = 25;

    /// <summary>The ceiling's point above the camera, which the image's center shows.</summary>
    private static readonly Vector3 CeilingPoint = new(0, RoomHigh.Y, -1);

    /// <summary>
    /// A closed white room has one opening in its +x wall, 0.8 m by 0.5 m through a wall 10 cm thick, and no lamp, no
    /// star and no sky. Outside, a floor below the opening glows, so its light comes up through the opening and lands on
    /// the ceiling, as the Earth's light does in the orbit cabin. With the cache off, nothing else lights the ceiling, and
    /// its light is the glow that the opening shows. The whole opening lies inside one cell of the probes' maps, the case
    /// that steers their rays the most. The probes keep their light as harmonics of bands 0 to 2, which weigh each
    /// direction by the band-limited cosine, so the test integrates the glow over the opening with that weight.
    /// </summary>
    [Fact]
    public void UnderAnOpeningTheCeilingTakesTheGlowThatTheOpeningShowsUpToTheHarmonicsBandLimit()
    {
        double exact = ExactCeilingRadiance(BandLimitedCosine);
        double probes = CeilingUnderTheOpening(steering: true);
        exact.Should().BeGreaterThan(0.01, "the glow reaches the ceiling through the opening");
        (probes / exact)
            .Should()
            .BeApproximately(1, 0.03, $"the probes read {probes:F4} where the light is {exact:F4}");
    }

    /// <summary>
    /// The same ceiling under the opening. The steered rays go where the last frame found light, but the mean of the
    /// light that they bring must not depend on where they went: steered and uniform rays give the ceiling one level.
    /// </summary>
    [Fact]
    public void UnderAnOpeningSteeredRaysGiveTheCeilingTheLevelOfUniformRays()
    {
        double steered = CeilingUnderTheOpening(steering: true);
        double uniform = CeilingUnderTheOpening(steering: false);
        (steered / uniform)
            .Should()
            .BeApproximately(1, 0.02, $"steered rays read {steered:F4} and uniform rays {uniform:F4}");
    }

    /// <summary>
    /// The same ceiling under the opening, read in each frame. One probe's 64 rays see the small opening in a few cells,
    /// so its light changes much from frame to frame. With plain rays (the guide of #243 off), the harmonics also gather
    /// the rays of the probes 2 tiles around,
    /// and the patch's light then changes by about a fifth as much as with each probe's own rays alone (2.9% against
    /// 12.8%). Without the gather the ratio is about a half, so the bound of 0.35 keeps a margin on both sides.
    /// </summary>
    [Fact]
    public void TheNeighborsRaysQuietTheFlickerOfTheCeilingUnderTheOpening()
    {
        double gathered = CeilingFlicker(reach: 2, guiding: false);
        double alone = CeilingFlicker(reach: 0, guiding: false);
        gathered
            .Should()
            .BeLessThan(
                0.35 * alone,
                $"the patch's light changes by {gathered:P1} with the neighbors' rays and {alone:P1} without"
            );
    }

    /// <summary>
    /// The standard deviation of the ceiling patch's mean luminance from frame to frame, over its mean, with the harmonics
    /// gathering the rays of the probes <paramref name="reach"/> tiles around.
    /// </summary>
    private static double CeilingFlicker(int reach, bool guiding = true, bool both = false) =>
        WithRenderer(renderer =>
        {
            renderer.ScreenProbeCacheBounces = false;
            renderer.ScreenProbeGuiding = guiding;
            renderer.ScreenProbeFilterPasses = reach;
            RenderSnapshot scene = RoomWithAnOpening(renderer: renderer, both: both);
            LookUp(scene: scene, at: CeilingPoint with { Y = RoomLow.Y + 0.1f });
            double[] means = PatchMeans(renderer: renderer, scene: scene, settle: 40, frames: 60);
            double mean = means.Average();
            return Math.Sqrt(means.Average(m => (m - mean) * (m - mean))) / mean;
        });

    /// <summary>
    /// The band limit's size in this scene, a decision of #242: the probes' harmonics weigh the opening's light by a
    /// cosine that falls 8% short at its angle, so the ceiling's exact light lies about 7% above what the probes can show.
    /// A change of the probes' representation that removes the band limit fails this test, and must then compare the
    /// probes with the exact cosine instead.
    /// </summary>
    [Fact]
    public void TheHarmonicsBandLimitTakesAboutSevenPercentOfTheCeilingsLightUnderTheOpening()
    {
        double share = ExactCeilingRadiance(BandLimitedCosine) / ExactCeilingRadiance(Cosine);
        share.Should().BeInRange(0.92, 0.95);
    }

    private static double CeilingUnderTheOpening(bool steering, bool guiding = true) =>
        WithRenderer(renderer =>
        {
            renderer.ScreenProbeCacheBounces = false;
            renderer.ScreenProbeSteering = steering;
            renderer.ScreenProbeGuiding = guiding;
            RenderSnapshot scene = RoomWithAnOpening(renderer);
            LookUp(scene: scene, at: CeilingPoint with { Y = RoomLow.Y + 0.1f });
            return MeanPatchLuminance(renderer: renderer, scene: scene, settle: 40, frames: 160);
        });

    /// <summary>The weight of a direction at cosine μ to the normal in the irradiance: the cosine itself.</summary>
    private static double Cosine(double mu) => Math.Max(mu, 0);

    /// <summary>
    /// The weight of a direction at cosine μ to the normal in the irradiance from harmonics of bands 0 to 2: the clamped
    /// cosine's bands π, 2π/3 and π/4 (Ramamoorthi and Hanrahan 2001), summed over each band's Legendre polynomial.
    /// </summary>
    private static double BandLimitedCosine(double mu) => 0.25 + mu / 2 + 5.0 / 16 * (3 * mu * mu - 1) / 2;

    /// <summary>
    /// A white floor lies open under a sky and a ground of one radiance L, with no lamp and no star. Every ray from the
    /// floor that leaves the scene reads L, so the floor takes the irradiance π L and shows L, with steered rays and with
    /// uniform rays.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnOpenFloorUnderAnEvenSkyTakesPiTimesTheSkysRadiance(bool steering)
    {
        const float sky = 0.5f;
        double probes = WithRenderer(renderer =>
        {
            renderer.ScreenProbeCacheBounces = false;
            renderer.ScreenProbeSteering = steering;
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId white = renderer.CreateMaterial(White);
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Ambient = new()
            {
                SkyColor = new(sky),
                GroundColor = new(sky),
                Intensity = 1,
            };
            scene.Instances.Add(
                Slab(box: box, material: white, min: new(-40, -1.1f, -40), max: new(40, -1, 40), entity: 1)
            );
            Look(scene: scene, position: new(0, 0.5f, 0), yaw: 0, pitchUp: -90);
            return MeanPatchLuminance(renderer: renderer, scene: scene, settle: 20, frames: 60);
        });
        probes.Should().BeApproximately(sky, 0.03 * sky, "a white floor under an even sky shows the sky's radiance");
    }

    /// <summary>
    /// A tinted glowing matte floor lies open under an even sky of radiance L and an overhead lamp (#248). View 0
    /// includes the lamp's direct light and the floor's glow. Debug view 1 shows the floor's diffuse color times the
    /// probes' E / π without direct light or glow. Debug view 4 (TERTIUS_PROBE_VIEW=4) shows the probes' E / π alone,
    /// without diffuse color, direct light, or glow, so every channel reads L directly.
    /// </summary>
    [Fact]
    public void ProbeDebugViewFourShowsIrradianceOverPiWithoutTheSurfacesDiffuseColor()
    {
        const float sky = 0.5f;
        Vector4 tint = new(x: 0.25f, y: 0.50f, z: 0.80f, w: 1);
        Vector3 glow = new(0.4f, 0.2f, 0.1f);
        (Vector3 ViewZero, Vector3 ViewOne, Vector3 ViewFour) result = WithRenderer(renderer =>
        {
            renderer.ScreenProbeCacheBounces = false;
            renderer.ScreenProbeSteering = false;
            MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
            MaterialId tinted = renderer.CreateMaterial(
                new(BaseColor: tint, Roughness: 1, Reflectance: 0, Emissive: glow)
            );
            RenderSnapshot scene = Gpu.DarkSnapshot();
            scene.Ambient = new()
            {
                SkyColor = new(sky),
                GroundColor = new(sky),
                Intensity = 1,
            };
            Vector3 lampAt = new(0, 2, 0);
            var down = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2);
            scene.Lights.Add(
                new RectRenderLight(
                    EntityIndex: Gpu.LampEntity,
                    EntityGeneration: 0,
                    Position: lampAt,
                    PreviousPosition: lampAt,
                    Rotation: down,
                    PreviousRotation: down,
                    Color: Vector3.One,
                    Power: 400,
                    Width: 1,
                    Height: 1,
                    CastsShadow: false,
                    ChainDepth: TestChains.CamerasFrame
                )
            );
            scene.Instances.Add(
                Slab(box: box, material: tinted, min: new(-40, -1.1f, -40), max: new(40, -1, 40), entity: 1)
            );
            Look(scene: scene, position: new(0, 0.5f, 0), yaw: 0, pitchUp: -90);
            renderer.ScreenProbeDebugView = 0;
            Vector3 viewZero = MeanPatchColor(renderer: renderer, scene: scene, settle: 20, frames: 10);
            renderer.ScreenProbeDebugView = 1;
            Vector3 viewOne = MeanPatchColor(renderer: renderer, scene: scene, settle: 4, frames: 30);
            renderer.ScreenProbeDebugView = 4;
            Vector3 viewFour = MeanPatchColor(renderer: renderer, scene: scene, settle: 4, frames: 30);
            return (ViewZero: viewZero, ViewOne: viewOne, ViewFour: viewFour);
        });
        result.ViewZero.X.Should().BeGreaterThan(sky + glow.X, "view 0 includes the lamp's direct light and the glow");
        result.ViewOne.X.Should().BeApproximately(sky * tint.X, 0.03f * sky, "view 1 multiplies E / π by red albedo");
        result.ViewOne.Y.Should().BeApproximately(sky * tint.Y, 0.03f * sky, "view 1 multiplies E / π by green albedo");
        result.ViewOne.Z.Should().BeApproximately(sky * tint.Z, 0.03f * sky, "view 1 multiplies E / π by blue albedo");
        result.ViewFour.X.Should().BeApproximately(sky, 0.03f * sky, "view 4 shows red E / π without albedo");
        result.ViewFour.Y.Should().BeApproximately(sky, 0.03f * sky, "view 4 shows green E / π without albedo");
        result.ViewFour.Z.Should().BeApproximately(sky, 0.03f * sky, "view 4 shows blue E / π without albedo");
    }

    /// <summary>
    /// The exact radiance of the white ceiling at the pixels that the test reads: the glow's light through the opening,
    /// E / π, averaged over the patch's points on the ceiling. A line from the ceiling reaches the glow only where it
    /// passes both faces of the opening, so the sum runs over points of the opening's outer face and keeps a point only
    /// where the line also passes the inner face and then meets the glowing floor. <paramref name="weight"/> weighs each
    /// direction by its cosine to the ceiling's normal.
    /// </summary>
    private static double ExactCeilingRadiance(Func<double, double> weight)
    {
        // The patch's half width on the ceiling, from the camera's height under it and the field of view.
        float height = CeilingPoint.Y - (RoomLow.Y + 0.1f);
        float halfWidth = height * MathF.Tan(Gpu.Fov / 2) * Patch / (Height / 2f);
        double sum = 0;
        int points = 0;
        for (int i = -2; i <= 2; i++)
        for (int j = -2; j <= 2; j++)
        {
            sum +=
                ExactIrradiance(p: CeilingPoint + new Vector3(i * halfWidth / 2, 0, j * halfWidth / 2), weight: weight)
                / Math.PI;
            points++;
        }
        return sum / points;
    }

    /// <summary>
    /// The irradiance at <paramref name="p"/> on the ceiling, whose normal is -y, from the glow through the opening, with
    /// each direction weighed by <paramref name="weight"/> of its cosine to the normal.
    /// </summary>
    private static double ExactIrradiance(Vector3 p, Func<double, double> weight)
    {
        const int steps = 400;
        double outer = RoomHigh.X + Wall;
        double dz = 2.0 * OpeningHalfZ / steps,
            dy = 2.0 * OpeningHalfY / steps;
        double sum = 0;
        for (int a = 0; a < steps; a++)
        for (int b = 0; b < steps; b++)
        {
            double z = OpeningCenter.Z - OpeningHalfZ + (a + 0.5) * dz;
            double y = OpeningCenter.Y - OpeningHalfY + (b + 0.5) * dy;
            double ux = outer - p.X,
                uy = y - p.Y,
                uz = z - p.Z;
            double length = Math.Sqrt(ux * ux + uy * uy + uz * uz);
            // The line must pass the opening's inner face too.
            double t = (RoomHigh.X - p.X) / ux;
            double iy = p.Y + t * uy,
                iz = p.Z + t * uz;
            if (Math.Abs(iy - OpeningCenter.Y) > OpeningHalfY || Math.Abs(iz - OpeningCenter.Z) > OpeningHalfZ)
                continue;
            // Then it must meet the glowing floor's top.
            if (uy >= 0)
                continue;
            double s = (GlowY - p.Y) / uy;
            double gx = p.X + s * ux,
                gz = p.Z + s * uz;
            if (gx < GlowX0 || gx > GlowX1 || Math.Abs(gz) > GlowHalfZ)
                continue;
            double cosineAtCeiling = -uy / length;
            double cosineAtOpening = ux / length;
            sum += OutsideGlow * weight(cosineAtCeiling) * cosineAtOpening / (length * length) * dz * dy;
        }
        return sum;
    }

    /// <summary>
    /// The room's six walls with the opening in the +x wall, and the glowing floor outside below the opening, 5 cm thick,
    /// whose own albedo is 0.
    /// </summary>
    /// <summary>
    /// The room with its opening in the +x wall. With <paramref name="both"/>, the -x wall has the mirror opening at
    /// -<see cref="OpeningCenter"/>.X with its own glow below it, so the ceiling above the camera takes light from two
    /// opposite sides, as the orbit cabin's ceiling takes it from its port and starboard windows.
    /// </summary>
    private static RenderSnapshot RoomWithAnOpening(VulkanRenderer renderer, bool both = false)
    {
        MeshId box = renderer.CreateMesh(Primitives.Box(new(0.5f)));
        MaterialId white = renderer.CreateMaterial(White);
        MaterialId glow = renderer.CreateMaterial(
            new(BaseColor: Vector4.UnitW, Roughness: 1, Reflectance: 0, Emissive: new(OutsideGlow))
        );
        RenderSnapshot scene = Gpu.DarkSnapshot();
        uint entity = 1;
        void Add(MaterialId material, Vector3 min, Vector3 max) =>
            scene.Instances.Add(Slab(box: box, material: material, min: min, max: max, entity: entity++));
        Vector3 outer0 = RoomLow - new Vector3(Wall),
            outer1 = RoomHigh + new Vector3(Wall);
        float x0 = RoomHigh.X,
            x1 = RoomHigh.X + Wall;
        float z0 = OpeningCenter.Z - OpeningHalfZ,
            z1 = OpeningCenter.Z + OpeningHalfZ;
        float y0 = OpeningCenter.Y - OpeningHalfY,
            y1 = OpeningCenter.Y + OpeningHalfY;
        // The floor, the ceiling, and the -z and +z walls.
        Add(white, outer0, outer1 with { Y = RoomLow.Y });
        Add(white, outer0 with { Y = RoomHigh.Y }, outer1);
        Add(white, outer0, outer1 with { Z = RoomLow.Z });
        Add(white, outer0 with { Z = RoomHigh.Z }, outer1);
        // The +x wall in four pieces around the opening.
        Add(white, new(x0, outer0.Y, outer0.Z), new(x1, outer1.Y, z0));
        Add(white, new(x0, outer0.Y, z1), new(x1, outer1.Y, outer1.Z));
        Add(white, new(x0, outer0.Y, z0), new(x1, y0, z1));
        Add(white, new(x0, y1, z0), new(x1, outer1.Y, z1));
        Add(glow, new(GlowX0, GlowY - 0.05f, -GlowHalfZ), new(GlowX1, GlowY, GlowHalfZ));
        if (both)
        {
            // The -x wall in four pieces around the mirror opening, and the mirror glow.
            float w0 = RoomLow.X - Wall,
                w1 = RoomLow.X;
            Add(white, new(w0, outer0.Y, outer0.Z), new(w1, outer1.Y, z0));
            Add(white, new(w0, outer0.Y, z1), new(w1, outer1.Y, outer1.Z));
            Add(white, new(w0, outer0.Y, z0), new(w1, y0, z1));
            Add(white, new(w0, y1, z0), new(w1, outer1.Y, z1));
            Add(glow, new(-GlowX1, GlowY - 0.05f, -GlowHalfZ), new(-GlowX0, GlowY, GlowHalfZ));
        }
        else
            Add(white, outer0, outer1 with { X = RoomLow.X });
        return scene;
    }

    private static RenderInstance Slab(MeshId box, MaterialId material, Vector3 min, Vector3 max, uint entity) =>
        Gpu.Instance(
            mesh: box,
            material: material,
            position: (min + max) / 2,
            scale: max - min,
            chainDepth: TestChains.CamerasFrame,
            flags: RenderFlags.CastsShadow,
            entity: entity
        );

    /// <summary>Stands the camera at <paramref name="at"/> and turns it to look straight up.</summary>
    private static void LookUp(RenderSnapshot scene, Vector3 at) =>
        Look(scene: scene, position: at, yaw: 0, pitchUp: 90);

    private static void Look(RenderSnapshot scene, Vector3 position, float yaw, float pitchUp)
    {
        Quaternion rotation =
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * MathF.PI / 180)
            * Gpu.PitchDown(-pitchUp * MathF.PI / 180);
        scene.Camera.Position = position;
        scene.Camera.PreviousPosition = position;
        scene.Camera.Rotation = rotation;
        scene.Camera.PreviousRotation = rotation;
    }

    /// <summary>
    /// The mean luminance of the square of <see cref="Patch"/> pixels around the image's center, over
    /// <paramref name="frames"/> frames after <paramref name="settle"/> frames.
    /// </summary>
    private static double MeanPatchLuminance(VulkanRenderer renderer, RenderSnapshot scene, int settle, int frames) =>
        PatchMeans(renderer: renderer, scene: scene, settle: settle, frames: frames).Average();

    /// <summary>
    /// The mean luminance of the square of <see cref="Patch"/> pixels around the image's center in each of
    /// <paramref name="frames"/> frames after <paramref name="settle"/> frames.
    /// </summary>
    private static double[] PatchMeans(VulkanRenderer renderer, RenderSnapshot scene, int settle, int frames)
    {
        for (int frame = 0; frame < settle; frame++)
            renderer.Render(scene, 1f);
        double[] means = new double[frames];
        for (int frame = 0; frame < frames; frame++)
        {
            renderer.Render(scene, 1f);
            float[] rgba = renderer.ReadHdr();
            double sum = 0;
            for (int y = Height / 2 - Patch; y < Height / 2 + Patch; y++)
            for (int x = Width / 2 - Patch; x < Width / 2 + Patch; x++)
            {
                int at = 4 * (y * Width + x);
                sum += 0.2126 * rgba[at] + 0.7152 * rgba[at + 1] + 0.0722 * rgba[at + 2];
            }
            means[frame] = sum / (4 * Patch * Patch);
        }
        return means;
    }

    /// <summary>
    /// The mean RGB radiance of the square of <see cref="Patch"/> pixels around the image's center, over
    /// <paramref name="frames"/> frames after <paramref name="settle"/> frames.
    /// </summary>
    private static Vector3 MeanPatchColor(VulkanRenderer renderer, RenderSnapshot scene, int settle, int frames)
    {
        for (int frame = 0; frame < settle; frame++)
            renderer.Render(scene, 1f);
        double r = 0,
            g = 0,
            b = 0;
        for (int frame = 0; frame < frames; frame++)
        {
            renderer.Render(scene, 1f);
            float[] rgba = renderer.ReadHdr();
            for (int y = Height / 2 - Patch; y < Height / 2 + Patch; y++)
            for (int x = Width / 2 - Patch; x < Width / 2 + Patch; x++)
            {
                int at = 4 * (y * Width + x);
                r += rgba[at];
                g += rgba[at + 1];
                b += rgba[at + 2];
            }
        }
        double samples = frames * 4.0 * Patch * Patch;
        return new((float)(r / samples), (float)(g / samples), (float)(b / samples));
    }

    private static T WithRenderer<T>(Func<VulkanRenderer, T> run)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: new FixedExposure(0),
            screenProbes: true
        );
        try
        {
            return run(renderer);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }
}
