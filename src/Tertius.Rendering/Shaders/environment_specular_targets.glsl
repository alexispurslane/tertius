#ifndef TERTIUS_ENVIRONMENT_SPECULAR_TARGETS_GLSL
#define TERTIUS_ENVIRONMENT_SPECULAR_TARGETS_GLSL

// THE EASED LEVELS of the specular maps (#112): the levels that a surface reads where reflection rays do not give its whole
// reflection, from PrefilterLevels.FirstEased on. Each layer of them moves to its latest filter by THE EASE OF A REDRAWN
// FACE (face_ease.glsl), so a redrawn face does not step the light of a rough surface. environment_prefilter.comp writes a
// captured face's filter here, and environment_specular_ease.comp moves the images to it on each draw. The sharper levels
// take a capture at once: a blend of two captures would show a mirror two pictures.
//
// The buffer's layout matches PrefilterLevels.TargetBytes. A map holds its eased levels from the sharpest, each level its
// six faces, each face its rows. `easedSize` is the width of the first eased level's faces in texels, and the last level's
// is 4 (PrefilterLevels.SmallestFaceSize). Each level has a quarter of the texels of the one before, so the sums have a
// closed form.
layout(set = 0, binding = 4, std430) buffer SpecularTargets
{
    uint endDraw[6 * 42]; // the last draw of each layer's move. 42 is EnvironmentChain.MaxMaps
    uvec2 texels[];       // four halves each, as the images hold
} specularTargets;

// The place in `texels` of a texel of the eased level whose faces are `size` texels wide. `layer` = 6 · map + face.
uint specularTargetIndex(uint easedSize, uint size, uint layer, uvec2 xy)
{
    uint mapTexels = 8u * easedSize * easedSize - 32u;
    uint levelFirst = 8u * (easedSize * easedSize - size * size);
    return layer / 6u * mapTexels + levelFirst + (layer % 6u * size + xy.y) * size + xy.x;
}

#endif
