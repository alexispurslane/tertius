// The window lights (issue #219, docs/research/issue-219/README.md): the light that comes into a room through a window,
// gathered as an area light instead of by the chance that a probe's ray finds the window. A shader that includes this
// file includes screen_probe.glsl and ray_hit.glsl first.
//
// A WINDOW is a convex quad in the plane of its pane, camera-relative in world axes, whose front faces the room
// (WindowRenderLight, PreparedWindow). A ray of the probes or of the cache that meets a pane from the room's side counts
// nothing (ray_hit.glsl, RayWindowMask), because the window's light holds what lies beyond it.
//
// THE MAP. Each window keeps the radiance of the outside over its outward hemisphere in WindowMapSide² texels of equal
// solid angle (windowHemisphereDirection), in the window's own axes, so that the map turns with its ship. In every frame
// one ray per texel starts at a jittered point of the quad (screen_probe_window.comp) and blends its hit's light into the
// texel's running mean of up to WindowMapSamples samples. The map assumes that the outside is far compared with the
// window: every point of the window sees the same radiance along one direction.
//
// THE LEVELS. Each map keeps a mip chain of WindowMapLevels levels: a texel of level L is the mean of 2 × 2 texels of
// level L - 1, so it covers 4^L texels of level 0. A patch of the gather reads the level whose texel covers as much solid
// angle as the patch, between the two nearest levels. Near a large window a patch spans many texels of level 0, and a
// read of level 0 at its center took one texel for all of them: as a probe moved, its patches' centers crossed the
// texels of a detailed outside, and the light mottled from probe to probe.
//
// THE GATHER. A probe in front of a window splits the quad into n × n patches by its size in the probe's view. Each patch
// sends the map's radiance along the direction to its center, over its solid angle (Van Oosterom and Strackee 1983).
// The sum over the patches above the probe's horizon is the window's light without shadows. A few visibility rays to
// jittered points of the window give the share of the window that the probe sees, and that share scales the window's
// light. A probe's rays are shared between its windows by their light without shadows
// (screen_probe_window_shares.comp).
#ifndef TERTIUS_WINDOW_LIGHT_GLSL
#define TERTIUS_WINDOW_LIGHT_GLSL

// The most windows that a frame gathers (ScreenProbePass.MaxWindows).
const uint MaxWindows = 64u;
const uint WindowMapSide = 16u;
const uint WindowMapTexels = WindowMapSide * WindowMapSide;
// The levels of a map's mip chain, from WindowMapSide² texels down to 1, and the texels of all of them: a slot's stride.
const uint WindowMapLevels = 5u;
const uint WindowMapStride = 16u * 16u + 8u * 8u + 4u * 4u + 2u * 2u + 1u;
// The solid angle of a texel of level 0, in sr.
const float WindowTexelSolidAngle = 2.0 * PI / float(WindowMapTexels);
// The most samples that a texel of a map averages: the map follows a change of the outside over about as many frames.
const float WindowMapSamples = 16.0;
// The most patches along each side of a window, and the angle of a patch's side in the probe's view, in rad.
const uint WindowMaxPatches = 4u;
const float WindowPatchAngle = 0.25;

// One window: its four corners (xyz) in order around its front, its front (xyz), the hemisphere of its pane as
// rayHemisphere gives it, which a map's ray that leaves the ray scene reads, and its map's slot (x) and whether the slot
// is new this frame (y, 1), so that its first rays replace what the slot held.
struct WindowRecord
{
    vec4 corners[4];
    vec4 front;
    vec4 hemisphere;
    uvec4 info;
};

// The windows' table (ScreenProbePass.WindowTableBytes): the header (x the windows of this frame), the records, then the
// maps of the MaxWindows slots, WindowMapStride texels each: the levels from 0 up, each row by row, rgb the radiance and
// a, in level 0, the samples.
layout(buffer_reference, std430, buffer_reference_align = 16) buffer WindowTable
{
    uvec4 header;
    WindowRecord windows[MaxWindows];
    vec4 maps[];
};

uint windowCount()
{
    return probe.windows == uvec2(0u) ? 0u : min(WindowTable(probe.windows).header.x, MaxWindows);
}

WindowRecord windowRecord(uint w)
{
    return WindowTable(probe.windows).windows[w];
}

// The window's axes: u along its first edge, v across it, and out, the normal that leaves the room.
void windowAxes(WindowRecord window, out vec3 u, out vec3 v, out vec3 out_)
{
    out_ = -window.front.xyz;
    u = normalize(window.corners[1].xyz - window.corners[0].xyz);
    u = normalize(u - out_ * dot(u, out_));
    v = cross(out_, u);
}

