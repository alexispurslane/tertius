// Test tool: the body of volume_line_shares_probe.comp and volume_line_shares_near_probe.comp. The including probe
// defines ProbeFromX and ProbeToX, the first and last place's x (m), and includes screen_trace.glsl first.
layout(local_size_x = 8, local_size_y = 8) in;

const int Places = 200;
const int PixelsPerPlace = 4;

// The part of the front weight of `corners` that the shares pass, and the front weight.
vec2 seenPart(int level, vec3 p, vec3 n, VolumeCorners corners, float shares[8])
{
    float front = 0.0, seen = 0.0;
    for (int i = 0; i < 8; ++i)
    {
        if (dot(volumeCornerPoint(level, corners, i) - p, n) <= 0.0)
            continue;
        vec3 w = mix(1.0 - corners.f, corners.f, vec3(i & 1, (i >> 1) & 1, i >> 2));
        front += w.x * w.y * w.z;
        seen += w.x * w.y * w.z * shares[i];
    }
    return vec2(front > 0.0 ? seen / front : 1.0, front);
}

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
    vec3 position = vec3(mix(ProbeFromX, ProbeToX, float(place) / float(Places - 1)), 0.125, -0.935);
    vec3 n = vec3(0.0, 0.0, 1.0);
    if (slot == 0)
    {
        imageStore(specularSample, pixel, vec4(position, 0.0));
        return;
    }
    int level = slot - 1;
    vec4 grid = volume.grids[level];
    vec3 p = (position - grid.xyz) / grid.w;
    VolumeCorners corners = volumeCornersOf(level, p, n);
    float own[8], handed[8];
    volumeCornerShares(level, p, n, corners, false, own);
    volumeCornerShares(level, p, n, corners, true, handed);
    vec2 ownPart = seenPart(level, p, n, corners, own);
    imageStore(specularSample, pixel, vec4(ownPart.x, seenPart(level, p, n, corners, handed).x, ownPart.y, 0.0));
}
