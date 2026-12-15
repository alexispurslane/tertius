// The lighting model, shared by the deferred direct and ambient passes, the transparent forward pass, the impostor
// capture, the environment faces and the lit puffs.
//
// The PBR BRDF (https://github.com/alexispurslane/tertius/wiki/pbr-brdf, "The BRDF"): Lambert diffuse, plus GGX with the height-correlated Smith
// visibility term and Schlick's Fresnel term, with Filament's multiple-scattering energy compensation from the DFG table:
//   f = c_diff / π + D · Vis · F · c,   c_diff = b (1 − m),   F0 = (1 − m) · 0.16 ρ² + m · b
// Each light of the one light list adds f · E · (N·L), where E is its irradiance (https://github.com/alexispurslane/tertius/wiki/local-light-shadows, "The
// shaders"), and its specular part sees the light as a sphere of its radius (https://github.com/alexispurslane/tertius/wiki/pbr-brdf, "Sized lights").
// A tube light is a capsule, whose diffuse part takes its vector irradiance and whose specular part takes the LTC of
// the lobe over the capsule's silhouette, blended with lobe strips in the grazing tail (ARCHITECTURE.md, "Tube lights").
// A rectangle light is a one-sided face, whose E is its face radiance: its diffuse
// part takes the edge sum cut at the horizon and its specular part the LTC of the lobe (ARCHITECTURE.md, "Rectangle
// lights").
// A hair pixel takes each light's response of a fiber instead (hair.glsl), from either side of its card, and its
// ambient light at its fiber normal, its shading normal (https://github.com/alexispurslane/tertius/wiki/skin-and-hair, "The hair model"). A skin pixel
// shades as the standard model, with metallic 0. The ambient light comes from one ambient source,
// the scene environment map while it is on and the hemisphere while it is off, which gives a diffuse and a specular
// term (https://github.com/alexispurslane/tertius/wiki/environment-map, "The one source of the ambient light"). The forward passes read the ambient
// light through ambientTerms, with every direction open. Under the screen probes, glass and fringes read their own light
// there instead, and the lit puffs in scatteredLight (forward_light.glsl, #261), because the map holds only the sky. The deferred surfaces take their indirect light from the
// screen tracer's signals, or from the closed form of temporal.glsl (https://github.com/alexispurslane/tertius/wiki/temporal-renderer, section 9).
// lobesRadiance adds scene light before display exposure.
//
// A light's shadow slot says how its shadows dim it (shadows.glsl): a far light by its far shadows (a sphere per caster,
// tested analytically) and, with a cascade set, within 2 km by its cascaded shadow maps, the two multiplied; a near light
// by its atlas tiles.
#ifndef TERTIUS_LIGHTING_GLSL
#define TERTIUS_LIGHTING_GLSL

#extension GL_EXT_control_flow_attributes : require

#include "shadows.glsl"
#include "hemisphere.glsl"
#include "brdf.glsl"
#include "exposure.glsl"
#include "atmosphere.glsl"
#include "environment.glsl"
#include "forward_light.glsl"

// How a view samples every light's shadow maps (https://github.com/alexispurslane/tertius/wiki/environment-map, "The shadow maps in a face").
const uint ShadowMapsNone = 0u;       // far shadows only: the impostor capture
const uint ShadowMapsMainView = 1u;   // the cascades by view depth with their blend bands, and the tiles: direct, transparent, lit puffs
const uint ShadowMapsHolding = 2u;    // the finest cascade whose box holds the point, and the tiles: the environment faces
// The screen probes' hits (issue #223, ray_hit.glsl): the maps of ShadowMapsHolding where they hold the point, else one
// shadow ray. Only a shader that defines TERTIUS_RAY_SHADOWS compiles it.
const uint ShadowMapsRays = 3u;

// The view of directLight that keeps every light of the list: the screen probes' hits, which lie outside the main view
// too (issue #223).
const uint EveryLightView = 0xFFFFFFFEu;

#ifdef TERTIUS_RAY_SHADOWS
// Defined in ray_hit.glsl: the visibility of a light at a hit, with the arguments of lightVisibility.
float rayLightVisibility(GpuLight light, vec3 position, vec3 L, float d, vec3 geometricNormal, float sinTheta);
#endif

// Ray shadows of the cascaded lights (#325, RendererOptions.RayShadows): a cascaded light draws no cascade, and each
// surface takes its shadow from a hardware ray toward the light's center. The ray scene's pass writes the frame's
// rayScene only then.
bool raySunShadowsOn()
{
    return frame.rayScene.xy != uvec2(0u);
}

#ifdef TERTIUS_SCREEN_SUN_SHADOWS
// The direct pass and the corner pass of key and fill (#325): the render pixel whose surface they shade, whose
// penumbra-filtered ray shadow (sun_shadow_filter.comp) stands for the cascaded light's ray. (-1, -1) for none.
ivec2 sunShadowPixel = ivec2(-1);
#endif

#ifdef TERTIUS_SUN_RAYS
#include "shadow_rays.glsl"
#endif

// The share of the cascaded light of cascade set `set` that reaches `position` under ray shadows: the direct pass's
// filtered result at its pixel, or else one hard ray toward the light's center, at distance d along L, from 1 cm plus
// 1 mm per meter off the surface along its geometric normal. A shader that shades a cascaded light under ray shadows
// defines TERTIUS_SCREEN_SUN_SHADOWS or TERTIUS_SUN_RAYS, and VulkanRenderer creates the others' pipelines only with
// the cascades (SunShadowPass.Variant, and the SunRayShader items of Tertius.Rendering.csproj).
// The share of a local ray-shadowed light (#15) that reaches `position`: the direct and key-fill corner passes read the
// precomputed soft penumbra layer or 128-bit hard visibility mask, while forward `_rays` shaders trace one hard ray.
float localRayShadow(GpuLight light, vec3 position, vec3 L, float d, vec3 geometricNormal)
{
#ifdef TERTIUS_GBUFFER_LOCAL_SHADOWS
    if (sunShadowPixel.x >= 0)
    {
        if (light.shadow.z != 0u)
            return imageLoad(localShadowScreen, ivec3(sunShadowPixel, int(light.shadow.y))).r;
        uint bit = light.shadow.y;
        if (bit < 128u)
        {
            uvec4 mask = imageLoad(localShadowMask, sunShadowPixel);
            return ((mask[bit >> 5u] >> (bit & 31u)) & 1u) != 0u ? 1.0 : 0.0;
        }
        return 1.0;
    }
#endif
#ifdef TERTIUS_SUN_RAYS
    float offset = originOffsetAt(position);
    float reach = d * 0.999 - light.spotRadius.y - offset;
    return reach <= 0.0
            || rayIsClearIn(frame.rayScene.xy, frame.rayScene.zw, position + geometricNormal * offset, L, reach,
                RayCasterMask)
        ? 1.0
        : 0.0;
#else
    return 1.0;
#endif
}

float sunRayShadow(uint set, vec3 position, vec3 L, float d, vec3 geometricNormal)
{
#ifdef TERTIUS_SCREEN_SUN_SHADOWS
    if (sunShadowPixel.x >= 0)
        return texelFetch(sunShadowScreen, ivec3(sunShadowPixel, int(set)), 0).r;
#endif
#ifdef TERTIUS_SUN_RAYS
    float offset = originOffsetAt(position);
    float reach = min(d, FarShadowReach) - offset;
    return reach <= 0.0
            || rayIsClearIn(frame.rayScene.xy, frame.rayScene.zw, position + geometricNormal * offset, L, reach,
                RayCasterMask)
        ? 1.0
        : 0.0;
#else
    return 1.0;
#endif
}

// LightUnits.NearestDistance: the floor of the distance, in m, by which a light of radius 0 divides its irradiance.
const float NearestDistance = 0.01;

// RectView.PointDistanceRatio: the distance to a rectangle's center, in half diagonals, from which it shades as a point.
const float RectPointDistanceRatio = 8.0;
// RectView.PointRoughness: the roughness from which a far rectangle's shine is a point light's, not the LTC's.
const float RectPointRoughness = 0.5;

// ShaderInput.IrradianceLimit, 2^64: the per-channel irradiance limit, or a rectangle's face-radiance limit.
// exposed bounds the falloff product before multiplication. No overflowing operand reaches a later min.
const float IrradianceLimit = 18446744073709551616.0;

struct ShadingInput
{
    vec3 position;
    vec3 baseColor;
    vec3 normal;              // shading normal, after normal mapping
    vec3 geometricNormal;     // interpolated vertex normal: the surface the shadow map sees
    float metallic;
    float roughness;          // r₀, before the floor
    float reflectance;
    float skyFraction;        // s_n, the normal's sky share (skyFraction in hemisphere.glsl)
    float lobeSkyFraction;    // s_l, the lobe's sky share (lobeSkyFraction in hemisphere.glsl)
    float reflectionFootprint; // f, in rad, at least p: how far d moves to a neighboring pixel, set by the caller
    uint map;                 // the environment map that lights the surface, root first; only the map's ambient light reads it
    uint ownLight;            // the slot of a forward surface's own light (forward_light.glsl), or NoForwardLight
    uint model;               // the shading model's code: ShadingStandard, ShadingSkin or ShadingHair
    vec3 strand;              // T, a hair's unit strand from root to tip; 0 for the other models
};

// The view of directLight that is the main view: every caller but an environment face, which passes its face's map.
const uint MainView = 0xFFFFFFFFu;

// The values that every light at one pixel shares, computed once per pixel.
struct SurfaceLobes
{
    vec3 diffuseColor;
    vec3 f0;
    float alpha;
    float NdotV;              // clamped to MinNdotV
    vec2 dfg;                 // (S, E₁) from dfgAt(NdotV, roughness)
};

SurfaceLobes lobesOf(ShadingInput s, vec3 V)
{
    SurfaceLobes lobes;
    float roughness = flooredRoughness(s.roughness);
    lobes.alpha = roughness * roughness;
    lobes.diffuseColor = s.baseColor * (1.0 - s.metallic);
    lobes.f0 = vec3((1.0 - s.metallic) * 0.16 * s.reflectance * s.reflectance) + s.baseColor * s.metallic;
    lobes.NdotV = clamp(dot(s.normal, V), MinNdotV, 1.0);
    lobes.dfg = dfgAt(lobes.NdotV, roughness);
    return lobes;
}

// c = 1 + F0 (1 / E₁ − 1), Filament's multiple-scattering energy compensation.
vec3 energyCompensation(SurfaceLobes lobes)
{
    return 1.0 + lobes.f0 * (1.0 / lobes.dfg.y - 1.0);
}

// The light of one light toward V per unit irradiance, its diffuse part and its specular part
// (https://github.com/alexispurslane/tertius/wiki/skin-and-hair, "The light of each model"). The diffuse part has the diffuse color in it, as
// AmbientTerms.diffuse has. DirectTerms in C# is the copy.
struct DirectTerms
{
    vec3 diffuse;
    vec3 specular;
};

// The unit half vector of L and V, or `fallback` where L = −V and the two have no half vector.
vec3 halfVectorOf(vec3 L, vec3 V, vec3 fallback)
{
    vec3 halfVector = L + V;
    float halfLengthSq = dot(halfVector, halfVector);
    return halfLengthSq > 1e-12 ? halfVector * inversesqrt(halfLengthSq) : fallback;
}

#include "hair.glsl"

// D · Vis · F · c · (N·L) of a point light along L (https://github.com/alexispurslane/tertius/wiki/pbr-brdf, "The BRDF").
vec3 specularResponse(SurfaceLobes lobes, vec3 N, vec3 V, vec3 L)
{
    float NdotL = dot(N, L);
    if (NdotL <= 0.0)
        return vec3(0.0);
    vec3 H = halfVectorOf(L, V, N);
    float VdotH = dot(V, H);
    float distribution = ggxDistribution(N, H, lobes.alpha);
    float visibility = smithVisibility(NdotL, lobes.NdotV, lobes.alpha);
    vec3 lobe = schlickFresnel(lobes.f0, VdotH) * (distribution * visibility) * energyCompensation(lobes);
    return lobe * NdotL;
}

// W = E · c, the compensated specular albedo: the weight of the light that arrives along the specular lobe in the light
// toward the eye, and the share of a uniform light that the specular part reflects. Every ambient source and the pass
// that adds the reflections' delta (the full-resolution trace, or the upsample at half resolution) weight specular
// light by it, and a pane of glass lets through what it leaves (transparent.frag).
vec3 specularWeight(SurfaceLobes lobes)
{
    return (vec3(lobes.dfg.x) + lobes.f0 * (lobes.dfg.y - lobes.dfg.x)) * energyCompensation(lobes);
}

