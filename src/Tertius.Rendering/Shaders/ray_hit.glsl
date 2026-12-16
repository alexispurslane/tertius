// Hardware rays through the ray scene (issue #223, RayScenePass.cs), and the light that leaves a hit. A shader that
// includes this file defines TERTIUS_RAY_SHADOWS before it includes lighting.glsl (through gbuffer_surface.glsl), and
// defines RAY_SCENE_PUSH as the name of its push block (ray_scene.glsl), whose members topLevel and instances hold the
// top level and the instance table, and whose members cache, frameIndex and claims hold those of probe_cache.glsl.
//
// A hit is lit like a pixel: its triangle comes from the global buffers through the instance's addresses, its material
// from the material buffer and the bindless textures, and its light from directLight, the direct pass's own light loop,
// with the shadow lookups of ShadowMapsRays. So a spot seen on screen and the same spot seen through a ray take the same
// light, but where the pixels' shadow maps do not hold the hit: there rayLightVisibility traces one shadow ray. The hit
// adds its glow, by the rule of glowSent. A ray that meets the back of a one-sided surface returns black: a mesh is
// closed on its front faces, and a back face means the ray started inside it or passed through a gap, so its light would
// leak. A ray that leaves the ray scene reads the distant environment in its direction (missRadiance).
#ifndef TERTIUS_RAY_HIT_GLSL
#define TERTIUS_RAY_HIT_GLSL
#extension GL_EXT_samplerless_texture_functions : require

#extension GL_EXT_ray_query : require
#extension GL_EXT_buffer_reference : require
#extension GL_EXT_buffer_reference_uvec2 : require
#include "ray_scene.glsl"
#include "ray_origin.glsl"

#include "shadow_rays.glsl"

RayInstance rayInstance(uint index)
{
    return rayInstanceIn(RAY_SCENE_PUSH.instances, index);
}

// The hemisphere of an instance as GpuInstance.Hemisphere holds it (frame.glsl): w 1 up along xyz, w 2 away from the
// point xyz, w 0 no up.
vec4 rayHemisphere(RayInstance instance)
{
    float w = (instance.flags & RayHemisphereAlong) != 0u ? 1.0 : (instance.flags & RayHemisphereAway) != 0u ? 2.0 : 0.0;
    return vec4(instance.hemisphereX, instance.hemisphereY, instance.hemisphereZ, w);
}

// The candidates of a ray query: a cutout instance's triangle counts only where its texel covers the hit.
void proceed(rayQueryEXT q)
{
    proceedThrough(q, RAY_SCENE_PUSH.instances);
}

// Whether no instance of `mask` blocks the segment from `origin` along the unit `direction` up to `reach` m.
bool rayIsClearOf(vec3 origin, vec3 direction, float reach, uint mask)
{
    return rayIsClearIn(RAY_SCENE_PUSH.topLevel, RAY_SCENE_PUSH.instances, origin, direction, reach, mask);
}

// Whether no shadow caster blocks the segment, as the shadow maps would judge it.
bool rayIsClear(vec3 origin, vec3 direction, float reach)
{
    return rayIsClearOf(origin, direction, reach, RayCasterMask);
}

#include "probe_cache.glsl"

// One shadow ray from a hit toward a light at distance d along L: 1 where it is clear, 0 where something blocks it.
float shadowRay(vec3 position, vec3 normal, vec3 L, float d)
{
    float offset = originOffsetAt(position);
    vec3 origin = position + normal * offset;
    float reach = d - offset;
    return reach <= 0.0 || rayIsClear(origin, L, reach) ? 1.0 : 0.0;
}

// lightVisibility under ShadowMapsRays: a near light by its tiles while it is in the main view, else by a ray; a far light
// by its far shadows, then by the finest cascade whose box holds the hit, or by a ray where no box holds it. Under ray
// shadows (#325) a cascaded light draws no cascade, so its far shadows and a ray decide everywhere.
float rayLightVisibility(GpuLight light, vec3 position, vec3 L, float d, vec3 geometricNormal, float sinTheta)
{
    uint slot = light.shadow.x;
    if (slot == NoSlot)
        return 1.0;
    if (slot == AtlasTilesSlot)
        return light.inMainView != 0u
            ? tileShadow(light, position, L, d, geometricNormal, sinTheta)
            : shadowRay(position, geometricNormal, L, d * 0.999 - light.spotRadius.y);
    if (slot == LocalRayShadowSlot)
        return shadowRay(position, geometricNormal, L, d * 0.999 - light.spotRadius.y);
    float angularRadius = asin(lightSineAt(light, d));
    if (slot == FarShadowsOnlySlot)
        return farShadowVisibility(position, L, angularRadius, light.occluders, 1.0);
    uint set = light.shadow.y;
    float beyond = beyondShadowMapsHolding(set, position);
    float visibility = farShadowVisibility(position, L, angularRadius, light.occluders, beyond);
    if (visibility <= 0.0)
        return 0.0;
    if (beyond >= 1.0 || raySunShadowsOn())
        return visibility * shadowRay(position, geometricNormal, L, min(d, FarShadowReach));
    return visibility * cascadeShadowHolding(set, position, geometricNormal, sinTheta);
}

