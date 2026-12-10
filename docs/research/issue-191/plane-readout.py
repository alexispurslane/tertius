# RESEARCH #191: the planes' sent light against the eye's, term by term, at each pixel inside the box.
import sys
path = sys.argv[1]; mode = sys.argv[2]
src = open(path).read()
anchor = "    outColor = vec4(directDiffuse + directSpecular + indirectDiffuse + indirectSpecular + emissive, 1.0);\n"
assert src.count(anchor) == 1
block = r'''#ifdef LIGHT_VOLUME
    {
        // RESEARCH #191 plane readout, mode MODE. Each channel is 0.5 + log2(plane / eye) / 8; black where no plane
        // of the pixel's cell faces the pixel's normal.
        const int researchMode = MODE;
        vec3 L = vec3(0.2126, 0.7152, 0.0722);
        int level = finestGridAt(s.position, Levels - 1);
        vec4 grid = volume.grids[level];
        ivec3 c = ivec3(floor((s.position - grid.xyz) / grid.w));
        int best = -1;
        float bestDot = 0.5;
        ivec3 behind = -ivec3(round(s.normal));
        for (int tries = 0; tries < 2; ++tries)
        {
            ivec3 cc3 = c + tries * behind;
            if (!withinGrid(level, cc3))
                continue;
            int cell = firstCellOf(level) + cellIndex(level, cc3);
            for (int slot = 0; slot < PlanesPerCell; ++slot)
            {
                int k = planeSlotIndex(cell, slot);
                if (planeMaskOf(volume.planes[k]) == 0u)
                    continue;
                vec3 an = volume.planeSurfaces[k].areaNormal.xyz;
                float d = dot(an, s.normal) / max(length(an), 1e-9);
                if (d > bestDot)
                {
                    bestDot = d;
                    best = k;
                }
            }
        }
        if (best < 0)
            outColor = vec4(0.0, 0.0, 0.0, 1.0);
        else
        {
            int k = best;
            float area = max(volume.planeSurfaces[k].areaNormal.w, 1.0);
            vec3 planeAlbedo = vec3(0.0), reflected = vec3(0.0), planeGlow = vec3(0.0);
            for (int group = LastingGroup; group <= MoversGroup; ++group)
            {
                uvec4 paint = groupPaint(k, group);
                planeGlow += groupGlow(k, group) * EmissionScale / area;
                if (!holdsPaint(paint))
                    continue;
                GroupLight gl = group == MoversGroup ? volume.moversLight[k] : volume.lastingLight[k];
                planeAlbedo += (vec3(paint.rgb) + float(paint.w)) / ReflectanceScale / area;
                reflected += reflectedLight(paint, gl.total.rgb, gl.grayKept.rgb) / area;
            }
            vec3 planeLight = vec3(dot(reflected, L) / max(dot(planeAlbedo, L), 1e-6));
            vec3 rad0 = volume.planeSent[k].rgb / area;
            vec3 rad1 = volume.bounce[k].rgb;
            vec3 eyeAlbedo = lobes.diffuseColor;
            vec3 eyeLight = vec3(dot(directDiffuse, L) / max(dot(eyeAlbedo, L), 1e-4));
            vec3 around = eyeAlbedo * environmentDiffuse(s.map, s.normal);
            float a, b, cc;
            #define LR(p, e) clamp(0.5 + log2(max(dot(p, L), 1e-6) / max(dot(e, L), 1e-6)) / 8.0, 0.02, 0.98)
            if (researchMode == 0)
            {
                a = LR(planeLight, eyeLight);
                b = LR(planeAlbedo, eyeAlbedo);
                cc = dot(planeGlow, L) + dot(emissive, L) < 1e-4 ? 0.5 : LR(planeGlow, emissive);
            }
            else if (researchMode == 2)
            {
                MaterialFactors unitF = factors;
                unitF.diffuse = vec3(1.0);
                vec3 fe = vec3(0.0), se = vec3(0.0), be;
                uint ce;
                ShadingInput eye = s;
                eye.position = vec3(0.0);
                eye.geometricNormal = s.normal;
                applyLightVolumeSplit(eye, V, unitF, false, fe, se, be, ce);
                vec3 fp = vec3(0.0), sp = vec3(0.0), bp;
                uint cp;
                applyLightVolumeSplit(s, V, unitF, false, fp, sp, bp, cp);
                vec4 outer = volume.grids[Levels - 1];
                vec3 q = s.position - (outer.xyz + 0.5 * float(sideOf(Levels - 1)) * outer.w);
                a = LR(fe, environmentDiffuse(s.map, s.normal));
                b = LR(fp, environmentDiffuse(s.map, s.normal));
                cc = max(abs(q.x), max(abs(q.y), abs(q.z))) / 32.0;
            }
            else
            {
                a = LR(rad0, directDiffuse + emissive);
                b = LR(rad1 - rad0, around);
                cc = LR(rad1, directDiffuse + around + emissive);
            }
            outColor = vec4(a, b, cc, 1.0);
        }
    }
#endif
'''.replace('MODE', mode)
open(path, 'w').write(src.replace(anchor, anchor + block))
