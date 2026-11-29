#!/usr/bin/env bash
# One take of a built export under the GPU lock, by default of the cockpit (docs/research/light-volume-walls/tools/cockpit.json).
# usage: take.sh <tree> <commit> <out> <content root> <exposure stops | auto> [script]
# It writes take.txt into <out>: the tree's path, the commit, the content root and the shuttle's sha256, and the GPU check.
set -eu
root=/Users/alexispurslane/.t3/worktrees/tertius/t3-b67add1f-0dc50d255c9044c2
tree=$1 commit=$2 out=$3 content=$4 exposure=$5 script=${6:-$root/docs/research/light-volume-walls/tools/cockpit.json}
mkdir -p "$out"
shuttle=$content/tertius.demo/bin/assets/blue-danube/lunar-shuttle/lunarshuttle.model/model.glb
{
  echo "tree: $tree"
  echo "commit: $commit"
  echo "content root: $content"
  echo "shuttle sha256: $(shasum -a 256 "$shuttle" | cut -d' ' -f1)"
  echo "exposure: $exposure"
  echo "script: $script"
  echo "uptime: $(uptime)"
  echo "GPU processes before the take: $(ps aux | grep -E 'Tertius\.(Demo|Rendering)|xctrace|dotnet test' | grep -v grep | wc -l)"
} | tee "$out/take.txt"
args=(--script "$script" --headless --out "$out")
[ "$exposure" = auto ] || args+=(--exposure "$exposure")
cd "$tree"
TERTIUS_CONTENT_ROOT=$content bash "$root/tools/gpu-lock.sh" "$out/lock.log" \
  "$tree/src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo" "${args[@]}" > "$out/render.log" 2>&1
echo "exit $?; $(ls "$out" | grep -c png) frames" | tee -a "$out/take.txt"
