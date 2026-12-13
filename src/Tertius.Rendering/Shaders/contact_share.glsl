// The share of the diffuse indirect light that a pixel keeps under contact occlusion (contact_occlusion.comp): its open
// share, and the blocked rest times its blockers' albedo (THE BLOCKERS' OWN LIGHT in contact_occlusion.comp). The
// screen probes' integration multiplies their diffuse light by it over the larger of its value at the pixel and at the
// probes' pixels (THE BLOCKERS THAT THE PROBES SEE in screen_probe_integrate.comp). With the probes off, the composite
// multiplies the environment's diffuse light by it.
#ifndef TERTIUS_CONTACT_SHARE_GLSL
#define TERTIUS_CONTACT_SHARE_GLSL

vec3 keptShare(float open, vec3 blockerAlbedo)
{
    return open + (1.0 - open) * blockerAlbedo;
}

#endif
