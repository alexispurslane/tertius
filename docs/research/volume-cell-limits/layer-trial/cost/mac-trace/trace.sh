#!/usr/bin/env bash
# #47 ship: the Mac trace of the timing deck (frame 399 of trace-before/script.json, 120 frames, 1920 x 1080, step
# timestamps), main and the branch's head alternating, each from its own checkout: main in captures/issue47/main-checkout
# (a git worktree of origin/main), the branch in this worktree. The fixed shuttle from the shared content root, read only.
# Run it in the worktree's root, in the dev shell: bash captures/issue47/ship/trace.sh
set -u
R=$(pwd); S=$R/captures/issue47/ship; content=/Users/alexispurslane/Development/tertius/content
script=$R/captures/issue47/trace-before/script.json
echo "shuttle sha256: $(shasum -a 256 $content/tertius.demo/bin/assets/blue-danube/lunar-shuttle/lunarshuttle.model/model.glb | cut -c1-12)"
for run in "1 main" "1 branch" "2 main" "2 branch"; do
  set -- $run
  until [ "$(sysctl -n vm.loadavg | awk '{print int($2)}')" -lt 10 ]; do sleep 20; done
  tree=$R; [ "$2" = main ] && tree=$R/captures/issue47/main-checkout
  out=$S/trace-$1-$2; /bin/rm -rf "$out"
  echo "== $run: $(uptime); GPU processes: $(ps aux | grep -E 'Tertius\.(Demo|Rendering)|xctrace|dotnet test' | grep -v grep | wc -l)"
  (cd "$tree" && TERTIUS_CONTENT_ROOT=$content bash tools/demo-timing.sh "$out" "$script" --size 1920x1080 --step-timestamps on) > "$S/trace-$1-$2.log" 2>&1
  echo "exit $?"; grep -m2 -E '^tree|^commit|tree:' "$S/trace-$1-$2.log"
  python3 - "$out" <<'PY'
import json, sys
t = json.load(open(f"{sys.argv[1]}/gpu-timings.json"))
P = {p["pass"]: p["meanMs"] for p in t.get("passes", [])}
vol = sum(v for k, v in P.items() if k.startswith("directional light volume"))
sw = sum(v for k, v in P.items() if "sweep" in k); src = sum(v for k, v in P.items() if k.endswith("source"))
print(f"tree {t.get('treePath')} commit {t.get('commit')} uncommitted {t.get('uncommittedChanges')}; frame {t['frame']['meanMs']:.2f} ms (median {t['frame']['medianMs']:.2f}); volume {vol:.2f}; six sweeps {sw:.2f}; two sources {src:.3f}")
PY
done