// The point of the window at (s, t) of its quad, bilinear between its corners.
vec3 windowPoint(WindowRecord window, vec2 st)
{
    vec3 bottom = mix(window.corners[0].xyz, window.corners[1].xyz, st.x);
    vec3 top = mix(window.corners[3].xyz, window.corners[2].xyz, st.x);
    return mix(bottom, top, st.y);
}

// The hemisphere of the map: Clarberg's equal-area octahedral map holds the upper hemisphere in the diamond
// |x| + |y| <= 1 of its square, and a turn by 45° with a scale of 1 / √2 spreads that diamond over the whole square.
// Both keep areas in proportion, so every texel of the map covers the same solid angle, 2π / WindowMapTexels.
vec3 windowHemisphereDirection(vec2 square)
{
    vec2 p = square * 2.0 - 1.0;
    vec2 q = vec2(p.x + p.y, p.y - p.x) * 0.5;
    return equalAreaDirection(q * 0.5 + 0.5);
}

vec2 windowHemisphereSquare(vec3 local)
{
    vec2 q = equalAreaSquare(vec3(local.xy, max(local.z, 0.0))) * 2.0 - 1.0;
    return clamp(vec2(q.x - q.y, q.x + q.y) * 0.5 + 0.5, 0.0, 1.0);
}

// The first texel of level `level` in a slot's part of the maps.
uint windowLevelStart(uint level)
{
    uint start = 0u;
    for (uint k = 0u; k < level; k++)
        start += (WindowMapSide >> k) * (WindowMapSide >> k);
    return start;
}

// The radiance of level `level` of the map that starts at `first`, at `square` of the map's square, bilinear between the
// level's texel centers.
vec3 windowLevelRadiance(uint first, uint level, vec2 square)
{
    int side = int(WindowMapSide >> level);
    vec2 at = square * float(side) - 0.5;
    vec2 base = floor(at);
    vec2 f = at - base;
    ivec2 b = ivec2(base);
    first += windowLevelStart(level);
    WindowTable table = WindowTable(probe.windows);
    vec3 sum = vec3(0.0);
    for (int k = 0; k < 4; k++)
    {
        ivec2 o = ivec2(k & 1, k >> 1);
        ivec2 t = clamp(b + o, ivec2(0), ivec2(side - 1));
        float weight = (o.x == 1 ? f.x : 1.0 - f.x) * (o.y == 1 ? f.y : 1.0 - f.y);
        sum += weight * table.maps[first + uint(t.y * side + t.x)].rgb;
    }
    return sum;
}

// The map's mean radiance over `solidAngle` sr around a direction in the window's axes: the level whose texel covers that
// solid angle, blended between the two nearest levels.
vec3 windowRadiance(uint slot, vec3 local, float solidAngle)
{
    float level = clamp(0.5 * log2(max(solidAngle, 1e-12) / WindowTexelSolidAngle), 0.0, float(WindowMapLevels - 1u));
    uint low = uint(level);
    uint high = min(low + 1u, WindowMapLevels - 1u);
    vec2 square = windowHemisphereSquare(local);
    uint first = slot * WindowMapStride;
    return mix(windowLevelRadiance(first, low, square), windowLevelRadiance(first, high, square), level - float(low));
}

// The solid angle of the triangle a b c seen from the origin (Van Oosterom and Strackee 1983).
float triangleSolidAngle(vec3 a, vec3 b, vec3 c)
{
    float la = length(a), lb = length(b), lc = length(c);
    float numerator = abs(dot(a, cross(b, c)));
    float denominator = la * lb * lc + dot(a, b) * lc + dot(a, c) * lb + dot(b, c) * la;
    return 2.0 * atan(numerator, denominator);
}

// Whether a surface point of unit normal n faces the window: the point lies in front of the window's plane, and some
// corner lies above the point's horizon.
bool facesWindow(WindowRecord window, vec3 p, vec3 n)
{
    if (dot(p - window.corners[0].xyz, window.front.xyz) <= 0.0)
        return false;
    for (int k = 0; k < 4; k++)
        if (dot(window.corners[k].xyz - p, n) > 0.0)
            return true;
    return false;
}

// The patches along each side of a window seen from p.
uint windowPatches(WindowRecord window, vec3 p)
{
    vec3 a = window.corners[0].xyz - p, b = window.corners[1].xyz - p, c = window.corners[2].xyz - p,
         d = window.corners[3].xyz - p;
    float omega = triangleSolidAngle(a, b, c) + triangleSolidAngle(a, c, d);
    return clamp(uint(ceil(sqrt(omega) / WindowPatchAngle)), 1u, WindowMaxPatches);
}

