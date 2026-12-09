// Test tool: the light volume's planes seen by cell face, for the probes that write one pixel per cell face k: the cell
// k / 6 and the facing k % 6 (+x, -x, +y, -y, +z, -z), as VolumeFaces reads them. A face stands for the kept planes of
// its cell whose facing is the face's (THE PLANES in volume.glsl).
#ifndef TERTIUS_VOLUME_FACE_VIEW_GLSL
#define TERTIUS_VOLUME_FACE_VIEW_GLSL

// The plane slot index (planeSlotIndex) of the face's largest plane, or -1 when the cell keeps no plane of its facing.
int facePlane(int k)
{
    int cell = k / 6;
    int best = -1;
    float bestArea = -1.0;
    for (int s = 0; s < PlanesPerCell; ++s)
    {
        int slot = planeSlotIndex(cell, s);
        uvec2 packed = volume.planes[slot];
        if (planeMaskOf(packed) == 0u)
            break;
        float area = volume.planeSurfaces[slot].areaNormal.w;
        if (planeFacingOf(packed) == k % 6 && area > bestArea)
        {
            best = slot;
            bestArea = area;
        }
    }
    return best;
}

// The area of the face's planes, in area units (4096 per cell face).
float faceArea(int k)
{
    int cell = k / 6;
    float area = 0.0;
    for (int s = 0; s < PlanesPerCell; ++s)
    {
        int slot = planeSlotIndex(cell, s);
        uvec2 packed = volume.planes[slot];
        if (planeMaskOf(packed) == 0u)
            break;
        if (planeFacingOf(packed) == k % 6)
            area += volume.planeSurfaces[slot].areaNormal.w;
    }
    return area;
}

// The area of the column centers that the surfaces of the face's planes cover, for white surfaces: their gray paint over
// ReflectanceScale (volume_capture.comp, columnLook).
float faceCoveredArea(int k)
{
    int cell = k / 6;
    float area = 0.0;
    for (int s = 0; s < PlanesPerCell; ++s)
    {
        int slot = planeSlotIndex(cell, s);
        uvec2 packed = volume.planes[slot];
        if (planeMaskOf(packed) == 0u)
            break;
        if (planeFacingOf(packed) == k % 6)
            area += float(planePaint(slot).w) / ReflectanceScale;
    }
    return area;
}

#endif
