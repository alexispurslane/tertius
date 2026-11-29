#!/usr/bin/env bash
# Runs the four alternating deck timings of step (a). Run it in the worktree's root, in the dev shell.
set -u
until [ "$(sysctl -n vm.loadavg | awk '{print int($2)}')" -lt 10 ]; do sleep 20; done
uptime
for run in "1 main" "1 layer" "2 main" "2 layer"; do
  set -- $run
  bash captures/issue47/layer/timing.sh "$1" "$2" > "captures/issue47/layer/timing-$1-$2.log" 2>&1
  echo "$run: $(tail -1 "captures/issue47/layer/timing-$1-$2.log")"
done
git status --short src
