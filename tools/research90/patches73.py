"""Research tool code of #73, #67 and #75: finds, counts and draws the PATCHES of a walk, the areas of the picture whose
light changes when the view does not explain it.

A patch is a connected area of at least --area of the frame (1% by default), in which the change keeps one sign and
exceeds a threshold, in levels of 255 of the luminance (Rec. 709 weights on the 8-bit channels):
- a STEP: the change from the frame before exceeds --step (3 levels);
- a FADE: the change over --span frames (10) exceeds --drift (6 levels), and no step covers half of it in that span.

Two modes:
- walk: one sequence of frames (a video, or the left or right half of a side-by-side video). The change between two
  frames is the later frame minus the earlier frame warped onto it by the optical flow between them (Farneback), so
  the camera's motion is removed as far as the picture shows it. Pixels where the flow does not come back to itself
  (forward-backward error above 1 px), or that the warp takes from outside the frame, are left out.
- pairs: two sequences of the same camera places (two placements of the grids). The change is B minus A, frame by
  frame, without flow. Each frame's patches use --step as the threshold.

The changes are smoothed with a Gaussian of --sigma px first (1.5% of the frame's height by default), which keeps the
coding noise of a video below the thresholds and leaves areas of 1% of the frame.

usage:
  patches73.py walk <video or folder of cockpit-*.png> <left|right|whole> <out dir> [--snaps snaps73.txt]
      [--control <folder of the same walk with the light volume off>]
  With --control, the measure follows the frame minus the control's frame along the control's flow, so that the view's
  own change, which both renders share, cancels. That difference is NOT the volume's light alone: it holds the pass's own
  light AND the negative of every light that the pass scales. The light volume scales the eye's environment map by its
  transmission (d.a, about 0.045 on the corridor's walls), so the difference holds about 95% of the map's term, negated
  (#90, #94). Until #94's control exists, compare picture with picture, or dump the terms.
  patches73.py pairs <dir A> <dir B> <glob> <out dir>
It writes <out dir>/patches.md (the table), patches.json, a map per frame with patches (maps/) and three crops of the
most visible patches as before/after pairs (crops/)."""
import argparse
import glob
import json
import math
import os
import re

import cv2
import numpy as np
from scipy import ndimage

REGIONS = {"dark canopy": (1100, 150, 150, 100), "overhead panel": (770, 65, 120, 130), "left wall": (20, 350, 200, 150),
           "cabin floor": (700, 600, 200, 80), "console beside the display": (852, 515, 30, 25),
           "right wall": (980, 560, 70, 140)}


def luminance(bgr):
    f = bgr.astype(np.float32)
    return 0.0722 * f[..., 0] + 0.7152 * f[..., 1] + 0.2126 * f[..., 2]


