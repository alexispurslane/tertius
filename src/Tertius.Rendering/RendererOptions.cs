namespace Tertius.Rendering;

/// <summary>Settings for creating a <see cref="VulkanRenderer"/>.</summary>
public sealed class RendererOptions
{
    /// <summary>The one temporal anti-aliasing and upscale setting. Headless defaults to a fixed scale of 2/3.</summary>
    public UpscalingSetting Upscaling { get; set; } = Fsr3Upscaling.Default;

    /// <summary>The most far lights that get cascaded shadow maps.</summary>
    public const int MaxCascadedLights = 4;

    /// <summary>
    /// Enables VK_LAYER_KHRONOS_validation with synchronization validation, and records every warning and error in
    /// <see cref="VulkanRenderer.ValidationMessages"/>. Costs CPU time; use it in tests and debug builds.
    /// </summary>
    public bool Validation { get; set; }

    /// <summary>How many frames the CPU may record while the GPU still works on earlier ones. 1 to 4.</summary>
    public int FramesInFlight { get; set; } = 2;

    /// <summary>
    /// The most bytes of queued meshes, textures and materials that one submission stages, at least 1. A frame never
    /// draws a snapshot that names a resource still in the queue: it first uploads the queue up to that resource in
    /// submissions of at most this size, then draws, and its own commands stage at most one more such batch. So a load's
    /// staging memory grows with the budget, not with the content (issue #359, ARCHITECTURE.md, "GPU memory"). A
    /// A resource larger than the budget goes alone, in a staging buffer of its own. The same budget bounds the ray scene's
    /// one-frame static build scratch (#393). The default is <see cref="DefaultUploadBudget"/>.
    /// </summary>
    public long UploadBudget { get; set; } = DefaultUploadBudget;

    /// <summary>
    /// The upload budget unless the options give another: 32 MiB, the largest staging buffer that a frame's arena keeps
    /// between its frames. A take counts the padding of each staging slice, so a batch of this budget fits in that buffer.
    /// </summary>
    public const long DefaultUploadBudget = 32L << 20;

    /// <summary>
    /// Whether a captured frame stays in flight. False: <see cref="VulkanRenderer.Render"/> waits for the captured frame
    /// and hands its pixels to the sink before it returns, so the GPU idles until the next frame. True: the renderer hands
    /// them over when it draws the frame's slot again or at <see cref="VulkanRenderer.FinishCaptures"/>, so a run of
    /// captures keeps <see cref="FramesInFlight"/> frames on the GPU, as a window does. The pixels are the same.
    /// </summary>
    public bool CapturesInFlight { get; set; }

    /// <summary>Present with FIFO (wait for vertical blank). Otherwise mailbox or immediate. Ignored when headless.</summary>
    public bool VSync { get; set; } = true;

    /// <summary>Output width in pixels. Required when headless; for a window, 0 means the framebuffer size.</summary>
    public int Width { get; set; }

    /// <summary>Output height in pixels. Required when headless; for a window, 0 means the framebuffer size.</summary>
    public int Height { get; set; }

    /// <summary>
    /// The side of each shadow cascade of every cascade set, in texels: 256 up to the device's largest image. Each set's
    /// four cascades take ShadowMapSize² × 16 bytes of device memory (64 MB at the default 2048).
    /// </summary>
    public int ShadowMapSize { get; set; } = ShadowMap.DefaultSize;

    /// <summary>How many far lights get cascaded shadow maps, 0 to 4. Each takes ShadowMapSize² × 16 bytes. The default is 1.</summary>
    public int CascadedLights { get; set; } = 1;

    /// <summary>Whether near lights cast shadows from a shared atlas. The default is <see cref="LocalShadowAtlas.Default"/>.</summary>
    public LocalShadowSetting LocalShadows { get; set; } = LocalShadowAtlas.Default;

    /// <summary>
    /// Which pairs of a pixel and a light the direct pass shades in full: every pair, or under <see cref="KeyAndFill"/>
    /// only each pixel's key lights, with the other lights' diffuse light from their fill response. The default is
    /// <see cref="KeyAndFill.Default"/>. Under <see cref="KeyAndFill"/>, the corner images and the tile records take
    /// about 5 bytes per render pixel, about 10 MB at 1920 × 1080 (ARCHITECTURE.md, "Key and fill").
    /// </summary>
    public LightPairSetting LightPairs { get; set; } = KeyAndFill.Default;

