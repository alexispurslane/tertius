#!/usr/bin/env bash
# Captures representative cooked BC7/BC5 textured ship interior side-by-side videos and 61-frame boil heatmaps
# (main left vs branch right), plus a zoomed 2x leg-gap diagnostic on demo-exit (cabin-unbelt frames 32..42) and
# quantitative hallway walk, standing orbit ceiling, and airlock-close lag checks (#411).
#
# Guardrails:
# - One GPU command at a time under bash tools/gpu-lock.sh --shared.
# - Every Python analysis script wrapped in systemd-run --user --scope -p MemoryMax=4G -p MemorySwapMax=0.
# - Deletes raw temporary frames and intermediate MKVs immediately after computing metrics, MP4s, and heatmaps.
#
# Usage:
#   bash docs/research/issue-411/scripts/capture_media.sh <main-demo-bin> <branch-demo-bin> <work-dir>
set -euo pipefail

main_bin=$1
branch_bin=$2
work=$3
out=docs/research/issue-411/media
results=docs/research/issue-411/results
mkdir -p "$work" "$out" "$results"

run_demo() {
  local label=$1 bin=$2 script=$3 mkv=$4 extra=${5:-} env_prefix=${6:-}
  local tmp="$work/tmp-$label"
  rm -rf "$tmp"
  mkdir -p "$tmp"
  echo "=== Capturing $label ($script) ==="
  # shellcheck disable=SC2086
  if [[ "$bin" == *.dll ]]; then
    bash tools/gpu-lock.sh --shared "$work/lock-$label.log" \
      env $env_prefix nix develop --command dotnet "$bin" --script "$script" --headless --out "$tmp" --video "$mkv" --fps 60 $extra \
      > "$work/demo-$label.log" 2>&1
  else
    bash tools/gpu-lock.sh --shared "$work/lock-$label.log" \
      env $env_prefix nix develop --command "$bin" --script "$script" --headless --out "$tmp" --video "$mkv" --fps 60 $extra \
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

# 1. User-facing cooked BC7/BC5 textured ship interior clips (NO --gray-box)
for spec in \
  "cabin-unbelt|docs/research/issue-411/scripts/cabin-unbelt.json|4.0" \
  "cabin-walk|docs/research/issue-411/scripts/cabin-walk.json|8.0" \
  "deck-walk|docs/research/issue-411/scripts/deck-walk.json|8.0"
do
  IFS='|' read -r name script vmax <<< "$spec"
  run_demo "${name}-main" "$main_bin" "$script" "$work/${name}-main.mkv"
  run_demo "${name}-branch" "$branch_bin" "$script" "$work/${name}-branch.mkv"
  make_sbs_mp4 "$work/${name}-main.mkv" "$work/${name}-branch.mkv" "$out/${name}-sbs.mp4"
  run_py docs/research/issue-411/scripts/boil_stream.py \
    "$work/${name}-main.mkv" "$work/${name}-branch.mkv" "$out/${name}-boil.png" "$vmax" 2 \
    | tee "$results/${name}-boil.txt"
  if [[ "$name" == "cabin-unbelt" ]]; then
    # Save frame 37 full reference for locating the pilot's legs, and keep MKVs until leg crop runs.
    nix develop --command ffmpeg -y -v error -i "$work/${name}-main.mkv" -vf "select=eq(n\,37)" -fps_mode vfr -frames:v 1 "$work/cabin-unbelt-f37-main.png"
    nix develop --command ffmpeg -y -v error -i "$work/${name}-branch.mkv" -vf "select=eq(n\,37)" -fps_mode vfr -frames:v 1 "$work/cabin-unbelt-f37-branch.png"
  else
    rm -f "$work/${name}-main.mkv" "$work/${name}-branch.mkv"
  fi
done

# 2. Probe-view isolation of demo-exit cabin-unbelt (frames 0..45) for leg-gap blockiness verification
cat > "$work/cabin-unbelt-short.json" <<'EOF'
{
  "scene": "demo-exit",
  "window": { "width": 1280, "height": 720 },
  "steps": [
    { "do": "camera", "entity": "cabin-camera" },
    { "do": "post", "to": { "kind": "entity", "id": "person" }, "event": "LeaveShip", "payload": null },
    { "do": "run", "ticks": 60 },
    { "do": "film", "name": "cabin-unbelt-probe", "frames": 45, "every": 1 }
  ]
}
EOF
run_demo "cabin-probe-main" "$main_bin" "$work/cabin-unbelt-short.json" "$work/cabin-probe-main.mkv" "--upscaling off --screen-trace off" "TERTIUS_PROBE_VIEW=1"
run_demo "cabin-probe-branch" "$branch_bin" "$work/cabin-unbelt-short.json" "$work/cabin-probe-branch.mkv" "--upscaling off --screen-trace off" "TERTIUS_PROBE_VIEW=1"

# 3. Quantitative hallway walk check (-2.0 stops, walk frames 100..900)
run_demo "hallway-main" "$main_bin" "scripts/hallway-walk.json" "$work/hallway-main.mkv" "--exposure -2.0"
run_demo "hallway-branch" "$branch_bin" "scripts/hallway-walk.json" "$work/hallway-branch.mkv" "--exposure -2.0"
run_py docs/research/issue-411/scripts/boil_stream.py \
  "$work/hallway-main.mkv" "$work/hallway-branch.mkv" "$work/hallway-walk-boil.png" 6.0 2 100 900 \
  | tee "$results/hallway-walk-boil.txt"
rm -f "$work/hallway-main.mkv" "$work/hallway-branch.mkv" "$work/hallway-walk-boil.png"

# 4. Quantitative standing orbit ceiling check (-2.0 stops, frames 100..1100 of rect-lamps-long)
run_demo "orbit-stand-main" "$main_bin" "docs/research/issue-243/scripts/rect-lamps-long.json" "$work/orbit-stand-main.mkv" "--exposure -2.0 --size 1280x720"
run_demo "orbit-stand-branch" "$branch_bin" "docs/research/issue-243/scripts/rect-lamps-long.json" "$work/orbit-stand-branch.mkv" "--exposure -2.0 --size 1280x720"
run_py docs/research/issue-411/scripts/boil_stream.py \
  "$work/orbit-stand-main.mkv" "$work/orbit-stand-branch.mkv" "$work/orbit-stand-boil.png" 4.0 2 100 1100 \
  | tee "$results/orbit-stand-boil.txt"
rm -f "$work/orbit-stand-main.mkv" "$work/orbit-stand-branch.mkv" "$work/orbit-stand-boil.png"

# 5. Quantitative airlock-close lag check (-7.953238 stops, frames to stay under 2%)
run_demo "airlock-main" "$main_bin" "docs/research/issue-243/scripts/airlock-close.json" "$work/airlock-main.mkv" "--exposure -7.953238"
run_demo "airlock-branch" "$branch_bin" "docs/research/issue-243/scripts/airlock-close.json" "$work/airlock-branch.mkv" "--exposure -7.953238"
run_py docs/research/issue-243/scripts/fall.py \
  "$work/airlock-main.mkv" "$work/airlock-branch.mkv" \
  | tee "$results/airlock-lag.txt"
rm -f "$work/airlock-main.mkv" "$work/airlock-branch.mkv"

echo "=== Media & quantitative captures complete (cabin-unbelt MKVs retained in $work for leg-gap crop) ==="
