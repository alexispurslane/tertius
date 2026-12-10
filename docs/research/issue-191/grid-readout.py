# RESEARCH #191, tool code: the diffuse read's parts at each pixel, for #91's grid sizes. grid-readout.py <tree>
# Patches the composite (take at --exposure 0 --bloom off, decode with issue-189/tools/readout.py):
#   R: RAW(the map's weight in the diffuse read: the unread share on the branch, the transmission on main)
#   G: ENC(the field's diffuse light)    B: ENC(the map's diffuse light, its weight times the map's irradiance)
# ENC(x) is 0.5 + (log2(luminance of x) + 6) / 16, so the decoded value v gives 2^((v - 0.5) × 16 - 6): the orbit
# scene sits at about +4.2 stops, so its scene values lie near 2^-6.
import sys
tree = sys.argv[1]
c = tree + '/src/Tertius.Rendering/Shaders/composite_pass.glsl'
src = open(c).read()
start = src.find('#ifdef LIGHT_VOLUME\n    {\n        // RESEARCH')
if start >= 0:
    end = src.find('#endif\n', start) + len('#endif\n')
    src = src[:start] + src[end:]
anchor = "    outColor = vec4(directDiffuse + directSpecular + indirectDiffuse + indirectSpecular + emissive, 1.0);\n"
assert src.count(anchor) == 1
block = '''#ifdef LIGHT_VOLUME
    {
        // RESEARCH #191 grid readout.
        vec3 L = vec3(0.2126, 0.7152, 0.0722);
        #define ENC(x) clamp(0.5 + (log2(max(dot(x, L), 1e-9)) + 6.0) / 16.0, 0.02, 0.98)
        MaterialFactors none = factors;
        none.diffuse = vec3(0.0);
        vec3 w = vec3(1.0), ws = vec3(0.0), wb;
        uint wc;
        applyLightVolumeSplit(s, V, none, false, w, ws, wb, wc);
        vec3 fd = vec3(0.0), fs = vec3(0.0), fb;
        uint fc;
        applyLightVolumeSplit(s, V, factors, false, fd, fs, fb, fc);
        IndirectLight closed = closedFormScene(withAmbientFootprint(s, pixel), V);
        vec3 md = w.x * factors.diffuse * closed.diffuse;
        outColor = vec4(clamp(w.x, 0.0, 1.0), ENC(fd), ENC(md), 1.0);
    }
#endif
'''
open(c, 'w').write(src.replace(anchor, anchor + block))
print('ok')
