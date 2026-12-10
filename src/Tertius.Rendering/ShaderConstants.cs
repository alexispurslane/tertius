using System.Runtime.CompilerServices;
using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// The constants that the shading pipelines are made with, fixed for the renderer's life: Vulkan specialization
/// constants (https://github.com/alexispurslane/tertius/wiki/environment-map, decision 29). <see cref="GraphicsPipelineDesc.Constants"/> sets them on
/// both stages of a pipeline, and <see cref="ComputePipelineDesc.Constants"/> on its one stage.
/// </summary>
/// <param name="EnvironmentMap">True while the setting is <see cref="SceneEnvironmentMap"/>: the map is the ambient light.</param>
internal readonly record struct ShaderConstants(bool EnvironmentMap)
{
    public bool MainView { get; init; }
    public bool NeighborLimitPrototype { get; init; }
    public bool ReflectionSharingPrototype { get; init; }

    public const uint NeighborLimitPrototypeId = 9;
    public const uint ReflectionSharingPrototypeId = 10;

    /// <summary>The constant_id of tileCornerMeans in shadows.glsl.</summary>
    public const uint TileCornerMeansId = 11;

    /// <summary>The constant_id of lightVolumeOn in screen_trace.glsl.</summary>
    public const uint LightVolumeOnId = 12;

    /// <summary>The constant_id of contactOcclusionOn in composite_pass.glsl.</summary>
    public const uint ContactOcclusionOnId = 13;

    /// <summary>The constant_id of contactOcclusionSlices in contact_occlusion.comp.</summary>
    public const uint ContactOcclusionSlicesId = 14;

    /// <summary>The constant_id of farStoreSize in environment_face.frag.</summary>
    public const uint FarStoreSizeId = 15;

    /// <summary>The constant_id of carriesFarLight in volume_sweep.comp.</summary>
    public const uint CarriesFarLightId = 16;

    /// <summary>
    /// True for the sweeps of the light volume's first bounce while the border has a far light: they carry it beside the near
    /// light (volume.glsl, THE FAR FIELD).
    /// </summary>
    public bool CarriesFarLight { get; init; }

    /// <summary>
    /// The far store's face size in texels, in the surface pipelines of an environment face that keep only the fragments of
    /// the far store (<see cref="FaceClip.FarStore"/>), and 0 in those that keep every fragment.
    /// </summary>
    public int FarStoreSize { get; init; }

    /// <summary>The constant_id of farPartsPerAxis in volume.glsl.</summary>
    public const uint FarPartsPerAxisId = 17;

    /// <summary>
    /// The parts per axis of each cone of the light volume's far light (<see cref="RendererOptions.FarLightPartsPerAxis"/>;
    /// volume.glsl, THE TURNED LINES). The shader's own default, 1, sweeps each cone whole.
    /// </summary>
    public int FarLightPartsPerAxis { get; init; } = 1;

    /// <summary>
    /// True under <see cref="ScreenTrace"/> and <see cref="RendererOptions.ContactOcclusion"/>: the composite multiplies each
    /// pixel's diffuse indirect light by its open share (<see cref="ContactOcclusionPass"/>).
    /// </summary>
    public bool ContactOcclusionOn { get; init; }

    /// <summary>
    /// The slices per pixel and draw of <see cref="ContactOcclusionPass"/>, from
    /// <see cref="RendererOptions.ContactOcclusionSlices"/>. The shader's own default is
    /// <see cref="RendererOptions.DefaultContactOcclusionSlices"/>.
    /// </summary>
    public int ContactOcclusionSlices { get; init; } = RendererOptions.DefaultContactOcclusionSlices;

    /// <summary>
    /// True when the directional light volume is active so the screen tracer applies its environment transmission on
    /// off-screen misses and its local indirect light on hits.
    /// </summary>
    public bool LightVolumeOn { get; init; }

    /// <summary>
    /// True when the filter of a local shadow tile reads sixteen corner means, false when it reads nine gathers
    /// (<see cref="LocalShadowReads"/>). The renderer sets it for every shading pipeline from its atlas's reads on its
    /// driver. A pipeline with constants of its own keeps the gathers, which give the same shadow.
    /// </summary>
    public bool TileCornerMeans { get; init; }

    /// <summary>The constant_id of environmentMapOn in environment.glsl.</summary>
    public const uint EnvironmentMapId = 0;

    /// <summary>The constant_id of cutoutAlpha in material.glsl.</summary>
    public const uint CutoutAlphaId = 1;

    /// <summary>The constant_id of scatterTapsPerSide in subsurface.glsl.</summary>
    public const uint ScatterTapsPerSideId = 2;

    /// <summary>The constant_id of dropsFibers in frame.glsl.</summary>
    public const uint DropsFibersId = 3;

    /// <summary>The constant_id of maxTraceRoughness in temporal.glsl.</summary>
    public const uint MaxTraceRoughnessId = 5;

    /// <summary>The constant_id of screenTraceOn in temporal.glsl.</summary>
    public const uint ScreenTraceOnId = 6;

    /// <summary>The constant_id of bothFaces in back_face.glsl.</summary>
    public const uint BothFacesId = 7;

    /// <summary>The constant_id of mainView in material.glsl.</summary>
    public const uint MainViewId = 8;

    /// <summary>
    /// True in the cutout pipeline of an opaque pass, whose material sample discards a texel below its material's cutoff
    /// (https://github.com/alexispurslane/tertius/wiki/skin-and-hair, "The cutout test"); false in the solid pipelines, which keep their early depth writes.
    /// </summary>
    public bool CutoutAlpha { get; init; }

    /// <summary>
    /// True when the pipeline's shaders drop the code that shades a fiber: the hair branch of the material sample and the
    /// fiber's light loop (https://github.com/alexispurslane/tertius/wiki/skin-and-hair, "Cost"). A pipeline that sets it must never draw a hair material,
    /// which would then shade as a surface. Only the one-sided variant of a <see cref="SidedPipeline"/> sets it: only a
    /// hair material draws both sides (<see cref="MaterialStore.DrawsBothSides"/>), so no hair material reaches that
    /// variant.
    /// </summary>
    public bool DropsFibers { get; init; }

    /// <summary>
    /// The skin scatter's taps per side (https://github.com/alexispurslane/tertius/wiki/skin-and-hair, "The two passes"), which only
    /// <see cref="SkinScatterPass"/> sets, from <see cref="ScatterImages.Setting"/>. Every other pipeline keeps
    /// <see cref="NoSubsurface"/>: the direct pass chooses its shader by the diffuse image
    /// (<see cref="RenderTargets.Diffuse"/>) instead, and the ambient pass by the scatter images.
    /// </summary>
    public SubsurfaceSetting Subsurface { get; init; }

    /// <summary>The roughness where the composite and tracer switch fully to the environment.</summary>
    public float MaxTraceRoughness { get; init; } = ScreenTrace.Default.MaxRoughness;

    /// <summary>
    /// True in the back-face pass's pipelines of the runs whose both faces it draws (<see cref="BackFaceRuns.BothFaces"/>):
    /// a fragment at the front surface's own distance counts there, with the share 1.
    /// </summary>
    public bool BothFaces { get; init; }

    /// <summary>
    /// True under <see cref="ScreenTrace"/>, whose signals' slow histories the composite reads; false under <see
    /// cref="NoScreenTrace"/>, under which it computes the closed forms.
    /// </summary>
    public bool ScreenTraceOn { get; init; }

    /// <summary>
    /// The specialization info of <paramref name="constants"/>, filled into <paramref name="storage"/>, or null for a
    /// pipeline whose shaders declare none.
    /// </summary>
    public static unsafe SpecializationInfo* Specialization(ShaderConstants? constants, SpecializationStorage* storage)
    {
        if (constants is not { } values)
            return null;
        // VkBool32s, the type of a bool specialization constant, and an int, at the offsets of their entries. Without the
        // scatter no shader reads the taps per side, and 1 is the shader's own default. A shader that declares none of
        // these constants ignores their entries (the Vulkan spec, VkSpecializationMapEntry). Each row's value sits at the
        // offset of its index.
        int tapsPerSide = values.Subsurface switch
        {
            NoSubsurface => 1,
            SeparableSubsurface separable => separable.TapsPerSide,
        };
        ReadOnlySpan<(uint Id, uint Value)> rows =
        [
            (EnvironmentMapId, VkBool(values.EnvironmentMap)),
            (CutoutAlphaId, VkBool(values.CutoutAlpha)),
            (ScatterTapsPerSideId, (uint)tapsPerSide),
            (DropsFibersId, VkBool(values.DropsFibers)),
            (MaxTraceRoughnessId, BitConverter.SingleToUInt32Bits(values.MaxTraceRoughness)),
            (ScreenTraceOnId, VkBool(values.ScreenTraceOn)),
            (BothFacesId, VkBool(values.BothFaces)),
            (MainViewId, VkBool(values.MainView)),
            (NeighborLimitPrototypeId, VkBool(values.NeighborLimitPrototype)),
            (ReflectionSharingPrototypeId, VkBool(values.ReflectionSharingPrototype)),
            (TileCornerMeansId, VkBool(values.TileCornerMeans)),
            (LightVolumeOnId, VkBool(values.LightVolumeOn)),
            (ContactOcclusionOnId, VkBool(values.ContactOcclusionOn)),
            (ContactOcclusionSlicesId, (uint)values.ContactOcclusionSlices),
            (FarStoreSizeId, (uint)values.FarStoreSize),
            (CarriesFarLightId, VkBool(values.CarriesFarLight)),
            (FarPartsPerAxisId, (uint)values.FarLightPartsPerAxis),
        ];
        for (int i = 0; i < rows.Length; i++)
        {
            storage->Data[i] = rows[i].Value;
            storage->Entries[i] = new(rows[i].Id, (uint)(i * sizeof(uint)), sizeof(uint));
        }

        storage->Info = new()
        {
            MapEntryCount = (uint)rows.Length,
            PMapEntries = (SpecializationMapEntry*)&storage->Entries,
            DataSize = (nuint)(rows.Length * sizeof(uint)),
            PData = &storage->Data,
        };
        return &storage->Info;
    }

    /// <summary>The VkBool32 of <paramref name="value"/>: 1 or 0.</summary>
    private static uint VkBool(bool value) => value ? 1u : 0u;
}

/// <summary>
/// Storage for one pipeline's specialization: the values, their map entries, and the info that points at both. The method
/// that creates a pipeline holds one as a local, so the pointers stay valid until the pipeline exists.
/// </summary>
internal struct SpecializationStorage
{
    /// <summary>
    /// The number of constants: one per field of <see cref="ShaderConstants"/>, the subsurface setting's being its taps per
    /// side. <see cref="ShaderConstants.Specialization"/> writes one row per constant, and a row past this count throws.
    /// </summary>
    public const int Count = 17;

    public SpecializationValues Data;
    public SpecializationEntries Entries;
    public SpecializationInfo Info;
}

/// <summary>The values of <see cref="SpecializationStorage"/>, one 32-bit word per constant, in the order of their entries.</summary>
[InlineArray(SpecializationStorage.Count)]
internal struct SpecializationValues
{
    private uint first;
}

/// <summary>The map entries of <see cref="SpecializationStorage"/>.</summary>
[InlineArray(SpecializationStorage.Count)]
internal struct SpecializationEntries
{
    private SpecializationMapEntry first;
}
