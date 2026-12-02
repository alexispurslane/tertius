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
    int last = sideOf(level) - 1;
    vec3 local = clamp(p + 0.45 * geometricNormal - 0.5, 0.0, float(last));
    ivec3 base = ivec3(floor(local));
    vec3 f = fract(local);
    uint mask = cornerSeenMask(level, base, p, geometricNormal);
    diffuse = vec4(0.0);
    glossy = vec4(0.0);
    if (mask == 0u)
        return;
    if (mask != 0xffu)
        f = clamp(f, vec3(1e-4), vec3(1.0 - 1e-4));
    float wSum = 0.0;
    for (int i = 0; i < 8; ++i)
    {
        if ((mask & (1u << i)) == 0u)
            continue;
        ivec3 corner = ivec3(i & 1, (i >> 1) & 1, i >> 2);
        vec3 w = mix(1.0 - f, f, vec3(corner));
        float weight = w.x * w.y * w.z;
        int first = (firstCellOf(level) + cellIndex(level, min(base + corner, ivec3(last)))) * 12;
        diffuse += weight * volumeLobes(first, n);
        if (specular)
            glossy += weight * volumeLobes(first + 6, reflection);
        wSum += weight;
    }
    if (wSum > 0.0)
    {
        float invW = 1.0 / wSum;
        diffuse *= invW;
        if (specular)
            glossy *= invW;
    }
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
        int last = sideOf(level) - 1;
        vec3 local = clamp(p + 0.45 * geometricNormal - 0.5, 0.0, float(last));
        ivec3 base = ivec3(floor(local));
        vec3 f = fract(local);
        uint mask = cornerSeenMask(level, base, p, geometricNormal);
        float sampleA = 0.0;
        if (mask != 0u)
        {
            if (mask != 0xffu)
                f = clamp(f, vec3(1e-4), vec3(1.0 - 1e-4));
            float wSum = 0.0;
            for (int i = 0; i < 8; ++i)
            {
                if ((mask & (1u << i)) == 0u)
                    continue;
                ivec3 corner = ivec3(i & 1, (i >> 1) & 1, i >> 2);
                vec3 w = mix(1.0 - f, f, vec3(corner));
                float cw = w.x * w.y * w.z;
                int first = (firstCellOf(level) + cellIndex(level, min(base + corner, ivec3(last)))) * 12;
                sampleA += cw * volumeLobes(first + 6, direction).a;
                wSum += cw;
            }
            if (wSum > 0.0)
                sampleA /= wSum;
        }
        transmission += weight * (sampleA - 1.0);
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
