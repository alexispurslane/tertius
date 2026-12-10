#ifndef TERTIUS_VOLUME_RECEIVE_GLSL
#define TERTIUS_VOLUME_RECEIVE_GLSL

#ifndef VOLUME_BINDING
#define VOLUME_BINDING 5
#endif
#define VOLUME_ACCESS readonly
#include "volume.glsl"

// The bits of one level in the corners that a pixel keeps (applyLightVolumeSplit): bits 8 × level to 8 × level + 7.
const uint CornersPerLevel = 8u;

// THE HAND-DOWN (#146): the levels read a place from the finest out. A level reads the part `share` (readShare) of the
// weight that the finer levels left, `remaining`, and keeps the part of what it reads that its corners see
// (volumeBlendLobes). The rest goes on in `remaining` to the next coarser level, whose corners lie farther out, so
// that some of their lines can pass around a small occluder that closes every line of the finer level. `blind` is the
// part of `remaining` that a level handed on because its corners did not see it: past the last level it stays dark,
// and never takes the environment's light, which would open a closed room (#100). A level reads its own part of the
// weight, `remaining` − `blind`, by its own lines, and keeps the part `seenOwn` of it. It reads the handed-down part,
// `blind`, by the lines that meet the finest planes (THE LINES' OCCLUDERS in volume.glsl), and keeps the part
// `seenBlind` of it. Returns the weights of the two reads, own in x and handed-down in y, and its caller adds
// weight × (lobes − seen × the empty read) for each.
vec2 handDown(float share, float seenOwn, float seenBlind, inout float remaining, inout float blind)
{
    vec2 weight = vec2(remaining - blind, blind) * share;
    blind += weight.x * (1.0 - seenOwn) - weight.y * seenBlind;
    remaining -= weight.x * seenOwn + weight.y * seenBlind;
    return weight;
}

// Remaining environment transmission along `direction` at `position`, offset along `geometricNormal`, through the
// corners `corners` that applyLightVolumeSplit kept at the same place (#137): a corner's line does not depend on the
// direction, so the transmission tests no line of its own. It blends both parts of a level's weight (THE HAND-DOWN)
// from the level's one byte. A kept corner counts whole, so the transmission differs from the place's own read only
// where a corner's share lies strictly between 0 and 1 (volumeCornerBits), and where a level reads its own and
// handed-down weight by lines that keep different corners.
float volumeTransmissionAt(vec3 position, vec3 geometricNormal, vec3 direction, uint corners)
{
    float transmission = 1.0;
    float remaining = 1.0;
    float blind = 0.0;
    for (int level = 0; level < Levels && remaining > 0.0; ++level)
    {
        vec4 grid = volume.grids[level];
        vec3 p = (position - grid.xyz) / grid.w;
        float share = readShare(level, grid, p);
        if (remaining * share == 0.0)
            continue;
        vec4 unusedDiffuse;
        float open;
        float shares[8];
        volumeSharesOfBits((corners >> (CornersPerLevel * uint(level))) & 0xffu, shares);
        VolumeCorners levelCorners = volumeCornersOf(level, p, geometricNormal);
        float seen = volumeBlendLobes(
            level, p, geometricNormal, levelCorners, shares, false, direction, true, direction, unusedDiffuse, open);
        vec2 weight = handDown(share, seen, seen, remaining, blind);
        transmission += (weight.x + weight.y) * (open - seen);
    }
    return clamp(transmission - blind, 0.0, 1.0);
}

// THE MAP'S FADE (#191): the outer grid's share of a broad read while the border carries the far light, in its 1 m cells
// from the camera. The volume alone lights a surface up to 5 m, the map at the eye alone from 8 m, and the smooth curve
// has no kink at either end. The two disagree at a far surface, so a fade over 1 m showed as a band.
// The other reads keep readShare, 1 up to 6.5 m: they take the environment through the transmission, where the weight
// that no level reads counts as open, so this fade would let the sky into a closed room from 5 m on.
const float MapFadeStart = 5.0;
const float MapFadeEnd = 8.0;
float mapFadeShare(vec4 grid, vec3 p)
{
    vec3 offset = abs(p + grid.xyz / grid.w);
    return 1.0 - smoothstep(MapFadeStart, MapFadeEnd, max(offset.x, max(offset.y, offset.z)));
}

