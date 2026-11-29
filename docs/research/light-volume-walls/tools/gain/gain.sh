#!/usr/bin/env bash
# The gain pairs of #47 (input A): for each scene, main's own build with the renderer's exposure, then main and the
# branch's head both fixed at main's settled exposure (its last frame's), all with the fixed shuttle of the shared
# content root. Run it in the worktree's root, in the dev shell: bash captures/issue47/gain/gain.sh deck floor
set -eu
R=$(pwd); G=$R/captures/issue47/gain; F=/Users/alexispurslane/Development/tertius/content
take=$R/captures/issue47/cockpit/take.sh
for scene in "$@"; do
  case $scene in
  deck) script=$R/captures/issue47/trace-before/script.json ;;
  floor) script=$G/floor.json ;;
  esac
  [ -f "$G/$scene-main-auto/exposure.json" ] || bash "$take" "$R/captures/issue47/main-tree" 4163e5a3b "$G/$scene-main-auto" "$F" auto "$script"
  stops=$(python3 -c "import json,sys; print(json.load(open(sys.argv[1]))[-1]['stops'])" "$G/$scene-main-auto/exposure.json")
  echo "$scene: settled on main's last frame: $stops stops"
  bash "$take" "$R/captures/issue47/main-tree" 4163e5a3b "$G/$scene-main" "$F" "$stops" "$script"
  bash "$take" "$R/captures/issue47/head-3b4b2e8e3" 3b4b2e8e3 "$G/$scene-head" "$F" "$stops" "$script"
done
