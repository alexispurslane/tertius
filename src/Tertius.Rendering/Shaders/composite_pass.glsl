// The composite (https://github.com/alexispurslane/tertius/wiki/temporal-renderer, section 9, "The composite"): at each lit pixel, the light of section 1
// into the scene-referred HDR image. Direct radiance and emission are already in scene units. Glossy
// history samples restore their material factors in scene units. The environment and volume stay
// in scene units. Glossy surfaces blend their reflection history with the environment.
// Under the scatter it also writes the diffuse image, the diffuse factor times the two diffuse terms and the skin mask at
// skin, and 0 elsewhere (https://github.com/alexispurslane/tertius/wiki/skin-and-hair, "The diffuse light D"). composite.frag and composite_scatter.frag,
// which defines SCATTER_OUTPUT, include it: the diffuse image is a second color attachment only then. A test's probe
// defines TERTIUS_DIRECT_LIGHT_ONLY, which leaves out the ambient light and the sky: the direct light and the emission.
// With TERTIUS_DIRECT_DIFFUSE_ONLY too, it writes the diffuse part alone.
#ifndef TERTIUS_COMPOSITE_PASS_GLSL
#define TERTIUS_COMPOSITE_PASS_GLSL

#include "frame.glsl"
#include "gbuffer_surface.glsl"
#include "temporal.glsl"

// Set 3 of the composite layout, the light set owned by CompositePass: the direct light's two parts, and the slow
// histories of the indirect diffuse and indirect specular signals. Direct images hold scene radiance; histories
// hold demodulated linear scene radiance. Under
// NoScreenTrace, bindings 2 and 3 hold the direct images, which the composite does not read.
layout(set = 3, binding = 0, rgba32f) uniform readonly image2D directDiffuseLight;
layout(set = 3, binding = 1, rgba32f) uniform readonly image2D directSpecularLight;
#define TERTIUS_SCENE_SPECULAR
#include "specular_history.glsl"
layout(set = 3, binding = 2, SPECULAR_HISTORY_FORMAT) uniform readonly image2D indirectSpecularLight;

#include "reflection_sharing_prototype.glsl"

// True under the screen tracer and RendererOptions.ContactOcclusion (ShaderConstants.ContactOcclusionOn): the composite
// multiplies the pixel's diffuse indirect light, the environment's part and the volume's part, by its open share.
layout(constant_id = 13) const bool contactOcclusionOn = false;
// The open share of each pixel (contact_occlusion.comp): r the share, from 0 to 1. Without the switch, a 1 × 1 image
// that the composite does not read.
layout(set = 3, binding = 6, rg16f) uniform readonly image2D openShare;

layout(location = 0) in vec3 inRay;
layout(location = 0) out vec4 outColor;
#ifdef SCATTER_OUTPUT
// The diffuse image: the pass writes every one of its pixels.
layout(location = 1) out vec4 outDiffuse;
#endif

#ifdef LIGHT_VOLUME
#include "volume_receive.glsl"
// Packed indirect diffuse and broad specular written by screen_trace_leaving_light.comp
// (DescriptorLayouts.LightSetIndirectCacheBinding).
layout(set = 3, binding = 7, rgba32ui) uniform readonly uimage2D indirectCache;
#endif

void writeDiffuse(vec4 value)
{
#ifdef SCATTER_OUTPUT
    outDiffuse = value;
#endif
}

