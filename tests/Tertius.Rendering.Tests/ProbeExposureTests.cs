using System.Numerics;
using Tertius.Testing;
using static Tertius.Rendering.Tests.ReflectionTesting;

namespace Tertius.Rendering.Tests;

/// <summary>
/// The screen probes' stored light at every exposure (#276, #296). A white floor under a uniform sky, seen from an eye
/// pitched 15° down, takes all its light from the probes: no sun shines and the screen tracer is off. A matte floor of
/// roughness 1 and no reflectance shows the probes' diffuse light alone, and a white metal floor of roughness 0.5 their
/// reflection alone.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ProbeExposureTests(ITestOutputHelper output)
{
    /// <summary>The floor's rows that the tests read: from just below the horizon to the image's bottom.</summary>
    private const int FirstRow = 115;

    /// <summary>The frames before a read: the probes' histories and cache settle.</summary>
    private const int SettlingFrames = 64;

    /// <summary>
    /// The sky's light near black: 2^−20 ≈ 9.5 · 10⁻⁷ W/(m² sr), about the light of the reflected stars, and the stops
    /// that lift it back to the display level of a sky of 1.
    /// </summary>
    private const int NearBlackStops = 20;

    private static readonly float NearBlack = MathF.Pow(2, -NearBlackStops);

    /// <summary>A white non-metal of roughness 1 and no reflectance: it shows the probes' diffuse light alone.</summary>
    private static readonly MaterialDesc Matte = new(
        BaseColor: Vector4.One,
        Roughness: 1,
        Reflectance: 0,
        Model: new StandardShading(Metallic: 0)
    );

    /// <summary>A black non-metal of roughness 1 and no reflectance: it sends no light.</summary>
    private static readonly MaterialDesc Black = Matte with { BaseColor = Vector4.UnitW };

    /// <summary>The floor's material by name, for the theories.</summary>
    private static MaterialDesc FloorOf(string material) => material == "matte" ? Matte : Mirror(0.5f);

    /// <summary>
    /// The most that a pixel's light under a sky of 2^−20, in units of that sky, may differ from the same pixel under a
    /// sky of 1, as a share of the latter: #276's acceptance. The HDR image and the probes' cells hold full floats, and a
    /// power of two scales a full float exactly, so the two frames differ only where a store or a constant treats
    /// near-black light otherwise than bright light.
    /// </summary>
    private const float NearBlackShare = 0.01f;

    /// <summary>
    /// A floor lit near black and lifted into view by the exposure shows, at every pixel, the probes' light of the same
    /// floor lit at the display level (#276). The probes' shared-exponent words step by 2^-24, about 6 · 10⁻⁸, below
    /// 2^-15, about 6 % of the near-black floor's light. On main 1b6a83776, which stored them in physical units, the
    /// metal floor's reflection differed by 1.9 % at the median pixel and by 21 % at the worst. The matte floor's
    /// diffuse light, whose long history keeps full floats, differed by at most 0.26 %. With the stored light
    /// pre-exposed, the reflection still differed by up to 3.7 %, because the probes' steering floored their mean
    /// importance at 10⁻⁶ in physical units. Both floors now match within 10⁻⁵.
    /// </summary>
    [Theory]
    [InlineData("matte")]
    [InlineData("metal")]
    public void AFloorLitNearBlackShowsTheProbesLightOfTheSameFloorLitAtDisplayLevel(string material)
    {
        float[] bright = SettledFloor(sky: 1, exposure: new FixedExposure(0), material: FloorOf(material));
        float[] dark = SettledFloor(
            sky: NearBlack,
            exposure: new FixedExposure(NearBlackStops),
            material: FloorOf(material)
        );
        var shares = new List<float>();
        for (int y = FirstRow; y < Height; y++)
        for (int x = 0; x < Width; x++)
        {
            float b = At(bright, (x, y)).Y;
            float d = At(dark, (x, y)).Y / NearBlack;
            shares.Add(MathF.Abs(d - b) / MathF.Max(b, 1e-6f));
        }
        shares.Sort();
        output.WriteLine(
            $"{material}: median {shares[shares.Count / 2]:F5}, 99th {shares[shares.Count * 99 / 100]:F5}, "
                + $"largest {shares[^1]:F5} of the display-level floor's light"
        );
        shares[^1].Should().BeLessThanOrEqualTo(NearBlackShare, "the probes keep near-black light as finely as bright");
    }

    /// <summary>The floor of <paramref name="material"/> under a uniform sky of <paramref name="sky"/>, settled and read.</summary>
    private static float[] SettledFloor(float sky, ExposureSetting exposure, MaterialDesc material)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: exposure,
            environmentMap: new NoEnvironmentMap(),
            screenTrace: new NoScreenTrace(),
            screenProbes: true,
            upscaling: new NoUpscaling()
        );
        try
        {
            RenderSnapshot scene = Sky(renderer: renderer, sky: sky, material: material);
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

    /// <summary>A uniform sky of <paramref name="sky"/> over a floor of <paramref name="material"/>, seen 15° down.</summary>
    private static RenderSnapshot Sky(VulkanRenderer renderer, float sky, MaterialDesc material)
    {
        RenderSnapshot scene = Gray(sky);
        scene.Camera.Rotation = Gpu.PitchDown(15 * MathF.PI / 180);
        scene.Camera.PreviousRotation = scene.Camera.Rotation;
        scene.Instances.Add(Floor(renderer, material));
        return scene;
    }

    /// <summary>
    /// The glow's light in the step's second half, in the sky's light: its bright edge takes the exposure about 3.7 stops
    /// down.
    /// </summary>
    private const float StepGlow = 64;

    /// <summary>The frames after the step that the test reads.</summary>
    private const int StepFrames = 8;

    /// <summary>
    /// The most that the floor's light in physical units may move in a frame after the step, as a share of its light
    /// before it. The floor's light holds within 0.0022, and a history read at the exposure of the frame after its own
    /// would be off by the step's 2^3.7, about 13 times.
    /// </summary>
    private const float StepShare = 0.02f;

    /// <summary>
    /// When the exposure steps between two frames of a still view, the probes' light in physical units holds (#296). A
    /// glowing panel above the floor fills the view's top fourth and faces the eye, and a black box right behind it keeps
    /// its glow off the floor that the test reads. After the probes settle, the panel's glow rises 64 times, and the auto
    /// exposure, with no time constants, follows it down in one frame. A history stored at the exposure of the frame that
    /// wrote it must be rescaled by the ratio of the reading frame's exposure to that one.
    /// </summary>
    [Theory]
    [InlineData(1f, "matte")]
    [InlineData(1f, "metal")]
    [InlineData(1f / (1 << NearBlackStops), "matte")]
    [InlineData(1f / (1 << NearBlackStops), "metal")]
    public void TheProbesLightHoldsInPhysicalUnitsWhenTheExposureStepsInAStillView(float sky, string material)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: Width,
            height: Height,
            exposure: AutoExposure.Default with
            {
                MinStops = -64,
                MaxStops = 64,
                IntoDarkSeconds = 0,
                IntoLightSeconds = 0,
            },
            environmentMap: new NoEnvironmentMap(),
            screenTrace: new NoScreenTrace(),
            screenProbes: true,
            upscaling: new NoUpscaling()
        );
        try
        {
            RenderSnapshot scene = Sky(renderer: renderer, sky: sky, material: FloorOf(material));
            int panel = AddPanel(renderer: renderer, scene: scene, glow: Glow(renderer, new(sky)));
            List<(float Light, float Stops)> before = Film(renderer: renderer, scene: scene, frames: SettlingFrames);
            float held = before.Average(f => f.Light);
            RenderInstance glowing = scene.Instances[panel];
            glowing.Material = Glow(renderer, new(sky * StepGlow));
            scene.Instances[panel] = glowing;
            List<(float Light, float Stops)> after = Film(renderer: renderer, scene: scene, frames: StepFrames + 1);
            foreach ((float light, float stops) in before.Concat(after))
                output.WriteLine($"{stops, 8:F3} stops: {light / held:F5} of the light before the step");
            (after[^1].Stops - before[^1].Stops)
                .Should()
                .BeLessThan(-3, "the bright panel takes the exposure down by several stops");
            after
                .Skip(1)
                .Should()
                .OnlyContain(
                    f => MathF.Abs(f.Light / held - 1) <= StepShare,
                    "a history read at another exposure than its own is rescaled to the reading frame's"
                );
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// Adds the panel of <paramref name="glow"/>, 10 m wide and 3 m tall, 3 m ahead from 0.1 m above the eye up, facing
    /// the eye, and the black box behind it. Returns the panel's index in the scene's instances.
    /// </summary>
    private static int AddPanel(VulkanRenderer renderer, RenderSnapshot scene, MaterialId glow)
    {
        scene.Instances.Add(
            Gpu.Instance(
                mesh: renderer.CreateMesh(Primitives.Plane(1)),
                material: glow,
                position: new(0, 1.6f, -3),
                scale: new(5, 1, 1.5f),
                rotation: ExposureScenes.FacingTheCamera,
                radius: 6,
                chainDepth: TestChains.CamerasFrame
            )
        );
        int panel = scene.Instances.Count - 1;
        scene.Instances.Add(
            Block(
                box: renderer.CreateMesh(Primitives.Box(new(0.5f))),
                material: renderer.CreateMaterial(Black),
                center: new(0, 1.6f, -3.2f),
                size: new(10.2f, 3.2f, 0.3f)
            )
        );
        return panel;
    }

    /// <summary>
    /// Renders <paramref name="frames"/> frames of <paramref name="scene"/>, one film step apart, and returns the floor's
    /// light of the last <see cref="StepFrames"/> + 1 of them, or of all of them if fewer (<see cref="PhysicalFloor"/>).
    /// </summary>
    private static List<(float Light, float Stops)> Film(VulkanRenderer renderer, RenderSnapshot scene, int frames)
    {
        var film = new List<(float Light, float Stops)>();
        for (int frame = 0; frame < frames; frame++)
        {
            scene.Time += FrameHistoryTesting.FilmStep;
            renderer.Render(scene, 1f);
            if (frame >= frames - StepFrames - 1)
                film.Add(PhysicalFloor(renderer));
        }
        return film;
    }

    /// <summary>
    /// The mean luminance of the floor's rows from <see cref="FirstRow"/> to 200, where the floor lies more than 4.4 m
    /// ahead, behind the panel's plane, and the stops of the frame that drew it. The HDR image holds scene radiance in full
    /// floats, so the mean is in physical units at any exposure.
    /// </summary>
    private static (float Light, float Stops) PhysicalFloor(VulkanRenderer renderer)
    {
        float[] rgba = renderer.ReadHdr();
        float stops = renderer.ReadExposureStops().PreviousStops;
        double sum = 0;
        int count = 0;
        for (int y = FirstRow; y < 200; y++)
        for (int x = 0; x < Width; x++)
        {
            sum += At(rgba, (x, y)).Y;
            count++;
        }
        return ((float)(sum / count), stops);
    }
}
