#!/usr/bin/env bash
# #67's first measurement: the corridor walk forward of the old shuttle's video, on main's own build, with the FIXED
# shuttle from the shared content root (read only). First the short probe with auto exposure, then the walk at the held
# exposure: main's settled value at tick 1186, or 2.4775 (the old video's) if it lies within 0.1 stop of that.
# Run it in the worktree's root, in the dev shell.
set -u
R=$(pwd); S=$R/captures/issue47/snap67; V=$R/captures/issue47/layer/video; M=$R/captures/issue47/main-tree
take=$R/captures/issue47/cockpit/take.sh; F=/Users/alexispurslane/Development/tertius/content
[ -z "$(git diff --stat 4163e5a3b origin/main -- src content)" ] || { echo "main's renderer changed since 4163e5a3b" >&2; exit 1; }
until [ "$(sysctl -n vm.loadavg | awk '{print int($2)}')" -lt 10 ]; do sleep 20; done
bash "$take" "$M" "4163e5a3b (export, no commit)" "$S/probe" "$F" auto "$V/cockpit-probe.json" > "$S/probe.log" 2>&1
settled=$(python3 -I -c "import json,sys; e=json.load(open(sys.argv[1])); print([x['stops'] for x in e if x['capture']=='x01186'][0])" "$S/probe/exposure.json")
held=$(python3 -I -c "import sys; s=float(sys.argv[1]); print('2.4775' if abs(s-2.4775) <= 0.1 else repr(s))" "$settled")
echo "settled at tick 1186: $settled; held: $held" | tee "$S/exposure.txt"
until [ "$(sysctl -n vm.loadavg | awk '{print int($2)}')" -lt 10 ]; do sleep 20; done
bash "$take" "$M" "4163e5a3b (export, no commit)" "$S/walk" "$F" "$held" "$V/cockpit-video.json" > "$S/walk.log" 2>&1
tail -1 "$S/probe.log" "$S/walk.log"
