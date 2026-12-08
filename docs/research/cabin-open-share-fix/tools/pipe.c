// PR #129 fix package search: the light volume's transmission chain on the CPU, rebuilt from a mark rule.
// marks -> tap passes (16-ray bundles) -> prep weights (no covers) -> sweep (32 directions) -> filter (6 lobes)
// -> reader (volumeSampleLobes + the level blend of applyLightVolumeSplit) -> d.a per pixel.
// Build: gcc -O3 -fopenmp -o pipe pipe.c -lm
// pipe <volume.bin> <tris.bin> <tags.bin> <camera.txt> <pixels.txt> <exact_lobes.f64> <outprefix>
// Environment (the package's parts):
//   MARKS  gpu | current | thin | halfback | centered | boxhalfback | quarterback
//          the mark rule (gpu = the dump's own bits, 4 per cell only; centered = thin at the surface; boxhalfback = box
//          marks moved 0.5|n|_1 behind; quarterback = thin marks moved 0.25 max|n_i| behind)
//   READMARKS  a second mark rule for the reader only (the sweep keeps MARKS)
//   SUB2   4 | 8                                 sub-voxels per cell axis in the 1 m grid
//   TAPS   frac | round                          a tap's pass as the bundle's share, or rounded at 0.5
//   EDGE   hand | rays                           the 1 m grid's outer hand-over: full sky, or sky only along a clear ray
//   VIS    seg | bin | hyb                       the reader's visibility: segVisDirect, a binary DDA, or segVisDirect
//          that also needs a clear binary path past the start sub-voxel
//   PLANECUT  segVisDirect counts a plane sample at or above this value as fully blocked (default 2 = off)
//   START  s0 | s1 | s2 | s3                     the reader's start: today, step out, finer level, finer then step out
//   STEPK  steps for s1 / s3 (default 4)
//   READER marks | exact                         exact: no marks, exact lobes and ray-traced corner visibility
//   LOBES  sweep | exact                         which per-cell lobes the reader reads
//   FRAME  stride in pixels for the whole-frame d.a image (0 = none)
//   DBG    print each region pixel's levels and corners to stderr
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <math.h>
#include <stdint.h>
typedef struct { double x, y, z; } V;
static V v(double x, double y, double z) { V r = {x, y, z}; return r; }
static V sub(V a, V b) { return v(a.x - b.x, a.y - b.y, a.z - b.z); }
static V add(V a, V b) { return v(a.x + b.x, a.y + b.y, a.z + b.z); }
static V mul(V a, double s) { return v(a.x * s, a.y * s, a.z * s); }
static double dot(V a, V b) { return a.x * b.x + a.y * b.y + a.z * b.z; }
static V cross(V a, V b) { return v(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x); }
static V norm(V a) { return mul(a, 1.0 / sqrt(dot(a, a))); }
static double comp(V a, int k) { return k == 0 ? a.x : k == 1 ? a.y : a.z; }
static void setc(V *a, int k, double s) { if (k == 0) a->x = s; else if (k == 1) a->y = s; else a->z = s; }

// ---- triangles and a BVH (from gpucmp2.c) ----
typedef struct { float x, y, z; } F;
typedef struct { F lo, hi; int left, right, first, count; } Node;
static F *T; static int NT; static int *idx; static Node *nodes; static int nn; static unsigned char *tag;
static float fa(F a, int k) { return k == 0 ? a.x : k == 1 ? a.y : a.z; }
static float cenA(int t, int k) { return (fa(T[3 * t], k) + fa(T[3 * t + 1], k) + fa(T[3 * t + 2], k)) / 3; }
static int build(int first, int count) {
    int me = nn++; Node *n = &nodes[me];
    F lo = {1e30f, 1e30f, 1e30f}, hi = {-1e30f, -1e30f, -1e30f};
    for (int i = first; i < first + count; i++) for (int k = 0; k < 3; k++) { F p = T[3 * idx[i] + k];
        lo.x = fminf(lo.x, p.x); lo.y = fminf(lo.y, p.y); lo.z = fminf(lo.z, p.z);
        hi.x = fmaxf(hi.x, p.x); hi.y = fmaxf(hi.y, p.y); hi.z = fmaxf(hi.z, p.z); }
    n->lo = lo; n->hi = hi; n->first = first; n->count = count; n->left = n->right = -1;
    if (count <= 4) return me;
    float ex = hi.x - lo.x, ey = hi.y - lo.y, ez = hi.z - lo.z; int ax = ex > ey ? (ex > ez ? 0 : 2) : (ey > ez ? 1 : 2);
    float mid = 0.5f * (fa(lo, ax) + fa(hi, ax));
    int i = first, j = first + count - 1;
    while (i <= j) { if (cenA(idx[i], ax) < mid) i++; else { int t = idx[i]; idx[i] = idx[j]; idx[j] = t; j--; } }
    int nl = i - first; if (nl == 0 || nl == count) nl = count / 2;
    int l = build(first, nl); int r = build(first + nl, count - nl);
    nodes[me].left = l; nodes[me].right = r; nodes[me].count = 0; return me;
}
static int boxHit(const Node *n, V o, V inv, double tmax) {
    double t0 = 0, t1 = tmax, a, b;
    a = (n->lo.x - o.x) * inv.x; b = (n->hi.x - o.x) * inv.x; t0 = fmax(t0, fmin(a, b)); t1 = fmin(t1, fmax(a, b));
    a = (n->lo.y - o.y) * inv.y; b = (n->hi.y - o.y) * inv.y; t0 = fmax(t0, fmin(a, b)); t1 = fmin(t1, fmax(a, b));
    a = (n->lo.z - o.z) * inv.z; b = (n->hi.z - o.z) * inv.z; t0 = fmax(t0, fmin(a, b)); t1 = fmin(t1, fmax(a, b));
    return t0 <= t1;
}
static V TV(int t, int k) { F p = T[3 * t + k]; return v(p.x, p.y, p.z); }
static double triHit(int t, V o, V d) {
    V a = TV(t, 0), e1 = sub(TV(t, 1), a), e2 = sub(TV(t, 2), a), p = cross(d, e2);
    double det = dot(e1, p); if (fabs(det) < 1e-14) return -1; double inv = 1 / det;
    V s = sub(o, a); double u = dot(s, p) * inv; if (u < 0 || u > 1) return -1;
    V q = cross(s, e1); double w = dot(d, q) * inv; if (w < 0 || u + w > 1) return -1;
    double t2 = dot(e2, q) * inv; return t2 > 1e-4 ? t2 : -1;
}
static double trace(V o, V d, double tmax, int *hitTri) {
    V inv = v(1 / d.x, 1 / d.y, 1 / d.z); int stack[128], sp = 0; stack[sp++] = 0; double best = tmax; *hitTri = -1;
    while (sp) { const Node *n = &nodes[stack[--sp]]; if (!boxHit(n, o, inv, best)) continue;
        if (n->count) { for (int i = n->first; i < n->first + n->count; i++) { if (tag[idx[i]] == 3) continue; double t = triHit(idx[i], o, d); if (t > 0 && t < best) { best = t; *hitTri = idx[i]; } } }
        else { stack[sp++] = n->left; stack[sp++] = n->right; } }
    return best;
}

