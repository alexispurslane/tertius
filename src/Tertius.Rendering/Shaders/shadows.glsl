// The shadows of the lights (https://github.com/alexispurslane/tertius/wiki/local-light-shadows): the cascade sets of the far lights (ShadowCascades.cs,
// ShadowPass.cs), the far shadows of each far light, and the tiles of the near lights (ShadowTiles.cs, LocalShadowPass.cs).
// Needs frame.glsl and gbuffer_inputs.glsl.
//
// The main view's cascade selection is by view depth. Over the last 10% of each cascade the result blends into the next cascade,
// and the last cascade fades out to fully lit at 2 km, so there are no shadow-map shadows beyond it.
//
// Filtering: the 4 × 4 bilinear comparisons one texel apart of hardware PCF, which together cover 5 × 5 texels with a
// smooth tent-like weight, and reach 2.5 texels from the lookup (ShadowBias.FilterReachTexels). Both the cascades and
// the tiles compute them with exact weights from gathers (filteredCascade, tileLitFraction). Past a caster's edge the
// map holds no caster, and the map's edge lies within half a texel of the caster's real edge, so the filter's lit
// fraction under the real edge is up to DoubtfulLitFraction. So the cascades' sun share is lightOutsideShadow of the
// lit fraction, 0 up to DoubtfulLitFraction: the blur lies on the lit side of each edge and puts no light inside a
// shadow (t8-rjno, t1-gout). The tiles keep the symmetric filter (tileShadow).
//
// Bias, in parts that each scale with the texel size
// (https://github.com/alexispurslane/tertius/wiki/local-light-shadows, decision 33, and ARCHITECTURE.md, "Shadow
// bias"):
//  - The cascades compare each texel toward the light against the receiver's own plane at that texel's center, and
//    each texel away from the light against the receiver's own depth (filteredCascade, #235). Toward the light, a
//    caster thinner than the filter's reach times its slope, such as a slab 2 cm thick on a floor, lies behind that
//    plane, so it does not shadow its own top. Away from the light, the plane would pass behind a wall that stands
//    behind a lit floor, so those texels keep the receiver's depth. The casters of the cascades take a small
//    slope-scaled bias, ShadowBias.CascadeSlopeBias, which keeps a lit floor lit where the filter reaches across its
//    crease to a sunlit wall, and is too small to move a face past a wall 10 cm thick.
//  - The tiles' casters take a slope-scaled bias, ShadowBias.SlopeBias, that covers the receiver's slope over the
//    filter's reach along a texel axis, because every tap of the tiles compares against the receiver's own depth. On a
//    slope diagonal to the texel grid the corner texels lie up to 2.5 texels off along both axes, and Vulkan lets the
//    slope be the larger of the two axes' slopes, so their comparisons can fall a little short.
//  - A normal offset of one texel, scaled by sin(angle to the light), frame.shadowParams.y, which the batcher writes in
//    every frame for the cascades and the tiles alike, plus half a texel of constant depth bias for the cascades. The
//    receiver's plane passes through the lookup, so in the cascades the offset also keeps each texel's comparison a
//    texel's slope clear of the receiver's own face.
#ifndef TERTIUS_SHADOWS_GLSL
#define TERTIUS_SHADOWS_GLSL

#include "cube_faces.glsl"
// The cascade filter reads its texels through linearClamp, as gathers without a comparison.
#include "brdf.glsl"

// ShaderConstants.TileCornerMeans: whether tileLitFraction reads a tile's texels as sixteen corner means, or as nine
// gathers.
layout(constant_id = 11) const bool tileCornerMeans = false;

// The bilinear comparisons of the shadow filter along one axis, one texel apart, in the cascades and the tiles. One
// texel of a straight edge's travel across the filter changes its lit fraction by 1 / FilterTapsPerAxis. A change of it
// changes three more places with it: ShadowBias.FilterReachTexels, (FilterTapsPerAxis + 1) / 2, which sizes the biases
// and the maps' margins; tileLitFraction's reads, written for 4 taps; and CascadeDoubtfulLitFraction in ShadowTests.
const int FilterTapsPerAxis = 4;

