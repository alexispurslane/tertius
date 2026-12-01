#!/usr/bin/env bash
# RESEARCH tool code of #73, never for merge: fork 1's timing A/B on a GPU worker, run in the job's work folder. The
# tree `hook` is research/issue-73-dump (this tree), and the other trees are the ones to time, main first and the head
# last.
#   bash hook/tools/research73/ab73b.sh <transfer code> <rounds> <dense script> <tree>...
# 1. It receives the cooked Blue Danube models (as job.sh does) and stops unless the shuttle is the fixed one.
# 2. It builds every tree's Release demo, the trees side by side.
# 3. It warms the card with one run of the first tree, then times each tree <rounds> times on the deck (deck-timing.json)
#    with run73.sh, the order of the trees reversed in every second round. Each run writes
#    out/<tree>/run-<round>/gpu-timings.json.
# 4. Then it times the first and the last tree <rounds> times on <dense script> (a path in the hook tree), in the same
#    alternating order, into out/dense-<tree>/run-<round>/. A <dense script> of "none" leaves this step out.
set -euo pipefail
work=$PWD
out=$work/out
mkdir -p "$out"
code=$1 rounds=$2 dense=$work/hook/$3 dense_rounds=$2
[ "$3" != none ] || dense_rounds=0
# AB73_DECK (the Mac check only): a shorter deck script than deck-timing.json.
shift 3
trees=("$@")
tools=$work/hook/tools/research73
stamp() { echo "STAMP $1 $(date +%s)" | tee -a "$out/stamps.txt"; }
stamp start
nvidia-smi --query-gpu=name,driver_version --format=csv > "$out/hardware.txt" 2>&1 || true
[ -n "${AB73_RECEIVED:-}" ] || runpodctl="$(nix build --no-link --print-out-paths \
    'github:NixOS/nixpkgs/d5cc6833999746cffdfe0598f7bc801a57b887a9#runpodctl' 2> "$out/runpodctl.log")/bin/runpodctl"
mkdir -p "$work/x"
# AB73_RECEIVED=1 (the Mac check only): the archive already lies in x/, so nothing is received.
[ -n "${AB73_RECEIVED:-}" ] || (cd "$work/x" && timeout 300 "$runpodctl" receive "$code") > "$out/receive.log" 2>&1 || {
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
    (cd "$work/$tree" && dotnet build src/Tertius.Demo -c Release -nologo -v:q --disable-build-servers > "$out/build-$tree.log" 2>&1) &
    pids+=($!)
done
for pid in "${pids[@]}"; do wait "$pid" || { tail -n 20 "$out"/build-*.log >&2; exit 4; }; done
stamp built
nvidia-smi --query-gpu=timestamp,clocks.sm,clocks.mem,temperature.gpu,power.draw --format=csv -lms 500 \
    > "$out/clocks.csv" 2>&1 &
clocks=$!
trap 'kill "$clocks" 2> /dev/null || true' EXIT
mkdir -p "$out/warm"
bash "$tools/run73.sh" "$work/${trees[0]}" "${AB73_DECK:-$tools/deck-timing.json}" "$out/warm/run" ||
    { tail -20 "$out/warm/run.log" >&2; exit 6; }
stamp warm
for ((round = 1; round <= rounds; round++)); do
    order=("${trees[@]}")
    if ((round % 2 == 0)); then
        order=()
        for ((i = ${#trees[@]} - 1; i >= 0; i--)); do order+=("${trees[i]}"); done
    fi
    for tree in "${order[@]}"; do
        mkdir -p "$out/$tree"
        bash "$tools/run73.sh" "$work/$tree" "${AB73_DECK:-$tools/deck-timing.json}" "$out/$tree/run-$round" ||
            { tail -20 "$out/$tree/run-$round.log" >&2; exit 7; }
        stamp "$tree-$round"
    done
done
pair=("${trees[0]}" "${trees[${#trees[@]} - 1]}")
for ((round = 1; round <= dense_rounds; round++)); do
    order=("${pair[@]}")
    ((round % 2 == 0)) && order=("${pair[1]}" "${pair[0]}")
    for tree in "${order[@]}"; do
        mkdir -p "$out/dense-$tree"
        bash "$tools/run73.sh" "$work/$tree" "$dense" "$out/dense-$tree/run-$round" ||
            { tail -20 "$out/dense-$tree/run-$round.log" >&2; exit 8; }
        stamp "dense-$tree-$round"
    done
done
kill "$clocks" 2> /dev/null || true
rm -rf "$out/warm"/run
find "$out" -name '*.png' -delete
# RESEARCH of #104: the device's sample limits and features for the capture's 4 samples. It runs after the timing, whose
# files are all written above, and nothing in it can change the job's exit code: the group is the left side of `||`, so
# `set -e` does not apply inside it, and every failure becomes a line of hardware.txt.
{
    if command -v vulkaninfo > /dev/null 2>&1; then
        timeout 60 vulkaninfo 2> /dev/null |
            grep -E -A6 "deviceName|framebufferColorSampleCounts|framebufferNoAttachmentsSampleCounts|standardSampleLocations|sampleRateShading" ||
            echo "vulkaninfo gave no sample limits"
    else
        echo "vulkaninfo not found"
    fi
} >> "$out/hardware.txt" 2>&1 || true
stamp end
