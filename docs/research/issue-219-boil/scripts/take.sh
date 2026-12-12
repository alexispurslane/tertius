#!/usr/bin/env bash
# Research code (#219). take.sh <out folder> [VAR=value ...]: the 1200-frame orbit ceiling take of #243
# (docs/research/issue-243/scripts/rect-lamps-long.json) at the fixed exposure EXPOSURE (default -2.389354; set it empty
# for the auto exposure), then its 7-window boil (boil_windows.py) and the crop's mean gray level. Run it in the dev shell
# at the root of the tree, after `dotnet build src/Tertius.Demo -c Release`. The VAR=value pairs go to the demo, such as
# TERTIUS_SUN=off or TERTIUS_PROBE_CACHE_FREEZE=100.
set -u
out=$1; shift
rm -rf "$out"; mkdir -p "$out"
demo=src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo.dll
exposure=${EXPOSURE--2.389354}
env "$@" bash tools/gpu-lock.sh --shared "$out/lock.log" dotnet $demo --script docs/research/issue-243/scripts/rect-lamps-long.json \
  --headless --out "$out/frames" ${exposure:+--exposure $exposure} --video "$out/long.mkv" --fps 60 > "$out/demo.log" 2>&1
echo "take exit $?" > "$out/result.txt"
cp "$out/frames/exposure.json" "$out/" 2>/dev/null
rm -rf "$out/frames"
python3 docs/research/issue-243/scripts/boil_windows.py "$out/long.mkv" 1200:300:360:0 >> "$out/result.txt" 2>&1
python3 docs/research/issue-242/scripts/boil.py "$out/long.mkv" 1200:300:360:0 2>&1 | head -1 \
  | awk '{s=0; for(i=1;i<=NF;i++) s+=$i; printf "mean level %.1f over %d samples\n", s/NF, NF}' >> "$out/result.txt"
cat "$out/result.txt"
