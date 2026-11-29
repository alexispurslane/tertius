#!/usr/bin/env bash
# Step (c) and (d) of #47's fallback trial: the trial's takes at main's settled exposures, and the terminal's main takes.
# Run it in the worktree's root, in the dev shell: bash captures/issue47/trial/pairs/takes.sh <take ...>
set -eu
R=$(pwd); P=$R/captures/issue47/trial/pairs; F=/Users/alexispurslane/Development/tertius/content; O=$R/content
take=$R/captures/issue47/cockpit/take.sh; M=$R/captures/issue47/main-tree; head=$(git rev-parse --short HEAD)
for t in "$@"; do
  case $t in
  deck-trial) bash "$take" "$R" "$head" "$P/deck-trial" "$F" -0.04481906 "$R/captures/issue47/trace-before/script.json" ;;
  cockpit-trial) bash "$take" "$R" "$head" "$P/cockpit-trial" "$F" 5.94955 "$P/cockpit.json" ;;
  terminal-main-auto) bash "$take" "$M" 4163e5a3b "$P/terminal-main-auto" "$F" auto "$P/terminal.json" ;;
  terminal-main|terminal-trial)
    stops=$(python3 -c "import json,sys; print(json.load(open(sys.argv[1]))[-1]['stops'])" "$P/terminal-main-auto/exposure.json")
    if [ "$t" = terminal-main ]; then bash "$take" "$M" 4163e5a3b "$P/$t" "$F" "$stops" "$P/terminal.json"
    else bash "$take" "$R" "$head" "$P/$t" "$F" "$stops" "$P/terminal.json"; fi ;;
  old-main) bash "$take" "$M" 4163e5a3b "$P/old-main" "$O" 6.0043726 "$P/cockpit.json" ;;
  old-trial) bash "$take" "$R" "$head" "$P/old-trial" "$O" 6.0043726 "$P/cockpit.json" ;;
  esac
done