// Packs six non-negative scene-unit radiance floats (indirectDiffuse, broadSpecular) into rgba32ui using 21-bit
// truncated IEEE-754 floats (full 8-bit exponent + 13-bit mantissa, zero overflow/underflow).
uint encodeFloat21(float x)
{
    return x > 0.0 ? min(floatBitsToUint(x) >> 10u, 0x1fc000u) : 0u;
}

float decodeFloat21(uint q)
{
    return uintBitsToFloat(q << 10u);
}

uvec4 packIndirectCache(vec3 diffuse, vec3 specular)
{
    uint a0 = encodeFloat21(diffuse.r);
    uint a1 = encodeFloat21(diffuse.g);
    uint a2 = encodeFloat21(diffuse.b);
    uint b0 = encodeFloat21(specular.r);
    uint b1 = encodeFloat21(specular.g);
    uint b2 = encodeFloat21(specular.b);
    return uvec4(
        a0 | (a1 << 21u),
        (a1 >> 11u) | (a2 << 10u) | (b0 << 31u),
        (b0 >> 1u) | (b1 << 20u),
        (b1 >> 12u) | (b2 << 9u)
    );
}

void unpackIndirectCache(uvec4 packed, out vec3 diffuse, out vec3 specular)
{
    uint a0 = packed.x & 0x1fffffu;
    uint a1 = (packed.x >> 21u) | ((packed.y & 0x3ffu) << 11u);
    uint a2 = (packed.y >> 10u) & 0x1fffffu;
    uint b0 = (packed.y >> 31u) | ((packed.z & 0xfffffu) << 1u);
    uint b1 = (packed.z >> 20u) | ((packed.w & 0x1ffu) << 12u);
    uint b2 = (packed.w >> 9u) & 0x1fffffu;
    diffuse = vec3(decodeFloat21(a0), decodeFloat21(a1), decodeFloat21(a2));
    specular = vec3(decodeFloat21(b0), decodeFloat21(b1), decodeFloat21(b2));
}

// THE LOCAL REFLECTION (#112): a surface takes the reflection that no ray gives from the environment, whose map holds the
// light at the eye. Where less light reaches the surface than the eye, the map's reflection would light a dark place. So
// the surface takes the share of it that the light at the surface is of the environment's light, `local` over
// `environment`, both around the direction of the reflection, as the luminance of the irradiance over π of a surface that
// faces along it. On the surface's own normal, a bright thing near the horizon of the map would hardly count, and the
// map's wide lobe would still bring it in. Where more light reaches the surface, the share stays 1: the map's reflection
// there is already as bright as the things that it shows.
//
// The read keeps only the luminance and takes the glossy lobes along the same direction. With the light's three channels
// and a second direction, the leaving light pass took 252 vector registers in place of 192 on RDNA 4, and 0.44 ms more in
// the exit cabin.
float localReflectionShare(float local, float environment)
{
    return local < environment ? local / environment : 1.0;
}

