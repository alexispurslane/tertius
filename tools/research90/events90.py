"""RESEARCH tool code of #90, never for merge: reads the frame log of a walk (TERTIUS_DEBUG_FRAME_LOG) and prints, for
each walk frame (tick 1132 + k), what changed from the frame before: lights that enter or leave the list, a light's
tier or shadow slot, the count of shadow tiles, and the cascades whose texel index (the center's place against the
anchor, in texels) moved by a whole texel or more on either axis. With --frames it prints only those frames.
usage: events90.py <frames.log> [--first-tick 1132] [--frames 86 87 96 97 ...]
"""
import argparse
import re


def blocks(path):
    block = None
    for line in open(path):
        if line.startswith("frame "):
            if block:
                yield block
            f = line.split()
            block = {"tick": int(f[2]), "line": line.strip(), "cascades": {}, "lights": {}}
        elif line.startswith("cascade "):
            f = line.split()
            block["cascades"][(int(f[1]), int(f[2]))] = (float(f[4]), float(f[6]), float(f[7]))
        elif line.startswith("light "):
            m = re.match(r"light (\d+) entity (\S+) at (\S+) (\S+) (\S+) reach (\S+) tier (\S+) rank (\S+) shadow (.*)", line.strip())
            block["lights"][m.group(2)] = {"at": tuple(float(v) for v in m.group(3, 4, 5)), "tier": m.group(7),
                                           "shadow": m.group(9), "rank": float(m.group(8))}
    if block:
        yield block


def main():
    p = argparse.ArgumentParser()
    p.add_argument("log")
    p.add_argument("--first-tick", type=int, default=1132)
    p.add_argument("--frames", type=int, nargs="*")
    a = p.parse_args()
    previous = None
    for b in blocks(a.log):
        frame = b["tick"] - a.first_tick
        if previous is not None and frame >= 0 and (not a.frames or frame in a.frames):
            notes = []
            for e in sorted(set(previous["lights"]) | set(b["lights"])):
                was, now = previous["lights"].get(e), b["lights"].get(e)
                if was is None:
                    notes.append(f"light {e} enters ({now['tier']}, {now['shadow']})")
                elif now is None:
                    notes.append(f"light {e} leaves")
                else:
                    if was["tier"] != now["tier"]:
                        notes.append(f"light {e} tier {was['tier']} -> {now['tier']}")
                    if was["shadow"].split()[0] != now["shadow"].split()[0] or (
                        was["shadow"].startswith("tiles") and was["shadow"].split()[2] != now["shadow"].split()[2]):
                        notes.append(f"light {e} shadow {was['shadow']} -> {now['shadow']}")
            for k, (ix, iy, _) in b["cascades"].items():
                if k in previous["cascades"]:
                    px, py, _ = previous["cascades"][k]
                    if abs(round(ix) - round(px)) or abs(round(iy) - round(py)):
                        notes.append(f"cascade {k[0]}.{k[1]} moves {round(ix) - round(px):+d}, {round(iy) - round(py):+d} texels")
            tiles = re.search(r"tiles (\d+)", b["line"]).group(1)
            ptiles = re.search(r"tiles (\d+)", previous["line"]).group(1)
            if tiles != ptiles:
                notes.append(f"shadow tiles {ptiles} -> {tiles}")
            print(f"frame {frame} (tick {b['tick']}): " + ("; ".join(notes) if notes else "nothing"))
        previous = b


if __name__ == "__main__":
    main()
