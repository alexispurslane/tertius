#ifndef TERTIUS_ENVIRONMENT_BOX_GLSL
#define TERTIUS_ENVIRONMENT_BOX_GLSL

bool finiteBoxVector(vec3 value)
{
    return !any(isnan(value)) && !any(isinf(value));
}

float largestBoxComponent(vec3 value)
{
    return max(abs(value.x), max(abs(value.y), abs(value.z)));
}

// How far from a face of the box, on either side, a position still counts as on the face: a share of the position's distance
// from the eye, and one of the box's scale. The outermost surface of a map lies on a face of its box, and its pixels'
// positions round to either side. From outside, a reflection into the box would enter it at the surface itself and read
// it, and from inside, a reflection out of the box would leave it there. The rasterizer rounds the vertices to a part of a
// pixel, so the error grows with the distance from the eye. A share of the box's scale alone would take in surfaces that
// stand well inside a large box.
const float OnFacePerDistance = 1e-4;
const float OnFacePerScale = 1e-6;

vec3 boxProjectedDirection(vec3 minimum, vec3 maximum, vec3 position, vec3 direction)
{
    if (!finiteBoxVector(direction) || largestBoxComponent(direction) < 1e-20)
        return vec3(0.0, 0.0, 1.0);
    if (!finiteBoxVector(minimum) || !finiteBoxVector(maximum) || !finiteBoxVector(position))
        return direction;
    if (!all(lessThan(minimum, maximum)))
        return direction;

    float scale = max(largestBoxComponent(position), max(largestBoxComponent(minimum), largestBoxComponent(maximum)));
    if (scale < 1e-20)
        return direction;
    minimum /= scale;
    maximum /= scale;
    position /= scale;
    if (!all(lessThan(minimum, maximum)))
        return direction;
    vec3 onFace = vec3(OnFacePerDistance * largestBoxComponent(position) + OnFacePerScale);
    position = mix(position, minimum, lessThan(abs(position - minimum), onFace));
    position = mix(position, maximum, lessThan(abs(position - maximum), onFace));
    vec3 along = direction / largestBoxComponent(direction);
    float entry = -3.402823e38;
    float exit = 3.402823e38;
    for (int axis = 0; axis < 3; axis++)
    {
        if (abs(along[axis]) < 1e-20)
        {
            if (position[axis] < minimum[axis] || position[axis] > maximum[axis])
                return direction;
        }
        else
        {
            float first = (minimum[axis] - position[axis]) / along[axis];
            float last = (maximum[axis] - position[axis]) / along[axis];
            entry = max(entry, min(first, last));
            exit = min(exit, max(first, last));
        }
    }
    if (exit < entry || exit <= 0.0)
        return direction;
    float distance = entry > 0.0 ? entry : exit;
    precise vec3 lookup = position + distance * along;
    if (!finiteBoxVector(lookup) || largestBoxComponent(lookup) < 1e-20)
        return direction;
    return lookup;
}

#endif