// The closest hit of a ray, as the probes read it.
struct RayHit
{
    bool hit;
    float t;
    uint instance;
    uint primitive;
    vec2 barycentrics;
};

// The closest hit of a ray that ignores what lies nearer than `start` m along it: a forward object's own rays
// (forward_light.comp) start where they leave the object's box.
RayHit traceRayFrom(vec3 origin, vec3 direction, float start, float reach)
{
    rayQueryEXT q;
    rayQueryInitializeEXT(q, accelerationStructureEXT(RAY_SCENE_PUSH.topLevel), gl_RayFlagsNoneEXT, RaySeenMask, origin, start,
        direction, reach);
    proceed(q);
    RayHit h;
    h.hit = rayQueryGetIntersectionTypeEXT(q, true) == gl_RayQueryCommittedIntersectionTriangleEXT;
    h.t = h.hit ? rayQueryGetIntersectionTEXT(q, true) : MissDistance;
    h.instance = h.hit
        ? rayQueryGetIntersectionInstanceCustomIndexEXT(q, true)
            + rayQueryGetIntersectionGeometryIndexEXT(q, true)
        : 0u;
    h.primitive = h.hit ? rayQueryGetIntersectionPrimitiveIndexEXT(q, true) : 0u;
    h.barycentrics = h.hit ? rayQueryGetIntersectionBarycentricsEXT(q, true) : vec2(0.0);
    return h;
}

RayHit traceRay(vec3 origin, vec3 direction, float reach)
{
    return traceRayFrom(origin, direction, 0.0, reach);
}

// The unit normal of a hit's triangle, in world axes, on the side that faces the ray's origin.
vec3 hitFaceNormal(RayHit h, vec3 direction)
{
    RayInstance instance = rayInstance(h.instance);
    RayVertexWords mesh = RayVertexWords(instance.vertices);
    uvec3 c = triangleCorners(instance, h.primitive);
    vec3 p0 = placed(instance, vertexVector(mesh, c.x));
    vec3 face = cross(placed(instance, vertexVector(mesh, c.y)) - p0, placed(instance, vertexVector(mesh, c.z)) - p0);
    vec3 normal = normalizedOr(face, -direction);
    return dot(normal, direction) > 0.0 ? -normal : normal;
}

// The texture level of detail at a hit: the ray's cone of `spread` rad across `t` m, over the triangle's texels per
// meter on a map of `size` texels.
float hitLevelOfDetail(float spread, float t, float uvArea, float worldArea, ivec2 size)
{
    float texelsPerMeter = sqrt(max(uvArea, 1e-12) * float(size.x * size.y) / max(worldArea, 1e-12));
    return max(log2(max(spread * t * texelsPerMeter, 1e-6)), 0.0);
}

vec4 hitTexture(uint index, vec2 uv, float spread, float t, float uvArea, float worldArea)
{
    ivec2 size = textureSize(textures[nonuniformEXT(index)], 0);
    float lod = hitLevelOfDetail(spread, t, uvArea, worldArea, size);
    return textureLod(sampler2D(textures[nonuniformEXT(index)], materialSampler), uv, lod);
}

// The light that reaches a ray from beyond the ray scene, in scene radiance (issue #229). A ray that leaves the ray scene
// has passed every surface that it could meet, so only the distant environment lies ahead of it, as the closed form of
// the ambient light (closedFormScene) gives it. With the map, that is the sky and the stars' mean M around the ray: the
// map under the probes holds only the sky (#261), and a probe's cell is far wider than a star, so the rough
// reflections that the cells give show the stars' mean, as the map's do (#253). Without the map, the hemisphere
// ambient light stands for the whole distant environment, the sky's light included, so the ray reads its sky or its ground by the ray's side of the up, and not
// the painted sky too. `hemisphere` and `position` are those of the surface that the ray leaves, as for skyFraction,
// which is the cosine-weighted mean of this light.
vec3 missRadiance(vec3 direction, vec4 hemisphere, vec3 position)
{
    if (environmentMapOn)
        return skyRadiance(direction) + starMeanRadiance(direction);
    float sky = hemisphere.w < 0.5 ? 0.5 : step(0.0, dot(direction, hemisphereUp(hemisphere, position)));
    return mix(frame.ambientGround.rgb, frame.ambientSky.rgb, sky);
}

