// The casters of a depth-only shadow map, shared by four vertex shaders. They draw from the same instance buffer and
// indirect commands as the G-buffer pass, with a cascade's or a tile's matrix in draw.viewProj.
//  - shadow.vert draws the solid casters. Only the position attribute is bound.
//  - shadow_cutout.vert (TERTIUS_CUTOUT) also passes the texture coordinate and the material, so that
//    shadow_cutout.frag can test the base color's alpha against the cutoff
//    (https://github.com/alexispurslane/tertius/wiki/skin-and-hair, "The cutout test").
//  - shadow_facing.vert and shadow_cutout_facing.vert (TERTIUS_FACING) draw the cascades' casters of one-sided
//    materials. They move each vertex whose normal faces the light away from it by the slope-scaled bias, and keep
//    the depth of a vertex whose normal faces away (#235, ARCHITECTURE.md, "Shadow bias").
#include "frame.glsl"
#include "draw.glsl"

layout(location = 0) in vec3 inPosition;
#ifdef TERTIUS_FACING
layout(location = 1) in vec3 inNormal;
#endif
#ifdef TERTIUS_CUTOUT
layout(location = 3) in vec2 inTexCoord;

layout(location = 0) out vec2 outTexCoord;
layout(location = 1) flat out uint outMaterial;
#endif

#ifdef TERTIUS_FACING
// The smallest cosine between a normal and the light that sets the bias, about 3° from grazing. A vertex whose normal
// grazes the light more closely takes the bias of this cosine, so a vertex of a smooth mesh at the light's terminator
// does not move to the far side of the map.
const float GrazingCosine = 0.05;

// How far, in depth units, the slope-scaled bias moves a vertex with the world normal `normal` away from the light of
// the orthographic cascade in draw.viewProj: frame.shadowParams.w times the depth change per texel of a plane with
// that normal, and 0 for a normal that faces away from the light. The map then keeps the nearer of a closed caster's
// near face moved back and its far face where it is, so the bias never moves a caster past its own far side.
float facingBias(vec3 normal)
{
    // The cascade's depth row points toward the light. Its x row's length gives the clip x units per meter, and a
    // texel spans 2 / size of them.
    vec3 depthRow = vec3(draw.viewProj[0][2], draw.viewProj[1][2], draw.viewProj[2][2]);
    vec3 xRow = vec3(draw.viewProj[0][0], draw.viewProj[1][0], draw.viewProj[2][0]);
    float depthPerMeter = length(depthRow);
    float cosine = dot(normal, depthRow) / depthPerMeter;
    if (cosine <= 0.0)
        return 0.0;
    float texelMeters = 2.0 * frame.shadowParams.x / length(xRow);
    float tangent = sqrt(max(1.0 - cosine * cosine, 0.0)) / max(cosine, GrazingCosine);
    return frame.shadowParams.w * tangent * texelMeters * depthPerMeter;
}
#endif

void main()
{
    GpuInstance instance = instances[gl_InstanceIndex];
    vec4 p = vec4(inPosition, 1.0);
    vec3 world = vec3(dot(instance.modelRow0, p), dot(instance.modelRow1, p), dot(instance.modelRow2, p));
    gl_Position = draw.viewProj * vec4(world, 1.0);
#ifdef TERTIUS_FACING
    mat3 linear = transpose(mat3(instance.modelRow0.xyz, instance.modelRow1.xyz, instance.modelRow2.xyz));
    // Reversed depth: a smaller depth lies farther from the light. The cascades are orthographic, so w is 1.
    gl_Position.z -= facingBias(normalize(linear * (inNormal * instance.inverseScaleSq)));
#endif
#ifdef TERTIUS_CUTOUT
    outTexCoord = inTexCoord;
    outMaterial = instance.material;
#endif
}