// One patch (i, j) of n × n of a window seen from p: the direction to its center, and its solid angle.
float windowPatch(WindowRecord window, vec3 p, uint n, uint i, uint j, out vec3 direction)
{
    float step = 1.0 / float(n);
    vec2 low = vec2(i, j) * step;
    vec3 a = windowPoint(window, low) - p;
    vec3 b = windowPoint(window, low + vec2(step, 0.0)) - p;
    vec3 c = windowPoint(window, low + vec2(step)) - p;
    vec3 d = windowPoint(window, low + vec2(0.0, step)) - p;
    direction = normalize(windowPoint(window, low + 0.5 * step) - p);
    return triangleSolidAngle(a, b, c) + triangleSolidAngle(a, c, d);
}

// The light of patch (i, j) of n × n of a window at p, of unit normal `normal`, with no shadows: the map's mean radiance
// over the patch times its solid angle, along `direction` to the patch's center, or none for a patch below p's horizon.
vec3 windowPatchLight(WindowRecord window, vec3 p, vec3 normal, uint n, uint i, uint j, out vec3 direction)
{
    float omega = windowPatch(window, p, n, i, j, direction);
    if (dot(direction, normal) <= 0.0)
        return vec3(0.0);
    vec3 u, v, out_;
    windowAxes(window, u, v, out_);
    vec3 local = vec3(dot(direction, u), dot(direction, v), dot(direction, out_));
    return windowRadiance(window.info.x, local, omega) * omega;
}

// The irradiance that the window gives p, of unit normal n, with no shadows, from one patch: what the cache weighs the
// windows by.
vec3 windowIrradiance(uint w, vec3 p, vec3 n)
{
    WindowRecord window = windowRecord(w);
    if (!facesWindow(window, p, n))
        return vec3(0.0);
    vec3 u, v, out_;
    windowAxes(window, u, v, out_);
    vec3 d;
    float omega = windowPatch(window, p, 1u, 0u, 0u, d);
    return windowRadiance(window.info.x, vec3(dot(d, u), dot(d, v), dot(d, out_)), omega) * omega * max(dot(d, n), 0.0);
}

// Whether visibility ray k from p, of unit normal n, reaches the window: the ray goes to point k of the R2 sequence over
// the window, shifted by `seed`. It stops at the window's plane, and the panes are not in its mask, so only a drawn
// instance blocks it.
bool windowRayClear(WindowRecord window, vec3 p, vec3 n, uint k, uint seed)
{
    vec3 origin = p + n * originOffsetAt(p);
    vec2 shift = vec2(float(seed & 0xffffu), float(seed >> 16)) / 65536.0;
    vec2 st = fract(shift + float(k + 1u) * vec2(0.7548776662466927, 0.5698402909980532));
    vec3 to = windowPoint(window, st) - origin;
    float reach = length(to);
    return reach <= RayOriginOffset || rayIsClearOf(origin, to / reach, reach - RayOriginOffset, RaySeenMask);
}

// The share of `rays` visibility rays from p, of unit normal n, to window w that reach it (windowRayClear).
float windowVisibility(uint w, vec3 p, vec3 n, uint rays, uint seed)
{
    WindowRecord window = windowRecord(w);
    uint clear = 0u;
    for (uint k = 0u; k < rays; k++)
        if (windowRayClear(window, p, n, k, seed))
            clear++;
    return float(clear) / float(max(rays, 1u));
}

// THE SHARES. A probe's clear share of each window comes from "window shares" (screen_probe_window_shares.comp), a
// dispatch of its own: a ray query in the harmonics' shader lowered its occupancy, and the harmonics took 0.42 ms in the
// exit cabin with the rays and 0.037 ms without them. The words keep each tile's share per slot in two halves by the
// frame's parity: the low 16 bits the share from 0 to 1, the high 16 bits the frame's stamp.
layout(buffer_reference, std430, buffer_reference_align = 4) buffer WindowShareWords { uint words[]; };

// The word of slot `slot` in tile `index` for frame `frameIndex`.
uint shareAt(uint index, uint slot, uint frameIndex)
{
    return (index * MaxWindows + slot) * 2u + (frameIndex & 1u);
}

// The stamp of a frame in the high half of a share's word: never 0, so a cleared word matches no frame.
uint shareStamp(uint frameIndex)
{
    return (frameIndex & 0x7fffu) | 0x8000u;
}

