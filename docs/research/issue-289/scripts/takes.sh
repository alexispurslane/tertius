#!/usr/bin/env bash
# The takes of #289: takes.sh <out> <scene> <view> <mode>:<seed>... Run it in the dev shell at the branch's root, under
# tools/gpu-lock.sh --shared. <scene> is orbit, orbitlong, cabin or deck; <view> is probe (TERTIUS_PROBE_VIEW=1, the
# probes' diffuse light alone) or full. Each take writes <out>/<scene>-<view>-m<mode>-s<seed>.mkv.
set -u
out=$1 scene=$2 view=$3
shift 3
demo=src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo.dll
case $scene in
  orbit) script=docs/research/issue-289/scripts/orbit-noise.json exposure=-2.389354 ;;
  orbitlong) script=docs/research/issue-243/scripts/rect-lamps-long.json exposure=-2.389354 ;;
  cabin) script=scripts/ter-kh4g-cabin-timing.json exposure=-0.19 ;;
  deck) script=scripts/temporal-upscale-timing.json exposure=-0.04 ;;
esac
probe=0 log=0 flight=()
[ "$view" = probe ] && probe=1
# stats: the counts of the borrowing in the log, which needs one frame in flight.
[ "$view" = stats ] && log=1 flight=(--in-flight 1)
mkdir -p "$out"
for take in "$@"; do
  mode=${take%%:*} seed=${take##*:}
  name=$scene-$view-m$mode-s$seed
  [ -s "$out/$name.mkv" ] && continue
  TERTIUS_PROBE_VIEW=$probe TERTIUS_PROBE_BORROW=$mode TERTIUS_NOISE_SEED=$seed TERTIUS_PROBE_BORROW_LOG=$log \
    dotnet $demo --script $script --headless --out "$out/tmp-$name" --exposure $exposure --video "$out/$name.mkv" \
    --fps 60 "${flight[@]}" > "$out/$name.log" 2>&1
  echo "$name exit $?"
  rm -rf "$out/tmp-$name"
done
