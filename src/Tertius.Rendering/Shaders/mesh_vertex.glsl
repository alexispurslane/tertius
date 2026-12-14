#include "frame.glsl"
#include "draw.glsl"
#ifdef TERTIUS_MOTION
#include "motion.glsl"
#endif

layout(location = 0) in vec3 inPosition;
layout(location = 1) in vec3 inNormal;
layout(location = 2) in vec4 inTangent;
layout(location = 3) in vec2 inTexCoord;

// The camera-relative world position. The passes of other views read it: environment_face.frag and
// impostor_capture.frag. The main view's fragment shaders take their point from main_view_point.glsl instead.
layout(location = 0) out vec3 outPosition;
layout(location = 1) out vec3 outNormal;
layout(location = 2) out vec4 outTangent;
layout(location = 3) out vec2 outTexCoord;
// x: the material. y: the instance's environment map. z: whether its entity holds a light, which gbuffer.frag and
// environment_face.frag read. They share a location so that a fragment shader that reads only some of them, such as
// environment_face.frag, still consumes the whole location: a face has no ambient light, and its light pass takes the
// face's map from its own push constants.
layout(location = 4) flat out uvec3 outInstanceWords;
layout(location = 5) flat out vec4 outHemisphere;
// The vertex's place in this frame's and in the last frame's motion clip space, x, y and w (motion.glsl). The G-buffer
// pipelines (mesh.vert) and the transparent pass's pipelines (mesh_transparent.vert) write them, and a last w of 0 marks
// an instance without history.
layout(location = 6) out vec3 outMotionNow;
layout(location = 7) out vec3 outMotionLast;
#ifdef TERTIUS_FORWARD_LIGHT
// The slot of the instance's own light (GpuInstance.ForwardLight), which the transparent pass's glass and fringes
// (mesh_transparent.vert) and the impostor captures (mesh_forward.vert) read. No other pass's fragment stage reads it.
layout(location = 8) flat out uint outForwardLight;
#endif

#ifdef TERTIUS_MOTION
// The vertex's position in mesh space as the last frame drew it: its place in the last frame's deformed copy in the kept
// positions, or this frame's position without such a copy. A copy of the same vertex count keeps the static mesh's
// vertex order, so the vertex's place in it is its place in this frame's frame mesh.
vec3 lastPositionOf(GpuMotion motion)
{
    if (motion.previousFirstVertex == NoKeptCopy)
        return inPosition;
    uint k = 3u * (motion.previousFirstVertex + uint(gl_VertexIndex) - motion.firstVertex);
    return vec3(keptPositions[k], keptPositions[k + 1u], keptPositions[k + 2u]);
}

#endif

void main()
{
    // gl_InstanceIndex includes the indirect command's firstInstance, so it indexes the instance buffer directly.
    GpuInstance instance = instances[gl_InstanceIndex];
    vec4 p = vec4(inPosition, 1.0);
    vec3 world = vec3(dot(instance.modelRow0, p), dot(instance.modelRow1, p), dot(instance.modelRow2, p));
    mat3 linear = transpose(mat3(instance.modelRow0.xyz, instance.modelRow1.xyz, instance.modelRow2.xyz));

    outPosition = world;
    outNormal = linear * (inNormal * instance.inverseScaleSq);
    outTangent = vec4(linear * inTangent.xyz, inTangent.w);
    outTexCoord = inTexCoord;
    outInstanceWords = uvec3(instance.material, instance.map, instance.holdsLight);
    outHemisphere = instance.hemisphere;
#ifdef TERTIUS_FORWARD_LIGHT
    outForwardLight = instance.forwardLight;
#endif
    gl_Position = draw.viewProj * vec4(world, 1.0);
    outMotionNow = vec3(0.0);
    outMotionLast = vec3(0.0);
#ifdef TERTIUS_MOTION
    GpuMotion motion = motions[instance.placedIndex];
    vec4 q = vec4(lastPositionOf(motion), 1.0);
    vec3 last = vec3(dot(motion.previousRow0, q), dot(motion.previousRow1, q), dot(motion.previousRow2, q));
    outMotionNow = clipOf(world);
    outMotionLast = motion.kind == MotionNew ? vec3(0.0) : lastClipOf(last);
#endif
}