    /// <summary>
    /// Draws small objects as impostors: below a projected height of 200 px an object is replaced by a captured
    /// billboard, and above 300 px it returns to geometry. See <see cref="ImpostorTiles"/> for the memory it takes.
    /// </summary>
    public bool Impostors { get; set; } = true;

    /// <summary>
    /// The number of 512 × 512 tiles in the impostor atlas, which bounds how many objects can be impostors at once:
    /// 1 up to the device's largest image array. Each tile takes about 3.3 MB of device memory (HDR color, depth
    /// offset and mips), so the default 64, as many as a 4096 × 4096 atlas holds, takes about 213 MB. Ignored when
    /// <see cref="Impostors"/> is false.
    /// </summary>
    public int ImpostorTiles { get; set; } = ImpostorAtlas.DefaultTiles;

    /// <summary>
    /// How the renderer chooses the exposure: <see cref="AutoExposure"/> follows the surfaces in view over time, and
    /// <see cref="FixedExposure"/> never moves, for tests. The default is <see cref="AutoExposure.Default"/>.
    /// </summary>
    public ExposureSetting Exposure { get; set; } = AutoExposure.Default;

    /// <summary>The curve that maps the HDR image to the output, after the exposure.</summary>
    public ToneCurve ToneCurve { get; set; } = ToneCurve.AcesFitted;

    /// <summary>
    /// Whether the tone map dithers an 8-bit output: it moves each pixel's encoded color by a triangular offset of at most
    /// one code before the target rounds it, so that a smooth dark gradient shows no contour steps (ARCHITECTURE.md, "Tone
    /// mapping"). On by default. A test that reads the exact codes of a flat color turns it off.
    /// </summary>
    public bool OutputDither { get; set; } = true;

    /// <summary>
    /// The glow around light brighter than white after the exposure, or <see cref="NoBloom"/>. On by default. The bloom
    /// images take about a third of the HDR image's memory (ARCHITECTURE.md, "Bloom").
    /// </summary>
    public BloomSetting Bloom { get; set; } = Rendering.Bloom.Default;

    /// <summary>
    /// Glossy reflections (issue #247): every reflection ray is a hardware ray through the ray scene. Where the screen
    /// shows its hit, the ray takes the light that the screen computed there. Elsewhere the hit is lit as a probe ray's
    /// hit is, and a ray that leaves the scene reads the sky. So a reflection takes the light at its own surface's place.
    /// It needs a device with ray queries. The screen probes (<see cref="ScreenProbes"/>) supply diffuse light. The
    /// default is <see cref="ScreenTrace.Default"/>.
    /// </summary>
    public ScreenTraceSetting ScreenTrace { get; set; } = Rendering.ScreenTrace.Default;

    /// <summary>
    /// The screen probe gather (issue #223), the renderer's diffuse light: probes on the screen trace hardware rays, and
    /// each ray's hit is lit like a pixel. It needs a device with ray queries. On by default (issue #225). With the probes
    /// off, the composite takes the environment's diffuse light (its closed form). The option stays for comparisons. The
    /// environment variable TERTIUS_SCREEN_PROBES=0 turns it off.
    /// </summary>
    public bool ScreenProbes { get; set; } = Environment.GetEnvironmentVariable("TERTIUS_SCREEN_PROBES") != "0";

    /// <summary>
    /// Ray shadows of the cascaded lights (#325): every surface that a cascaded light (the sun or a star with a cascade set)
    /// shades takes that light's shadow from a hardware ray toward the light's center through the ray scene, not from a
    /// depth map. The direct pass softens the ray's hard result over a penumbra that grows with the distance to the
    /// blocker, as a light of the light's angular size makes it. The cascade maps are then not drawn. Ray shadows need a
    /// device with ray queries. On a device without them the cascades shadow the light. On by default. The environment
    /// variable TERTIUS_RAY_SHADOWS=0 turns it off.
    /// </summary>
    public bool RayShadows { get; set; } = Environment.GetEnvironmentVariable("TERTIUS_RAY_SHADOWS") != "0";

    /// <summary>
    /// Contact occlusion (issue #70): under <see cref="ScreenTrace"/>, darken each pixel's diffuse indirect light by the share
    /// that geometry within 0.25 m lets through. Without the screen tracer it does nothing. On by default.
    /// </summary>
    public bool ContactOcclusion { get; set; } = true;

