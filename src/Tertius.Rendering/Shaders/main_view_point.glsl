// The point that a fragment of the main view samples, for every fragment shader that draws with the main view's
// jittered range projections and its eye at the origin: the G-buffer pass, the back-face pass, and the transparent
// pass's glass, fringes and puffs. The passes of other views, the environment maps' faces and the impostors' captures,
// keep the interpolated position.
#ifndef TERTIUS_MAIN_VIEW_POINT_GLSL
#define TERTIUS_MAIN_VIEW_POINT_GLSL

#include "screen.glsl"

// The camera-relative point of this fragment: the view ray through its sample times its view depth, 1 / gl_FragCoord.w.
// The interpolated vertex position is not precise enough on a large triangle: its float vertices lie far from the eye,
// and on a face of a globe 156 km long its error reached meters (issue #365). The rasterizer's 1/w is affine on the
// screen for a flat face, so its error does not grow with the face's size. Every depth range's projection has w = −z,
// and the jitter moves only clip x and y, so the point lies on the ray through the jittered sample that
// gbuffer_surface.glsl rebuilds it on.
vec3 mainViewPoint()
{
    return viewRayThrough(gl_FragCoord.xy) / gl_FragCoord.w;
}

#endif
