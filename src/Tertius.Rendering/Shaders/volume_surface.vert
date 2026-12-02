#version 460
#extension GL_GOOGLE_include_directive : require
#extension GL_EXT_buffer_reference : require
#extension GL_EXT_buffer_reference_uvec2 : require
#include "volume_layout.glsl"
layout(location = 0) out vec3 world;
layout(location = 1) out vec2 uv;
layout(location = 2) flat out uint axis;
// The drawn mesh's indices from its first index in the global index buffer, and its vertices from its first vertex in
// the global vertex buffer as 32-bit words (GeometryStore). A read through an address has no maxStorageBufferRange, which
// a storage binding of the whole vertex buffer could pass (ARCHITECTURE.md, "Directional light volume").
layout(buffer_reference, std430, buffer_reference_align = 4) readonly buffer MeshIndices { uint indices[]; };
layout(buffer_reference, std430, buffer_reference_align = 4) readonly buffer MeshWords { uint words[]; };
// A GpuVertex is 13 words: its position in words 0 to 2 and its texture coordinate in words 10 and 11.
const uint VertexWords = 13u;
layout(push_constant) uniform VolumeDraw
{
    vec4 row0;
    vec4 row1;
    vec4 row2;
    vec4 grid;
    uvec4 words;
    uvec2 indices;  // VolumeDrawPushConstants.Indices
    uvec2 vertices; // VolumeDrawPushConstants.Vertices
}
draw;
// The first word of the vertex that the mesh's index slot names.
uint vertexWord(uint slot) { return MeshIndices(draw.indices).indices[slot] * VertexWords; }
// The mesh-space position of the vertex whose first word is v.
vec4 positionAt(uint v)
{
    MeshWords mesh = MeshWords(draw.vertices);
    return vec4(uintBitsToFloat(uvec3(mesh.words[v], mesh.words[v + 1u], mesh.words[v + 2u])), 1);
}
void main()
{
    // The draw runs one vertex per index slot of the mesh (LightVolumePass.Rasterize), so the triangle of this vertex
    // starts at the slot below it that is a multiple of 3. Each of its three vertices reads the same three corners in
    // the same order and computes the same face normal, so the triangle has one axis: the one along which its face
    // normal is largest, a tie to the lower axis. `precise` keeps the compiler from fusing the arithmetic differently on
    // another device, so the axis depends on the geometry alone (#122).
    uint slot = uint(gl_VertexIndex);
    uint first = slot / 3u * 3u;
    vec4 p0 = positionAt(vertexWord(first)), p1 = positionAt(vertexWord(first + 1u)), p2 = positionAt(vertexWord(first + 2u));
    precise vec3 v0 = vec3(dot(draw.row0, p0), dot(draw.row1, p0), dot(draw.row2, p0));
    precise vec3 v1 = vec3(dot(draw.row0, p1), dot(draw.row1, p1), dot(draw.row2, p1));
    precise vec3 v2 = vec3(dot(draw.row0, p2), dot(draw.row1, p2), dot(draw.row2, p2));
    precise vec3 face = abs(cross(v1 - v0, v2 - v0));
    axis = face.x >= max(face.y, face.z) ? 0u : face.y >= face.z ? 1u : 2u;
    world = slot == first ? v0 : slot == first + 1u ? v1 : v2;
    uint own = vertexWord(slot);
    MeshWords mesh = MeshWords(draw.vertices);
    uv = uintBitsToFloat(uvec2(mesh.words[own + 10u], mesh.words[own + 11u]));
    // Every level rasterizes into the same MaxSide × MaxSide cells of 4 × 4 pixels (LightVolumePass.Rasterize). A grid
    // with fewer cells uses the lower corner, and its fragments discard the rest.
    vec3 local = (world - draw.grid.xyz) / (float(MaxSide) * draw.grid.w);
    // The depth range only culls fragments far outside the raster; it never decides which grid holds a fragment. The
    // fragment shader alone decides, by the cell of the place 1 mm in front of the surface (volume_surface.frag,
    // withinGrid of capturePlace). So the cull keeps every fragment that the fragment shader can accept: the range runs
    // half a cell past the raster's two border planes on the axis, a bound far above CaptureInset (1 mm) plus the
    // rounding of the camera-relative place, so that a surface on a border plane never leaves the range by how its
    // place rounds (#109's review).
    float depth = (local[axis] * float(MaxSide) + 0.5) / float(MaxSide + 1);
    gl_Position = vec4(2.0 * vec2(local[(axis + 1u) % 3u], local[(axis + 2u) % 3u]) - 1.0, depth, 1);
}
