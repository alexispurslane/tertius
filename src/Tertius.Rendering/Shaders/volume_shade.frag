#version 460
#extension GL_GOOGLE_include_directive : require
#include "frame.glsl"
#include "vectors.glsl"
#include "gbuffer_inputs.glsl"
#define VOLUME_ACCESS
#include "volume.glsl"
// directLight also returns what gray paint keeps of each lamp alone, in DirectTerms.grayKept (volume.glsl, the
// restraint).
#define VOLUME_JUDGES_LAMPS
#include "lighting.glsl"

// The light of the lighting group of `level` whose lowest cell is `origin`, on the side `side`.
GroupLight groupLightAt(int level, int side, ivec3 origin)
{
    GroupLight none = GroupLight(vec4(0), vec4(0));
    if (frame.counts.x == 0u)
        return none;
    vec3 normal = vec3(0), position = vec3(0);
    float sum = 0;
    for (int i = 0; i < 64; ++i)
    {
        ivec3 c = origin + ivec3(i % 4, (i / 4) % 4, i / 16);
        // A group of the outer grid's guard shell holds only the cells within the grid.
        if (!withinGrid(level, c))
            continue;
        int k = bucketIndex(level, c, side);
        if (all(equal(volume.surfaces[k].color, uvec4(0))))
            continue;
        ivec4 an = volume.surfaces[k].areaNormal;
        float w = float(an.w);
        normal += vec3(an.xyz);
        position += w * (vec3(c) + 0.5);
        sum += w;
    }
    if (sum <= 0.0)
        return none;

    vec4 g = volume.grids[level];
    ShadingInput s;
    s.position = g.xyz + (position / sum) * g.w;
    s.normal = normalizedOr(normal, axisNormal(side));
    s.geometricNormal = s.normal;
    s.metallic = 0;
    s.baseColor = vec3(1);
    s.roughness = 1;
    s.reflectance = 0;
    s.strand = vec3(0);
    s.model = ShadingStandard;
    s.position += 0.5 * g.w * s.normal;
    atomicAdd(volume.stats.x, 1u);
    DirectTerms light = directLight(s, lobesOf(s, s.normal), s.normal, ShadowMapsHolding, (MainView - 1u));
    return GroupLight(vec4(min(light.diffuse, vec3(MaxRadiance)), 0), vec4(min(light.grayKept, vec3(MaxRadiance)), 0));
}

// RESEARCH of #73, never for merge: the direct light of every cell face with paint at each candidate's place.
ShadingInput researchWhite(vec3 position, vec3 normal)
{
    ShadingInput s;
    s.position = position;
    s.normal = normal;
    s.geometricNormal = normal;
    s.metallic = 0;
    s.baseColor = vec3(1);
    s.roughness = 1;
    s.reflectance = 0;
    s.strand = vec3(0);
    s.model = ShadingStandard;
    return s;
}

// The direct light at a place, as groupLightAt evaluates it at its group's place.
GroupLight researchLightAt(vec3 position, vec3 normal)
{
    ShadingInput s = researchWhite(position, normal);
    DirectTerms light = directLight(s, lobesOf(s, s.normal), s.normal, ShadowMapsHolding, (MainView - 1u));
    return GroupLight(vec4(min(light.diffuse, vec3(MaxRadiance)), 0), vec4(min(light.grayKept, vec3(MaxRadiance)), 0));
}

// The lights at `position`, each dimmed by its shadows looked up at `shadowPlace` along the path from `position`,
// without the atmosphere's sun if `skipSun`.
GroupLight researchSplitLight(vec3 position, vec3 normal, vec3 shadowPlace, bool skipSun)
{
    ShadingInput s = researchWhite(position, normal);
    SurfaceLobes lobes = lobesOf(s, s.normal);
    bool tinted = frame.counts.y != NoAirSun;
    vec3 total = vec3(0), gray = vec3(0);
    for (uint i = 0u; i < frame.counts.x; i++)
    {
        if (!viewKeeps(MainView - 1u, lights[i]) || (skipSun && i == frame.counts.y))
            continue;
        uint shape = shapeOf(lights[i]);
        LightPath p;
        if (!lightPath(i, false, tinted, shape, s, p))
            continue;
        float visibility = pathVisibility(i, p, shadowPlace, ShadowMapsHolding);
        if (visibility > 0.0)
        {
            vec3 diffuse = pathLight(i, false, shape, s, lobes, s.normal, p).diffuse * visibility;
            total += diffuse;
            gray += grayPaintKeeps(diffuse);
        }
    }
    return GroupLight(vec4(min(total, vec3(MaxRadiance)), 0), vec4(min(gray, vec3(MaxRadiance)), 0));
}

