// The guide of each hash grid cache cell (issue #243, docs/research/issue-243/README.md): where the light that reaches
// the cell's surface came from, learned from the rays that start there. Probe rays and cache rays aim part of their count
// by it, and the balance heuristic weighs every ray by the density of the aimed and the plain rays together, so the mean
// light does not depend on the guide. The guide knows nothing of windows, openings or rooms: a bright direction is
// bright whatever makes it so.
//
// THE GUIDE. Four von Mises-Fisher lobes (vMF), one for each quarter of the hemisphere above the cell's side (its normal
// rounded as the key rounds it, cacheSide): the quarters split the hemisphere by the signs of two tangents. A lobe has a
// mean direction μ and a sharpness κ, with density κ / (2π (1 - e^(-2κ))) e^(κ (μ·ω - 1)). Each lobe learns only from
// the rays that leave in its quarter, so light from two opposite walls makes two lobes, where one lobe for the cell
// pointed between them, at the floor (README, "One lobe per quarter"). The cell keeps each lobe as two sums over its
// samples, each weighed by its share (guide[k]): xyz the weighed directions R and w the weights W. The mean resultant
// vector is m = R / W, whose length r grows from 0 to 1 as the samples gather in a narrower cone. μ = m / r, κ follows
// from r (Banerjee and others 2005), and an aimed ray takes lobe k with the chance W_k / ΣW. The sums lie in the cache's
// axes, as the anchors do (probe_cache.glsl), so a hand-off into turned axes keeps them (#241): teachGuide turns a
// lesson into those axes, and guideOf turns the lobes back. This is the store of MCPG
// (Alber, Hanika and Dachsbacher 2025) without its Markov chains, which serve 2 to 4 paths per pixel (README, "The
// situation check").
//
// THE SAMPLES' WEIGHTS. A ray of direction ω, light L and cosine c to the surface's normal brings f = lum(L) c. Plain rays
// alone sample ω with the density p(ω), and their noise comes from where f² / p is large. So the guide learns the
// directions weighed by f² / (p q), where q is the density of all the rays that were cast (aimed and plain): an estimate
// of f² / p over the sphere, whatever rays found it.
//
// THE LEARNING. Each probe sums its rays' weighed directions and weights by quarter in a fixed order, divides them by its
// total weight, and adds them to the cell's sums in fixed point (learn): integer additions give the same sum in any
// order, so the same frames give the same guide. The cache update folds the frame's sums into the guide, moving it a
// share GuideRate toward their mean over the probes, so the guide follows a change of the light, such as an opening that
// closes, in a few frames.
#ifndef TERTIUS_PROBE_GUIDE_GLSL
#define TERTIUS_PROBE_GUIDE_GLSL

// The share of the rays that the guide aims, where it holds a lobe. The aim experiment of #219 found 50% best.
const float GuideShare = 0.5;
// The shortest mean resultant vector of a lobe that aims: a quarter whose light comes from all over it has nothing to aim at.
const float GuideMinLength = 0.3;
// The longest mean resultant vector that counts, which bounds κ near 200 (a cone of about 4°).
const float GuideMaxLength = 0.995;
// The fixed point of the sums of the probes' lessons (components from -1 to 1).
const float GuideFixedPoint = 4096.0;
// How far a frame's lessons move a guide that has learned before. A new guide takes its first lesson whole.
const float GuideRate = 0.2;

// The lobes of a guide: their directions and sharpness, the chance that an aimed ray takes each, and the share of the
// rays that the guide aims (0 for none).
struct Guide
{
    vec3 mean[GuideLobes];
    float kappa[GuideLobes];
    float chance[GuideLobes];
    float share;
};

// The lobes of a cell's guide, from its sums in the cache's axes, with their directions in world axes.
Guide guideOf(vec4 lobes[GuideLobes])
{
    Guide g;
    float total = 0.0;
    for (uint k = 0u; k < GuideLobes; k++)
    {
        float weight = lobes[k].w;
        float r = weight > 0.0 ? length(lobes[k].xyz) / weight : 0.0;
        g.mean[k] = r > 0.0 ? directionOfCache(lobes[k].xyz / (r * weight)) : vec3(0.0, 0.0, 1.0);
        g.chance[k] = r >= GuideMinLength ? weight : 0.0;
        r = min(r, GuideMaxLength);
        g.kappa[k] = r * (3.0 - r * r) / (1.0 - r * r);
        total += g.chance[k];
    }
    for (uint k = 0u; k < GuideLobes; k++)
        g.chance[k] = total > 0.0 ? g.chance[k] / total : 0.0;
    g.share = total > 0.0 ? GuideShare : 0.0;
    return g;
}

// One lobe's density at the unit direction d, per sr.
float lobeDensity(vec3 mean, float k, vec3 d)
{
    return k / (2.0 * PI * (1.0 - exp(-2.0 * k))) * exp(k * (dot(mean, d) - 1.0));
}

// The density of the guide's aimed rays at the unit direction d, per sr.
float guideDensity(Guide g, vec3 d)
{
    float density = 0.0;
    for (uint k = 0u; k < GuideLobes; k++)
        if (g.chance[k] > 0.0)
            density += g.chance[k] * lobeDensity(g.mean[k], g.kappa[k], d);
    return density;
}