// RectView.Basis: the frame of the LTC that the rectangle and the sphere lights share. The first tangent points
// toward V in the surface's plane, as the fit's view lies in its x–z plane, or along any tangent head on, where the
// cosine is round. second completes the right-handed frame with N.
void ltcFrame(vec3 N, vec3 V, out vec3 first, out vec3 second)
{
    vec3 along = V - N * dot(V, N);
    first = dot(along, along) > 1e-10
        ? normalize(along)
        : normalize(cross(abs(N.x) < 0.9 ? vec3(1.0, 0.0, 0.0) : vec3(0.0, 1.0, 0.0), N));
    second = cross(N, first);
}

// LtcMatrix.Transform: v in the LTC's frame mapped into the space of the clamped cosine by the inverse matrix of ltcAt.
vec3 ltcMap(vec4 inverse, vec3 v)
{
    return vec3(inverse.x * v.x + inverse.y * v.z, v.y, inverse.z * v.x + inverse.w * v.z);
}

// SphereView.MinSine: below it a light shades as a point, where the ellipse's quadric would leave the float range.
const float SphereMinSine = 1e-5;
// SphereView.MaxSine: the largest sine that the disk takes. At 1 the point lies on the sphere.
const float SphereMaxSine = 0.99;

// SphereView.SmallestCubicRoot: the smallest real root of e³ + c₂ e² + c₁ e + c₀, by Blinn's algorithms A and D for the
// roots of largest and smallest magnitude (2007), which keep their precision when the roots differ by orders of magnitude.
// The three roots must be real.
float smallestCubicRoot(float c0, float c1, float c2)
{
    float b = c2 / 3.0;
    float c = c1 / 3.0;
    float d = c0;
    float delta1 = c - b * b;
    float delta2 = d - c * b;
    float delta3 = b * d - c * c;
    float discriminant = sqrt(max(4.0 * delta1 * delta3 - delta2 * delta2, 0.0));
    float theta = atan(discriminant, 2.0 * b * delta1 - delta2) / 3.0;
    float radius = 2.0 * sqrt(max(-delta1, 0.0));
    float x1 = radius * cos(theta);
    float x3 = radius * cos(theta + 2.0 * PI / 3.0);
    vec2 large = vec2((x1 + x3 > 2.0 * b ? x1 : x3) - b, 1.0);
    theta = atan(d * discriminant, d * delta2 - 2.0 * c * delta3) / 3.0;
    radius = 2.0 * sqrt(max(-delta3, 0.0));
    x1 = radius * cos(theta);
    x3 = radius * cos(theta + 2.0 * PI / 3.0);
    vec2 small = vec2(-d, (x1 + x3 < 2.0 * c ? x1 : x3) + c);
    float e = large.y * small.y;
    float f = -large.x * small.y - large.y * small.x;
    float g = large.x * small.x;
    vec2 middle = vec2(c * f - b * g, -b * f + c * e);
    return min(min(large.x / large.y, small.x / small.y), middle.x / middle.y);
}

// SphereView.EllipseFormFactor: the vector form factor of the ellipse center + cos t a + sin t b seen from the origin, its
// length F and the z of its unit direction (Heitz and Hill 2017, "Real-Time Line- and Disk-Light Shading").
vec2 ellipseFormFactor(vec3 center, vec3 a, vec3 b)
{
    // The principal axes: a and b turned by the Jacobi rotation that makes them meet at a right angle, tan θ the root
    // of smaller size of t² + 2τ t − 1, τ = (b·b − a·a) / 2 a·b. Unlike the eigenvalues' square roots, it stays exact in
    // single floats for a nearly round ellipse, such as the floor lobe's image of the Sun.
    float aa = dot(a, a);
    float bb = dot(b, b);
    float ab = dot(a, b);
    float difference = bb - aa;
    float denominator = difference + (difference >= 0.0 ? 1.0 : -1.0) * sqrt(difference * difference + 4.0 * ab * ab);
    float tangent = denominator != 0.0 ? 2.0 * ab / denominator : 0.0;
    float cosine = inversesqrt(1.0 + tangent * tangent);
    vec3 major = cosine * (a - tangent * b);
    vec3 minor = cosine * (tangent * a + b);
    vec2 squares = vec2(dot(major, major), dot(minor, minor));
    vec3 first = major * inversesqrt(squares.x);
    vec3 second = minor * inversesqrt(squares.y);
    vec2 scales = 1.0 / squares;
    vec3 normal = cross(first, second);
    normal = dot(normal, center) < 0.0 ? -normal : normal;
    float distance = dot(normal, center);
    float x0 = dot(first, center) / distance;
    float y0 = dot(second, center) / distance;
    // The ellipse on the plane at distance 1: (x − x0)² p + (y − y0)² q = 1, the cone's quadric. Its cubic in e is
    // solved for u = e / s, s = max(p, q, 1), from p / s and q / s, so that every coefficient stays within the float
    // range: e³ + c₂ e² + c₁ e + c₀ = s³ (u³ + c₂ u² / s + c₁ u / s² + c₀ / s³).
    float p = scales.x * distance * distance;
    float q = scales.y * distance * distance;
    float scale = max(max(p, q), 1.0);
    float ps = p / scale;
    float qs = q / scale;
    float c0 = ps * qs / scale;
    float c1 = ps * qs * (1.0 + x0 * x0 + y0 * y0) - (ps + qs) / scale;
    float c2 = 1.0 / scale - ps * (1.0 + x0 * x0) - qs * (1.0 + y0 * y0);
    float root = smallestCubicRoot(c0, c1, c2);
    // F² = e² / (e − e₁)(e − e₃), the derivative of the cubic at its negative root e, the same in u.
    float slope = (3.0 * root + 2.0 * c2) * root + c1;
    vec3 direction = (ps * x0 / (ps - root)) * first + (qs * y0 / (qs - root)) * second + normal;
    return vec2(abs(root) * inversesqrt(slope), direction.z / length(direction));
}

// SphereView.CutSphere: ∫ max(ω_z, 0) dω / π over the sphere whose vector form factor has the length formFactor, sin² of
// its angular radius, and the unit height `height` of its center, cut at z = 0 (Snyder 1996, by way of Lagarde and de
// Rousiers 2014, equation 18).
float cutSphere(float formFactor, float height)
{
    if (height * height > formFactor)
        return max(formFactor * height, 0.0);
    float sine = sqrt(max(1.0 - height * height, 0.0));
    float x = sqrt(max(1.0 / formFactor - 1.0, 0.0));
    float y = -x * height / max(sine, 1e-30);
    float across = sine * sqrt(max(1.0 - y * y, 0.0));
    float cut = (height * acos(clamp(y, -1.0, 1.0)) - x * across) * formFactor + atan(across, x);
    return max(cut / PI, 0.0);
}

// SphereView.LtcShare: ∫ D dω of the lobe's LTC, whose inverse matrix ltcAt gives, over the sphere of the sine
// lightSine, at most SphereMaxSine, whose center lies along L, cut at the LTC's own horizon (ARCHITECTURE.md, "Sized
// lights"). The sphere shows the disk of its tangent cone, which faces the point, and the LTC maps the disk to an
// ellipse. Where the ellipse lies wholly above the horizon, its form factor times its height is exact. Where the
// horizon cuts it, the sphere of the same vector form factor is cut instead.
float sphereLtcShare(vec3 N, vec3 V, vec3 L, float lightSine, vec4 inverse, out float clearance)
{
    vec3 first;
    vec3 second;
    ltcFrame(N, V, first, second);
    vec3 local = vec3(dot(L, first), dot(L, second), dot(L, N));
    float sine = min(lightSine, SphereMaxSine);
    float cosine = sqrt(1.0 - sine * sine);
    vec3 across = normalize(cross(abs(local.x) < 0.9 ? vec3(1.0, 0.0, 0.0) : vec3(0.0, 1.0, 0.0), local));
    vec3 up = cross(local, across);
    // The tangent cone's disk, in units of the distance to the center.
    vec3 center = ltcMap(inverse, local * (cosine * cosine));
    vec3 axisA = ltcMap(inverse, across * (sine * cosine));
    vec3 axisB = ltcMap(inverse, up * (sine * cosine));
    float reach = length(vec2(axisA.z, axisB.z));
    clearance = center.z / max(reach, 1e-12);
    bool uncut = center.z >= reach;
    vec2 form = ellipseFormFactor(center, axisA, axisB);
    return uncut ? form.x * form.y : cutSphere(form.x, form.y);
}

// LobeStrips (ARCHITECTURE.md, "Sized lights"): the GGX lobe integrated over a light's image in strips (#328), which the
// sphere and the rectangle lights share. The slope of the half vector s = (h·t₁, h·t₂) / (h·n) carries D as
// α² (1 + |s|²)² / (π (α² + |s|²)²). The light's directions lie on the plane through c, the direction to its center,
// at the coordinates q, where s ≈ s₀ + J q. Along a line of that plane D integrates in closed form, and so do its
// first and second moments. 3 chords across the image's narrow axis sum the strips. Vis · n·l dω / dq is sampled at D's
// mean ± its standard deviation along a chord, the horizon cuts the chord, and the caller takes F and the energy
// compensation at c. stripWeight blends the strips with the LTC.
// LobeStrips.HalfWayWidth: the image's width at which the strips and the LTC each give half of the shine.
const float StripHalfWayWidth = 1.5;
// LobeStrips.SizeScale: the image's half extent in the plane through c that adds 1 to its width.
const float StripSizeScale = 0.15;
// LobeStrips.HalfWayTail: the squared distance from s = 0 to the image over α² at which the LTC keeps half its trust.
const float StripHalfWayTail = 16.0;
// LobeStrips.WeightCut: below it the shine is the LTC's alone, above 1 minus it the strips' alone.
const float StripWeightCut = 1e-3;

// RectView.Basis: two unit vectors that complete `n` to a right-handed frame.
void stripBasis(vec3 n, out vec3 first, out vec3 second)
{
    first = normalize(cross(abs(n.x) < 0.9 ? vec3(1.0, 0.0, 0.0) : vec3(0.0, 1.0, 0.0), n));
    second = cross(n, first);
}

// 3D embedding of the half-vector slope s = h / (h·N) − N in the tangent plane of N, toward `pointOnPlane`.
vec3 stripSlope3(vec3 N, vec3 V, vec3 pointOnPlane)
{
    vec3 h = V + normalize(pointOnPlane);
    float hn = dot(h, N);
    return (h - N * hn) / max(hn, 1e-6);
}

// Derivative of the 3D slope S = h / (h·N) − N at `center` along a step `e` perpendicular to `center`.
vec3 stripRate3(vec3 N, vec3 V, vec3 center, vec3 e)
{
    vec3 sum = V + center;
    float invLen = inversesqrt(dot(sum, sum));
    vec3 h = sum * invLen;
    float invRise = 1.0 / dot(h, N);
    vec3 turn = (e - h * dot(h, e)) * invLen;
    return (turn - h * (dot(turn, N) * invRise)) * invRise;
}

// Lens.AxesFor's (width, tail) directly in 3D from precomputed alongRate and acrossRate.
vec2 stripMetricsFromRates3(vec3 N, vec3 V, vec3 middle, vec3 along, vec3 across,
    vec3 alongRate, vec3 acrossRate, float alpha)
{
    float alongLength = sqrt(max(dot(alongRate, alongRate), 1e-24));
    vec3 direction = alongRate / alongLength;
    float acrossAlong = dot(acrossRate, direction);
    vec3 acrossPerp = acrossRate - direction * acrossAlong;
    float widthSq = dot(acrossPerp, acrossPerp);
    float width = sqrt(widthSq);
    float reach = alongLength + abs(acrossAlong);
    vec3 s0 = stripSlope3(N, V, middle);
    float s0Along = dot(s0, direction);
    vec3 s0Perp = s0 - direction * s0Along;
    float beyond = max(abs(s0Along) - reach, 0.0);
    float aside = max(length(s0Perp) - width, 0.0);
    float tailSq = beyond * beyond + aside * aside;
    float a2 = alpha * alpha;
    return vec2(
        widthSq / (a2 + tailSq) + max(dot(along, along), dot(across, across)) / (StripSizeScale * StripSizeScale),
        tailSq / a2);
}

// Lens.Cut: the chord [range.x, range.y] cut to where τ a + b ≥ 0.
vec2 stripCut(vec2 range, float a, float b)
{
    if (abs(a) < 1e-12)
        return b >= 0.0 ? range : vec2(range.x);
    float edge = -b / a;
    return a > 0.0 ? vec2(max(range.x, edge), range.y) : vec2(range.x, min(range.y, edge));
}

// atan2(y, x) for y >= 0, exact to float32 precision (< 5e-7 rad and exact O(t^5) as t -> 0 so fraction + angle / root
// in stripOverLine keeps full precision in the grazing tail), without RADV's heavy atan2 expansion.
float stripAtanPos(float y, float x)
{
    float ax = abs(x);
    float m = max(ax, y);
    if (m <= 0.0)
        return 0.0;
    float t = min(ax, y) / m;
    float u = t > 0.41421356 ? (t - 1.0) / (t + 1.0) : t;
    float u2 = u * u;
    float a = u * (1.0 + u2 * (-0.33333333 + u2 * (0.2 + u2 * (-0.14285714 + u2 * (0.11111111 - 0.09090909 * u2)))));
    if (t > 0.41421356)
        a += 0.25 * PI;
    if (ax < y)
        a = 0.5 * PI - a;
    return x < 0.0 ? PI - a : a;
}

