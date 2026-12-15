using System.Runtime.CompilerServices;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// The descriptor set layouts, pipeline layouts and pools shared by all passes.
/// <list type="table">
/// <item><term>set 0, frame</term><description>frame constants, instances, materials, lights, occluders, material sampler,
/// frame outlines, puffs, the BRDF tables (bindings 8 and 9) with their sampler (binding 10, immutable), and the exposure
/// buffer (binding 11), which every frame's set shares, and the environment map's specular map (binding 12, partially
/// bound), its sampler (binding 13, immutable) and its irradiance cube (binding 14, partially bound), which stay empty
/// with the map off, the tile views of the local shadows (binding 15, partially bound), empty without the atlas, the
/// motion rows (binding 17), the kept deformed positions of the last drawn frame (binding 18, partially bound), empty
/// without the deformation. One per frame in flight.</description></item>
/// <item><term>set 1, textures</term>
/// <description>the bindless texture array: variable count, partially bound, update-after-bind. One per frame in flight.</description>
/// </item>
/// <item><term>set 2, G-buffer</term>
/// <description>the G-buffer targets for the direct pass, the composite, the screen tracer and the transparent pass
/// (rewritten on resize), the shadow cascades of every cascade set (binding 5) and their comparison sampler (binding 6,
/// immutable), which the vertex stage also reads for the lit puffs, the local shadow atlas (binding 8, partially bound),
/// which the comparison sampler also reads and which stays empty without the atlas, the ray shadows' shares (binding 9,
/// partially bound), the shading target (binding 10), the atlas's bounds (binding 11, partially bound), empty without
/// the atlas, the motion target as a fragment-only storage image (binding 12, #401), the surface test image as a
/// fragment-only storage image (binding 13, #413), the local ray shadow hard mask and soft shares as fragment-only
/// storage images (bindings 14 and 15, #15), and the tile records of key and fill (binding 7, partially bound), empty
/// without <see cref="KeyAndFill"/>. One.</description></item>
/// <item><term>set 3, impostor atlas</term><description>the impostor atlas's color and depth-offset arrays and their
/// sampler (immutable), for the billboards in the G-buffer pass. One, written once.</description></item>
/// <item><term>post</term><description>the HDR image for tone mapping, the summed bloom levels (binding 1) with the
/// linear clamp sampler (binding 2, immutable), which only the tone map with bloom reads, and the blue-noise mask for
/// the output's dither (binding 3, <see cref="PostMaskBinding"/>, written once). One; bindings 0 and 1 are rewritten on
/// resize.</description></item>
/// <item><term>glow source</term><description>the image that one draw of the bloom pass reads, with the linear clamp
/// sampler (binding 1, immutable): one for the HDR image and one per bloom level. Rewritten on resize.</description></item>
/// <item><term>meter</term><description>the HDR image and the G-buffer distance for the exposure's meter. One, rewritten on
/// resize.</description></item>
/// <item><term>exposure</term><description>the histogram and the exposure buffer for the meter and the adapt step. One,
/// written once.</description></item>
/// <item><term>environment prefilter</term><description>the environment map's radiance map with its sampler, the
/// irradiance buffer and the buffer of its partial sums, for the prefilter's compute stage. One with the map on, its
/// radiance map rewritten when the map's images grow.</description></item>
/// <item><term>environment levels</term><description>four level views of the radiance map or the specular map as storage
/// images. One per dispatch of the map's mips and of its specular levels with the map on, which the pool holds for the
/// largest map, rewritten when the map's images grow.</description></item>
/// <item><term>pixel slab</term><description>set 3 of <see cref="PixelSlabLayout"/>: the back share as a sampled image and
/// the pixel slabs as a storage image (<see cref="PixelSlabPass"/>). One, rewritten on resize.</description></item>
/// <item><term>scatter</term><description>set 3 of <see cref="ScatterLayout"/>: the diffuse image, the row image and the
/// HDR image as storage images, and the kernel as a uniform buffer, for the skin scatter's passes. One, allocated under
/// <see cref="SeparableSubsurface"/> and rewritten on resize.</description></item>
/// <item><term>shadow bounds</term><description>the set of <see cref="ShadowBoundsLayout"/>: the local shadow atlas and
/// its bounds as a storage image, for the compute stage. One with the atlas, written once.</description></item>
/// <item><term>deform</term><description>the set of <see cref="DeformLayout"/>: the deform region's window of the vertex
/// buffer, the deform vertices, the morph deltas, the frame's pose rows and its job table, five storage buffers for the
/// compute stage (https://github.com/alexispurslane/tertius/wiki/skinning-and-morphs, "The pass"), and this frame's kept positions (binding 5). One per
/// frame in flight.</description></item>
/// <item><term>surface test</term><description>set 3 of <see cref="SurfaceTestLayout"/>: the last surface history and
/// the last device depth as sampled images, and the motion target, this frame's surface history, the surface test image
/// and this frame's device depth as storage images (https://github.com/alexispurslane/tertius/wiki/temporal-renderer, "The surface test"). Two, one per parity of the drawn frames,
/// rewritten on resize.</description></item>
/// <item><term>signal</term><description>set 3 of <see cref="AccumulateLayout"/>: one part of a signal's images, the
/// surface test image and the motion target, as storage images for the compute stage, and the last surface history and
/// the last device depth as sampled images (<see cref="TemporalSignal"/>). Its bindings are numbered: 0 to 10, 11, the
/// sample age, with the light age, and 12 with an instrumentation. One per part and parity, rewritten on
/// resize.</description></item>
/// <item><term>screen trace</term><description>set 3 of <see cref="ScreenTraceLayout"/>: from binding 2, the
/// tracer's inputs and outputs as storage images, the own-ray list of each
/// kind, and the hit light as a storage image (<see cref="ScreenTraceImages"/>). One per parity of the drawn frames, rewritten on resize.</description></item>
/// <item><term>light</term><description>set 3 of <see cref="CompositeLayout"/>: the direct light's two images and the two
/// indirect signals' slow histories, plus the existing specular sample for the opt-in reflection footprint, as storage images for the fragment stage (<see cref="CompositePass"/>),
/// and the open share at binding 6 (<see cref="ContactOcclusionPass"/>). One, rewritten on resize.</description></item>
/// <item><term>contact occlusion</term><description>set 3 of <see cref="ContactOcclusionLayout"/>: the pixel
/// slabs as a sampled image, and the surface test image, the motion target, the last and this frame's open share
/// histories, the composite's open share and the fresh shares as storage images (<see cref="ContactOcclusionPass"/>). Two,
/// one per parity of the drawn frames, rewritten on resize.</description></item>
/// <item><term>face surface</term><description>set 3 of <see cref="FaceLightLayout"/>: the surface record of an
/// environment face, one array image, as a sampled image for the fragment stage (<see cref="FaceSurface"/>). One, written
/// once.</description></item>
/// </list>
/// Every pass that draws meshes or reads the G-buffer uses <see cref="SceneLayout"/>, so sets 0 and 1 stay bound
/// across pipeline changes. <see cref="ImpostorLayout"/>, <see cref="CompositeLayout"/> and
/// <see cref="FaceLightLayout"/> add set 3 and are compatible with it for sets 0 to 2. The
/// compute layouts of the pixel slabs, <see cref="PixelSlabLayout"/>, of the screen tracer, <see cref="ScreenTraceLayout"/>,
/// of the accumulator and of the skin scatter, <see cref="ScatterLayout"/>, take sets 0 to 2 too, whose bindings that their
/// shaders read include the compute stage (https://github.com/alexispurslane/tertius/wiki/screen-space-reflections, "Descriptor sets").
/// </summary>
internal sealed unsafe class DescriptorLayouts : IDisposable
{
    /// <summary>The surface test sets: one per parity of the drawn frames (<see cref="SurfaceHistory"/>).</summary>
    private const uint SurfaceTestSets = 2;

    /// <summary>The screen tracer sets: one per parity of the drawn frames (<see cref="ScreenTraceImages"/>).</summary>
    private const uint ScreenTraceSets = 2;

    /// <summary>The contact occlusion sets: one per parity of the drawn frames (<see cref="ContactOcclusionPass"/>).</summary>
    private const uint ContactOcclusionSets = 2;

    /// <summary>
    /// The bloom source history sets: one per parity of the drawn frames (<see cref="RenderTargets.GlowHistory"/>).
    /// </summary>
    private const uint GlowHistorySets = 2;

    /// <summary>
    /// The storage images of the sun shadow set (#325, <see cref="SunShadowPass"/>): each pixel's hard result, its
    /// filtered share and the workgroups' tiles. There is one set.
    /// </summary>
    private const uint SunShadowStorageImages = 3;

    /// <summary>The screen probe sets (issue #223): one, whose images do not alternate (<see cref="ScreenProbePass"/>).</summary>
    private const uint ScreenProbeSets = 1;

    /// <summary>
    /// The binding of the open share in the screen probe set (<see cref="ContactOcclusionPass.OpenShare"/>), after the
    /// surface test image and the motion target.
    /// </summary>
    public const uint ScreenProbeSetOpenShareBinding = 2;

    /// <summary>
    /// The binding of the blockers' albedo in the screen probe set (<see cref="ContactOcclusionPass.BlockerAlbedo"/>).
    /// </summary>
    public const uint ScreenProbeSetBlockerAlbedoBinding = ScreenProbeSetOpenShareBinding + 1;

    /// <summary>The binding of the open share in the light set (<see cref="ContactOcclusionPass.OpenShare"/>), after its images.</summary>
    public const uint LightSetOpenShareBinding = LightSetImages;

    /// <summary>
    /// The binding of the blockers' albedo in the light set (<see cref="ContactOcclusionPass.BlockerAlbedo"/>).
    /// </summary>
    public const uint LightSetBlockerAlbedoBinding = LightSetOpenShareBinding + 1;

    /// <summary>The first binding of a screen tracer set, whose bindings 0 and 1 are free.</summary>
    private const uint ScreenTraceFirstBinding = 2;

    /// <summary>
    /// The storage images of a screen tracer set: the direct light's two images, the surface test image, the motion target,
    /// the reflection histories, the plan, the four ray records and the reflection sample.
    /// </summary>
    private const uint ScreenTraceStorageImages = 12;

    /// <summary>The storage buffers of a screen tracer set: the individual reflection ray list.</summary>
    private const uint ScreenTraceStorageBuffers = 1;

    /// <summary>The storage images of the hit light in a screen tracer set: one (<see cref="ScreenTraceImages.HitLight"/>).</summary>
    private const uint ScreenTraceHitLightImages = 1;

    /// <summary>
    /// The binding of the hit light in a screen tracer set, a storage image after the light age's bindings 15 to 18 and
    /// its diagnostic's binding 19.
    /// </summary>
    public const uint ScreenTraceHitLightBinding = 20;

    /// <summary>
    /// The binding of the specular sample's spread in a screen tracer set, a storage image after the hit light, which only
    /// a precise specular history holds (<see cref="TemporalSignal.SampleSpread(int)"/>).
    /// </summary>
    public const uint ScreenTraceSpreadBinding = ScreenTraceHitLightBinding + ScreenTraceHitLightImages;

