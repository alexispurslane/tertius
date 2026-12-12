// The core of a reflection lobe (#281). From perceptual roughness CoreFromRoughness, 0.25, up, the core is the half
// vectors within CoreAngle, 7.2°, of the lobe's normal, about one probe cell's 14° radius around the mirror direction.
// The reflection rays draw only from the core, by GGX's visible normals truncated to it, and the reflection is the
// probes' read of the whole lobe corrected by the rays in the core:
//
//     L = L_probes(lobe) + c (L_rays(core) − L_probes(core)),  c = tan²θc / (α² + tan²θc),
//
// with c the core's share of the visible normals at normal incidence (ARCHITECTURE.md, "The screen tracer", "The rays'
// core"). The composite and the leaving light take it as mix(X, L_rays(core), c), with X the probes' read that
// screen_probe_integrate.comp stores, so L never falls below 0.
//
// Below 0.25 the core is the whole lobe and c is 1: the rays draw GGX's visible normals by spherical caps (Dupuy and
// Benyoub 2023). There they keep #284's sharpness against the path trace at roughness 0.1 and 0.2: the 7.2° core gave
// the lobe's long tail to the probes' narrow read and drew the doorway's edge at 0.2 1.4 px sharper than the path trace.
// At 0.25 c steps from 1 to 0.80, where the core holds 80 % of the lobe, so the reflection steps by 0.2 of the
// difference between the rays' light outside the core and the probes' read.
//
// The core in the stretched space of the visible normals (Heitz 2018), where α = 1: a half vector h lies within θc of
// the normal exactly when its stretched copy lies within θc' of it, tan θc' = tan θc / α. The stretched visible normals
// are uniform over the projection of the hemisphere onto the plane across the stretched view w, of area π (1 + w.z) / 2.
// Where the cap of half angle θc' faces w in full, θc' + θw ≤ 90°, its projection is an ellipse of semi-axes sin θc'
// (across the view's plane) and sin θc' w.z, centred at cos θc' sin θw along the view's plane. So a core draw is uniform
// in that ellipse, and the core holds the share s = 2 w.z sin²θc' / (1 + w.z) of the visible normals.
//
// The cap faces the stretched view in full when tan θv tan θc ≤ 1, whatever α is: up to 82.8° from the normal. A
// steeper view draws the core as the view turned toward the normal to CoreViewCosine sees it, and the draw's density
// takes the turned view's visible normals with the pixel's own reflection's Jacobian.
#ifndef TERTIUS_REFLECTION_CORE_GLSL
#define TERTIUS_REFLECTION_CORE_GLSL

// tan² and cos of CoreAngle, 7.2°.
const float CoreTanSquared = 0.0159593;
const float CoreCosine = 0.9921147;

// The least cosine of the view from the normal at which the core's draw takes the view itself: cos 82.5°, inside the
// cap's reach of 82.8°.
const float CoreViewCosine = 0.1305;

// The least perceptual roughness whose core is the 7.2° cap, and its α, 0.25²: below it the core is the whole lobe.
const float CoreFromRoughness = 0.25;
const float CoreFromAlpha = 0.0625;

// Fallback A (research, #281): below CoreFromRoughness the rays still draw the whole lobe, and c follows main's hand-over
// before #281 (1b6a83776): 1 to 0.15, then down linearly to 0 at 0.25, over this width of perceptual roughness.
const float WholeLobeHandOver = 0.1;

// A pixel's lobe core, in the tangent frame (t, b, n).
struct ReflectionCore
{
    vec3 t;
    vec3 b;
    vec3 n;
    vec3 view;           // the draw's view w in world axes: the pixel's, turned up to CoreViewCosine for the cap
    vec3 stretchedView;  // the draw's view stretched by α, in (t, b, n)
    float alpha;
    float sinCap;        // sin θc'
    float cosCap;        // cos θc'
    float share;         // s, the core's share of the draw view's visible normals; 1 for the whole lobe
    bool whole;          // whether the core is the whole lobe: α below CoreFromAlpha
};

// The unit tangent and bitangent of a unit normal (Duff et al. 2017), with no branch on the pole.
void coreBasisOf(vec3 n, out vec3 tangent, out vec3 bitangent)
{
    float s = n.z >= 0.0 ? 1.0 : -1.0;
    float a = -1.0 / (s + n.z);
    float b = n.x * n.y * a;
    tangent = vec3(1.0 + s * n.x * n.x * a, s * b, -s * n.x);
    bitangent = vec3(b, s + n.y * n.y * a, -n.y);
}