// The steepest receiver plane whose depth the cascade filter extrapolates, as the tangent of the angle between the
// plane's normal and the light: about 87°. Measured by a sweep: every shadow test passed from 5 up and without a clamp,
// and at 2 or less lit ground, a thin slab and a smooth sphere under a low sun took acne (#235). The clamp guards only
// against acne, not against leaks: the taps toward the light, the only ones that compare against the plane, weigh at
// most 5/8 of the filter, and lightOutsideShadow turns a lit fraction of 5/8 into no light. So a steep plane cannot
// light a receiver whose other taps see a caster, such as a hair card edge-on to the light, which takes full light.
const float SteepestReceiverTangent = 20.0;

// The change of reversed depth per texel along the cascade map's x and y of a receiver plane with the world normal
// `normal`, which faces the light, in the orthographic cascade `viewProj`. The plane's slope is clamped to
// SteepestReceiverTangent, so a receiver edge-on to the light does not extrapolate without bound.
vec2 receiverSlope(mat4 viewProj, vec3 normal)
{
    // The rows of an orthographic cascade are perpendicular: x and y across the map, z toward the light.
    vec3 xRow = vec3(viewProj[0][0], viewProj[1][0], viewProj[2][0]);
    vec3 yRow = vec3(viewProj[0][1], viewProj[1][1], viewProj[2][1]);
    vec3 zRow = vec3(viewProj[0][2], viewProj[1][2], viewProj[2][2]);
    vec3 along = vec3(dot(normal, xRow) / dot(xRow, xRow), dot(normal, yRow) / dot(yRow, yRow),
        dot(normal, zRow) / dot(zRow, zRow));
    // A step within the plane moves clip z by −(along.x dx + along.y dy) / along.z, and a texel spans 2 / size of x.
    vec2 perTexel = -along.xy / max(along.z, 1e-20) * (2.0 * frame.shadowParams.x);
    // The plane at the steepest tangent changes depth by that tangent times a texel's meters times the depth per meter.
    float steepest = SteepestReceiverTangent * (2.0 * frame.shadowParams.x / length(xRow)) * length(zRow);
    float slope = length(perTexel);
    return slope > steepest ? perTexel * (steepest / slope) : perTexel;
}

// The lit fraction of the cascade's texels around `coordinate` for a receiver plane at depth `reference` with the
// change of depth per texel `slope` (receiverSlope): the FilterTapsPerAxis × FilterTapsPerAxis bilinear comparisons
// one texel apart, computed with exact weights over the 5 × 5 texels (1 − f, 1, 1, 1, f along each axis, f the lookup's
// place within its texel), as tileLitFraction weighs them. Each texel toward the light compares against the
// receiver's plane at the texel's center, where the map holds the depth of the caster that covers it. So a caster that
// lies behind the receiver's plane there never shadows it, however thin it is (#235). Each texel away from the light
// compares against the receiver's own depth.
float filteredCascade(vec2 coordinate, float layer, float reference, vec2 slope)
{
    float size = 1.0 / frame.shadowParams.x;
    vec2 corner = coordinate * size - 2.0;
    vec2 first = floor(corner);
    vec2 f = corner - first;
    // The lookup lies at first + 2 + f in texels, so the center of texel first + (i, j) lies i − 1.5 − f from it.
    float base = reference - dot(slope, f + 1.5);
    float wx[6] = float[6](1.0 - f.x, 1.0, 1.0, 1.0, f.x, 0.0);
    float wy[6] = float[6](1.0 - f.y, 1.0, 1.0, 1.0, f.y, 0.0);
    float lit = 0.0;
    for (int j = 0; j < 3; j++)
    {
        float upper = 0.0, lower = 0.0;
        for (int i = 0; i < 3; i++)
        {
            // A gather at the shared corner of four texels reads exactly those four: w the upper left, z the upper
            // right, x the lower left and y the lower right, with the upper row the one of the smaller index.
            vec2 at = (first + vec2(float(2 * i) + 1.0, float(2 * j) + 1.0)) / size;
            vec4 g = textureGather(sampler2DArray(shadowCascades, linearClamp), vec3(at, layer), 0);
            // Reversed depth: a texel lets the light through where the receiver lies as near the light as its caster.
            // The plane raises the reference only toward the light. Away from the light, past a crease such as the foot
            // of a wall behind a lit floor, the plane would pass behind the wall and shadow the floor.
            float r = base + dot(slope, vec2(float(2 * i), float(2 * j)));
            vec4 plane = max(vec4(r, r + slope.x, r + slope.y, r + slope.x + slope.y), reference);
            upper += wx[2 * i] * step(g.w, plane.x) + wx[2 * i + 1] * step(g.z, plane.y);
            lower += wx[2 * i] * step(g.x, plane.z) + wx[2 * i + 1] * step(g.y, plane.w);
        }
        lit += wy[2 * j] * upper + wy[2 * j + 1] * lower;
    }
    return lit * (1.0 / 16.0);
}

