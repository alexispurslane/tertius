// The buffer of THE BORDER'S PLACES (volume.glsl): the far light on the six faces of the outer grid's box. It is a buffer of
// its own so that volume_far_border.comp runs beside the tap visibility, without a barrier between them (LightVolumePass.Record).
// That pass reads nothing from the volume's buffer: the reduce pass (volume_planes.comp) writes the outer grid's field points
// here too.

// The places on one face of the outer grid's box, and the cones that enter the volume at one place (THE BORDER'S PLACES).
const int FarPlacesPerFace = MaxSide * MaxSide;
const int FarConesPerPlace = Directions / 2;
const int FarCones = 6 * FarPlacesPerFace * FarConesPerPlace;
#ifndef FAR_PLACES_ACCESS
#define FAR_PLACES_ACCESS readonly
#endif
layout(set = VOLUME_SET, binding = 3, std430) FAR_PLACES_ACCESS buffer FarPlaces
{
    uvec4 ring;                               // xyz the slot of the outer grid's low cell along each axis (farPlaceSlot)
    uint points[MaxSide * MaxSide * MaxSide]; // the outer grid's field points, as volume.fieldPoints
    uint ends[6 * FarPlacesPerFace];          // the last draw of each place's move
    uvec2 shown[FarCones];                    // half4 the far light of each cone of each place as this draw shows it
    uvec2 targets[FarCones];                  // half4 the far light that each cone's place last read
}
farPlaces;

// The slot of the place of the border cell `c` on the face of `axis`, the low one or the high one.
int farPlaceSlot(int axis, bool low, ivec3 c)
{
    ivec3 ring = c + ivec3(farPlaces.ring.xyz);
    ring -= MaxSide * ivec3(greaterThanEqual(ring, ivec3(MaxSide)));
    return (2 * axis + (low ? 0 : 1)) * FarPlacesPerFace + ring[(axis + 1) % 3] + MaxSide * ring[(axis + 2) % 3];
}
// The cone of `direction` among the sixteen that enter at a place on a face of `axis`: the octants whose step along the axis
// leads into the box, four directions each.
int farConeOf(int axis, int direction)
{
    int octant = direction >> 2;
    int below = octant & ((1 << axis) - 1);
    return (below | ((octant >> (axis + 1)) << axis)) * 4 + (direction & 3);
}
// The far light that enters the outer grid from the cell `c` outside it along `direction`, whose major axis is
// `axis`. A cell past an edge or a corner lies outside along several axes. It takes the face of the major axis if it lies
// outside along that one, and else the first.
vec3 borderFarLight(ivec3 c, int direction, int axis)
{
    bvec3 outside = bvec3(uvec3(lessThan(c, ivec3(0))) | uvec3(greaterThanEqual(c, ivec3(MaxSide))));
    if (!outside[axis])
        axis = outside.x ? 0 : outside.y ? 1 : 2;
    int slot = farPlaceSlot(axis, c[axis] < 0, clamp(c, ivec3(0), ivec3(MaxSide - 1)));
    return unpackHalf4(farPlaces.shown[slot * FarConesPerPlace + farConeOf(axis, direction)]).rgb;
}