// The core of the lobe of normal n, view V and alpha. A normal map can turn the shading normal from the eye: the floor
// MinNdotV keeps the view above the surface.
ReflectionCore reflectionCoreOf(vec3 n, vec3 V, float alpha)
{
    ReflectionCore core;
    coreBasisOf(n, core.t, core.b);
    core.n = n;
    core.whole = alpha < CoreFromAlpha;
    vec3 v = normalize(vec3(dot(V, core.t), dot(V, core.b), max(dot(n, V), MinNdotV)));
    if (!core.whole && v.z < CoreViewCosine)
    {
        float across = length(v.xy);
        v = vec3(across > 0.0 ? v.xy / across : vec2(1.0, 0.0), 0.0) * sqrt(1.0 - CoreViewCosine * CoreViewCosine);
        v.z = CoreViewCosine;
    }
    core.view = v.x * core.t + v.y * core.b + v.z * n;
    core.stretchedView = normalize(vec3(v.xy * alpha, v.z));
    core.alpha = alpha;
    float tanSq = CoreTanSquared / (alpha * alpha);
    core.cosCap = inversesqrt(1.0 + tanSq);
    core.sinCap = sqrt(tanSq) * core.cosCap;
    float w = core.stretchedView.z;
    core.share = core.whole ? 1.0 : 2.0 * w * core.sinCap * core.sinCap / (1.0 + w);
    return core;
}

// A half vector of the core, unstretched, in world axes: for the whole lobe by spherical caps, and for the cap uniform
// in its ellipse on the stretched view's disk.
vec3 coreHalfVector(ReflectionCore core, vec2 u)
{
    vec3 w = core.stretchedView;
    vec3 stretched;
    if (core.whole)
    {
        float phi = 2.0 * PI * u.x;
        float z = (1.0 - u.y) * (1.0 + w.z) - w.z;
        float sine = sqrt(clamp(1.0 - z * z, 0.0, 1.0));
        stretched = vec3(sine * cos(phi), sine * sin(phi), z) + w;
    }
    else
    {
        float r = sqrt(u.x);
        float phi = 2.0 * PI * u.y;
        float sinView = sqrt(max(1.0 - w.z * w.z, 0.0));
        float t1 = core.sinCap * r * cos(phi);
        float t2 = core.cosCap * sinView + core.sinCap * w.z * r * sin(phi);
        float lengthSq = dot(w.xy, w.xy);
        vec3 T1 = lengthSq > 0.0 ? vec3(-w.y, w.x, 0.0) * inversesqrt(lengthSq) : vec3(1.0, 0.0, 0.0);
        vec3 T2 = cross(w, T1);
        stretched = t1 * T1 + t2 * T2 + sqrt(max(0.0, 1.0 - t1 * t1 - t2 * t2)) * w;
    }
    vec3 h = normalize(vec3(stretched.xy * core.alpha, max(stretched.z, 0.0)));
    return h.x * core.t + h.y * core.b + h.z * core.n;
}

// Whether the half vector h lies in the core. The tolerance, 0.005° at the cap's rim, keeps the draws on the rim, which
// float rounding puts a few ulps outside it.
bool insideCore(ReflectionCore core, vec3 h)
{
    return core.whole || dot(h, core.n) >= CoreCosine - 1e-5;
}

// The density per steradian of a core draw along the reflected direction l = reflect(−V, h). For the whole lobe, D(h)
// G1(v) / (4 n·v) = D(h) / (2 (n·v + √(α² + (1 − α²)(n·v)²))), with n·v floored at MinNdotV. For the cap, the draw
// view w's visible normals over s, D(h) G1(w) max(w·h, 0) / ((n·w) s), times the Jacobian 1 / (4 V·h): without a
// turned view, w·h / V·h is 1, and it is the whole lobe's density over s. 0 outside the core.
float coreDensity(ReflectionCore core, vec3 V, vec3 l)
{
    vec3 h = halfVectorOf(l, V, core.n);
    float alphaSq = core.alpha * core.alpha;
    if (core.whole)
    {
        float nv = max(dot(core.n, V), MinNdotV);
        return ggxDistribution(core.n, h, core.alpha) / (2.0 * (nv + sqrt(alphaSq + (1.0 - alphaSq) * nv * nv)));
    }
    float vh = dot(V, h);
    if (!insideCore(core, h) || vh <= 0.0)
        return 0.0;
    float nw = max(dot(core.n, core.view), MinNdotV);
    float lambdaPart = nw + sqrt(alphaSq + (1.0 - alphaSq) * nw * nw);
    return ggxDistribution(core.n, h, core.alpha) * max(dot(core.view, h), 0.0)
        / (2.0 * lambdaPart * core.share * vh);
}

// c, the weight of the rays' core light in a pixel's reflection of perceptual roughness `roughness`: below
// CoreFromRoughness main's hand-over ramp (fallback A), and from there the core's share at normal incidence,
// tan²θc / (α² + tan²θc), each faded out over
// the hand-over band below the trace's MaxRoughness (glossyShare), above which the probes' read alone gives the
// reflection.
float rayCoreWeightOf(float roughness)
{
    float r = flooredRoughness(roughness);
    float alphaSq = r * r * r * r;
    return glossyShare(roughness)
        * (r * r < CoreFromAlpha ? clamp((CoreFromRoughness - r) / WholeLobeHandOver, 0.0, 1.0)
                                 : CoreTanSquared / (alphaSq + CoreTanSquared));
}

#endif
