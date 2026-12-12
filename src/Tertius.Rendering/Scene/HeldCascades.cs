using System.Numerics;

namespace Tertius.Rendering;

/// <summary>
/// The far cascades that the shadow map holds from the last submitted frame (#282, ARCHITECTURE.md, "Shadows"). The near
/// cascades, 0 and 1, of every set are drawn in every frame. The far cascades, 2 and 3, take turns: a frame holds the far
/// cascade that the last submitted frame drew and draws the other one, so every frame skips one far draw. A held layer
/// keeps the depth of that draw, and its cascade keeps the light direction, the box and the texels of that draw, moved by
/// the eye's step since then, because the matrices take positions relative to the eye. A lookup in a held layer therefore
/// finds what the draw put there, and a far shadow lags its caster by at most one frame.
/// </summary>
/// <remarks>
/// <para>A frame draws a far cascade instead of holding it when a hold would not cover what a draw covers: the last
/// submitted frame did not draw it (it held it, or drew no map), another light holds the set, the eye stepped into another
/// reference frame, this frame's fit has other texels (the lens changed), or this frame's slice of the view leaves the held
/// box with less clearance than the shadow filter's reach and the normal offset need, or the frame resets every history
/// (a camera cut, see <see cref="FrameHistory.PendingFrame.Reset"/>), after which the world that the layers hold may be
/// another one. A quick turn of the camera does
/// that, so a turning view draws every cascade, as before.</para>
/// <para><see cref="Hold"/> runs when the batcher fits the sets, before the far shadows count what each set draws.
/// <see cref="Drew"/> runs once the frame is submitted, so a frame that threw before its submission changes nothing.</para>
/// <para>Invariants, checked by <see cref="AssertInvariants"/> after <see cref="Drew"/>:</para>
/// <list type="bullet">
/// <item>Only far layers hold a record.</item>
/// <item>When both far layers of a set hold a record, the two name the same light, reference frame and eye: one frame
/// drew both.</item>
/// </list>
/// </remarks>
internal sealed class HeldCascades
{
    /// <summary>The first far cascade. The cascades before it are drawn in every frame.</summary>
    public const int FirstFar = 2;

    private const int Layers = ShadowCascades.MaxSets * ShadowCascades.Count;

    /// <summary>What each layer holds after the last submitted frame, when that frame drew it.</summary>
    private readonly Draw?[] records = new Draw?[Layers];

    /// <summary>The far layers that this frame draws, kept by <see cref="Drew"/> once it is submitted.</summary>
    private readonly Draw?[] drawing = new Draw?[Layers];

    /// <summary>One draw of a far layer: the light and the reference frame that it was drawn in, the eye's place, and the cascade.</summary>
    private readonly record struct Draw(
        Entity Light,
        long FrameId,
        Double3 Anchor,
        LightBasis Basis,
        ShadowCascade Cascade
    );

    /// <summary>Whether this frame resets every history, so that it holds no layer.</summary>
    private bool resets;

    /// <summary>
    /// Starts a frame: no layer is drawn in it yet. A frame that <paramref name="resets"/> every history
    /// (<see cref="FrameHistory.PendingFrame.Reset"/>) holds no layer.
    /// </summary>
    public void Begin(bool resets)
    {
        Array.Clear(drawing);
        this.resets = resets;
    }

