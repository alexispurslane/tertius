#version 460
#extension GL_GOOGLE_include_directive : require
#include "frame.glsl"
#include "draw.glsl"
#include "material.glsl"
#define FACE_SURFACE_WRITES
#include "face_surface.glsl"
#include "volume_layout.glsl"

// One surface of an environment face, drawn with mesh.vert in one of the face's three depth ranges
// (EnvironmentFacePass.cs). It lights nothing. It writes the face's surface record (face_surface.glsl): the surface
// that the texel shows, as the values that the light loop reads. The face's light pass then lights each texel once
// (environment_face_light.frag). The map is the light that arrives at the camera's eye, so V points toward the eye at
// the origin.

layout(location = 0) in vec3 inPosition;
layout(location = 1) in vec3 inNormal;
layout(location = 2) in vec4 inTangent;
layout(location = 3) in vec2 inTexCoord;
layout(location = 4) flat in uvec4 inInstanceWords;  // x: the material. z: GpuInstance.holdsLight. A face reads no
                                                     // instance map and no card code (see mesh.vert)

// The far store's face size in texels, in the pipelines that keep only the fragments of the far store (volume_layout.glsl,
// THE FAR BOX), and 0 in those that keep every fragment (FaceClip in EnvironmentFacePass.cs). A face of the camera's frame's
// map first draws its near range for the far store, which takes the light of those fragments, and then draws the near range
// again with every fragment.
layout(constant_id = 15) const int farStoreSize = 0;

// Whether the far store keeps the surface at the camera-relative place p, whose plane has the normal n of any length: p
// lies outside the far box, or the eye sees the surface from p to the face of the outer grid's box as a thin strip
// (volume_layout.glsl, THE STRIP). The box is half open, as the grid's cells are. exit is the share of the way from the eye
// to the face at p, r / f, so the strip h (1 / r − 1 / f) is the cosine between n and p times 1 − exit.
bool farStoreKeeps(vec3 p, vec3 n)
{
    vec3 low = frame.volumeBox.xyz;
    vec3 high = low + frame.volumeBox.w;
    if (any(lessThan(p, low + FarBoxInset)) || any(greaterThanEqual(p, high - FarBoxInset)))
        return true;
    vec3 ways = p / mix(low, high, greaterThan(p, vec3(0.0)));
    float exit = max(ways.x, max(ways.y, ways.z));
    return abs(dot(n, p)) * (1.0 - exit) <= farStripLimit(farStoreSize) * length(n) * length(p);
}

void main()
{
    // The plane of the triangle: a normal map or a smooth normal says nothing about where the surface goes on.
    vec3 plane = cross(dFdx(inPosition), dFdy(inPosition));
    if (farStoreSize > 0 && !farStoreKeeps(inPosition, plane))
        discard;
    // A face's eye is the camera's, at the origin (draw.eye is 0). A surface there has no direction toward it, and one
    // whose vertex normal has no direction faces the eye.
    vec3 V = towardEye(inPosition);
    SurfaceSample s = sampleMaterial(inInstanceWords.x, inTexCoord, inNormal, inTangent, V);
    // The glow of an entity that holds a light adds nothing, as in the bounce source. Else the map's irradiance lights the
    // room with the lamp's power a second time. So the map shows such a glow dark, in its reflections too.
    writeFaceSurface(inPosition, s, glowSent(s.emissive, inInstanceWords.z));
}