// Lens.OverLine: (∫ D dy, clamped D-weighted mean y) from `least` to `most` at squared distance `aside` from s = 0.
// Keeping atLeast, atMost, and k after stripAtanPos and clamping mean inside frees 5 VGPRs across stripAtanPos/stripOverLine.
vec2 stripOverLine(float alpha, float aside, float least, float most)
{
    least = clamp(least, -1e15, 1e15);
    most = clamp(most, -1e15, 1e15);
    float a2 = alpha * alpha + min(aside, 1e30);
    float root = sqrt(a2);
    float span = most - least;
    float angle = stripAtanPos(root * span, a2 + least * most);
    float atLeast = a2 + least * least;
    float atMost = a2 + most * most;
    float invAtLeast = 1.0 / atLeast;
    float invAtMost = 1.0 / atMost;
    float k = 1.0 - alpha * alpha;
    float k2 = k * k;
    float fraction = span * (a2 * invAtLeast * invAtMost - (least * invAtLeast) * (most * invAtMost));
    float density = span + (2.0 * k * angle) / root + k2 * (0.5 / a2) * (fraction + angle / root);
    float squares = span * (least + most);
    float moment = 0.5 * squares + k * log(atMost * invAtLeast)
        + 0.5 * k2 * (span * invAtLeast) * ((least + most) * invAtMost);
    float mean = clamp(moment / max(density, 1e-30), least, most);
    return vec2(density * (alpha * alpha / PI), mean);
}

// Lens.Along: ∫ D Vis n·l dω along the chord at `offset` across the image, over `range` along it, per unit offset.
float stripAlong3(vec3 N, vec3 V, vec3 center, vec3 middle, vec3 along, vec3 across, vec3 twist,
    float offset, vec2 range, float nv, float alpha)
{
    if (range.y <= range.x)
        return 0.0;
    float toTau;
    float start;
    float least;
    float most;
    float aside;
    {
        vec3 stepAlong = along + twist * offset;
        vec3 rate = stripRate3(N, V, center, stepAlong);
        float speed = sqrt(max(dot(rate, rate), 1e-12));
        toTau = 1.0 / speed;
        vec3 direction = rate * toTau;
        vec3 base = middle + across * offset;
        float nearest = clamp(-dot(stripSlope3(N, V, base), direction) * toTau, range.x, range.y);
        float miss = dot(stripSlope3(N, V, base + stepAlong * nearest), direction) * toTau;
        nearest = clamp(nearest - miss, range.x, range.y);
        vec3 foot = stripSlope3(N, V, base + stepAlong * nearest);
        float footAlong = dot(foot, direction);
        start = nearest - footAlong * toTau;
        least = footAlong + (range.x - nearest) * speed;
        most = footAlong + (range.y - nearest) * speed;
        aside = max(dot(foot, foot) - footAlong * footAlong, 0.0);
    }
    vec2 line = stripOverLine(alpha, aside, least, most);
    float tau = clamp(start + line.y * toTau, range.x, range.y);
    float shadeAndReach;
    {
        vec3 p = middle + across * offset + (along + twist * offset) * tau;
        float invReach = inversesqrt(dot(p, p));
        float cosine = max(dot(N, p) * invReach, 0.0);
        float a2 = alpha * alpha;
        float viewPart = sqrt(nv * nv * (1.0 - a2) + a2);
        float lightPart = sqrt(cosine * cosine * (1.0 - a2) + a2);
        shadeAndReach = (0.5 * cosine / (cosine * viewPart + nv * lightPart)) * (invReach * invReach * invReach);
    }
    float area = length(cross(along + twist * offset, across + twist * tau));
    return shadeAndReach * area * line.x * toTau;
}

// Whether an image of angular half-extent `r` spans less than √0.002 (4.5 %) of the lobe's scale in slope space, so
// the point lobe at `L` is already exact within 0.2 %.
bool stripIsPoint(vec3 N, vec3 V, vec3 L, float r, float alpha)
{
    if (r >= 0.05)
        return false;
    vec3 sum = V + L;
    float sumLen2 = dot(sum, sum);
    if (sumLen2 <= 1e-12)
        return false;
    vec3 H = sum * inversesqrt(sumLen2);
    float c = dot(N, H);
    float vh = dot(V, H);
    if (c <= 1e-4 || vh <= 1e-4)
        return false;
    float c2 = c * c;
    float a2 = alpha * alpha;
    return r * r < 0.008 * c2 * vh * vh * (a2 * c2 + (1.0 - c2));
}

// LobeStrips.Weight: the strips' share of the shine against the LTC's. The strips hold where the image is narrow next
// to the lobe, and the LTC takes the rest only near the lobe's core and where its own horizon leaves the image whole.
float stripWeight(float width, float tailVal, float clearance)
{
    float ratio = width / StripHalfWayWidth;
    float tail = tailVal / StripHalfWayTail;
    float narrow = 1.0 / (1.0 + ratio * ratio * ratio);
    float core = 1.0 / (1.0 + tail * tail);
    float clear = clamp(clearance, 0.0, 1.0);
    float weight = 1.0 - (1.0 - narrow) * core * (clear * clear * (3.0 - 2.0 * clear));
    return clamp((weight - StripWeightCut) / (1.0 - 2.0 * StripWeightCut), 0.0, 1.0);
}

// LobeStrips.OverDisk, OverQuad and OverTube: ∫ D Vis n·l dω over the image, 3 chords across it. A disk takes
// Gauss–Chebyshev nodes of the second kind, a rectangle Gauss–Legendre nodes, and a tube's tapered stadium the exact
// 3-point stadium Gaussian quadrature between them.
float stripsIntegral3(vec3 N, vec3 V, vec3 center, vec3 middle, vec3 along, vec3 across, vec3 twist,
    float nv, float alpha, float node, float half1, float w0, float sideWeight)
{
    float sum = 0.0;
    [[dont_unroll]]
    for (int i = -1; i <= 1; i++)
    {
        float offset = float(i) * node;
        float halfLength = i == 0 ? 1.0 : half1;
        vec2 range = stripCut(vec2(-halfLength, halfLength),
            dot(N, along + twist * offset),
            dot(N, middle + across * offset));
        float chordVal = stripAlong3(N, V, center, middle, along, across, twist, offset, range, nv, alpha);
        float weight = i == 0 ? w0 : sideWeight;
        sum += weight * chordVal;
    }
    return sum;
}

// LobeStrips.OverDisk: computes (weight, integral) in one pass with no StripLens live before or after.
void stripsOverDisk(vec3 N, vec3 V, vec3 L, float radius, float nv, float alpha, float clearance,
    out float weight, out float integral)
{
    vec3 sum = V + L;
    float sumSq = dot(sum, sum);
    if (sumSq <= 1e-12 || dot(sum, N) <= 1e-6 * sqrt(sumSq))
    {
        weight = 0.0;
        integral = 0.0;
        return;
    }
    vec3 first;
    vec3 second;
    stripBasis(L, first, second);
    vec3 r1 = stripRate3(N, V, L, first);
    vec3 r2 = stripRate3(N, V, L, second);
    float rateScale = max(max(length(r1), length(r2)), 1e-12);
    vec3 u1 = r1 / rateScale;
    vec3 u2 = r2 / rateScale;
    float a = dot(u1, u1);
    float b = dot(u1, u2);
    float c = dot(u2, u2);
    float diff = a - c;
    float disc = sqrt(diff * diff + 4.0 * b * b);
    vec2 v = a >= c ? vec2(0.5 * (diff + disc), b) : vec2(b, 0.5 * (-diff + disc));
    float lenSq = dot(v, v);
    vec2 fast = lenSq > 1e-24 ? v * inversesqrt(lenSq) : vec2(1.0, 0.0);
    vec3 along = (first * fast.x + second * fast.y) * radius;
    vec3 across = (-first * fast.y + second * fast.x) * radius;
    vec3 alongRate = (r1 * fast.x + r2 * fast.y) * radius;
    vec3 acrossRate = (-r1 * fast.y + r2 * fast.x) * radius;
    vec2 metrics = stripMetricsFromRates3(N, V, L, along, across, alongRate, acrossRate, alpha);
    weight = stripWeight(metrics.x, metrics.y, clearance);
    integral = weight > 0.0
        ? stripsIntegral3(N, V, L, L, along, across, vec3(0.0), nv, alpha,
            0.70710678, 0.70710678, PI / 4.0, (PI / 8.0) / 0.70710678)
        : 0.0;
}

// LobeStrips.OverQuad: computes (weight, integral) in one pass; consumes c, w, h at the top so they are dead across chords.
void stripsOverQuad(vec3 N, vec3 V, vec3 center, vec3 c, vec3 w, vec3 h,
    float nv, float alpha, out float weight, out float integral)
{
    vec3 sum = V + center;
    float sumSq = dot(sum, sum);
    if (sumSq <= 1e-12 || dot(sum, N) <= 1e-6 * sqrt(sumSq))
    {
        weight = 0.0;
        integral = 0.0;
        return;
    }
    vec3 p0 = c - w - h;
    vec3 p1 = c - w + h;
    vec3 p2 = c + w + h;
    vec3 p3 = c + w - h;
    float d0 = dot(p0, center);
    float d1 = dot(p1, center);
    float d2 = dot(p2, center);
    float d3 = dot(p3, center);
    if (d0 <= 1e-2 * length(p0) || d1 <= 1e-2 * length(p1) || d2 <= 1e-2 * length(p2) || d3 <= 1e-2 * length(p3))
    {
        weight = 0.0;
        integral = 0.0;
        return;
    }
    p0 /= d0; p1 /= d1; p2 /= d2; p3 /= d3;
    vec3 middle = 0.25 * (p0 + p1 + p2 + p3);
    vec3 width = 0.25 * (p2 + p3 - p0 - p1);
    vec3 height = 0.25 * (p1 + p2 - p0 - p3);
    vec3 twist = 0.25 * (p0 + p2 - p1 - p3);
    vec3 wr = stripRate3(N, V, center, width);
    vec3 hr = stripRate3(N, V, center, height);
    bool alongWidth = dot(wr, wr) >= dot(hr, hr);
    vec3 along = alongWidth ? width : height;
    vec3 across = alongWidth ? height : width;
    vec3 alongRate = alongWidth ? wr : hr;
    vec3 acrossRate = alongWidth ? hr : wr;
    vec2 metrics = stripMetricsFromRates3(N, V, middle, along, across, alongRate, acrossRate, alpha);
    weight = stripWeight(metrics.x, metrics.y, 1.0);
    integral = weight > 0.0
        ? stripsIntegral3(N, V, center, middle, along, across, twist, nv, alpha, 0.77459667, 1.0, 8.0 / 9.0, 5.0 / 9.0)
        : 0.0;
}

// TubeView.CapStep, ChordDot, ShortSegmentRatio (#355).
const float TubeCapStep = PI / 8.0;
const float TubeChordDot = 0.85;
const float TubeShortSegmentRatio = 1e-6;

// LobeStrips.EndCap: cap disk center, outer tip and projected radius for stripsOverTube.
void tubeEndCap(vec3 pEnd, float zEnd, float sigma, vec3 axis, vec3 uHat, float axisDist, float radius,
    out vec3 diskCenter, out vec3 tip, out float rEnd)
{
    float dEnd = max(length(pEnd), 1e-6);
    float sinE = min(radius / dEnd, SphereMaxSine);
    float cosE = sqrt(1.0 - sinE * sinE);
    rEnd = radius * cosE;
    diskCenter = pEnd * (cosE * cosE);
    vec3 eHat = (axis * axisDist - uHat * zEnd) * (sigma / dEnd);
    tip = diskCenter + eHat * rEnd;
}

// LobeStrips.StadiumQuadrature: exact 3-point Gaussian quadrature on [-1, 1] for a stadium of cylinder fraction `s`.
void stadiumQuadrature(float s, bool alongLength, out float node, out float half1, out float w0, out float sideWeight)
{
    float cap = 1.0 - s;
    float m0;
    float m2;
    float m4;
    if (alongLength)
    {
        m0 = 2.0 * s + cap * (0.5 * PI);
        m2 = (2.0 / 3.0) * s + cap * (PI / 8.0);
        m4 = 0.4 * s + cap * (PI / 16.0);
        node = sqrt(m4 / m2);
        half1 = s + cap * sqrt(max(1.0 - node * node, 0.0));
    }
    else
    {
        float s2 = s * s;
        float c2 = cap * cap;
        const float i0 = PI / 4.0;
        const float i1 = 1.0 / 3.0;
        const float i2 = PI / 16.0;
        const float i3 = 2.0 / 15.0;
        const float i4 = PI / 32.0;
        m0 = 2.0 * (s + cap * i0);
        m2 = 2.0 * (s2 * s / 3.0 + cap * (s2 * i0 + 2.0 * s * cap * i1 + c2 * i2));
        m4 = 2.0 * (s2 * s2 * s * 0.2
            + cap * (s2 * s2 * i0 + 4.0 * s2 * s * cap * i1 + 6.0 * s2 * c2 * i2
                + 4.0 * s * c2 * cap * i3 + c2 * c2 * i4));
        node = sqrt(m4 / m2);
        float u = node > s && cap > 1e-12 ? min((node - s) / cap, 1.0) : 0.0;
        half1 = sqrt(max(1.0 - u * u, 1e-12));
    }
    float side = m2 * m2 / (2.0 * m4);
    w0 = m0 - 2.0 * side;
    sideWeight = side / half1;
}

