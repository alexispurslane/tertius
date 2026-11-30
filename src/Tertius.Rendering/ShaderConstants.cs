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

    /// <summary>RESEARCH #74, never for merge: the constant_id of farDiffuseMode in volume_receive.glsl.</summary>
    public const uint FarDiffuseModeId = 15;

    /// <summary>
    /// RESEARCH #74, never for merge: TERTIUS_FAR_DIFFUSE. 0: off. 1 (A): an object of the near map takes its diffuse
    /// light from the map one frame farther out, times the volume's transmission. 2 (B): the same where a grid covers the
    /// pixel, and the near map's diffuse light for the part that no grid covers.
    /// </summary>
    public int FarDiffuseMode { get; init; }

    /// <summary>RESEARCH #74, never for merge: the constant_id of NeutralSourceShare in volume.glsl.</summary>
    public const uint GrayShareId = 16;

    /// <summary>
    /// RESEARCH #74, never for merge: TERTIUS_GRAY_SHARE, the volume's share of a gray source's bounce (#42's restraint),
    /// 0.02 on main.
    /// </summary>
    public float GrayShare { get; init; } = 0.02f;

    /// <summary>RESEARCH #74, never for merge: the constant_ids of TERTIUS_VOLUME_LEVEL, TERTIUS_READ_STANDOFF, TERTIUS_WALL_ACROSS.</summary>
    public const uint VolumeLevelOnlyId = 17,
        ReadStandOffId = 18,
        WallAcrossId = 19,
        FarDiffuseFloorId = 20,
        FaceDebugId = 21;

    /// <summary>RESEARCH #74, never for merge: what an environment face's light pass writes instead of its light
    /// (TERTIUS_FACE_DEBUG): 0 the light, 1 the diffuse part, 2 the highlight part, 3 the glow, 4 the base color and the
    /// roughness, 5 the place from the eye and the metallic share, 6 the shading normal and the reflectance.</summary>
    public int FaceDebug { get; init; }

    /// <summary>RESEARCH #74, never for merge: variant E's floor under d.a (TERTIUS_FAR_DIFFUSE_FLOOR, 0.06 by default).</summary>
    public float FarDiffuseFloor { get; init; } = 0.06f;

    /// <summary>RESEARCH #74, never for merge: the one level that a pixel reads at full weight, or -1 for main's shares.</summary>
    public int VolumeLevelOnly { get; init; } = -1;

    /// <summary>RESEARCH #74, never for merge: the volume read's place off the surface, in cells (0.45 on main).</summary>
    public float ReadStandOff { get; init; } = 0.45f;

    /// <summary>RESEARCH #74, never for merge: the layer rule's threshold (0.9 on main; above 1 the rule is off).</summary>
    public float WallAcross { get; init; } = 0.9f;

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
            (FarDiffuseModeId, (uint)values.FarDiffuseMode),
            (GrayShareId, BitConverter.SingleToUInt32Bits(values.GrayShare)),
            (VolumeLevelOnlyId, unchecked((uint)values.VolumeLevelOnly)),
            (ReadStandOffId, BitConverter.SingleToUInt32Bits(values.ReadStandOff)),
            (WallAcrossId, BitConverter.SingleToUInt32Bits(values.WallAcross)),
            (FarDiffuseFloorId, BitConverter.SingleToUInt32Bits(values.FarDiffuseFloor)),
            (FaceDebugId, (uint)values.FaceDebug),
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
    public const int Count = 21;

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