// ---- grids ----
#define LEVELS 3
#define DIRS 32
static const int SIDE[LEVELS] = {16, 16, 18};
static const int FIRST[LEVELS] = {0, 4096, 8192};
#define CELLS 14024
static const double Inset = 0.001, HalfVox = 0.5 + 1e-5;
typedef struct { int side, sub, n; double w, s; V lo; unsigned char *bits; } Grid;
static Grid G[LEVELS];
static unsigned char *buf;
#define OFF_OCC 12116800L
#define OFF_TAPS 17950784L
#define OFF_FILT 33096704L
static uint32_t occWord(int cell, int i) { return ((uint32_t *)(buf + OFF_OCC))[cell * 2 + i]; }
static double gpuTapPass(int slot, int cell) { uint32_t *t = (uint32_t *)(buf + OFF_TAPS); return (t[2 * ((long)slot * CELLS + cell)] & 0xffff) / 65535.0; }

static int marked(const Grid *g, int x, int y, int z) {
    if (x < 0 || y < 0 || z < 0 || x >= g->n || y >= g->n || z >= g->n) return 0;
    return g->bits[((size_t)z * g->n + y) * g->n + x];
}
static int inBoxW(const Grid *g, V p) { V q = mul(sub(p, g->lo), 1 / g->w); return q.x >= 0 && q.y >= 0 && q.z >= 0 && q.x < g->side && q.y < g->side && q.z < g->side; }
static double shareAt(int L, V pc, double span) {  // pc in level cells from the grid's low corner
    V off = add(pc, mul(G[L].lo, 1 / G[L].w));
    double m = fmax(fabs(off.x), fmax(fabs(off.y), fabs(off.z)));
    return fmin(1, fmax(0, 0.5 * SIDE[L] - span - m));
}
static double cellShare(int L, int cx, int cy, int cz) { return shareAt(L, v(cx + 0.5, cy + 0.5, cz + 0.5), 0); }

// ---- mark rules (markrays.c's prism test) ----
static double maxAbs(V n) { return fmax(fabs(n.x), fmax(fabs(n.y), fabs(n.z))); }
static double l1(V n) { return fabs(n.x) + fabs(n.y) + fabs(n.z); }
static int overlaps(V c, V t0, V t1, V t2, V n, double lo, double hi, int thin) {
    V P[6] = {add(t0, mul(n, lo)), add(t1, mul(n, lo)), add(t2, mul(n, lo)), add(t0, mul(n, hi)), add(t1, mul(n, hi)), add(t2, mul(n, hi))};
    int np = hi > lo ? 6 : 3;
    for (int k = 0; k < 3; k++) {
        double mn = 1e30, mx = -1e30; for (int i = 0; i < np; i++) { double s = comp(P[i], k) - comp(c, k); mn = fmin(mn, s); mx = fmax(mx, s); }
        if (mn > HalfVox || mx < -HalfVox) return 0;
    }
    double R = HalfVox * (thin ? maxAbs(n) : l1(n));
    double d = dot(n, sub(c, t0));
    if (d < lo - R || d > hi + R) return 0;
    V E[4] = {sub(t1, t0), sub(t2, t1), sub(t0, t2), n};
    for (int A = 0; A < 3; A++) {
        int u = (A + 1) % 3, w = (A + 2) % 3;
        for (int e = 0; e < (np == 6 ? 4 : 3); e++) {
            double mu = -comp(E[e], w), mv = comp(E[e], u);
            if (fabs(mu) + fabs(mv) < 1e-12) continue;
            double r = HalfVox * (thin ? fmax(fabs(mu), fabs(mv)) : fabs(mu) + fabs(mv));
            double mn = 1e30, mx = -1e30;
            for (int i = 0; i < np; i++) { double s = mu * (comp(P[i], u) - comp(c, u)) + mv * (comp(P[i], w) - comp(c, w)); mn = fmin(mn, s); mx = fmax(mx, s); }
            if (mn > r || mx < -r) return 0;
        }
    }
    return 1;
}
// rule: 0 current (box, +inset), 1 thin (diamond, +inset), 2 thin+halfback (diamond, -0.5 max|n|)
static void markGrid(Grid *g, int rule) {
    memset(g->bits, 0, (size_t)g->n * g->n * g->n);
    #pragma omp parallel for schedule(dynamic, 256)
    for (int t = 0; t < NT; t++) {
        if (tag[t] == 3) continue;
        V a = mul(sub(TV(t, 0), g->lo), 1 / g->s), b = mul(sub(TV(t, 1), g->lo), 1 / g->s), c = mul(sub(TV(t, 2), g->lo), 1 / g->s);
        V raw = cross(sub(b, a), sub(c, a)); double len2 = dot(raw, raw); if (len2 <= 1e-24) continue;
        V n = mul(raw, 1 / sqrt(len2));
        double sh = rule == 2 ? -0.5 * maxAbs(n) : rule == 3 ? 0.0 : rule == 4 ? -0.5 * l1(n) : rule == 5 ? -0.25 * maxAbs(n) : Inset / g->s; int thin = rule >= 1 && rule != 4;
        int i0[3], i1[3], skip = 0;
        for (int k = 0; k < 3; k++) {
            double mn = fmin(comp(a, k), fmin(comp(b, k), comp(c, k))) + sh * comp(n, k);
            double mx = fmax(comp(a, k), fmax(comp(b, k), comp(c, k))) + sh * comp(n, k);
            i0[k] = (int)floor(mn - 1); i1[k] = (int)floor(mx + 1);
            if (i1[k] < 0 || i0[k] >= g->n) skip = 1;
            if (i0[k] < 0) i0[k] = 0; if (i1[k] >= g->n) i1[k] = g->n - 1;
        }
        if (skip) continue;
        for (int x = i0[0]; x <= i1[0]; x++) for (int y = i0[1]; y <= i1[1]; y++) for (int z = i0[2]; z <= i1[2]; z++) {
            size_t k = ((size_t)z * g->n + y) * g->n + x; if (g->bits[k]) continue;
            if (overlaps(v(x + 0.5, y + 0.5, z + 0.5), a, b, c, n, sh, sh, thin)) g->bits[k] = 1;
        }
    }
}

