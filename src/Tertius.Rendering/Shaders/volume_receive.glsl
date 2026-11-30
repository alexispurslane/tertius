#ifndef TERTIUS_VOLUME_RECEIVE_GLSL
#define TERTIUS_VOLUME_RECEIVE_GLSL

#ifndef VOLUME_BINDING
#define VOLUME_BINDING 5
#endif
#define VOLUME_ACCESS readonly
#include "volume.glsl"
// RESEARCH #74, never for merge (TERTIUS_FAR_DIFFUSE): 0 off; 1 (A) an object of the near map takes the diffuse light of
// the map one frame farther out, times the volume's transmission; 2 (B) the same where a grid covers the pixel, and the
// near map's diffuse light for the part that no grid covers; 3 (T) the readout of d.a; 4 (C); 5 (D); 6 (E) main's
// formula with a floor of 0.06 under the diffuse transmission; 7 (F) main's formula here, the maps' glow masked in
// environment_face_light.frag.
layout(constant_id = 15) const int farDiffuseMode = 0;
// RESEARCH #74, never for merge: TERTIUS_VOLUME_LEVEL, the one level that a pixel reads at full weight (-1: the shares
// as on main), and TERTIUS_READ_STANDOFF, the read's place off the surface in cells (0.45 on main).
layout(constant_id = 17) const int volumeLevelOnly = -1;
layout(constant_id = 18) const float readStandOff = 0.45;
// RESEARCH #74, never for merge: TERTIUS_FAR_DIFFUSE_FLOOR, variant E's floor t under d.a (0.06 by default).
layout(constant_id = 20) const float farDiffuseFloor = 0.06;
// The positive and negative axial lobes are weighted continuously on the unit sphere.
vec4 volumeLobes(int first, vec3 n)
{
    vec3 weights = n * n;
    return weights.x * volume.filtered[first + int(n.x < 0.0)] +
           weights.y * volume.filtered[first + 2 + int(n.y < 0.0)] +
           weights.z * volume.filtered[first + 4 + int(n.z < 0.0)];
}
void volumeAt(int level, vec3 p, vec3 n, vec3 reflection, bool specular, out vec4 diffuse, out vec4 glossy)
{
    int last = sideOf(level) - 1;
    vec3 local = clamp(p - 0.5, 0.0, float(last));
    ivec3 base = ivec3(floor(local));
    vec3 f = fract(local);
    diffuse = vec4(0);
    glossy = vec4(0);
    for (int i = 0; i < 8; ++i)
    {
        ivec3 corner = ivec3(i % 2, (i / 2) % 2, i / 4);
        vec3 w = mix(1.0 - f, f, vec3(corner));
        float weight = w.x * w.y * w.z;
        int first = (firstCellOf(level) + cellIndex(level, min(base + corner, ivec3(last)))) * 12;
        diffuse += weight * volumeLobes(first, n);
        if (specular)
            glossy += weight * volumeLobes(first + 6, reflection);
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
        float sampleA = 0.0;
        for (int i = 0; i < 8; ++i)
        {
            ivec3 corner = ivec3(i % 2, (i / 2) % 2, i / 4);
            vec3 w = mix(1.0 - f, f, vec3(corner));
            int first = (firstCellOf(level) + cellIndex(level, min(base + corner, ivec3(last)))) * 12;
            sampleA += w.x * w.y * w.z * volumeLobes(first + 6, direction).a;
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
        float weight = volumeLevelOnly >= 0 ? float(level == volumeLevelOnly) : remaining * readShare(level, grid, p);
        if (weight == 0.0)
            continue;
        vec4 ld, lg;
        volumeAt(level, p + readStandOff * s.geometricNormal, s.normal, reflected, needsSpecular, ld, lg);
        d += weight * (ld - vec4(0, 0, 0, 1));
        g += weight * (lg - vec4(0, 0, 0, 1));
        remaining -= weight;
    }
    // RESEARCH #74: frame.shadowParams.w holds the served maps, so the near map is map maps - 1.
    uint maps = uint(frame.shadowParams.w);
    if (farDiffuseMode == 3)
        // The trial's readout (TERTIUS_FAR_DIFFUSE=T): the volume's diffuse environment transmission d.a as gray, one
        // scene unit at d.a = 1. composite_pass.glsl shows it alone.
        diffuse = vec3(clamp(d.a, 0.0, 1.0));
    else if (farDiffuseMode == 5)
        // Variant D (TERTIUS_FAR_DIFFUSE=D): the maps' irradiance counts only the texels beyond the volume's reach
        // (environment_irradiance.comp). The part of the pixel that a grid gives takes d.a times that light; the part that
        // no grid gives (remaining) has no volume light, so it keeps the irradiance of every texel, here the masked one,
        // the only one that the maps hold under D.
        diffuse = clamp(d.a, 0.0, 1.0) * diffuse + factors.diffuse * max(d.rgb, vec3(0));
    else if (farDiffuseMode == 6)
    {
        // Variant E (TERTIUS_FAR_DIFFUSE=E), RESEARCH ONLY, never for merge: main's formula with a floor under the
        // diffuse transmission, open = (d.a - t) / (1 - t) clamped to [0, 1] with t = TERTIUS_FAR_DIFFUSE_FLOOR (0.06 by
        // default). The floor stands in for a repaired transport that gives a closed room an openness of 0; it is not
        // the repair and does not ship.
        const float floorT = farDiffuseFloor;
        float open = clamp((d.a - floorT) / (1.0 - floorT), 0.0, 1.0);
        diffuse = open * diffuse + factors.diffuse * max(d.rgb, vec3(0));
    }
    else if (farDiffuseMode == 4)
        // Variant C (TERTIUS_FAR_DIFFUSE=C): inside the grids the map gives no diffuse light. Only the part of the pixel
        // that no grid gives (remaining) keeps the map's diffuse light, on every pixel, and the volume adds its own.
        diffuse = remaining * diffuse + factors.diffuse * max(d.rgb, vec3(0));
    else if ((farDiffuseMode == 1 || farDiffuseMode == 2) && environmentMapOn && maps > 1u && s.map == maps - 1u)
    {
        vec3 far = factors.diffuse * environmentDiffuse(s.map - 1u, s.normal);
        if (farDiffuseMode == 1)
            diffuse = clamp(d.a, 0.0, 1.0) * far;
        else
            diffuse = clamp(d.a - remaining, 0.0, 1.0) * far + remaining * diffuse;
        diffuse += factors.diffuse * max(d.rgb, vec3(0));
    }
    else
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