// The largest lit fraction of a lookup that a caster can still cover (t1-gout): one half for the filter's blur, which is
// half lit at the map's edge, plus the half texel by which the map's edge can lie inside the caster's real edge, at the
// filter's change of 1 / FilterTapsPerAxis per texel. A map texel holds a caster only if the caster covers the texel's
// center, so the map's edge lies within half a texel of the real edge. Along an edge at an angle to the grid the
// rounding averages, and the largest lit fraction on the real edge is the same at 45 degrees and less between
// (docs/research/shadow-grid-phase/README.md, "The remedy").
const float DoubtfulLitFraction = 0.5 + 0.5 / float(FilterTapsPerAxis);

// The sun's share at a receiver whose cascade filter is lit by the fraction `litFraction`: 0 up to DoubtfulLitFraction,
// then rising to 1. So the filter's blur and the rounding of the map's edge to texel centers lie on the lit side of the
// caster's real edge, and no sunlight falls inside a shadow at any place of the texel grid (t8-rjno, the user's choice of
// 2026-11-21; t1-gout). A lookup u texels past the map's edge of a straight caster is lit by 1/2 + u / FilterTapsPerAxis
// up to u = FilterTapsPerAxis / 2. With 4 taps the share is 0 up to u = 1/2 and rises to 1 over the next 1.5 texels: a lit
// area loses 1.25 texels at each edge, a quarter texel more than a rule that starts at one half. The rule trades light
// under partly covered receivers for no leak at a rounded edge, so a caster narrower than 1.5 texels casts 8/3 of its
// true shadow (t1-gout, "A stated limit of the rule"). One bilinear comparison showed a crawling staircase.
//
// The rule is clamp((litFraction - D) / (1 - D), 0, 1), with D = DoubtfulLitFraction = 5/8. The code writes it in two
// steps only for the cost on Apple's M1, and the two steps give the same share to within 6e-8 for every litFraction in
// [0, 1]. The first step, 2 litFraction - 2 D, has factors that the M1 encodes in the instruction, and its clamp at 1
// never binds, because litFraction - D is at most 1 - D = 3/8. The second clamp never binds either: the product is at
// most 1. It stays because the M1 saturates for free. The rule in one step needs two constants in registers at each of the 24 lookups
// of direct_key_fill.frag. That raised the shader from register 115 to 116, where the M1 keeps 384 resident threads
// instead of 448, and cost 0.13 ms to 0.28 ms of the direct pass in every view, with sun or without (t1-gout, "The
// cost"; t2-x53j).
float lightOutsideShadow(float litFraction)
{
    float twice = clamp(2.0 * litFraction - 2.0 * DoubtfulLitFraction, 0.0, 1.0);
    return clamp(twice * (0.5 / (1.0 - DoubtfulLitFraction)), 0.0, 1.0);
}

// The sun's share from one cascade of one cascade set at a world position, with geometricNormal and sinTheta as in
// cascadeShadow. Each cascade applies lightOutsideShadow before cascadeShadow blends two of them.
float sampleCascade(uint set, uint cascade, vec3 position, vec3 geometricNormal, float sinTheta)
{
    float texel = frame.shadowTexel[cascade];
    vec3 lookup = position + geometricNormal * (frame.shadowParams.y * texel * sinTheta);
    mat4 viewProj = frame.cascadeSets[set].viewProj[cascade];
    vec4 clip = viewProj * vec4(lookup, 1.0);
    float reference = clip.z + frame.shadowParams.z;
    // ShadowMap.Layer: the layers of a set follow those of the sets before it.
    float layer = float(set * 4u + cascade);
    return lightOutsideShadow(
        filteredCascade(clip.xy * 0.5 + 0.5, layer, reference, receiverSlope(viewProj, geometricNormal)));
}

