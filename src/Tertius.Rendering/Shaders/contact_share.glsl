// The share of indirect light that a pixel keeps under contact occlusion (contact_occlusion.comp, #70, #308, #423):
// - Diffuse: keptShare(open, blockerAlbedo) = open + (1 - open) * blockerAlbedo.
// - Rough specular: specularConeOpen intersects the pixel's bent visibility cone (axis bentNormal, Oat and Sander
//   2007 solid-angle half-angle acos(1 - open)) with the GGX half-maximum reflection cone (axis reflectDir, half-angle
//   atan(sqrt(sqrt(2) - 1) * alpha)), normalized by the unoccluded hemisphere intersection around geomNormal so open
//   grazing floors keep exactly 1.
#ifndef TERTIUS_CONTACT_SHARE_GLSL
#define TERTIUS_CONTACT_SHARE_GLSL

#include "octahedral.glsl"

vec3 keptShare(float open, vec3 blockerAlbedo)
{
    return open + (1.0 - open) * blockerAlbedo;
}

// Area divided by 2*pi of the intersection of two spherical caps of half-angles a and b separated by angle d
// (Oat and Sander 2007, "Ambient Aperture Lighting").
float sphericalCapIntersection(float a, float b, float d)
{
    float r1 = min(a, b);
    float r2 = max(a, b);
    if (d >= r1 + r2)
        return 0.0;
    if (d <= r2 - r1)
        return 1.0 - cos(r1);
    float s1 = sin(r1), c1 = cos(r1);
    float s2 = sin(r2), c2 = cos(r2);
    float sd = sin(d), cd = cos(d);
    float a1 = acos(clamp((c2 - c1 * cd) / max(s1 * sd, 1e-6), -1.0, 1.0));
    float a2 = acos(clamp((c1 - c2 * cd) / max(s2 * sd, 1e-6), -1.0, 1.0));
    float beta = acos(clamp((cd - c1 * c2) / max(s1 * s2, 1e-6), -1.0, 1.0));
    return max((3.14159265358979 - beta - a1 * c1 - a2 * c2) / 3.14159265358979, 0.0);
}

// Normalized open share of a GGX half-maximum specular cone around reflectDir (half-angle atan(sqrt(sqrt(2) - 1) *
// alpha), where D(theta_h) = 0.5 * D(0)) inside the pixel's bent visibility cone (solid-angle half-angle
// acos(1 - open), axis bentNormal, Oat and Sander 2007) relative to its unoccluded share above geomNormal.
float specularConeOpen(float open, vec3 bentNormal, vec3 geomNormal, vec3 reflectDir, float alpha)
{
    if (open >= 0.9999)
        return 1.0;
    const float halfPi = 1.57079632679490;
    const float ggxHalfMax = 0.64359425290558; // sqrt(sqrt(2) - 1)
    float coneAngle = acos(clamp(1.0 - open, 0.0, 1.0));
    float lobeAngle = atan(max(ggxHalfMax * alpha, 0.001303));
    float bentSep = acos(clamp(dot(bentNormal, reflectDir), -1.0, 1.0));
    float normSep = acos(clamp(dot(geomNormal, reflectDir), -1.0, 1.0));
    float visible = sphericalCapIntersection(coneAngle, lobeAngle, bentSep);
    float unblocked = sphericalCapIntersection(halfPi, lobeAngle, normSep);
    return unblocked > 1e-6 ? clamp(visible / unblocked, 0.0, 1.0) : 1.0;
}

// Diffuse kept share (rgb) and normalized specular cone open share (a) from one pixel's OpenShare texel and blocker
// albedo, shared by probe placement, probe integration, and the probe-off composite (#423).
vec4 contactKept(vec4 openBent, vec3 albedo, vec3 toEye, vec3 geomNormal, float roughness)
{
    float r = clamp(roughness, 0.045, 1.0);
    vec3 bent = octDecode(openBent.ba);
    float specOpen = specularConeOpen(openBent.r, bent, geomNormal, reflect(-toEye, geomNormal), r * r);
    return vec4(keptShare(openBent.r, albedo), specOpen);
}

#endif