// The share of slot `slot` that tile `index` measured or kept in frame `frameIndex`, or -1 if it has none.
float windowShare(uint index, uint slot, uint frameIndex)
{
    uint word = WindowShareWords(probe.windowShares).words[shareAt(index, slot, frameIndex)];
    return (word >> 16) == shareStamp(frameIndex) ? float(word & 0xffffu) / 65535.0 : -1.0;
}

// A receiver, a probe or a cache cell, whose windows send it less than WindowQuietShare of its own light, by what its
// last visibility rays let through, is quiet: it traces fewer visibility rays and weights them so that its windows' light
// stays unbiased. Only the noise of that small light grows.
const float WindowQuietShare = 0.02;

void keepWindowShare(uint index, uint slot, uint frameIndex, float share)
{
    WindowShareWords(probe.windowShares).words[shareAt(index, slot, frameIndex)] =
        (shareStamp(frameIndex) << 16) | uint(clamp(share, 0.0, 1.0) * 65535.0 + 0.5);
}

// RESEARCH (ResearchAim, issue #219, "Best case of guiding"): the experiment "perfect aim". The windows' table serves as
// an oracle of where the windows are. A receiver aims a share of its rays at uniform points on the windows that it faces,
// each window chosen by aimWeight, and weights every sample by the balance heuristic over its ray kinds.

bool windowLightsOff()
{
    return (probe.aim.x & 1u) != 0u;
}

float probeAimShare()
{
    return float((probe.aim.x >> 8) & 0xffu) / 100.0;
}

float cacheAimShare()
{
    return float((probe.aim.x >> 16) & 0xffu) / 100.0;
}

float windowArea(WindowRecord window)
{
    vec3 a = window.corners[0].xyz, b = window.corners[1].xyz, c = window.corners[2].xyz, d = window.corners[3].xyz;
    return 0.5 * (length(cross(b - a, c - a)) + length(cross(c - a, d - a)));
}

// How strongly a receiver at p with normal n aims at a window: its projected solid angle about its center, with a floor
// on the receiver's cosine, or 0 for a window that the receiver does not face.
float aimWeight(WindowRecord window, vec3 p, vec3 n)
{
    if (!facesWindow(window, p, n))
        return 0.0;
    vec3 c = 0.25 * (window.corners[0].xyz + window.corners[1].xyz + window.corners[2].xyz + window.corners[3].xyz);
    vec3 v = c - p;
    float d2 = max(dot(v, v), 1e-6);
    vec3 direction = v * inversesqrt(d2);
    return windowArea(window) * max(dot(-direction, window.front.xyz), 0.0) / d2 * max(dot(direction, n), 0.05);
}

// The sum of aimWeight over the windows.
float aimTotal(vec3 p, vec3 n)
{
    float total = 0.0;
    for (uint w = 0u; w < windowCount(); w++)
        total += aimWeight(windowRecord(w), p, n);
    return total;
}

// A direction from `origin` to a uniform point (by `st`) on a window, chosen in proportion to aimWeight by `pick` (0 to 1).
vec3 aimDirection(vec3 origin, vec3 p, vec3 n, float total, float pick, vec2 st)
{
    float target = pick * total;
    float sum = 0.0;
    uint chosen = 0u;
    for (uint w = 0u; w < windowCount(); w++)
    {
        float weight = aimWeight(windowRecord(w), p, n);
        if (weight <= 0.0)
            continue;
        chosen = w;
        sum += weight;
        if (sum >= target)
            break;
    }
    return normalize(windowPoint(windowRecord(chosen), st) - origin);
}

// The solid-angle density of aimDirection's directions at `direction` from `origin`.
float aimDensity(vec3 origin, vec3 direction, vec3 p, vec3 n, float total)
{
    float density = 0.0;
    for (uint w = 0u; w < windowCount(); w++)
    {
        WindowRecord window = windowRecord(w);
        float weight = aimWeight(window, p, n);
        float facing = dot(direction, window.front.xyz);
        if (weight <= 0.0 || facing >= 0.0)
            continue;
        float t = dot(window.corners[0].xyz - origin, window.front.xyz) / facing;
        if (t <= 0.0)
            continue;
        vec3 x = origin + t * direction;
        int positive = 0, negative = 0;
        for (int k = 0; k < 4; k++)
        {
            vec3 a = window.corners[k].xyz, b = window.corners[(k + 1) & 3].xyz;
            float side = dot(cross(b - a, x - a), window.front.xyz);
            positive += side >= 0.0 ? 1 : 0;
            negative += side <= 0.0 ? 1 : 0;
        }
        if (positive == 4 || negative == 4)
            density += weight / total * t * t / (windowArea(window) * -facing);
    }
    return density;
}

#endif