// How far a world position is beyond the shadow maps: 0 where they shadow it, 1 past their end, and a smooth step over
// the last cascade's fade, where the maps' shadow fades out. A far shadow of a caster that the light's own set also draws
// counts by this weight, so the two shadows hand over without a seam. Every set has the same splits.
float beyondShadowMaps(vec3 position)
{
    uint count = frame.counts.z;
    if (count == 0u)
        return 1.0;
    float depth = dot(position, frame.cameraForward.xyz);
    float start = frame.shadowBlendStart[count - 1u], end = frame.shadowSplits[count - 1u];
    return depth >= end ? 1.0 : smoothstep(0.0, 1.0, clamp((depth - start) / (end - start), 0.0, 1.0));
}

// The fraction of a light that its cascade set lets through at a world position. geometricNormal is the interpolated
// vertex normal, which faces the light, and sinTheta the sine of its angle with the direction toward the light: 1 for a
// hair card edge-on to the light.
float cascadeShadow(uint set, vec3 position, vec3 geometricNormal, float sinTheta)
{
    uint count = frame.counts.z;
    if (count == 0u)
        return 1.0;
    // The eye is at the origin of world space for every pass that shades.
    float depth = dot(position, frame.cameraForward.xyz);
    uint cascade = 0u;
    while (cascade < count && depth >= frame.shadowSplits[cascade])
        cascade++;
    if (cascade == count)
        return 1.0;

    float lit = sampleCascade(set, cascade, position, geometricNormal, sinTheta);
    float blendStart = frame.shadowBlendStart[cascade];
    if (depth > blendStart)
    {
        float t = (depth - blendStart) / (frame.shadowSplits[cascade] - blendStart);
        float next = cascade + 1u < count ? sampleCascade(set, cascade + 1u, position, geometricNormal, sinTheta) : 1.0;
        lit = mix(lit, next, smoothstep(0.0, 1.0, t));
    }
    return lit;
}

// The views that are not the main view, the environment faces, pick the finest cascade whose box holds the point
// (https://github.com/alexispurslane/tertius/wiki/environment-map, "The shadow maps in a face"). View depth along the camera's forward axis holds
// only for points in the main view's frustum: a point behind the camera has a negative depth, and cascade 0 does not hold
// it once it lies more than a few meters back. Each set has its own boxes, along its own light.

// How far the filter's taps compare from the lookup, in texels: the 5 × 5 texels around the lookup's texel, up to 2
// texels from it. The C# twin is ShadowBias.FilterClearanceTexels.
const float FilterClearanceTexels = 2.0;

// A position in the clip space of a cascade box: xy in [−1, 1] across the box, z in [0, 1] along the light.
vec3 cascadeClip(uint set, uint cascade, vec3 position)
{
    return (frame.cascadeSets[set].viewProj[cascade] * vec4(position, 1.0)).xyz;
}

// How far across a cascade box a clip position lies: 0 at the box's center, 1 at the margin of the filter, more beyond.
// The margin keeps a held point the filter's reach plus the normal offset (frame.shadowParams.y) from the box's edge.
float acrossBox(vec3 clip)
{
    float margin = 2.0 * (FilterClearanceTexels + frame.shadowParams.y) * frame.shadowParams.x;
    return max(abs(clip.x), abs(clip.y)) / (1.0 - margin);
}

// Whether a cascade box holds a clip position with the margin of the filter.
bool boxHolds(vec3 clip)
{
    return acrossBox(clip) <= 1.0 && clip.z >= 0.0 && clip.z <= 1.0;
}

// The finest cascade of a set whose box holds a world position, or frame.counts.z when none does.
uint holdingCascade(uint set, vec3 position)
{
    uint count = frame.counts.z;
    uint cascade = 0u;
    while (cascade < count && !boxHolds(cascadeClip(set, cascade, position)))
        cascade++;
    return cascade;
}

// How far a world position held by the coarsest box alone lies into that box's outer tenth: 0 inside it, to 1 at its edge.
float coarsestBoxFade(uint set, vec3 position)
{
    float across = acrossBox(cascadeClip(set, frame.counts.z - 1u, position));
    return smoothstep(0.0, 1.0, clamp((across - 0.9) / 0.1, 0.0, 1.0));
}

