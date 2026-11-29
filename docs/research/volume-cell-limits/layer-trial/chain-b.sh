#!/usr/bin/env bash
# Runs step (b) and the wash pictures of step (c) after the timings, one GPU job at a time.
set -u
while pgrep -f 'layer/timings.sh' > /dev/null; do sleep 10; done
for state in main layer clear; do
  until [ "$(sysctl -n vm.loadavg | awk '{print int($2)}')" -lt 10 ]; do sleep 20; done
  echo "$state: start $(date +%T), GPU processes $(ps aux | grep -E 'Tertius\.(Demo|Rendering)|xctrace|dotnet test' | grep -v grep | wc -l)"
  bash captures/issue47/layer/volume-values.sh "values-$state" "$state"
  echo "$state: $(cat captures/issue47/layer/values-$state/summary.txt 2>/dev/null | grep -E 'total:' | tail -1)"
done
echo "pictures: start $(date +%T)"
bash captures/issue47/layer/pictures.sh
echo "chain done $(date +%T)"
