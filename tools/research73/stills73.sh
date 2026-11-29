#!/usr/bin/env bash
# RESEARCH tool code of #73, never for merge: the stills and the corridor walk of the candidates on a GPU worker, run in
# the job's work folder, where the tree `hook` is research/issue-73-dump (this tree).
#   bash hook/tools/research73/stills73.sh <transfer code> <video tree> <tree>...
# The first tree is main. It receives the cooked models as ab73.sh does and builds every tree side by side.
# The takes are takes73.sh:
# 1. Stills of a frozen world, 60 captures with no tick at 1280 x 720: the corridor at the walk's frame 127 (worker tick
#    1257), the cockpit camera at that tick, and the timing deck (tick 399). Main runs each scene first with the exposure
#    that follows the view; the last capture's stops (its exposure.json) is the settled exposure, which every tree then
#    holds. The last capture of each tree goes back as a JPEG, with the region means of its PNG (means73.py).
# 2. The corridor walk (walk.json, 180 frames from tick 1132) of main and of <video tree> at the corridor's settled
#    exposure: the region means of every frame, and one side-by-side video, main on the left.
set -euo pipefail
work=$PWD
out=$work/out
mkdir -p "$out"
code=$1 video=$2
shift 2
trees=("$@")
tools=$work/hook/tools/research73
stamp() { echo "STAMP $1 $(date +%s)" | tee -a "$out/stamps.txt"; }
stamp start
nvidia-smi --query-gpu=name,driver_version --format=csv > "$out/hardware.txt" 2>&1 || true
runpodctl="$(nix build --no-link --print-out-paths \
    'github:NixOS/nixpkgs/d5cc6833999746cffdfe0598f7bc801a57b887a9#runpodctl' 2> "$out/runpodctl.log")/bin/runpodctl"
mkdir -p "$work/x"
(cd "$work/x" && timeout 300 "$runpodctl" receive "$code") > "$out/receive.log" 2>&1 || {
    tail -20 "$out/receive.log" >&2
    exit 3
}
stamp received
export TERTIUS_CONTENT_ROOT=$work/content
assets=$TERTIUS_CONTENT_ROOT/tertius.demo/bin/assets
mkdir -p "$assets"
tar -xzf "$work/x/blue-danube.tgz" -C "$assets"
shuttle=$(sha256sum "$assets/blue-danube/lunar-shuttle/lunarshuttle.model/model.glb" | cut -c1-64)
echo "shuttle sha256: $shuttle" | tee "$out/shuttle.txt"
[ "$shuttle" = 5fa69fb0be669664d2f0986700c027d176c7bde524ae643df9d3c2a7122331d5 ] || {
    echo "the shuttle is not the fixed one" >&2
    exit 5
}
pids=()
for tree in "${trees[@]}"; do
    (cd "$work/$tree" && dotnet build src/Tertius.Demo -c Release -nologo -v:q > "$out/build-$tree.log" 2>&1) &
    pids+=($!)
done
for pid in "${pids[@]}"; do wait "$pid" || { tail -n 20 "$out"/build-*.log >&2; exit 4; }; done
stamp built
bash "$tools/takes73.sh" "$work" "$out" "$video" "${trees[@]}"
# The takes read TAKES73_SCENES and TAKES73_WALK_STOPS from the job's command line.
stamp end
ls -la "$out"