// Applies the volume's scene-unit radiance and environment transmission, outputting both the composite's broad
// specular term (replaceGlossy = true) and the caller's specular term in one pass over the volume levels. `corners` gets
// the corners of share 1/2 or more on each level that the pass reads (volumeCornerBits), CornersPerLevel bits from bit
// CornersPerLevel × level, and 0 on the levels that it does not read. A level that reads handed-down weight gives the
// corners of its lines of handed-down weight.
void applyLightVolumeSplit(
    ShadingInput s,
    vec3 view,
    MaterialFactors factors,
    bool replaceGlossy,
    inout vec3 diffuse,
    inout vec3 specular,
    out vec3 broadSpecular,
    out uint corners
)
{
    corners = 0u;
    vec4 d = vec4(0, 0, 0, 1);
    vec2 a = vec2(0, 1);
    float g = 1.0;
    vec3 reflected = ambientSpecularDirection(s, view);
    float share = glossyShare(s.roughness);
    float carried = volume.borderLight[0].a;
    // Only the broad part reads the lobes around the reflection (THE LOCAL REFLECTION), and only the sharp part that no
    // trace replaces here reads the glossy lobes.
    bool readsAround = share < 1.0;
    bool readsOpen = share > 0.0 && !replaceGlossy;
    // Read before the loop, which then keeps one number and not the inputs of the read.
    float environment = readsAround ? luminance(environmentAroundReflection(s, view)) : 0.0;
    float remaining = 1.0;
    float blind = 0.0;
    for (int level = 0; level < Levels && remaining > 0.0; ++level)
    {
        vec4 grid = volume.grids[level];
        vec3 p = (s.position - grid.xyz) / grid.w;
        float levelShare = level == Levels - 1 && carried > 0.0 ? mapFadeShare(grid, p) : readShare(level, grid, p);
        if (remaining * levelShare == 0.0)
            continue;
        vec4 ld = vec4(0), bd = vec4(0);
        vec2 la = vec2(0), ba = vec2(0);
        float lg = 0.0, bg = 0.0;
        float shares[8];
        float seenOwn = 0.0, seenBlind = 0.0;
        uint bits = 0u;
        VolumeCorners levelCorners = volumeCornersOf(level, p, s.geometricNormal);
        if (remaining > blind)
        {
            volumeCornerShares(level, p, s.geometricNormal, levelCorners, false, shares);
            seenOwn = volumeBlendLobes(
                level, p, s.geometricNormal, levelCorners, shares, true, s.normal, readsAround, readsOpen, reflected,
                ld, la, lg);
            bits = volumeCornerBits(shares);
        }
        if (blind > 0.0)
        {
            volumeCornerShares(level, p, s.geometricNormal, levelCorners, true, shares);
            seenBlind = volumeBlendLobes(
                level, p, s.geometricNormal, levelCorners, shares, true, s.normal, readsAround, readsOpen, reflected,
                bd, ba, bg);
            bits = volumeCornerBits(shares);
        }
        corners |= bits << (CornersPerLevel * uint(level));
        vec2 weight = handDown(levelShare, seenOwn, seenBlind, remaining, blind);
        d += weight.x * (ld - vec4(0, 0, 0, seenOwn)) + weight.y * (bd - vec4(0, 0, 0, seenBlind));
        a += weight.x * (la - vec2(0, seenOwn)) + weight.y * (ba - vec2(0, seenBlind));
        g += weight.x * (lg - seenOwn) + weight.y * (bg - seenBlind);
    }
    // THE READ (#191): the map lights the far light that the lobes do not hold. When the border carries the far light
    // (THE FAR LOBES, `carried` 1), a broad read, the diffuse light and the light around the reflection, takes the lobes
    // alone where the levels read them, and the map lights only the weight that no level reads, `remaining` − `blind`: 0 up
    // to 5 m from the camera and 1 from 8 m on (THE MAP'S FADE). When the border is dark (`carried` 0: no environment map,
    // whose hemisphere has an up per instance, or no far store yet), the map lights the transmission, which counts the
    // weight that no level reads too. A read along one sharp direction, the glossy part that no trace replaces here and the
    // tracer's miss (volumeTransmissionAt), keeps the map through the transmission, because the field's 32 directions do
    // not resolve it.
    float unread = clamp(remaining - blind, 0.0, 1.0);
    d.a -= blind;
    a.y -= blind;
    g -= blind;
    float mapShare = mix(clamp(d.a, 0.0, 1.0), unread, carried);
    diffuse = mapShare * diffuse + factors.diffuse * max(d.rgb, vec3(0));
    broadSpecular = specular;
    if (readsAround)
    {
        float aroundMapShare = mix(clamp(a.y, 0.0, 1.0), unread, carried);
        broadSpecular *= localReflectionShare(aroundMapShare * environment + max(a.x, 0.0), environment);
    }
    if (readsOpen)
    {
        // The sharp read's share of the outer grid over the diffuse read's (THE MAP'S FADE). No finer level reads where the
        // two differ, so the outer grid closed all of 1 − g. Kept out of the loop, where it made this pass 29% slower.
        vec4 outer = volume.grids[Levels - 1];
        vec3 outerPlace = (s.position - outer.xyz) / outer.w;
        float fade = mapFadeShare(outer, outerPlace);
        float sharpOverBroad = carried > 0.0 && fade > 0.0 ? readShare(Levels - 1, outer, outerPlace) / fade : 1.0;
        float open = clamp(1.0 - sharpOverBroad * (1.0 - g), 0.0, 1.0);
        specular = mix(broadSpecular, open * specular, share);
    }
    else
        specular = broadSpecular;
}

// Apply the volume's scene-unit radiance and environment transmission to scene-unit surface light.
void applyLightVolume(
    ShadingInput s, vec3 view, MaterialFactors factors, bool replaceGlossy, inout vec3 diffuse, inout vec3 specular)
{
    vec3 unusedBroad;
    uint unusedCorners;
    applyLightVolumeSplit(s, view, factors, replaceGlossy, diffuse, specular, unusedBroad, unusedCorners);
}

#endif
