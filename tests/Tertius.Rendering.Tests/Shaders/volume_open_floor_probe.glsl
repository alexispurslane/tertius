// Test tool (include): the light volume's light on a white floor (applyLightVolume in volume_receive.glsl) at places of a scene
// of LightVolumeOpenFloorTests, for a camera at the origin. One pixel per place, place after place, row after row: the
// place in xyz, in meters from the camera, and in w the volume's light on a white surface there (red). The floor faces
// +z at z = -1.5 m. Four lines of Places places each, 1.7 mm apart: three along x from 3.5 m to 5.2 m, at y = 0, 0.125
// and 0.2 m, and one along y from -0.85 m to 0.85 m, at x = 4.6 m.

const int Lines = 4;
const int Places = 1024;

void main()
{
    ivec2 pixel = ivec2(gl_GlobalInvocationID.xy);
    if (any(greaterThanEqual(vec2(pixel), frame.viewport.xy)))
        return;
    int index = pixel.x + int(frame.viewport.x) * pixel.y;
    int line = index / Places;
    if (line >= Lines)
    {
        imageStore(specularSample, pixel, vec4(0.0));
        return;
    }
    float along = mix(3.5, 5.2, float(index % Places) / float(Places - 1));
    vec3 position = line < 3 ? vec3(along, vec3(0.0, 0.125, 0.2)[line], OPEN_FLOOR_Z) : vec3(4.6, along - 4.35, OPEN_FLOOR_Z);
    vec3 n = vec3(0, 0, 1);
    ShadingInput s = ShadingInput(position, vec3(1), n, n, 0.0, 1.0, 0.0, 0.5, 0.5, 0.01, 0u, ShadingStandard, vec3(0));
    vec3 light = vec3(0), specular = vec3(0);
    applyLightVolume(s, normalize(-position), MaterialFactors(vec3(1), vec3(0)), true, light, specular);
    imageStore(specularSample, pixel, vec4(position, light.r));
}
