#ifndef TERTIUS_VOLUME_RECEIVE_GLSL
#define TERTIUS_VOLUME_RECEIVE_GLSL

#ifndef VOLUME_BINDING
#define VOLUME_BINDING 5
#endif
#define VOLUME_ACCESS readonly
#include "volume.glsl"

void volumeAt(
    int level,
    vec3 p,
    vec3 geometricNormal,
    vec3 n,
    vec3 reflection,
    bool specular,
    out vec4 diffuse,
    out vec4 glossy
)
{
    volumeSampleLobes(level, p, geometricNormal, true, n, specular, reflection, diffuse, glossy);
}

// Remaining environment transmission along `direction` at `position`, offset along `geometricNormal`.
float volumeTransmissionAt(vec3 position, vec3 geometricNormal, vec3 direction)
{
    float transmission = 1.0;
    float remaining = 1.0;
    for (int level = 0; level < Levels && remaining > 0.0; ++level)
    {
        vec4 grid = volume.grids[level];
        vec3 p = (position - grid.xyz) / grid.w;
        float weight = remaining * readShare(level, grid, p);
        if (weight == 0.0)
            continue;
        vec4 unusedDiffuse, glossy;
        volumeSampleLobes(level, p, geometricNormal, false, direction, true, direction, unusedDiffuse, glossy);
        transmission += weight * (glossy.a - 1.0);
        remaining -= weight;
    }
    return clamp(transmission, 0.0, 1.0);
}

// Apply the volume's scene-unit radiance and environment transmission to scene-unit surface light.
void applyLightVolume(
    ShadingInput s, vec3 view, MaterialFactors factors, bool replaceGlossy, inout vec3 diffuse, inout vec3 specular)
{
    vec4 d = vec4(0, 0, 0, 1), g = d;
    vec3 reflected = normalize(reflect(-view, s.normal));
    float share = glossyShare(s.roughness);
    bool needsSpecular = share < 1.0 || !replaceGlossy;
    float remaining = 1.0;
    for (int level = 0; level < Levels && remaining > 0.0; ++level)
    {
        vec4 grid = volume.grids[level];
        vec3 p = (s.position - grid.xyz) / grid.w;
        float weight = remaining * readShare(level, grid, p);
        if (weight == 0.0)
            continue;
        vec4 ld, lg;
        volumeAt(level, p, s.geometricNormal, s.normal, reflected, needsSpecular, ld, lg);
        d += weight * (ld - vec4(0, 0, 0, 1));
        g += weight * (lg - vec4(0, 0, 0, 1));
        remaining -= weight;
    }
    diffuse = clamp(d.a, 0.0, 1.0) * diffuse + factors.diffuse * max(d.rgb, vec3(0));
    if (needsSpecular)
    {
        float open = clamp(g.a, 0.0, 1.0);
        vec3 broad = open * specular + factors.specular * max(g.rgb, vec3(0));
        // When glossy reflections will not replace this specular term, keep volume transmission without coarse volume radiance.
        specular = replaceGlossy ? broad : mix(broad, open * specular, share);
    }
}

#endif