// How far a world position is beyond a set's maps by the finest box that holds it: 0 in a box finer than the coarsest,
// to 1 over the coarsest box's outer tenth, and 1 outside every box. A far shadow of a caster that the light's own set
// also draws counts by this weight, as beyondShadowMaps does for the main view.
float beyondShadowMapsHolding(uint set, vec3 position)
{
    uint count = frame.counts.z;
    if (count == 0u)
        return 1.0;
    uint cascade = holdingCascade(set, position);
    if (cascade == count)
        return 1.0;
    return cascade + 1u == count ? coarsestBoxFade(set, position) : 0.0;
}

// The fraction of a light that its cascade set lets through at a world position, from the finest cascade whose box holds
// it. In the coarsest box's outer tenth the map shadow fades out by the weight of beyondShadowMapsHolding.
// geometricNormal and sinTheta are as in cascadeShadow.
float cascadeShadowHolding(uint set, vec3 position, vec3 geometricNormal, float sinTheta)
{
    uint count = frame.counts.z;
    if (count == 0u)
        return 1.0;
    uint cascade = holdingCascade(set, position);
    if (cascade == count)
        return 1.0;
    float lit = sampleCascade(set, cascade, position, geometricNormal, sinTheta);
    return cascade + 1u == count ? mix(lit, 1.0, coarsestBoxFade(set, position)) : lit;
}

// The fraction of a light's disc (angular radius lightRadius) hidden by an occluder's disc (angular radius
// occluderRadius) whose center is `separation` radians from the light's center.
float discCoverage(float lightRadius, float occluderRadius, float separation)
{
    if (separation >= lightRadius + occluderRadius)
        return 0.0;
    if (occluderRadius > 4.0 * lightRadius)
    {
        // A planet seen from near its surface. Its limb is almost straight across the small disc of the light, so the
        // hidden part is a circular segment. x is the light center's distance outside the limb, in light radii.
        // This form also avoids the float cancellation of the general formula when the radii differ a lot.
        float x = clamp((separation - occluderRadius) / lightRadius, -1.0, 1.0);
        return (acos(x) - x * sqrt(1.0 - x * x)) / PI;
    }
    if (separation <= abs(occluderRadius - lightRadius))
        return occluderRadius >= lightRadius ? 1.0 : (occluderRadius * occluderRadius) / (lightRadius * lightRadius);
    // Two discs of similar size, such as a moon eclipsing the sun: the exact lens area.
    float d = separation, r1 = lightRadius, r2 = occluderRadius;
    float d2 = d * d, r1s = r1 * r1, r2s = r2 * r2;
    float a1 = r1s * acos(clamp((d2 + r1s - r2s) / (2.0 * d * r1), -1.0, 1.0));
    float a2 = r2s * acos(clamp((d2 + r2s - r1s) / (2.0 * d * r2), -1.0, 1.0));
    float k = 0.5 * sqrt(max((-d + r1 + r2) * (d + r1 - r2) * (d - r1 + r2) * (d + r1 + r2), 0.0));
    return clamp((a1 + a2 - k) / (PI * r1s), 0.0, 1.0);
}

// The far shadows of one light: an analytic eclipse test of its disc, of angular radius angularRadius, against the
// bounding sphere of every caster of its occluder range, occluders.x to occluders.x + occluders.y − 1. A sphere shadows
// only points outside it, so a caster never shadows its own surface. The first occluders.z spheres belong to casters that
// the light's cascade set also draws: they count by beyondMaps, the weight of the far shadow where the maps end
// (beyondShadowMaps). Eclipse.Visibility is the same test on the CPU. L is the unit direction toward the light.
float farShadowVisibility(vec3 position, vec3 L, float angularRadius, uvec3 range, float beyondMaps)
{
    float lightRadius = max(angularRadius, 1e-5);
    float visibility = 1.0;
    for (uint i = 0u; i < range.y; i++)
    {
        float weight = i < range.z ? beyondMaps : 1.0;
        if (weight <= 0.0)
            continue;
        vec4 occluder = occluders[range.x + i];
        vec3 toCenter = occluder.xyz - position;
        float distanceToCenter = length(toCenter);
        if (distanceToCenter <= occluder.w)
            continue;
        // The test above makes the ratio below 1 only in exact arithmetic: a division may be off by 2.5 ULP, and for a
        // distance within 2 ULP of the radius, such as on a planet's own ground, the ratio can come out above 1.
        float occluderRadius = asin(min(occluder.w / distanceToCenter, 1.0));
        // atan2 of |cross| and dot keeps precision at small angles, where acos(dot) does not.
        float separation = atan(length(cross(toCenter, L)), dot(toCenter, L));
        visibility *= 1.0 - weight * discCoverage(lightRadius, occluderRadius, separation);
    }
    return visibility;
}

