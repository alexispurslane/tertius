# RESEARCH #191: the composite's terms at each pixel. split-readout.py <tree> <mode>
# Each mode writes three channels. ENC(x) is 0.5 + log2(luminance of x) / 16, so the decoded value v gives 2^((v - 0.5) × 16).
# RAW(x) is written as it is.
#   10: ENC(direct diffuse), ENC(direct specular), ENC(the composite's total)
#   11: ENC(indirect diffuse as composited), ENC(indirect specular as composited), ENC(emission)
#   12: ENC(indirect diffuse recomputed before contact occlusion), ENC(its field part), RAW(contact open share)
#   13: ENC(broad specular recomputed), ENC(its field part), RAW(Chebyshev distance from the box center / 32)
#   14: RAW(glossy share), ENC(the specular from the indirect cache), 0.5
import sys
tree, mode = sys.argv[1], int(sys.argv[2])
c = tree + '/src/Tertius.Rendering/Shaders/composite_pass.glsl'
src = open(c).read()
start = src.find('#ifdef LIGHT_VOLUME\n    {\n        // RESEARCH')
if start >= 0:
    end = src.find('#endif\n', start) + len('#endif\n')
    src = src[:start] + src[end:]
anchor = "    outColor = vec4(directDiffuse + directSpecular + indirectDiffuse + indirectSpecular + emissive, 1.0);\n"
assert src.count(anchor) == 1
decl = "    vec3 indirectSpecular;\n"
cache = "        unpackIndirectCache(imageLoad(indirectCache, pixel), indirectDiffuse, indirectSpecular);\n"
if 'researchCacheSpecular' not in src:
    assert src.count(cache) == 1 and src.count(decl) == 1
    src = src.replace(decl, decl + "    vec3 researchCacheSpecular = vec3(0.0);\n")
    src = src.replace(cache, "    {\n    " + cache + "        researchCacheSpecular = indirectSpecular;\n    }\n")
block = '''#ifdef LIGHT_VOLUME
    {
        // RESEARCH #191 split readout, mode MODE.
        const int researchMode = MODE;
        vec3 L = vec3(0.2126, 0.7152, 0.0722);
        #define ENC(x) clamp(0.5 + log2(max(dot(x, L), 1e-9)) / 16.0, 0.02, 0.98)
        vec4 outer = volume.grids[Levels - 1];
        vec3 q = s.position - (outer.xyz + 0.5 * float(sideOf(Levels - 1)) * outer.w);
        float cheb = max(abs(q.x), max(abs(q.y), abs(q.z)));
        IndirectLight closed = closedFormScene(withAmbientFootprint(s, pixel), V);
        vec3 rd = factors.diffuse * closed.diffuse, rs = factors.specular * closed.specular, rb;
        uint rc;
        applyLightVolumeSplit(s, V, factors, false, rd, rs, rb, rc);
        vec3 fd = vec3(0.0), fs = vec3(0.0), fb;
        applyLightVolumeSplit(s, V, factors, false, fd, fs, fb, rc);
        vec3 total = directDiffuse + directSpecular + indirectDiffuse + indirectSpecular + emissive;
        if (researchMode == 10)
            outColor = vec4(ENC(directDiffuse), ENC(directSpecular), ENC(total), 1.0);
        else if (researchMode == 11)
            outColor = vec4(ENC(indirectDiffuse), ENC(indirectSpecular), ENC(emissive), 1.0);
        else if (researchMode == 12)
            outColor = vec4(ENC(rd), ENC(fd), contactOcclusionOn ? imageLoad(openShare, pixel).r : 1.0, 1.0);
        else if (researchMode == 13)
            outColor = vec4(ENC(rb), ENC(fb), cheb / 32.0, 1.0);
        else
            outColor = vec4(glossyShare(s.roughness), ENC(researchCacheSpecular), 0.5, 1.0);
    }
#endif
'''.replace('MODE', str(mode))
open(c, 'w').write(src.replace(anchor, anchor + block))
print('ok', mode)
