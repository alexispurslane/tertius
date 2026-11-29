#!/usr/bin/env bash
# Steps (c) and (d) of #47's layer-rule trial: the layer rule's takes at main's settled exposures, as the fallback
# trial took them (captures/issue47/trial/pairs/takes.sh). Run it in the worktree's root, in the dev shell, after a
# Release build of the demo at the trial's commit: bash captures/issue47/layer/takes.sh <take ...>
set -eu
R=$(pwd); P=$R/captures/issue47/layer/pairs; F=/Users/alexispurslane/Development/tertius/content; O=$R/content
take=$R/captures/issue47/cockpit/take.sh; head=$(git rev-parse --short HEAD)
[ -z "$(git status --short src)" ] || { echo "src is not clean" >&2; exit 1; }
mkdir -p "$P"
for t in "$@"; do
  case $t in
  deck-layer) bash "$take" "$R" "$head" "$P/deck-layer" "$F" -0.04481906 "$R/captures/issue47/trace-before/script.json" ;;
  cockpit-layer) bash "$take" "$R" "$head" "$P/cockpit-layer" "$F" 5.94955 "$R/captures/issue47/trial/pairs/cockpit.json" ;;
  old-layer) bash "$take" "$R" "$head" "$P/old-layer" "$O" 6.0043726 "$R/captures/issue47/trial/pairs/cockpit.json" ;;
  esac
done
