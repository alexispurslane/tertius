#!/usr/bin/env bash
# The rerun of the cockpit takes of step 1 of the layer rule's measurements (the first script lacked the step to follow-camera), one GPU job at a time. Main is its own build in
# captures/issue47/main-tree (an export of 4163e5a3b, with git init and no commit); the layer rule is this worktree's
# Release build at 97997790c (WallFacesStayInClear = false). Run it in the worktree's root, in the dev shell.
set -u
R=$(pwd); V=$R/captures/issue47/layer/video; M=$R/captures/issue47/main-tree; take=$R/captures/issue47/cockpit/take.sh
F=/Users/alexispurslane/Development/tertius/content; O=$R/content
[ -z "$(git status --short src)" ] || { echo "src is not clean" >&2; exit 1; }
grep -q 'WallFacesStayInClear = false;' src/Tertius.Rendering/Shaders/volume_source.comp || { echo "constant is on" >&2; exit 1; }
for job in "cockpit main" "cockpit layer"; do
  set -- $job
  until [ "$(sysctl -n vm.loadavg | awk '{print int($2)}')" -lt 10 ]; do sleep 20; done
  if [ "$1" = deck ]; then content=$F; stops=2.8312; else content=$O; stops=2.4775; fi
  if [ "$2" = main ]; then tree=$M; commit="4163e5a3b (export, no commit)"; else tree=$R; commit=$(git rev-parse --short HEAD); fi
  bash "$take" "$tree" "$commit" "$V/$1-$2" "$content" "$stops" "$V/$1-video.json" > "$V/$1-$2.log" 2>&1
  echo "$job: $(tail -1 "$V/$1-$2.log")"
done