// LobeStrips.OverTube: computes (weight, integral, stripDir) for a tube light's capsule silhouette (#355), sharing a
// single stripsIntegral3 call between end-on/short disks and side-on tapered stadiums to keep shader code and VGPRs low.
void stripsOverTube(vec3 N, vec3 V, vec3 toCenter, vec3 halfSegment, float radius, float nv, float alpha,
    out float weight, out float integral, out vec3 stripDir)
{
    weight = 0.0;
    integral = 0.0;
    float scale = 1.0 / max(max(max(length(toCenter), length(halfSegment)), radius), 1e-6);
    vec3 c = toCenter * scale;
    vec3 h = halfSegment * scale;
    float r = radius * scale;
    float halfLength = length(h);
    vec3 axis = halfLength > 0.0 ? h / halfLength : vec3(0.0, 1.0, 0.0);
    float along = dot(c, axis);
    vec3 across = c - along * axis;
    float axisDist = length(across);
    bool beside = (along - halfLength) * (along + halfLength) <= 0.0;
    vec3 pMinus = c - h;
    vec3 pPlus = c + h;
    float nearestSq = beside ? axisDist * axisDist : min(dot(pMinus, pMinus), dot(pPlus, pPlus));
    if (nearestSq <= r * r)
    {
        stripDir = normalizedOr(c, N);
        return;
    }

    vec3 middle;
    vec3 stripAlong;
    vec3 stripAcross;
    vec3 twistAxis;
    vec3 alongRate;
    vec3 acrossRate;
    float s;
    bool alongLength;
    if (halfLength <= TubeShortSegmentRatio * r || (!beside && axisDist <= r * (1.0 + 1e-6)))
    {
        vec3 nearP = halfLength <= TubeShortSegmentRatio * r ? c
            : (dot(pMinus, pMinus) <= dot(pPlus, pPlus) ? pMinus : pPlus);
        float d = max(length(nearP), 1e-6);
        stripDir = nearP / d;
        vec3 sum = V + stripDir;
        float sumSq = dot(sum, sum);
        if (sumSq <= 1e-12 || dot(sum, N) <= 1e-6 * sqrt(sumSq))
            return;
        float sine = min(r / d, SphereMaxSine);
        float diskRadius = sine / sqrt(max(1.0 - sine * sine, 1e-12));
        vec3 first;
        vec3 second;
        stripBasis(stripDir, first, second);
        vec3 r1 = stripRate3(N, V, stripDir, first);
        vec3 r2 = stripRate3(N, V, stripDir, second);
        float rateScale = max(max(length(r1), length(r2)), 1e-12);
        vec3 u1 = r1 / rateScale;
        vec3 u2 = r2 / rateScale;
        float a = dot(u1, u1);
        float b = dot(u1, u2);
        float cc = dot(u2, u2);
        float diff = a - cc;
        float disc = sqrt(diff * diff + 4.0 * b * b);
        vec2 v = a >= cc ? vec2(0.5 * (diff + disc), b) : vec2(b, 0.5 * (-diff + disc));
        float lenSq = dot(v, v);
        vec2 fast = lenSq > 1e-24 ? v * inversesqrt(lenSq) : vec2(1.0, 0.0);
        middle = stripDir;
        stripAlong = (first * fast.x + second * fast.y) * diskRadius;
        stripAcross = (-first * fast.y + second * fast.x) * diskRadius;
        twistAxis = vec3(0.0);
        alongRate = (r1 * fast.x + r2 * fast.y) * diskRadius;
        acrossRate = (-r1 * fast.y + r2 * fast.x) * diskRadius;
        s = 0.0;
        alongLength = true;
    }
    else
    {
        vec3 uHat = across / axisDist;
        vec3 vHat = cross(axis, uHat);
        vec3 dcMinus;
        vec3 tipMinus;
        float rMinus;
        tubeEndCap(pMinus, along - halfLength, -1.0, axis, uHat, axisDist, r, dcMinus, tipMinus, rMinus);
        vec3 dcPlus;
        vec3 tipPlus;
        float rPlus;
        tubeEndCap(pPlus, along + halfLength, 1.0, axis, uHat, axisDist, r, dcPlus, tipPlus, rPlus);
        stripDir = normalizedOr(normalizedOr(tipMinus, vec3(0.0)) + normalizedOr(tipPlus, vec3(0.0)), normalizedOr(c, N));
        vec3 sum = V + stripDir;
        float sumSq = dot(sum, sum);
        if (sumSq <= 1e-12 || dot(sum, N) <= 1e-6 * sqrt(sumSq))
            return;
        float dTipM = dot(tipMinus, stripDir);
        float dTipP = dot(tipPlus, stripDir);
        float dDcM = dot(dcMinus, stripDir);
        float dDcP = dot(dcPlus, stripDir);
        if (dTipM <= 1e-2 * length(tipMinus) || dTipP <= 1e-2 * length(tipPlus)
            || dDcM <= 1e-2 * length(dcMinus) || dDcP <= 1e-2 * length(dcPlus))
            return;
        vec3 qTipM = tipMinus / dTipM;
        vec3 qTipP = tipPlus / dTipP;
        vec3 qDcM = dcMinus / dDcM;
        vec3 qDcP = dcPlus / dDcP;
        float aM = rMinus / dDcM;
        float aP = rPlus / dDcP;
        float spanDc = length(qDcP - qDcM);
        s = clamp((spanDc - abs(aM - aP)) / max(spanDc + aM + aP, 1e-12), 0.0, 1.0);
        float aMax = max(aM, aP);
        float wM = mix(aMax, aM, s);
        float wP = mix(aMax, aP, s);

        middle = 0.5 * (qTipM + qTipP);
        vec3 lengthAxis = 0.5 * (qTipP - qTipM);
        vec3 widthAxis = 0.5 * (wM + wP) * vHat;
        twistAxis = 0.5 * (wP - wM) * vHat;
        vec3 lr = stripRate3(N, V, stripDir, lengthAxis);
        vec3 wr = stripRate3(N, V, stripDir, widthAxis);
        alongLength = dot(lr, lr) >= dot(wr, wr);
        stripAlong = alongLength ? lengthAxis : widthAxis;
        stripAcross = alongLength ? widthAxis : lengthAxis;
        alongRate = alongLength ? lr : wr;
        acrossRate = alongLength ? wr : lr;
    }

    vec2 metrics = stripMetricsFromRates3(N, V, middle, stripAlong, stripAcross, alongRate, acrossRate, alpha);
    weight = stripWeight(metrics.x, metrics.y, 1.0);
    if (weight > 0.0)
    {
        float node;
        float half1;
        float w0;
        float sideWeight;
        stadiumQuadrature(s, alongLength, node, half1, w0, sideWeight);
        integral = stripsIntegral3(N, V, stripDir, middle, stripAlong, stripAcross, twistAxis,
            nv, alpha, node, half1, w0, sideWeight);
    }
}

// MaterialSample.StripsSpecular: the strips' ∫ D Vis n·l dω times F and the energy compensation toward L.
vec3 stripsSpecular(SurfaceLobes lobes, vec3 N, vec3 V, vec3 L, float integral)
{
    vec3 H = halfVectorOf(L, V, N);
    return schlickFresnel(lobes.f0, dot(V, H)) * energyCompensation(lobes) * integral;
}

// MaterialSample's shine of a sphere light per unit irradiance (ARCHITECTURE.md, "Sized lights"): the lobe integrated
// over the sphere's disk in strips, and where the sphere is wide next to the lobe near its core, W times sphereLtcShare,
// each over π sin² ϕ, as the sphere's face radiance is its irradiance over π sin² ϕ. stripWeight blends the two (#328).
vec3 sphereSpecular(ShadingInput s, SurfaceLobes lobes, vec3 V, vec3 L, float lightSine)
{
    float sine = min(lightSine, SphereMaxSine);
    float radius = sine / sqrt(max(1.0 - sine * sine, 1e-12));
    if (dot(s.normal, L) > 2.0 * radius && stripIsPoint(s.normal, V, L, radius, lobes.alpha))
        return specularResponse(lobes, s.normal, V, L);
    // Run LTC first so no StripLens overlaps with sphereLtcShare; only (share, clearance) survive into stripsOverDisk.
    float clearance;
    float share = sphereLtcShare(s.normal, V, L, sine, ltcAt(lobes.NdotV, flooredRoughness(s.roughness)), clearance);
    float weight;
    float integral;
    stripsOverDisk(s.normal, V, L, radius, lobes.NdotV, lobes.alpha, clearance, weight, integral);
    vec3 result = vec3(0.0);
    if (weight < 1.0)
        result = specularWeight(lobes) * share * (1.0 - weight);
    if (weight > 0.0)
        result += stripsSpecular(lobes, s.normal, V, L, integral) * weight;
    return result / (PI * sine * sine);
}

// MaterialSample.ReflectedTerms: f · max(N·L, 0) in its two parts, c_diff / π · (N·L) toward the light's center, and the
// shine of the sphere light: a point light's lobe, or sphereSpecular for a light of a sine of at least SphereMinSine. A
// sphere above the horizon gives the irradiance of a point at its center (Karis 2013, p. 15), so only the specular part
// sees the light's size.
DirectTerms surfaceResponse(ShadingInput s, SurfaceLobes lobes, vec3 V, vec3 L, float lightSine)
{
    vec3 N = s.normal;
    float NdotL = dot(N, L);
    DirectTerms terms;
    if (NdotL <= 0.0)
    {
        terms.diffuse = vec3(0.0);
        terms.specular = vec3(0.0);
        return terms;
    }
    terms.diffuse = lobes.diffuseColor / PI * NdotL;
    terms.specular = lightSine >= SphereMinSine ? sphereSpecular(s, lobes, V, L, lightSine)
                                                : specularResponse(lobes, N, V, L);
    return terms;
}

// The radiance toward V per unit irradiance from direction L: a fiber's if `fiber`, else a surface's. `fiber` must be
// whether s shades as hair, which directLight alone decides and modelLight passes on (see directLight). lightSine is
// the sine of the light's angular radius (lightSineAt); a fiber shades every light as a point.
DirectTerms respond(bool fiber, ShadingInput s, SurfaceLobes lobes, vec3 V, vec3 L, float lightSine)
{
    return fiber ? hairResponse(s, lobes, V, L) : surfaceResponse(s, lobes, V, L, lightSine);
}

// Whether a light from L reaches the point at all, before its shadows: a fiber takes light from every side, a surface
// only from the side that both its normals face. geometricNdotL is the cosine of s.geometricNormal with L. A normal map
// can tilt the shading normal toward a light on a surface that itself faces away; that surface is in its own shadow.
// `fiber` as in respond. modelLight relies on the surface's rule: it passes a surface's geometric normal to the shadow
// lookups unturned, which lightVisibility takes only facing the light.
bool takesLight(bool fiber, ShadingInput s, vec3 L, float geometricNdotL)
{
    return fiber || (dot(s.normal, L) > 0.0 && geometricNdotL > 0.0);
}

// TubeView in C#: a tube light's capsule seen from a shaded point, per unit of its face radiance (ARCHITECTURE.md, "Tube
// lights"). The side counts as a line whose elements show the cylinder's width 2R sin ψ, and the two ends as half
// spheres at the segment's ends. Its solid angle Ω, in sr, is the scalar irradiance over the face radiance, which the
// specular part takes. Its cosine vector, in sr, is the vector irradiance over the face radiance: N · it is the
// irradiance on a surface of normal N where the whole capsule lies above it, which the diffuse part takes.
struct TubeView
{
    float solidAngle;
    vec3 cosineVector;
};

