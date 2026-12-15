#!/usr/bin/env bash
# Captures cooked BC7/BC5 ship interior side-by-side MP4 videos, 61-frame boil heatmaps, 2x zoomed consecutive-frame
# comparison strips, floor/rail metrics (both full render and TERTIUS_PROBE_VIEW=1), and airlock-close lag (#417).
#
# Usage:
#   bash docs/research/issue-417/scripts/capture_issue417.sh <main-demo-bin> <branch-demo-bin> <work-dir>
set -euo pipefail

main_bin=$1
branch_bin=$2
work=$3
out=docs/research/issue-417/media
results=docs/research/issue-417/results
mkdir -p "$work" "$out" "$results"

run_demo() {
  local label=$1 bin=$2 script=$3 mkv=$4 extra=${5:-} env_vars=${6:-}
  local tmp="$work/tmp-$label"
  rm -rf "$tmp"
  mkdir -p "$tmp"
  echo "=== Capturing $label ($script) ==="
  # shellcheck disable=SC2086
  bash tools/gpu-lock.sh --shared "$work/lock-$label.log" \
    env $env_vars nix develop --command "$bin" --script "$script" --headless --out "$tmp" --video "$mkv" --fps 60 $extra \
    > "$work/demo-$label.log" 2>&1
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

# 1. demo-surface cabin-walk (full render + 2x floor strip + boil + sbs MP4)
run_demo "walk-main" "$main_bin" "docs/research/issue-410/scripts/cabin-walk.json" "$work/walk-main.mkv"
run_demo "walk-branch" "$branch_bin" "docs/research/issue-410/scripts/cabin-walk.json" "$work/walk-branch.mkv"
make_sbs_mp4 "$work/walk-main.mkv" "$work/walk-branch.mkv" "$out/cabin-walk-sbs.mp4"
run_py docs/research/issue-410/scripts/boil_stream.py \
  "$work/walk-main.mkv" "$work/walk-branch.mkv" "$out/cabin-walk-boil.png" 8.0 2 \
  | tee "$results/cabin-walk-boil.txt"
{
  run_py docs/research/issue-417/scripts/analyze_issue417.py surface "$work/walk-main.mkv" "main-full"
  run_py docs/research/issue-417/scripts/analyze_issue417.py surface "$work/walk-branch.mkv" "branch-full"
} | tee "$results/cabin-walk-metrics.txt"
run_py docs/research/issue-417/scripts/analyze_issue417.py strip \
  "$work/walk-main.mkv" "$work/walk-branch.mkv" "28,30,32,36,38,44" 540 710 440 840 "$out/cabin-walk-floor-strip.png"
rm -f "$work/walk-main.mkv" "$work/walk-branch.mkv"

# 1b. demo-surface cabin-walk (TERTIUS_PROBE_VIEW=1 metrics + 2x floor strip)
run_demo "walk-v1-main" "$main_bin" "docs/research/issue-410/scripts/cabin-walk.json" "$work/walk-v1-main.mkv" "" "TERTIUS_PROBE_VIEW=1"
run_demo "walk-v1-branch" "$branch_bin" "docs/research/issue-410/scripts/cabin-walk.json" "$work/walk-v1-branch.mkv" "" "TERTIUS_PROBE_VIEW=1"
{
  run_py docs/research/issue-417/scripts/analyze_issue417.py surface "$work/walk-v1-main.mkv" "main-probe"
  run_py docs/research/issue-417/scripts/analyze_issue417.py surface "$work/walk-v1-branch.mkv" "branch-probe"
} | tee -a "$results/cabin-walk-metrics.txt"
run_py docs/research/issue-417/scripts/analyze_issue417.py strip \
  "$work/walk-v1-main.mkv" "$work/walk-v1-branch.mkv" "28,30,32,36,38,44" 540 710 440 840 "$out/cabin-walk-floor-probe-strip.png"
rm -f "$work/walk-v1-main.mkv" "$work/walk-v1-branch.mkv"

# 2. demo-exit cabin-unbelt (full render + 2x rail strip + boil + sbs MP4)
run_demo "unbelt-main" "$main_bin" "docs/research/issue-410/scripts/cabin-unbelt.json" "$work/unbelt-main.mkv"
run_demo "unbelt-branch" "$branch_bin" "docs/research/issue-410/scripts/cabin-unbelt.json" "$work/unbelt-branch.mkv"
make_sbs_mp4 "$work/unbelt-main.mkv" "$work/unbelt-branch.mkv" "$out/cabin-unbelt-sbs.mp4"
run_py docs/research/issue-410/scripts/boil_stream.py \
  "$work/unbelt-main.mkv" "$work/unbelt-branch.mkv" "$out/cabin-unbelt-boil.png" 4.0 2 \
  | tee "$results/cabin-unbelt-boil.txt"
{
  run_py docs/research/issue-417/scripts/analyze_issue417.py rail "$work/unbelt-main.mkv" "main-full"
  run_py docs/research/issue-417/scripts/analyze_issue417.py rail "$work/unbelt-branch.mkv" "branch-full"
} | tee "$results/cabin-unbelt-metrics.txt"
run_py docs/research/issue-417/scripts/analyze_issue417.py strip \
  "$work/unbelt-main.mkv" "$work/unbelt-branch.mkv" "26,27,28,29,30,31" 375 425 740 960 "$out/cabin-unbelt-rail-strip.png"
rm -f "$work/unbelt-main.mkv" "$work/unbelt-branch.mkv"

# 2b. demo-exit cabin-unbelt (TERTIUS_PROBE_VIEW=1 metrics + 2x rail strip)
run_demo "unbelt-v1-main" "$main_bin" "docs/research/issue-410/scripts/cabin-unbelt.json" "$work/unbelt-v1-main.mkv" "" "TERTIUS_PROBE_VIEW=1"
run_demo "unbelt-v1-branch" "$branch_bin" "docs/research/issue-410/scripts/cabin-unbelt.json" "$work/unbelt-v1-branch.mkv" "" "TERTIUS_PROBE_VIEW=1"
{
  run_py docs/research/issue-417/scripts/analyze_issue417.py rail "$work/unbelt-v1-main.mkv" "main-probe"
  run_py docs/research/issue-417/scripts/analyze_issue417.py rail "$work/unbelt-v1-branch.mkv" "branch-probe"
} | tee -a "$results/cabin-unbelt-metrics.txt"
run_py docs/research/issue-417/scripts/analyze_issue417.py strip \
  "$work/unbelt-v1-main.mkv" "$work/unbelt-v1-branch.mkv" "26,27,28,29,30,31" 375 425 740 960 "$out/cabin-unbelt-rail-probe-strip.png"
rm -f "$work/unbelt-v1-main.mkv" "$work/unbelt-v1-branch.mkv"

# 3. demo-exit deck-walk (full render + boil + sbs MP4)
run_demo "deck-main" "$main_bin" "docs/research/issue-410/scripts/deck-walk.json" "$work/deck-main.mkv"
run_demo "deck-branch" "$branch_bin" "docs/research/issue-410/scripts/deck-walk.json" "$work/deck-branch.mkv"
make_sbs_mp4 "$work/deck-main.mkv" "$work/deck-branch.mkv" "$out/deck-walk-sbs.mp4"
run_py docs/research/issue-410/scripts/boil_stream.py \
  "$work/deck-main.mkv" "$work/deck-branch.mkv" "$out/deck-walk-boil.png" 8.0 2 \
  | tee "$results/deck-walk-boil.txt"
rm -f "$work/deck-main.mkv" "$work/deck-branch.mkv"

# 4. Airlock-close lag check (-7.953238 stops)
run_demo "airlock-main" "$main_bin" "docs/research/issue-243/scripts/airlock-close.json" "$work/airlock-main.mkv" "--exposure -7.953238"
run_demo "airlock-branch" "$branch_bin" "docs/research/issue-243/scripts/airlock-close.json" "$work/airlock-branch.mkv" "--exposure -7.953238"
run_py docs/research/issue-243/scripts/fall.py \
  "$work/airlock-main.mkv" "$work/airlock-branch.mkv" \
  | tee "$results/airlock-lag.txt"
rm -f "$work/airlock-main.mkv" "$work/airlock-branch.mkv"

echo "=== All issue-417 captures complete ==="
