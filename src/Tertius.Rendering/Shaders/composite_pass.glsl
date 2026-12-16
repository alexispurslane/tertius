// The composite (https://github.com/alexispurslane/tertius/wiki/temporal-renderer, section 9, "The composite"): at each lit pixel, the light of section 1
// into the scene-referred HDR image. Direct radiance and emission are already in scene units. Glossy
// history samples restore their material factors in scene units. The environment and the screen
// probes stay in scene units. Glossy surfaces blend their reflection history with the environment.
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

#include "screen_probe_light.glsl"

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

// True under the screen tracer and RendererOptions.ContactOcclusion (ShaderConstants.ContactOcclusionOn): diffuse and
// rough-specular indirect light apply contactKept (contact_share.glsl). The screen probes' integration holds it already,
// so the composite applies it only to the environment light when probes are off (#70, #423).
layout(constant_id = 13) const bool contactOcclusionOn = false;
// The visibility of each pixel (contact_occlusion.comp): R open share from 0 to 1, G history length, BA octahedral
// world-space bent normal. Without the switch, a 1 x 1 image that the composite does not read.
layout(set = 3, binding = 5, rgba16f) uniform readonly image2D openShare;
// The albedo of each pixel's blockers (THE BLOCKERS' OWN LIGHT in contact_occlusion.comp), or a 1 × 1 image as above.
layout(set = 3, binding = 6, rgba8) uniform readonly image2D blockerAlbedo;
#include "contact_share.glsl"

layout(location = 0) in vec3 inRay;
layout(location = 0) out vec4 outColor;
#ifdef SCATTER_OUTPUT
// The diffuse image: the pass writes every one of its pixels.
layout(location = 1) out vec4 outDiffuse;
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
        // Hdr.a starts at 0 for every opaque and sky pixel so TransparentPass accumulates causal reactivity via Max (#401).
        outColor = vec4(skyRadiance(direction) + starRadiance(direction), 0.0);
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
        outColor = vec4(emissive, 0.0);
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
    outColor = vec4(directDiffuse, 0.0);
    return;
#elif defined(TERTIUS_DIRECT_LIGHT_ONLY)
    outColor = vec4(directDiffuse + directSpecular + emissive, 0.0);
    return;
#endif
    IndirectLight indirect = sceneIndirectLight(s, pixel, V);
    vec3 indirectDiffuse = factors.diffuse * indirect.diffuse;
    vec3 indirectSpecular = factors.specular * indirect.specular;
    if (contactOcclusionOn && !screenProbesOn())
    {
        vec4 ownOc = imageLoad(openShare, pixel);
        vec3 ownAlbedo = imageLoad(blockerAlbedo, pixel).rgb;
        vec4 ownKept = contactKept(ownOc, ownAlbedo, V, s.geometricNormal, s.roughness);
        indirectDiffuse *= ownKept.rgb;
        vec3 specBounce = min(indirectSpecular, factors.specular * ownAlbedo * indirect.diffuse);
        indirectSpecular = mix(specBounce, indirectSpecular, ownKept.a);
    }
    // The rays' core corrects the probes' read: indirect.specular holds X, so the mix is L_lobe + c (L_rays(core) − L_core)
    // (reflection_core.glsl, #281).
    float share = rayCoreWeightOf(s.roughness);
    if (screenTraceOn && share > 0.0)
    {
        vec3 glossy = factors.specular * imageLoad(indirectSpecularLight, pixel).rgb;
        vec3 sceneGlossy = reflectionSharedAt(pixel, glossy);
        indirectSpecular = mix(indirectSpecular, sceneGlossy, share);
    }
    outColor = vec4(directDiffuse + directSpecular + indirectDiffuse + indirectSpecular + emissive, 0.0);
    if (frame.screenProbes.w == 1u)
        outColor = vec4(indirectDiffuse, 0.0);
    else if (frame.screenProbes.w == 2u)
        outColor = vec4(directDiffuse + directSpecular, 0.0);
    else if (frame.screenProbes.w == 4u)
        outColor = vec4(indirect.diffuse, 0.0);
    // Scene-referred diffuse radiance and the mask of skin pixels that the scatter passes spread. Composite debug
    // views (1, 2 and 4) leave the mask zero so skin scatter does not mix direct or albedo-multiplied light into them.
    bool skin = s.model == ShadingSkin && frame.screenProbes.w != 1u && frame.screenProbes.w != 2u &&
                frame.screenProbes.w != 4u;
    writeDiffuse(skin ? vec4(directDiffuse + indirectDiffuse, 1.0) : vec4(0.0));
}

#endif
