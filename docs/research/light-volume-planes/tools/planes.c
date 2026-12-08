// Issue #146: planes per cell in the light volume, on the CPU. Research tool code, not engine code.
// A copy of docs/research/cabin-open-share-fix/tools/pipe.c (with the #142 gates) plus MARKS=planes.
// marks or planes -> tap passes -> prep weights (no covers) -> sweep (32 directions) -> filter (6 lobes)
// -> reader (volumeSampleLobes + the level blend of applyLightVolumeSplit) -> d.a per pixel.
// Build: gcc -O3 -fopenmp -o planes planes.c -lm
// planes <volume.bin> <tris.bin> <tags.bin> <camera.txt> <pixels.txt> <exact_lobes.f64> <outprefix>
// The planes (MARKS=planes; README.md has the model and the chosen values):
//   PB      height bins per signed facing (default 1; chosen 3)    PK  planes a cell keeps, largest area first (default 6)
//   PM      mask columns per cell side (4 or 8)                     PMC 0 point mask | 1 spread along the axis | 2 conservative
//   POVER   0 drop the bins past PK | 1 merge them into the kept plane of the nearest normal
//   SIDED   2 a plane blocks both ways | 1 only a segment that enters it from its front
//   PMARGIN a cell's planes also block this many cells past the cell's faces (chosen 0.125)
//   PLREAD  0 the reader tests its level's planes | 1 the finest level's planes along the segment
//   PSTART  the reader's start off the surface in m (default -1: 0.25 cell + CaptureInset, as the exact reader)
//   PSKIP   crossings nearer than this to the start are ignored (m)
//   BUNDLE  tap rays: 1 the 16-ray bundle one sub-voxel wide | 0.5 half as wide | 0 the center line alone (chosen)
//   TAPCUT  a rounded tap passes at or above this share (default 0.5)
// Diagnostics: PX="x y" traces one frame pixel's corners; SWEEPDBG="L x y z" follows a cell's brightest wrong direction
// upstream; TAPCMP=<file> compares each in-grid tap with 16 rays on the triangles; FACEVIS=1 compares the face
// visibility of planes and today's sweep marks with rays on the triangles.
// The rest, from pipe.c:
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
#include <omp.h>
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

