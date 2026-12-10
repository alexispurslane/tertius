# ro_patch.py <tree>: the readout build of #112. TERTIUS_RO_MODE and TERTIUS_RO_BIAS (the scene's exposure in stops)
# select what the composite writes. ENC(x) = 0.5 + (log2(luminance of x) + bias) / 16.
#   1: ENC(indirect diffuse), ENC(indirect specular), ENC(total)      as composited
#   2: roughness, glossy share, RAW(largest axis distance from the outer grid's middle / 32)
#   3: ENC(direct diffuse + direct specular + emission), metallic, map / 8
#   4: ENC(factors.specular), ENC(irradiance at the pixel / pi), ENC(the map's irradiance / pi)   (bias 0 in the first)
import sys
t=sys.argv[1]+'/src/Tertius.Rendering/'
def sub(p,pairs):
    s=open(t+p).read()
    for a,b in pairs:
        assert s.count(a)==1,(p,a[:70],s.count(a)); s=s.replace(a,b)
    open(t+p,'w').write(s)
sub('Shaders/temporal.glsl',[("layout(constant_id = 15) const int roughReflections = 0;","layout(constant_id = 15) const int packed15 = 0;\nconst int roughReflections = packed15 & 15;\nconst int roMode = (packed15 >> 4) & 15;\nconst float roBias = float((packed15 >> 8) & 255) / 4.0 - 32.0;")])
a="    outColor = vec4(directDiffuse + directSpecular + indirectDiffuse + indirectSpecular + emissive, 1.0);\n"
sub('Shaders/composite_pass.glsl',[(a,a+'''#ifdef LIGHT_VOLUME
    if (roMode > 0)
    {
        vec3 L = vec3(0.2126, 0.7152, 0.0722);
        #define ENC(x, b) clamp(0.5 + (log2(max(dot(x, L), 1e-12)) + b) / 16.0, 0.02, 0.98)
        vec4 outer = volume.grids[Levels - 1];
        vec3 q = s.position - (outer.xyz + 0.5 * float(sideOf(Levels - 1)) * outer.w);
        float cheb = max(abs(q.x), max(abs(q.y), abs(q.z)));
        if (roMode == 1) outColor = vec4(ENC(indirectDiffuse, roBias), ENC(indirectSpecular, roBias), ENC(outColor.rgb, roBias), 1.0);
        else if (roMode == 2) outColor = vec4(s.roughness, glossyShare(s.roughness), cheb / 32.0, 1.0);
        else if (roMode == 3) outColor = vec4(ENC(directDiffuse + directSpecular + emissive, roBias), texelFetch(gbufferSpecular, pixel, 0).r / 255.0, float(s.map) / 8.0, 1.0);
        else
        {
            vec3 e = environmentDiffuse(s.map, s.normal), white = e, none = vec3(0.0);
            MaterialFactors one = MaterialFactors(vec3(1.0), vec3(0.0));
            vec3 b; uint c;
            applyLightVolumeSplit(s, V, one, true, white, none, b, c);
            outColor = vec4(ENC(factors.specular, 0.0), ENC(white, roBias), ENC(e, roBias), 1.0);
        }
    }
#endif
''')])
s=open(t+'VulkanRenderer.cs').read()
i=s.index('            RoughReflections = Environment'); j=s.index('            },\n',i)+len('            },\n')
body=s[i:j].rstrip().rstrip(',')
new=body.replace('RoughReflections = Environment','RoughReflections = (Environment').replace('" switch','" switch')+') | RoBits(),\n'
s=s[:i]+new+s[j:]
k=s.index('    private static ShaderConstants ShadingConstantsFor')
k=s.rindex('    /// <summary>',0,k)
s=s[:k]+'''    private static int RoBits()
    {
        string? mode = Environment.GetEnvironmentVariable("TERTIUS_RO_MODE");
        string? bias = Environment.GetEnvironmentVariable("TERTIUS_RO_BIAS");
        float stops = bias is null ? 0 : float.Parse(bias, System.Globalization.CultureInfo.InvariantCulture);
        return (mode is null ? 0 : int.Parse(mode, System.Globalization.CultureInfo.InvariantCulture) << 4)
            | ((int)MathF.Round((stops + 32) * 4) << 8);
    }

'''+s[k:]
open(t+'VulkanRenderer.cs','w').write(s)
sub('Scene/SceneBatcher.cs',[("    private static void EncloseInMap(","    internal static int RoFrames;\n\n    internal static MapBoxArray RoPrint(PreparedScene scene)\n    {\n        if (Interlocked.Increment(ref RoFrames) == 60)\n            for (int i = 0; i < 8; i++)\n                if (scene.MapBoxes[i].Minimum.W != 0)\n                    Console.Error.WriteLine($\"MAPBOX {i} min {scene.MapBoxes[i].Minimum} max {scene.MapBoxes[i].Maximum}\");\n        return scene.MapBoxes;\n    }\n\n    private static void EncloseInMap("),("MapBoxes = scene.MapBoxes,","MapBoxes = RoPrint(scene),")])