    /// <summary>The storage images of the sample's spread in a screen tracer set: one with a precise specular history.</summary>
    private uint ScreenTraceSpreadImages => HistoryMode.KeepsLightAge ? 1u : 0u;

    /// <summary>
    /// The storage images that the light-change age of a precise specular history adds to a screen tracer set after its
    /// list at bindings 15 to 18: the last and this frame's light-age records, the specular sample's age, FSR's
    /// light-change mask, and at binding 19 the uncovered-surface diagnostic
    /// (<see cref="HistoryInstrumentation.LightAgeDiagnostic"/>).
    /// </summary>
    private uint ScreenTraceAgeImages =>
        (HistoryMode.KeepsLightAge ? 4u : 0u)
        + (Instrumentation == HistoryInstrumentation.LightAgeDiagnostic ? 1u : 0u);

    /// <summary>
    /// The signal sets: one per part and parity of the screen tracer's reflection signal, and of a test's signal of
    /// two parts (<see cref="TemporalSignal"/>).
    /// </summary>
    private const uint SignalSets = 8;

    /// <summary>
    /// The storage images of a signal set: nine, with the light-change age of a precise specular history the signal's
    /// sample age at binding 11 and the spread box's images at bindings 13 to 15 (the sample's spread, the last and this
    /// frame's noise history), and at binding 12 the instrumentation's image, the uncovered-surface diagnostic or the
    /// accumulation trace. The original history refuses the instrumentation (the constructor).
    /// </summary>
    private uint SignalSetImages =>
        9u + (HistoryMode.KeepsLightAge ? 4u : 0u) + (Instrumentation == HistoryInstrumentation.None ? 0u : 1u);

    /// <summary>The highest binding that a signal set can hold: 15, this frame's noise history.</summary>
    private const uint LastSignalBinding = 15;

    /// <summary>The sampled images of a signal set: the last surface history and the last device depth.</summary>
    private const uint SignalSetSampledImages = 2;

    /// <summary>
    /// The storage images of the light set: the direct light's two images, the reflection history, and the
    /// reflection-sharing prototype's specular sample and distance guide (<see cref="CompositePass"/>).
    /// </summary>
    private const uint LightSetImages = 5;

    /// <summary>
    /// The storage buffers of the frame set: bindings 1 to 4, 6, 7, 11, 15, 17 and 18, which the vertex stage all sees. The
    /// fragment stage sees all but binding 18.
    /// </summary>
    public const uint FrameSetStorageBuffers = 10;

    /// <summary>
    /// The storage buffers of the deform set: the region's window, the deform vertices, the deltas, the pose rows, the job
    /// table and this frame's kept positions. At most <see cref="FrameSetStorageBuffers"/>, which every device that the
    /// renderer accepts offers a stage, because the scene layout needs that many.
    /// </summary>
    public const uint DeformSetStorageBuffers = 6;

    /// <summary>The binding of the motion rows in the frame set.</summary>
    public const uint MotionsBinding = 17;

    /// <summary>The binding of the last drawn frame's kept positions in the frame set.</summary>
    public const uint KeptPositionsBinding = 18;

    /// <summary>The binding of the frame set that holds the LTC table of the rectangle lights (brdf.glsl, ltcTable).</summary>
    public const uint LtcTableBinding = 19;

    /// <summary>
    /// The binding of the frame set that holds the blue-noise mask for the compute stage: the reflection rays'
    /// (screen_trace.glsl), contact occlusion's slices and steps (contact_occlusion.comp) and the specular short-history
    /// fix's turns (accumulate_spatial.comp), each as blueNoiseMask.
    /// </summary>
    public const uint BlueNoiseBinding = 20;

    /// <summary>
    /// The binding of the post set that holds the blue-noise mask for the output's dither (tonemap.glsl, blueNoiseMask). The
    /// frame set's binding of the mask is for the compute stage only, because the fragment stages of the scene layouts
    /// already see 16 sampled images, the spec's least.
    /// </summary>
    public const uint PostMaskBinding = 3;

    /// <summary>The binding of this frame's kept positions in the deform set.</summary>
    public const uint DeformKeptPositionsBinding = 5;

    /// <summary>
    /// The levels sets of the largest map in each generation of its images (<see cref="EnvironmentChain.Capacities"/>):
    /// one per dispatch of the downsample of its radiance map and of its eye-independent light cube, one per dispatch of
    /// its specular map, and one for its irradiance cube.
    /// </summary>
    private static readonly uint EnvironmentLevelsSets = (uint)(
        (
            2 * PrefilterLevels.DownsampleDispatches(PrefilterLevels.RadianceLevels(EnvironmentMapSetting.MaxFaceSize))
            + PrefilterLevels.Dispatches(PrefilterLevels.Count(EnvironmentMapSetting.MaxFaceSize))
            + 1
        ) * EnvironmentChain.Capacities
    );

    /// <summary>The environment prefilter sets: one for each generation of the maps' images.</summary>
    private static readonly uint EnvironmentPrefilterSets = (uint)EnvironmentChain.Capacities;

    private readonly VulkanDevice device;

    // No handle until the constructor makes the pools, so a Dispose after a refused device destroys none.
    private readonly SetPool pool = new(default, new PoolPlan());
    private readonly SetPool texturePool = new(default, new PoolPlan());

    /// <summary>The descriptors that device limits bound in each set layout that this object made, by handle.</summary>
    private readonly Dictionary<ulong, LimitedDescriptors> setDescriptors = [];

    /// <summary>The descriptors that device limits bound in each pipeline layout that this object made, by handle.</summary>
    private readonly Dictionary<ulong, LimitedDescriptors> layoutDescriptors = [];

    /// <summary>The descriptors of each type in each set layout that this object made, as a pool counts them, by handle.</summary>
    private readonly Dictionary<ulong, Dictionary<DescriptorType, uint>> setSizes = [];

    /// <param name="glowLevels">The bloom levels, 0 without bloom: the pool holds one glow source set more than that.</param>
    /// <param name="historyMode">
    /// The renderer's specular history: the light-change age of a precise history adds the light-age records and the two
    /// samples' ages to the screen tracer set, and the signal's sample age to every signal set.
    /// </param>
    /// <param name="instrumentation">The renderer's instrumentation of the specular history, which adds its images.</param>
    /// <exception cref="ArgumentException">
    /// The diagnostic or the accumulation trace is on with the original half-precision history.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// A stage of a pipeline layout sees more storage buffers, storage images or sampled images than the device lets one
    /// stage see (<see cref="LimitedDescriptors.Problem"/>).
    /// </exception>
    public DescriptorLayouts(
        VulkanDevice device,
        int framesInFlight,
        int glowLevels,
        SpecularHistoryMode historyMode = SpecularHistoryMode.PreciseUncapped,
        HistoryInstrumentation instrumentation = HistoryInstrumentation.None
    )
    {
        if (instrumentation != HistoryInstrumentation.None && !historyMode.KeepsLightAge)
            throw new ArgumentException(
                $"TERTIUS_REFLECTION_HISTORY_AGREEMENT={instrumentation} needs a precise specular history, not TERTIUS_SPECULAR_HISTORY=original."
            );
        this.device = device;
        HistoryMode = historyMode;
        Instrumentation = instrumentation;

        LinearClampSampler = CreateLevelZeroSampler(Filter.Linear, "linear clamp sampler");
        EnvironmentSampler = CreateTrilinearClampSampler("environment sampler");

        FrameSet = CreateFrameSetLayout(LinearClampSampler, EnvironmentSampler);
        TextureSet = CreateTextureSetLayout();
        ShadowSampler = CreateShadowSampler();
        GBufferSet = CreateGBufferSetLayout(ShadowSampler);
        PostSet = CreatePostSetLayout(LinearClampSampler);
        GlowSourceSet = CreateImagesLayout(images: 1, sampler: LinearClampSampler, name: "glow source set");
        GlowHistorySet = CreateImagesLayout(images: 6, sampler: LinearClampSampler, name: "glow history set");
        AtlasSampler = CreateTrilinearClampSampler("impostor atlas sampler");
        AtlasSet = CreateImagesLayout(images: 2, sampler: AtlasSampler, name: "impostor atlas set");
        FaceSurfaceSet = CreateFaceSurfaceSetLayout();

        (MeterSet, ExposureSet) = CreateExposureSetLayouts();
        (EnvironmentPrefilterSet, EnvironmentLevelsSet) = CreateEnvironmentSetLayouts(EnvironmentSampler);
        PixelSlabSet = CreatePixelSlabSetLayout();
        DeformSet = CreateDeformSetLayout();
        ScatterSet = CreateScatterSetLayout();
        ShadowBoundsSet = CreateShadowBoundsSetLayout();
        KeyFillTilesSet = CreateKeyFillTilesSetLayout();

        // The temporal lighting's sets.
        SurfaceTestSet = CreateSurfaceTestSetLayout();
        ContactOcclusionSet = CreateContactOcclusionSetLayout();
        SunShadowSet = CreateStorageImagesLayout(images: SunShadowStorageImages, name: "sun shadow set");
        LocalShadowRaySet = CreateStorageImagesLayout(
            images: LocalShadowRayPass.StorageImageCount,
            name: "local shadow ray set"
        );
        ScreenProbeSet = CreateScreenProbeSetLayout();
        (SignalSet, LightSet) = CreateTemporalSetLayouts();
        ScreenTraceSet = CreateScreenTraceSetLayout();

        (SceneLayout, ImpostorLayout, CompositeLayout, OverlayLayout, PostLayout, BloomLayout) =
            CreateGraphicsLayouts();
        BloomHistoryLayout = CreatePipelineLayout(
            sets: [FrameSet, GlowSourceSet, GlowHistorySet],
            push: new(ShaderStageFlags.FragmentBit, 0, (uint)Unsafe.SizeOf<BloomPushConstants>()),
            name: "bloom history layout"
        );
        FaceLightLayout = CreateFaceLightLayout();
        (ExposureLayout, EnvironmentPrefilterLayout, PixelSlabLayout, DeformLayout, ScatterLayout, ShadowBoundsLayout) =
            CreateComputeLayouts();
        KeyFillTilesLayout = ComputeLayout<KeyFillTilesPushConstants>(
            sets: [KeyFillTilesSet],
            name: "key fill tiles layout"
        );

        FsrInputLayout = ComputeLayout<Extent2D>(sets: [FrameSet, MeterSet], name: "FSR input layout");

        (SurfaceTestLayout, AccumulateLayout, ScreenTraceLayout) = CreateTemporalLayouts();
        (ContactOcclusionLayout, ScreenProbeLayout) = CreateDiffuseLayouts();
        // The push constant is unused: every layout of a compute pass has one.
        SunShadowLayout = ComputeLayout<uint>(
            sets: [FrameSet, TextureSet, GBufferSet, SunShadowSet],
            name: "sun shadow layout"
        );
        LocalShadowRayLayout = ComputeLayout<LocalShadowRayPush>(
            sets: [FrameSet, TextureSet, GBufferSet, LocalShadowRaySet],
            name: "local shadow ray layout"
        );

        (pool, texturePool) = CreatePools(framesInFlight: (uint)framesInFlight, glowSourceSets: (uint)glowLevels + 1);
    }