// The diffuse light and the glow that leave a hit toward the ray's origin, in scene radiance: what a pixel there would
// show without its ambient and specular light, with the indirect light of the hash grid cache (probe_cache.glsl) in
// place of the ambient. `spread` is the ray's cone, in rad, which picks the texture's level. `claimRay` is the index of
// a probe ray, which may make the hit's cell and propose the hit as its anchor, or CacheKeep or CacheNone for the cache's
// update rays (probe_cache.glsl, THE LIFE OF A CELL). Needs h.hit: a miss reads missRadiance.
// A hit's place on its triangle: its corners, its barycentrics, its point, its unit normal on the side that the ray
// came from, and the triangle's area in world units. hidden says that the ray met the back of a one-sided face, which
// sends no light.
struct HitPlace
{
    uvec3 corners;
    vec3 b;
    vec3 position;
    vec3 normal;
    float worldArea;
    bool hidden;
};

// The place of hit h of a ray in `direction` on instance `instance`, whose vertices are `mesh`.
HitPlace hitPlaceOf(RayHit h, RayInstance instance, RayVertexWords mesh, vec3 direction)
{
    HitPlace place;
    uvec3 c = triangleCorners(instance, h.primitive);
    vec3 b = vec3(1.0 - h.barycentrics.x - h.barycentrics.y, h.barycentrics);
    vec3 p0 = placed(instance, vertexVector(mesh, c.x));
    vec3 p1 = placed(instance, vertexVector(mesh, c.y));
    vec3 p2 = placed(instance, vertexVector(mesh, c.z));
    mat3 linear = transpose(mat3(instance.row0.xyz, instance.row1.xyz, instance.row2.xyz));
    vec3 meshNormal = vertexVector(mesh, c.x + 3u) * b.x + vertexVector(mesh, c.y + 3u) * b.y
        + vertexVector(mesh, c.z + 3u) * b.z;
    vec3 face = cross(p1 - p0, p2 - p0);
    place.corners = c;
    place.b = b;
    place.position = p0 * b.x + p1 * b.y + p2 * b.z;
    place.worldArea = 0.5 * length(face);
    place.normal = normalizedOr(linear * (meshNormal * instance.inverseScaleSq), normalizedOr(face, -direction));
    // The face's side by its vertex normals, so that a mirrored instance keeps its front.
    face = dot(face, place.normal) < 0.0 ? -face : face;
    bool back = dot(face, direction) > 0.0;
    place.hidden = back && (instance.flags & RayTwoSided) == 0u;
    if (back)
        place.normal = -place.normal;
    return place;
}

// Whether hit h of a ray in `direction` meets the back of a one-sided face, which sends no light (hitRadiance): the ray
// started inside a closed mesh or passed through a gap.
bool hitsHiddenFace(RayHit h, vec3 direction)
{
    RayInstance instance = rayInstance(h.instance);
    return hitPlaceOf(h, instance, RayVertexWords(instance.vertices), direction).hidden;
}

// Unshadowed diffuse contribution of light `index` (shape `shape`, path `p`) on a standard surface `s`.
vec3 hitDiffuseOf(uint shape, ShadingInput s, SurfaceLobes lobes, LightPath p)
{
    if (shape == RectShape)
    {
        if (rectShadesAsPoint(s.normal, p))
        {
            float invD = 1.0 / max(p.d, 1e-6);
            float solidAngle = max(-4.0 * dot(p.L, cross(p.halfWidth * invD, p.halfHeight * invD)), 0.0);
            return lobes.diffuseColor * (max(dot(s.normal, p.L), 0.0) * solidAngle / PI) * p.irradiance;
        }
        return rectDiffuse(s, lobes, p) * p.irradiance;
    }
    if (shape == TubeShape)
        return lobes.diffuseColor * (max(dot(s.normal, p.cosine), 0.0) / PI) * p.irradiance;
    return lobes.diffuseColor * (max(dot(s.normal, p.L), 0.0) / PI) * p.irradiance;
}