// ---- DDA in one level's sub-voxels (gridSegmentClear); returns 1 if clear, else 0 and the blocking sub-voxel ----
static int segClear(const Grid *g, V A, V B, int *hit) {
    V w = sub(B, A); double len = sqrt(dot(w, w));
    if (len < 1e-9) { int x = (int)floor(A.x), y = (int)floor(A.y), z = (int)floor(A.z); if (marked(g, x, y, z)) { if (hit) { hit[0] = x; hit[1] = y; hit[2] = z; } return 0; } return 1; }
    V p0 = add(A, mul(w, 1e-5));
    int vv[3] = {(int)floor(p0.x), (int)floor(p0.y), (int)floor(p0.z)}, st[3]; double tMax[3], tD[3];
    V pe = sub(B, mul(w, 1e-5)); int ev[3] = {(int)floor(pe.x), (int)floor(pe.y), (int)floor(pe.z)};
    for (int k = 0; k < 3; k++) { double wk = comp(w, k); st[k] = wk > 0 ? 1 : -1;
        if (fabs(wk) > 1e-6) { tD[k] = fabs(1 / wk); double bound = vv[k] + (wk > 0 ? 1 : 0); double tm = (bound - comp(A, k)) / wk; tMax[k] = tm > 0 ? tm : 1e-5; }
        else { tD[k] = 1e30; tMax[k] = 1e30; } }
    for (int step = 0; step < 4096; step++) {
        if (marked(g, vv[0], vv[1], vv[2])) { if (hit) { hit[0] = vv[0]; hit[1] = vv[1]; hit[2] = vv[2]; } return 0; }
        double tMin = fmin(tMax[0], fmin(tMax[1], tMax[2]));
        if ((vv[0] == ev[0] && vv[1] == ev[1] && vv[2] == ev[2]) || tMin >= 1.0 - 1e-5) return 1;
        double tie = tMin + 1e-5; for (int k = 0; k < 3; k++) if (tMax[k] <= tie) { vv[k] += st[k]; tMax[k] += tD[k]; }
    }
    return 1;
}
static double exitT(const Grid *g, V o, V d) {  // world
    double t = 1e30; for (int k = 0; k < 3; k++) { double dk = comp(d, k); if (fabs(dk) < 1e-12) continue;
        double b = dk > 0 ? comp(g->lo, k) + g->side * g->w : comp(g->lo, k); t = fmin(t, (b - comp(o, k)) / dk); }
    return t;
}
static V toVox(const Grid *g, V p) { return mul(sub(p, g->lo), 1 / g->s); }
// A world segment through the finest level (>= minLevel, <= maxLevel) that holds each point. 1 = clear.
static int marchWorld(V a, V b, int minLevel, int maxLevel) {
    V d = sub(b, a); double len = sqrt(dot(d, d)); if (len < 1e-12) return 1; d = mul(d, 1 / len);
    double t = 0; V p = a;
    while (t < len - 1e-9) {
        int L = minLevel; while (L < maxLevel && !inBoxW(&G[L], p)) L++;
        if (!inBoxW(&G[L], p)) return 1;
        double te = fmin(exitT(&G[L], p, d), len - t); V q = add(p, mul(d, te));
        if (!segClear(&G[L], toVox(&G[L], p), toVox(&G[L], q), NULL)) return 0;
        p = add(q, mul(d, 1e-7)); t += te + 1e-7;
    }
    return 1;
}
static int marchOpen(V o, V d) {  // to the outer box's face
    double tEnd = exitT(&G[LEVELS - 1], o, d); if (tEnd <= 0) return 1;
    return marchWorld(o, add(o, mul(d, tEnd)), 0, LEVELS - 1);
}