// A direction drawn from the guide for three numbers from 0 to 1: u.z picks the lobe by its chance, and u.xy draws from
// the lobe (Wood 1994, for the sphere).
vec3 guideSample(Guide g, vec3 u)
{
    uint lobe = 0u;
    float below = 0.0;
    for (uint k = 0u; k < GuideLobes; k++)
        if (g.chance[k] > 0.0)
        {
            lobe = k;
            below += g.chance[k];
            if (u.z < below)
                break;
        }
    float k = g.kappa[lobe];
    // u.x of 0 would take the log of e^(-2κ), which is 0 in floats for a sharp lobe: the cosine is at least -1.
    float w = max(1.0 + log(max(u.x + (1.0 - u.x) * exp(-2.0 * k), 1.0e-30)) / k, -1.0);
    float phi = 2.0 * PI * u.y;
    vec3 m = g.mean[lobe];
    vec3 t = normalize(abs(m.y) < 0.9 ? cross(m, vec3(0.0, 1.0, 0.0)) : cross(m, vec3(1.0, 0.0, 0.0)));
    vec3 b = cross(m, t);
    float s = sqrt(max(1.0 - w * w, 0.0));
    return normalize(m * w + (t * cos(phi) + b * sin(phi)) * s);
}

// The two tangents that split the hemisphere above a cell's side into its quarters, in world axes. `normal` is any normal
// of the side, in world axes: the quarters follow the side's rounded normal in the cache's axes, as the key's side does,
// so every probe and ray of a cell agrees on them.
mat2x3 guideQuarters(vec3 normal)
{
    uint side = cacheSide(cacheDirection(normal));
    vec3 n = normalize(vec3(side % 3u, (side / 3u) % 3u, side / 9u) - 1.0);
    vec3 t = normalize(abs(n.y) < 0.9 ? cross(n, vec3(0.0, 1.0, 0.0)) : cross(n, vec3(1.0, 0.0, 0.0)));
    return mat2x3(directionOfCache(t), directionOfCache(cross(n, t)));
}

// The quarter, 0 to 3, in which the unit direction d in world axes lies.
uint guideQuarter(mat2x3 quarters, vec3 d)
{
    return (dot(d, quarters[0]) >= 0.0 ? 1u : 0u) + (dot(d, quarters[1]) >= 0.0 ? 2u : 0u);
}

// The cell of the guide at a probe's surface point: slot 0 of its key, made if the table lacks it. `claimSlot` is the
// probe's own slot in the claims, after the rays' slots, so a ray's claim wins over a probe's. CacheNone if the bucket
// is full. Unlike cachedIrradiance, it does not check that the point sees the cell's anchor: that check's guard ray
// cost about 0.12 ms on the deck. So a probe behind a thin wall that splits a cell reads and teaches the guide of the
// other side. The balance heuristic keeps its light right, and only its noise can grow.
uint guideCell(vec3 position, vec3 normal, uint claimSlot)
{
    CacheCells_ cells = cacheCells();
    uint at = cacheFind(cacheKey(position, normal, 0u), true);
    if (at == CacheNone)
        return CacheNone;
    cells.cells[at].head.x = probe.frameIndex;
    cells.cells[at].head.y = probe.frameIndex;
    if ((cells.cells[at].head.w & CacheAnchored) == 0u)
    {
        ProbeVectors(probe.claims).v[claimSlot] = vec4(cachePlace(position), packCacheNormal(cacheDirection(normal)));
        atomicMax(cells.cells[at].head.z, ~claimSlot);
    }
    return at;
}

// Adds a probe's lessons to the sums of the cell at `at` for this frame: for each quarter, its weighed directions in world
// axes and its weight, both over the probe's total weight. The sums take the directions in the cache's axes: a turn is
// linear, so it turns each quarter's sum once in place of each ray.
void teachGuide(uint at, vec4 lessons[GuideLobes])
{
    CacheCells_ cells = cacheCells();
    for (uint k = 0u; k < GuideLobes; k++)
    {
        vec4 lesson = vec4(cacheDirection(lessons[k].xyz), lessons[k].w);
        ivec4 fixedPoint = ivec4(round(clamp(lesson, vec4(-1.0), vec4(1.0)) * GuideFixedPoint));
        atomicAdd(cells.cells[at].learn[k].x, fixedPoint.x);
        atomicAdd(cells.cells[at].learn[k].y, fixedPoint.y);
        atomicAdd(cells.cells[at].learn[k].z, fixedPoint.z);
        atomicAdd(cells.cells[at].learn[k].w, fixedPoint.w);
    }
}

// Folds the frame's sums of the cell at `at` into its guide and clears them (THE LEARNING). Each probe's weights add up
// to 1, so the weights' sum counts the probes that taught.
void foldGuide(uint at)
{
    CacheCells_ cells = cacheCells();
    float probes = 0.0;
    float known = 0.0;
    for (uint k = 0u; k < GuideLobes; k++)
    {
        probes += float(cells.cells[at].learn[k].w);
        known += cells.cells[at].guide[k].w;
    }
    if (probes <= 0.0)
        return;
    float rate = known > 0.0 ? GuideRate : 1.0;
    for (uint k = 0u; k < GuideLobes; k++)
    {
        vec4 taught = vec4(cells.cells[at].learn[k]) / probes;
        cells.cells[at].guide[k] = mix(cells.cells[at].guide[k], taught, rate);
        cells.cells[at].learn[k] = ivec4(0);
    }
}

#endif
