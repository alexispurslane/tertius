// THE FAR LIGHT AT A PLACE (#208): the light that arrives at a place along a direction from beyond the far box
// (volume_layout.glsl, THE FAR BOX), read from the far store (EnvironmentMap.FarLight). The far store looks out from the
// eye. Each texel holds the light of the first surface that the store keeps in its direction, and in alpha the inverse of
// that surface's distance from the eye in 1/m, or 0 for the sky. A place away from the eye sees other surfaces in the
// same direction: a wall that the eye sees past can stand in its way, and a window that a near wall hides from the eye
// can lie open before it.
//
// THE LINE. The read follows thin lines from the place. The eye sees the points of a line one after another along an
// arc, from the direction u of the place to the line's own direction, where the line runs to infinity. The line ends at
// the first surface that it goes behind, and takes the light of that surface's texel. A line that goes behind no surface
// ends in the sky or on the surface that the eye sees in the line's own direction, and takes that texel's light. A line
// takes no light when its place already lies behind a surface: the eye sees the surface's other side, and nothing of
// what the place sees. A room that stands across the border took the sunlit outside of its near wall there.
//
// THE ARC. The lines whose directions lie on one half circle from u to −u all follow that half circle, so one march
// along it settles them all. At the angle `at` from u, a line at the angle `line` from u lies at the inverse distance
//     sin(line − at) / (sin(line) r)
// from the eye, where r is the place's distance from the eye. It falls to 0 at at = line. It grows with `line`, so a
// surface ends every line up to some angle, and no line past it.
//
// A line that passes behind the outline of a near surface can go on in the open, where the eye does not see it. The read
// ends it on the near surface's light, so it loses the light beyond. The other error is worse: a read that let such a
// line go on took the sunlit Earth behind the floor of a closed cabin (docs/research/issue-208). For the same reason the
// steps never grow: with steps that cover any arc in 32, the lines passed over the rim of that floor.
//
// Each step reads one texel, never a blend and never a coarser level: a blend of a sunlit ground and the
// dark wall beside it gave the floor of the exit cabin 29 times its light (docs/research/issue-197).
//
#ifndef TERTIUS_FAR_LIGHT_GLSL
#define TERTIUS_FAR_LIGHT_GLSL
#include "sky.glsl"

// RGBA16F, the far store (EnvironmentMap.FarLight), one cube, and its nearest sampler, in the light volume set.
layout(set = VOLUME_SET, binding = 1) uniform textureCubeArray farLight;
layout(set = VOLUME_SET, binding = 2) uniform sampler farSampler;

// The steps of a march along a half circle, two texels each.
int farArcSteps()
{
    return textureSize(samplerCubeArray(farLight, farSampler), 0).x;
}

// The far store's texel that holds the direction `x`, of any length: its light and its inverse distance.
vec4 farTexel(vec3 x)
{
    return textureLod(samplerCubeArray(farLight, farSampler), vec4(x, 0.0), 0.0);
}

// The light of a texel in the unit direction `root`, in root axes. The far store's sky holds no stars, so a sky texel
// takes their mean radiance, which the map adds to its sky in closed form (environmentSpecular, reflectedStars).
vec3 farTexelLight(vec4 texel, vec3 root)
{
    return texel.a == 0.0 ? texel.rgb + starMeanRadianceInRoot(root) : texel.rgb;
}

// Whether a line ends at a texel of its arc (THE ARC). `line` and `at` hold the cosine and the sine of the line's and
// the texel's angle from u, `inverse` the texel's inverse distance and `reach` the place's distance from the eye.
bool farLineEnds(vec2 line, vec2 at, float inverse, float reach)
{
    return line.x * at.y >= line.y * (at.x - inverse * reach);
}
#endif