// ---- taps ----
static void dirStep(int d, int st[3]) {
    int oct = d / 4, major = d % 4; for (int k = 0; k < 3; k++) st[k] = 1; if (major < 3) st[major] = 3;
    int sg[3] = {oct & 1, (oct >> 1) & 1, oct >> 2}; for (int k = 0; k < 3; k++) st[k] *= 1 - 2 * sg[k];
}
static int majorAxis(const int st[3]) { int m0 = abs(st[0]), m1 = abs(st[1]), m2 = abs(st[2]); return m0 >= (m1 > m2 ? m1 : m2) ? 0 : (m1 >= m2 ? 1 : 2); }
static double sweepTap(const int st[3], int i, int off[3]) {
    int ax = majorAxis(st), u = (ax + 1) % 3, w = (ax + 2) % 3;
    double su = (double)abs(st[u]) / abs(st[ax]), sv = (double)abs(st[w]) / abs(st[ax]);
    int cu = i % 2, cv = i / 2;
    double wu = cu ? su : 1 - su, wv = cv ? sv : 1 - sv;
    off[0] = off[1] = off[2] = 0;
    off[ax] = -(st[ax] > 0 ? 1 : -1); off[u] = -cu * (st[u] > 0 ? 1 : -1); off[w] = -cv * (st[w] > 0 ? 1 : -1);
    return wu * wv;
}
static int tapSlot(int x, int y, int z) { return (x + 1) + 3 * (y + 1) + 9 * (z + 1); }
static void rayBasis(V w, V *bu, V *bv) {
    double len2 = dot(w, w); if (len2 <= 1e-12) { *bu = v(1, 0, 0); *bv = v(0, 1, 0); return; }
    V d = mul(w, 1 / sqrt(len2)); V ad = v(fabs(d.x), fabs(d.y), fabs(d.z));
    V ref = ad.x <= fmin(ad.y, ad.z) ? v(1, 0, 0) : (ad.y <= ad.z ? v(0, 1, 0) : v(0, 0, 1));
    *bu = norm(cross(d, ref)); *bv = cross(d, *bu);
}
static void clipRay(V start, V w, V off, double minSpan, V *s, V *ww) {
    double t0 = 0, t1 = 1;
    for (int i = 0; i < 3; i++) if (fabs(comp(w, i)) > minSpan) { double inv = 1 / comp(w, i); t0 = fmax(t0, -comp(off, i) * inv); t1 = fmin(t1, 1 - comp(off, i) * inv); }
    if (t1 > t0 + 1e-4) { *s = add(add(start, off), mul(w, t0)); *ww = mul(w, t1 - t0); } else { *s = start; *ww = w; }
}
// marchBorderSegment's owner rule: the level itself inside its box, else its parent. Returns 1 if clear, else auth.
static int borderSeg(int L, V o, V w, double *auth) {
    int hasParent = L + 1 < LEVELS; V d = w; double len = sqrt(dot(d, d)); if (len < 1e-12) return 1; d = mul(d, 1 / len);
    double t = 0; V p = o;
    while (t < len - 1e-9) {
        int own = inBoxW(&G[L], add(p, mul(d, 1e-6)));
        int Lo = (own || !hasParent) ? L : L + 1;
        double te = len - t; if (own && hasParent) te = fmin(te, exitT(&G[L], p, d));
        V q = add(p, mul(d, te)); int hit[3];
        if (!segClear(&G[Lo], toVox(&G[Lo], p), toVox(&G[Lo], q), hit)) {
            int sb = G[Lo].sub; *auth = (Lo == LEVELS - 1) ? cellShare(Lo, hit[0] / sb, hit[1] / sb, hit[2] / sb) : 1.0; return 0; }
        p = add(q, mul(d, 1e-7)); t += te + 1e-7;
    }
    return 1;
}
static V cellCenter(int L, int x, int y, int z) { return add(G[L].lo, mul(v(x + 0.5, y + 0.5, z + 0.5), G[L].w)); }
static V parentCenterOf(int L, V world) {
    const Grid *P = &G[L + 1]; V q = mul(sub(world, P->lo), 1 / P->w); int c[3];
    for (int k = 0; k < 3; k++) { int i = (int)floor(comp(q, k)); c[k] = i < 0 ? 0 : i >= P->side ? P->side - 1 : i; }
    return cellCenter(L + 1, c[0], c[1], c[2]);
}
static float *PASS;  // [cell * 27 + slot]
static double bundlePass(int L, V to, V via, V from, int two) {
    double minSpan = G[L].s;  // one sub-voxel of the level
    V w1 = sub(via, to), w2 = sub(from, via); V bu1, bv1, bu2, bv2; rayBasis(w1, &bu1, &bv1); bu2 = bu1; bv2 = bv1; if (two) rayBasis(w2, &bu2, &bv2);
    double sum = 0;
    for (int r = 0; r < 16; r++) {
        double s0 = (((r & 3) + 0.5) * 0.25 - 0.5) * minSpan, s1 = (((r >> 2) + 0.5) * 0.25 - 0.5) * minSpan;
        V st, sw; clipRay(to, w1, add(mul(bu1, s0), mul(bv1, s1)), minSpan, &st, &sw);
        double auth = 0; int clear = borderSeg(L, st, sw, &auth);
        if (clear && two) { clipRay(via, w2, add(mul(bu2, s0), mul(bv2, s1)), minSpan, &st, &sw); clear = borderSeg(L, st, sw, &auth); }
        sum += clear ? 1.0 : 1.0 - auth;
    }
    return sum / 16;
}
static void computeTaps(void) {
    #pragma omp parallel for schedule(dynamic, 16)
    for (int cell = 0; cell < CELLS; cell++) {
        int L = cell >= FIRST[2] ? 2 : cell >= FIRST[1] ? 1 : 0, loc = cell - FIRST[L], side = SIDE[L];
        int cx = loc % side, cy = (loc / side) % side, cz = loc / (side * side);
        V to = cellCenter(L, cx, cy, cz);
        for (int slot = 0; slot < 27; slot++) {
            int tv[3] = {slot % 3 - 1, (slot / 3) % 3 - 1, slot / 9 - 1};
            double pass = 1;
            if (slot == 13) {
                if (L + 1 < LEVELS && cellShare(L, cx, cy, cz) < 1) pass = bundlePass(L, to, parentCenterOf(L, to), parentCenterOf(L, to), 0);
            } else {
                int s[3] = {cx - tv[0], cy - tv[1], cz - tv[2]};
                V vf = cellCenter(L, s[0], s[1], s[2]);
                int in = s[0] >= 0 && s[1] >= 0 && s[2] >= 0 && s[0] < side && s[1] < side && s[2] < side;
                if (in || L + 1 == LEVELS) pass = bundlePass(L, to, vf, vf, 0);
                else pass = bundlePass(L, to, vf, parentCenterOf(L, vf), 1);
            }
            PASS[cell * 27 + slot] = (float)pass;
        }
    }
}

