// The guide of each hash grid cache cell (issue #243, docs/research/issue-243/README.md): where the light that reaches
// the cell's surface came from, learned from the rays that start there. Probe rays and cache rays aim part of their count
// by it, and the balance heuristic weighs every ray by the density of the aimed and the plain rays together, so the mean
// light does not depend on the guide. The guide knows nothing of windows, openings or rooms: a bright direction is
// bright whatever makes it so.
//
// THE GUIDE. One von Mises-Fisher lobe (vMF): a mean direction μ and a sharpness κ, with density
// κ / (2π (1 - e^(-2κ))) e^(κ (μ·ω - 1)). The cell keeps the lobe as its mean resultant vector m (guide.xyz): the mean of
// the directions of its samples, each weighed by its share, whose length r grows from 0 to 1 as the samples gather in a
// narrower cone. μ = m / r, and κ follows from r (Banerjee and others 2005). guide.w counts the frames that taught it, up
// to GuideMemory. This is the store of MCPG (Alber, Hanika and Dachsbacher 2025) with one lobe per cell and without its
// Markov chains, which serve 2 to 4 paths per pixel (README, "The situation check").
//
// THE SAMPLES' WEIGHTS. A ray of direction ω, light L and cosine c to the surface's normal brings f = lum(L) c. Plain rays
// alone sample ω with the density p(ω), and their noise comes from where f² / p is large. So the guide learns the
// directions weighed by f² / (p q), where q is the density of all the rays that were cast (aimed and plain): an estimate
// of f² / p over the sphere, whatever rays found it.
//
// THE LEARNING. Each probe sums its rays' weighed directions in a fixed order and adds its mean resultant vector to the
// cell's sums in fixed point (learn): integer additions give the same sum in any order, so the same frames give the same
// guide. The cache update folds the frame's sums into the guide, moving it a share GuideRate toward them, so the guide
// follows a change of the light, such as an opening that closes, in a few frames.
#ifndef TERTIUS_PROBE_GUIDE_GLSL
#define TERTIUS_PROBE_GUIDE_GLSL

// The share of the rays that the guide aims, where it holds a lobe. The aim experiment of #219 found 50% best.
const float GuideShare = 0.5;
// The shortest mean resultant vector that aims: a cell whose light comes from all around has nothing to aim at.
const float GuideMinLength = 0.3;
// The longest mean resultant vector that counts, which bounds κ near 200 (a cone of about 4°).
const float GuideMaxLength = 0.995;
// The fixed point of the sums of the probes' vectors (components from -1 to 1).
const float GuideFixedPoint = 4096.0;
// How far a frame's sums move the guide, and the frames of memory that bound it from below.
const float GuideRate = 0.2;
const float GuideMemory = 1.0 / GuideRate;

// The lobe of a guide: its direction, its sharpness and the share of the rays that it aims (0 for none).
struct GuideLobe
{
    vec3 mean;
    float kappa;
    float share;
};

GuideLobe guideLobe(vec4 guide)
{
    float r = length(guide.xyz);
    GuideLobe lobe;
    lobe.share = guide.w > 0.0 && r >= GuideMinLength ? GuideShare : 0.0;
    lobe.mean = r > 0.0 ? guide.xyz / r : vec3(0.0, 0.0, 1.0);
    r = min(r, GuideMaxLength);
    lobe.kappa = r * (3.0 - r * r) / (1.0 - r * r);
    return lobe;
}

// The lobe's density at the unit direction d, per sr.
float guideDensity(GuideLobe lobe, vec3 d)
{
    float k = lobe.kappa;
    return k / (2.0 * PI * (1.0 - exp(-2.0 * k))) * exp(k * (dot(lobe.mean, d) - 1.0));
}

// A direction drawn from the lobe for two numbers from 0 to 1 (Wood 1994, for the sphere).
vec3 guideSample(GuideLobe lobe, vec2 u)
{
    float k = lobe.kappa;
    // u.x of 0 would take the log of e^(-2κ), which is 0 in floats for a sharp lobe: the cosine is at least -1.
    float w = max(1.0 + log(max(u.x + (1.0 - u.x) * exp(-2.0 * k), 1.0e-30)) / k, -1.0);
    float phi = 2.0 * PI * u.y;
    vec3 m = lobe.mean;
    vec3 t = normalize(abs(m.y) < 0.9 ? cross(m, vec3(0.0, 1.0, 0.0)) : cross(m, vec3(1.0, 0.0, 0.0)));
    vec3 b = cross(m, t);
    float s = sqrt(max(1.0 - w * w, 0.0));
    return normalize(m * w + (t * cos(phi) + b * sin(phi)) * s);
}

// The cell of the guide at a probe's surface point: slot 0 of its key, made if the table lacks it. `claimSlot` is the
// probe's own slot in the claims, after the rays' slots, so a ray's claim wins over a probe's. CacheNone if the bucket
// is full.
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
        ProbeVectors(probe.claims).v[claimSlot] = vec4(position + cacheHeader().offset.xyz, packCacheNormal(normal));
        atomicMax(cells.cells[at].head.z, ~claimSlot);
    }
    return at;
}

// Adds a mean resultant vector to the sums of the cell at `at` for this frame.
void teachGuide(uint at, vec3 resultant)
{
    CacheCells_ cells = cacheCells();
    ivec3 fixedPoint = ivec3(round(clamp(resultant, vec3(-1.0), vec3(1.0)) * GuideFixedPoint));
    atomicAdd(cells.cells[at].learn.x, fixedPoint.x);
    atomicAdd(cells.cells[at].learn.y, fixedPoint.y);
    atomicAdd(cells.cells[at].learn.z, fixedPoint.z);
    atomicAdd(cells.cells[at].learn.w, 1);
}

// Folds the frame's sums of the cell at `at` into its guide and clears them (THE LEARNING).
void foldGuide(uint at)
{
    CacheCells_ cells = cacheCells();
    ivec4 learn = cells.cells[at].learn;
    if (learn.w == 0)
        return;
    vec3 taught = vec3(learn.xyz) / (GuideFixedPoint * float(learn.w));
    vec4 guide = cells.cells[at].guide;
    float rate = max(1.0 / (guide.w + 1.0), GuideRate);
    cells.cells[at].guide = vec4(mix(guide.xyz, taught, rate), min(guide.w + 1.0, GuideMemory));
    cells.cells[at].learn = ivec4(0);
}

#endif