    /// <summary>
    /// The temporal lighting's compute layouts: sets 0 to 2 and each one's own set 3, after the sets that they name.
    /// </summary>
    private (PipelineLayout SurfaceTest, PipelineLayout Accumulate, PipelineLayout Trace) CreateTemporalLayouts() =>
        (
            ComputeLayout<SurfaceTestPushConstants>(
                sets: [FrameSet, TextureSet, GBufferSet, SurfaceTestSet],
                name: "surface test layout"
            ),
            ComputeLayout<AccumulatePushConstants>(
                sets: [FrameSet, TextureSet, GBufferSet, SignalSet],
                name: "accumulate layout"
            ),
            ComputeLayout<ScreenTracePushConstants>(
                sets: [FrameSet, TextureSet, GBufferSet, ScreenTraceSet],
                name: "screen trace layout"
            )
        );

    /// <summary>The compute layouts of contact occlusion and the screen probes.</summary>
    private (PipelineLayout ContactOcclusion, PipelineLayout ScreenProbe) CreateDiffuseLayouts() =>
        (
            // The push constant is the draw's index since the last reset.
            ComputeLayout<uint>(
                sets: [FrameSet, TextureSet, GBufferSet, ContactOcclusionSet],
                name: "contact occlusion layout"
            ),
            ComputeLayout<ScreenProbePush>(
                sets: [FrameSet, TextureSet, GBufferSet, ScreenProbeSet],
                name: "screen probe layout"
            )
        );

    public DescriptorSetLayout FrameSet { get; }
    public DescriptorSetLayout TextureSet { get; }
    public DescriptorSetLayout GBufferSet { get; }
    public DescriptorSetLayout PostSet { get; }

    /// <summary>The one image that a draw of the bloom pass reads, with the linear clamp sampler.</summary>
    public DescriptorSetLayout GlowSourceSet { get; }

    /// <summary>
    /// The bloom source history of the last draw, the motion target, the history's source places and the G-buffer
    /// distance, which the prefilter under temporal upscaling reads, with the linear clamp sampler.
    /// </summary>
    public DescriptorSetLayout GlowHistorySet { get; }

    /// <summary>Set 0 of <see cref="ExposureLayout"/>: the HDR image and the G-buffer distance, for the compute stage.</summary>
    public DescriptorSetLayout MeterSet { get; }

    /// <summary>Set 1 of <see cref="ExposureLayout"/>: the histogram and the exposure buffer, for the compute stage.</summary>
    public DescriptorSetLayout ExposureSet { get; }

    /// <summary>
    /// Set 0 of <see cref="EnvironmentPrefilterLayout"/>: the radiance map and its sampler, the diffuse contributions,
    /// the eye-independent light cubes and the targets of the specular maps' eased levels (https://github.com/alexispurslane/tertius/wiki/environment-map, "Images and buffers").
    /// </summary>
    public DescriptorSetLayout EnvironmentPrefilterSet { get; }

    /// <summary>
    /// Set 1 of <see cref="EnvironmentPrefilterLayout"/>: four level views of one of the map's images, each of every map's
    /// layers (six per map), as storage images in bindings 0 to 3. A dispatch of the specular map writes them, a dispatch
    /// of the downsample reads binding 0 and writes the others, and the convolution of the irradiance cube writes binding 0.
    /// </summary>
    public DescriptorSetLayout EnvironmentLevelsSet { get; }

    /// <summary>
    /// Trilinear filtering over every level, clamped to the edge: the immutable sampler of the environment map's cubes,
    /// in the frame set (binding 13), which reads the specular map and the irradiance cube, and the prefilter set (binding
    /// 1). Vulkan filters a cube across its faces.
    /// </summary>
    public Sampler EnvironmentSampler { get; }

    /// <summary>
    /// The shadow map sampler: hardware PCF (linear filtering of GREATER_OR_EQUAL comparisons, so a receiver at least
    /// as near the light as the stored caster is lit), clamped to the edge.
    /// </summary>
    public Sampler ShadowSampler { get; }

    /// <summary>
    /// Linear filtering, clamped to the edge, one level and no anisotropy: the immutable sampler of the BRDF tables (frame
    /// set, binding 10), the post set (binding 2) and every glow source set (binding 1).
    /// </summary>
    public Sampler LinearClampSampler { get; }

    /// <summary>The impostor atlas: color and depth offset (2D arrays) and <see cref="AtlasSampler"/>.</summary>
    public DescriptorSetLayout AtlasSet { get; }

    /// <summary>Trilinear filtering, clamped to the edge, for the impostor atlas.</summary>
    public Sampler AtlasSampler { get; }

    /// <summary>
    /// The surface record of an environment face: one sampled array image for the fragment stage, which the face's light
    /// pass fetches without a sampler (Shaders/face_surface.glsl).
    /// </summary>
    public DescriptorSetLayout FaceSurfaceSet { get; }

    /// <summary>Sets 0 to 2 plus <see cref="DrawPushConstants"/> for the vertex and fragment stages.</summary>
    public PipelineLayout SceneLayout { get; }

    /// <summary>Sets 0 to 2 of <see cref="SceneLayout"/> and the light set, with the draw push constants, for the composite.</summary>
    public PipelineLayout CompositeLayout { get; }

    /// <summary>
    /// <see cref="SceneLayout"/> plus the atlas set as set 3, for impostor billboards. The two have the same push
    /// constants and sets 0 to 2, so binding set 3 with this layout keeps the scene sets bound.
    /// </summary>
    public PipelineLayout ImpostorLayout { get; }

    /// <summary>
    /// <see cref="SceneLayout"/> plus the face surface set as set 3, for the light pass of an environment face. It has
    /// the scene layout's push constant range and sets 0 to 2, so the scene sets stay bound under it.
    /// </summary>
    public PipelineLayout FaceLightLayout { get; }

    /// <summary>
    /// Sets 0 to 2, as in <see cref="SceneLayout"/>, plus <see cref="OutlinePushConstants"/> for the fragment stage, for
    /// the outline pass. Its push constants differ, so it is not compatible with <see cref="SceneLayout"/>: the pass binds
    /// the scene sets again with it.
    /// </summary>
    public PipelineLayout OverlayLayout { get; }

    /// <summary>The post set plus <see cref="ToneMapPushConstants"/>.</summary>
    public PipelineLayout PostLayout { get; }

    /// <summary>Converts scene radiance to the bounded exposed input that FSR consumes.</summary>
    public PipelineLayout FsrInputLayout { get; }

    /// <summary>The glow source set plus <see cref="BloomPushConstants"/>.</summary>
    public PipelineLayout BloomLayout { get; }

    /// <summary>
    /// The glow source set and the glow history set plus <see cref="BloomPushConstants"/>, for the prefilter under
    /// temporal upscaling.
    /// </summary>
    public PipelineLayout BloomHistoryLayout { get; }

    /// <summary>The meter set and the exposure set plus <see cref="ExposureAdaptPushConstants"/>, for both compute pipelines.</summary>
    public PipelineLayout ExposureLayout { get; }

    /// <summary>
    /// The prefilter set and the levels set of one dispatch, plus <see cref="EnvironmentPrefilterPushConstants"/>, for the
    /// radiance map's mips, the prefilter and the irradiance. So a pipeline needs four storage images, the four that
    /// every Vulkan device offers per stage.
    /// </summary>
    public PipelineLayout EnvironmentPrefilterLayout { get; }

    /// <summary>
    /// The back share, a sampled image (binding 0), and the pixel slabs, a storage image (binding 1), for the compute
    /// stage (Shaders/pixel_slab.comp).
    /// </summary>
    public DescriptorSetLayout PixelSlabSet { get; }

    /// <summary>Sets 0 to 2 of <see cref="SceneLayout"/> and the pixel slab set, with no push constants.</summary>
    public PipelineLayout PixelSlabLayout { get; }

    /// <summary>
    /// Set 3 of <see cref="ScatterLayout"/>: the diffuse image, the row image and the HDR image as storage images (bindings 0
    /// to 2), and the kernel as a uniform buffer (binding 3) (Shaders/skin_scatter.glsl).
    /// </summary>
    public DescriptorSetLayout ScatterSet { get; }

    /// <summary>Sets 0 to 2 of <see cref="SceneLayout"/> and the scatter set, with no push constants, for the scatter passes.</summary>
    public PipelineLayout ScatterLayout { get; }

    /// <summary>
    /// The set of <see cref="ShadowBoundsLayout"/>: the local shadow atlas as a sampled image (binding 0) and its bounds as
    /// a storage image (binding 1) (Shaders/shadow_bounds.comp).
    /// </summary>
    public DescriptorSetLayout ShadowBoundsSet { get; }

    /// <summary>The shadow bounds set and <see cref="ShadowBoundsPushConstants"/>, for the dispatch of each drawn tile's bounds.</summary>
    public PipelineLayout ShadowBoundsLayout { get; }

    /// <summary>
    /// The set of <see cref="KeyFillTilesLayout"/>: the corner pass's four candidate images as sampled images (bindings 0
    /// to 3) and the tile records as a storage buffer (binding 4), for the compute stage (Shaders/key_fill_tiles.comp).
    /// </summary>
    public DescriptorSetLayout KeyFillTilesSet { get; }

    /// <summary>The key fill tiles set and <see cref="KeyFillTilesPushConstants"/>, for the tile pass of key and fill.</summary>
    public PipelineLayout KeyFillTilesLayout { get; }

    /// <summary>The deform pass's one set: the region's window, the deform vertices, the morph deltas, the pose rows and the job table.</summary>
    public DescriptorSetLayout DeformSet { get; }

    /// <summary>The deform pass's layout: the deform set and the push constants of its one dispatch.</summary>
    public PipelineLayout DeformLayout { get; }

    /// <summary>
    /// Set 3 of <see cref="SurfaceTestLayout"/>: the last surface history (binding 0, sampled), as storage images the
    /// motion target (binding 1), this frame's surface history (binding 2), the surface test image (binding 3) and this
    /// frame's device depth (binding 4), and the last device depth (binding 5, sampled) (Shaders/surface_test.comp).
    /// </summary>
    public DescriptorSetLayout SurfaceTestSet { get; }

    /// <summary>Sets 0 to 2 of <see cref="SceneLayout"/>, the surface test set and <see cref="SurfaceTestPushConstants"/>.</summary>
    public PipelineLayout SurfaceTestLayout { get; }

    /// <summary>
    /// Set 3 of <see cref="ContactOcclusionLayout"/>: the pixel slabs (binding 0, sampled), and as storage
    /// images the surface test image (1), the motion target (2), the last frame's open share history (3), this frame's (4),
    /// the composite's open share (5) and this draw's fresh shares (6) (Shaders/contact_occlusion.comp).
    /// </summary>
    public DescriptorSetLayout ContactOcclusionSet { get; }

    /// <summary>Sets 0 to 2 of <see cref="SceneLayout"/>, the contact occlusion set and the draw index as a push constant.</summary>
    public PipelineLayout ContactOcclusionLayout { get; }

