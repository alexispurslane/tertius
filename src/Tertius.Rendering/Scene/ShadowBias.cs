namespace Tertius.Rendering;

/// <summary>
/// The bias model of the cascades and the tiles (https://github.com/alexispurslane/tertius/wiki/local-light-shadows, decision 33,
/// ARCHITECTURE.md, "Shadow bias"). Each part scales with the texel size. The shading passes move each lookup along the
/// geometric normal, by <see cref="CascadeNormalOffsetTexels"/> in the cascades and <see cref="TileNormalOffsetTexels"/> in
/// the tiles. The local shadow pass draws the casters with <see cref="TileSlopeBias"/>, and the cascades add
/// <see cref="ConstantBiasTexels"/>. The maps keep <see cref="ShadowCascades.MarginTexels"/> and
/// <see cref="ShadowTiles.MarginTexels"/> free at their edges, which derive from <see cref="FilterClearanceTexels"/> and
/// their normal offset, as the faces' holding margin in shadows.glsl does.
/// </summary>
internal static class ShadowBias
{
    /// <summary>
    /// The casters' slope-scaled depth bias in the local shadow atlas, in multiples of their largest depth change per
    /// texel. Every tap of the filter compares against the receiver's own depth, and the filter compares texels up to its
    /// reach, <see cref="FilterReachTexels"/>, from the lookup along each texel axis, so the bias covers the receiver's
    /// slope along an axis. On a slope diagonal to the grid the corner texels can fall a little short (ARCHITECTURE.md,
    /// "Shadow bias"). A receiver-plane term in its place let a grazing light pass under a wall that stands on the receiver
    /// (ter-kn1d). Measured between acne and shadows that leave their casters
    /// (https://github.com/alexispurslane/tertius/wiki/local-light-shadows, decision 33). The cascades take none (#235).
    /// </summary>
    public const float TileSlopeBias = 2.5f;

    /// <summary>
    /// How far the shading passes move a tile's lookup along the geometric normal, in texels of the tile at the receiver's
    /// distance, times sin(angle to the light). The batcher writes it into the frame constants in every frame
    /// (shadowParams.y). The tiles' margin grows with it.
    /// </summary>
    public const float TileNormalOffsetTexels = 1f;

    /// <summary>
    /// How far the shading passes move a cascade's lookup along the geometric normal, in texels of the cascade, times
    /// sin(angle to the light) (#235). A lookup h above its receiver's plane clears the plane's taps d texels away when
    /// h is at least d sin(angle), so the offset covers the receiver's own slope over the filter's reach, and the cascades
    /// need no slope-scaled bias. That bias moved a caster that the light grazes back by 2.5 times its depth change per
    /// texel, up to half a meter in the first cascade's texels of 6 cm, past a receiver that touched a 10 cm wall from
    /// inside, so the light leaked into a closed room along its inner corners. Measured between acne and the shadow's step
    /// between two cascades: at 2.5, the filter's reach along an axis, lit ground under a sun whose slope runs diagonal to
    /// the texel grid showed acne (LitGroundHasNoAcne), and at 2.5 times the square root of 2, the reach of its corner
    /// taps, the shadow's edge stepped by 0.241 m at the first seam against a bound of 0.216 m
    /// (TheEdgeOfAShadowDoesNotStepWhereTwoCascadesMeet). The batcher writes it into the frame constants in every frame
    /// (shadowParams.w). The cascades' margin grows with it.
    /// </summary>
    public const float CascadeNormalOffsetTexels = 3f;

    /// <summary>
    /// The cascades' constant depth bias toward the light, in texels of depth, which every pass that samples the cascades
    /// adds (shadowParams.z). The tiles take none.
    /// </summary>
    public const float ConstantBiasTexels = 0.5f;

    /// <summary>
    /// How far the filter's taps compare from the lookup, in texels: the 5 × 5 texels around the lookup's texel, up to
    /// 2 texels from it. The maps' margins keep this clearance. shadows.glsl holds the same value
    /// as FilterClearanceTexels.
    /// </summary>
    public const float FilterClearanceTexels = FilterReachTexels - 0.5f;

    /// <summary>
    /// The reach of the shadow filter's taps from the lookup, in texels: 4 × 4 bilinear comparisons one texel apart, in
    /// the cascades and the tiles. The biases and the maps' margins are sized for it. The cascades put the filter's blur
    /// on the lit side of each edge (lightOutsideShadow in shadows.glsl).
    /// </summary>
    public const float FilterReachTexels = 2.5f;
}
