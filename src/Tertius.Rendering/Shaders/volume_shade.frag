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
        // One call of the light loop for every place, so that the compiler inlines it once. Variants 1 to 4: the cell's
        // center with the surface's place along the face's axis only (one word), at stand-offs of 0, 0.05, 0.1 and 0.2
        // cell. Variants 5, 6, 7 and 9: the surface's full place (three words) at the same stand-offs. Then the fragment
        // samples, whose area-weighted mean is variant 8 (the yardstick). Then (#78) the four quadrants of the face, each
        // at the area-weighted place of its own samples 5 cm off the surface, whose area-weighted mean is variant 10 (2 x 2
        // estimates per face), and variant 11, the place that ships: the surface's full place 5 cm off it.
        vec4 total = vec4(0), gray = vec4(0), quadTotal = vec4(0), quadGray = vec4(0);
        float weight = 0, quadWeight = 0;
        int samples = min(place.w, ResearchSamples);
        vec3 axisPlace = center;
        axisPlace[side / 2] = surface[side / 2];
        const float standOff[4] = float[4](0.0, 0.05, 0.1, 0.2);
        int u = (side / 2 + 1) % 3, w2 = (side / 2 + 2) % 3;
        vec3 quadPlace[4] = vec3[4](vec3(0), vec3(0), vec3(0), vec3(0));
        float quadArea[4] = float[4](0.0, 0.0, 0.0, 0.0);
        for (int j = 0; j < samples; ++j)
        {
            vec4 fragmentSample = volume.researchSamples[k * ResearchSamples + j];
            vec3 l = (fragmentSample.xyz - g.xyz) / g.w - vec3(c);
            int q = int(l[u] >= 0.5) + 2 * int(l[w2] >= 0.5);
            quadPlace[q] += fragmentSample.w * fragmentSample.xyz;
            quadArea[q] += fragmentSample.w;
        }
        for (int i = 1; i < 9 + samples + 5; ++i)
        {
            // The variant that this place fills, -1 for a fragment sample, -2 for a quadrant.
            int quad = i - 9 - samples;
            int v = i < 8 ? i : i == 8 ? 9 : quad < 0 ? -1 : quad < 4 ? -2 : 11;
            if (v == -2 && quadArea[quad] <= 0.0)
                continue;
            vec3 at = surface, normal = n;
            float w = 0;
            if (v >= 1 && v <= 4)
                at = axisPlace + standOff[v - 1] * g.w * n;
            else if (v >= 5 && v <= 9)
                at = surface + standOff[v == 9 ? 3 : v - 5] * g.w * n;
            else if (v == 11)
                at = surface + 0.05 * n;
            else if (v == -2)
            {
                at = quadPlace[quad] / quadArea[quad] + 0.05 * n;
                w = quadArea[quad];
            }
            else
            {
                vec4 fragmentSample = volume.researchSamples[k * ResearchSamples + i - 9];
                at = fragmentSample.xyz;
                w = fragmentSample.w;
            }
            GroupLight light = researchLightAt(at, normal);
            if (v >= 0)
                volume.researchLight[base + v] = light;
            else if (v == -1)
            {
                total += w * light.total;
                gray += w * light.grayKept;
                weight += w;
            }
            else
            {
                quadTotal += w * light.total;
                quadGray += w * light.grayKept;
                quadWeight += w;
            }
        }
        volume.researchLight[base + 8] = weight > 0.0 ? GroupLight(total / weight, gray / weight) : none;
        volume.researchLight[base + 10] = quadWeight > 0.0 ? GroupLight(quadTotal / quadWeight, quadGray / quadWeight) : none;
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
