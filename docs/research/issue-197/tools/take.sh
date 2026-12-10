#!/usr/bin/env bash
# Tool code (#189): one headless take of a still script under the shared GPU lock, in the dev shell.
#   take.sh <tree> <script.json> <outdir> [VAR=value ...] [--demo-option value ...]
# MEAN=1 also keeps the mean of the captures as <outdir>.mean.png.
# Keeps the last capture as <outdir>.png and exposure.json; writes <outdir>.exit with the exit code.
here=$(cd "$(dirname "$0")" && pwd); tree=$1; script=$2; out=$3; shift 3
mkdir -p "$out"
env_args=(); demo_args=""
while [ $# -gt 0 ]; do
  case "$1" in
    --*) demo_args="$demo_args $1 $2"; shift 2 ;;
    *) env_args+=("$1"); shift ;;
  esac
done
cd "$tree"
bash tools/gpu-lock.sh --shared "$out.lock.log" env "${env_args[@]}" nix develop --command bash -c "dotnet src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo.dll --script '$script' --headless --out '$out' $demo_args" > "$out.log" 2>&1
code=$?
if [ -n "$MEAN" ] && [ $code = 0 ]; then nix develop --command python3 $here/mean.py "$out" "$out.mean.png" > "$out.mean.txt" 2>&1; fi
last=$(ls "$out"/*.png 2>/dev/null | sort | tail -1)
if [ -n "$last" ]; then
  mv "$last" "$out.png"
  find "$out" -name '*.png' -delete
fi
echo $code > "$out.exit"
