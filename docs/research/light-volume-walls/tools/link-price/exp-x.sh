#!/usr/bin/env bash
# Experiments X1 and X2 of #47's link-pass price: the deck (tools/demo-timing.sh, frame 399 of trace-before/script.json,
# 120 frames, 1920 x 1080, step timestamps) with the link pass one invocation per link slot (X1), and with that plus the
# skip of cells without surface inside a link's box (X2). Run it in the worktree's root, in the dev shell:
#   bash captures/issue47/bisect/exp-x.sh x1|x2
# It copies the variant into src, times it and restores src from git.
set -u
R=$(pwd); B=captures/issue47/bisect; X=$B/x; v=$1; out=$R/$B/out-exp-$v
S=src/Tertius.Rendering/Shaders
echo "uptime: $(uptime)"; echo "GPU processes: $(ps aux | grep -E 'Tertius\.(Demo|Rendering)|xctrace|dotnet test' | grep -v grep | wc -l)"
pwd; git rev-parse --short HEAD
[ -z "$(git status --short src)" ] || { echo "src is not clean" >&2; exit 1; }
/bin/rm -rf "$out"
/bin/cp -f $X/volume_link.$v.comp $S/volume_link.comp
/bin/cp -f $X/LightVolumePass.x1.cs src/Tertius.Rendering/Passes/LightVolumePass.cs
[ "$v" = x2 ] && /bin/cp -f $X/volume.x2.glsl $S/volume.glsl
git diff --stat src
TERTIUS_CONTENT_ROOT=$R/captures/issue47/main-tree/content bash tools/demo-timing.sh "$out" \
  "$R/captures/issue47/trace-before/script.json" --size 1920x1080 --step-timestamps on
status=$?
git checkout -q -- src/Tertius.Rendering/Shaders/volume_link.comp src/Tertius.Rendering/Shaders/volume.glsl \
  src/Tertius.Rendering/Passes/LightVolumePass.cs
git status --short src
echo "exit $status"
python3 - "$R/$B" "$v" <<'EOF'
import json, sys
for n in ["exp-no-link-pass", "exp-link-no-atomics", f"exp-{sys.argv[2]}"]:
    t = json.load(open(f"{sys.argv[1]}/out-{n}/gpu-timings.json"))
    P = {p["pass"]: p["meanMs"] for p in t.get("passes", [])}
    vol = sum(v for k, v in P.items() if k.startswith("directional light volume"))
    steps = "; ".join(f"{k} {v:.3f}" for k, v in P.items() if "plate" in k or "link" in k)
    print(f"{n}: frame {t['frame']['meanMs']:.2f} ms (median {t['frame']['medianMs']:.2f}); volume {vol:.2f} ms; {steps}")
EOF