// The capsule around the segment from toCenter − halfSegment to toCenter + halfSegment, relative to the shaded point, in
// m, of `radius`, at least NearestDistance.
TubeView tubeView(vec3 toCenter, vec3 halfSegment, float radius)
{
    float halfLength = length(halfSegment);
    vec3 axis = halfLength > 0.0 ? halfSegment / halfLength : vec3(0.0, 1.0, 0.0);
    float along = dot(toCenter, axis);
    vec3 across = toCenter - along * axis;
    float axisDistance = length(across);
    // A point beside the segment and inside the capsule counts as on its surface, where the line's light is the side's
    // πL. Beyond an end the floor only keeps the angle's division finite, so the side's light falls to 0 on the axis.
    bool beside = (along - halfLength) * (along + halfLength) <= 0.0;
    float floored = max(axisDistance, beside ? radius : 1e-20);
    vec3 inward = axisDistance > 0.0 ? across / axisDistance : vec3(0.0);
    float near = along - halfLength;
    float far = along + halfLength;
    float nearSq = floored * floored + near * near;
    float farSq = floored * floored + far * far;
    // The angle between the directions to the two ends, without the cancellation of two arctangents. Its x is above 0
    // wherever its y is 0: beside the segment the floor keeps `floored` above 0, and beyond an end near · far is.
    float angle = atan(floored * (far - near), floored * floored + near * far);
    TubeView view;
    float nearDistance = sqrt(nearSq);
    float farDistance = sqrt(farSq);
    // Beyond an end the sines of the two ends lie close: their difference without the cancellation.
    view.solidAngle = beside
        ? 2.0 * radius / floored * (far / farDistance - near / nearDistance)
        : 2.0 * radius * floored * (far * far - near * near)
            / ((far * nearDistance + near * farDistance) * nearDistance * farDistance);
    view.cosineVector = radius * (inward * (angle / floored + far / farSq - near / nearSq)
        - axis * (floored * (1.0 / farSq - 1.0 / nearSq)));
    float halfSphere = 0.5 * PI * radius * radius;
    for (int end = -1; end <= 1; end += 2)
    {
        vec3 toEnd = toCenter + float(end) * halfSegment;
        float share = halfSphere / max(dot(toEnd, toEnd), radius * radius);
        view.solidAngle += share;
        view.cosineVector += normalizedOr(toEnd, vec3(0.0)) * share;
    }
    return view;
}

// RectView.SolidAngle: Ω, the solid angle in sr of a rectangle light's face centered toCenter from the shaded point with
// the half sides halfWidth and halfHeight, whose cross product points to its front, or 0 behind the face. Only a lit puff
// takes it: a surface's and a fiber's sums integrate the face radiance over the face themselves. The triangles
// (c0, c1, c2) and (c0, c2, c3) of Van Oosterom and Strackee each have the triple product 4 · height. The corners are
// taken in units of the center's distance, where Ω is the same and no product overflows.
float rectSolidAngle(vec3 toCenter, vec3 halfWidth, vec3 halfHeight)
{
    float scale = 1.0 / max(length(toCenter), 1e-6);
    vec3 c = toCenter * scale;
    vec3 w = halfWidth * scale;
    vec3 h = halfHeight * scale;
    // The point's height over the face's plane, times the half sides' lengths: in front where it is above 0.
    float height = -dot(c, cross(w, h));
    if (height <= 0.0)
        return 0.0;
    vec3 c0 = c - w - h;
    vec3 c1 = c - w + h;
    vec3 c2 = c + w + h;
    vec3 c3 = c + w - h;
    float l0 = length(c0);
    float l1 = length(c1);
    float l2 = length(c2);
    float l3 = length(c3);
    float first = l0 * l1 * l2 + dot(c0, c1) * l2 + dot(c0, c2) * l1 + dot(c1, c2) * l0;
    float second = l0 * l2 * l3 + dot(c0, c2) * l3 + dot(c0, c3) * l2 + dot(c2, c3) * l0;
    // atan's y is above 0, so it is defined for every x.
    return 2.0 * (atan(4.0 * height, first) + atan(4.0 * height, second));
}

// RectView.EdgeVector: θ n̂ of the arc from the unit direction a to the unit direction b, its angle times the unit normal
// of its plane; zero for an arc of no length, between opposite directions and when a or b is zero. θ / sin θ comes from
// Hill and Heitz's rational fit (Hill and Heitz 2016, "Real-Time Area Lighting: a Journey from Research to Production"),
// within 2·10⁻⁶ of it at every angle, with no arctangent. Past π / 2 it takes sin θ from the cross product, which keeps
// it exact near π, where 1 − cos² θ loses it in rounding.
vec3 edgeVector(vec3 a, vec3 b)
{
    vec3 normal = cross(a, b);
    float x = dot(a, b);
    float y = abs(x);
    // θ / sin θ / (2π) at the angle of cosine y, at most π / 2.
    float fit = (0.8543985 + (0.4965155 + 0.0145206 * y) * y) / (3.4175940 + (4.1616724 + y) * y);
    // Past π / 2, θ / sin θ = π / sin θ − (π − θ) / sin(π − θ). The floor keeps the division finite where the normal is
    // zero, and so is the product.
    float thetaOverSineOverTwoPi = x > 0.0 ? fit : 0.5 / max(length(normal), 1e-30) - fit;
    return normal * (2.0 * PI * thetaOverSineOverTwoPi);
}

// RectView.CutCosine: ∫ max(ω_z, 0) dω over the convex quad q seen from the origin, in sr: Lambert's edge sum over its
// part above z = 0. The cut leaves at most one way out and one way back in, which the horizon's arc joins. The quad winds
// clockwise about the direction from the origin toward it, so the sum is above 0.
float cutCosine(vec3 q[4])
{
    // The directions of the corners: a crossing between two of them lies on their arc, so it keeps the cut exact. A corner
    // that rounds to the origin adds no edge.
    for (int i = 0; i < 4; i++)
        q[i] = normalizedOr(q[i], vec3(0.0));
    float sum = 0.0;
    vec3 exitPoint = vec3(0.0);
    vec3 entryPoint = vec3(0.0);
    bool cut = false;
    for (int i = 0; i < 4; i++)
    {
        vec3 a = q[i];
        vec3 b = q[(i + 1) & 3];
        bool aAbove = a.z >= 0.0;
        bool bAbove = b.z >= 0.0;
        if (aAbove && bAbove)
            sum += edgeVector(a, b).z;
        else if (aAbove || bAbove)
        {
            // The signs of a.z and b.z differ, so the division is finite.
            vec3 crossing = normalizedOr(mix(a, b, a.z / (a.z - b.z)), vec3(0.0));
            cut = true;
            if (aAbove)
            {
                sum += edgeVector(a, crossing).z;
                exitPoint = crossing;
            }
            else
            {
                sum += edgeVector(crossing, b).z;
                entryPoint = crossing;
            }
        }
    }
    if (cut)
        sum += edgeVector(exitPoint, entryPoint).z;
    return max(0.5 * sum, 0.0);
}

// TubeView.Clip: streaming Lambert edge sum over a convex spherical polygon in LTC space, clipped to z >= 0 (#355).
// Horizon crossings lie on z = 0, so exitPoint and entryPoint store only xy. A single edge-clipping site keeps code
// size and VGPRs low so direct.frag stays at 96 VGPRs (16 waves/SIMD on RADV).
struct TubeClip
{
    vec3 first;
    vec3 prev;
    vec2 exitPoint;
    vec2 entryPoint;
    float sum;
    bool hasFirst;
    bool cut;
};

void tubeClipEdge(inout TubeClip clip, vec3 a, vec3 b)
{
    bool aAbove = a.z >= 0.0;
    bool bAbove = b.z >= 0.0;
    if (!aAbove && !bAbove)
        return;
    vec3 e0 = a;
    vec3 e1 = b;
    if (aAbove != bAbove)
    {
        vec3 crossing = normalizedOr(mix(a, b, a.z / (a.z - b.z)), vec3(0.0));
        clip.cut = true;
        if (aAbove)
        {
            e1 = crossing;
            clip.exitPoint = crossing.xy;
        }
        else
        {
            e0 = crossing;
            clip.entryPoint = crossing.xy;
        }
    }
    clip.sum += edgeVector(e0, e1).z;
}

// TubeView.LtcShare: ∫ D dω of the lobe's LTC over the capsule's silhouette, cut at the LTC's own horizon (#355).
// Reads the tube from lights[index] inside each cap iteration and fetches ltcAt per cap so cLoc, hLoc, r and inverse
// stay dead across the inner arc loop, keeping direct.frag at 96 VGPRs (16 waves/SIMD on RADV).
float tubeLtcShare(uint index, vec3 position, vec3 N, vec3 V, float nv, float roughness)
{
    bool singleDisk;
    {
        GpuLight light = lights[index];
        vec3 toCenter = light.positionReach.xyz - position;
        vec3 halfSegment = light.directionCosOuter.xyz;
        float radius = max(light.spotRadius.y, NearestDistance);
        float scale = 1.0 / max(max(max(length(toCenter), length(halfSegment)), radius), 1e-6);
        vec3 c = toCenter * scale;
        vec3 h = halfSegment * scale;
        float r = radius * scale;
        float halfLength = length(h);
        vec3 axis = halfLength > 0.0 ? h / halfLength : vec3(0.0, 1.0, 0.0);
        float along = dot(c, axis);
        vec3 across = c - along * axis;
        float axisDist = length(across);
        bool beside = (along - halfLength) * (along + halfLength) <= 0.0;
        vec3 pMinus = c - h;
        vec3 pPlus = c + h;
        float nearestSq = beside ? axisDist * axisDist : min(dot(pMinus, pMinus), dot(pPlus, pPlus));
        if (nearestSq <= r * r)
            return 1.0;
        singleDisk = halfLength <= TubeShortSegmentRatio * r || (!beside && axisDist <= r * (1.0 + 1e-6));
    }

    TubeClip clip;
    clip.first = vec3(0.0);
    clip.prev = vec3(0.0);
    clip.exitPoint = vec2(0.0);
    clip.entryPoint = vec2(0.0);
    clip.sum = 0.0;
    clip.hasFirst = false;
    clip.cut = false;

    int capCount = singleDisk ? 1 : 2;
    [[dont_unroll]]
    for (int cap = 0; cap < capCount; cap++)
    {
        vec3 center;
        vec3 axisA;
        vec3 axisB;
        float phiStart;
        float span;
        {
            GpuLight light = lights[index];
            vec3 toCenter = light.positionReach.xyz - position;
            vec3 halfSegment = light.directionCosOuter.xyz;
            float radius = max(light.spotRadius.y, NearestDistance);
            float scale = 1.0 / max(max(max(length(toCenter), length(halfSegment)), radius), 1e-6);
            vec3 first;
            vec3 second;
            ltcFrame(N, V, first, second);
            vec3 cLoc = vec3(dot(toCenter, first), dot(toCenter, second), dot(toCenter, N)) * scale;
            vec3 hLoc = vec3(dot(halfSegment, first), dot(halfSegment, second), dot(halfSegment, N)) * scale;
            float r = radius * scale;
            vec4 inverse = ltcAt(nv, roughness);
            float halfLength = length(hLoc);
            if (singleDisk)
            {
                vec3 pMinus = cLoc - hLoc;
                vec3 pPlus = cLoc + hLoc;
                vec3 nearP = halfLength <= TubeShortSegmentRatio * r ? cLoc
                    : (dot(pMinus, pMinus) <= dot(pPlus, pPlus) ? pMinus : pPlus);
                float d = max(length(nearP), 1e-6);
                vec3 dir = nearP / d;
                float sine = min(r / d, SphereMaxSine);
                float cosine = sqrt(1.0 - sine * sine);
                vec3 uAx;
                vec3 vAx;
                stripBasis(dir, uAx, vAx);
                center = ltcMap(inverse, dir * (cosine * cosine));
                axisA = ltcMap(inverse, uAx * (sine * cosine));
                axisB = ltcMap(inverse, vAx * (sine * cosine));
                phiStart = 0.0;
                span = 2.0 * PI;
            }
            else
            {
                vec3 axis = hLoc / halfLength;
                float along = dot(cLoc, axis);
                vec3 across = cLoc - along * axis;
                float axisDist = length(across);
                vec3 uHat = across / axisDist;
                vec3 vHat = cross(axis, uHat);
                float sinAxis = r / axisDist;
                float cosAxis = sqrt(max(1.0 - sinAxis * sinAxis, 0.0));
                float sigma = cap == 0 ? 1.0 : -1.0;
                vec3 pEnd = cLoc + sigma * hLoc;
                float zEnd = along + sigma * halfLength;
                float dEnd = max(length(pEnd), 1e-6);
                float sinE = min(r / dEnd, SphereMaxSine);
                float cosE = sqrt(1.0 - sinE * sinE);
                float rEnd = r * cosE;
                vec3 eHat = (axis * axisDist - uHat * zEnd) * (sigma / dEnd);
                float sinA = max(r * cosAxis / max(rEnd, 1e-12), 0.0);
                float cosA = sigma * r * zEnd / max(axisDist * dEnd * cosE, 1e-12);
                float alpha = stripAtanPos(sinA, cosA);
                center = ltcMap(inverse, pEnd * (cosE * cosE));
                axisA = ltcMap(inverse, eHat * rEnd);
                axisB = ltcMap(inverse, vHat * rEnd);
                phiStart = cap == 0 ? alpha : -alpha;
                span = -2.0 * phiStart;
            }
        }

        float spanAbs = abs(span);
        int segments = clamp(int(ceil(spanAbs / TubeCapStep)), 2, 16);
        float dphi = spanAbs / float(segments);
        float rho = 1.0;
        if (dphi > 1e-5)
        {
            float target = spanAbs / max(sin(dphi), 1e-12);
            int km2 = segments - 2;
            rho = km2 == 0 ? 0.5 * target : (-1.0 + sqrt(1.0 + float(km2) * target)) / float(km2);
        }

        int seg = -1;
        float curT = 0.0;
        [[dont_unroll]]
        for (int iter = 0; iter < 96; iter++)
        {
            vec3 uNext;
            if (seg < 0)
            {
                uNext = normalizedOr(center + cos(phiStart) * axisA + sin(phiStart) * axisB, vec3(0.0));
                seg = 0;
            }
            else
            {
                if (seg >= segments)
                    break;
                float aPhi = phiStart + span * (float(seg) / float(segments));
                float bPhi = phiStart + span * (float(seg + 1) / float(segments));
                float endRad = (seg + 1 == segments) ? 1.0 : rho;
                float dt = 1.0 - curT;
                float phi = aPhi + (bPhi - aPhi) * (curT + dt);
                uNext = normalizedOr(center + endRad * (cos(phi) * axisA + sin(phi) * axisB), vec3(0.0));
                [[dont_unroll]]
                for (int halve = 0; halve < 6 && dt > 1.0 / 64.0 && dot(clip.prev, uNext) < TubeChordDot; halve++)
                {
                    dt *= 0.5;
                    phi = aPhi + (bPhi - aPhi) * (curT + dt);
                    uNext = normalizedOr(center + (cos(phi) * axisA + sin(phi) * axisB), vec3(0.0));
                }
                curT += dt;
                if (curT >= 1.0 - 1e-6)
                {
                    seg++;
                    curT = 0.0;
                }
            }
            if (!clip.hasFirst)
            {
                clip.first = uNext;
                clip.prev = uNext;
                clip.hasFirst = true;
            }
            else
            {
                tubeClipEdge(clip, clip.prev, uNext);
                clip.prev = uNext;
            }
        }
    }
    if (!clip.hasFirst)
        return 0.0;
    tubeClipEdge(clip, clip.prev, clip.first);
    if (clip.cut)
        clip.sum += edgeVector(vec3(clip.exitPoint, 0.0), vec3(clip.entryPoint, 0.0)).z;
    return max(0.5 * clip.sum, 0.0) / PI;
}

