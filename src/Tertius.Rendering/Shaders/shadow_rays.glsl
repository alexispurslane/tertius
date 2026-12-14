// The occlusion test of the ray scene (RayScenePass.cs): whether anything of a mask blocks a segment, with the texels of
// cutout instances, and the instance records that the test and the probes' hits read. The caller names the ray scene by
// the addresses of its top level and of its instance table: the probes' and the tracer's shaders by their push block
// (ray_hit.glsl), every other shader by the frame block's rayScene (#325, sunRayShadow in lighting.glsl).
#ifndef TERTIUS_SHADOW_RAYS_GLSL
#define TERTIUS_SHADOW_RAYS_GLSL

#extension GL_EXT_ray_query : require
#extension GL_EXT_buffer_reference : require
#extension GL_EXT_buffer_reference_uvec2 : require
#extension GL_EXT_nonuniform_qualifier : require

// GpuRayInstance in C#.
struct RayInstance
{
    vec4 row0;
    vec4 row1;
    vec4 row2;
    uvec2 indices;
    uvec2 vertices;
    vec3 inverseScaleSq;
    uint material;
    uint flags;
    // The hemisphere's up, a direction or a point (GpuRayInstance.Hemisphere): three floats, as a vec3 here would align
    // to 16 bytes.
    float hemisphereX;
    float hemisphereY;
    float hemisphereZ;
    // The rows of the instance's step back (GpuRayInstance.BackRow0 to BackRow2): from a point's place of this frame to its
    // place of the last frame, both relative to this frame's eye.
    vec4 back0;
    vec4 back1;
    vec4 back2;
};

const uint RayHoldsLight = 1u;
const uint RayCutout = 2u;
const uint RayTwoSided = 4u;
const uint RayHemisphereAlong = 8u;
const uint RayHemisphereAway = 16u;
const uint RayMoved = 32u;
// The instance mask's bits (RayScenePass.SeenMask and CasterMask): the probes' rays see the drawn instances, and the shadow
// rays see the shadow casters, as the shadow maps do.
const uint RaySeenMask = 1u;
const uint RayCasterMask = 2u;

layout(buffer_reference, std430, buffer_reference_align = 16) readonly buffer RayInstances { RayInstance items[]; };
layout(buffer_reference, std430, buffer_reference_align = 4) readonly buffer RayIndices { uint indices[]; };
layout(buffer_reference, std430, buffer_reference_align = 4) readonly buffer RayVertexWords { uint words[]; };

// GpuVertex: 13 words, the position at 0, the normal at 3, the tangent at 6 and the texture coordinate at 10.
const uint RayVertexStride = 13u;

// The share of a ray's distance by which a shadow ray stops short of a light's center, and the offset of every
// secondary ray's origin from its surface: a fixed part and a part that grows with the distance from the eye, in m.
const float RayOriginOffset = 0.01;
const float RayOriginOffsetPerMeter = 0.001;
// How far a shadow ray toward a far light reaches, in m: the cascades' reach, which the far shadows take over from.
const float FarShadowReach = 2000.0;

RayInstance rayInstanceIn(uvec2 instances, uint index)
{
    return RayInstances(instances).items[index];
}

// The corners of triangle `primitive` of an instance: their vertex word offsets.
uvec3 triangleCorners(RayInstance instance, uint primitive)
{
    RayIndices list = RayIndices(instance.indices);
    return uvec3(list.indices[3u * primitive], list.indices[3u * primitive + 1u], list.indices[3u * primitive + 2u])
        * RayVertexStride;
}

vec3 vertexVector(RayVertexWords mesh, uint word)
{
    return uintBitsToFloat(uvec3(mesh.words[word], mesh.words[word + 1u], mesh.words[word + 2u]));
}

vec2 vertexUv(RayVertexWords mesh, uint word)
{
    return uintBitsToFloat(uvec2(mesh.words[word + 10u], mesh.words[word + 11u]));
}

vec3 placed(RayInstance instance, vec3 p)
{
    vec4 q = vec4(p, 1.0);
    return vec3(dot(instance.row0, q), dot(instance.row1, q), dot(instance.row2, q));
}

// Whether the texel under a candidate hit of a cutout instance covers it.
bool coversTexel(RayInstance instance, uint primitive, vec2 barycentrics)
{
    RayVertexWords mesh = RayVertexWords(instance.vertices);
    uvec3 c = triangleCorners(instance, primitive);
    vec2 uv = vertexUv(mesh, c.x) * (1.0 - barycentrics.x - barycentrics.y) + vertexUv(mesh, c.y) * barycentrics.x
        + vertexUv(mesh, c.z) * barycentrics.y;
    GpuMaterial m = materials[instance.material];
    float alpha = m.baseColor.a
        * textureLod(sampler2D(textures[nonuniformEXT(m.baseColorMap)], materialSampler), uv, 0.0).a;
    return alpha >= m.alphaCutoff;
}

// The candidates of a ray query through the ray scene whose instance table lies at `instances`: a cutout instance's
// triangle counts only where its texel covers the hit.
void proceedThrough(rayQueryEXT q, uvec2 instances)
{
    while (rayQueryProceedEXT(q))
    {
        if (rayQueryGetIntersectionTypeEXT(q, false) != gl_RayQueryCandidateIntersectionTriangleEXT)
            continue;
        RayInstance instance = rayInstanceIn(instances, rayQueryGetIntersectionInstanceCustomIndexEXT(q, false));
        if (coversTexel(instance, rayQueryGetIntersectionPrimitiveIndexEXT(q, false),
                rayQueryGetIntersectionBarycentricsEXT(q, false)))
            rayQueryConfirmIntersectionEXT(q);
    }
}

// Whether no instance of `mask` blocks the segment from `origin` along the unit `direction` up to `reach` m, in the ray
// scene of the top level `topLevel` and the instance table `instances`.
bool rayIsClearIn(uvec2 topLevel, uvec2 instances, vec3 origin, vec3 direction, float reach, uint mask)
{
    rayQueryEXT q;
    rayQueryInitializeEXT(q, accelerationStructureEXT(topLevel), gl_RayFlagsTerminateOnFirstHitEXT, mask, origin, 0.0,
        direction, reach);
    proceedThrough(q, instances);
    return rayQueryGetIntersectionTypeEXT(q, true) == gl_RayQueryCommittedIntersectionNoneEXT;
}

// The distance from `origin` along the unit `direction` to the nearest shadow caster within `reach` m, or 0 where none
// lies there, in the ray scene of `topLevel` and `instances` (#325). The penumbra's width follows this distance.
float casterDistanceIn(uvec2 topLevel, uvec2 instances, vec3 origin, vec3 direction, float reach)
{
    rayQueryEXT q;
    rayQueryInitializeEXT(q, accelerationStructureEXT(topLevel), gl_RayFlagsNoneEXT, RayCasterMask, origin, 0.0,
        direction, reach);
    proceedThrough(q, instances);
    return rayQueryGetIntersectionTypeEXT(q, true) == gl_RayQueryCommittedIntersectionNoneEXT
        ? 0.0
        : max(rayQueryGetIntersectionTEXT(q, true), 1e-6);
}

float originOffsetAt(vec3 position)
{
    return RayOriginOffset + RayOriginOffsetPerMeter * length(position);
}

#endif
