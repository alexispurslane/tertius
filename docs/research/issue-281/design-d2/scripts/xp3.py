# xp3.py <tree> <experiment>: the 0.1 side edge experiments (research, #281 D2 round 2).
#   noturn: the core's draw never turns the view (CoreViewCosine 0).
#   wholelow: design B's whole-lobe draw below alpha 0.0625 (roughness 0.25), from 9bac10a84~1's reflection_core.glsl,
#             with D's c kept (the side edge test reads the rays' history alone).
#   ownonly: the resolve takes the pixel's own ray alone.
import sys, subprocess
tree, x = sys.argv[1], sys.argv[2]
S = tree + '/src/Tertius.Rendering/Shaders/'
def edit(f, old, new):
    p = S + f; s = open(p).read(); assert s.count(old) == 1, (f, old); open(p, 'w').write(s.replace(old, new))
if x == 'noturn':
    edit('reflection_core.glsl', 'const float CoreViewCosine = 0.1305;', 'const float CoreViewCosine = 0.0;')
elif x == 'wholelow':
    old = subprocess.run(['git', '-C', tree, 'show', '9bac10a84~1:src/Tertius.Rendering/Shaders/reflection_core.glsl'], capture_output=True, text=True, check=True).stdout
    i = old.index('float rayCoreWeightOf(float roughness)')
    new = open(S + 'reflection_core.glsl').read()
    j = new.index('float rayCoreWeightOf(float roughness)')
    open(S + 'reflection_core.glsl', 'w').write(old[:i] + new[j:])
elif x == 'ownonly':
    edit('screen_trace_resolve.comp', '    for (int k = 0; k < 4; k++)\n    {\n        ivec2 block = pixel / 2 + ivec2(k & 1, k >> 1) * side;',
         '    for (int k = 0; k < 0; k++)\n    {\n        ivec2 block = pixel / 2 + ivec2(k & 1, k >> 1) * side;')
    edit('screen_trace_resolve.comp', '    for (int k = 0; k < FootprintBlocks; k++)', '    for (int k = 0; k < 0; k++)')
elif x == 'swapu':
    edit('reflection_core.glsl', '    float r = sqrt(u.x);\n    float phi = 2.0 * PI * u.y;', '    float r = sqrt(u.y);\n    float phi = 2.0 * PI * u.x;')
elif x == 'n':
    pass
elif x == 'loose':
    # Both poses' lines: the side edge test's slack widened so that the walk's failure does not hide the still's line.
    p = tree + '/tests/Tertius.Rendering.Tests/GlossyFloorRenderTests.cs'
    t = open(p).read()
    for a, b in (('private const float SideEdgeSlack = 1;', 'private const float SideEdgeSlack = 100;'),
                 ('private const float StillSideEdgeSlack = 1.2f;', 'private const float StillSideEdgeSlack = 100f;'),
                 ('private const float HaloSlack = 0.15f;', 'private const float HaloSlack = 100f;')):
        assert t.count(a) == 1, a
        t = t.replace(a, b)
    open(p, 'w').write(t)
else:
    raise SystemExit('unknown ' + x)
print('applied', x)