    /// <summary>
    /// Set 3 of <see cref="SunShadowLayout"/> (#325): as storage images for the compute stage, each pixel's hard result
    /// (binding 0), its filtered share (binding 1) and what each workgroup's tile holds (binding 2), one layer per
    /// cascaded light (Shaders/sun_shadow.glsl).
    /// </summary>
    public DescriptorSetLayout SunShadowSet { get; }

    /// <summary>Sets 0 to 2 of <see cref="SceneLayout"/> and the sun shadow set, for the trace and the filter of ray shadows.</summary>
    public PipelineLayout SunShadowLayout { get; }

    /// <summary>Set 3 of <see cref="LocalShadowRayLayout"/> (#15): local ray shadow storage images.</summary>
    public DescriptorSetLayout LocalShadowRaySet { get; }

    /// <summary>Sets 0 to 2 of <see cref="SceneLayout"/> and the local shadow ray set.</summary>
    public PipelineLayout LocalShadowRayLayout { get; }

    /// <summary>
    /// One part of a signal's images for its accumulation, all storage images for the compute stage: 0 the sample, 1 the
    /// slow history, 2 the last frame's fast history, 3 this frame's, 4 the scratch, 5 the surface test image and 6 the
    /// motion target (https://github.com/alexispurslane/tertius/wiki/temporal-renderer, "Images").
    /// </summary>
    public DescriptorSetLayout SignalSet { get; }

    /// <summary>
    /// The renderer's specular history, selected once per renderer. The layouts own it: the signal scratch and every
    /// signal read it from here, so their images always match the bindings of these layouts.
    /// </summary>
    public SpecularHistoryMode HistoryMode { get; }

    /// <summary>The instrumentation of the specular history, selected once with <see cref="HistoryMode"/>.</summary>
    public HistoryInstrumentation Instrumentation { get; }

    /// <summary>The light set: <see cref="LightSetImages"/> storage images for the fragment stage, which the composite reads.</summary>
    public DescriptorSetLayout LightSet { get; }

    /// <summary>Sets 0 to 2 of <see cref="SceneLayout"/>, the signal set and <see cref="AccumulatePushConstants"/>, for both dispatches of an accumulation.</summary>
    public PipelineLayout AccumulateLayout { get; }

    /// <summary>
    /// The images and lists of the screen tracer for the compute stage, in the bindings of screen_trace.glsl: from 2 on,
    /// the storage images, the own-ray list, the light age's images, the hit light and the sample's spread.
    /// </summary>
    public DescriptorSetLayout ScreenTraceSet { get; }

    /// <summary>Sets 0 to 2 of <see cref="SceneLayout"/>, the screen tracer set and <see cref="ScreenTracePushConstants"/>, for the tracer's four passes.</summary>
    public PipelineLayout ScreenTraceLayout { get; }

    /// <summary>
    /// The storage buffers, storage images and sampled images that each shader stage of <paramref name="layout"/> sees,
    /// outside the sets that are updated after bind: the counts that the device's per-stage limits bound.
    /// </summary>
    public LimitedDescriptors DescriptorsOf(PipelineLayout layout) => layoutDescriptors[layout.Handle];

    /// <summary>The descriptors of <paramref name="type"/> that a set of <paramref name="set"/> takes from its pool.</summary>
    internal uint SizeOf(DescriptorSetLayout set, DescriptorType type) => setSizes[set.Handle].GetValueOrDefault(type);

    /// <summary>The descriptors of <paramref name="type"/> that the shared pool holds.</summary>
    internal uint SharedPoolSizeOf(DescriptorType type) => pool.SizeOf(type);

    /// <summary>A set of <paramref name="layout"/> from the shared pool.</summary>
    internal DescriptorSet AllocateShared(DescriptorSetLayout layout) => Allocate(pool, layout, null);

    public DescriptorSet AllocateFrameSet() => AllocateShared(FrameSet);

    public DescriptorSet AllocateGBufferSet() => AllocateShared(GBufferSet);

    public DescriptorSet AllocatePostSet() => AllocateShared(PostSet);

    public DescriptorSet AllocateGlowSourceSet() => AllocateShared(GlowSourceSet);

    public DescriptorSet AllocateGlowHistorySet() => AllocateShared(GlowHistorySet);

    public DescriptorSet AllocateAtlasSet() => AllocateShared(AtlasSet);

    public DescriptorSet AllocateFaceSurfaceSet() => AllocateShared(FaceSurfaceSet);

    public DescriptorSet AllocateMeterSet() => AllocateShared(MeterSet);

    public DescriptorSet AllocateExposureSet() => AllocateShared(ExposureSet);

    public DescriptorSet AllocateEnvironmentPrefilterSet() => AllocateShared(EnvironmentPrefilterSet);

    public DescriptorSet AllocateEnvironmentLevelsSet() => AllocateShared(EnvironmentLevelsSet);

    public DescriptorSet AllocatePixelSlabSet() => AllocateShared(PixelSlabSet);

    public DescriptorSet AllocateDeformSet() => AllocateShared(DeformSet);

    public DescriptorSet AllocateScatterSet() => AllocateShared(ScatterSet);

    public DescriptorSet AllocateShadowBoundsSet() => AllocateShared(ShadowBoundsSet);

    public DescriptorSet AllocateKeyFillTilesSet() => AllocateShared(KeyFillTilesSet);

    public DescriptorSet AllocateSurfaceTestSet() => AllocateShared(SurfaceTestSet);

    public DescriptorSet AllocateContactOcclusionSet() => AllocateShared(ContactOcclusionSet);

    public DescriptorSet AllocateSunShadowSet() => AllocateShared(SunShadowSet);

    public DescriptorSet AllocateLocalShadowRaySet() => AllocateShared(LocalShadowRaySet);

    /// <summary>
    /// Set 3 of <see cref="ScreenProbeLayout"/> (issue #223): the surface test image (binding 0) and the motion target
    /// (binding 1), as storage images, by which the probes' per-pixel history reprojects.
    /// </summary>
    public DescriptorSetLayout ScreenProbeSet { get; }

    /// <summary>Sets 0 to 2 of <see cref="SceneLayout"/>, <see cref="ScreenProbeSet"/> and a <see cref="ScreenProbePush"/>.</summary>
    public PipelineLayout ScreenProbeLayout { get; }

    public DescriptorSet AllocateScreenProbeSet() => AllocateShared(ScreenProbeSet);

    public DescriptorSet AllocateSignalSet() => AllocateShared(SignalSet);

    public DescriptorSet AllocateLightSet() => AllocateShared(LightSet);

    public DescriptorSet AllocateScreenTraceSet() => AllocateShared(ScreenTraceSet);

    public DescriptorSet AllocateTextureSet()
    {
        uint count = TextureStore.Capacity;
        var variable = new DescriptorSetVariableDescriptorCountAllocateInfo
        {
            SType = StructureType.DescriptorSetVariableDescriptorCountAllocateInfo,
            DescriptorSetCount = 1,
            PDescriptorCounts = &count,
        };
        return Allocate(texturePool, TextureSet, &variable);
    }

    public void WriteBuffer(DescriptorSet set, uint binding, DescriptorType type, GpuBuffer buffer) =>
        WriteBuffer(set: set, binding: binding, type: type, buffer: buffer, offset: 0, range: Vk.WholeSize);

    /// <summary>Points <paramref name="binding"/> at <paramref name="range"/> bytes of <paramref name="buffer"/> from <paramref name="offset"/>.</summary>
    public void WriteBuffer(
        DescriptorSet set,
        uint binding,
        DescriptorType type,
        GpuBuffer buffer,
        ulong offset,
        ulong range
    )
    {
        var info = new DescriptorBufferInfo(buffer.Handle, offset, range);
        var write = new WriteDescriptorSet
        {
            SType = StructureType.WriteDescriptorSet,
            DstSet = set,
            DstBinding = binding,
            DescriptorCount = 1,
            DescriptorType = type,
            PBufferInfo = &info,
        };
        device.Vk.UpdateDescriptorSets(
            device: device.Device,
            descriptorWriteCount: 1,
            pDescriptorWrites: &write,
            descriptorCopyCount: 0,
            pDescriptorCopies: null
        );
    }

    public void WriteSampler(DescriptorSet set, uint binding, Sampler sampler)
    {
        var info = new DescriptorImageInfo(sampler, default, ImageLayout.Undefined);
        var write = new WriteDescriptorSet
        {
            SType = StructureType.WriteDescriptorSet,
            DstSet = set,
            DstBinding = binding,
            DescriptorCount = 1,
            DescriptorType = DescriptorType.Sampler,
            PImageInfo = &info,
        };
        device.Vk.UpdateDescriptorSets(
            device: device.Device,
            descriptorWriteCount: 1,
            pDescriptorWrites: &write,
            descriptorCopyCount: 0,
            pDescriptorCopies: null
        );
    }

    /// <summary>Writes a sampled image that shaders read in <see cref="ImageLayout.ShaderReadOnlyOptimal"/>.</summary>
    public void WriteImage(DescriptorSet set, uint binding, uint arrayElement, GpuImage image) =>
        WriteView(
            set: set,
            binding: binding,
            arrayElement: arrayElement,
            type: DescriptorType.SampledImage,
            view: image.View,
            layout: ImageLayout.ShaderReadOnlyOptimal
        );

    /// <summary>Writes a view of a sampled image that shaders read in <paramref name="layout"/>.</summary>
    public void WriteImage(DescriptorSet set, uint binding, ImageView view, ImageLayout layout) =>
        WriteView(
            set: set,
            binding: binding,
            arrayElement: 0,
            type: DescriptorType.SampledImage,
            view: view,
            layout: layout
        );

    /// <summary>Writes a storage image in the General layout.</summary>
    public void WriteStorageImage(DescriptorSet set, uint binding, GpuImage image) =>
        WriteStorageImage(set: set, binding: binding, view: image.View);

    /// <summary>Writes a view of a storage image in the General layout, such as one mip of an image.</summary>
    public void WriteStorageImage(DescriptorSet set, uint binding, ImageView view) =>
        WriteStorageImage(set: set, binding: binding, arrayElement: 0, view: view);

    /// <summary>Writes a view of a storage image in the General layout into one element of an array binding.</summary>
    public void WriteStorageImage(DescriptorSet set, uint binding, uint arrayElement, ImageView view) =>
        WriteView(
            set: set,
            binding: binding,
            arrayElement: arrayElement,
            type: DescriptorType.StorageImage,
            view: view,
            layout: ImageLayout.General
        );

    /// <summary>Writes the view of a combined image sampler whose sampler is immutable, read in <see cref="ImageLayout.ShaderReadOnlyOptimal"/>.</summary>
    public void WriteSampledView(DescriptorSet set, uint binding, ImageView view) =>
        WriteView(
            set: set,
            binding: binding,
            arrayElement: 0,
            type: DescriptorType.CombinedImageSampler,
            view: view,
            layout: ImageLayout.ShaderReadOnlyOptimal
        );