// ---- prep, sweep, filter ----
static int TAPROUND = 0, EDGERAYS = 0;
static float *FIELD;  // [ (DIRS*FIRST[L] + d*cells + local) ]
static long fieldIndex(int L, int d, int local) { return (long)DIRS * FIRST[L] + (long)d * SIDE[L] * SIDE[L] * SIDE[L] + local; }
static float *RAYOPEN;  // L2 cells x DIRS: a straight ray from the center against the light's direction reaches the box
static double parentOut(int L, int d, V world) {
    if (L + 1 == LEVELS) return 1.0;
    const Grid *P = &G[L + 1]; V q = mul(sub(world, P->lo), 1 / P->w); int c[3];
    for (int k = 0; k < 3; k++) { int i = (int)floor(comp(q, k)); c[k] = i < 0 ? 0 : i >= P->side ? P->side - 1 : i; }
    return FIELD[fieldIndex(L + 1, d, c[0] + P->side * (c[1] + P->side * c[2]))];
}
static void sweepAll(void) {
    for (int L = LEVELS - 1; L >= 0; L--) {
        int side = SIDE[L];
        #pragma omp parallel for schedule(dynamic, 1)
        for (int d = 0; d < DIRS; d++) {
            int st[3]; dirStep(d, st); int ax = majorAxis(st), u = (ax + 1) % 3, w = (ax + 2) % 3;
            int off[4][3]; double fr[4]; for (int i = 0; i < 4; i++) fr[i] = sweepTap(st, i, off[i]);
            for (int sl = 0; sl < side; sl++) {
                int a = st[ax] > 0 ? sl : side - 1 - sl;
                for (int j = 0; j < side; j++) for (int k = 0; k < side; k++) {
                    int c[3]; c[ax] = a; c[u] = j; c[w] = k;
                    int loc = c[0] + side * (c[1] + side * c[2]), cell = FIRST[L] + loc;
                    double share = cellShare(L, c[0], c[1], c[2]);
                    double out = 0;
                    for (int i = 0; i < 4; i++) {
                        if (fr[i] <= 0) continue;
                        double pass = PASS[cell * 27 + tapSlot(-off[i][0], -off[i][1], -off[i][2])];
                        if (TAPROUND) pass = pass >= 0.5 ? 1.0 : 0.0;
                        double wt = fr[i] * pass * share; if (wt <= 0) continue;
                        int nb[3] = {c[0] + off[i][0], c[1] + off[i][1], c[2] + off[i][2]};
                        double up;
                        if (nb[0] >= 0 && nb[1] >= 0 && nb[2] >= 0 && nb[0] < side && nb[1] < side && nb[2] < side) up = FIELD[fieldIndex(L, d, nb[0] + side * (nb[1] + side * nb[2]))];
                        else up = parentOut(L, d, cellCenter(L, nb[0], nb[1], nb[2]));
                        out += wt * up;
                    }
                    if (share < 1) {
                        double hp = PASS[cell * 27 + 13];
                        if (L == LEVELS - 1 && EDGERAYS) hp = RAYOPEN[loc * DIRS + d];
                        out += (1 - share) * hp * parentOut(L, d, cellCenter(L, c[0], c[1], c[2]));
                    }
                    FIELD[fieldIndex(L, d, loc)] = (float)fmin(out, 65504);
                }
            }
        }
    }
}
static double *LOBE;  // [cell * 6 + side]
static void filterAll(void) {
    for (int cell = 0; cell < CELLS; cell++) {
        int L = cell >= FIRST[2] ? 2 : cell >= FIRST[1] ? 1 : 0, loc = cell - FIRST[L];
        for (int s = 0; s < 6; s++) {
            double n[3] = {0, 0, 0}; n[s / 2] = s % 2 ? -1 : 1; double acc = 0, tot = 0;
            for (int d = 0; d < DIRS; d++) { int st[3]; dirStep(d, st); double l = sqrt((double)st[0] * st[0] + st[1] * st[1] + st[2] * st[2]);
                double c = -(st[0] * n[0] + st[1] * n[1] + st[2] * n[2]) / l; if (c <= 0) continue; acc += c * FIELD[fieldIndex(L, d, loc)]; tot += c; }
            LOBE[cell * 6 + s] = acc / tot;
        }
    }
}

