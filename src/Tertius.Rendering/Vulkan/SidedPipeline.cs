using Silk.NET.Vulkan;

namespace Tertius.Rendering;

/// <summary>
/// One pipeline of a pass that shades, in its two variants: one that culls back faces, for the one-sided materials, and
/// one that culls none, for the two-sided ones, hair (https://github.com/alexispurslane/tertius/wiki/skin-and-hair, "Both sides of a hair card"). Only
/// the two-sided variant shades a fiber (<see cref="ShaderConstants.DropsFibers"/>).
/// </summary>
internal readonly record struct SidedPipeline(Pipeline OneSided, Pipeline TwoSided)
{
    /// <summary>The variant that draws the materials of <paramref name="twoSided"/>.</summary>
    public Pipeline For(bool twoSided) => twoSided ? TwoSided : OneSided;

    /// <summary>
    /// The device's pipelines of both variants of <paramref name="desc"/>, whose own cull mode the one-sided variant
    /// keeps. The device owns them (<see cref="DeviceObjects"/>).
    /// </summary>
    public static SidedPipeline Create(VulkanDevice device, ShaderLibrary shaders, GraphicsPipelineDesc desc) =>
        new(
            OneSided: VariantOf(desc, twoSided: false).Get(device, shaders),
            TwoSided: VariantOf(desc, twoSided: true).Get(device, shaders)
        );

    /// <summary>
    /// The desc of the variant of <paramref name="desc"/> that draws the materials of <paramref name="twoSided"/>. The
    /// two-sided variant culls no face. The one-sided variant keeps the desc's cull mode, and its shaders drop the code
    /// that shades a fiber (<see cref="ShaderConstants.DropsFibers"/>). A desc without constants gives that variant the
    /// shaders' own defaults.
    /// </summary>
    internal static GraphicsPipelineDesc VariantOf(GraphicsPipelineDesc desc, bool twoSided) =>
        twoSided
            ? desc with
            {
                Name = desc.Name + " two-sided",
                CullMode = CullModeFlags.None,
            }
            : desc with
            {
                Constants = (desc.Constants ?? new ShaderConstants(EnvironmentMap: false)) with { DropsFibers = true },
            };
}
