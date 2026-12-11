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

#extension GL_EXT_buffer_reference : require
#extension GL_EXT_buffer_reference_uvec2 : require
// The screen probes' history per pixel (screen_probe_temporal.comp): 2 vec4 per pixel, the first rgb the diffuse
// irradiance over π and a the reflection's share.
layout(buffer_reference, std430, buffer_reference_align = 16) readonly buffer ScreenProbeLight { vec4 v[]; };

vec4 screenProbeLightAt(ivec2 pixel)
{
    uint at = uint(pixel.y) * uint(frame.viewport.x) + uint(pixel.x);
    return ScreenProbeLight(frame.screenProbes.xy).v[2u * at];
}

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
    // The screen probes (issue #223) replace the environment's diffuse light and darken its broad reflection where less
    // light reaches the surface than the eye.
    if (frame.screenProbes.z != 0u)
    {
        vec4 probes = screenProbeLightAt(pixel);
        indirectDiffuse = factors.diffuse * probes.rgb;
        indirectSpecular *= probes.a;
    }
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
#ifndef LIGHT_VOLUME
    if (frame.screenProbes.w == 1u)
        outColor = vec4(indirectDiffuse, 1.0);
    else if (frame.screenProbes.w == 2u)
        outColor = vec4(directDiffuse + directSpecular, 1.0);
#endif
    // Scene-referred diffuse radiance and the mask of skin pixels that the scatter passes spread.
    bool skin = s.model == ShadingSkin;
    writeDiffuse(skin ? vec4(directDiffuse + indirectDiffuse, 1.0) : vec4(0.0));
}

#endif