// ---- reader ----
static int DBG = 0, VISHYB = 0; static double PLANECUT = 2.0;
// The binary DDA from the point where the segment leaves the start sub-voxel to the end.
static int clearPastStart(const Grid *g, V A, V B) {
    V w = sub(B, A); double te = 1e30;
    for (int k = 0; k < 3; k++) { double wk = comp(w, k); if (fabs(wk) < 1e-12) continue; double c0 = floor(comp(A, k)); double b = wk > 0 ? c0 + 1 : c0; te = fmin(te, (b - comp(A, k)) / wk); }
    if (te >= 1) return 1;
    return segClear(g, add(A, mul(w, te + 1e-6)), B, NULL);
}
static int VISBIN = 0, START = 0, STEPK = 4, EXACTREAD = 0;
static double *EXL;  // exact lobes [cell*6+side]
static double *RL;   // the lobes the reader reads
static double occTri(const Grid *g, V pv) {
    V u = sub(pv, v(0.5, 0.5, 0.5)); int x = (int)floor(u.x), y = (int)floor(u.y), z = (int)floor(u.z);
    double fx = u.x - x, fy = u.y - y, fz = u.z - z, s = 0;
    for (int i = 0; i < 8; i++) { int a = i & 1, b = i >> 1 & 1, c = i >> 2; s += (a ? fx : 1 - fx) * (b ? fy : 1 - fy) * (c ? fz : 1 - fz) * marked(g, x + a, y + b, z + c); }
    return s;
}
static double occB(const Grid *g, int axis, int k, double uc, double vc) {
    int ua = (axis + 1) % 3, va = (axis + 2) % 3; double uu = uc - 0.5, vv = vc - 0.5; int u0 = (int)floor(uu), v0 = (int)floor(vv);
    double fu = uu - u0, fv = vv - v0, s = 0;
    for (int i = 0; i < 4; i++) { int a = i & 1, b = i >> 1; int p[3]; p[axis] = k; p[ua] = u0 + a; p[va] = v0 + b; s += (a ? fu : 1 - fu) * (b ? fv : 1 - fv) * marked(g, p[0], p[1], p[2]); }
    return s;
}
static double segVis(const Grid *g, V st, double startOcc, V tg, double endOcc) {
    double mx = fmax(startOcc, endOcc); if (mx >= 1) return 0; V d = sub(tg, st);
    for (int axis = 0; axis < 3; axis++) { double da = comp(d, axis); if (fabs(da) <= 1e-6) continue;
        int ua = (axis + 1) % 3, va = (axis + 2) % 3; double a = comp(st, axis), b = comp(tg, axis);
        int kLo = da > 0 ? (int)floor(a - 0.5) + 1 : (int)ceil(b - 0.5), kHi = da > 0 ? (int)floor(b - 0.5) : (int)ceil(a - 0.5) - 1;
        if (kLo < 0) kLo = 0; if (kHi > g->n - 1) kHi = g->n - 1;
        for (int k = kLo; k <= kHi; k++) { double t = (k + 0.5 - a) / da; if (t > 0 && t < 1) {
{ double o = occB(g, axis, k, comp(st, ua) + t * comp(d, ua), comp(st, va) + t * comp(d, va)); if (o >= PLANECUT) o = 1; mx = fmax(mx, o); } if (mx >= 1) return 0; } } }
    return fmax(0, 1 - mx);
}
static int startBlocked(const Grid *g, V stv) {  // stv in sub-voxels
    if (VISBIN) return marked(g, (int)floor(stv.x), (int)floor(stv.y), (int)floor(stv.z));
    return occTri(g, stv) >= 1;
}
// One level's lobe-weighted transmission at world p with normal n. *black = the start was blocked.
static double readLevel(int L, V p, V n, int *black) {
    Grid *g = &G[L]; double w = g->w; int side = SIDE[L], last = side - 1, sb = g->sub;
    V pc = mul(sub(p, g->lo), 1 / w);
    V local = add(pc, sub(mul(n, 0.45), v(0.5, 0.5, 0.5)));
    local = v(fmin(fmax(local.x, 0), last), fmin(fmax(local.y, 0), last), fmin(fmax(local.z, 0), last));
    int base[3] = {(int)floor(local.x), (int)floor(local.y), (int)floor(local.z)}; V f = sub(local, v(base[0], base[1], base[2]));
    *black = 0;
    // the start: world point and the level whose marks test it
    int SL = L; V stw = add(p, mul(n, 0.25 * w + Inset));
    if (!EXACTREAD) {
        if (START == 2 || START == 3) {  // finest level that holds the start
            for (int F = 0; F <= L; F++) { V s = add(p, mul(n, 0.25 * G[F].w + Inset)); if (inBoxW(&G[F], s)) { SL = F; stw = s; break; } }
        }
        int ok = !startBlocked(&G[SL], toVox(&G[SL], stw));
        if (!ok && (START == 1 || START == 3)) {
            for (int k = 2; k <= STEPK && !ok; k++) { V s = add(p, mul(n, k * G[SL].s + Inset)); if (!startBlocked(&G[SL], toVox(&G[SL], s))) { ok = 1; stw = s; } }
        }
        if (!ok) { *black = 1; return 0; }
    }
    V st = toVox(g, stw); double startOcc = (EXACTREAD || VISBIN || SL != L) ? 0 : occTri(g, st);
    double wFront = 0, wVis = 0, acc = 0;
    int lo = (sb / 2) - 1, hi = sb / 2;  // the inner 2x2x2 sub-voxels around a cell center
    for (int i = 0; i < 8; i++) {
        int cc[3] = {base[0] + (i & 1), base[1] + (i >> 1 & 1), base[2] + (i >> 2)}; for (int k = 0; k < 3; k++) if (cc[k] > last) cc[k] = last;
        V cen = v(cc[0] + 0.5, cc[1] + 0.5, cc[2] + 0.5); if (dot(sub(cen, pc), n) <= 0) continue;
        double wt = ((i & 1) ? f.x : 1 - f.x) * ((i >> 1 & 1) ? f.y : 1 - f.y) * ((i >> 2) ? f.z : 1 - f.z);
        wFront += wt; if (wt <= 0) continue;
        double vis;
        V cw = add(g->lo, mul(cen, w));
        if (EXACTREAD) { V dd = sub(cw, stw); double len = sqrt(dot(dd, dd)); int h; trace(stw, mul(dd, 1 / len), len, &h); vis = h < 0; }
        else {
            int inner = 0; for (int a = lo; a <= hi; a++) for (int b = lo; b <= hi; b++) for (int c2 = lo; c2 <= hi; c2++) inner += marked(g, cc[0] * sb + a, cc[1] * sb + b, cc[2] * sb + c2);
            double endOcc = inner / 8.0; if (endOcc >= 1) continue;
            if (SL != L) vis = marchWorld(stw, cw, SL, L) ? 1.0 - (VISBIN ? 0 : endOcc) : 0;
            else if (VISBIN) vis = segClear(g, st, mul(cen, sb), NULL);
            else vis = segVis(g, st, startOcc, mul(cen, sb), endOcc);
            if (VISHYB && vis > 0 && !clearPastStart(g, st, mul(cen, sb))) vis = 0;
        }
        double wv = wt * vis; if (wv <= 0) continue;
        int cell = FIRST[L] + cc[0] + side * (cc[1] + side * cc[2]);
        double *lb = RL + cell * 6; V ww = v(n.x * n.x, n.y * n.y, n.z * n.z);
        double lob = ww.x * lb[0 + (n.x < 0)] + ww.y * lb[2 + (n.y < 0)] + ww.z * lb[4 + (n.z < 0)];
        wVis += wv; acc += wv * lob;
        if (DBG) fprintf(stderr, "  L%d corner (%d %d %d) wt %.3f vis %.3f lobe %.4f lobes %.3f %.3f %.3f %.3f %.3f %.3f\n", L, cc[0], cc[1], cc[2], wt, vis, lob, lb[0], lb[1], lb[2], lb[3], lb[4], lb[5]);
    }
    double denom = fmax(wVis, 0.25 * wFront);
    return denom > 1e-6 ? acc / denom : 0;
}
// applyLightVolumeSplit's d.a. *black = a level with weight had a blocked start.
static double readDA(V p, V n, int *blackAny) {
    double d = 1, rem = 1; *blackAny = 0;
    for (int L = 0; L < LEVELS && rem > 0; L++) {
        V pc = mul(sub(p, G[L].lo), 1 / G[L].w);
        double wgt = rem * shareAt(L, pc, 1.5); if (wgt == 0) continue;
        int bl; double a = readLevel(L, p, n, &bl); if (DBG) fprintf(stderr, " level %d weight %.3f a %.4f black %d\n", L, wgt, a, bl); if (bl && wgt > 0.05) *blackAny = 1;
        d += wgt * (a - 1); rem -= wgt;
    }
    return d;
}