// The path from a surface point to a light of the list, before its shadows. lightIrradiance gives its first part: the
// light's irradiance there, or a rectangle's face radiance, the direction of its diffuse light with that light's share and
// a tube's solid angle, L the unit direction toward the light's center and d its distance, and the inputs of a tube's or a
// rectangle's response. lightPath gives the rest, what its shadow lookup takes: the geometric normal turned toward the
// light and the sine of its angle with L.
struct LightPath
{
    // In W/m² per channel, or a rectangle's face radiance in W/(m²·sr) per channel, which its response integrates over
    // its face.
    vec3 irradiance;
    vec3 cosine;
    float solidAngle;
    vec3 L;
    float d;
    // From the shaded point to the light's center, in m.
    vec3 toCenter;
    // A rectangle's half width and half height, in m. Only a rectangle with some irradiance sets them.
    vec3 halfWidth;
    vec3 halfHeight;
    vec3 shadowNormal;
    float sinTheta;
};

// The first part of the path from `position` to the light at `index` of the list (LightPath). Its irradiance in W/m² per
// channel is color × intensity over max(d², R², NearestDistance²), times the window of Karis 2013 to the reach and a
// spot light's cone, and the air's tint for the atmosphere's sun, the light at frame.counts.y, at most IrradianceLimit.
// 0 at or beyond the reach. A tube light sends its scalar irradiance instead: its face radiance times its solid angle,
// with the window of its reach from its segment. A rectangle light sends its face radiance, with the window of its reach
// from its face, and none behind its face: its response, or a puff's solid angle, integrates it over the face. `tinted`
// may be false only when frame.counts.y is NoAirSun: a constant false leaves the tint's code out of the caller's loop. L
// is zero when the position is at the light's center. `cosine` is the direction of the diffuse light times its share of
// the irradiance: L, or a tube's cosine vector over its solid angle, `solidAngle`, which is 0 for every other light. A
// rectangle keeps L: rectResponse cuts its face itself. `shape` must be the light's shapeOf: a constant leaves the other
// shapes' code out of the caller's loop.
void lightIrradiance(uint index, bool tinted, uint shape, vec3 position, out LightPath p)
{
    GpuLight light = lights[index];
    p.toCenter = light.positionReach.xyz - position;
    // Finite: a kept light lies within 2^62 m of the eye, and so does every shaded point.
    float distanceSq = dot(p.toCenter, p.toCenter);
    // The floor keeps inversesqrt finite at the light's center, where L becomes zero.
    float inverseDistance = inversesqrt(max(distanceSq, 1e-8));
    p.L = p.toCenter * inverseDistance;
    p.d = distanceSq * inverseDistance;
    p.cosine = p.L;
    p.solidAngle = 0.0;
    p.irradiance = vec3(0.0);
    float reach = light.positionReach.w;
    float radius = light.spotRadius.y;
    float falloff;
    if (shape == RectShape)
    {
        // SceneBatcher.Shines keeps a rectangle with sides of at least 1 µm, so the squares of its half sides are normal
        // floats.
        vec3 halfWidth = light.directionCosOuter.xyz;
        vec3 halfHeight = light.halfHeight.xyz;
        float widthSq = dot(halfWidth, halfWidth);
        float heightSq = dot(halfHeight, halfHeight);
        // From the point to the face's nearest point: the center moved toward the point along each side, at most a half
        // side.
        vec3 toNearest = p.toCenter - clamp(dot(p.toCenter, halfWidth) / widthSq, -1.0, 1.0) * halfWidth
            - clamp(dot(p.toCenter, halfHeight) / heightSq, -1.0, 1.0) * halfHeight;
        float nearestSq = dot(toNearest, toNearest);
        // The reach holds the face: its peak intensity's reach from the face, plus half its diagonal.
        float faceReach = max(reach - sqrt(widthSq + heightSq), 0.0);
        if (nearestSq >= faceReach * faceReach)
            return;
        // A quarter of the face's area along its front.
        float halfWidthLength = sqrt(widthSq);
        float halfHeightLength = sqrt(heightSq);
        vec3 front = cross(halfWidth / halfWidthLength, halfHeight / halfHeightLength);
        // Behind the face, or in its plane, where it fills no solid angle: the point's height over the plane, times the
        // half sides' lengths, is not above 0.
        if (dot(p.toCenter, front) >= 0.0)
            return;
        float ratio = nearestSq / (faceReach * faceReach);
        float window = clamp(1.0 - ratio * ratio, 0.0, 1.0);
        p.halfWidth = halfWidth;
        p.halfHeight = halfHeight;
        // The peak intensity over the face's area is its face radiance.
        falloff = window * window / (4.0 * halfWidthLength * halfHeightLength);
    }
    else if (shape == TubeShape)
    {
        // GpuLight.From gives a tube a half segment longer than 10^−6 m, so its square is above 0.
        vec3 halfSegment = light.directionCosOuter.xyz;
        float halfLengthSq = dot(halfSegment, halfSegment);
        float halfLength = sqrt(halfLengthSq);
        vec3 toNearest = p.toCenter - clamp(dot(p.toCenter, halfSegment) / halfLengthSq, -1.0, 1.0) * halfSegment;
        float nearestSq = dot(toNearest, toNearest);
        // The reach holds the segment: its peak intensity's reach from the segment, plus half its length.
        float segmentReach = max(reach - halfLength, 0.0);
        if (nearestSq >= segmentReach * segmentReach)
            return;
        float ratio = nearestSq / (segmentReach * segmentReach);
        float window = clamp(1.0 - ratio * ratio, 0.0, 1.0);
        float tubeRadius = max(radius, NearestDistance);
        TubeView view = tubeView(p.toCenter, halfSegment, tubeRadius);
        p.solidAngle = view.solidAngle;
        p.cosine = view.cosineVector / max(view.solidAngle, 1e-30);
        // The peak intensity over the area that the capsule shows across its segment is its face radiance.
        falloff = window * window * view.solidAngle
            / (4.0 * tubeRadius * halfLength + PI * tubeRadius * tubeRadius);
    }
    else
    {
        // Before the division by reach², which is then above distanceSq ≥ 0.
        if (distanceSq >= reach * reach)
            return;
        float ratio = distanceSq / (reach * reach);
        float window = clamp(1.0 - ratio * ratio, 0.0, 1.0);
        falloff = window * window / max(distanceSq, max(radius * radius, NearestDistance * NearestDistance));
        if (light.intensityKind.w == SpotKind)
            // Cone.Of keeps cos(inner) above cos(outer), so the edges of smoothstep differ.
            falloff *= smoothstep(light.directionCosOuter.w, light.spotRadius.x, dot(-p.L, light.directionCosOuter.xyz));
    }
    vec3 intensity = light.intensityKind.rgb;
    // Tint precedes the bounded falloff product, so the irradiance cap still applies after the atmosphere.
    if (tinted && index == frame.counts.y)
        intensity *= sunTintAt(position);
    p.irradiance = exposed(intensity, falloff, IrradianceLimit);
}

// sin ϕ of the angular radius ϕ of `light` at distance d from its center: R / d, at most 1 inside its sphere. The floor
// of d keeps the division finite at the center. 0 for a light of radius 0.
float lightSineAt(GpuLight light, float d)
{
    return min(light.spotRadius.y / max(d, 1e-6), 1.0);
}

// The share of `light` that its shadow slot lets through at `position`, by the rule of shadowMaps. L is the unit
// direction toward the light and d its distance. geometricNormal is the surface that the shadow maps see, turned toward
// the light, and sinTheta the sine of its angle with L: 1 for a hair card edge-on to the light.
// The impostor capture, ShadowMapsNone, takes the far shadows alone with weight 1, and no tiles.
float lightVisibility(GpuLight light, vec3 position, vec3 L, float d, vec3 geometricNormal, float sinTheta,
    uint shadowMaps)
{
#ifdef TERTIUS_RAY_SHADOWS
    if (shadowMaps == ShadowMapsRays)
        return rayLightVisibility(light, position, L, d, geometricNormal, sinTheta);
#endif
    uint slot = light.shadow.x;
    if (slot == NoSlot)
        return 1.0;
    if (slot == AtlasTilesSlot)
        return shadowMaps == ShadowMapsNone ? 1.0 : tileShadow(light, position, L, d, geometricNormal, sinTheta);
    if (slot == LocalRayShadowSlot)
        return shadowMaps == ShadowMapsNone ? 1.0 : localRayShadow(light, position, L, d, geometricNormal);
    // The exact angle of a sphere, also inside it.
    float angularRadius = asin(lightSineAt(light, d));
    if (slot == FarShadowsOnlySlot || shadowMaps == ShadowMapsNone)
        return farShadowVisibility(position, L, angularRadius, light.occluders, 1.0);
    uint set = light.shadow.y;
    if (shadowMaps == ShadowMapsMainView)
    {
        float visibility = farShadowVisibility(position, L, angularRadius, light.occluders, beyondShadowMaps(position));
        if (visibility > 0.0)
            visibility *= raySunShadowsOn() ? sunRayShadow(set, position, L, d, geometricNormal)
                                            : cascadeShadow(set, position, geometricNormal, sinTheta);
        return visibility;
    }
    float visibility = farShadowVisibility(position, L, angularRadius, light.occluders, beyondShadowMapsHolding(set, position));
    if (visibility > 0.0)
        visibility *= raySunShadowsOn() ? sunRayShadow(set, position, L, d, geometricNormal)
                                        : cascadeShadowHolding(set, position, geometricNormal, sinTheta);
    return visibility;
}

// The ambient light that a surface point sends toward the eye, before ambient occlusion, in two terms: the diffuse
// color times the incoming diffuse light, and the specular weight times the incoming specular light.
struct AmbientTerms
{
    vec3 diffuse;
    vec3 specular;
};

// The hemisphere as the ambient source: the diffuse term by the normal's sky share, the specular term by the lobe's.
AmbientTerms hemisphereAmbient(ShadingInput s, SurfaceLobes lobes)
{
    vec3 ground = frame.ambientGround.rgb;
    vec3 sky = frame.ambientSky.rgb;
    AmbientTerms terms;
    terms.diffuse = lobes.diffuseColor * mix(ground, sky, s.skyFraction);
    terms.specular = specularWeight(lobes) * mix(ground, sky, s.lobeSkyFraction);
    return terms;
}

// d: the specular dominant direction of the lobe of roughness r₀ about the shading normal, toward which it reflects the
// ambient light.
vec3 ambientSpecularDirection(vec3 normal, float roughness, vec3 V)
{
    float floored = flooredRoughness(roughness);
    return specularDominantDirection(normal, reflect(-V, normal), floored * floored);
}