    /// <summary>Writes one image descriptor of <paramref name="type"/>.</summary>
    private void WriteView(
        DescriptorSet set,
        uint binding,
        uint arrayElement,
        DescriptorType type,
        ImageView view,
        ImageLayout layout
    )
    {
        var info = new DescriptorImageInfo(default, view, layout);
        var write = new WriteDescriptorSet
        {
            SType = StructureType.WriteDescriptorSet,
            DstSet = set,
            DstBinding = binding,
            DstArrayElement = arrayElement,
            DescriptorCount = 1,
            DescriptorType = type,
            PImageInfo = &info,
        };
        device.Vk.UpdateDescriptorSets(
            device: device.Device,
            descriptorWriteCount: 1,
            pDescriptorWrites: &write,
            descriptorCopyCount: 0,
            pDescriptorCopies: null
        );
    }

    /// <summary>A binding of one storage buffer.</summary>
    private static DescriptorSetLayoutBinding StorageBuffer(uint binding, ShaderStageFlags stages) =>
        new(binding: binding, descriptorType: DescriptorType.StorageBuffer, descriptorCount: 1, stageFlags: stages);

    /// <summary>A binding of one sampled image.</summary>
    private static DescriptorSetLayoutBinding Image(uint binding, ShaderStageFlags stages) =>
        new(binding: binding, descriptorType: DescriptorType.SampledImage, descriptorCount: 1, stageFlags: stages);

    /// <summary>A binding of one immutable sampler, which must outlive the creation of the layout.</summary>
    private static DescriptorSetLayoutBinding ImmutableSampler(
        uint binding,
        ShaderStageFlags stages,
        Sampler* sampler
    ) =>
        new(
            binding: binding,
            descriptorType: DescriptorType.Sampler,
            descriptorCount: 1,
            stageFlags: stages,
            pImmutableSamplers: sampler
        );

    /// <summary>
    /// The tone map's set: the HDR image (binding 0), bloom level 0 (1), <paramref name="sampler"/> as the immutable
    /// sampler (2), and the blue-noise mask (<see cref="PostMaskBinding"/>), all for the fragment stage.
    /// </summary>
    private DescriptorSetLayout CreatePostSetLayout(Sampler sampler) =>
        CreateLayout(
            bindings:
            [
                Image(binding: 0, stages: ShaderStageFlags.FragmentBit),
                Image(binding: 1, stages: ShaderStageFlags.FragmentBit),
                ImmutableSampler(binding: 2, stages: ShaderStageFlags.FragmentBit, sampler: &sampler),
                Image(binding: PostMaskBinding, stages: ShaderStageFlags.FragmentBit),
            ],
            name: "post set"
        );

    /// <summary>
    /// A layout of <paramref name="images"/> sampled images for the fragment stage, at bindings 0 on, and
    /// <paramref name="sampler"/> as the immutable sampler of the binding after them.
    /// </summary>
    private DescriptorSetLayout CreateImagesLayout(int images, Sampler sampler, string name)
    {
        Span<DescriptorSetLayoutBinding> bindings = stackalloc DescriptorSetLayoutBinding[images + 1];
        for (int i = 0; i < images; i++)
            bindings[i] = Image(binding: (uint)i, stages: ShaderStageFlags.FragmentBit);
        bindings[images] = ImmutableSampler(
            binding: (uint)images,
            stages: ShaderStageFlags.FragmentBit,
            sampler: &sampler
        );
        return CreateLayout(bindings: bindings, name: name);
    }

    /// <summary>
    /// The layout of the bindless textures. They live in their own set because only update-after-bind layouts may hold
    /// more than maxPerStageDescriptorSampledImages (256 on MoltenVK) descriptors.
    /// </summary>
    private DescriptorSetLayout CreateTextureSetLayout()
    {
        Span<DescriptorSetLayoutBinding> textures =
        [
            new(
                binding: 0,
                descriptorType: DescriptorType.SampledImage,
                descriptorCount: TextureStore.Capacity,
                // The screen probes' ray hits sample the base color maps (ray_hit.glsl), and under ray shadows the lit
                // puffs' vertex stage tests a cutout caster's coverage (shadow_rays.glsl, #325).
                stageFlags: ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit | ShaderStageFlags.ComputeBit
            ),
        ];
        DescriptorBindingFlags textureFlags =
            DescriptorBindingFlags.PartiallyBoundBit
            | DescriptorBindingFlags.VariableDescriptorCountBit
            | DescriptorBindingFlags.UpdateAfterBindBit;
        return CreateLayout(
            bindings: textures,
            name: "texture set",
            bindingFlags: [textureFlags],
            flags: DescriptorSetLayoutCreateFlags.UpdateAfterBindPoolBit
        );
    }

    /// <summary>
    /// The layout of the G-buffer set: five G-buffer images, the shadow cascades, <paramref name="shadowSampler"/> as an
    /// immutable sampler, the local shadow atlas, partially bound, the shading target, the sixth
    /// G-buffer image, at binding 10, the atlas's bounds, partially bound, the tile records of key and fill, a storage
    /// buffer, partially bound, at binding 9 the shares of the ray shadows (#325), partially bound, at binding 12 the
    /// motion target as a fragment-only storage image for transparent motion-mismatch reactivity (#401), at binding 13
    /// the surface test image as a fragment-only storage image for direct specular surface age (#413), partially bound,
    /// and at bindings 14 and 15 the local ray shadow hard mask and soft shares as fragment-only storage images (#15),
    /// partially bound.
    /// The sampler is immutable because portability implementations may not allow updating comparison sampler descriptors
    /// (VkPhysicalDevicePortabilitySubsetFeaturesKHR::mutableComparisonSamplers).
    /// </summary>
    private DescriptorSetLayout CreateGBufferSetLayout(Sampler shadowSampler)
    {
        const ShaderStageFlags graphics = ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit;
        // Compute shaders read the G-buffer: the pixel slabs, the screen tracer and the accumulator.
        const ShaderStageFlags shading = ShaderStageFlags.FragmentBit | ShaderStageFlags.ComputeBit;
        // The screen probes' hit lighting (issue #223) reads the cascades and the tiles in a compute shader.
        const ShaderStageFlags shadows = graphics | ShaderStageFlags.ComputeBit;
        Span<DescriptorSetLayoutBinding> gbuffer =
        [
            Image(binding: 0, stages: shading),
            Image(binding: 1, stages: shading),
            Image(binding: 2, stages: shading),
            Image(binding: 3, stages: shading),
            Image(binding: 4, stages: shading),
            // The vertex shader of the lit puffs samples the cascades once per puff, at its center.
            Image(binding: 5, stages: shadows),
            ImmutableSampler(binding: 6, stages: shadows, sampler: &shadowSampler),
            // The lit puffs sample the tiles in the vertex stage, as they do the cascades. The compute shaders that include
            // the lighting declare the atlas but never use it.
            Image(binding: ShadowAtlas.AtlasBinding, stages: shadows),
            // The screen tracer reads each pixel's surface, its model and its light mark included.
            Image(binding: RenderTargets.ShadingBinding, stages: shading),
            // Every stage that samples the tiles reads their bounds first.
            Image(binding: ShadowAtlas.BoundsBinding, stages: shadows),
            // The direct pass under key and fill reads its pixel's tile record.
            StorageBuffer(binding: KeyFillImages.TilesBinding, stages: ShaderStageFlags.FragmentBit),
            // The direct pass and the corner pass read each pixel's share of the cascaded lights under ray shadows (#325).
            Image(binding: SunShadowPass.SharesBinding, stages: shading),
            // Forward transparent shaders read background motion as a fragment-only storage image (#401).
            StorageImage(binding: RenderTargets.MotionBinding, stages: ShaderStageFlags.FragmentBit),
            // Direct lighting reads consecutive surface age from the surface test image (#413).
            StorageImage(binding: SurfaceHistory.TestBinding, stages: ShaderStageFlags.FragmentBit),
            // Direct lighting and key-fill corners read each pixel's hard local ray shadow mask (#15).
            StorageImage(binding: LocalShadowRayPass.MaskBinding, stages: ShaderStageFlags.FragmentBit),
            // Direct lighting and key-fill corners read each pixel's filtered soft local ray shadow shares (#15).
            StorageImage(binding: LocalShadowRayPass.SharesBinding, stages: ShaderStageFlags.FragmentBit),
        ];
        // The flags follow the bindings' order in the list.
        Span<DescriptorBindingFlags> flags = stackalloc DescriptorBindingFlags[gbuffer.Length];
        for (int i = 0; i < gbuffer.Length; i++)
            if (
                gbuffer[i].Binding
                is ShadowAtlas.AtlasBinding
                    or ShadowAtlas.BoundsBinding
                    or KeyFillImages.TilesBinding
                    or SunShadowPass.SharesBinding
                    or SurfaceHistory.TestBinding
                    or LocalShadowRayPass.MaskBinding
                    or LocalShadowRayPass.SharesBinding
            )
                flags[i] = DescriptorBindingFlags.PartiallyBoundBit;
        return CreateLayout(bindings: gbuffer, name: "g-buffer set", bindingFlags: flags);
    }

    /// <summary>The push range of the scene layout: <see cref="DrawPushConstants"/> in the vertex and fragment stages.</summary>
    private static PushConstantRange DrawPush =>
        new(ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit, 0, (uint)Unsafe.SizeOf<DrawPushConstants>());

    /// <summary>
    /// The layout of an environment face's light pass: sets 0 to 2 of the scene layout, the face's surface record as set
    /// 3, and the scene layout's push range. The equal sets and push range keep the scene's sets bound under it.
    /// </summary>
    private PipelineLayout CreateFaceLightLayout() =>
        CreatePipelineLayout(
            sets: [FrameSet, TextureSet, GBufferSet, FaceSurfaceSet],
            push: DrawPush,
            name: "face light layout"
        );

    /// <summary>The pipeline layouts of the graphics passes, after the set layouts that they hold.</summary>
    private (
        PipelineLayout Scene,
        PipelineLayout Impostor,
        PipelineLayout Composite,
        PipelineLayout Overlay,
        PipelineLayout Post,
        PipelineLayout Bloom
    ) CreateGraphicsLayouts()
    {
        PushConstantRange drawPush = DrawPush;
        ReadOnlySpan<DescriptorSetLayout> sceneSets = [FrameSet, TextureSet, GBufferSet, AtlasSet];
        PipelineLayout sceneLayout = CreatePipelineLayout(sets: sceneSets[..3], push: drawPush, name: "scene layout");
        PipelineLayout impostorLayout = CreatePipelineLayout(sets: sceneSets, push: drawPush, name: "impostor layout");
        PipelineLayout compositeLayout = CreatePipelineLayout(
            sets: [FrameSet, TextureSet, GBufferSet, LightSet],
            push: drawPush,
            name: "composite layout"
        );
        PipelineLayout overlayLayout = CreatePipelineLayout(
            sets: sceneSets[..3],
            push: new(ShaderStageFlags.FragmentBit, 0, (uint)Unsafe.SizeOf<OutlinePushConstants>()),
            name: "overlay layout"
        );
        PipelineLayout postLayout = CreatePipelineLayout(
            sets: [FrameSet, PostSet],
            push: new(ShaderStageFlags.FragmentBit, 0, (uint)Unsafe.SizeOf<ToneMapPushConstants>()),
            name: "post layout"
        );
        PipelineLayout bloomLayout = CreatePipelineLayout(
            sets: [FrameSet, GlowSourceSet],
            push: new(ShaderStageFlags.FragmentBit, 0, (uint)Unsafe.SizeOf<BloomPushConstants>()),
            name: "bloom layout"
        );
        return (sceneLayout, impostorLayout, compositeLayout, overlayLayout, postLayout, bloomLayout);
    }

