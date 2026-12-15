#!/usr/bin/env bash
# Captures representative textured ship interior side-by-side videos and 61-frame boil heatmaps (main left vs branch
# right), plus quantitative hallway walk, standing orbit ceiling, and airlock-close lag checks (#410).
#
# Guardrails:
# - One GPU command at a time under bash tools/gpu-lock.sh --shared.
# - Every Python analysis script wrapped in systemd-run --user --scope -p MemoryMax=4G -p MemorySwapMax=0.
# - Deletes raw temporary frames and intermediate MKVs immediately after computing metrics, MP4s, and heatmaps.
#
# Usage:
#   bash docs/research/issue-410/scripts/capture_media.sh <main-demo-dll> <branch-demo-dll> <work-dir>
set -euo pipefail

main_dll=$1
branch_dll=$2
work=$3
out=docs/research/issue-410/media
results=docs/research/issue-410/results
mkdir -p "$work" "$out" "$results"

run_demo() {
  local label=$1 bin=$2 script=$3 mkv=$4 extra=${5:-}
  local tmp="$work/tmp-$label"
  rm -rf "$tmp"
  mkdir -p "$tmp"
  echo "=== Capturing $label ($script) ==="
  # shellcheck disable=SC2086
  if [[ "$bin" == *.dll ]]; then
    bash tools/gpu-lock.sh --shared "$work/lock-$label.log" \
      nix develop --command dotnet "$bin" --script "$script" --headless --out "$tmp" --video "$mkv" --fps 60 $extra \
      > "$work/demo-$label.log" 2>&1
  else
    bash tools/gpu-lock.sh --shared "$work/lock-$label.log" \
      nix develop --command "$bin" --script "$script" --headless --out "$tmp" --video "$mkv" --fps 60 $extra \
      > "$work/demo-$label.log" 2>&1
  fi
  rm -rf "$tmp"
}

run_py() {
  systemd-run --user --scope -p MemoryMax=4G -p MemorySwapMax=0 -- \
    nix develop --command python3 -I "$@"
}

make_sbs_mp4() {
  local main_mkv=$1 branch_mkv=$2 mp4=$3
  nix develop --command ffmpeg -y -v error -i "$main_mkv" -i "$branch_mkv" \
    -filter_complex "[0:v]scale=640:360[l];[1:v]scale=640:360[r];[l][r]hstack=inputs=2" \
    -c:v libx264 -pix_fmt yuv420p -crf 20 -r 60 -movflags +faststart "$mp4"
}

# 1. User-facing textured ship interior clips (cooked BC7/BC5, NO --gray-box)
for spec in \
  "cabin-unbelt|docs/research/issue-410/scripts/cabin-unbelt.json|4.0" \
  "cabin-walk|docs/research/issue-410/scripts/cabin-walk.json|8.0" \
  "deck-walk|docs/research/issue-410/scripts/deck-walk.json|8.0"
do
  IFS='|' read -r name script vmax <<< "$spec"
  run_demo "${name}-main" "$main_dll" "$script" "$work/${name}-main.mkv"
  run_demo "${name}-branch" "$branch_dll" "$script" "$work/${name}-branch.mkv"
  make_sbs_mp4 "$work/${name}-main.mkv" "$work/${name}-branch.mkv" "$out/${name}-sbs.mp4"
  run_py docs/research/issue-410/scripts/boil_stream.py \
    "$work/${name}-main.mkv" "$work/${name}-branch.mkv" "$out/${name}-boil.png" "$vmax" 2 \
    | tee "$results/${name}-boil.txt"
  rm -f "$work/${name}-main.mkv" "$work/${name}-branch.mkv"
done

# 2. Quantitative hallway walk check (-2.0 stops, walk frames 100..900)
run_demo "hallway-main" "$main_dll" "scripts/hallway-walk.json" "$work/hallway-main.mkv" "--exposure -2.0"
run_demo "hallway-branch" "$branch_dll" "scripts/hallway-walk.json" "$work/hallway-branch.mkv" "--exposure -2.0"
run_py docs/research/issue-410/scripts/boil_stream.py \
  "$work/hallway-main.mkv" "$work/hallway-branch.mkv" "$work/hallway-walk-boil.png" 6.0 2 100 900 \
  | tee "$results/hallway-walk-boil.txt"
rm -f "$work/hallway-main.mkv" "$work/hallway-branch.mkv" "$work/hallway-walk-boil.png"

# 3. Quantitative standing orbit ceiling check (-2.0 stops, frames 100..1100 of rect-lamps-long)
run_demo "orbit-stand-main" "$main_dll" "docs/research/issue-243/scripts/rect-lamps-long.json" "$work/orbit-stand-main.mkv" "--exposure -2.0 --size 1280x720"
run_demo "orbit-stand-branch" "$branch_dll" "docs/research/issue-243/scripts/rect-lamps-long.json" "$work/orbit-stand-branch.mkv" "--exposure -2.0 --size 1280x720"
run_py docs/research/issue-410/scripts/boil_stream.py \
  "$work/orbit-stand-main.mkv" "$work/orbit-stand-branch.mkv" "$work/orbit-stand-boil.png" 4.0 2 100 1100 \
  | tee "$results/orbit-stand-boil.txt"
rm -f "$work/orbit-stand-main.mkv" "$work/orbit-stand-branch.mkv" "$work/orbit-stand-boil.png"

# 4. Quantitative airlock-close lag check (-7.953238 stops, frames to stay under 2%)
run_demo "airlock-main" "$main_dll" "docs/research/issue-243/scripts/airlock-close.json" "$work/airlock-main.mkv" "--exposure -7.953238"
run_demo "airlock-branch" "$branch_dll" "docs/research/issue-243/scripts/airlock-close.json" "$work/airlock-branch.mkv" "--exposure -7.953238"
run_py docs/research/issue-243/scripts/fall.py \
  "$work/airlock-main.mkv" "$work/airlock-branch.mkv" \
  | tee "$results/airlock-lag.txt"
rm -f "$work/airlock-main.mkv" "$work/airlock-branch.mkv"

echo "=== All captures complete ==="
