# RESEARCH #191, tool code: ../../reference-readout.py with a finer code, 4 stops around 2^center. The map at a moved eye.
#   reference-fine.py <tree> <mode> [nx ny nz [center]]
import sys
tree, mode = sys.argv[1], int(sys.argv[2])
n = sys.argv[3:6] if len(sys.argv) > 5 else ['0.0', '1.0', '0.0']
center = sys.argv[6] if len(sys.argv) > 6 else '3.0'
b = tree + '/src/Tertius.Simulation/Internal/Rendering/RenderSnapshotBuilder.cs'
src = open(b).read()
hook = '''            cameraMemory.Write(generation, default);
            return;
        }
'''
if 'TERTIUS_RESEARCH_EYE_OFFSET' not in src:
    assert src.count(hook) == 1
    src = src.replace(hook, hook + '''        // RESEARCH #191: moves the eye, and so the map's capture point, by "x;y;z" m in the home's axes.
        string? researchOffset = System.Environment.GetEnvironmentVariable("TERTIUS_RESEARCH_EYE_OFFSET");
        if (!string.IsNullOrEmpty(researchOffset))
        {
            double[] o = System.Array.ConvertAll(researchOffset.Split(';'), v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture));
            Double3 shift = new(o[0], o[1], o[2]);
            cameraPose = new DPose(cameraPose.Position + shift, cameraPose.Rotation);
            eyeInFrame = new DPose(eyeInFrame.Position + shift, eyeInFrame.Rotation);
        }
''')
    open(b, 'w').write(src)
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
        // RESEARCH #191 reference readout, mode MODE.
        const int researchMode = MODE;
        vec3 L = vec3(0.2126, 0.7152, 0.0722);
        #define ENC(x) clamp(0.5 + (log2(max(dot(x, L), 1e-9)) - CENTER) / 4.0, 0.02, 0.98)
        vec4 outer = volume.grids[Levels - 1];
        vec3 q = s.position - (outer.xyz + 0.5 * float(sideOf(Levels - 1)) * outer.w);
        float cheb = max(abs(q.x), max(abs(q.y), abs(q.z)));
        MaterialFactors unitF = factors;
        unitF.diffuse = vec3(1.0);
        if (researchMode == 3)
        {
            vec3 fp = vec3(0.0), sp = vec3(0.0), bp;
            uint cp;
            applyLightVolumeSplit(s, V, unitF, false, fp, sp, bp, cp);
            outColor = vec4(ENC(fp), ENC(environmentDiffuse(s.map, s.normal)), cheb / 32.0, 1.0);
        }
        else if (researchMode == 4)
            outColor = vec4(clamp(0.5 + s.position / 64.0, 0.0, 1.0), 1.0);
        else if (researchMode == 5)
            outColor = vec4(fract(s.position / 2.0), 1.0);
        else if (researchMode == 6)
            outColor = vec4(0.5 + 0.5 * s.normal.xy, float(s.map) / 8.0 + 0.03, 1.0);
        else
        {
            vec3 up = normalize(vec3(NX, NY, NZ));
            uint band = uint(clamp(gl_FragCoord.x / frame.viewport.x * 4.0, 0.0, 3.0));
            ShadingInput eye = s;
            eye.position = vec3(0.0);
            eye.normal = up;
            eye.geometricNormal = up;
            vec3 fe = vec3(0.0), se = vec3(0.0), be;
            uint ce;
            applyLightVolumeSplit(eye, V, unitF, false, fe, se, be, ce);
            outColor = vec4(ENC(environmentDiffuse(band, up)), ENC(fe), 0.5, 1.0);
        }
    }
#endif
'''.replace('CENTER', center).replace('MODE', str(mode)).replace('NX', n[0]).replace('NY', n[1]).replace('NZ', n[2])
open(c, 'w').write(src.replace(anchor, anchor + block))
print('ok', mode, n)
