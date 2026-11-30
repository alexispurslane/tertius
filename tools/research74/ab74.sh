#!/usr/bin/env bash
# RESEARCH tool code of #74, never for merge: the Linux A/B of the near map's share (pull request #85) on a GPU worker, run
# in the job's work folder. The tree `main` is main 22fc1729c, and the tree `h` is research/issue-74-ab: the head of #85
# with these tools on top, which no build reads.
#   bash h/tools/research74/ab74.sh <transfer code> <deck rounds> <corridor rounds> <full|short>
# 1. It receives the cooked Blue Danube models from the Mac (runpodctl, the code of one send) and stops unless the
#    shuttle is the fixed one (sha256 5fa69fb0be66...).
# 2. It builds the Release demo of both trees, side by side.
# 3. It warms the card with one deck run of main, then times main and the head <deck rounds> times on the deck and then
#    <corridor rounds> times in the corridor, the order reversed in every second round. Each run writes
#    out/<variant>/<scene>-<round>/gpu-timings.json. "short" takes the scripts of a few frames, for the Mac check.
set -euo pipefail
work=$PWD
out=$work/out
mkdir -p "$out"
code=$1 deck_rounds=$2 corridor_rounds=$3 length=$4
variants=(main head)
tools=$work/h/tools/research74
suffix=timing
[ "$length" = short ] && suffix=short
stamp() { echo "STAMP $1 $(date +%s)" | tee -a "$out/stamps.txt"; }
tree_of() { [ "$1" = main ] && echo main || echo h; }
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
stamp checked
pids=()
for tree in main h; do
    (cd "$work/$tree" && dotnet build src/Tertius.Demo -c Release -nologo -v:q --disable-build-servers \
        > "$out/build-$tree.log" 2>&1) &
    pids+=($!)
done
for pid in "${pids[@]}"; do wait "$pid" || { tail -n 20 "$out"/build-*.log >&2; exit 4; }; done
stamp built
nvidia-smi --query-gpu=timestamp,clocks.sm,clocks.mem,temperature.gpu,power.draw --format=csv -lms 500 \
    > "$out/clocks.csv" 2>&1 &
clocks=$!
trap 'kill "$clocks" 2> /dev/null || true' EXIT
# run <variant> <scene> <out folder>
run() {
    bash "$tools/run74.sh" "$work/$(tree_of "$1")" "$tools/$2-$suffix.json" "$3"
}
mkdir -p "$out/warm"
run main deck "$out/warm/run" || { tail -20 "$out/warm/run.log" >&2; exit 6; }
stamp warm
for scene in deck corridor; do
    rounds=$deck_rounds
    [ "$scene" = corridor ] && rounds=$corridor_rounds
    for ((round = 1; round <= rounds; round++)); do
        order=("${variants[@]}")
        if ((round % 2 == 0)); then
            order=()
            for ((i = ${#variants[@]} - 1; i >= 0; i--)); do order+=("${variants[i]}"); done
        fi
        for v in "${order[@]}"; do
            mkdir -p "$out/$v"
            run "$v" "$scene" "$out/$v/$scene-$round" || { tail -20 "$out/$v/$scene-$round.log" >&2; exit 7; }
            stamp "$v-$scene-$round"
        done
    done
done
kill "$clocks" 2> /dev/null || true
rm -rf "$out/warm/run"
find "$out" -name '*.png' -delete
stamp end
