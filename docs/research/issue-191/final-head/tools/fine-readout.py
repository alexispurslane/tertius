# RESEARCH #191, tool code: the indirect diffuse light with a finer code than split-readout.py's. fine-readout.py <tree> <mode> <c1> <c2>
# split-readout.py spreads 16 stops over the 8-bit codes, so one code is about 13%. FINE(x, c) spreads 4 stops around 2^c,
# so one code is about 3%, and the output's dither lets a mean over pixels resolve far less than one code.
#   FINE(x, c) = 0.5 + (log2(luminance of x) - c) / 4, so the decoded value v gives 2^((v - 0.5) × 4 + c).
#   21: FINE(indirect diffuse as composited, c1), FINE(the same over the surface's diffuse color, c2), distance from the box center / 16
#   22: distance from the camera / 16, distance from the box center / 16, 0.5
# Distances are the largest of the three axes' distances, in meters.
import sys
tree, mode, c1, c2 = sys.argv[1], int(sys.argv[2]), float(sys.argv[3]), float(sys.argv[4])
c = tree + '/src/Tertius.Rendering/Shaders/composite_pass.glsl'
src = open(c).read()
start = src.find('#ifdef LIGHT_VOLUME\n    {\n        // RESEARCH')
if start >= 0:
    end = src.find('#endif\n', start) + len('#endif\n')
    src = src[:start] + src[end:]
anchor = "    outColor = vec4(directDiffuse + directSpecular + indirectDiffuse + indirectSpecular + emissive, 1.0);\n"
assert src.count(anchor) == 1
head = '''#ifdef LIGHT_VOLUME
    {
        // RESEARCH #191 fine readout.
        vec3 L = vec3(0.2126, 0.7152, 0.0722);
        #define FINE(x, c) clamp(0.5 + (log2(max(x, 1e-9)) - (c)) / 4.0, 0.02, 0.98)
        vec4 outer = volume.grids[Levels - 1];
        vec3 q = abs(s.position - (outer.xyz + 0.5 * float(sideOf(Levels - 1)) * outer.w));
        float box = max(q.x, max(q.y, q.z));
        vec3 e = abs(s.position);
        float eye = max(e.x, max(e.y, e.z));
'''
body = {
    21: f'''        float lit = dot(indirectDiffuse, L);
        outColor = vec4(FINE(lit, {c1:f}), FINE(lit / max(dot(factors.diffuse, L), 1e-6), {c2:f}), box / 16.0, 1.0);
''',
    22: '''        outColor = vec4(eye / 16.0, box / 16.0, 0.5, 1.0);
''',
}[mode]
open(c, 'w').write(src.replace(anchor, anchor + head + body + '    }\n#endif\n'))
print('ok', mode)
