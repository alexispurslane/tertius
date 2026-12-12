#ifndef TERTIUS_SPECULAR_HISTORY_GLSL
#define TERTIUS_SPECULAR_HISTORY_GLSL

#include "half_store.glsl"
#ifdef TERTIUS_PRECISE_SPECULAR_HISTORY
#define TERTIUS_SCENE_SPECULAR
#endif

// The format of the slow history.
#if defined(TERTIUS_PRECISE_SPECULAR_HISTORY) || defined(TERTIUS_SCENE_SPECULAR)
#define SPECULAR_HISTORY_FORMAT rgba32f
#else
#define SPECULAR_HISTORY_FORMAT rgba16f
#endif

// Glossy history and scratch retain the float32 value in scene units. Diffuse estimators round their
// pre-exposed light and length to nearest half before feedback (half_store.glsl).
vec4 slowHistoryValue(vec4 value)
{
#if defined(TERTIUS_PRECISE_SPECULAR_HISTORY) || defined(TERTIUS_SCENE_SPECULAR)
    return value;
#else
    return nearestHalf(value);
#endif
}

// A sum of squares that cannot overflow: the squares of the values over the largest value so far, as LAPACK's nrm2
// keeps them. The spread box squares scene radiance, which can pass the square root of the largest float.
struct ScaledSquares
{
    float scale;  // the largest value so far, 0 before the first value above 0
    float sum;    // the sum of the squares of the values over `scale`
};

ScaledSquares noSquares()
{
    return ScaledSquares(0.0, 0.0);
}

void addSquare(inout ScaledSquares squares, float value)
{
    value = abs(value);
    if (value > squares.scale)
    {
        float ratio = squares.scale / value;
        squares.sum = squares.sum * ratio * ratio + 1.0;
        squares.scale = value;
    }
    else if (value > 0.0)
    {
        float ratio = value / squares.scale;
        squares.sum += ratio * ratio;
    }
}

// The root mean square of the values over `count`.
float rootMeanSquareOf(ScaledSquares squares, float count)
{
    return count > 0.0 ? squares.scale * sqrt(squares.sum / count) : 0.0;
}

#endif