// d of the surface's lobe.
vec3 ambientSpecularDirection(ShadingInput s, vec3 V)
{
    return ambientSpecularDirection(s.normal, s.roughness, V);
}

// The map as the ambient source: the diffuse term from the irradiance at the normal, the specular term from the
// specular map and the reflected stars at d.
AmbientTerms environmentAmbient(ShadingInput s, SurfaceLobes lobes, vec3 V)
{
    AmbientTerms terms;
    terms.diffuse = lobes.diffuseColor * environmentDiffuse(s.map, s.normal);
    vec3 incoming = environmentSpecular(
        s.map, s.position, ambientSpecularDirection(s, V), s.geometricNormal,
        flooredRoughness(s.roughness), s.reflectionFootprint);
    terms.specular = specularWeight(lobes) * incoming;
    return terms;
}

// A forward surface's own light as the ambient source (forward_light.glsl, issues #261 and #383): the diffuse term from
// its object's middle probe's harmonics' irradiance at the normal, the specular term from the cells around d of the
// probes of its object's lattice around the surface point. With the map, the cells hold the
// stars' mean where their rays left the ray scene (missRadiance), so the reflection swaps in the stars that its lobe
// resolves at the pixel's footprint, as the map's reflection adds them. Without the map, a miss holds no stars.
AmbientTerms ownLightAmbient(ShadingInput s, SurfaceLobes lobes, vec3 V)
{
    ForwardObject o = ownObject(s.ownLight);
    vec3 c[9];
    ownHarmonics(o.middleProbe, c);
    AmbientTerms terms;
    terms.diffuse = lobes.diffuseColor * harmonicIrradiance(c, s.normal);
    vec3 d = ambientSpecularDirection(s, V);
    vec4 reflection = ownReflection(o, s.position, c, d, lobes.alpha);
    vec3 stars = environmentMapOn
        ? reflectedStars(d, starWidth(s.reflectionFootprint, lobes.alpha)) - starMeanRadiance(d)
        : vec3(0.0);
    terms.specular = specularWeight(lobes) * max(reflection.rgb + reflection.a * stars, vec3(0.0));
    return terms;
}

// The ambient light of a surface point in its two terms, with every direction open: a forward surface's own light while
// the forward light pass runs, else the frame's ambient source, the map while it is on and the hemisphere while it is
// off (https://github.com/alexispurslane/tertius/wiki/environment-map, "The one source of the ambient light").
// ambientLight reads the ambient light only through this function. V points from the surface to the eye.
AmbientTerms ambientTerms(ShadingInput s, SurfaceLobes lobes, vec3 V)
{
    if (s.ownLight != NoForwardLight && ownLightOn())
        return ownLightAmbient(s, lobes, V);
    return environmentMapOn ? environmentAmbient(s, lobes, V) : hemisphereAmbient(s, lobes);
}

// The ambient light reflected toward the eye: both terms of ambientTerms.
vec3 ambientLight(ShadingInput s, SurfaceLobes lobes, vec3 V)
{
    AmbientTerms terms = ambientTerms(s, lobes, V);
    return terms.diffuse + terms.specular;
}

// Whether a view keeps a light of the list (https://github.com/alexispurslane/tertius/wiki/environment-map, decision 20): the main view the lights whose
// reach touches its frustum, and a face of map i the lights whose map is at most i
// (https://github.com/alexispurslane/tertius/wiki/environment-maps-per-frame, decision 13).
bool viewKeeps(uint view, GpuLight light)
{
    return view == MainView ? light.inMainView != 0u : light.map <= view;
}

// The shape of `light` by its kind: RectShape, TubeShape, or PointShape for a point or a spot light.
uint shapeOf(GpuLight light)
{
    float kind = light.intensityKind.w;
    return kind == RectKind ? RectShape : kind == TubeKind ? TubeShape : PointShape;
}

// Whether some corner of the rectangle of path p lies above the plane through the shaded point with the normal n: then
// some part of the face does, because the face is convex.
bool rectAbove(vec3 n, LightPath p)
{
    return dot(n, p.toCenter) + abs(dot(n, p.halfWidth)) + abs(dot(n, p.halfHeight)) > 0.0;
}

// The path from a surface point to light `index`, or false where the point takes none of its light. `fiber` as in respond,
// `tinted` and `shape` as in lightIrradiance. The point takes the light that arrives along its diffuse direction, which is
// L but for a tube, and a surface takes a rectangle's light where some of its face lies above both of its horizons. A
// surface's geometric normal faces every point light that it takes (takesLight), so only a fiber's turns, or a surface's
// toward the middle of a tube that it takes from beyond its horizon. The sine of the angle to the light is the same on
// both sides of a card.
bool lightPath(uint index, bool fiber, bool tinted, uint shape, ShadingInput s, out LightPath p)
{
    lightIrradiance(index, tinted, shape, s.position, p);
    if (p.irradiance == vec3(0.0))
        return false;
    bool takes = shape == RectShape
        ? fiber || rectAbove(s.normal, p) && rectAbove(s.geometricNormal, p)
        : takesLight(fiber, s, p.cosine, dot(s.geometricNormal, p.cosine));
    if (!takes)
        return false;
    float geometricNdotL = dot(s.geometricNormal, p.L);
    p.shadowNormal = geometricNdotL < 0.0 ? -s.geometricNormal : s.geometricNormal;
    p.sinTheta = sqrt(max(1.0 - geometricNdotL * geometricNdotL, 0.0));
    return true;
}

// The share of light `index` that its shadows let through at a point, along the path that lightPath gave there.
float pathVisibility(uint index, LightPath p, vec3 position, uint shadowMaps)
{
    return lightVisibility(lights[index], position, p.L, p.d, p.shadowNormal, p.sinTheta, shadowMaps);
}

// MaterialSample.TubeTerms specular part per unit of the tube's scalar irradiance (#355): the lobe integrated over
// the capsule's silhouette via its LTC, blended with lobe strips in the grazing tail, each divided by p.solidAngle.
vec3 tubeSpecular(uint index, ShadingInput s, SurfaceLobes lobes, vec3 V, LightPath p)
{
    vec3 N = s.normal;
    float weight;
    float integral;
    vec3 stripDir;
    {
        GpuLight light = lights[index];
        vec3 halfSegment = light.directionCosOuter.xyz;
        float tubeRadius = max(light.spotRadius.y, NearestDistance);
        float halfLength = length(halfSegment);
        if (p.d > 1e-6 && dot(N, p.toCenter) > abs(dot(N, halfSegment)) + 2.0 * tubeRadius)
        {
            float extent = (halfLength + tubeRadius) / p.d;
            if (stripIsPoint(N, V, p.L, extent, lobes.alpha))
                return specularResponse(lobes, N, V, p.L);
        }
        stripsOverTube(N, V, p.toCenter, halfSegment, tubeRadius, lobes.NdotV, lobes.alpha,
            weight, integral, stripDir);
    }
    vec3 result = weight > 0.0 ? stripsSpecular(lobes, N, V, stripDir, integral) * weight : vec3(0.0);
    if (weight < 1.0)
    {
        float share = tubeLtcShare(index, s.position, N, V, lobes.NdotV, flooredRoughness(s.roughness));
        result += specularWeight(lobes) * (share * (1.0 - weight));
    }
    return result / max(p.solidAngle, 1e-30);
}

// MaterialSample.TubeTerms per unit of the tube's scalar irradiance: c_diff / π · (N · cosine), and the specular
// response through the lobe's LTC blended with lobe strips (ARCHITECTURE.md, "Tube lights"). Nothing where the cosine
// points below the shading normal. A fiber shades the tube as a point light along its cosine, dimmed by the cosine's
// length.
DirectTerms tubeResponse(uint index, bool fiber, ShadingInput s, SurfaceLobes lobes, vec3 V, LightPath p)
{
    if (fiber)
    {
        float share = length(p.cosine);
        DirectTerms terms = hairResponse(s, lobes, V, normalizedOr(p.cosine, p.L));
        terms.diffuse *= share;
        terms.specular *= share;
        return terms;
    }
    vec3 N = s.normal;
    float cosine = dot(N, p.cosine);
    DirectTerms terms;
    terms.diffuse = vec3(0.0);
    terms.specular = vec3(0.0);
    if (cosine <= 0.0)
        return terms;
    terms.specular = tubeSpecular(index, s, lobes, V, p);
    terms.diffuse = lobes.diffuseColor / PI * cosine;
    return terms;
}

// RectView.ShadesAsPointOn: whether the rectangle of path p shades a surface of normal n as a point light. It lies at
// least RectPointDistanceRatio half diagonals away, and every corner lies above the surface's horizon, which a point
// light cannot cut.
bool rectShadesAsPoint(vec3 n, LightPath p)
{
    float halfDiagonalSq = dot(p.halfWidth, p.halfWidth) + dot(p.halfHeight, p.halfHeight);
    float distant = p.d / RectPointDistanceRatio;
    bool far = distant * distant >= halfDiagonalSq;
    bool aboveHorizon = dot(n, p.toCenter) - abs(dot(n, p.halfWidth)) - abs(dot(n, p.halfHeight)) > 0.0;
    return far && aboveHorizon;
}

// MaterialSample.RectTerms per unit of the rectangle's face radiance (ARCHITECTURE.md, "Rectangle lights"): c_diff / π
// times the face's cosine integral cut at the shading normal's horizon, and the compensated specular albedo times the
// share of the lobe's LTC that the face covers, cut at the LTC's own horizon. Both sums take the corners in the LTC's
// frame, whose x points toward the view: the cosine integral does not depend on the tangents. A fiber shades the face as
// a point light along its vector irradiance per unit of face radiance, dimmed by that vector's length, as it shades a
// tube. A face that rectShadesAsPoint gives its diffuse light as a point light of its projected solid angle, and to a
// rough surface also its shine: the sums cost the direct pass most of its time (ARCHITECTURE.md, "Rectangle lights").
DirectTerms rectResponse(bool fiber, ShadingInput s, SurfaceLobes lobes, vec3 V, LightPath p)
{
    DirectTerms terms;
    terms.diffuse = vec3(0.0);
    terms.specular = vec3(0.0);
    if (fiber)
    {
        float extent = max(length(p.halfWidth), length(p.halfHeight));
        float scale = 1.0 / max(max(p.d, extent), 1e-6);
        vec3 c = p.toCenter * scale;
        vec3 w = p.halfWidth * scale;
        vec3 h = p.halfHeight * scale;
        vec3 u[4] = vec3[4](normalizedOr(c - w - h, vec3(0.0)), normalizedOr(c - w + h, vec3(0.0)),
            normalizedOr(c + w + h, vec3(0.0)), normalizedOr(c + w - h, vec3(0.0)));
        vec3 vector = 0.5 * (edgeVector(u[0], u[1]) + edgeVector(u[1], u[2]) + edgeVector(u[2], u[3])
            + edgeVector(u[3], u[0]));
        terms = hairResponse(s, lobes, V, normalizedOr(vector, p.L));
        float share = length(vector);
        terms.diffuse *= share;
        terms.specular *= share;
        return terms;
    }
    vec3 N = s.normal;
    bool point = rectShadesAsPoint(N, p);
    float extent = max(length(p.halfWidth), length(p.halfHeight));
    if (point)
    {
        float invD = 1.0 / max(p.d, 1e-6);
        // RectView.PointSolidAngle: c is a unit vector here, so this is the face's area times its cosine over d².
        float solidAngle = -4.0 * dot(p.L, cross(p.halfWidth * invD, p.halfHeight * invD));
        if (s.roughness >= RectPointRoughness || stripIsPoint(N, V, p.L, extent * invD, lobes.alpha))
        {
            terms = surfaceResponse(s, lobes, V, p.L, 0.0);
            terms.diffuse *= solidAngle;
            terms.specular *= solidAngle;
            return terms;
        }
    }
    // Run diffuse then LTC sequentially so local[4] and lobe[4] never overlap, and both die before stripsOverQuad.
    float scale = 1.0 / max(max(p.d, extent), 1e-6);
    vec3 c = p.toCenter * scale;
    vec3 w = p.halfWidth * scale;
    vec3 h = p.halfHeight * scale;
    vec3 first;
    vec3 second;
    ltcFrame(N, V, first, second);
    float cosine;
    if (point)
    {
        cosine = dot(N, p.L) * (-4.0 * dot(c, cross(w, h)));
    }
    else
    {
        vec3 local[4] = vec3[4](
            vec3(dot(c - w - h, first), dot(c - w - h, second), dot(c - w - h, N)),
            vec3(dot(c - w + h, first), dot(c - w + h, second), dot(c - w + h, N)),
            vec3(dot(c + w + h, first), dot(c + w + h, second), dot(c + w + h, N)),
            vec3(dot(c + w - h, first), dot(c + w - h, second), dot(c + w - h, N)));
        cosine = cutCosine(local);
    }
    if (cosine <= 0.0)
        return terms;
    vec4 inverse = ltcAt(lobes.NdotV, flooredRoughness(s.roughness));
    vec3 lobe[4] = vec3[4](
        ltcMap(inverse, vec3(dot(c - w - h, first), dot(c - w - h, second), dot(c - w - h, N))),
        ltcMap(inverse, vec3(dot(c - w + h, first), dot(c - w + h, second), dot(c - w + h, N))),
        ltcMap(inverse, vec3(dot(c + w + h, first), dot(c + w + h, second), dot(c + w + h, N))),
        ltcMap(inverse, vec3(dot(c + w - h, first), dot(c + w - h, second), dot(c + w - h, N))));
    float ltcShare = cutCosine(lobe) / PI;
    // Now local[4], lobe[4], corners[4], c, w, h are all dead; stripsOverQuad consumes p's geometry at its top.
    vec3 center = normalize(c);
    float weight;
    float integral;
    stripsOverQuad(N, V, center, c, w, h, lobes.NdotV, lobes.alpha, weight, integral);
    terms.diffuse = lobes.diffuseColor / PI * cosine;
    if (weight < 1.0)
        terms.specular = specularWeight(lobes) * ltcShare * (1.0 - weight);
    if (weight > 0.0)
        terms.specular += stripsSpecular(lobes, N, V, center, integral) * weight;
    return terms;
}