// Diffuse direct light at a ray hit (#15): non-local-ray lights evaluate deterministically (matching directLight), while
// shadowed local ray lights use 1-sample unbiased weighted reservoir sampling so each hit traces at most 1 local shadow
// ray instead of one per reaching light.
vec3 hitDirectDiffuse(ShadingInput s, SurfaceLobes lobes, vec3 direction, uint claimRay)
{
    bool tinted = frame.counts.y != NoAirSun;
    vec3 sum = vec3(0.0);
    float totalW = 0.0;
    vec3 bestC = vec3(0.0);
    float bestW = 0.0;
    vec3 bestL = vec3(0.0);
    float bestD = 0.0;
    float bestR = 0.0;
    // Per-hit deterministic seed; static forward_light (claimRay == CacheNone) hashes direction without frameIndex so
    // static glass stays flicker-free, while screen probe rays already jitter direction each frame.
    uint seed = probeHash(floatBitsToUint(direction.x) ^ probeHash(floatBitsToUint(direction.y))
        ^ probeHash(floatBitsToUint(direction.z))
        ^ (claimRay != CacheNone ? probeHash(claimRay ^ probeHash(RAY_SCENE_PUSH.frameIndex)) : 0u));
    for (uint i = 0u; i < frame.counts.x; i++)
    {
        GpuLight light = lights[i];
        uint shape = shapeOf(light);
        LightPath p;
        if (!lightPath(i, false, tinted, shape, s, p))
            continue;
        vec3 diffuse = hitDiffuseOf(shape, s, lobes, p);
        if (light.shadow.x == LocalRayShadowSlot)
        {
            float w = dot(diffuse, vec3(0.2126, 0.7152, 0.0722));
            if (w <= 0.0)
                continue;
            totalW += w;
            seed = probeHash(seed ^ i);
            float u = float(seed >> 8u) / 16777216.0;
            if (bestW == 0.0 || u * totalW < w)
            {
                bestC = diffuse;
                bestW = w;
                bestL = p.L;
                bestD = p.d;
                bestR = light.spotRadius.y;
            }
        }
        else
        {
            float visibility = rayLightVisibility(light, s.position, p.L, p.d, p.shadowNormal, p.sinTheta);
            sum += diffuse * visibility;
        }
    }
    if (bestW > 0.0)
    {
        vec3 shadowNormal = dot(s.geometricNormal, bestL) < 0.0 ? -s.geometricNormal : s.geometricNormal;
        float visibility = shadowRay(s.position, shadowNormal, bestL, bestD * 0.999 - bestR);
        sum += bestC * (totalW / bestW) * visibility;
    }
    return sum;
}

vec3 hitRadiance(RayHit h, vec3 origin, vec3 direction, float spread, uint claimRay)
{
    RayInstance instance = rayInstance(h.instance);
    RayVertexWords mesh = RayVertexWords(instance.vertices);
    HitPlace place = hitPlaceOf(h, instance, mesh, direction);
    if (place.hidden)
        return vec3(0.0);
    vec3 normal = place.normal;
    uvec3 c = place.corners;
    vec3 b = place.b;
    float worldArea = place.worldArea;

    vec2 uv0 = vertexUv(mesh, c.x), uv1 = vertexUv(mesh, c.y), uv2 = vertexUv(mesh, c.z);
    vec2 uv = uv0 * b.x + uv1 * b.y + uv2 * b.z;
    vec2 e1 = uv1 - uv0, e2 = uv2 - uv0;
    float uvArea = 0.5 * abs(e1.x * e2.y - e1.y * e2.x);
    GpuMaterial m = materials[instance.material];
    vec4 baseColor = m.baseColor * hitTexture(m.baseColorMap, uv, spread, h.t, uvArea, worldArea);
    vec4 metallicRoughness = hitTexture(m.metallicRoughnessMap, uv, spread, h.t, uvArea, worldArea);

    ShadingInput s;
    s.position = place.position;
    s.baseColor = baseColor.rgb;
    s.normal = normal;
    s.geometricNormal = normal;
    s.metallic = m.metallic * metallicRoughness.b;
    s.roughness = m.roughness * metallicRoughness.g;
    s.reflectance = m.reflectance;
    s.skyFraction = 0.0;
    s.lobeSkyFraction = 0.0;
    s.reflectionFootprint = frame.params.z;
    s.map = 0u;
    s.ownLight = NoForwardLight;
    s.model = ShadingStandard;
    s.strand = vec3(0.0);
    vec3 V = -direction;
    // A research switch for timing (TERTIUS_PROBE_VIEW=3): the hit skips its light loop and its shadows, to measure what
    // a cache of lit surfaces would save. The picture is wrong in this view.
    if (frame.screenProbes.w == 3u)
        return s.baseColor * 0.05 + glowSent(m.emissive, instance.flags & RayHoldsLight);
    SurfaceLobes lobes = lobesOf(s, V);
    vec3 directDiffuse = any(greaterThan(lobes.diffuseColor, vec3(0.0)))
        ? hitDirectDiffuse(s, lobes, direction, claimRay)
        : vec3(0.0);
    vec3 indirect = lobes.diffuseColor / PI * cachedIrradiance(s.position, normal, claimRay);
    return directDiffuse + indirect + glowSent(m.emissive, instance.flags & RayHoldsLight);
}

#endif
