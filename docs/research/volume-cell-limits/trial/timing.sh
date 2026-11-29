#!/usr/bin/env bash
# Step (a) of #47's fallback trial: the deck (frame 399 of trace-before/script.json, 120 frames, 1920 x 1080, step
# timestamps) with main's volume_source.comp and with the trial's, in this tree, alternating. Run it in the worktree's
# root, in the dev shell: bash captures/issue47/trial/timing.sh <run label> main|trial
set -u
R=$(pwd); T=captures/issue47/trial; label=$1; v=$2; out=$R/$T/timing-$label-$v
S=src/Tertius.Rendering/Shaders/volume_source.comp
content=/Users/alexispurslane/Development/tertius/content
echo "uptime: $(uptime)"; echo "GPU processes: $(ps aux | grep -E 'Tertius\.(Demo|Rendering)|xctrace|dotnet test' | grep -v grep | wc -l)"
echo "tree: $R"; echo "commit: $(git rev-parse --short HEAD)"; echo "content root: $content"
echo "shuttle sha256: $(shasum -a 256 $content/tertius.demo/bin/assets/blue-danube/lunar-shuttle/lunarshuttle.model/model.glb | cut -c1-12)"
[ -z "$(git status --short src)" ] || { echo "src is not clean" >&2; exit 1; }
/bin/rm -rf "$out"
[ "$v" = main ] && git show 4163e5a3b:$S > $S
echo "volume_source.comp: $v ($(shasum -a 256 $S | cut -c1-12))"
TERTIUS_CONTENT_ROOT=$content bash tools/demo-timing.sh "$out" "$R/captures/issue47/trace-before/script.json" --size 1920x1080 --step-timestamps on
status=$?
git checkout -q -- $S
git status --short src
echo "exit $status"
python3 - "$out" <<'PY'
import json, sys
t = json.load(open(f"{sys.argv[1]}/gpu-timings.json"))
P = {p["pass"]: p["meanMs"] for p in t.get("passes", [])}
vol = sum(v for k, v in P.items() if k.startswith("directional light volume"))
sw = sum(v for k, v in P.items() if "sweep" in k); src = sum(v for k, v in P.items() if k.endswith("source"))
print(f"frame {t['frame']['meanMs']:.2f} ms (median {t['frame']['medianMs']:.2f}); volume {vol:.2f}; six sweeps {sw:.2f}; two sources {src:.3f}")
print("; ".join(f"{k.replace('directional light volume: ', '')} {v:.3f}" for k, v in P.items() if 'sweep' in k or k.endswith('source')))
PY