    /// <summary>
    /// Holds at most one far cascade of <paramref name="set"/>, fitted for this frame in <paramref name="cascades"/>: a held
    /// one is replaced by its draw of the last submitted frame, moved by the eye's step. Returns the held layers, a bit per
    /// layer (<see cref="ShadowMap.Layer"/>).
    /// </summary>
    /// <param name="set">The cascade set.</param>
    /// <param name="light">The entity of the set's light.</param>
    /// <param name="frameId">The camera's reference frame (<see cref="RenderSnapshot.OriginFrameId"/>).</param>
    /// <param name="anchor">The origin of that frame relative to the eye (<see cref="ShadowCascades.Anchor"/>).</param>
    /// <param name="basis">The light space of this frame's fit.</param>
    /// <param name="cascades">This frame's fit of the set.</param>
    public int Hold(
        int set,
        Entity light,
        long frameId,
        Double3 anchor,
        in LightBasis basis,
        ref ShadowCascadeArray cascades
    )
    {
        int held = 0;
        for (int cascade = ShadowCascades.Count - 1; cascade >= FirstFar; cascade--)
        {
            int layer = ShadowMap.Layer(set, cascade);
            if (
                held == 0
                && !resets
                && records[layer] is { } before
                && before.Light == light
                && before.FrameId == frameId
                && before.Cascade.TexelSize == cascades[cascade].TexelSize
                && Carried(before, anchor) is var carried
                && Covers(carried: carried, basis: before.Basis, fit: cascades[cascade])
            )
            {
                cascades[cascade] = carried;
                held = 1 << layer;
            }
            else
                drawing[layer] = new(
                    Light: light,
                    FrameId: frameId,
                    Anchor: anchor,
                    Basis: basis,
                    Cascade: cascades[cascade]
                );
        }

        return held;
    }

    /// <summary>
    /// Keeps the far layers that the submitted frame <paramref name="scene"/> drew. A layer of a set that it did not draw,
    /// a held layer among them, holds nothing that a later frame may keep.
    /// </summary>
    public void Drew(PreparedScene scene)
    {
        int drawn = scene.CascadeSetCount * ShadowCascades.Count;
        for (int layer = 0; layer < Layers; layer++)
            records[layer] = layer < drawn ? drawing[layer] : null;
    }

    /// <summary>The cascade of <paramref name="before"/> for an eye whose frame origin is at <paramref name="anchor"/>.</summary>
    private static ShadowCascade Carried(in Draw before, Double3 anchor)
    {
        // A point fixed in the frame is at p now and was at p + step when the layer was drawn.
        var step = (before.Anchor - anchor).ToVector3();
        ShadowCascade carried = before.Cascade;
        carried.ViewProjection = Matrix4x4.CreateTranslation(step) * carried.ViewProjection;
        carried.Center -= before.Basis.ToLight(step);
        carried.SliceCenter -= step;
        return carried;
    }

    /// <summary>
    /// True when the box of <paramref name="carried"/>, in the light space <paramref name="basis"/> that drew it, holds the
    /// bounding sphere of this frame's slice (<paramref name="fit"/>) with the clearance of the shadow filter and the normal
    /// offset, as a fresh fit does (<see cref="ShadowCascades.MarginTexels"/>).
    /// </summary>
    private static bool Covers(in ShadowCascade carried, in LightBasis basis, in ShadowCascade fit)
    {
        Vector3 slice = basis.ToLight(fit.SliceCenter);
        float clearance = (ShadowBias.FilterClearanceTexels + ShadowBias.NormalOffsetTexels) * carried.TexelSize;
        float across = MathF.Max(MathF.Abs(slice.X - carried.Center.X), MathF.Abs(slice.Y - carried.Center.Y));
        return across + fit.Radius <= carried.HalfExtent - clearance
            && MathF.Abs(slice.Z - carried.Center.Z) + fit.Radius <= carried.DepthHalfRange;
    }

    internal void AssertInvariants()
    {
        for (int layer = 0; layer < Layers; layer++)
        {
            (int set, int cascade) = Math.DivRem(layer, ShadowCascades.Count);
            Contract.Invariant(cascade >= FirstFar || records[layer] is null);
            if (
                cascade == FirstFar
                && records[layer] is { } second
                && records[ShadowMap.Layer(set, FirstFar + 1)] is { } third
            )
                Contract.Invariant(
                    second.Light == third.Light && second.FrameId == third.FrameId && second.Anchor == third.Anchor
                );
        }
    }
}
