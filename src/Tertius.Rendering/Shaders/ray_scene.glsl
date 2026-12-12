// What every reader of the ray scene shares (RayScenePass.cs): the hit distance of a miss, the buffer references of the
// buffers at device addresses, the hash, and the equal-area map of directions. It declares no push constants. A shader
// that reads the ray scene through ray_hit.glsl declares its own push block, with the members that ray_hit.glsl names,
// and defines RAY_SCENE_PUSH as the block's name.
#ifndef TERTIUS_RAY_SCENE_GLSL
#define TERTIUS_RAY_SCENE_GLSL

#extension GL_EXT_buffer_reference : require
#extension GL_EXT_buffer_reference_uvec2 : require

// The reach of a ray and the hit distance of a ray that leaves the scene, in m: past the Moon's orbit, so that a ray
// through a window in orbit meets the Earth 400 km away and takes its sunlit color (issue #219).
const float MissDistance = 1.0e9;

layout(buffer_reference, std430, buffer_reference_align = 16) buffer ProbeVectors { vec4 v[]; };
layout(buffer_reference, std430, buffer_reference_align = 4) buffer ProbeFloats { float f[]; };
layout(buffer_reference, std430, buffer_reference_align = 4) buffer ProbeUints { uint u[]; };

// A 32-bit hash (Jarzynski and Olano 2020, pcg).
uint probeHash(uint v)
{
    uint state = v * 747796405u + 2891336453u;
    uint word = ((state >> ((state >> 28u) + 4u)) ^ state) * 277803737u;
    return (word >> 22u) ^ word;
}

// The equal-area octahedral map (Clarberg 2008, "Fast Equal-Area Mapping of the (Hemi)Sphere using SIMD"): a point of
// the unit square to a unit direction, so that equal areas of the square cover equal solid angles.
vec3 equalAreaDirection(vec2 square)
{
    vec2 p = square * 2.0 - 1.0;
    vec2 a = abs(p);
    float signedDistance = 1.0 - (a.x + a.y);
    float r = 1.0 - abs(signedDistance);
    float phi = (r == 0.0 ? 1.0 : (a.y - a.x) / r + 1.0) * (3.14159265358979 / 4.0);
    float z = signedDistance >= 0.0 ? 1.0 - r * r : -(1.0 - r * r);
    float s = r * sqrt(max(2.0 - r * r, 0.0));
    return vec3((p.x >= 0.0 ? 1.0 : -1.0) * cos(phi) * s, (p.y >= 0.0 ? 1.0 : -1.0) * sin(phi) * s, z);
}

// The inverse of equalAreaDirection: the place of a unit direction in the unit square.
vec2 equalAreaSquare(vec3 d)
{
    vec3 a = abs(d);
    float r = sqrt(max(1.0 - a.z, 0.0));
    float big = max(a.x, a.y);
    float small = min(a.x, a.y);
    float phi = big == 0.0 ? 0.0 : atan(small / big) * (2.0 / 3.14159265358979);
    if (a.x < a.y)
        phi = 1.0 - phi;
    float v = phi * r;
    float u = r - v;
    if (d.z < 0.0)
    {
        float t = u;
        u = 1.0 - v;
        v = 1.0 - t;
    }
    u = d.x >= 0.0 ? u : -u;
    v = d.y >= 0.0 ? v : -v;
    return vec2(u, v) * 0.5 + 0.5;
}

#endif