// Where a lookup of a near light's atlas tile falls (tileLookupOf): its reversed depth, its tile's layer, the filter's first
// texel and its place within it, and the bounds of the window that holds the filter's 5 × 5 texels.
struct TileLookup
{
    vec3 ndc;
    float layer;
    vec2 first;
    vec2 f;
    vec2 bounds;   // the least (x) and the greatest (y) reversed depth of the window (shadow_bounds.comp)
};

// The lookup of tileLitFraction, with the normal offset at the receiver's distance and the casters' slope-scaled bias.
TileLookup tileLookupOf(GpuLight light, vec3 position, vec3 L, float d, vec3 geometricNormal, float sinTheta)
{
    // A point light's six views follow the cube faces in layer order (ShadowTiles.AddViews).
    uint view = light.shadow.y + (light.shadow.z > 1u ? cubeFaceOf(-L) : 0u);
    GpuShadowTile tile = shadowTiles[view];
    vec3 lookup = position + geometricNormal * (frame.shadowParams.y * tile.texelPerMeter * d * sinTheta);
    vec4 clip = tile.viewProj * vec4(lookup, 1.0);
    // The near plane floors the divisor, which is the lookup's depth along the view axis: a lookup nearer the light than
    // the near plane gets the depth 1, nearest the light, which no clamped caster passes, so the floor changes no result.
    TileLookup t;
    t.ndc = clip.xyz / max(clip.w, tile.near);
    vec2 uv = t.ndc.xy * 0.5 + 0.5;
    float size = float(textureSize(shadowAtlas, 0).x);
    t.layer = float(tile.layer);

    // The filter's 4 × 4 bilinear taps at −1.5 to 1.5 texels, computed exactly: it weighs the 5 × 5 texels from texel `first` by (1 − f, 1, 1, 1, f) along each axis, f the lookup's place within its texel. The hardware's
    // filter at the lookup's own place rounds f to the device's sub-texel precision, which Vulkan lets be as coarse as
    // 4 bits, so tileLitFraction applies f itself.
    vec2 corner = uv * size - 2.0;
    t.first = floor(corner);
    t.f = corner - t.first;

    // The bounds texel at floor(first / 2) holds the least (x) and the greatest (y) reversed depth of texels 2k to 2k + 5,
    // which hold the 5 × 5 (shadow_bounds.comp). Below the least, every one of them lies nearer the light than the
    // lookup, every comparison fails and the filter gives 0; at the greatest or above, none does, every one passes and it
    // gives 1. So the bounds decide those pixels with the filter's own result. The clamp comes before the conversion to
    // int, which is undefined for a float out of range; the filter's texels clamp to the tile's edge as the bounds' do.
    vec2 lastWindow = vec2(textureSize(shadowBounds, 0).xy - 1);
    ivec2 window = ivec2(clamp(floor(corner * 0.5), vec2(0.0), lastWindow));
    t.bounds = texelFetch(shadowBounds, ivec3(window, int(tile.layer)), 0).rg;
    return t;
}

// Whether the lookup's bounds show every tap of the filter shadowed, where tileLitFraction returns 0 exactly.
bool fullyShadowed(TileLookup t)
{
    return t.ndc.z < t.bounds.x;
}