def read_video(path, half):
    """The frames of a video, or of a folder of cockpit-*.png frames, in order."""
    if os.path.isdir(path):
        images = (cv2.imread(f) for f in sorted(glob.glob(os.path.join(path, "cockpit-*.png"))))
    else:
        cap = cv2.VideoCapture(path)
        images = iter(lambda: cap.read()[1], None)
    frames = []
    for img in images:
        w = img.shape[1]
        if half == "left":
            img = img[:, :w // 2]
        elif half == "right":
            img = img[:, w // 2:]
        frames.append(img)
    return frames


def flow_between(a, b):
    """The flow that takes each pixel of b to its place in a, and the mask of pixels where it is trustworthy."""
    ga, gb = cv2.cvtColor(a, cv2.COLOR_BGR2GRAY), cv2.cvtColor(b, cv2.COLOR_BGR2GRAY)
    args = dict(pyr_scale=0.5, levels=5, winsize=21, iterations=5, poly_n=7, poly_sigma=1.5, flags=0)
    back = cv2.calcOpticalFlowFarneback(gb, ga, None, **args)   # b -> a
    fwd = cv2.calcOpticalFlowFarneback(ga, gb, None, **args)    # a -> b
    h, w = ga.shape
    xs, ys = np.meshgrid(np.arange(w, dtype=np.float32), np.arange(h, dtype=np.float32))
    mx, my = xs + back[..., 0], ys + back[..., 1]
    inside = (mx >= 0) & (mx <= w - 1) & (my >= 0) & (my <= h - 1)
    fx = cv2.remap(fwd[..., 0], mx, my, cv2.INTER_LINEAR)
    fy = cv2.remap(fwd[..., 1], mx, my, cv2.INTER_LINEAR)
    consistent = np.hypot(back[..., 0] + fx, back[..., 1] + fy) < 1.0
    return mx, my, inside & consistent


def glare(img, radius):
    """The pixels at or near light above 200 levels: the bloom around a bright opening grows and shrinks with the
    view, which the flow cannot follow."""
    bright = (luminance(img) > 200).astype(np.uint8)
    k = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (2 * radius + 1, 2 * radius + 1))
    return cv2.dilate(bright, k) > 0


def change(a, b):
    """b minus a warped onto b, in levels of luminance, and the mask of valid pixels: the flow holds, and neither
    frame has glare there (glare)."""
    mx, my, valid = flow_between(a, b)
    warped = cv2.remap(a, mx, my, cv2.INTER_LINEAR, borderMode=cv2.BORDER_REPLICATE)
    radius = int(0.04 * a.shape[0])
    valid &= ~glare(b, radius) & ~glare(warped, radius)
    return luminance(b) - luminance(warped), valid


def smooth(d, valid, sigma):
    """A Gaussian mean of d over the valid pixels only; invalid pixels come back as nan."""
    w = ndimage.gaussian_filter(valid.astype(np.float32), sigma)
    s = ndimage.gaussian_filter(np.where(valid, d, 0).astype(np.float32), sigma)
    out = s / np.maximum(w, 1e-6)
    out[(w < 0.5) | ~valid] = np.nan
    return out


def components(d, threshold, min_area):
    """The connected areas of one sign above threshold: [(sign, mask)]."""
    out = []
    for sign in (1, -1):
        hot = np.nan_to_num(sign * d, nan=0) > threshold
        labels, n = ndimage.label(hot, structure=np.ones((3, 3)))
        if n == 0:
            continue
        areas = ndimage.sum(hot, labels, range(1, n + 1))
        for i, a in enumerate(areas):
            if a >= min_area:
                out.append((sign, labels == i + 1))
    return out


def describe(mask, d, size):
    h, w = mask.shape
    ys, xs = np.nonzero(mask)
    s = 1280 / w   # report places in the 1280 x 720 frame of #67's regions
    box = [int(xs.min() * s), int(ys.min() * s), int((xs.max() + 1) * s), int((ys.max() + 1) * s)]
    cx, cy = xs.mean() * s, ys.mean() * s
    regions = [name for name, (x0, y0, rw, rh) in REGIONS.items()
               if not (box[2] < x0 or box[0] > x0 + rw or box[3] < y0 or box[1] > y0 + rh)]
    fx, fy = cx / 1280, cy / (h * s)
    surface = ("left wall" if fx < 0.3 else "right wall" if fx > 0.7 else
               "ceiling" if fy < 0.35 else "floor" if fy > 0.65 else "far end")
    return dict(box=box, center=[round(cx), round(cy)], surface=surface, area=round(100 * mask.sum() / mask.size, 2),
                mean=round(float(np.nanmean(d[mask])), 2), peak=round(float(np.nanmax(np.abs(d[mask]))), 2),
                regions=regions)


def snaps_of(path):
    """{frame: 'grids that snap'} from snaps73.txt."""
    out = {}
    if not path or not os.path.exists(path):
        return out
    for line in open(path):
        m = re.match(r"\| (\d+) \| ([^|]+) \|", line)
        if m:
            out[int(m.group(1))] = m.group(2).strip()
    return out


def events(found, gap=1):
    """Joins patches of one kind and sign that overlap in frames at most `gap` apart into events."""
    out = []
    for p in sorted(found, key=lambda p: p["frame"]):
        for e in out:
            if (e["kind"] == p["kind"] and e["sign"] == p["sign"] and p["frame"] - e["last"] <= gap
                    and (e["mask"] & p["mask"]).sum() > 0.25 * min(e["mask"].sum(), p["mask"].sum())):
                e["last"] = p["frame"]
                e["mask"] = e["mask"] | p["mask"]
                e["parts"].append(p)
                break
        else:
            out.append(dict(kind=p["kind"], sign=p["sign"], first=p["frame"], last=p["frame"], mask=p["mask"].copy(),
                            parts=[p]))
    return out


def colour_map(d, limit):
    v = np.clip(np.nan_to_num(d, nan=0) / limit, -1, 1)
    img = np.zeros(d.shape + (3,), np.uint8)
    img[..., 2] = (255 * np.clip(v, 0, 1)).astype(np.uint8)     # brighter: red
    img[..., 0] = (255 * np.clip(-v, 0, 1)).astype(np.uint8)    # darker: blue
    img[np.isnan(d)] = (40, 40, 40)
    return img


def crop_pair(before, after, mask, label_a, label_b, title, path, change_map=None):
    h, w = mask.shape
    ys, xs = np.nonzero(mask)
    cx, cy = int(xs.mean()), int(ys.mean())
    half = int(max(xs.max() - xs.min(), ys.max() - ys.min(), h // 4) * 0.7)
    x0, y0 = max(0, cx - half), max(0, cy - half)
    x1, y1 = min(w, cx + half), min(h, cy + half)
    outline = (ndimage.binary_dilation(mask, iterations=2) & ~mask)[y0:y1, x0:x1]
    tiles = []
    shown = [(before, label_a), (after, label_b)]
    if change_map is not None:
        shown.append((change_map, "change (red brighter, blue darker)"))
    for img, label in shown:
        t = img[y0:y1, x0:x1].copy()
        scale = max(1, 480 // max(t.shape[:2]))
        t = cv2.resize(t, None, fx=scale, fy=scale, interpolation=cv2.INTER_NEAREST)
        o = cv2.resize(outline.astype(np.uint8), (t.shape[1], t.shape[0]), interpolation=cv2.INTER_NEAREST) > 0
        dotted = o & ((np.indices(o.shape).sum(0) // 6) % 2 == 0)
        t[dotted] = (255, 0, 255)
        cv2.putText(t, label, (8, 26), cv2.FONT_HERSHEY_SIMPLEX, 0.7, (0, 0, 0), 4, cv2.LINE_AA)
        cv2.putText(t, label, (8, 26), cv2.FONT_HERSHEY_SIMPLEX, 0.7, (255, 255, 255), 1, cv2.LINE_AA)
        tiles.append(t)
    gap = np.full((tiles[0].shape[0], 8, 3), 255, np.uint8)
    pair = np.hstack([x for t in tiles for x in (t, gap)][:-1])
    band = np.full((36, pair.shape[1], 3), 255, np.uint8)
    cv2.putText(band, title, (8, 24), cv2.FONT_HERSHEY_SIMPLEX, 0.6, (0, 0, 0), 1, cv2.LINE_AA)
    cv2.imwrite(path, np.vstack([band, pair]), [cv2.IMWRITE_JPEG_QUALITY, 92])


def change_against(control, frames, t0, t1):
    """The change of the volume's part of the picture, the frame minus the control's frame at the same camera place
    (in levels of luminance), from t0 to t1: its value at t1 minus its value at t0 warped by the control's flow. The
    view's own change, which both renders share, cancels."""
    mx, my, valid = flow_between(control[t0], control[t1])
    part0 = luminance(frames[t0]) - luminance(control[t0])
    part1 = luminance(frames[t1]) - luminance(control[t1])
    warped = cv2.remap(part0, mx, my, cv2.INTER_LINEAR, borderMode=cv2.BORDER_REPLICATE)
    radius = int(0.04 * frames[t1].shape[0])
    for img in (frames[t0], frames[t1], control[t0], control[t1]):
        valid &= ~glare(img, radius)
    return part1 - warped, valid


def walk(a):
    frames = read_video(a.video, a.half)
    control = read_video(a.control, a.half) if a.control else None
    pair_change = (lambda t0, t1: change_against(control, frames, t0, t1)) if control else (
        lambda t0, t1: change(frames[t0], frames[t1]))
    n = len(frames)
    h, w = frames[0].shape[:2]
    sigma = a.sigma * h
    min_area = a.area * h * w
    snaps = snaps_of(a.snaps)
    steps, fades = {}, {}
    found = []
    for t in range(1, n):
        d, valid = pair_change(t - 1, t)
        steps[t] = smooth(d, valid, sigma)
        for sign, mask in components(steps[t], a.step, min_area):
            found.append(dict(kind="step", sign=sign, frame=t, mask=mask, **describe(mask, steps[t], (w, h))))
    for t in range(a.span, n):
        d, valid = pair_change(t - a.span, t)
        fades[t] = smooth(d, valid, sigma)
        for sign, mask in components(fades[t], a.drift, min_area):
            stepped = np.zeros_like(mask)
            for s in range(t - a.span + 1, t + 1):
                for p in found:
                    if p["kind"] == "step" and p["frame"] == s and p["sign"] == sign:
                        stepped |= p["mask"]
            if (stepped & mask).sum() < 0.5 * mask.sum():
                found.append(dict(kind="fade", sign=sign, frame=t, mask=mask, **describe(mask, fades[t], (w, h))))
    report(a, frames, found, snaps, {"step": steps, "fade": fades}, a.span)


def pairs(a):
    names = sorted(os.path.basename(p) for p in glob.glob(os.path.join(a.dir_a, a.pattern)))
    found, diffs, frames_a, frames_b = [], {}, [], []
    for t, name in enumerate(names):
        fa = cv2.imread(os.path.join(a.dir_a, name))
        fb = cv2.imread(os.path.join(a.dir_b, name))
        frames_a.append(fa)
        frames_b.append(fb)
        h, w = fa.shape[:2]
        valid = np.ones((h, w), bool)
        diffs[t] = smooth(luminance(fb) - luminance(fa), valid, a.sigma * h)
        for sign, mask in components(diffs[t], a.step, a.area * h * w):
            found.append(dict(kind="placement", sign=sign, frame=t, mask=mask, **describe(mask, diffs[t], (w, h))))
    report(a, (frames_a, frames_b), found, {}, {"placement": diffs}, 0)


def report(a, frames, found, snaps, maps, span):
    os.makedirs(os.path.join(a.out, "maps"), exist_ok=True)
    os.makedirs(os.path.join(a.out, "crops"), exist_ok=True)
    ev = events(found, gap=1 if a.mode == "walk" else 0)
    for e in ev:
        e["weight"] = float(sum(p["area"] * p["peak"] for p in e["parts"]))
        top = max(e["parts"], key=lambda p: p["area"] * p["peak"])
        e["top"] = top
    ev.sort(key=lambda e: -e["weight"])
    rows = []
    lines = [f"Patches of {a.video if a.mode == 'walk' else a.dir_b + ' minus ' + a.dir_a}: "
             f"{len(ev)} events from {len(found)} patches (step > {a.step}, drift > {a.drift} over {a.span} frames, "
             f"area >= {100 * a.area:.1f}% of the frame, smoothing sigma {100 * a.sigma:.1f}% of the height).", "",
             "| # | kind | frames | frames with a patch | surface (by place) | center (1280 x 720) | largest area (% of "
             "frame) | mean change at the largest (levels) | peak (levels) | #67 regions | snaps |",
             "|---|---|---|---|---|---|---|---|---|---|---|"]
    for i, e in enumerate(ev, 1):
        top = e["top"]
        hit = sorted({p["frame"] for p in e["parts"]})
        if e["kind"] == "step":
            on = [f"{f}: {snaps[f]}" for f in hit if f in snaps]
            snapped = f"{len(on)} of {len(hit)} on a snap" + (f" ({'; '.join(on)})" if on else "")
        elif e["kind"] == "fade":
            inside = [f for f in range(e["first"] - span, e["last"] + 1) if f in snaps]
            snapped = f"{len(inside)} snaps in its {e['last'] - e['first'] + span + 1} frames"
        else:
            snapped = "-"
        e["snapped"] = snapped
        lines.append(f"| {i} | {e['kind']} | {e['first'] - (span if e['kind'] == 'fade' else 0)} to {e['last']} | "
                     f"{len(hit)} | {top['surface']} | {top['center']} | {top['area']} | {top['mean']:+.1f} | "
                     f"{top['peak']:.1f} | {', '.join(top['regions']) or '-'} | {snapped} |")
        rows.append(dict(kind=e["kind"], first=e["first"], last=e["last"], weight=e["weight"],
                         top={k: v for k, v in top.items() if k != "mask"}, snaps=e["snapped"], frames=hit,
                         parts=[{k: v for k, v in q.items() if k != "mask"} for q in e["parts"]]))
    open(os.path.join(a.out, "patches.md"), "w").write("\n".join(lines) + "\n")
    json.dump(rows, open(os.path.join(a.out, "patches.json"), "w"), indent=1)
    if a.mode == "walk" and a.outlines:
        # Every frame with the outlines of its patches: steps solid (red brighter, blue darker), fades dashed (orange
        # brighter, cyan darker). Frames without a patch are written unchanged, so that the folder is the whole walk.
        os.makedirs(a.outlines, exist_ok=True)
        colours = {("step", 1): (0, 0, 255), ("step", -1): (255, 64, 0), ("fade", 1): (0, 160, 255),
                   ("fade", -1): (255, 255, 0)}
        for t, img in enumerate(frames):
            img = img.copy()
            for p in found:
                if p["frame"] != t:
                    continue
                contours, _ = cv2.findContours(p["mask"].astype(np.uint8), cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_NONE)
                colour = colours[(p["kind"], p["sign"])]
                if p["kind"] == "step":
                    cv2.drawContours(img, contours, -1, colour, 3, cv2.LINE_AA)
                else:
                    for c in contours:
                        for k in range(0, len(c) - 6, 12):
                            cv2.line(img, tuple(c[k][0]), tuple(c[k + 6][0]), colour, 3, cv2.LINE_AA)
            cv2.imwrite(os.path.join(a.outlines, f"outline-{t:06d}.png"), img)
    for kind, per_frame in maps.items():
        for t in sorted({p["frame"] for p in found if p["kind"] == kind}):
            cv2.imwrite(os.path.join(a.out, "maps", f"{kind}-{t:04d}.png"), colour_map(per_frame[t], 3 * a.step))
    for i, e in enumerate(ev[:a.crops], 1):
        top = e["top"]
        t = top["frame"]
        if a.mode == "walk":
            back = 1 if e["kind"] == "step" else span
            # The earlier frame warped onto the later one by the flow, so that both tiles show the same surfaces.
            guide = frames if a.control is None else read_video(a.control, a.half)
            mx, my, _ = flow_between(guide[t - back], guide[t])
            before = cv2.remap(frames[t - back], mx, my, cv2.INTER_LINEAR, borderMode=cv2.BORDER_REPLICATE)
            after = frames[t]
            la, lb = f"frame {t - back}, moved onto {t}", f"frame {t}"
        else:
            before, after = frames[0][t], frames[1][t]
            la, lb = "placement A", "placement B"
        change_map = colour_map(maps[e["kind"]][t], 3 * a.step)
        title = (f"patch {i}: {e['kind']} at frame {t}, {top['mean']:+.1f} levels over {top['area']}% of the frame, "
                 f"{top['surface']}")
        crop_pair(before, after, top["mask"], la, lb, title, os.path.join(a.out, "crops", f"patch-{i}.jpg"), change_map)
    print("\n".join(lines[:40]))


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    sub = ap.add_subparsers(dest="mode", required=True)
    w = sub.add_parser("walk")
    w.add_argument("video")
    w.add_argument("half", choices=["left", "right", "whole"])
    w.add_argument("out")
    w.add_argument("--snaps")
    w.add_argument("--outlines", help="a folder for every frame with its patches' outlines")
    w.add_argument("--control", help="a folder of the same walk without the light volume. The difference holds the volume's own light AND the "
                   "negative of every light that the volume scales (the eye's environment map at 1 - d.a): not the "
                   "volume's part alone (#90, #94)")
    p = sub.add_parser("pairs")
    p.add_argument("dir_a")
    p.add_argument("dir_b")
    p.add_argument("pattern")
    p.add_argument("out")
    for s in (w, p):
        s.add_argument("--step", type=float, default=3.0)
        s.add_argument("--drift", type=float, default=6.0)
        s.add_argument("--span", type=int, default=10)
        s.add_argument("--area", type=float, default=0.01)
        s.add_argument("--sigma", type=float, default=0.015)
        s.add_argument("--crops", type=int, default=3)
    a = ap.parse_args()
    (walk if a.mode == "walk" else pairs)(a)