    /// <summary>
    /// The pipeline layouts of the compute passes: the exposure, the environment map's prefilter, the pixel slabs, the
    /// deformation, the skin scatter and the shadow bounds.
    /// </summary>
    private (
        PipelineLayout Exposure,
        PipelineLayout EnvironmentPrefilter,
        PipelineLayout PixelSlab,
        PipelineLayout Deform,
        PipelineLayout Scatter,
        PipelineLayout ShadowBounds
    ) CreateComputeLayouts()
    {
        PipelineLayout exposure = ComputeLayout<ExposureAdaptPushConstants>(
            sets: [MeterSet, ExposureSet],
            name: "exposure layout"
        );
        PipelineLayout environmentPrefilter = ComputeLayout<EnvironmentPrefilterPushConstants>(
            sets: [EnvironmentPrefilterSet, EnvironmentLevelsSet],
            name: "environment prefilter layout"
        );
        PipelineLayout pixelSlab = CreatePipelineLayout(
            sets: [FrameSet, TextureSet, GBufferSet, PixelSlabSet],
            push: null,
            name: "pixel slab layout"
        );
        // The deform set alone, so its compute stage sees six storage buffers, within the ten that the scene layout
        // already needs of every device.
        PipelineLayout deform = ComputeLayout<DeformPushConstants>(sets: [DeformSet], name: "deform layout");
        PipelineLayout scatter = CreatePipelineLayout(
            sets: [FrameSet, TextureSet, GBufferSet, ScatterSet],
            push: null,
            name: "scatter layout"
        );
        PipelineLayout shadowBounds = ComputeLayout<ShadowBoundsPushConstants>(
            sets: [ShadowBoundsSet],
            name: "shadow bounds layout"
        );
        return (exposure, environmentPrefilter, pixelSlab, deform, scatter, shadowBounds);
    }

    /// <summary>A layout of <paramref name="sets"/> whose one push constant range is a <typeparamref name="TPush"/> for the compute stage.</summary>
    private PipelineLayout ComputeLayout<TPush>(ReadOnlySpan<DescriptorSetLayout> sets, string name)
        where TPush : unmanaged =>
        CreatePipelineLayout(
            sets: sets,
            push: new(ShaderStageFlags.ComputeBit, 0, (uint)Unsafe.SizeOf<TPush>()),
            name: name
        );

    /// <summary>
    /// The shared pool, which holds <paramref name="glowSourceSets"/> glow source sets, and the pool of the texture sets.
    /// Each pool's plan lists the layouts of the sets that it gives and how many sets of each, and the pool takes its
    /// sizes and its count of sets from the plan (issue #117). The screen tracer's sets exist even with the tracer off:
    /// they cost nothing per frame.
    /// </summary>
    private (SetPool Shared, SetPool Textures) CreatePools(uint framesInFlight, uint glowSourceSets)
    {
        uint frames = framesInFlight;
        var shared = new PoolPlan();
        void Plan(DescriptorSetLayout layout, uint sets) => shared.Add(layout, setSizes[layout.Handle], sets);
        Plan(FrameSet, frames);
        Plan(DeformSet, frames);
        Plan(GBufferSet, 1);
        Plan(PostSet, 1);
        Plan(AtlasSet, 1);
        Plan(FaceSurfaceSet, 1);

        Plan(MeterSet, 1);
        Plan(ExposureSet, 1);
        Plan(ScatterSet, 1);
        Plan(ShadowBoundsSet, 1);
        Plan(KeyFillTilesSet, 1);
        Plan(LightSet, 1);

        Plan(GlowSourceSet, glowSourceSets);
        Plan(GlowHistorySet, GlowHistorySets);
        Plan(EnvironmentPrefilterSet, EnvironmentPrefilterSets);
        Plan(EnvironmentLevelsSet, EnvironmentLevelsSets);

        Plan(PixelSlabSet, 1);
        Plan(SurfaceTestSet, SurfaceTestSets);
        Plan(ContactOcclusionSet, ContactOcclusionSets);
        Plan(SunShadowSet, 1);
        Plan(LocalShadowRaySet, 1);
        Plan(ScreenProbeSet, ScreenProbeSets);
        Plan(SignalSet, SignalSets);
        Plan(ScreenTraceSet, ScreenTraceSets);
        var textures = new PoolPlan();
        textures.Add(TextureSet, setSizes[TextureSet.Handle], frames);
        return (
            CreatePool(plan: shared, flags: 0, name: "descriptor pool"),
            CreatePool(
                plan: textures,
                flags: DescriptorPoolCreateFlags.UpdateAfterBindBit,
                name: "texture descriptor pool"
            )
        );
    }

    /// <summary>The layouts of the meter set and the exposure set, each with two bindings that the compute stage reads.</summary>
    private (DescriptorSetLayout Meter, DescriptorSetLayout Exposure) CreateExposureSetLayouts()
    {
        Span<DescriptorSetLayoutBinding> meter =
        [
            Image(binding: 0, stages: ShaderStageFlags.ComputeBit),
            Image(binding: 1, stages: ShaderStageFlags.ComputeBit),
            StorageImage(binding: 2),
            StorageImage(binding: 3),
        ];
        Span<DescriptorSetLayoutBinding> exposure =
        [
            new(
                binding: 0,
                descriptorType: DescriptorType.StorageBuffer,
                descriptorCount: 1,
                stageFlags: ShaderStageFlags.ComputeBit
            ),
            new(
                binding: 1,
                descriptorType: DescriptorType.StorageBuffer,
                descriptorCount: 1,
                stageFlags: ShaderStageFlags.ComputeBit
            ),
        ];
        return (
            CreateLayout(bindings: meter, name: "meter set"),
            CreateLayout(bindings: exposure, name: "exposure set")
        );
    }

    /// <summary>
    /// The layouts of the prefilter set (the radiance map, its sampler, the diffuse contributions and the eye-independent
    /// light cubes) and the levels set.
    /// </summary>
    private (DescriptorSetLayout Prefilter, DescriptorSetLayout Levels) CreateEnvironmentSetLayouts(
        Sampler environmentSampler
    )
    {
        Span<DescriptorSetLayoutBinding> prefilter =
        [
            Image(binding: 0, stages: ShaderStageFlags.ComputeBit),
            ImmutableSampler(binding: 1, stages: ShaderStageFlags.ComputeBit, sampler: &environmentSampler),
            StorageBuffer(binding: 2, stages: ShaderStageFlags.ComputeBit),
            // The eye-independent light cubes, which the irradiance pass convolves.
            Image(binding: 3, stages: ShaderStageFlags.ComputeBit),
            // The targets of the specular maps' eased levels.
            StorageBuffer(binding: 4, stages: ShaderStageFlags.ComputeBit),
        ];
        Span<DescriptorSetLayoutBinding> levels =
        [
            StorageImage(binding: 0),
            StorageImage(binding: 1),
            StorageImage(binding: 2),
            StorageImage(binding: 3),
        ];
        return (
            CreateLayout(bindings: prefilter, name: "environment prefilter set"),
            CreateLayout(bindings: levels, name: "environment levels set")
        );
    }

    /// <summary>The layout of the pixel slab set, whose bindings the compute stage reads.</summary>
    private DescriptorSetLayout CreatePixelSlabSetLayout()
    {
        Span<DescriptorSetLayoutBinding> bindings =
        [
            Image(binding: 0, stages: ShaderStageFlags.ComputeBit),
            StorageImage(binding: 1),
        ];
        return CreateLayout(bindings: bindings, name: "pixel slab set");
    }

    /// <summary>The layout of the deform set: <see cref="DeformSetStorageBuffers"/> storage buffers for the compute stage.</summary>
    private DescriptorSetLayout CreateDeformSetLayout()
    {
        Span<DescriptorSetLayoutBinding> bindings = stackalloc DescriptorSetLayoutBinding[(int)DeformSetStorageBuffers];
        for (uint binding = 0; binding < DeformSetStorageBuffers; binding++)
            bindings[(int)binding] = new(
                binding: binding,
                descriptorType: DescriptorType.StorageBuffer,
                descriptorCount: 1,
                stageFlags: ShaderStageFlags.ComputeBit
            );
        return CreateLayout(bindings: bindings, name: "deform set");
    }

    /// <summary>
    /// The layout of the scatter set: three storage images and the kernel's uniform buffer, for the compute stage. The
    /// diffuse image, binding 0, is also for the fragment stage, where the ambient pass adds to it.
    /// </summary>
    private DescriptorSetLayout CreateScatterSetLayout()
    {
        Span<DescriptorSetLayoutBinding> scatter =
        [
            StorageImage(binding: 0),
            StorageImage(binding: 1),
            StorageImage(binding: 2),
            new(
                binding: 3,
                descriptorType: DescriptorType.UniformBuffer,
                descriptorCount: 1,
                stageFlags: ShaderStageFlags.ComputeBit
            ),
        ];
        return CreateLayout(bindings: scatter, name: "scatter set");
    }

    /// <summary>
    /// The layout of the key fill tiles set: the four candidate images as sampled images and the tile records as a
    /// storage buffer, for the compute stage.
    /// </summary>
    private DescriptorSetLayout CreateKeyFillTilesSetLayout()
    {
        Span<DescriptorSetLayoutBinding> tiles =
        [
            Image(binding: 0, stages: ShaderStageFlags.ComputeBit),
            Image(binding: 1, stages: ShaderStageFlags.ComputeBit),
            Image(binding: 2, stages: ShaderStageFlags.ComputeBit),
            Image(binding: 3, stages: ShaderStageFlags.ComputeBit),
            StorageBuffer(binding: 4, stages: ShaderStageFlags.ComputeBit),
        ];
        return CreateLayout(bindings: tiles, name: "key fill tiles set");
    }

    /// <summary>The layout of the shadow bounds set: the atlas as a sampled image and its bounds as a storage image, for the compute stage.</summary>
    private DescriptorSetLayout CreateShadowBoundsSetLayout()
    {
        Span<DescriptorSetLayoutBinding> bounds =
        [
            Image(binding: 0, stages: ShaderStageFlags.ComputeBit),
            StorageImage(binding: 1),
        ];
        return CreateLayout(bindings: bounds, name: "shadow bounds set");
    }

    /// <summary>
    /// The layout of the surface test set: the last surface history and the last device depth as sampled images and four
    /// storage images, for the compute stage.
    /// </summary>
    private DescriptorSetLayout CreateFaceSurfaceSetLayout()
    {
        Span<DescriptorSetLayoutBinding> faceSurface = [Image(binding: 0, stages: ShaderStageFlags.FragmentBit)];
        return CreateLayout(bindings: faceSurface, name: "face surface set");
    }

    // The screen probes' set: the surface test image, the motion target, and contact occlusion's open share and
    // blockers' albedo (#308, #411).
    private DescriptorSetLayout CreateScreenProbeSetLayout()
    {
        Span<DescriptorSetLayoutBinding> probes =
        [
            StorageImage(binding: 0),
            StorageImage(binding: 1),
            StorageImage(binding: ScreenProbeSetOpenShareBinding),
            StorageImage(binding: ScreenProbeSetBlockerAlbedoBinding),
        ];
        return CreateLayout(bindings: probes, name: "screen probe set");
    }

