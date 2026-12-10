#ifndef TERTIUS_FACE_EASE_GLSL
#define TERTIUS_FACE_EASE_GLSL

// THE EASE OF A REDRAWN FACE: a draw captures a few faces of a map, and the light that a sum over the six faces gives must
// not step when one of them is new. So a reader keeps one part of its sum per face, and each part moves linearly from the
// value that the last draw showed to the sum of its face's latest capture (the target). The move starts on the capture's
// draw and takes EnvironmentMap.BlendFrames draws, that draw included. The last of them is the part's end draw. A refresh
// of every face has a move of one draw, so it shows its target at once and does not use the value shown before.
// The map's irradiance (environment_irradiance_combine.comp), the eased levels of its specular maps
// (environment_specular_ease.comp) and the light volume's far lobes (volume_border.comp) follow this rule.

// The end draw of a move that starts on draw `draw` and takes `blendFrames` draws, at least 1.
uint easeEnd(uint draw, uint blendFrames)
{
    return draw + blendFrames - 1u;
}

// The draws of the move after draw `draw`: 0 on its last draw, and negative after it. The signed difference also holds
// across the wrap of the uint draw counter.
int easeDrawsLeft(uint endDraw, uint draw)
{
    return int(endDraw - draw);
}

// The part that a draw shows, with `drawsLeft` draws of the move after it.
vec4 easedPart(vec4 shown, vec4 target, int drawsLeft)
{
    return drawsLeft > 0 ? mix(shown, target, 1.0 / float(drawsLeft + 1)) : target;
}

#endif
