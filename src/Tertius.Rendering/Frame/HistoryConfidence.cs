namespace Tertius.Rendering;

/// <summary>
/// The confidence rules of a signal's history (https://github.com/alexispurslane/tertius/wiki/bounce-light-confidence, section 13): whether a retained
/// deviation widens the clamp's box, or whether the spread of the sample's rays sets it. A built-in C# 15 union, so that
/// no box widens without a deviation to widen it by. The motion evidence that narrows a widened box again is no case: it
/// acts on every signal whose samples have a light age, because the sample age carries it (section 8). The default value
/// holds no case.
/// </summary>
internal union HistoryConfidence(WidenedBox, NarrowBox, SpreadBox);

/// <summary>
/// The bounce light's rules beside a light age: the retained deviation lives in the alpha of the fast history, and
/// <see cref="RetainedSigmas"/> of it widen the clamp's box where the pixel's block has no motion evidence in this draw
/// (https://github.com/alexispurslane/tertius/wiki/bounce-light-confidence, section 7).
/// </summary>
/// <param name="RetainedSigmas">The box's least half width, in retained deviations of the pixel's slow history.</param>
internal sealed record WidenedBox(float RetainedSigmas);

/// <summary>
/// The rules without a widened box: the clamp's box holds only the spread of the fast histories. Every signal without a
/// light age keeps it, because no evidence could narrow its box again, and so does a specular signal whose producer
/// writes no spread of its rays.
/// </summary>
internal sealed record NarrowBox;

/// <summary>
/// The reflections' rules beside a light age (ticket #268, ARCHITECTURE.md, "The reflections' spread box"). The temporal
/// dispatch filters each sample over the pixels of its surface around it, with an edge stop scaled by the spread of their
/// rays (<see cref="TemporalSignal.SampleSpread(int)"/>), and clamps the reprojected slow history into a box of
/// <see cref="SpreadSigmas"/> times that spread around the filtered sample. The spatial dispatch then neither fixes a short
/// history nor clamps: the filter already holds the neighbors' light. Its light evidence still acts.
/// </summary>
/// <param name="SpreadSigmas">The box's half width, in standard deviations of the filtered sample.</param>
internal sealed record SpreadBox(float SpreadSigmas);
