#version 460
#extension GL_GOOGLE_include_directive : require
#include "volume_layout.glsl"
layout(location = 0) in vec3 position;
layout(location = 3) in vec2 texCoord;
layout(location = 0) out vec3 world;
layout(location = 1) out vec2 uv;
layout(location = 2) flat out uint axis;
layout(location = 3) out vec3 inside;
layout(push_constant) uniform VolumeDraw
{
    vec4 row0;
    vec4 row1;
    vec4 row2;
    vec4 grid;
    uvec4 words;
}
draw;
void main()
{
    vec4 p = vec4(position, 1);
    world = vec3(dot(draw.row0, p), dot(draw.row1, p), dot(draw.row2, p));
    inside = world;
    uv = texCoord;
    // Every level rasterizes into the same MaxSide × MaxSide cells of 4 × 4 pixels (LightVolumePass.Rasterize). A grid
    // with fewer cells uses the lower corner, and its fragments discard the rest.
    vec3 local = (world - draw.grid.xyz) / (float(MaxSide) * draw.grid.w);
    axis = uint(gl_InstanceIndex);
    // The depth range only culls fragments far outside the raster; it never decides which grid holds a fragment. The
    // fragment shader alone decides, by the cell of the place 1 mm in front of the surface (volume_surface.frag,
    // withinGrid of capturePlace). So the cull keeps every fragment that the fragment shader can accept: the range runs
    // half a cell past the raster's two border planes on the axis, a bound far above CaptureInset (1 mm) plus the
    // rounding of the camera-relative place, so that a surface on a border plane never leaves the range by how its
    // place rounds (#109's review).
    float depth = (local[axis] * float(MaxSide) + 0.5) / float(MaxSide + 1);
    gl_Position = vec4(2.0 * vec2(local[(axis + 1u) % 3u], local[(axis + 2u) % 3u]) - 1.0, depth, 1);
}
