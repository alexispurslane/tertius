#!/usr/bin/env bash
# Experiment B of #47's plate-extents look: the deck with the link pass's atomics removed (volume_link.comp.expB),
# in the worktree at its HEAD. It restores the shader afterwards. Run it in the worktree's root, in the dev shell.
set -u
R=$(pwd); B=captures/issue47/bisect; out=$R/$B/out-exp-link-no-atomics
echo "uptime: $(uptime)"; echo "GPU processes: $(ps aux | grep -E 'Tertius\.(Demo|Rendering)|xctrace|dotnet test' | grep -v grep | wc -l)"
pwd; git rev-parse --short HEAD
/bin/rm -rf "$out"
/bin/cp -f $B/volume_link.comp.expB src/Tertius.Rendering/Shaders/volume_link.comp
TERTIUS_CONTENT_ROOT=$R/captures/issue47/main-tree/content bash tools/demo-timing.sh "$out" \
  "$R/captures/issue47/trace-before/script.json" --size 1920x1080 --step-timestamps on
status=$?
/bin/cp -f $B/volume_link.comp.orig src/Tertius.Rendering/Shaders/volume_link.comp
git status --short src
echo "exit $status"
python3 - "$R/$B" <<'EOF'
import json, sys
for n in ["exp-no-link-pass", "exp-link-no-atomics"]:
    t = json.load(open(f"{sys.argv[1]}/out-{n}/gpu-timings.json"))
    P = {p["pass"]: p["meanMs"] for p in t.get("passes", [])}
    vol = sum(v for k, v in P.items() if k.startswith("directional light volume"))
    steps = "; ".join(f"{k} {v:.3f}" for k, v in P.items() if "plate" in k or "link" in k)
    print(f"{n}: frame {t['frame']['meanMs']:.2f} ms; volume {vol:.2f} ms; {steps}")
EOF