    /// <summary>
    /// The slices that the contact occlusion pass walks for each pixel in each draw, 1 to
    /// <see cref="MaxContactOcclusionSlices"/>. The pass turns them by the blue noise in every draw, and its history of 8
    /// draws averages them. The default is <see cref="DefaultContactOcclusionSlices"/>.
    /// </summary>
    public int ContactOcclusionSlices { get; set; } = DefaultContactOcclusionSlices;

    /// <summary>The slices per draw unless the options give another count.</summary>
    public const int DefaultContactOcclusionSlices = 2;

    /// <summary>The most slices per draw.</summary>
    public const int MaxContactOcclusionSlices = 4;

    /// <summary>
    /// The warm-up draws of a headless still under <see cref="ScreenTrace"/>, <see cref="Fsr3Upscaling"/> or
    /// <see cref="ScreenProbes"/>, 0 to <see cref="MaxWarmUpFrames"/>: the draws of the still's snapshot before the shown
    /// one, in which the temporal signals converge
    /// (https://github.com/alexispurslane/tertius/wiki/temporal-renderer, section 10, "The still rule"). The default is 32.
    /// </summary>
    public int WarmUpFrames { get; set; } = DefaultWarmUpFrames;

    /// <summary>
    /// The warm-up draws of a still unless the options give another count: the design's count
    /// (https://github.com/alexispurslane/tertius/wiki/temporal-renderer, section 10, "The still rule").
    /// </summary>
    public const int DefaultWarmUpFrames = 32;

    /// <summary>The most warm-up draws: far past the signals' longest history, it bounds the time of a still.</summary>
    public const int MaxWarmUpFrames = 1024;

    /// <summary>
    /// The noise phase: an offset that the renderer adds to the index of every random draw, so that draw <c>i</c> after a
    /// reset takes the noise of draw <c>i</c> + NoiseSeed. The resets, the catch-up draws and the histories do not see it.
    /// The default 0 draws the noise of the draw index. The tests' cross-phase gate renders at several seeds.
    /// </summary>
    public uint NoiseSeed { get; set; }

    /// <summary>
    /// Whether skin scatters its diffuse light under the surface, or <see cref="NoSubsurface"/>. On by default. The scatter
    /// image and the row image take 16 bytes per pixel, about 33 MB at 1920 × 1080 (https://github.com/alexispurslane/tertius/wiki/skin-and-hair, "Cost").
    /// </summary>
    public SubsurfaceSetting Subsurface { get; set; } = SeparableSubsurface.Default;

    /// <summary>
    /// The ambient light: a map of the scene around the camera, or <see cref="NoEnvironmentMap"/> for the hemisphere of
    /// World.Ambient. The default is <see cref="SceneEnvironmentMap.Default"/>: 128 texels per face, one face per frame, about
    /// 2 MB (https://github.com/alexispurslane/tertius/wiki/environment-map, "The setting").
    /// </summary>
    public EnvironmentMapSetting EnvironmentMap { get; set; } = SceneEnvironmentMap.Default;

    /// <summary>
    /// Whether posed instances draw their meshes deformed by their rig poses, in every pass. Off, each draws as uploaded.
    /// On by default. Each deformed instance takes 48 bytes of device memory per vertex (https://github.com/alexispurslane/tertius/wiki/skinning-and-morphs,
    /// "Memory and cost").
    /// </summary>
    public bool Deformation { get; set; } = true;

    /// <summary>
    /// Whether the GPU timer writes a timestamp after every pass, so that <see cref="RenderStats.GpuTimings"/> times each
    /// pass. Off, it writes one after each of the render scale's cost groups (<see cref="RenderScaleController.CostGroupOf"/>),
    /// which the window's controller needs. On by default, for measured runs; the window turns it off
    /// (ARCHITECTURE.md, "GPU timings").
    /// </summary>
    public bool PassTimestamps { get; set; } = true;

    /// <summary>
    /// Whether a pass that marks its steps also gets a timestamp after each of them, so that
    /// <see cref="RenderStats.GpuTimings"/> splits the pass's time by step. Today only the screen probes mark their steps.
    /// A step's timing has the name of its pass and of the step, such as "screen probes: rays", and the pass's own timing
    /// then holds only what the pass records after its last step. It works only together with
    /// <see cref="PassTimestamps"/>, because a stamp inside a cost group would split the group that the render scale
    /// weighs. Off by default, so that a measured run keeps one timestamp per pass (ARCHITECTURE.md, "GPU timings").
    /// </summary>
    public bool StepTimestamps { get; set; }
}
