// Shared exact tile-AABB, reach, facing, and effective emitter radius helpers for local ray shadows (#15).
#ifndef TERTIUS_LOCAL_SHADOW_COMMON_GLSL
#define TERTIUS_LOCAL_SHADOW_COMMON_GLSL

#extension GL_EXT_buffer_reference : require
#extension GL_EXT_buffer_reference_uvec2 : require

#include "frame.glsl"
#include "gbuffer_inputs.glsl"
#include "screen.glsl"
#include "octahedral.glsl"

const int MaxSoftLayers = 16;
const uint LocalTileLit = 1u;
const uint LocalTileShadowed = 2u;

layout(buffer_reference, std430, buffer_reference_align = 16) buffer LocalTileOccTable
{
    uvec4 occ[];
};

// Fixed 128-bit layout for tileOcc and cross-frame fullTileOcc: soft layers occupy bits 0..15 and hard lights occupy
// bits 16..127 (covering all 64 tracked stationary hard lights in 16..79) so softCount changes never shift hard bits.
uint fullOccSoftBit(uint layer)
{
    return layer;
}

uint fullOccHardBit(uint bit)
{
    return uint(MaxSoftLayers) + bit;
}

uint localTileIndex(ivec2 tile, ivec2 tileGrid)
{
    return uint(tile.y) * uint(tileGrid.x) + uint(tile.x);
}

// Order-preserving float <-> uint mapping for exact shared-memory atomicMin / atomicMax AABB reductions.
uint floatToOrderedUint(float f)
{
    uint u = floatBitsToUint(f);
    return (u & 0x80000000u) != 0u ? ~u : (u | 0x80000000u);
}

float orderedUintToFloat(uint u)
{
    return uintBitsToFloat((u & 0x80000000u) != 0u ? (u & 0x7fffffffu) : ~u);
}

// Exact zero-error tile AABB rejection against light reach sphere, RectLight front half-space, and SpotLight outer cone.
bool tileLightReaches(GpuLight light, vec3 tMin, vec3 tMax)
{
    vec3 lightPos = light.positionReach.xyz;
    float reach = light.positionReach.w;
    // Reach sphere vs tile AABB. PreparedLight.Reach already includes +halfDiagonal (rect) and +halfLength (tube).
    vec3 clamped = clamp(lightPos, tMin, tMax);
    vec3 diff = clamped - lightPos;
    if (dot(diff, diff) >= reach * reach)
        return false;

    float kind = light.intensityKind.w;
    if (kind == RectKind)
    {
        vec3 hw = light.directionCosOuter.xyz;
        vec3 hh = light.halfHeight.xyz;
        vec3 front = cross(hw / length(hw), hh / length(hh));
        // Maximum of dot(p - lightPos, front) over p in [tMin, tMax].
        vec3 farCorner = mix(tMin, tMax, greaterThanEqual(front, vec3(0.0)));
        if (dot(farCorner - lightPos, front) <= 0.0)
            return false;
    }
    else if (kind == SpotKind)
    {
        vec3 center = 0.5 * (tMin + tMax);
        float radius = length(tMax - center);
        vec3 toCenter = center - lightPos;
        float lenSq = dot(toCenter, toCenter);
        if (lenSq > radius * radius)
        {
            float dist = sqrt(lenSq);
            float cosA = dot(toCenter, light.directionCosOuter.xyz) / dist;
            float sinSphere = radius / dist;
            float cosSphere = sqrt(max(1.0 - sinSphere * sinSphere, 0.0));
            // Axis passes through the sphere when cosA >= cosSphere.
            if (cosA < cosSphere)
            {
                float sinA = sqrt(max(1.0 - cosA * cosA, 0.0));
                if (cosA * cosSphere + sinA * sinSphere < light.directionCosOuter.w)
                    return false;
            }
        }
    }
    return true;
}

// Returns true when `light` has non-zero irradiance at `position`, setting L (unit toward light center), d (distance in
// m), and `takes` (whether the surface faces the light).
bool localLightReaches(GpuLight light, vec3 position, vec3 shadingNormal, vec3 normal, bool fiber,
    out vec3 L, out float d, out bool takes)
{
    vec3 toCenter = light.positionReach.xyz - position;
    float distSq = dot(toCenter, toCenter);
    float invD = inversesqrt(max(distSq, 1e-8));
    L = toCenter * invD;
    d = distSq * invD;
    takes = false;
    float reach = light.positionReach.w;
    float kind = light.intensityKind.w;
    if (kind == RectKind)
    {
        vec3 hw = light.directionCosOuter.xyz;
        vec3 hh = light.halfHeight.xyz;
        float wSq = dot(hw, hw);
        float hSq = dot(hh, hh);
        vec3 toNearest = toCenter - clamp(dot(toCenter, hw) / wSq, -1.0, 1.0) * hw
            - clamp(dot(toCenter, hh) / hSq, -1.0, 1.0) * hh;
        float faceReach = max(reach - sqrt(wSq + hSq), 0.0);
        if (dot(toNearest, toNearest) >= faceReach * faceReach)
            return false;
        vec3 front = cross(hw / sqrt(wSq), hh / sqrt(hSq));
        if (dot(toCenter, front) >= 0.0)
            return false;
        takes = fiber
            || (dot(shadingNormal, toCenter) + abs(dot(shadingNormal, hw)) + abs(dot(shadingNormal, hh)) > 0.0
                && dot(normal, toCenter) + abs(dot(normal, hw)) + abs(dot(normal, hh)) > 0.0);
        return true;
    }
    if (kind == TubeKind)
    {
        vec3 hs = light.directionCosOuter.xyz;
        float hlSq = dot(hs, hs);
        float hl = sqrt(hlSq);
        vec3 toNearest = toCenter - clamp(dot(toCenter, hs) / hlSq, -1.0, 1.0) * hs;
        float segReach = max(reach - hl, 0.0);
        if (dot(toNearest, toNearest) >= segReach * segReach)
            return false;
        float r = max(light.spotRadius.y, 0.01);
        takes = fiber
            || (dot(shadingNormal, toCenter) + abs(dot(shadingNormal, hs)) + r > 0.0
                && dot(normal, toCenter) + abs(dot(normal, hs)) + r > 0.0);
        return true;
    }
    if (distSq >= reach * reach)
        return false;
    if (kind == SpotKind && dot(-L, light.directionCosOuter.xyz) <= light.directionCosOuter.w)
        return false;
    takes = fiber || (dot(shadingNormal, L) > 0.0 && dot(normal, L) > 0.0);
    return true;
}

// Effective emitter radius in meters for penumbra width r = R_eff * t / max(d - t, 1e-3).
float localLightRadius(GpuLight light)
{
    float kind = light.intensityKind.w;
    if (kind == RectKind)
    {
        float w = length(light.directionCosOuter.xyz);
        float h = length(light.halfHeight.xyz);
        return sqrt(w * h);
    }
    if (kind == TubeKind)
        return max(light.spotRadius.y, 0.01);
    return light.spotRadius.y;
}

#endif
