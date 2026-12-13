# cutedit.py <shader dir>: #290 research, the significance cut of a slow history's length against its fast history.
# The rule lives in accumulate.glsl for both signals; the spread box's specular history is its only caller. Its
# threshold in standard errors of the fast history comes from parameters.clampSigmas, which the spread box leaves unused
# (env R290_CLAMP in the research tree).
import sys
d = sys.argv[1]
def edit(name, pairs):
    p = f'{d}/{name}'; s = open(p).read()
    for a, b in pairs:
        assert s.count(a) == 1, a; s = s.replace(a, b)
    open(p, 'w').write(s)
edit('accumulate.glsl', [("""// The fast cap of a pixel whose cap is `cap`.
float fastCapOf(float cap)
{
    return min(parameters.fastCap, cap);
}
""", """// The fast cap of a pixel whose cap is `cap`.
float fastCapOf(float cap)
{
    return min(parameters.fastCap, cap);
}

// #290 research: the significance cut of a slow history (any signal). The slow history's luminance `slow` and the fast
// history's `fast`, the fast history's standard error `fastError`, and `allowed`, the most difference that the fast
// history's error explains (sigmas standard errors plus any misregistration). Where the two differ by more, the slow
// history holds light that the fast one no longer sees, so its length falls by the square of allowed / difference, to
// `floorLength` at least: a difference of twice the allowance keeps a quarter of the length. Each further frame of the
// same difference cuts again, so a lasting change empties the old history within a few frames, and the cut stops once
// the slow history has moved within the allowance.
float significanceCut(float slow, float fast, float allowed, float historyLength, float floorLength)
{
    float difference = abs(slow - fast);
    if (!(difference > allowed) || historyLength <= floorLength)
        return historyLength;
    float share = allowed / difference;
    return max(floorLength, historyLength * share * share);
}
""")])
edit('accumulate_temporal.comp', [("""                slow.rgb = mix(slow.rgb, clamped, hitHold ? 1.0 : ClampPull);
""", """                slow.rgb = mix(slow.rgb, clamped, hitHold ? 1.0 : ClampPull);
                // #290 research: the significance cut against the fast history after this frame's sample, whose standard
                // error is one sample's deviation over the square root of its frames.
                float fastFrames = min(historyLength + 1.0, fastCapOf(cap));
                vec3 fastNext = fast + (sampled - fast) / fastFrames;
                float allowed = parameters.clampSigmas * deviations / sqrt(fastFrames) + misregistration;
                historyLength = significanceCut(luminance(slow.rgb), luminance(fastNext), allowed, historyLength,
                    fastCapOf(cap));
""")])