static double cam[13];
static int primary(double pxx, double pyy, V *p, V *n) {
    V R = v(cam[0], cam[1], cam[2]), U = v(cam[3], cam[4], cam[5]), Fw = v(cam[6], cam[7], cam[8]);
    double x = 2 * (pxx + 0.5) / cam[11] - 1, y = 1 - 2 * (pyy + 0.5) / cam[12];
    V d = norm(add(Fw, add(mul(R, x * cam[9]), mul(U, y * cam[10])))); int tri;
    double t = trace(v(0, 0, 0), d, 1e4, &tri); if (tri < 0) return 0;
    V nn = norm(cross(sub(TV(tri, 1), TV(tri, 0)), sub(TV(tri, 2), TV(tri, 0)))); if (dot(nn, d) > 0) nn = mul(nn, -1);
    *p = mul(d, t); *n = nn; return 1;
}
static const char *env(const char *k, const char *def) { const char *s = getenv(k); return s ? s : def; }

int main(int argc, char **argv) {
    if (argc < 8) { fprintf(stderr, "usage\n"); return 1; }
    FILE *f = fopen(argv[1], "rb"); fseek(f, 0, SEEK_END); long bytes = ftell(f); fseek(f, 0, SEEK_SET);
    buf = malloc(bytes); if (fread(buf, 1, bytes, f) != (size_t)bytes) return 2; fclose(f);
    f = fopen(argv[2], "rb"); fseek(f, 0, SEEK_END); bytes = ftell(f); fseek(f, 0, SEEK_SET);
    NT = bytes / 36; T = malloc(bytes); if (fread(T, 1, bytes, f) != (size_t)bytes) return 2; fclose(f);
    tag = malloc(NT); f = fopen(argv[3], "rb"); if (fread(tag, 1, NT, f) != (size_t)NT) return 3; fclose(f);
    f = fopen(argv[4], "r"); for (int i = 0; i < 13; i++) if (fscanf(f, "%lf", &cam[i]) != 1) return 4; fclose(f);
    EXL = malloc(sizeof(double) * CELLS * 6); f = fopen(argv[6], "rb"); if (fread(EXL, sizeof(double), CELLS * 6, f) != CELLS * 6) return 5; fclose(f);
    const char *outp = argv[7]; char path[600];
    idx = malloc(sizeof(int) * NT); for (int i = 0; i < NT; i++) idx[i] = i; nodes = malloc(sizeof(Node) * 2 * NT + 16); build(0, NT);

    const char *marks = env("MARKS", "gpu"); int sub2 = atoi(env("SUB2", "4"));
    TAPROUND = !strcmp(env("TAPS", "frac"), "round"); EDGERAYS = !strcmp(env("EDGE", "hand"), "rays");
    VISBIN = !strcmp(env("VIS", "seg"), "bin"); START = env("START", "s0")[1] - '0'; STEPK = atoi(env("STEPK", "4"));
    EXACTREAD = !strcmp(env("READER", "marks"), "exact"); int lobesExact = !strcmp(env("LOBES", "sweep"), "exact") || EXACTREAD;
    int frame = atoi(env("FRAME", "0")); DBG = getenv("DBG") != NULL; VISHYB = !strcmp(env("VIS", "seg"), "hyb"); PLANECUT = atof(env("PLANECUT", "2"));
    float *grids = (float *)buf;
    for (int L = 0; L < LEVELS; L++) {
        Grid *g = &G[L]; g->side = SIDE[L]; g->sub = (L == 2) ? sub2 : 4; g->n = g->side * g->sub; g->w = grids[4 * L + 3]; g->s = g->w / g->sub;
        g->lo = v(grids[4 * L], grids[4 * L + 1], grids[4 * L + 2]); g->bits = calloc((size_t)g->n * g->n * g->n, 1);
        if (!strcmp(marks, "gpu")) {
            if (g->sub != 4) { fprintf(stderr, "gpu marks need 4\n"); return 6; }
            for (int cz = 0; cz < g->side; cz++) for (int cy = 0; cy < g->side; cy++) for (int cx = 0; cx < g->side; cx++) {
                int cell = FIRST[L] + cx + g->side * (cy + g->side * cz);
                for (int b = 0; b < 64; b++) if (occWord(cell, b >> 5) >> (b & 31) & 1) {
                    int x = cx * 4 + (b & 3), y = cy * 4 + (b >> 2 & 3), z = cz * 4 + (b >> 4);
                    g->bits[((size_t)z * g->n + y) * g->n + x] = 1; }
            }
        } else markGrid(g, !strcmp(marks, "current") ? 0 : !strcmp(marks, "thin") ? 1 : !strcmp(marks, "centered") ? 3 : !strcmp(marks, "boxhalfback") ? 4 : !strcmp(marks, "quarterback") ? 5 : 2);
    }
    fprintf(stderr, "marks %s done\n", marks);
    PASS = malloc(sizeof(float) * CELLS * 27); computeTaps();
    if (!strcmp(marks, "gpu")) {  // validation: CPU tap passes against the dump's
        double se = 0; long n = 0, big = 0;
        for (int cell = 0; cell < CELLS; cell++) for (int s = 0; s < 27; s++) { if (s == 13) continue; double e = PASS[cell * 27 + s] - gpuTapPass(s, cell); se += fabs(e); n++; big += fabs(e) > 0.07; }
        fprintf(stderr, "tap pass vs GPU: mean |err| %.5f, %ld of %ld off by > 1 ray\n", se / n, big, n);
    }
    RAYOPEN = calloc((size_t)18 * 18 * 18 * DIRS, sizeof(float));
    if (EDGERAYS) {
        #pragma omp parallel for schedule(dynamic, 8)
        for (int loc = 0; loc < 18 * 18 * 18; loc++) {
            int cx = loc % 18, cy = (loc / 18) % 18, cz = loc / 324; if (cellShare(2, cx, cy, cz) >= 1) continue;
            V o = cellCenter(2, cx, cy, cz);
            for (int d = 0; d < DIRS; d++) { int st[3]; dirStep(d, st); RAYOPEN[loc * DIRS + d] = marchOpen(o, norm(v(-st[0], -st[1], -st[2]))); }
        }
    }
    FIELD = calloc((size_t)CELLS * DIRS, sizeof(float)); sweepAll();
    LOBE = malloc(sizeof(double) * CELLS * 6); filterAll();
    RL = lobesExact ? EXL : LOBE;
    if (getenv("READMARKS")) { const char *rm = getenv("READMARKS"); for (int L = 0; L < LEVELS; L++) markGrid(&G[L], !strcmp(rm, "current") ? 0 : !strcmp(rm, "thin") ? 1 : 2); fprintf(stderr, "reader marks %s\n", rm); }
    // lobe leak stats against exact
    { double ex = 0, sh = 0; long cnt = 0, m = 0;
      for (int i = 0; i < CELLS * 6; i++) { if (EXL[i] >= 0.9) continue; double e = LOBE[i] - EXL[i]; m++; if (e > 0) ex += e; else sh -= e; if (e > 0.1) cnt++; }
      snprintf(path, sizeof path, "%s.lobes.txt", outp); FILE *o = fopen(path, "w");
      fprintf(o, "excess %.4f shortfall %.4f over01 %ld of %ld\n", ex / m, sh / m, cnt, m);
      double up[2] = {0, 0}; for (int cz = 16; cz <= 17; cz++) { double s = 0; int k = 0; for (int cy = 9; cy <= 10; cy++) for (int cx = 6; cx <= 9; cx++) { s += LOBE[(8192 + cx + 18 * (cy + 18 * cz)) * 6 + 2]; k++; } up[cz - 16] = s / k; }
      fprintf(o, "roof_up z7.35 %.3f z8.35 %.3f\n", up[0], up[1]); fclose(o); }
    snprintf(path, sizeof path, "%s.lobes.f64", outp); { FILE *o = fopen(path, "wb"); fwrite(LOBE, sizeof(double), CELLS * 6, o); fclose(o); }
    // region pixels
    snprintf(path, sizeof path, "%s.regions.tsv", outp); FILE *px = fopen(path, "w");
    f = fopen(argv[5], "r"); char region[64]; double pxx, pyy;
    while (fscanf(f, "%63s %lf %lf", region, &pxx, &pyy) == 3) {
        V p, n; if (!primary(pxx, pyy, &p, &n)) continue; if (DBG) fprintf(stderr, "%s px %g %g p %.3f %.3f %.3f n %.3f %.3f %.3f\n", region, pxx, pyy, p.x, p.y, p.z, n.x, n.y, n.z); int bl; double da = readDA(p, n, &bl);
        fprintf(px, "%s\t%g\t%g\t%.5f\t%d\n", region, pxx, pyy, da, bl);
    }
    fclose(f); fclose(px);
    if (frame > 0) {
        int W = (int)cam[11] / frame, H = (int)cam[12] / frame; float *img = malloc(sizeof(float) * W * H * 2);
        #pragma omp parallel for schedule(dynamic, 4)
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) {
            V p, n; float da = NAN, bl = 0;
            if (primary(x * frame + frame * 0.5 - 0.5, y * frame + frame * 0.5 - 0.5, &p, &n)) { int b; da = (float)readDA(p, n, &b); bl = (float)b; }
            img[2 * (y * W + x)] = da; img[2 * (y * W + x) + 1] = bl;
        }
        snprintf(path, sizeof path, "%s.frame.f32", outp); FILE *o = fopen(path, "wb"); fwrite(&W, 4, 1, o); fwrite(&H, 4, 1, o); fwrite(img, sizeof(float), W * H * 2, o); fclose(o);
    }
    fprintf(stderr, "done\n");
    return 0;
}