// The diffuse-only part of rectResponse, for key_fill_light's fillResponse.
vec3 rectDiffuse(ShadingInput s, SurfaceLobes lobes, LightPath p)
{
    float extent = max(length(p.halfWidth), length(p.halfHeight));
    float scale = 1.0 / max(max(p.d, extent), 1e-6);
    vec3 c = p.toCenter * scale;
    vec3 w = p.halfWidth * scale;
    vec3 h = p.halfHeight * scale;
    vec3 corners[4] = vec3[4](c - w - h, c - w + h, c + w + h, c + w - h);
    vec3 N = s.normal;
    vec3 first;
    vec3 second;
    stripBasis(N, first, second);
    vec3 local[4];
    for (int i = 0; i < 4; i++)
        local[i] = vec3(dot(corners[i], first), dot(corners[i], second), dot(corners[i], N));
    float cosine = cutCosine(local);
    return cosine > 0.0 ? lobes.diffuseColor / PI * cosine : vec3(0.0);
}

// The light of light `index` along its path from `s.position` before its shadows, in its two parts: its irradiance times
// the response, plain radiance. `fiber` as in respond, `shape` as in lightIrradiance.
DirectTerms pathLight(uint index, bool fiber, uint shape, ShadingInput s, SurfaceLobes lobes, vec3 V, LightPath p)
{
    DirectTerms terms;
    if (shape == RectShape)
        terms = rectResponse(fiber, s, lobes, V, p);
    else if (shape == TubeShape)
        terms = tubeResponse(index, fiber, s, lobes, V, p);
    else
        terms = respond(fiber, s, lobes, V, p.L, lightSineAt(lights[index], p.d));
    terms.diffuse *= p.irradiance;
    terms.specular *= p.irradiance;
    return terms;
}

// modelLight's loop over the lights of the list of one shape, `shape`, added to `sum`. `fiber` as in respond, `tinted`
// and `shape` as in lightIrradiance. modelLight is the one caller, and it passes constants. A light's response is
// evaluated only where its shadows let some of it through.
void shapeLight(bool fiber, bool tinted, uint shape, ShadingInput s, SurfaceLobes lobes, vec3 V, uint shadowMaps,
    uint view, inout DirectTerms sum)
{
    // frame.counts.w holds the shapes of the list: without a light of this shape, its loop would only skip every light.
    if ((frame.counts.w & shape) == 0u)
        return;
    for (uint i = 0u; i < frame.counts.x; i++)
    {
        if (!viewKeeps(view, lights[i]) || shapeOf(lights[i]) != shape)
            continue;
        LightPath p;
        if (!lightPath(i, fiber, tinted, shape, s, p))
            continue;
        float visibility = pathVisibility(i, p, s.position, shadowMaps);
        if (visibility > 0.0)
        {
            DirectTerms terms = pathLight(i, fiber, shape, s, lobes, V, p);
            vec3 diffuse = terms.diffuse * visibility;
            sum.diffuse += diffuse;
            sum.specular += terms.specular * visibility;
        }
    }
}

// directLight for one model: a fiber's light if `fiber`, else a surface's. `fiber` as in respond, `tinted` as in
// lightIrradiance. directLight is the one caller, and it passes constants, so each copy of the loop holds one model's
// code and only the tint that it needs. Each light shape takes a loop of its own, so a loop holds no other shape's code:
// in one loop with the point lights, the rectangle's code made the direct pass of a lamp hall of 64 bulbs and no
// rectangle about 1.7 ms slower (ticket t2-rhja).
DirectTerms modelLight(
    bool fiber, bool tinted, ShadingInput s, SurfaceLobes lobes, vec3 V, uint shadowMaps, uint view)
{
    DirectTerms sum;
    sum.diffuse = vec3(0.0);
    sum.specular = vec3(0.0);
    shapeLight(fiber, tinted, PointShape, s, lobes, V, shadowMaps, view, sum);
    shapeLight(fiber, tinted, TubeShape, s, lobes, V, shadowMaps, view, sum);
    shapeLight(fiber, tinted, RectShape, s, lobes, V, shadowMaps, view, sum);
    return sum;
}

// Every light of the list that the view keeps reflected toward V in its two parts, each dimmed by its shadows as
// shadowMaps says: a face of map i passes i, and every other caller MainView. The point and spot lights add in the order
// of the list, then the tubes, then the rectangles, each in the order of the list, so the sum rounds the same way on
// every run.
// A light adds only where takesLight says. A hair card's shadow lookups take its geometric normal turned toward the
// light, the side that the light sees (https://github.com/alexispurslane/tertius/wiki/skin-and-hair, decision 27). The result is plain radiance: no ambient light, no emission and no exposure. The direct pass stores
// the two parts as actual scene radiance (Shaders/direct.frag).
//
// A pixel has one model, so directLight chooses the model once per pixel, before the loop over the lights, and each
// model has a loop of its own. Chosen per light inside one loop, the hair's code made the direct pass of demo-exit's deck
// about 0.5 ms slower with no hair on screen. The trade-off: a subgroup that holds hair and other pixels runs both loops,
// so it pays each light's irradiance and shadow lookups twice. A view of hair under 16 shadowed lamps, about a third of
// whose pixel blocks hold both, showed no measurable cost of it (https://github.com/alexispurslane/tertius/wiki/skin-and-hair, "The shading models'
// cost").
//
// For the same reason, the frame chooses between a loop with the air's tint and one without it: only a frame whose list
// holds the atmosphere's sun takes the loop that compares each light with it. In every frame, the test of the tint inside
// the one loop, never true without an atmosphere, made the direct pass of demo-exit's deck about 0.2 ms slower. The
// choice takes that off, and about 0.05 ms off its transparent pass (https://github.com/alexispurslane/tertius/wiki/skin-and-hair, "What remains"). The
// choice is the same for every pixel of a frame.
DirectTerms directLight(ShadingInput s, SurfaceLobes lobes, vec3 V, uint shadowMaps, uint view)
{
    bool tinted = frame.counts.y != NoAirSun;
    if (!dropsFibers && s.model == ShadingHair)
        return tinted ? modelLight(true, true, s, lobes, V, shadowMaps, view)
                      : modelLight(true, false, s, lobes, V, shadowMaps, view);
    return tinted ? modelLight(false, true, s, lobes, V, shadowMaps, view)
                  : modelLight(false, false, s, lobes, V, shadowMaps, view);
}

// Both parts of directLight, added.
vec3 directSum(DirectTerms terms)
{
    return terms.diffuse + terms.specular;
}

// Scene-referred radiance from a forward surface, before exposure. The direct sum uses the same finite
// physical light bounds as the deferred direct pass. Environment lighting retains its existing estimator budget.
vec3 lobesRadiance(ShadingInput s, SurfaceLobes lobes, vec3 emission, vec3 V, uint shadowMaps)
{
    return ambientLight(s, lobes, V) + directSum(directLight(s, lobes, V, shadowMaps, MainView)) + emission;
}

vec3 surfaceRadiance(ShadingInput s, vec3 emission, vec3 V, uint shadowMaps)
{
    return lobesRadiance(s, lobesOf(s, V), emission, V, shadowMaps);
}

// The light that the lights that the view keeps send from a surface point toward V, plus its emission, in plain
// radiance: no ambient light and no exposure, as the environment faces store it. Capped at MaxRadiance (exposure.glsl).
vec3 directRadiance(ShadingInput s, vec3 emission, vec3 V, uint shadowMaps, uint view)
{
    SurfaceLobes lobes = lobesOf(s, V);
    return min(directSum(directLight(s, lobes, V, shadowMaps, view)) + emission, vec3(MaxRadiance));
}

// The light that a lit puff at `position` sends toward the eye (https://github.com/alexispurslane/tertius/wiki/particles, "Lit puffs"). A puff has no
// surface and no normal: it scatters the light that reaches its center equally in every direction, which is the mean over
// every facing of a matte surface lit by the same lights. The mean of the cosine over every facing is 1/4, so each light
// gives albedo / (4π) times its irradiance and visibility. The ambient light gives the albedo times the mean radiance of
// its source: its map's without the stars, or the mean of the sky and the ground color, whose shares average one half. A
// light's visibility samples its maps with L as the normal, which needs no normal offset.
// Only the main view draws puffs, and a puff's center can lie outside its frustum, so the puff takes only the lights that
// the main view keeps. Under the forward light pass, the mean light around the puff's own place stands for the ambient
// light's source (forward_light.glsl, issue #261).
vec3 scatteredLight(vec3 albedo, vec3 position, uint puff, uint map)
{
    vec3 meanAmbient;
    if (ownLightOn())
        meanAmbient = ownPuffLight(puff);
    else
        meanAmbient = environmentMapOn
            ? environmentMeanRadiance(map)
            : 0.5 * (frame.ambientSky.rgb + frame.ambientGround.rgb);
    vec3 irradiance = vec3(0.0);
    for (uint i = 0u; i < frame.counts.x; i++)
    {
        GpuLight light = lights[i];
        if (!viewKeeps(MainView, light))
            continue;
        // A puff scatters a tube's or a rectangle's scalar irradiance, so it leaves the diffuse direction aside.
        LightPath p;
        // The puffs keep one loop for every frame, so they pay the compare with frame.counts.y for each light.
        uint shape = shapeOf(light);
        lightIrradiance(i, true, shape, position, p);
        // At the light's center L is a zero vector, which the far shadows' angle cannot take. A surface there takes
        // nothing either, by its dot(N, L) of 0.
        if (p.irradiance == vec3(0.0) || p.d == 0.0)
            continue;
        // A rectangle's path holds its face radiance, whose scalar irradiance is that times the face's solid angle.
        float spread = shape == RectShape ? rectSolidAngle(p.toCenter, p.halfWidth, p.halfHeight) : 1.0;
        irradiance += p.irradiance * (spread
            * lightVisibility(light, position, p.L, p.d, p.L, 0.0, ShadowMapsMainView));
    }
    return albedo * (meanAmbient + irradiance * (1.0 / (4.0 * PI)));
}

// Only fragment shaders include material.glsl, and only they have the screen derivatives that the footprint takes. The
// lit puffs' vertex shader and the compute passes include this file without it.
#ifdef TERTIUS_MATERIAL_GLSL
#include "reflection_footprint.glsl"

// The ShadingInput of a surface that a forward pass shades from its material's sample `s` at `position`: the glass and
// the fringe of the transparent pass and the impostor captures (https://github.com/alexispurslane/tertius/wiki/skin-and-hair, "The fringe"). An
// environment face fills its own from its surface record (face_surface.glsl). The reflection's footprint comes from the
// screen derivatives, so the caller calls this before any discard.
// The sky shares serve the hemisphere alone, and are 0 while the environment map is on. A forward surface is not in the
// G-buffer that the screen tracer reads, so it takes the ambient light with every direction open.
ShadingInput forwardShading(SurfaceSample s, vec3 position, vec4 hemisphere, uint map, uint ownLight, vec3 V)
{
    ShadingInput shading;
    shading.position = position;
    shading.baseColor = s.baseColor.rgb;
    shading.normal = s.normal;
    shading.geometricNormal = s.geometricNormal;
    shading.metallic = s.metallic;
    shading.roughness = s.roughness;
    shading.reflectance = s.reflectance;
    shading.map = map;
    shading.ownLight = ownLight;
    shading.reflectionFootprint = reflectionFootprint(ambientSpecularDirection(shading, V));
    shading.skyFraction = environmentMapOn ? 0.0 : skyFraction(hemisphere, position, s.normal);
    shading.lobeSkyFraction = environmentMapOn ? 0.0 : lobeSkyFraction(hemisphere, position, s.normal, V, s.roughness);
    shading.model = s.model;
    shading.strand = s.strand;
    return shading;
}
#endif

#endif
