# ro_patch2.py <tree>, after ro_patch.py: TERTIUS_RO_EVERY_FACE=1 draws every face of every map in each frame, and readout mode 5 writes the world normal / 2 + 0.5.
import sys
t=sys.argv[1]+'/src/Tertius.Rendering/'
def sub(p,a,b):
    s=open(t+p).read(); assert s.count(a)==1,(p,a); open(t+p,'w').write(s.replace(a,b))
sub('Frame/EnvironmentMap.cs','                everyFace: everyFace\n            );\n            if (refreshes)','                everyFace: everyFace || Environment.GetEnvironmentVariable("TERTIUS_RO_EVERY_FACE") == "1"\n            );\n            if (refreshes)')
sub('Shaders/composite_pass.glsl','        else\n        {\n            vec3 e = environmentDiffuse','        else if (roMode == 5) outColor = vec4(s.normal * 0.48 + 0.5, 1.0);\n        else\n        {\n            vec3 e = environmentDiffuse')
