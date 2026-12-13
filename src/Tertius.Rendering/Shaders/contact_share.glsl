// The share of the diffuse indirect light that a pixel keeps under contact occlusion (contact_occlusion.comp): its open
// share, and the blocked rest times its blockers' albedo (THE BLOCKERS' OWN LIGHT in contact_occlusion.comp). The
// composite multiplies the diffuse indirect light by it, and the screen probes' integration divides by the larger of
// its value at the pixel and at the probes' pixels (THE BLOCKERS THAT THE PROBES SEE in screen_probe_integrate.comp).
#ifndef TERTIUS_CONTACT_SHARE_GLSL
#define TERTIUS_CONTACT_SHARE_GLSL

vec3 keptShare(float open, vec3 blockerAlbedo)
{
    return open + (1.0 - open) * blockerAlbedo;
}

#endif