void main()
{
    // A helper invocation of a 2 × 2 quad can lie past the image's last column or row when the size is odd, and a fetch
    // there is undefined, so every read stays inside the image.
    ivec2 pixel = min(ivec2(gl_FragCoord.xy), ivec2(frame.viewport.xy) - 1);
    vec3 direction = normalize(inRay);
    if (texelFetch(gbufferDistance, pixel, 0).r <= 0.0)
    {
#ifdef TERTIUS_DIRECT_LIGHT_ONLY
        outColor = vec4(0.0);
#else
        outColor = vec4(skyRadiance(direction) + starRadiance(direction), 1.0);
#endif
        writeDiffuse(vec4(0.0));
        return;
    }

    // The G-buffer emission is scene-referred.
    vec3 emissive = texelFetch(gbufferEmissive, pixel, 0).rgb;
    // An impostor's light is baked into its emission, ambient light included.
    if (texelFetch(gbufferBaseColor, pixel, 0).a == 0.0)
    {
#ifdef TERTIUS_DIRECT_DIFFUSE_ONLY
        outColor = vec4(0.0);
#else
        outColor = vec4(emissive, 1.0);
#endif
        writeDiffuse(vec4(0.0));
        return;
    }

    ShadingInput s = materialAt(pixel);
    vec3 V = -direction;
    SurfaceLobes lobes = lobesOf(s, V);
    MaterialFactors factors = materialFactors(s, lobes);
    vec3 directDiffuse = imageLoad(directDiffuseLight, pixel).rgb;
    vec3 directSpecular = imageLoad(directSpecularLight, pixel).rgb;
#if defined(TERTIUS_DIRECT_DIFFUSE_ONLY)
    outColor = vec4(directDiffuse, 1.0);
    return;
#elif defined(TERTIUS_DIRECT_LIGHT_ONLY)
    outColor = vec4(directDiffuse + directSpecular + emissive, 1.0);
    return;
#endif
    vec3 indirectDiffuse;
    vec3 indirectSpecular;
#ifdef LIGHT_VOLUME
    if (screenTraceOn)
        unpackIndirectCache(imageLoad(indirectCache, pixel), indirectDiffuse, indirectSpecular);
    else
    {
        IndirectLight indirect = closedFormScene(withAmbientFootprint(s, pixel), V);
        indirectDiffuse = factors.diffuse * indirect.diffuse;
        indirectSpecular = factors.specular * indirect.specular;
        applyLightVolume(s, V, factors, false, indirectDiffuse, indirectSpecular);
    }
#else
    IndirectLight indirect = closedFormScene(withAmbientFootprint(s, pixel), V);
    indirectDiffuse = factors.diffuse * indirect.diffuse;
    indirectSpecular = factors.specular * indirect.specular;
#endif
    if (contactOcclusionOn)
        indirectDiffuse *= imageLoad(openShare, pixel).r;
    float share = glossyShare(s.roughness);
    if (screenTraceOn && share > 0.0)
    {
        vec3 glossy = factors.specular * imageLoad(indirectSpecularLight, pixel).rgb;
        vec3 sceneGlossy = reflectionSharedAt(pixel, glossy);
        indirectSpecular = mix(indirectSpecular, sceneGlossy, share);
    }
    outColor = vec4(directDiffuse + directSpecular + indirectDiffuse + indirectSpecular + emissive, 1.0);
#ifdef LIGHT_VOLUME
    // RESEARCH #197, the readouts (TERTIUS_RESEARCH_READ). Light is encoded as 0.5 + (log2(luma) + P3) / 16.
    if (researchRead != 0)
    {
        vec3 L = vec3(0.2126, 0.7152, 0.0722);
        #define ENC(x) clamp(0.5 + (log2(max(dot(x, L), 1e-9)) + researchP3) / 16.0, 0.02, 0.98)
        vec4 outer = volume.grids[Levels - 1];
        vec3 q = s.position - (outer.xyz + 0.5 * float(sideOf(Levels - 1)) * outer.w);
        float cheb = max(abs(q.x), max(abs(q.y), abs(q.z)));
        MaterialFactors unitFactors = factors;
        unitFactors.diffuse = vec3(1.0);
        vec3 sp = vec3(0.0), bp;
        uint cp;
        if (researchRead == 1)
        {
            // The diffuse light that the pixel reads, the eye's map at the pixel's normal, the Chebyshev distance / 32 m.
            vec3 fp = environmentDiffuse(s.map, s.normal);
            applyLightVolumeSplit(s, V, unitFactors, false, fp, sp, bp, cp);
            outColor = vec4(ENC(fp), ENC(environmentDiffuse(s.map, s.normal)), cheb / 32.0, 1.0);
        }
        else if (researchRead == 2)
        {
            // The camera's frame's map at the eye, on a surface whose normal is (P0, P1, P2).
            vec3 up = normalize(vec3(researchP0, researchP1, researchP2));
            outColor = vec4(ENC(environmentDiffuse(uint(frame.shadowParams.w) - 1u, up)), 0.5, 0.5, 1.0);
        }
        else if (researchRead == 4)
            outColor = vec4(clamp(0.5 + s.position / 64.0, 0.0, 1.0), 1.0);
        else if (researchRead == 5)
            outColor = vec4(fract(s.position / 2.0), 1.0);
        else if (researchRead == 6)
            outColor = vec4(0.5 + 0.5 * s.normal.xy, float(s.map) / 8.0 + 0.03, 1.0);
        else if (researchRead == 8)
            outColor = vec4(indirectDiffuse, 1.0);
        else if (researchRead == 9)
            outColor = vec4(directDiffuse + indirectDiffuse + emissive, 1.0);
#ifdef TERTIUS_RESEARCH_197_A
        else if (researchRead == 7)
        {
            // The last 64 rows hold that split, and the rows above them the map at the eye on the normal (P4, P5, P6). The split, from the far store: all of it, the part of surfaces within 9 m
            // (Chebyshev) of the place (P0, P1, P2) from the eye, and the sky's.
            vec3 up = normalize(vec3(researchNx, researchNy, researchNz));
            vec3 all_ = vec3(0.0), inside = vec3(0.0), sky = vec3(0.0);
            if (gl_FragCoord.y > frame.viewport.y - 64.0)
                for (uint f = 0u; f < 6u; f++)
                    for (int y = 0; y < 32; y++)
                        for (int x = 0; x < 32; x++)
                        {
                            vec2 st = (vec2(x, y) + 0.5) / 32.0;
                            vec3 c = vec3(2.0 * st - 1.0, 1.0);
                            vec3 ray = f < 2u ? c.zxy : f < 4u ? c.xzy : c.xyz;
                            ray *= f % 2u == 0u ? 1.0 : -1.0;
                            float len = length(ray);
                            float w = max(dot(ray / len, up), 0.0) / (len * len * len) * (4.0 / 1024.0) / PI;
                            vec4 t = farTexel(ray, 2.0);
                            all_ += w * t.rgb;
                            vec3 place = ray / len / max(t.a, 1e-6) - vec3(researchP0, researchP1, researchP2);
                            if (t.a <= 0.0)
                                sky += w * t.rgb;
                            else if (all(lessThan(abs(place), vec3(9.0))))
                                inside += w * t.rgb;
                        }
            outColor = gl_FragCoord.y > frame.viewport.y - 64.0
                ? vec4(ENC(all_), ENC(inside), ENC(sky), 1.0)
                : vec4(vec3(ENC(environmentDiffuse(uint(frame.shadowParams.w) - 1u, up))), 1.0);
        }
#endif
    }
#endif
    // Scene-referred diffuse radiance and the mask of skin pixels that the scatter passes spread.
    bool skin = s.model == ShadingSkin;
    writeDiffuse(skin ? vec4(directDiffuse + indirectDiffuse, 1.0) : vec4(0.0));
}

#endif
