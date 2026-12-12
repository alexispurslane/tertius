#!/usr/bin/env bash
# Research code (#219). air.sh <out folder> [VAR=value ...]: #243's airlock take (airlock-close.json) at -7.953238 and
# its fall (fall.py): the frames after the close order until the chamber stays under 2% of its open level. It measures
# the lag of a longer history. Run it as take.sh.
set -u
out=$1; shift
rm -rf "$out"; mkdir -p "$out"
env "$@" bash tools/gpu-lock.sh --shared "$out/lock.log" dotnet src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo.dll \
  --script docs/research/issue-243/scripts/airlock-close.json --headless --out "$out/frames" --exposure -7.953238 \
  --video "$out/air.mkv" --fps 60 > "$out/demo.log" 2>&1
rm -rf "$out/frames"
python3 docs/research/issue-243/scripts/fall.py "$out/air.mkv" | tee "$out/result.txt"
