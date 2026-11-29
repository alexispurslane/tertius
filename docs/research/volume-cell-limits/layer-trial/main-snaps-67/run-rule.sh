#!/usr/bin/env bash
# The layer rule's corridor walk with the FIXED shuttle, for #47 against main's walk of #67 (walk/): the same script,
# frame plan and held exposure 2.4775, on this worktree's Release demo at the branch's pushed head (src unchanged since).
# Run it in the worktree's root, in the dev shell.
set -u
R=$(pwd); S=$R/captures/issue47/snap67; V=$R/captures/issue47/layer/video
take=$R/captures/issue47/cockpit/take.sh; F=/Users/alexispurslane/Development/tertius/content
head=$(git rev-parse --short origin/issue-47-layer-rule)
[ -z "$(git diff --stat "$head" -- src)" ] || { echo "src differs from the pushed head $head" >&2; exit 1; }
until [ "$(sysctl -n vm.loadavg | awk '{print int($2)}')" -lt 10 ]; do sleep 20; done
dotnet build src/Tertius.Demo -c Release -v quiet -nologo > "$S/rule-build.log" 2>&1 || { tail -20 "$S/rule-build.log"; exit 1; }
until [ "$(sysctl -n vm.loadavg | awk '{print int($2)}')" -lt 10 ]; do sleep 20; done
bash "$take" "$R" "$head (the pushed head)" "$S/walk-rule" "$F" 2.4775 "$V/cockpit-video.json" > "$S/walk-rule.log" 2>&1
tail -1 "$S/walk-rule.log"
