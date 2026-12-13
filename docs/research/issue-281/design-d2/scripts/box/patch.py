# patch.py <tree> [moment frames expression]: the box fix of #312 (research): the spread box's width from the moments of
# the filtered sample, measured over the history's run after reprojection, with the claimed spread in the hold.
import sys, re
tree = sys.argv[1]
frames = sys.argv[2] if len(sys.argv) > 2 else 'NoiseFrames'
p = tree + '/src/Tertius.Rendering/Shaders/accumulate_temporal.comp'
s = open(p).read()
def sub(old, new, count=1):
    global s
    assert s.count(old) == count, (old, s.count(old))
    s = s.replace(old, new)
sub('layout(set = 3, binding = 14, rg32f) uniform readonly image2D lastNoise;\nlayout(set = 3, binding = 15, rg32f) uniform writeonly image2D noiseHistory;',
    'layout(set = 3, binding = 14, rgba32f) uniform readonly image2D lastNoise;\nlayout(set = 3, binding = 15, rgba32f) uniform writeonly image2D noiseHistory;')
sub('// The most frames since motion that the noise history counts,',
    '// The frames over which the noise history\'s moments of the filtered sample average (#312): b holds the mean luminance\n// and a the mean squared luminance, over the run of frames since motion, after reprojection.\nconst float MomentFrames = ' + frames + ';\n\n// The most frames since motion that the noise history counts,')
sub('    vec2 noise = vec2(0.0);\n    if (keepsSpreadBox() && parameters.light == SpecularLight)',
    '    vec2 noise = vec2(0.0);\n    vec2 moments = vec2(0.0);\n    if (keepsSpreadBox() && parameters.light == SpecularLight)')
sub('        vec2 lastNoise2 = historyLength > 0.0 ? lastNoiseOf(places).rg : vec2(0.0);',
    '        vec4 lastNoise4 = historyLength > 0.0 ? lastNoiseOf(places) : vec4(0.0);\n        vec2 lastNoise2 = lastNoise4.rg;')
sub('            noise.r = noiseScale * sqrt(mix(lastShare * lastShare, spreadShare * spreadShare, weight));\n',
    '''            noise.r = noiseScale * sqrt(mix(lastShare * lastShare, spreadShare * spreadShare, weight));
            // The filtered sample's moments over the run of frames since motion (#312): a run restarts them where the
            // hold restarts, at a new history and after a ray hit a moved surface, so that the moments hold no frame of a
            // moved surface. They read the history's places, so a still surface under a moving eye keeps its run.
            float sampledLuminance = luminance(filtered.light);
            vec2 lastMoments = lastNoise4.ba;
#ifndef TERTIUS_SCENE_SPECULAR
            float momentRatio = historyRatio(exposureStops, historyStops);
            lastMoments *= vec2(momentRatio, momentRatio * momentRatio);
#endif
            moments = mix(lastMoments, vec2(sampledLuminance, sampledLuminance * sampledLuminance),
                1.0 / clamp(sinceMotion + 1.0, 1.0, MomentFrames));
''')
sub('                float deviations = max(filtered.spread, noise.r);\n',
    '''                // The box's width in the filtered sample's standard deviations: in the hold, the rays' claimed spread, as
                // #300 set it, and after it the deviation that the run's moments measure. The claimed spread treats the
                // rays as independent and read 0.12 to 0.27 of the measured error at a reflected edge (#312).
                float measured = sqrt(max(moments.y - moments.x * moments.x, 0.0));
                float deviations = held ? max(filtered.spread, noise.r) : measured;
''')
sub('        imageStore(noiseHistory, pixel, vec4(noise, 0.0, 0.0));', '        imageStore(noiseHistory, pixel, vec4(noise, moments));')
open(p, 'w').write(s)
q = tree + '/src/Tertius.Rendering/Frame/TemporalSignal.cs'
t = open(q).read()
assert 'public const Format NoiseFormat = Format.R32G32Sfloat;' in t
t = t.replace('public const Format NoiseFormat = Format.R32G32Sfloat;', 'public const Format NoiseFormat = Format.R32G32B32A32Sfloat;')
open(q, 'w').write(t)
r = tree + '/src/Tertius.Rendering/Frame/SignalParameters.cs'
u = open(r).read()
old = 'Confidence: new SpreadBox(SpreadSigmas: 1.5f)'
assert old in u
u = u.replace(old, 'Confidence: new SpreadBox(SpreadSigmas: SpreadSigmasOfProcess())')
u = u.rstrip()
assert u.endswith('}')
u = u[:-1] + '''
    // Research (#312): the spread box's half width from TERTIUS_SPREAD_SIGMAS, for the binary search.
    private static float SpreadSigmasOfProcess() =>
        float.TryParse(Environment.GetEnvironmentVariable("TERTIUS_SPREAD_SIGMAS"), System.Globalization.CultureInfo.InvariantCulture, out float sigmas) ? sigmas : 1.5f;
}
'''
open(r, 'w').write(u)
print('patched', tree, frames)
