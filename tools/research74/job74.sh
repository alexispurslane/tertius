#!/usr/bin/env bash
# RESEARCH tool code of #74, never for merge: the timing job of the near map's diffuse capture on a GPU worker, run in the
# job's work folder. The tree `main` is main, and the tree `k` is research/issue-74-k (this tree), whose variants are
# switches in the environment.
#   bash k/tools/research74/job74.sh <transfer code> <deck rounds> <corridor rounds> <full|short> [variant...]
# 1. It receives the cooked Blue Danube models from the Mac (runpodctl, the code of one send) and stops unless the
#    shuttle is the fixed one (sha256 5fa69fb0be66...).
# 2. It builds the Release demo of both trees, side by side.
# 3. It warms the card with one deck run of main, then times each variant <deck rounds> times on the deck and then
#    <corridor rounds> times in the corridor, the order of the variants reversed in every second round. Each run writes
#    out/<variant>/<scene>-<round>/gpu-timings.json. "short" takes the scripts of a few frames, for the Mac check.
# The variants, main first (all of them when none is named):
#   main    main
#   k6      the diffuse capture, K = 6, S = 32
#   k6s64   the diffuse capture, K = 6, S = 64
#   full6   no diffuse capture; the near map's full capture draws 6 faces per draw
#   full3   the same at 3 faces per draw
#   full2   the same at 2 faces per draw
#   k3      the diffuse capture, K = 3, S = 32
#   k2      the diffuse capture, K = 2, S = 32
#   k0      research/issue-74-k with every switch off: main's CPU batch time, which main's tree does not print
set -euo pipefail
work=$PWD
out=$work/out
mkdir -p "$out"
code=$1 deck_rounds=$2 corridor_rounds=$3 length=$4
shift 4
variants=("$@")
[ ${#variants[@]} -gt 0 ] || variants=(main k6 k6s64 full6 full3 full2 k0 k3 k2)
tools=$work/k/tools/research74
suffix=timing
[ "$length" = short ] && suffix=short
stamp() { echo "STAMP $1 $(date +%s)" | tee -a "$out/stamps.txt"; }
tree_of() { [ "$1" = main ] && echo main || echo k; }
# DECK_ONLY: the variants that time the deck alone.
deck_only=" k0 "
switches_of() {
    case $1 in
        main | k0) echo "" ;;
        k6) echo "TERTIUS_NEAR_DIFFUSE_K=6" ;;
        k6s64) echo "TERTIUS_NEAR_DIFFUSE_K=6 TERTIUS_NEAR_DIFFUSE_S=64" ;;
        full6) echo "TERTIUS_NEAR_FULL_K=6" ;;
        full3) echo "TERTIUS_NEAR_FULL_K=3" ;;
        full2) echo "TERTIUS_NEAR_FULL_K=2" ;;
        k3) echo "TERTIUS_NEAR_DIFFUSE_K=3" ;;
        k2) echo "TERTIUS_NEAR_DIFFUSE_K=2" ;;
        *) echo "unknown variant $1" >&2; exit 2 ;;
    esac
}
for v in "${variants[@]}"; do switches_of "$v" > /dev/null; done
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
for tree in main k; do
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
    local tree switches
    tree=$(tree_of "$1")
    switches=$(switches_of "$1")
    # shellcheck disable=SC2086 # $switches holds zero to two NAME=VALUE pairs.
    env $switches bash "$tools/run74.sh" "$work/$tree" "$tools/$2-$suffix.json" "$3"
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
            [ "$scene" = corridor ] && [[ "$deck_only" == *" $v "* ]] && continue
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
