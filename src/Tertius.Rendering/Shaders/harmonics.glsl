// The real spherical harmonics of bands 0 to 2, and the irradiance that 9 rgb coefficients of radiance give a surface:
// the screen probes' harmonics (screen_probe.glsl) and the forward objects' own light (forward_light.glsl) share them.
#ifndef TERTIUS_HARMONICS_GLSL
#define TERTIUS_HARMONICS_GLSL

// The 9 real spherical harmonics of bands 0 to 2 at a unit direction.
void harmonicsAt(vec3 d, out float y[9])
{
    y[0] = 0.282095;
    y[1] = 0.488603 * d.y;
    y[2] = 0.488603 * d.z;
    y[3] = 0.488603 * d.x;
    y[4] = 1.092548 * d.x * d.y;
    y[5] = 1.092548 * d.y * d.z;
    y[6] = 0.315392 * (3.0 * d.z * d.z - 1.0);
    y[7] = 1.092548 * d.x * d.z;
    y[8] = 0.546274 * (d.x * d.x - d.y * d.y);
}

// The irradiance over π that a probe's harmonics give a surface of unit normal n, from the 27 coefficients in c[]: the
// radiance's SH convolved with the clamped cosine (Ramamoorthi and Hanrahan 2001), whose bands scale by π, 2π/3 and π/4,
// then over π. Never negative: the band limit can ring below zero behind a bright side.
vec3 harmonicIrradiance(vec3 c[9], vec3 n)
{
    float y[9];
    harmonicsAt(n, y);
    vec3 e = c[0] * y[0];
    for (int i = 1; i < 4; i++)
        e += (2.0 / 3.0) * c[i] * y[i];
    for (int i = 4; i < 9; i++)
        e += 0.25 * c[i] * y[i];
    return max(e, vec3(0.0));
}

#endif