// ---- planes per cell (#146) ----
// Each cell keeps up to PK planes. A plane is a unit normal n, an offset d (n.x = d, world), the axis of its bucket
// (the triangles' dominant normal axis) and a PM x PM mask over the cell's face across that axis.
// Bins: a sample's bin is its signed dominant axis (6) times PB height bins. A cell keeps its PK largest bins.
typedef struct { double n[3], d, area, c[3]; int axis, side; uint64_t mask; } Plane;
static const void *PEXCL;
#define MAXP 24
static int PMC = 0;
static int PLANES = 0, PK = 6, PB = 1, PM = 4, POVER = 0, SIDED = 2, PLREAD = 0, PDILATE = 0, PLTAP = 0;
static double PSTART = -1, PSKIP = 0, PMARGIN = 0;
static Plane *PL[LEVELS]; static unsigned char *NPL[LEVELS];
static long PLSTAT[LEVELS][MAXP + 2]; static double PLDROP[LEVELS][2];
static long PREADS[2][2]; static long CAPN[LEVELS][3];  // [center samples, mask writes, mask-only weight writes]  // [reader | taps][segments, plane tests]
// 2D: does the triangle (au, av) overlap the column square [iu, iu+1] x [iv, iv+1]?
static int triSquare(const double *au, const double *av, int iu, int iv) {
    double mnu = fmin(au[0], fmin(au[1], au[2])), mxu = fmax(au[0], fmax(au[1], au[2])), mnv = fmin(av[0], fmin(av[1], av[2])), mxv = fmax(av[0], fmax(av[1], av[2]));
    if (mxu < iu || mnu > iu + 1 || mxv < iv || mnv > iv + 1) return 0;
    for (int e = 0; e < 3; e++) { int f = (e + 1) % 3, g2 = (e + 2) % 3; double nu = -(av[f] - av[e]), nv = au[f] - au[e];
        double ref = nu * au[e] + nv * av[e], side3 = nu * au[g2] + nv * av[g2] - ref; double mn = 1e30, mx = -1e30;
        for (int k = 0; k < 4; k++) { double x = iu + (k & 1), y = iv + (k >> 1); double s = nu * x + nv * y - ref; mn = fmin(mn, s); mx = fmax(mx, s); }
        if (side3 > 0 ? mx < 0 : mn > 0) return 0; }
    return 1;
}
static void fitPlanes(int L) {
    Grid *g = &G[L]; int side = g->side, nc = side * side * side, nb = 6 * PB; double cw = g->w / PM;
    double *acc = calloc((size_t)nc * nb * 7, sizeof(double)); uint64_t *msk = calloc((size_t)nc * nb, 8);
    #pragma omp parallel for schedule(dynamic, 256)
    for (int t = 0; t < NT; t++) {
        if (tag[t] == 3) continue;
        V q[3]; for (int k = 0; k < 3; k++) q[k] = mul(sub(TV(t, k), g->lo), 1 / cw);  // column units
        V raw = cross(sub(q[1], q[0]), sub(q[2], q[0])); double len2 = dot(raw, raw); if (len2 <= 1e-20) continue;
        V n = mul(raw, 1 / sqrt(len2)); int a = fabs(n.x) >= fmax(fabs(n.y), fabs(n.z)) ? 0 : fabs(n.y) >= fabs(n.z) ? 1 : 2;
        int u = (a + 1) % 3, w = (a + 2) % 3; double na = comp(n, a), dn = dot(n, q[0]);
        double lo[3], hi[3]; int skip = 0;
        for (int k = 0; k < 3; k++) { lo[k] = fmin(comp(q[0], k), fmin(comp(q[1], k), comp(q[2], k))); hi[k] = fmax(comp(q[0], k), fmax(comp(q[1], k), comp(q[2], k)));
            if (hi[k] < -1 || lo[k] > side * PM + 1) skip = 1; }
        if (skip) continue;
        double area = 1.0 / fabs(na); int sgn = na < 0; int sd = 2 * a + sgn;
        int iu0 = (int)floor(lo[u] - 0.5), iu1 = (int)ceil(hi[u] - 0.5), iv0 = (int)floor(lo[w] - 0.5), iv1 = (int)ceil(hi[w] - 0.5);
        if (PMC >= 2) { iu0 = (int)floor(lo[u]) ; iu1 = (int)floor(hi[u]); iv0 = (int)floor(lo[w]); iv1 = (int)floor(hi[w]); }
        double spanA = 0.5 * (fabs(comp(n, u)) + fabs(comp(n, w))) / fabs(na);  // half the plane's rise along a over one column
        if (iu0 < 0) iu0 = 0; if (iv0 < 0) iv0 = 0; if (iu1 > side * PM - 1) iu1 = side * PM - 1; if (iv1 > side * PM - 1) iv1 = side * PM - 1;
        double au[3], av[3]; for (int k = 0; k < 3; k++) { au[k] = comp(q[k], u); av[k] = comp(q[k], w); }
        double det = (au[1] - au[0]) * (av[2] - av[0]) - (au[2] - au[0]) * (av[1] - av[0]); if (fabs(det) < 1e-14) continue;
        for (int iu = iu0; iu <= iu1; iu++) for (int iv = iv0; iv <= iv1; iv++) {
            double cu = iu + 0.5, cv = iv + 0.5;
            double l1 = ((au[1] - cu) * (av[2] - cv) - (au[2] - cu) * (av[1] - cv)) / det;
            double l2 = ((au[2] - cu) * (av[0] - cv) - (au[0] - cu) * (av[2] - cv)) / det;
            double l3 = 1 - l1 - l2; int inside = !(l1 < 0 || l2 < 0 || l3 < 0);
            if (!inside && (PMC < 2 || !triSquare(au, av, iu, iv))) continue;
            V P; setc(&P, u, cu); setc(&P, w, cv); setc(&P, a, (dn - comp(n, u) * cu - comp(n, w) * cv) / na);
            P = add(P, mul(n, Inset / cw));
            if (PMC) {  // the mask: every cell along a that the surface's piece in this column can reach
                double pa = comp(P, a), lo2 = pa - spanA, hi2 = pa + spanA;
                if (PMC >= 2) { double amin = fmin(comp(q[0], a), fmin(comp(q[1], a), comp(q[2], a))), amax = fmax(comp(q[0], a), fmax(comp(q[1], a), comp(q[2], a))); lo2 = fmax(lo2, amin); hi2 = fmin(hi2, amax); if (lo2 > hi2) { lo2 = hi2 = pa; } }
                int cu_ = (int)floor((iu + 0.5) / PM), cv_ = (int)floor((iv + 0.5) / PM), ca0 = (int)floor(lo2 / PM), ca1 = (int)floor(hi2 / PM);
                for (int ca = ca0; ca <= ca1; ca++) { int cc2[3]; cc2[a] = ca; cc2[u] = cu_; cc2[w] = cv_;
                    if (cc2[0] < 0 || cc2[1] < 0 || cc2[2] < 0 || cc2[0] >= side || cc2[1] >= side || cc2[2] >= side) continue;
                    int bin2 = 0;
                    if (PB > 1) { double mu = (cc2[u] + 0.5) * PM, mv = (cc2[w] + 0.5) * PM; double h = (dn - comp(n, u) * mu - comp(n, w) * mv) / na / PM - cc2[a];
                        bin2 = (int)floor(h * PB); if (bin2 < 0) bin2 = 0; if (bin2 > PB - 1) bin2 = PB - 1; }
                    long b2 = (long)(cc2[0] + side * (cc2[1] + side * cc2[2])) * nb + sd * PB + bin2;
                    #pragma omp atomic
                    CAPN[L][1]++;
                    #pragma omp atomic
                    msk[b2] |= 1ull << ((iu - cu_ * PM) + PM * (iv - cv_ * PM));
                    if (!inside || ca != (int)floor(pa / PM)) {  // a cell that gets only the mask still needs the plane: a tiny weight
                        double *A2 = acc + b2 * 7; double e = 1e-6;
                        #pragma omp atomic
                        CAPN[L][2]++;
                        #pragma omp atomic
                        A2[0] += e;
                        #pragma omp atomic
                        A2[1] += e * n.x;
                        #pragma omp atomic
                        A2[2] += e * n.y;
                        #pragma omp atomic
                        A2[3] += e * n.z;
                        #pragma omp atomic
                        A2[4] += e * P.x;
                        #pragma omp atomic
                        A2[5] += e * P.y;
                        #pragma omp atomic
                        A2[6] += e * P.z;
                    }
                }
                if (!inside) continue;
            }
            int c[3] = {(int)floor(P.x / PM), (int)floor(P.y / PM), (int)floor(P.z / PM)};
            if (c[0] < 0 || c[1] < 0 || c[2] < 0 || c[0] >= side || c[1] >= side || c[2] >= side) continue;
            // the height bin: where the triangle's plane crosses the cell's middle line along a, in [0, 1) of the cell
            int bin = 0;
            if (PB > 1) { double mu = (c[u] + 0.5) * PM, mv = (c[w] + 0.5) * PM; double h = (dn - comp(n, u) * mu - comp(n, w) * mv) / na / PM - c[a];
                bin = (int)floor(h * PB); if (bin < 0) bin = 0; if (bin > PB - 1) bin = PB - 1; }
            int cell = c[0] + side * (c[1] + side * c[2]); long b = (long)cell * nb + sd * PB + bin;
            int mu_ = iu - c[u] * PM, mv_ = iv - c[w] * PM; if (mu_ < 0) mu_ = 0; if (mu_ >= PM) mu_ = PM - 1; if (mv_ < 0) mv_ = 0; if (mv_ >= PM) mv_ = PM - 1;
            double *A = acc + b * 7;
            #pragma omp atomic
            CAPN[L][0]++;
            #pragma omp atomic
            A[0] += area;
            #pragma omp atomic
            A[1] += area * n.x;
            #pragma omp atomic
            A[2] += area * n.y;
            #pragma omp atomic
            A[3] += area * n.z;
            #pragma omp atomic
            A[4] += area * P.x;
            #pragma omp atomic
            A[5] += area * P.y;
            #pragma omp atomic
            A[6] += area * P.z;
            if (!PMC) {
            #pragma omp atomic
            msk[b] |= 1ull << (mu_ + PM * mv_);
            }
        }
    }
    PL[L] = calloc((size_t)nc * PK, sizeof(Plane)); NPL[L] = calloc(nc, 1);
    for (int cell = 0; cell < nc; cell++) {
        int ord[MAXP], m = 0; for (int b = 0; b < nb; b++) if (acc[((long)cell * nb + b) * 7] > 0) ord[m++] = b;
        for (int i = 1; i < m; i++) for (int j = i; j > 0; j--) {  // by area, largest first; ties by bin index
            double x = acc[((long)cell * nb + ord[j]) * 7], y = acc[((long)cell * nb + ord[j - 1]) * 7]; if (x > y) { int s = ord[j]; ord[j] = ord[j - 1]; ord[j - 1] = s; } else break; }
        PLSTAT[L][m]++;
        int keep = m < PK ? m : PK;
        double sums[MAXP][7]; uint64_t mm[MAXP];
        for (int i = 0; i < keep; i++) { for (int k = 0; k < 7; k++) sums[i][k] = acc[((long)cell * nb + ord[i]) * 7 + k]; mm[i] = msk[(long)cell * nb + ord[i]]; }
        for (int i = keep; i < m; i++) {  // past the K-th plane
            double *s = acc + ((long)cell * nb + ord[i]) * 7; PLDROP[L][0] += s[0];
            if (POVER == 1) {  // merge into the kept plane of the nearest normal
                int best = 0; double bd = -2; for (int j = 0; j < keep; j++) { double dd = (s[1] * sums[j][1] + s[2] * sums[j][2] + s[3] * sums[j][3]) / (s[0] * sums[j][0]); if (dd > bd) { bd = dd; best = j; } }
                for (int k = 0; k < 7; k++) sums[best][k] += s[k];
                int ob = ord[i] / PB / 2, nbx = ord[best] / PB / 2; (void)ob; (void)nbx; mm[best] |= msk[(long)cell * nb + ord[i]];
            }
        }
        for (int i = 0; i < m; i++) PLDROP[L][1] += acc[((long)cell * nb + ord[i]) * 7];
        for (int i = 0; i < keep; i++) {
            Plane *p = &PL[L][(long)cell * PK + i]; double an = sqrt(sums[i][1] * sums[i][1] + sums[i][2] * sums[i][2] + sums[i][3] * sums[i][3]);
            int sd = ord[i] / PB; p->side = sd; p->axis = sd / 2;
            if (an < 1e-12) { p->n[0] = p->n[1] = p->n[2] = 0; p->n[p->axis] = sd % 2 ? -1 : 1; } else for (int k = 0; k < 3; k++) p->n[k] = sums[i][1 + k] / an;
            V cen = add(g->lo, mul(v(sums[i][4] / sums[i][0], sums[i][5] / sums[i][0], sums[i][6] / sums[i][0]), cw));
            p->c[0] = cen.x; p->c[1] = cen.y; p->c[2] = cen.z;
            p->d = p->n[0] * cen.x + p->n[1] * cen.y + p->n[2] * cen.z; p->area = sums[i][0] * cw * cw; p->mask = mm[i];
            if (PDILATE) { uint64_t o = p->mask; for (int y = 0; y < PM; y++) for (int x = 0; x < PM; x++) if (o >> (x + PM * y) & 1) {
                for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) { int xx = x + dx, yy = y + dy; if ((dx && dy) || xx < 0 || yy < 0 || xx >= PM || yy >= PM) continue; p->mask |= 1ull << (xx + PM * yy); } } }
        }
        NPL[L][cell] = keep;
    }
    free(acc); free(msk);
}
// 1 if the world segment A->B crosses no plane of level L inside the level's box. skip: crossings nearer than this
// many meters to A are ignored. hit: the cell of the blocking plane. cat: 0 reader, 1 taps (read counts).
static int planeSegClear(int L, V A, V B, double skip, int hit[3], int cat) {
    Grid *g = &G[L]; int side = g->side; V a = mul(sub(A, g->lo), 1 / g->w), b = mul(sub(B, g->lo), 1 / g->w), wv = sub(b, a);
    V D = sub(B, A); double len = sqrt(dot(D, D)); if (len < 1e-12) return 1;
    double t0 = 0, t1 = 1;
    for (int k = 0; k < 3; k++) { double wk = comp(wv, k), ak = comp(a, k);
        if (fabs(wk) < 1e-12) { if (ak < 0 || ak > side) return 1; continue; }
        double ta = (0 - ak) / wk, tb = (side - ak) / wk; t0 = fmax(t0, fmin(ta, tb)); t1 = fmin(t1, fmax(ta, tb)); }
    if (t0 >= t1) return 1;
    V p0 = add(a, mul(wv, t0 + 1e-9)); int c[3], st[3]; double tM[3], tD[3];
    for (int k = 0; k < 3; k++) { c[k] = (int)floor(comp(p0, k)); if (c[k] < 0) c[k] = 0; if (c[k] > side - 1) c[k] = side - 1;
        double wk = comp(wv, k); st[k] = wk > 0 ? 1 : -1;
        if (fabs(wk) > 1e-12) { tD[k] = fabs(1 / wk); tM[k] = ((c[k] + (wk > 0 ? 1 : 0)) - comp(a, k)) / wk; } else { tD[k] = 1e30; tM[k] = 1e30; } }
    double tin = t0; long tests = 0;
    for (int step = 0; step < 4096; step++) {
        double tout = fmin(fmin(tM[0], tM[1]), fmin(tM[2], t1));
        int cell = c[0] + side * (c[1] + side * c[2]); int np = NPL[L][cell]; Plane *pp = PL[L] + (long)cell * PK;
        for (int i = 0; i < np; i++) {
            Plane *p = &pp[i]; tests++; if ((const void *)p == PEXCL) continue; double den = p->n[0] * D.x + p->n[1] * D.y + p->n[2] * D.z; if (fabs(den) < 1e-12) continue;
            if (SIDED == 1 && den > 0) continue;
            double t = (p->d - (p->n[0] * A.x + p->n[1] * A.y + p->n[2] * A.z)) / den;
            double mt = PMARGIN * g->w / len;
            if (t < tin - 1e-7 - mt || t > tout + 1e-7 + mt || t < 0 || t > 1 || t * len < skip) continue;
            V X = add(A, mul(D, t)); V lc = mul(sub(X, g->lo), 1 / g->w);
            if (PMARGIN > 0) { int out = 0; for (int k = 0; k < 3; k++) { double q = comp(lc, k) - c[k]; if (q < -PMARGIN - 1e-9 || q > 1 + PMARGIN + 1e-9) out = 1; } if (out) continue; }
            int ax = p->axis, u = (ax + 1) % 3, w = (ax + 2) % 3;
            int mu = (int)floor((comp(lc, u) - c[u]) * PM), mv = (int)floor((comp(lc, w) - c[w]) * PM);
            if (mu < 0) mu = 0; if (mu >= PM) mu = PM - 1; if (mv < 0) mv = 0; if (mv >= PM) mv = PM - 1;
            if (p->mask >> (mu + PM * mv) & 1) { if (hit) { hit[0] = c[0]; hit[1] = c[1]; hit[2] = c[2]; }
                #pragma omp atomic
                PREADS[cat][0]++;
                #pragma omp atomic
                PREADS[cat][1] += tests;
                return 0; }
        }
        if (tout >= t1) break;
        for (int k = 0; k < 3; k++) if (tM[k] <= tout + 1e-12) { c[k] += st[k]; tM[k] += tD[k]; }
        if (c[0] < 0 || c[1] < 0 || c[2] < 0 || c[0] >= side || c[1] >= side || c[2] >= side) break;
        tin = tout;
    }
    #pragma omp atomic
    PREADS[cat][0]++;
    #pragma omp atomic
    PREADS[cat][1] += tests;
    return 1;
}
static double exitT(const Grid *g, V o, V d);
// A world segment through the finest level (>= minLevel, <= maxLevel) that holds each point, against planes.
static int planeMarch(V a, V b, int minLevel, int maxLevel, double skip, int cat) {
    V d = sub(b, a); double len = sqrt(dot(d, d)); if (len < 1e-12) return 1; d = mul(d, 1 / len);
    double t = 0; V p = a;
    while (t < len - 1e-9) {
        int L = minLevel; while (L < maxLevel && !inBoxW(&G[L], p)) L++;
        if (!inBoxW(&G[L], p)) return 1;
        double te = fmin(exitT(&G[L], p, d), len - t); V q = add(p, mul(d, te));
        if (!planeSegClear(L, p, q, skip - t, NULL, cat)) return 0;
        p = add(q, mul(d, 1e-7)); t += te + 1e-7;
    }
    return 1;
}
// A world segment through the finest level (>= minLevel, <= maxLevel) that holds each point. 1 = clear.
static int marchWorld(V a, V b, int minLevel, int maxLevel) {
    if (PLANES) return planeMarch(a, b, minLevel, maxLevel, 0, 1);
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
        if (PLANES ? !planeSegClear(Lo, p, q, 0, hit, 1) : !segClear(&G[Lo], toVox(&G[Lo], p), toVox(&G[Lo], q), hit)) {
            if (PLANES) { *auth = (Lo == LEVELS - 1) ? cellShare(Lo, hit[0], hit[1], hit[2]) : 1.0; return 0; }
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
static double TAPCUT = 0.5, BUNDLE = 1.0;
static double bundlePass(int L, V to, V via, V from, int two) {
    double minSpan = G[L].s;  // one sub-voxel of the level
    V w1 = sub(via, to), w2 = sub(from, via); V bu1, bv1, bu2, bv2; rayBasis(w1, &bu1, &bv1); bu2 = bu1; bv2 = bv1; if (two) rayBasis(w2, &bu2, &bv2);
    double sum = 0;
    int nr = BUNDLE > 0 ? 16 : 1;
    for (int r = 0; r < nr; r++) {
        double s0 = (((r & 3) + 0.5) * 0.25 - 0.5) * minSpan * BUNDLE, s1 = (((r >> 2) + 0.5) * 0.25 - 0.5) * minSpan * BUNDLE;
        V st, sw; clipRay(to, w1, add(mul(bu1, s0), mul(bv1, s1)), minSpan, &st, &sw);
        double auth = 0; int clear = borderSeg(L, st, sw, &auth);
        if (clear && two) { clipRay(via, w2, add(mul(bu2, s0), mul(bv2, s1)), minSpan, &st, &sw); clear = borderSeg(L, st, sw, &auth); }
        sum += clear ? 1.0 : 1.0 - auth;
    }
    return sum / nr;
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
                        if (TAPROUND) pass = pass >= TAPCUT ? 1.0 : 0.0;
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
// ---- #142 research: gates and start rules ----
//   GATE     0 none | 1 binary DDA from the start (start sub-voxel included) | 2 past the start sub-voxel (= VIS=hyb)
//            | 3 past the leading run of marked sub-voxels | 4 KSUP binary rays from starts spread in the tangent plane
//            | 5 binary DDA from the start, but a corner is closed only if the first marked sub-voxel lies past the
//              start sub-voxel's 26-neighborhood exit ... (see gateClear)
//   GATEEND  1 the DDA runs to the corner center | 0 it stops where the segment enters the corner's inner 2x2x2 block
//   FALLBACK 0 a blocked level reads 0 | 1 a blocked level hands its weight to its parent level (not past the last)
//            | 2 also a level whose front corners are all closed
//   GATEMODE 0 multiply segVis by the gate | 1 binary only (vis = gate ? 1 - endOcc : 0)
static int STARTLEG = 0, RUNMAX = 2;
static int GATE = 0, GATEEND = 1, FALLBACK = 0, KSUP = 4, GATEMODE = 0;
static double TANJIT = 0.35, OVER = 1.0;
static long GATEREADS[2];  // [corner tests, sub-voxel reads] for the cost estimate
// Where the segment A->B (sub-voxels) enters the axis box [c-1, c+1]^3, as a parameter in [0, 1].
static double enterInner(V A, V B, V c) {
    V w = sub(B, A); double t0 = 0, t1 = 1;
    for (int k = 0; k < 3; k++) { double wk = comp(w, k), lo = comp(c, k) - 1, hi = comp(c, k) + 1, a = comp(A, k);
        if (fabs(wk) < 1e-12) { if (a < lo || a > hi) return 1; continue; }
        double ta = (lo - a) / wk, tb = (hi - a) / wk; t0 = fmax(t0, fmin(ta, tb)); t1 = fmin(t1, fmax(ta, tb)); }
    return t0 <= t1 ? t0 : 1;
}
// segClear that also counts the sub-voxels it reads
static int segClearCount(const Grid *g, V A, V B, long *reads) {
    V w = sub(B, A); double len = sqrt(dot(w, w));
    if (len < 1e-9) { (*reads)++; return !marked(g, (int)floor(A.x), (int)floor(A.y), (int)floor(A.z)); }
    V p0 = add(A, mul(w, 1e-5));
    int vv[3] = {(int)floor(p0.x), (int)floor(p0.y), (int)floor(p0.z)}, st[3]; double tMax[3], tD[3];
    V pe = sub(B, mul(w, 1e-5)); int ev[3] = {(int)floor(pe.x), (int)floor(pe.y), (int)floor(pe.z)};
    for (int k = 0; k < 3; k++) { double wk = comp(w, k); st[k] = wk > 0 ? 1 : -1;
        if (fabs(wk) > 1e-6) { tD[k] = fabs(1 / wk); double bound = vv[k] + (wk > 0 ? 1 : 0); double tm = (bound - comp(A, k)) / wk; tMax[k] = tm > 0 ? tm : 1e-5; }
        else { tD[k] = 1e30; tMax[k] = 1e30; } }
    for (int step = 0; step < 4096; step++) {
        (*reads)++;
        if (marked(g, vv[0], vv[1], vv[2])) return 0;
        double tMin = fmin(tMax[0], fmin(tMax[1], tMax[2]));
        if ((vv[0] == ev[0] && vv[1] == ev[1] && vv[2] == ev[2]) || tMin >= 1.0 - 1e-5) return 1;
        double tie = tMin + 1e-5; for (int k = 0; k < 3; k++) if (tMax[k] <= tie) { vv[k] += st[k]; tMax[k] += tD[k]; }
    }
    return 1;
}
// The parameter where the segment leaves the sub-voxel that holds A.
static double leaveVoxel(V A, V B) {
    V w = sub(B, A); double te = 1e30;
    for (int k = 0; k < 3; k++) { double wk = comp(w, k); if (fabs(wk) < 1e-12) continue; double c0 = floor(comp(A, k)); double b = wk > 0 ? c0 + 1 : c0; te = fmin(te, (b - comp(A, k)) / wk); }
    return te;
}
// GATE=5: a line-for-line C copy of the recommended GLSL segGateClear (24-step cap included).
static long GLSLCAP;
static int segGateClearGLSL(const Grid *g, V st, V tg, long *reads) {
    double w[3] = {tg.x - st.x, tg.y - st.y, tg.z - st.z}, s[3] = {st.x, st.y, st.z}, t[3] = {tg.x, tg.y, tg.z}, tEnd = 0;
    for (int a = 0; a < 3; a++) if (fabs(w[a]) > 1e-6) { double tn = (t[a] - (w[a] > 0 ? 1.0 : -1.0) - s[a]) / w[a]; tEnd = fmax(tEnd, tn); }
    if (tEnd <= 1e-6) return 1;
    int vv[3], sd[3]; double tD[3], tM[3];
    for (int a = 0; a < 3; a++) { vv[a] = (int)floor(s[a] + 1e-5 * w[a]); sd[a] = w[a] > 0 ? 1 : -1; }
    for (int a = 0; a < 3; a++) { if (fabs(w[a]) > 1e-6) { double inv = 1 / w[a]; tD[a] = fabs(inv); double tm = ((vv[a] + (w[a] > 0 ? 1 : 0)) - s[a]) * inv; tM[a] = tm > 0 ? tm : 1e-5; } else { tD[a] = 1e30; tM[a] = 1e30; } }
    int lead = 1;
    for (int step = 0; step < 24; step++) {
        (*reads)++; int m = marked(g, vv[0], vv[1], vv[2]);
        if (m && !lead) return 0;
        lead = lead && m;
        double tMin = fmin(tM[0], fmin(tM[1], tM[2]));
        if (tMin >= tEnd - 1e-5) return 1;
        double tie = tMin + 1e-5; for (int a = 0; a < 3; a++) if (tM[a] <= tie) { vv[a] += sd[a]; tM[a] += tD[a]; }
    }
    #pragma omp atomic
    GLSLCAP++;
    return 0;
}
// The gate: 1 if the binary test lets the corner through. st, tg in sub-voxels; n the normal (world = grid axes).
static double gateClear(const Grid *g, V st, V tg, V cen, V n, long *reads) {
    if (GATE == 5) return segGateClearGLSL(g, st, tg, reads);
    V B = tg;
    if (!GATEEND) { double te = enterInner(st, tg, cen); B = add(st, mul(sub(tg, st), te)); if (te <= 1e-6) return 1; }
    if (GATEEND == 2) { V w = sub(tg, st); double l = sqrt(dot(w, w)); if (l > 1e-9) B = add(tg, mul(w, OVER / l)); }
    V A = st;
    if (GATE == 2) { double te = leaveVoxel(st, B); if (te >= 1) return 1; A = add(st, mul(sub(B, st), te + 1e-6)); }
    else if (GATE == 3) {  // skip the leading marked run
        for (int i = 0; i < 64; i++) { (*reads)++; if (!marked(g, (int)floor(A.x), (int)floor(A.y), (int)floor(A.z))) break;
            double te = leaveVoxel(A, B); if (te >= 1) return 1; A = add(A, mul(sub(B, A), te + 1e-6)); }
    }
    else if (GATE == 4) {  // KSUP rays from starts spread in the tangent plane, each from past its start sub-voxel
        V bu, bv; rayBasis(n, &bu, &bv); int clear = 0;
        for (int r = 0; r < KSUP; r++) { double a = 2 * M_PI * (r + 0.5) / KSUP; V s = add(st, add(mul(bu, TANJIT * cos(a)), mul(bv, TANJIT * sin(a))));
            double te = leaveVoxel(s, B); if (te >= 1) { clear++; continue; }
            clear += segClearCount(g, add(s, mul(sub(B, s), te + 1e-6)), B, reads); }
        return (double)clear / KSUP;
    }
    return segClearCount(g, A, B, reads);
}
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
static long SEGSAMPLES[64][2];
static double segVis(const Grid *g, V st, double startOcc, V tg, double endOcc) {
    double mx = fmax(startOcc, endOcc); if (mx >= 1) return 0; V d = sub(tg, st); SEGSAMPLES[omp_get_thread_num()][0]++;
    for (int axis = 0; axis < 3; axis++) { double da = comp(d, axis); if (fabs(da) <= 1e-6) continue;
        int ua = (axis + 1) % 3, va = (axis + 2) % 3; double a = comp(st, axis), b = comp(tg, axis);
        int kLo = da > 0 ? (int)floor(a - 0.5) + 1 : (int)ceil(b - 0.5), kHi = da > 0 ? (int)floor(b - 0.5) : (int)ceil(a - 0.5) - 1;
        if (kLo < 0) kLo = 0; if (kHi > g->n - 1) kHi = g->n - 1;
        for (int k = kLo; k <= kHi; k++) { double t = (k + 0.5 - a) / da; if (t > 0 && t < 1) {
{ SEGSAMPLES[omp_get_thread_num()][1]++; double o = occB(g, axis, k, comp(st, ua) + t * comp(d, ua), comp(st, va) + t * comp(d, va)); if (o >= PLANECUT) o = 1; mx = fmax(mx, o); } if (mx >= 1) return 0; } } }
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
    if (PLANES && !EXACTREAD) {  // planes: a short start, a binary straight test to each front corner
        V stw = add(p, mul(n, PSTART < 0 ? 0.25 * w + Inset : PSTART)); double wFront = 0, wVis = 0, acc = 0;
        for (int i = 0; i < 8; i++) {
            int cc[3] = {base[0] + (i & 1), base[1] + (i >> 1 & 1), base[2] + (i >> 2)}; for (int k = 0; k < 3; k++) if (cc[k] > last) cc[k] = last;
            V cen = v(cc[0] + 0.5, cc[1] + 0.5, cc[2] + 0.5); if (dot(sub(cen, pc), n) <= 0) continue;
            double wt = ((i & 1) ? f.x : 1 - f.x) * ((i >> 1 & 1) ? f.y : 1 - f.y) * ((i >> 2) ? f.z : 1 - f.z);
            wFront += wt; if (wt <= 0) continue;
            V cw = add(g->lo, mul(cen, w));
            int vis = PLREAD ? planeMarch(stw, cw, 0, L, PSKIP, 0) : planeSegClear(L, stw, cw, PSKIP, NULL, 0);
            if (DBG) { V dd = sub(cw, stw); double len = sqrt(dot(dd, dd)); int h; double th = trace(stw, mul(dd, 1 / len), len, &h);
                fprintf(stderr, "  L%d corner (%d %d %d) wt %.3f planes %s exact %s\n", L, cc[0], cc[1], cc[2], wt, vis ? "open" : "closed", h < 0 ? "open" : "HIT");
                if (vis && h >= 0) { V hp = add(stw, mul(dd, th / len)); V tn = norm(cross(sub(TV(h, 1), TV(h, 0)), sub(TV(h, 2), TV(h, 0))));
                    fprintf(stderr, "    hit t=%.3f/%.3f m at %.3f %.3f %.3f tri %d n %.2f %.2f %.2f area %.4f\n", th, len, hp.x, hp.y, hp.z, h, tn.x, tn.y, tn.z, 0.5 * sqrt(dot(cross(sub(TV(h, 1), TV(h, 0)), sub(TV(h, 2), TV(h, 0))), cross(sub(TV(h, 1), TV(h, 0)), sub(TV(h, 2), TV(h, 0))))));
                    for (int LL = 0; LL <= L; LL++) { if (!inBoxW(&G[LL], hp)) continue; V q = mul(sub(hp, G[LL].lo), 1 / G[LL].w); int hc[3] = {(int)floor(q.x), (int)floor(q.y), (int)floor(q.z)};
                        int ci = hc[0] + G[LL].side * (hc[1] + G[LL].side * hc[2]); fprintf(stderr, "    level %d cell (%d %d %d) local %.2f %.2f %.2f, %d planes\n", LL, hc[0], hc[1], hc[2], q.x - hc[0], q.y - hc[1], q.z - hc[2], NPL[LL][ci]);
                        for (int i = 0; i < NPL[LL][ci]; i++) { Plane *pp = &PL[LL][(long)ci * PK + i]; double sd = pp->n[0] * hp.x + pp->n[1] * hp.y + pp->n[2] * hp.z - pp->d;
                            int ax = pp->axis, u = (ax + 1) % 3, ww2 = (ax + 2) % 3; int mu = (int)floor((comp(q, u) - hc[u]) * PM), mv = (int)floor((comp(q, ww2) - hc[ww2]) * PM);
                            fprintf(stderr, "      plane side %d n %.2f %.2f %.2f dist at hit %.3f m area %.3f m2 mask:", pp->side, pp->n[0], pp->n[1], pp->n[2], sd, pp->area);
                            for (int y = PM - 1; y >= 0; y--) { fprintf(stderr, " "); for (int x = 0; x < PM; x++) fprintf(stderr, "%c", (x == mu && y == mv) ? ((pp->mask >> (x + PM * y) & 1) ? '@' : 'o') : ((pp->mask >> (x + PM * y) & 1) ? '#' : '.')); }
                            fprintf(stderr, "\n"); } } } }
            if (!vis) continue;
            int cell = FIRST[L] + cc[0] + side * (cc[1] + side * cc[2]);
            double *lb = RL + cell * 6; V ww = v(n.x * n.x, n.y * n.y, n.z * n.z);
            double lob = ww.x * lb[0 + (n.x < 0)] + ww.y * lb[2 + (n.y < 0)] + ww.z * lb[4 + (n.z < 0)];
            wVis += wt; acc += wt * lob;
        }
        if (wFront > 0 && wVis <= 0) *black = 2;
        double denom = fmax(wVis, 0.25 * wFront);
        return denom > 1e-6 ? acc / denom : 0;
    }
    // the start: world point and the level whose marks test it
    int SL = L, inMarks = 0; V stw = add(p, mul(n, 0.25 * w + Inset));
    if (!EXACTREAD) {
        if (START == 2 || START == 3) {  // finest level that holds the start
            for (int F = 0; F <= L; F++) { V s = add(p, mul(n, 0.25 * G[F].w + Inset)); if (inBoxW(&G[F], s)) { SL = F; stw = s; break; } }
        }
        int ok = !startBlocked(&G[SL], toVox(&G[SL], stw));
        if (!ok && (START == 1 || START == 3)) {
            for (int k = 2; k <= STEPK && !ok; k++) { V s = add(p, mul(n, k * G[SL].s + Inset)); if (!startBlocked(&G[SL], toVox(&G[SL], s))) { ok = 1; stw = s; } }
        }
        if (!ok && START == 4) {  // step out, but only along a leg that is clear past the start's own leading marks
            V a = toVox(&G[SL], stw);
            for (int k = 2; k <= STEPK && !ok; k++) { V s = add(p, mul(n, k * G[SL].s + Inset)), b = toVox(&G[SL], s), q = a; long r = 0; int clear = 1;
                for (int i = 0; i < 64; i++) { if (!marked(&G[SL], (int)floor(q.x), (int)floor(q.y), (int)floor(q.z))) break;
                    double te = leaveVoxel(q, b); if (te >= 1) { q = b; break; } q = add(q, mul(sub(b, q), te + 1e-6)); }
                if (!segClearCount(&G[SL], q, b, &r)) clear = 0;
                if (!clear) break;
                if (!startBlocked(&G[SL], b)) { ok = 1; stw = s; } }
        }
        if (!ok && START == 6 && SL == L) { ok = 1; inMarks = 1; }
        if (!ok) { *black = 1; return 0; }
        if (STARTLEG) {  // the start leg p -> start must be clear past p's own leading marks
            int FL = SL; if (STARTLEG == 2) for (int F = 0; F <= SL; F++) if (inBoxW(&G[F], p) && inBoxW(&G[F], stw)) { FL = F; break; }
            V a = toVox(&G[FL], add(p, mul(n, Inset))), b = toVox(&G[FL], stw); long r = 0;
            for (int i = 0; i < 64; i++) { if (!marked(&G[FL], (int)floor(a.x), (int)floor(a.y), (int)floor(a.z))) break;
                double te = leaveVoxel(a, b); if (te >= 1) { a = b; break; } a = add(a, mul(sub(b, a), te + 1e-6)); }
            if (!segClearCount(&G[FL], a, b, &r)) { *black = 1; return 0; }
        }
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
        if (EXACTREAD) { if (PSTART >= 0) stw = add(p, mul(n, PSTART)); V dd = sub(cw, stw); double len = sqrt(dot(dd, dd)); int h; trace(stw, mul(dd, 1 / len), len, &h); vis = h < 0; }
        else {
            int inner = 0; for (int a = lo; a <= hi; a++) for (int b = lo; b <= hi; b++) for (int c2 = lo; c2 <= hi; c2++) inner += marked(g, cc[0] * sb + a, cc[1] * sb + b, cc[2] * sb + c2);
            double endOcc = inner / 8.0; if (endOcc >= 1) continue;
            if (SL != L) vis = marchWorld(stw, cw, SL, L) ? 1.0 - (VISBIN ? 0 : endOcc) : 0;
            else if (VISBIN) vis = segClear(g, st, mul(cen, sb), NULL);
            else if (inMarks) {  // the start lies inside marks: leave the leading run toward this corner, at most RUNMAX sub-voxels
                V B = mul(cen, sb), A = st; int run = 0, out = 0;
                for (; run <= RUNMAX; run++) { if (!marked(g, (int)floor(A.x), (int)floor(A.y), (int)floor(A.z))) { out = 1; break; }
                    double te = leaveVoxel(A, B); if (te >= 1) break; A = add(A, mul(sub(B, A), te + 1e-6)); }
                long r = 0;
                vis = out ? segVis(g, A, occTri(g, A) >= 1 ? 0.999 : occTri(g, A), B, endOcc) * gateClear(g, A, B, B, n, &r) : 0;
            }
            else vis = segVis(g, st, startOcc, mul(cen, sb), endOcc);
            if (VISHYB && vis > 0 && !clearPastStart(g, st, mul(cen, sb))) vis = 0;
            if (GATE && SL == L && !inMarks && (vis > 0 || GATEMODE == 1)) {
                long reads = 0; double gc = gateClear(g, st, mul(cen, sb), mul(cen, sb), n, &reads);
                vis = GATEMODE == 1 ? gc * (1.0 - endOcc) : vis * gc;
                #pragma omp atomic
                GATEREADS[0]++;
                #pragma omp atomic
                GATEREADS[1] += reads;
            }
        }
        double wv = wt * vis; if (wv <= 0) continue;
        int cell = FIRST[L] + cc[0] + side * (cc[1] + side * cc[2]);
        double *lb = RL + cell * 6; V ww = v(n.x * n.x, n.y * n.y, n.z * n.z);
        double lob = ww.x * lb[0 + (n.x < 0)] + ww.y * lb[2 + (n.y < 0)] + ww.z * lb[4 + (n.z < 0)];
        wVis += wv; acc += wv * lob;
        if (DBG) fprintf(stderr, "  L%d corner (%d %d %d) wt %.3f vis %.3f lobe %.4f lobes %.3f %.3f %.3f %.3f %.3f %.3f\n", L, cc[0], cc[1], cc[2], wt, vis, lob, lb[0], lb[1], lb[2], lb[3], lb[4], lb[5]);
        if (DBG && getenv("DBG2") && !EXACTREAD) { V dd = sub(cw, stw); double len = sqrt(dot(dd, dd)); int h; double th = trace(stw, mul(dd, 1 / len), len, &h);
            if (h >= 0) { V hp = add(stw, mul(dd, th / len)); V hv = toVox(g, hp); V tn = norm(cross(sub(TV(h, 1), TV(h, 0)), sub(TV(h, 2), TV(h, 0))));
                fprintf(stderr, "    exact HIT at t=%.3f of %.3f m, world %.3f %.3f %.3f, vox %.2f %.2f %.2f, tri %d tag %d n %.2f %.2f %.2f\n", th, len, hp.x, hp.y, hp.z, hv.x, hv.y, hv.z, h, tag[h], tn.x, tn.y, tn.z);
                int bx = (int)floor(hv.x), by = (int)floor(hv.y), bz = (int)floor(hv.z);
                for (int dz = -1; dz <= 1; dz++) { fprintf(stderr, "      z%+d:", dz); for (int dy = -1; dy <= 1; dy++) { fprintf(stderr, " "); for (int dx = -1; dx <= 1; dx++) fprintf(stderr, "%d", marked(g, bx + dx, by + dy, bz + dz)); } fprintf(stderr, "\n"); }
                V A = st, B = mul(cen, sb); V w = sub(B, A); fprintf(stderr, "      path:");
                int last[3] = {-99, -99, -99};
                for (int i = 0; i <= 400; i++) { V q = add(A, mul(w, i / 400.0)); int x = (int)floor(q.x), y = (int)floor(q.y), z = (int)floor(q.z);
                    if (x != last[0] || y != last[1] || z != last[2]) { fprintf(stderr, " (%d %d %d)%s", x, y, z, marked(g, x, y, z) ? "#" : ""); last[0] = x; last[1] = y; last[2] = z; } }
                fprintf(stderr, "\n"); }
            else fprintf(stderr, "    exact clear\n"); }
    }
    if (wFront > 0 && wVis <= 0) *black = 2;
    double denom = fmax(wVis, 0.25 * wFront);
    return denom > 1e-6 ? acc / denom : 0;
}
// applyLightVolumeSplit's d.a. *black = a level with weight had a blocked start.
static double readDA(V p, V n, int *blackAny) {
    double d = 1, rem = 1; *blackAny = 0;
    for (int L = 0; L < LEVELS && rem > 0; L++) {
        V pc = mul(sub(p, G[L].lo), 1 / G[L].w);
        double wgt = rem * shareAt(L, pc, 1.5); if (wgt == 0) continue;
        int bl; double a = readLevel(L, p, n, &bl); if (DBG) fprintf(stderr, " level %d weight %.3f a %.4f black %d\n", L, wgt, a, bl);
        if (FALLBACK >= 3 && bl == 1) {  // a blocked level reads the finest finer level that holds p and has a clear start
            for (int F = L - 1; F >= 0; F--) { if (!inBoxW(&G[F], p)) continue; int bf; double af = readLevel(F, p, n, &bf);
                if (bf != 1) { a = af; bl = bf == 2 ? 2 : 0; if (wgt > 0.05) *blackAny |= 8; break; } }
        }
        int pass = L + 1 < LEVELS && ((FALLBACK == 1 && bl == 1) || (FALLBACK == 2 && bl >= 1) || (FALLBACK == 4 && bl == 1));
        if (pass) { if (wgt > 0.05) *blackAny |= 4; continue; }
        if (bl && wgt > 0.05) *blackAny |= bl;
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
    GATE = atoi(env("GATE", "0")); GATEEND = atoi(env("GATEEND", "1")); FALLBACK = atoi(env("FALLBACK", "0")); KSUP = atoi(env("KSUP", "4"));
    GATEMODE = atoi(env("GATEMODE", "0")); STARTLEG = atoi(env("STARTLEG", "0")); RUNMAX = atoi(env("RUNMAX", "2")); TANJIT = atof(env("TANJIT", "0.35")); OVER = atof(env("OVER", "1"));
    PLANES = !strcmp(env("MARKS", "gpu"), "planes"); PK = atoi(env("PK", "6")); PB = atoi(env("PB", "1")); PM = atoi(env("PM", "4"));
    POVER = atoi(env("POVER", "0")); SIDED = atoi(env("SIDED", "2")); PLREAD = atoi(env("PLREAD", "0")); PDILATE = atoi(env("PDILATE", "0")); PMC = atoi(env("PMC", "0")); TAPCUT = atof(env("TAPCUT", "0.5")); BUNDLE = atof(env("BUNDLE", "1"));
    PSTART = atof(env("PSTART", "-1")); PSKIP = atof(env("PSKIP", "0")); PMARGIN = atof(env("PMARGIN", "0"));
    float *grids = (float *)buf;
    for (int L = 0; L < LEVELS; L++) {
        Grid *g = &G[L]; g->side = SIDE[L]; g->sub = (L == 2) ? sub2 : 4; g->n = g->side * g->sub; g->w = grids[4 * L + 3]; g->s = g->w / g->sub;
        g->lo = v(grids[4 * L], grids[4 * L + 1], grids[4 * L + 2]); g->bits = calloc((size_t)g->n * g->n * g->n, 1);
        if (PLANES) { g->n = 0; fitPlanes(L); }
        else if (!strcmp(marks, "gpu")) {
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
    if (PLANES) for (int L = 0; L < LEVELS; L++) { fprintf(stderr, "planes L%d: cells by bins in use:", L); for (int i = 0; i <= 6 * PB; i++) fprintf(stderr, " %d:%ld", i, PLSTAT[L][i]);
        fprintf(stderr, "; samples %ld mask writes %ld mask-only sums %ld", CAPN[L][0], CAPN[L][1], CAPN[L][2]);
        fprintf(stderr, "; area past K %.4f of %.1f m2\n", PLDROP[L][0] / fmax(PLDROP[L][1], 1e-9), PLDROP[L][1] * pow(G[L].w / PM, 2)); }
    PASS = malloc(sizeof(float) * CELLS * 27); computeTaps();
    if (!strcmp(marks, "gpu")) {  // validation: CPU tap passes against the dump's
        double se = 0; long n = 0, big = 0;
        for (int cell = 0; cell < CELLS; cell++) for (int s = 0; s < 27; s++) { if (s == 13) continue; double e = PASS[cell * 27 + s] - gpuTapPass(s, cell); se += fabs(e); n++; big += fabs(e) > 0.07; }
        fprintf(stderr, "tap pass vs GPU: mean |err| %.5f, %ld of %ld off by > 1 ray\n", se / n, big, n);
    }
    if (getenv("TAPCMP")) {  // in-grid taps: the rounded pass against the rounded pass of the same 16 rays on the triangles
        long n[LEVELS] = {0}, leak[LEVELS] = {0}, block[LEVELS] = {0}; FILE *o = fopen(getenv("TAPCMP"), "w");
        #pragma omp parallel for schedule(dynamic, 16) reduction(+:n[:LEVELS],leak[:LEVELS],block[:LEVELS])
        for (int cell = 0; cell < CELLS; cell++) {
            int L = cell >= FIRST[2] ? 2 : cell >= FIRST[1] ? 1 : 0, loc = cell - FIRST[L], side = SIDE[L];
            int cx = loc % side, cy = (loc / side) % side, cz = loc / (side * side); V to = cellCenter(L, cx, cy, cz);
            for (int slot = 0; slot < 27; slot++) { if (slot == 13) continue;
                int s3[3] = {cx - (slot % 3 - 1), cy - ((slot / 3) % 3 - 1), cz - (slot / 9 - 1)};
                if (s3[0] < 0 || s3[1] < 0 || s3[2] < 0 || s3[0] >= side || s3[1] >= side || s3[2] >= side) continue;
                V vf = cellCenter(L, s3[0], s3[1], s3[2]); V w1 = sub(vf, to), bu, bv; rayBasis(w1, &bu, &bv); double ms = G[L].s; int clear = 0;
                for (int r = 0; r < 16; r++) { double a0 = (((r & 3) + 0.5) * 0.25 - 0.5) * ms, a1 = (((r >> 2) + 0.5) * 0.25 - 0.5) * ms; V st, sw;
                    clipRay(to, w1, add(mul(bu, a0), mul(bv, a1)), ms, &st, &sw); double len = sqrt(dot(sw, sw)); int h; trace(st, mul(sw, 1 / len), len, &h); clear += h < 0; }
                int ex = clear >= 8, pl = PASS[cell * 27 + slot] >= 0.5; n[L]++; leak[L] += pl && !ex; block[L] += !pl && ex;
                if (pl && !ex) {
                    #pragma omp critical
                    fprintf(o, "%d %d %d %d %d %.3f %d\n", L, cx, cy, cz, slot, PASS[cell * 27 + slot], clear); }
            } }
        fclose(o);
        for (int L = 0; L < LEVELS; L++) fprintf(stderr, "tapcmp L%d: %ld taps, passes through a surface %.4f, blocked in the open %.4f\n", L, n[L], (double)leak[L] / n[L], (double)block[L] / n[L]);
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
    if (getenv("FACEVIS")) {  // face visibility: planes (G6 faces) and today's sweep marks against rays on the triangles
        for (int L = 0; L < LEVELS; L++) { Grid *g = &G[L]; g->n = g->side * 4; g->bits = calloc((size_t)g->n * g->n * g->n, 1); markGrid(g, 4); }
        for (int L = 0; L < LEVELS; L++) {
            Grid *g = &G[L]; int side = g->side; long tot = 0, exOpen = 0, plFC = 0, plFO = 0, mkFC = 0, mkFO = 0, faces = 0;
            #pragma omp parallel for schedule(dynamic, 16) reduction(+:tot,exOpen,plFC,plFO,mkFC,mkFO,faces)
            for (int cell = 0; cell < side * side * side; cell++) {
                int cx = cell % side, cy = (cell / side) % side, cz = cell / (side * side);
                for (int i = 0; i < NPL[L][cell]; i++) {
                    Plane *pp = &PL[L][(long)cell * PK + i]; if (pp->area < 0.5 * pow(g->w / PM, 2)) continue; faces++;
                    V n = v(pp->n[0], pp->n[1], pp->n[2]), cen = v(pp->c[0], pp->c[1], pp->c[2]);
                    V st = add(cen, mul(n, Inset + 0.02 * g->w));
                    // today's volume_vis.comp starts, in sub-voxels
                    V fp = mul(sub(cen, g->lo), 1 / g->w); double reach = l1(n), ins = Inset / g->w;
                    V s1 = mul(add(fp, mul(n, 0.25 * reach + ins)), 4), s2 = mul(add(fp, mul(n, 0.40 * reach + ins)), 4), sm = mul(add(fp, mul(n, 0.125 * reach + ins)), 4);
                    #define IB(P) ({ V _p = (P); double fx = _p.x - floor(_p.x), fy = _p.y - floor(_p.y), fz = _p.z - floor(_p.z); (fx < 1e-4 || fy < 1e-4 || fz < 1e-4 || fx > 1 - 1e-4 || fy > 1 - 1e-4 || fz > 1 - 1e-4) ? 0 : marked(g, (int)floor(_p.x), (int)floor(_p.y), (int)floor(_p.z)); })
                    int b1 = IB(s1), b2 = IB(s2), bm = IB(sm); int s12 = !b1 && !b2 && segClear(g, s1, s2, NULL);
                    int selfOcc = 0; for (int a = 1; a <= 2; a++) for (int b = 1; b <= 2; b++) for (int c = 1; c <= 2; c++) selfOcc |= marked(g, cx * 4 + a, cy * 4 + b, cz * 4 + c);
                    for (int slot = 0; slot < 27; slot++) {
                        int t[3] = {cx + slot % 3 - 1, cy + (slot / 3) % 3 - 1, cz + slot / 9 - 1};
                        if (t[0] < 0 || t[1] < 0 || t[2] < 0 || t[0] >= side || t[1] >= side || t[2] >= side) continue;
                        V tc = v(t[0] + 0.5, t[1] + 0.5, t[2] + 0.5); double dN = dot(sub(tc, fp), n); if (dN <= -0.05) continue;
                        V tw = add(g->lo, mul(tc, g->w));
                        V dd = sub(tw, st); double len = sqrt(dot(dd, dd)); int h = -1; if (len > 1e-9) trace(st, mul(dd, 1 / len), len, &h);
                        int ex = h < 0;
                        PEXCL = pp; int pl = planeSegClear(L, st, tw, 0, NULL, 0); PEXCL = NULL;
                        V tg = mul(tc, 4); int mk;
                        if (slot == 13 && selfOcc) mk = 0;
                        else { mk = !b1 && segClear(g, s1, tg, NULL); if (!mk && s12) mk = segClear(g, s2, tg, NULL); if (!mk && !bm) mk = segClear(g, sm, tg, NULL);
                            if (!mk && dN > 0) { V to = sub(s1, tg); double dist = sqrt(dot(to, to));
                                if (dist > 0.5) { V stop = sub(s1, mul(to, 0.5 / dist)); V q = add(tg, mul(sub(stop, tg), 1e-5)); if (!marked(g, (int)floor(q.x), (int)floor(q.y), (int)floor(q.z))) mk = segClear(g, tg, stop, NULL); }
                                else mk = !marked(g, (int)floor(tg.x), (int)floor(tg.y), (int)floor(tg.z)); } }
                        tot++; exOpen += ex; plFC += ex && !pl; plFO += !ex && pl; mkFC += ex && !mk; mkFO += !ex && mk;
                    }
                }
            }
            printf("facevis L%d faces %ld targets %ld exact-open %.3f | planes: closed-but-open %.4f open-but-hit %.4f | marks: closed-but-open %.4f open-but-hit %.4f\n",
                   L, faces, tot, (double)exOpen / tot, (double)plFC / tot, (double)plFO / tot, (double)mkFC / tot, (double)mkFO / tot);
        }
        return 0;
    }
    if (getenv("SWEEPDBG")) {  // SWEEPDBG="L cx cy cz": the cell's field per direction against a ray; then follow the brightest wrong one upstream
        int L, c0[3]; sscanf(getenv("SWEEPDBG"), "%d %d %d %d", &L, &c0[0], &c0[1], &c0[2]); int side = SIDE[L];
        double best = 0; int bd = -1;
        for (int d = 0; d < DIRS; d++) { int st[3]; dirStep(d, st); V dir = norm(v(-st[0], -st[1], -st[2])); V o = cellCenter(L, c0[0], c0[1], c0[2]);
            double tEnd = exitT(&G[LEVELS - 1], o, dir); int h; trace(o, dir, tEnd, &h); double f = FIELD[fieldIndex(L, d, c0[0] + side * (c0[1] + side * c0[2]))];
            fprintf(stderr, "d%2d step %2d %2d %2d field %.3f ray %s\n", d, st[0], st[1], st[2], f, h < 0 ? "open" : "hit"); if (h >= 0 && f > best) { best = f; bd = d; } }
        if (bd < 0) return 0;
        int c[3] = {c0[0], c0[1], c0[2]}, d = bd, st[3]; dirStep(d, st); int off[4][3]; double fr[4]; for (int i = 0; i < 4; i++) fr[i] = sweepTap(st, i, off[i]);
        fprintf(stderr, "follow d%d\n", d);
        for (int step = 0; step < 40; step++) {
            int loc = c[0] + side * (c[1] + side * c[2]), cell = FIRST[L] + loc; double share = cellShare(L, c[0], c[1], c[2]); double bestc = 0; int bi = -1;
            fprintf(stderr, " L%d (%d %d %d) field %.3f share %.2f", L, c[0], c[1], c[2], FIELD[fieldIndex(L, d, loc)], share);
            for (int i = 0; i < 4; i++) { if (fr[i] <= 0) continue; double pass = PASS[cell * 27 + tapSlot(-off[i][0], -off[i][1], -off[i][2])]; if (TAPROUND) pass = pass >= TAPCUT;
                int nb[3] = {c[0] + off[i][0], c[1] + off[i][1], c[2] + off[i][2]}; int in = nb[0] >= 0 && nb[1] >= 0 && nb[2] >= 0 && nb[0] < side && nb[1] < side && nb[2] < side;
                double up = in ? FIELD[fieldIndex(L, d, nb[0] + side * (nb[1] + side * nb[2]))] : parentOut(L, d, cellCenter(L, nb[0], nb[1], nb[2]));
                V a = cellCenter(L, c[0], c[1], c[2]), b = cellCenter(L, nb[0], nb[1], nb[2]); V dd = sub(b, a); double len = sqrt(dot(dd, dd)); int h; trace(a, mul(dd, 1 / len), len, &h);
                fprintf(stderr, " | tap%d fr %.2f pass %.0f%s up %.3f%s", i, fr[i], pass, h >= 0 ? " (center line HITS)" : "", up, in ? "" : " parent");
                if (fr[i] * pass * up > bestc && in) { bestc = fr[i] * pass * up; bi = i; } }
            fprintf(stderr, "\n"); if (bi < 0) break; for (int k = 0; k < 3; k++) c[k] += off[bi][k]; }
        return 0;
    }
    if (getenv("PX")) { int x, y; sscanf(getenv("PX"), "%d %d", &x, &y); V p, n; DBG = 1;
        if (primary(x * frame + frame * 0.5 - 0.5, y * frame + frame * 0.5 - 0.5, &p, &n)) { fprintf(stderr, "px %d %d p %.3f %.3f %.3f n %.3f %.3f %.3f\n", x, y, p.x, p.y, p.z, n.x, n.y, n.z); int b; double da = readDA(p, n, &b); fprintf(stderr, "d.a %.4f\n", da); }
        return 0; }
    // region pixels
    snprintf(path, sizeof path, "%s.regions.tsv", outp); FILE *px = fopen(path, "w");
    f = fopen(argv[5], "r"); char region[64]; double pxx, pyy;
    while (fscanf(f, "%63s %lf %lf", region, &pxx, &pyy) == 3) {
        V p, n; if (!primary(pxx, pyy, &p, &n)) continue; if (DBG) fprintf(stderr, "%s px %g %g p %.3f %.3f %.3f n %.3f %.3f %.3f\n", region, pxx, pyy, p.x, p.y, p.z, n.x, n.y, n.z); int bl; double da = readDA(p, n, &bl);
        double tr = -1;
        if (getenv("TRUTH")) { int K = 4096, open = 0; V bu, bv; rayBasis(n, &bu, &bv); V o = add(p, mul(n, 1e-3));
            for (int k = 0; k < K; k++) { double u1 = (k + 0.5) / K, u2 = fmod(k * 0.6180339887498949, 1.0); double r = sqrt(u1), ph = 2 * M_PI * u2;
                V d = add(mul(n, sqrt(1 - u1)), add(mul(bu, r * cos(ph)), mul(bv, r * sin(ph)))); double tEnd = exitT(&G[LEVELS - 1], o, d); int h; trace(o, d, tEnd, &h); open += h < 0; }
            tr = (double)open / K; }
        fprintf(px, "%s\t%g\t%g\t%.5f\t%d\t%.4f\n", region, pxx, pyy, da, bl, tr);
    }
    fclose(f); fclose(px);
    if (frame > 0) {
        int W = (int)cam[11] / frame, H = (int)cam[12] / frame; float *img = malloc(sizeof(float) * W * H * 2);
        #pragma omp parallel for schedule(dynamic, 4)
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) {
            V p, n; float da = NAN, bl = 0;
            if (primary(x * frame + frame * 0.5 - 0.5, y * frame + frame * 0.5 - 0.5, &p, &n)) { int b; da = (float)readDA(p, n, &b); bl = (float)b;
                if (getenv("FRAMETRUTH")) { int K = atoi(getenv("FRAMETRUTH")), open = 0; V bu, bv; rayBasis(n, &bu, &bv); V o = add(p, mul(n, 1e-3));
                    for (int k = 0; k < K; k++) { double u1 = (k + 0.5) / K, u2 = fmod(k * 0.6180339887498949 + 0.37 * (x * 7 + y * 13), 1.0); double r = sqrt(u1), ph = 2 * M_PI * u2;
                        V d = add(mul(n, sqrt(1 - u1)), add(mul(bu, r * cos(ph)), mul(bv, r * sin(ph)))); double tEnd = exitT(&G[LEVELS - 1], o, d); int h; trace(o, d, tEnd, &h); open += h < 0; }
                    da = (float)open / K; } }
            img[2 * (y * W + x)] = da; img[2 * (y * W + x) + 1] = bl;
        }
        snprintf(path, sizeof path, "%s.frame.f32", outp); FILE *o = fopen(path, "wb"); fwrite(&W, 4, 1, o); fwrite(&H, 4, 1, o); fwrite(img, sizeof(float), W * H * 2, o); fclose(o);
    }
    if (GATE == 5) fprintf(stderr, "glsl gate: %ld walks hit the 24-step cap\n", GLSLCAP);
    if (GATEREADS[0]) fprintf(stderr, "gate: %ld corner tests, %.2f sub-voxel reads per test\n", GATEREADS[0], (double)GATEREADS[1] / GATEREADS[0]);
    { long a = 0, b = 0; for (int i = 0; i < 64; i++) { a += SEGSAMPLES[i][0]; b += SEGSAMPLES[i][1]; } if (a) fprintf(stderr, "segVis: %ld corner tests, %.2f plane samples per test\n", a, (double)b / a); }
    for (int c = 0; c < 2; c++) if (PREADS[c][0]) fprintf(stderr, "planes %s: %ld segments, %.2f plane tests per segment\n", c ? "taps" : "reader", PREADS[c][0], (double)PREADS[c][1] / PREADS[c][0]);
    fprintf(stderr, "done\n");
    return 0;
}