    private DescriptorSetLayout CreateSurfaceTestSetLayout()
    {
        Span<DescriptorSetLayoutBinding> surface =
        [
            Image(binding: 0, stages: ShaderStageFlags.ComputeBit),
            StorageImage(binding: 1),
            StorageImage(binding: 2),
            StorageImage(binding: 3),
            StorageImage(binding: 4),
            Image(binding: 5, stages: ShaderStageFlags.ComputeBit),
        ];
        return CreateLayout(bindings: surface, name: "surface test set");
    }

    /// <summary>A set of <paramref name="images"/> storage images for the compute stage, at bindings 0 onward.</summary>
    private DescriptorSetLayout CreateStorageImagesLayout(uint images, string name)
    {
        Span<DescriptorSetLayoutBinding> bindings = stackalloc DescriptorSetLayoutBinding[(int)images];
        for (uint binding = 0; binding < images; binding++)
            bindings[(int)binding] = StorageImage(binding);
        return CreateLayout(bindings: bindings, name: name);
    }

    /// <summary>The layout of the contact occlusion set (<see cref="ContactOcclusionSet"/>).</summary>
    private DescriptorSetLayout CreateContactOcclusionSetLayout()
    {
        Span<DescriptorSetLayoutBinding> bindings =
        [
            Image(binding: 0, stages: ShaderStageFlags.ComputeBit),
            StorageImage(binding: 1),
            StorageImage(binding: 2),
            StorageImage(binding: 3),
            StorageImage(binding: 4),
            StorageImage(binding: 5),
            StorageImage(binding: 6),
            StorageImage(binding: 7),
        ];
        return CreateLayout(bindings: bindings, name: "contact occlusion set");
    }

    /// <summary>The layout of the screen tracer set (<see cref="ScreenTraceSet"/>).</summary>
    private DescriptorSetLayout CreateScreenTraceSetLayout()
    {
        const uint lists = ScreenTraceFirstBinding + ScreenTraceStorageImages;
        // The bindings before the hit light, which sits at ScreenTraceHitLightBinding.
        uint beforeHitLight = lists + ScreenTraceStorageBuffers + ScreenTraceAgeImages;
        Span<DescriptorSetLayoutBinding> bindings =
            stackalloc DescriptorSetLayoutBinding[
                (int)(beforeHitLight - ScreenTraceFirstBinding + ScreenTraceHitLightImages + ScreenTraceSpreadImages)
            ];
        int count = 0;
        for (uint binding = ScreenTraceFirstBinding; binding < lists; binding++)
            bindings[count++] = StorageImage(binding);
        for (uint binding = lists; binding < lists + ScreenTraceStorageBuffers; binding++)
            bindings[count++] = new(
                binding: binding,
                descriptorType: DescriptorType.StorageBuffer,
                descriptorCount: 1,
                stageFlags: ShaderStageFlags.ComputeBit
            );
        for (uint binding = lists + ScreenTraceStorageBuffers; binding < beforeHitLight; binding++)
            bindings[count++] = StorageImage(binding);
        bindings[count++] = StorageImage(ScreenTraceHitLightBinding);
        if (ScreenTraceSpreadImages > 0)
            bindings[count] = StorageImage(ScreenTraceSpreadBinding);
        return CreateLayout(bindings: bindings, name: "screen trace set");
    }

    /// <summary>The layouts of the signal set (<see cref="SignalSet"/>) and the light set (<see cref="LightSet"/>).</summary>
    private (DescriptorSetLayout Signal, DescriptorSetLayout Light) CreateTemporalSetLayouts()
    {
        Span<DescriptorSetLayoutBinding> signal =
            stackalloc DescriptorSetLayoutBinding[(int)(SignalSetImages + SignalSetSampledImages)];
        int count = 0;
        for (uint binding = 0; binding <= LastSignalBinding; binding++)
            if (SignalSetHolds(binding))
                signal[count++] = binding is 7 or 8
                    ? Image(binding: binding, stages: ShaderStageFlags.ComputeBit)
                    : StorageImage(binding);
        Span<DescriptorSetLayoutBinding> light = stackalloc DescriptorSetLayoutBinding[(int)LightSetImages + 2];
        for (uint binding = 0; binding < LightSetImages; binding++)
            light[(int)binding] = StorageImage(binding: binding, stages: ShaderStageFlags.FragmentBit);
        light[(int)LightSetImages] = StorageImage(
            binding: LightSetOpenShareBinding,
            stages: ShaderStageFlags.FragmentBit
        );
        light[(int)LightSetImages + 1] = StorageImage(
            binding: LightSetBlockerAlbedoBinding,
            stages: ShaderStageFlags.FragmentBit
        );
        return (CreateLayout(bindings: signal, name: "signal set"), CreateLayout(bindings: light, name: "light set"));
    }

    /// <summary>
    /// Whether this layout's signal set holds <paramref name="binding"/>: 0 to 10 always, 11 and 13 to 15 with the light age
    /// (the sample age and the spread box's images), and 12 with an instrumentation. Every signal shares the layout.
    /// </summary>
    private bool SignalSetHolds(uint binding) =>
        binding <= 10
        || binding is 11 or 13 or 14 or 15 && HistoryMode.KeepsLightAge
        || binding == 12 && Instrumentation != HistoryInstrumentation.None;

    /// <summary>A binding of one storage image for the compute stage.</summary>
    private static DescriptorSetLayoutBinding StorageImage(uint binding) =>
        StorageImage(binding, ShaderStageFlags.ComputeBit);

    /// <summary>A binding of one storage image for <paramref name="stages"/>.</summary>
    private static DescriptorSetLayoutBinding StorageImage(uint binding, ShaderStageFlags stages) =>
        new(binding: binding, descriptorType: DescriptorType.StorageImage, descriptorCount: 1, stageFlags: stages);

    private Sampler CreateShadowSampler()
    {
        var info = new SamplerCreateInfo
        {
            SType = StructureType.SamplerCreateInfo,
            MagFilter = Filter.Linear,
            MinFilter = Filter.Linear,
            MipmapMode = SamplerMipmapMode.Nearest,
            AddressModeU = SamplerAddressMode.ClampToEdge,
            AddressModeV = SamplerAddressMode.ClampToEdge,
            AddressModeW = SamplerAddressMode.ClampToEdge,
            CompareEnable = true,
            CompareOp = CompareOp.GreaterOrEqual,
            MinLod = 0f,
            MaxLod = 0f,
        };
        return device.Objects.Sampler(info, "shadow comparison sampler");
    }

    /// <summary>
    /// The layout of set 0, whose binding 10 holds <paramref name="linearClamp"/> and binding 13
    /// <paramref name="environment"/> as their immutable samplers. Bindings 12 and 14 are partially bound: they stay
    /// empty with the map off, as the bindless array's unused slots do (https://github.com/alexispurslane/tertius/wiki/environment-map, decision 29). Binding 15, the tile views, is partially bound too: it stays
    /// empty without the local shadow atlas. So is binding 18, the kept positions, which stays empty without the
    /// deformation.
    /// </summary>
    private DescriptorSetLayout CreateFrameSetLayout(Sampler linearClamp, Sampler environment)
    {
        const ShaderStageFlags graphics = ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit;
        // Compute shaders read these bindings: the pixel slabs, the screen tracer and the accumulator read the
        // frame constants, the tables and the exposure, and the screen probes' ray hits read the materials and the
        // material sampler (ray_hit.glsl).
        const ShaderStageFlags graphicsAndCompute = graphics | ShaderStageFlags.ComputeBit;
        const ShaderStageFlags shading = ShaderStageFlags.FragmentBit | ShaderStageFlags.ComputeBit;
        Span<DescriptorSetLayoutBinding> frame =
        [
            new(
                binding: 0,
                descriptorType: DescriptorType.UniformBuffer,
                descriptorCount: 1,
                stageFlags: graphicsAndCompute
            ),
            StorageBuffer(binding: 1, stages: graphics),
            StorageBuffer(binding: 2, stages: graphicsAndCompute),
            // The lights and their occluders, which the screen probes' hit lighting also reads (issue #223).
            StorageBuffer(binding: 3, stages: graphicsAndCompute),
            StorageBuffer(binding: 4, stages: graphicsAndCompute),
            new(binding: 5, descriptorType: DescriptorType.Sampler, descriptorCount: 1, stageFlags: graphicsAndCompute),
            StorageBuffer(binding: 6, stages: graphics),
            // The puff vertex shader fetches a particle's record, and the forward light pass a lit puff's place (issue #261).
            StorageBuffer(binding: 7, stages: ShaderStageFlags.VertexBit | ShaderStageFlags.ComputeBit),
            // The tables sit in the frame set because the impostor capture binds only sets 0 and 1.
            Image(binding: 8, stages: shading),
            Image(binding: 9, stages: shading),
            new(
                binding: 10,
                descriptorType: DescriptorType.Sampler,
                descriptorCount: 1,
                stageFlags: shading,
                pImmutableSamplers: &linearClamp
            ),
            StorageBuffer(binding: 11, stages: graphicsAndCompute),
            Image(binding: 12, stages: shading),
            // The lit puffs read the irradiance cube's mean in the vertex stage, through this sampler.
            ImmutableSampler(binding: 13, stages: graphicsAndCompute, sampler: &environment),
            Image(binding: 14, stages: graphicsAndCompute),
            // The lit puffs sample the tiles in the vertex stage. The reflections' compute shaders declare the views but
            // never use them.
            StorageBuffer(binding: ShadowAtlas.TileViewsBinding, stages: graphicsAndCompute),
            // The motion rows, which the G-buffer's vertex stage and the billboards' fragment stage read.
            StorageBuffer(binding: MotionsBinding, stages: graphics),
            // The last drawn frame's kept positions, which the G-buffer's vertex stage reads.
            StorageBuffer(binding: KeptPositionsBinding, stages: ShaderStageFlags.VertexBit),
            // The LTC table of the rectangle lights, which every pass that shades lights reads beside the other tables.
            Image(binding: LtcTableBinding, stages: shading),
            // The blue-noise mask, which only compute shaders read (the screen tracer and the accumulator's spatial
            // dispatch), so the fragment stages do not count it against maxPerStageDescriptorSampledImages.
            Image(binding: BlueNoiseBinding, stages: ShaderStageFlags.ComputeBit),
        ];
        // The numbers skip 16, so a binding's place in the list is not its number, and the flags follow the list.
        Span<DescriptorBindingFlags> flags = stackalloc DescriptorBindingFlags[frame.Length];
        for (int i = 0; i < frame.Length; i++)
            if (
                ((ReadOnlySpan<uint>)[12, 14, ShadowAtlas.TileViewsBinding, KeptPositionsBinding]).Contains(
                    frame[i].Binding
                )
            )
                flags[i] = DescriptorBindingFlags.PartiallyBoundBit;
        return CreateLayout(bindings: frame, name: "frame set", bindingFlags: flags);
    }