// The place of a block of size³ cells whose lowest cell is `origin`, as groupLightAt takes it for its 4³ group: the
// area-weighted mean of the centers of its cells with paint, half a cell along their summed normal. False without one.
bool researchBlockPlace(int level, int side, ivec3 origin, int size, out vec3 position, out vec3 normal)
{
    vec3 n = vec3(0), p = vec3(0);
    float sum = 0;
    for (int i = 0; i < size * size * size; ++i)
    {
        ivec3 c = origin + ivec3(i % size, (i / size) % size, i / (size * size));
        if (!withinGrid(level, c))
            continue;
        int k = bucketIndex(level, c, side);
        if (all(equal(volume.surfaces[k].color, uvec4(0))))
            continue;
        ivec4 an = volume.surfaces[k].areaNormal;
        float w = float(an.w);
        n += vec3(an.xyz);
        p += w * (vec3(c) + 0.5);
        sum += w;
    }
    vec4 g = volume.grids[level];
    normal = normalizedOr(n, axisNormal(side));
    position = g.xyz + (p / max(sum, 1e-30)) * g.w + 0.5 * g.w * normal;
    return sum > 0.0;
}

void researchFaces(int level, int side, ivec3 origin, GroupLight group)
{
    vec3 groupPlace, groupNormal;
    if (frame.counts.x == 0u || !researchBlockPlace(level, side, origin, 4, groupPlace, groupNormal))
        return;
    GroupLight none = GroupLight(vec4(0), vec4(0));
    vec4 g = volume.grids[level];
    for (int i = 0; i < 64; ++i)
    {
        ivec3 c = origin + ivec3(i % 4, (i / 4) % 4, i / 16);
        if (!withinGrid(level, c))
            continue;
        int k = bucketIndex(level, c, side);
        if (all(equal(volume.surfaces[k].color, uvec4(0))))
            continue;
        ivec4 an = volume.surfaces[k].areaNormal;
        vec3 n = normalizedOr(vec3(an.xyz), axisNormal(side));
        vec3 center = g.xyz + (vec3(c) + 0.5) * g.w;
        ivec4 place = volume.researchPlace[k];
        vec3 surface = g.xyz + (vec3(c) + vec3(place.xyz) / (1024.0 * max(float(an.w), 1.0))) * g.w;
        int base = k * ResearchVariants;
        volume.researchLight[base + 0] = group;
        vec3 p2, n2;
        bool two = researchBlockPlace(level, side, origin + 2 * ((c - origin) / 2), 2, p2, n2);
        // One call of the light loop for every place, so that the compiler inlines it once: the variants 1 to 6, 10 and
        // 11, then the fragment samples, whose area-weighted mean is variant 8.
        vec4 total = vec4(0), gray = vec4(0);
        float weight = 0;
        int samples = min(place.w, ResearchSamples);
        // The cell's center with the surface's place along the face's axis only: what one word of the capture can hold.
        vec3 axisPlace = center;
        axisPlace[side / 2] = surface[side / 2];
        for (int i = 1; i < 9 + samples; ++i)
        {
            // The variant that this place fills, or -1 for a fragment sample.
            int v = i < 7 ? i : i < 9 ? i + 3 : -1;
            vec3 at = surface, normal = n;
            float w = 0;
            if (v == 10)
                at = axisPlace;
            else if (v == 11)
                at = axisPlace + 0.1 * g.w * n;
            else if (v == 1)
            {
                at = p2;
                normal = n2;
            }
            else if (v == 2)
                at = center + 0.5 * g.w * n;
            else if (v == 3)
                at = center + 0.25 * g.w * n;
            else if (v == 4)
                at = center;
            else if (v == 6)
                at = surface + 0.1 * g.w * n;
            else if (v < 0)
            {
                vec4 fragmentSample = volume.researchSamples[k * ResearchSamples + i - 9];
                at = fragmentSample.xyz;
                w = fragmentSample.w;
            }
            GroupLight light = (v == 1 && !two) ? none : researchLightAt(at, normal);
            if (v >= 0)
                volume.researchLight[base + v] = light;
            else
            {
                total += w * light.total;
                gray += w * light.grayKept;
                weight += w;
            }
        }
        volume.researchLight[base + 8] = weight > 0.0 ? GroupLight(total / weight, gray / weight) : none;
        // Variant 7: the lights at the surface place with the shadows looked up at the group's place. Variant 9: the
        // group's place without the atmosphere's sun.
        for (int v = 7; v <= 9; v += 2)
        {
            bool split = v == 7;
            volume.researchLight[base + v] = researchSplitLight(split ? surface + 0.1 * g.w * n : groupPlace,
                split ? n : groupNormal, groupPlace, !split);
        }
    }
}

void main()
{
    int side = int(gl_FragCoord.x) % 6;
    int tile = int(gl_FragCoord.x) / 6;
    int level = int(gl_FragCoord.y);
    if (gl_HelperInvocation || level >= Levels || tile >= tilesOf(level))
        return;
    GroupLight light = groupLightAt(level, side, tileOrigin(level, tile));
    volume.groupLight[groupIndex(firstTileOf(level) + tile, side)] = light;
    researchFaces(level, side, tileOrigin(level, tile), light);
}