// The lit fraction of a near light's shadow filter at a world position (https://github.com/alexispurslane/tertius/wiki/local-light-shadows, "Sampling"):
// the one tile of a spot light, or the tile of the cube face of a point light that holds the direction from the light to
// the position. The filter's FilterTapsPerAxis × FilterTapsPerAxis PCF taps (the reads below are written for 4), computed
// with exact weights, with the normal offset at the receiver's distance and the casters' slope-scaled bias, as the
// cascades take them. Texels past the tile clamp to its edge. The tile's bounds skip the reads where every comparison
// agrees. L is the unit direction toward the light and d its distance; geometricNormal and sinTheta are as in
// cascadeShadow.
//
// Two ways to read the 5 × 5 texels give the same sum, and tileCornerMeans picks one for the device's driver
// (VulkanRenderer.HeldValuesCost). Nine gathers are the fewest reads. Each returns four comparisons, so the shader holds
// 36 values until the weights reduce them. Sixteen corner means are more reads of one value each. A driver that prices
// each read runs the gathers faster, and one that prices the held values runs the means faster (t2-gfq5).
float tileLitFraction(GpuLight light, vec3 position, vec3 L, float d, vec3 geometricNormal, float sinTheta)
{
    TileLookup t = tileLookupOf(light, position, L, d, geometricNormal, sinTheta);
    vec3 ndc = t.ndc;
    vec2 first = t.first;
    vec2 f = t.f;
    float size = float(textureSize(shadowAtlas, 0).x);
    float layer = t.layer;
    if (fullyShadowed(t))
        return 0.0;
    if (ndc.z >= t.bounds.y)
        return 1.0;

    if (tileCornerMeans)
    {
        // The weights (1 − f, 1, 1, 1, f) of an axis are 1 − f times the four texels from texel 0, plus f times the four
        // texels from texel 1. So the filter is the blend of four sums of 4 × 4 texels by f, and each sum is four means
        // of 2 × 2 texels. A bilinear comparison at the shared corner of four texels is their mean at any sub-texel
        // precision, because each of its weights is a half. The corner x of an axis lies between the texels x and x + 1:
        // the even corners make the sum from texel 0, and the odd corners the sum from texel 1.
        float means = 0.0;
        for (int y = 0; y < 4; y++)
        {
            float wy = (y & 1) == 0 ? 1.0 - f.y : f.y;
            for (int x = 0; x < 4; x++)
            {
                float wx = (x & 1) == 0 ? 1.0 - f.x : f.x;
                vec2 at = (first + vec2(float(x) + 1.0, float(y) + 1.0)) / size;
                means += wx * wy * textureGrad(sampler2DArrayShadow(shadowAtlas, shadowSampler),
                    vec4(at, layer, ndc.z), vec2(0.0), vec2(0.0));
            }
        }
        // Each mean stands for four texels, and the weights of the 5 × 5 texels add up to 16.
        return means * (4.0 / 16.0);
    }

    // Nine gathers of 2 × 2 comparisons read the 5 × 5 texels and one unweighted column and row beyond them.
    float wx[6] = float[6](1.0 - f.x, 1.0, 1.0, 1.0, f.x, 0.0);
    float wy[6] = float[6](1.0 - f.y, 1.0, 1.0, 1.0, f.y, 0.0);
    float lit = 0.0;
    for (int j = 0; j < 3; j++)
    {
        float upper = 0.0, lower = 0.0;
        for (int i = 0; i < 3; i++)
        {
            // A gather at the shared corner of four texels compares exactly those four: w the upper left, z the upper
            // right, x the lower left and y the lower right, with the upper row the one of the smaller index.
            vec2 at = (first + vec2(float(2 * i) + 1.0, float(2 * j) + 1.0)) / size;
            vec4 g = textureGather(sampler2DArrayShadow(shadowAtlas, shadowSampler), vec3(at, layer), ndc.z);
            upper += wx[2 * i] * g.w + wx[2 * i + 1] * g.z;
            lower += wx[2 * i] * g.x + wx[2 * i + 1] * g.y;
        }
        lit += wy[2 * j] * upper + wy[2 * j + 1] * lower;
    }
    return lit * (1.0 / 16.0);
}

// The share of a near light that its atlas tiles let through at a world position, with the arguments of
// tileLitFraction. The tiles keep the symmetric filter: the share is the lit fraction, so half the blur lies inside the
// shadow. lightOutsideShadow on the tiles was tried and refused (t1-gout): it made every lamp's shadow sharper and
// darker, which the user does not accept, and raised the floor's acne by 8/3. The tiles' leak under a caster's edge is
// small: about 6 pixels down a beam's face below a ceiling lamp of the exit cabin (t1-hdtm).
float tileShadow(GpuLight light, vec3 position, vec3 L, float d, vec3 geometricNormal, float sinTheta)
{
    return tileLitFraction(light, position, L, d, geometricNormal, sinTheta);
}

#endif