    /// <summary>Trilinear, clamped to the edge, over every level: the sampler of the impostor atlas and the environment map's cubes.</summary>
    private Sampler CreateTrilinearClampSampler(string name)
    {
        var info = new SamplerCreateInfo
        {
            SType = StructureType.SamplerCreateInfo,
            MagFilter = Filter.Linear,
            MinFilter = Filter.Linear,
            MipmapMode = SamplerMipmapMode.Linear,
            AddressModeU = SamplerAddressMode.ClampToEdge,
            AddressModeV = SamplerAddressMode.ClampToEdge,
            AddressModeW = SamplerAddressMode.ClampToEdge,
            MinLod = 0f,
            MaxLod = Vk.LodClampNone,
        };
        return device.Objects.Sampler(info, name);
    }

    /// <summary>A sampler of level 0 only, clamped to the edge, with no anisotropy.</summary>
    private Sampler CreateLevelZeroSampler(Filter filter, string name)
    {
        var info = new SamplerCreateInfo
        {
            SType = StructureType.SamplerCreateInfo,
            MagFilter = filter,
            MinFilter = filter,
            MipmapMode = SamplerMipmapMode.Nearest,
            AddressModeU = SamplerAddressMode.ClampToEdge,
            AddressModeV = SamplerAddressMode.ClampToEdge,
            AddressModeW = SamplerAddressMode.ClampToEdge,
            MinLod = 0f,
            MaxLod = 0f,
        };
        return device.Objects.Sampler(info, name);
    }

    /// <summary>
    /// The device's layout of <paramref name="bindings"/> (<see cref="DeviceObjects"/>), whose bindings carry
    /// <paramref name="bindingFlags"/>, one per binding such as partially bound, or none, made with <paramref name="flags"/>.
    /// </summary>
    private DescriptorSetLayout CreateLayout(
        ReadOnlySpan<DescriptorSetLayoutBinding> bindings,
        string name,
        ReadOnlySpan<DescriptorBindingFlags> bindingFlags = default,
        DescriptorSetLayoutCreateFlags flags = 0
    )
    {
        DescriptorSetLayout layout = device.Objects.SetLayout(
            bindings: bindings,
            bindingFlags: bindingFlags,
            flags: flags,
            name: name
        );
        bool updatedAfterBind = (flags & DescriptorSetLayoutCreateFlags.UpdateAfterBindPoolBit) != 0;
        var counts = default(LimitedDescriptors);
        foreach (DescriptorSetLayoutBinding binding in bindings)
            counts = counts.With(binding: binding, updatedAfterBind: updatedAfterBind);
        setDescriptors[layout.Handle] = counts;
        setSizes[layout.Handle] = PoolPlan.DescriptorsOf(bindings);
        return layout;
    }

    /// <param name="push">The one push constant range, or null for a layout without push constants.</param>
    private PipelineLayout CreatePipelineLayout(
        ReadOnlySpan<DescriptorSetLayout> sets,
        PushConstantRange? push,
        string name
    )
    {
        var counts = default(LimitedDescriptors);
        foreach (DescriptorSetLayout set in sets)
            counts = counts.Plus(setDescriptors[set.Handle]);
        // Before the layout exists: a layout above a per-stage limit breaks the valid usage of vkCreatePipelineLayout.
        if (counts.Problem(device.Properties.Limits) is { } problem)
        {
            Dispose();
            throw new NotSupportedException($"The {name}: {problem} ({device.DeviceName})");
        }
        PushConstantRange range = push ?? default;
        PipelineLayout layout = device.Objects.PipelineLayout(
            sets: sets,
            ranges: push is null ? [] : new ReadOnlySpan<PushConstantRange>(in range),
            name: name
        );
        layoutDescriptors[layout.Handle] = counts;
        return layout;
    }

    private SetPool CreatePool(PoolPlan plan, DescriptorPoolCreateFlags flags, string name)
    {
        DescriptorPoolSize[] sizes = plan.Sizes();
        fixed (DescriptorPoolSize* p = sizes)
        {
            var info = new DescriptorPoolCreateInfo
            {
                SType = StructureType.DescriptorPoolCreateInfo,
                Flags = flags,
                MaxSets = plan.MaxSets,
                PoolSizeCount = (uint)sizes.Length,
                PPoolSizes = p,
            };
            device
                .Vk.CreateDescriptorPool(
                    device: device.Device,
                    pCreateInfo: &info,
                    pAllocator: null,
                    pDescriptorPool: out DescriptorPool created
                )
                .Check("vkCreateDescriptorPool");
            device.SetName(ObjectType.DescriptorPool, created.Handle, name);
            return new SetPool(created, plan);
        }
    }

    /// <summary>
    /// A set of <paramref name="layout"/> from <paramref name="from"/>. The pool refuses a set past its plan's sets of the
    /// layout itself, because the spec lets a driver give a set past a pool's <c>maxSets</c> or past its size of a type,
    /// or refuse it (ARCHITECTURE.md, "Descriptor pools"). So no set takes descriptors that the plan counted for another.
    /// </summary>
    /// <exception cref="VulkanException">The pool holds no more sets of the layout, or the driver refused one.</exception>
    private DescriptorSet Allocate(SetPool from, DescriptorSetLayout layout, void* next)
    {
        // A layout that the plan forgot is a fault of this class: its sets would have no descriptors of their own.
        Contract.Requires(from.Plan.Holds(layout));
        uint given = from.GivenOf(layout);
        if (given == from.Plan.SetsOf(layout))
            throw new VulkanException("vkAllocateDescriptorSets", Result.ErrorOutOfPoolMemory);
        var info = new DescriptorSetAllocateInfo
        {
            SType = StructureType.DescriptorSetAllocateInfo,
            PNext = next,
            DescriptorPool = from.Handle,
            DescriptorSetCount = 1,
            PSetLayouts = &layout,
        };
        device.Vk.AllocateDescriptorSets(device.Device, &info, out DescriptorSet set).Check("vkAllocateDescriptorSets");
        from.Give(layout, given + 1);
        return set;
    }

    /// <summary>
    /// A descriptor pool, its plan, and the sets of each layout that it gave. No set returns to it, because no pool frees
    /// single sets.
    /// </summary>
    private sealed class SetPool(DescriptorPool handle, PoolPlan plan)
    {
        private readonly Dictionary<ulong, uint> given = [];

        public DescriptorPool Handle { get; } = handle;

        public PoolPlan Plan { get; } = plan;

        /// <summary>The descriptors of <paramref name="type"/> that the pool holds.</summary>
        public uint SizeOf(DescriptorType type)
        {
            uint size = 0;
            foreach (DescriptorPoolSize poolSize in Plan.Sizes())
                if (poolSize.Type == type)
                    size += poolSize.DescriptorCount;
            return size;
        }

        /// <summary>The sets of <paramref name="layout"/> that the pool gave.</summary>
        public uint GivenOf(DescriptorSetLayout layout) => given.GetValueOrDefault(layout.Handle);

        /// <summary>Records that the pool gave <paramref name="sets"/> sets of <paramref name="layout"/> in all.</summary>
        public void Give(DescriptorSetLayout layout, uint sets) => given[layout.Handle] = sets;
    }

    public void Dispose()
    {
        Vk vk = device.Vk;
        // Destroying a pool frees its sets.
        vk.DestroyDescriptorPool(device.Device, pool.Handle, null);
        vk.DestroyDescriptorPool(device.Device, texturePool.Handle, null);

        // The device owns the layouts and the samplers (DeviceObjects).
    }
}

/// <summary>
/// The descriptors of a set layout or a pipeline layout that the device's per-stage limits bound: the storage buffers,
/// storage images and sampled images that each shader stage sees, outside the sets that are updated after bind.
/// </summary>
internal readonly record struct LimitedDescriptors(
    PerStageCounts StorageBuffers,
    PerStageCounts StorageImages,
    PerStageCounts SampledImages
)
{
    /// <summary>
    /// These descriptors and those of <paramref name="binding"/>. The descriptors of a set that is
    /// <paramref name="updatedAfterBind"/> count against the update-after-bind limits instead, so they do not count here.
    /// </summary>
    public LimitedDescriptors With(in DescriptorSetLayoutBinding binding, bool updatedAfterBind) =>
        updatedAfterBind
            ? this
            : binding.DescriptorType switch
            {
                DescriptorType.StorageBuffer => this with
                {
                    StorageBuffers = StorageBuffers.Plus(binding.StageFlags, binding.DescriptorCount),
                },
                DescriptorType.StorageImage => this with
                {
                    StorageImages = StorageImages.Plus(binding.StageFlags, binding.DescriptorCount),
                },
                DescriptorType.SampledImage or DescriptorType.CombinedImageSampler => this with
                {
                    SampledImages = SampledImages.Plus(binding.StageFlags, binding.DescriptorCount),
                },
                _ => this,
            };

    /// <summary>These descriptors and <paramref name="other"/>, stage by stage.</summary>
    public LimitedDescriptors Plus(LimitedDescriptors other) =>
        new(
            StorageBuffers: StorageBuffers.Plus(other.StorageBuffers),
            StorageImages: StorageImages.Plus(other.StorageImages),
            SampledImages: SampledImages.Plus(other.SampledImages)
        );

    /// <summary>
    /// Why a device with <paramref name="limits"/> cannot make a pipeline layout with these descriptors, or null when it
    /// can: one stage sees more of a type than the device's maxPerStageDescriptor limit of that type. Vulkan guarantees
    /// only 4 storage buffers, 4 storage images and 16 sampled images (ARCHITECTURE.md, "Required device features").
    /// </summary>
    public string? Problem(in PhysicalDeviceLimits limits) =>
        Above(StorageBuffers.Most, limits.MaxPerStageDescriptorStorageBuffers, "storage buffers")
        ?? Above(StorageImages.Most, limits.MaxPerStageDescriptorStorageImages, "storage images")
        ?? Above(SampledImages.Most, limits.MaxPerStageDescriptorSampledImages, "sampled images");

    private static string? Above(uint count, uint limit, string descriptors) =>
        count > limit
            ? $"a shader stage sees {count} {descriptors}, above the device's limit of {limit} {descriptors} in a stage."
            : null;
}

/// <summary>The descriptors of one type that the vertex, fragment and compute stages each see.</summary>
internal readonly record struct PerStageCounts(uint Vertex, uint Fragment, uint Compute)
{
    /// <summary>The most that one stage sees.</summary>
    public uint Most => Math.Max(Vertex, Math.Max(Fragment, Compute));

    /// <summary>These and <paramref name="count"/> more for each of <paramref name="stages"/>.</summary>
    public PerStageCounts Plus(ShaderStageFlags stages, uint count) =>
        new(
            Vertex: Vertex + ((stages & ShaderStageFlags.VertexBit) != 0 ? count : 0),
            Fragment: Fragment + ((stages & ShaderStageFlags.FragmentBit) != 0 ? count : 0),
            Compute: Compute + ((stages & ShaderStageFlags.ComputeBit) != 0 ? count : 0)
        );

    /// <summary>These and <paramref name="other"/>, stage by stage.</summary>
    public PerStageCounts Plus(PerStageCounts other) =>
        new(Vertex: Vertex + other.Vertex, Fragment: Fragment + other.Fragment, Compute: Compute + other.Compute);
}
