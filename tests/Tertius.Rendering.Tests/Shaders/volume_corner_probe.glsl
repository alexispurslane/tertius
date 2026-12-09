// Test tool, the body of volume_corner_probe.comp and volume_corner_probe_ceiling.comp: the corners that the light
// volume's read takes at 80 places of a face. The includer defines the face's height ProbeFaceZ (m) and its normal's
// sign along z, ProbeFaceSign. The includer also includes screen_trace.glsl.
layout(local_size_x = 8, local_size_y = 8) in;

const int Places = 80;
const int PixelsPerPlace = 49;

void main()
{
    ivec2 pixel = ivec2(gl_GlobalInvocationID.xy);
    if (any(greaterThanEqual(vec2(pixel), frame.viewport.xy)))
        return;
    int index = pixel.x + int(frame.viewport.x) * pixel.y;
    int place = index / PixelsPerPlace;
    int slot = index % PixelsPerPlace;
    if (place >= Places)
    {
        imageStore(specularSample, pixel, vec4(0.0));
        return;
    }
    vec3 position = vec3(mix(-0.4, 0.5, (float(place) + 0.5) / float(Places)), 0.125, ProbeFaceZ);
    vec3 n = vec3(0.0, 0.0, ProbeFaceSign);
    if (slot == 0)
    {
        imageStore(specularSample, pixel, vec4(position, 0.0));
        return;
    }
    int level = (slot - 1) / 16;
    int corner = ((slot - 1) % 16) / 2;
    vec4 grid = volume.grids[level];
    vec3 p = (position - grid.xyz) / grid.w;
    VolumeCorners corners = volumeCornersOf(level, p, n);
    vec3 point = volumeCornerPoint(level, corners, corner);
    if (((slot - 1) & 1) == 0)
    {
        imageStore(specularSample, pixel, vec4(grid.xyz + point * grid.w, dot(point - p, n) > 0.0 ? 1.0 : 0.0));
        return;
    }
    float own[8], handed[8];
    volumeCornerShares(level, p, n, corners, false, own);
    volumeCornerShares(level, p, n, corners, true, handed);
    vec3 w = mix(1.0 - corners.f, corners.f, vec3(corner & 1, (corner >> 1) & 1, corner >> 2));
    imageStore(specularSample, pixel, vec4(own[corner], handed[corner], w.x * w.y * w.z, 0.0));
}
