#!/usr/bin/env bash
# Tool code (tools/README.md, "Interleaved GPU A/B timing"): local interleaved A/B runs of the Release demo.
#
#   nix develop --command bash tools/ab-timing/ab_run.sh <out-dir> <script> <runs> <tree>...
#
# Each <tree> is either <name>=<path> or <path> (using the folder's basename as <name>). The script publishes the demo
# of each tree once with ReadyToRun (tools/demo-publish.sh) before taking the GPU lock, so that no first-time code path
# of a run waits for the JIT. Then it holds the exclusive GPU lock through tools/gpu-lock.sh,
# warms up the GPU with one discarded run of the first tree, and runs each tree <runs> times on its own copy of
# <script>. Even rounds reverse the tree order (A B, B A, A B, ...) so clock or thermal drift falls on all sides alike.
#
# Output under <out-dir>/out/:
#   <name>/run-<round>/gpu-timings.json  GPU timings of each run (read by tools/ab-timing/ab_report.py)
#   <name>/run-<round>.log               demo stdout and stderr for each run
#   warm-up.log                          stdout and stderr of the discarded warm-up run
#   clocks.csv                           GPU clocks, temperatures, power and load sampled every 500 ms (AMD sysfs or nvidia-smi)
#   loads.csv                            the CPU threads and the 1-minute load average before and after each run (#82)
#   trees.txt                            name, absolute path and git commit of each timed tree
#   publish-<name>.log                   the output of each tree's publish
#
# Environment options:
#   DEMO_ARGS      replaces the demo options after --headless and --out (default: '--size 1920x1080 --video none')
#   AB_AMD_CARD    explicit AMD DRM device folder (for example /sys/class/drm/card1/device)
#   AB_DRM_ROOT    the folder of the DRM cards that the AMD card search reads (default /sys/class/drm), for the tests
#   AB_CLOCK_INTERVAL  the seconds between two AMD clock samples (default 0.5), for the tests
#   AB_SKIP_BUILD  set to 1 to skip the publish and run each tree's last published demo
#   AB_NO_LOCK     set to 1 to skip tools/gpu-lock.sh (also skipped when TERTIUS_GPU_LOCK_HELD is set)
#   AB_NO_CLOCKS   set to 1 to skip clocks.csv sampling
#   AB_LOADAVG     the file that the 1-minute load average is read from (default /proc/loadavg), for the tests
set -euo pipefail

usage="usage: tools/ab-timing/ab_run.sh <out-dir> <script> <runs> <tree>..."

locked=0
if [[ "${1-}" == "--locked" ]]; then
    locked=1
    shift
fi

if [[ $# -lt 4 ]]; then
    echo "$usage" >&2
    exit 2
fi

out_dir=$(realpath -m "$1")
script=$2
runs=$3
shift 3
raw_trees=("$@")

if [[ ! "$runs" =~ ^[1-9][0-9]*$ ]]; then
    echo "ab_run: runs must be a positive integer, not '$runs'" >&2
    exit 2
fi

names=()
paths=()
declare -A seen_names=()
for spec in "${raw_trees[@]}"; do
    if [[ "$spec" == *=* ]]; then
        name=${spec%%=*}
        raw_path=${spec#*=}
    else
        raw_path=$spec
        name=$(basename "$raw_path")
    fi
    # A comma would split the tree's row of loads.csv.
    if [[ -z "$name" || "$name" == */* || "$name" == *,* ]]; then
        echo "ab_run: invalid tree name '$name' in '$spec'" >&2
        exit 2
    fi
    if [[ -n "${seen_names[$name]+x}" ]]; then
        echo "ab_run: duplicate tree name '$name'" >&2
        exit 2
    fi
    if [[ ! -d "$raw_path" ]]; then
        echo "ab_run: tree folder does not exist: $raw_path" >&2
        exit 2
    fi
    seen_names[$name]=1
    names+=("$name")
    paths+=("$(realpath "$raw_path")")
done

demo_args=${DEMO_ARGS:---size 1920x1080 --video none}
script_dir=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
tools_dir=$(cd "$script_dir/.." && pwd)
source "$tools_dir/demo-publish.sh"

mkdir -p "$out_dir/out"

if [[ "$locked" -eq 0 ]]; then
    : > "$out_dir/out/trees.txt"
    for ((i = 0; i < ${#names[@]}; i++)); do
        name=${names[i]}
        path=${paths[i]}
        commit=$(git -C "$path" rev-parse HEAD 2> /dev/null || echo "unknown")
        echo "$name $path $commit" >> "$out_dir/out/trees.txt"
        if [[ "${AB_SKIP_BUILD:-0}" != "1" ]]; then
            echo "publishing $name ($path @ ${commit:0:9})"
            publish_log="$out_dir/out/publish-$name.log"
            (cd "$path" && publish_demo "$publish_log") || { tail -20 "$publish_log" >&2; exit 1; }
        fi
    done

    if [[ -z "${TERTIUS_GPU_LOCK_HELD:-}" && "${AB_NO_LOCK:-0}" != "1" ]]; then
        lock_log="$out_dir/out/gpu-lock.log"
        if ! bash "$tools_dir/gpu-lock.sh" "$lock_log" bash "${BASH_SOURCE[0]}" --locked "$out_dir" "$script" "$runs" "${raw_trees[@]}"; then
            tail -30 "$lock_log" >&2
            exit 1
        fi
        grep -E '^(clocks:|warming up|[^ ]+ run [0-9]+:)' "$lock_log" || true
        exit 0
    fi
fi

# The first of the paths that exists. A glob that matches nothing stays as its pattern, which does not exist. The dev
# shell's bash is the non-interactive build, which has no compgen (#274).
first_existing() {
    local path
    for path in "$@"; do
        if [[ -e "$path" ]]; then
            echo "$path"
            return 0
        fi
    done
    return 1
}

# The AMD card with the most VRAM among those with a shader clock sensor: the discrete GPU that the demo renders on.
# AB_AMD_CARD names the card in place of the search, if it has the sensor.
find_amd_card() {
    if [[ -n "${AB_AMD_CARD:-}" ]]; then
        if first_existing "$AB_AMD_CARD"/hwmon/hwmon*/freq1_input > /dev/null; then
            echo "$AB_AMD_CARD"
            return 0
        fi
        echo "ab_run: AB_AMD_CARD $AB_AMD_CARD has no clock sensor, so the script searches for a card" >&2
    fi
    local best="" best_vram=-1 card vendor vram
    for card in "${AB_DRM_ROOT:-/sys/class/drm}"/card[0-9]*/device; do
        [[ -r "$card/vendor" ]] || continue
        vendor=$(cat "$card/vendor" 2> /dev/null || true)
        [[ "$vendor" == "0x1002" ]] || continue
        first_existing "$card"/hwmon/hwmon*/freq1_input > /dev/null || continue
        vram=$(cat "$card/mem_info_vram_total" 2> /dev/null || echo 0)
        if [[ "$vram" =~ ^[0-9]+$ ]] && (( vram > best_vram )); then
            best=$card
            best_vram=$vram
        fi
    done
    [[ -n "$best" ]] && echo "$best"
}

# One line of clocks.csv from the hwmon folder $1 of the AMD card $2, with the phase that the file $3 names.
sample_amd_clocks() {
    local hwmon=$1 card=$2 phase_file=$3 ts phase sclk mclk edge junc pwr busy
    ts=$(date -u +%Y-%m-%dT%H:%M:%S.%3NZ)
    phase=$(cat "$phase_file" 2> /dev/null || echo "idle")
    sclk=$(awk '{printf "%.1f", $1/1e6}' "$hwmon/freq1_input" 2> /dev/null || echo "")
    mclk=$(awk '{printf "%.1f", $1/1e6}' "$hwmon/freq2_input" 2> /dev/null || echo "")
    edge=$(awk '{printf "%.1f", $1/1000}' "$hwmon/temp1_input" 2> /dev/null || echo "")
    junc=$(awk '{printf "%.1f", $1/1000}' "$hwmon/temp2_input" 2> /dev/null || echo "")
    pwr=$(awk '{printf "%.1f", $1/1e6}' "$hwmon/power1_average" 2> /dev/null || echo "")
    busy=$(cat "$card/gpu_busy_percent" 2> /dev/null || echo "")
    echo "$ts,$phase,$sclk,$mclk,$edge,$junc,$pwr,$busy"
}

start_clock_logger() {
    local csv="$out_dir/out/clocks.csv"
    local phase_file="$out_dir/out/.phase"
    if [[ "${AB_NO_CLOCKS:-0}" == "1" ]]; then
        echo "# clocks disabled by AB_NO_CLOCKS=1" > "$csv"
        return 0
    fi
    local amd_card
    amd_card=$(find_amd_card || true)
    if [[ -n "$amd_card" ]]; then
        local hwmon
        hwmon=$(first_existing "$amd_card"/hwmon/hwmon*/freq1_input)
        hwmon=${hwmon%/freq1_input}
        local interval=${AB_CLOCK_INTERVAL:-0.5}
        echo "clocks: $amd_card every $interval s into $csv"
        # The first sample is written before the run starts, so that even a short run has one.
        {
            echo "timestamp,phase,sclk_mhz,mclk_mhz,edge_c,junction_c,power_w,busy_pct"
            sample_amd_clocks "$hwmon" "$amd_card" "$phase_file"
        } > "$csv" 2>&1
        (
            while sleep "$interval"; do
                sample_amd_clocks "$hwmon" "$amd_card" "$phase_file"
            done
        ) >> "$csv" 2>&1 &
        clock_pid=$!
        return 0
    fi
    if command -v nvidia-smi > /dev/null 2>&1; then
        nvidia-smi --query-gpu=timestamp,clocks.sm,clocks.mem,temperature.gpu,power.draw --format=csv -lms 500 \
            > "$csv" 2>&1 &
        clock_pid=$!
        return 0
    fi
    echo "# no supported GPU telemetry sensor found" > "$csv"
}

clock_pid=""
cleanup() {
    if [[ -n "$clock_pid" ]]; then
        kill "$clock_pid" 2> /dev/null || true
        wait "$clock_pid" 2> /dev/null || true
    fi
    rm -f "$out_dir/out/.phase"
}
trap cleanup EXIT

start_clock_logger

# The 1-minute load average: on aleph, a load above 2 per CPU thread made every run slow (#82, ab_report.py).
load_now() {
    awk '{print $1}' "${AB_LOADAVG:-/proc/loadavg}"
}
threads=$(nproc)
echo "tree,run,threads,start_load,end_load" > "$out_dir/out/loads.csv"

echo "warming up with ${names[0]}"
echo "warm-up" > "$out_dir/out/.phase"
# shellcheck disable=SC2086 # DEMO_ARGS holds several options.
(cd "${paths[0]}" && "$demo_binary" --script "$script" --headless \
    --out "$out_dir/out/warm-up" $demo_args) > "$out_dir/out/warm-up.log" 2>&1 || {
    tail -20 "$out_dir/out/warm-up.log" >&2
    exit 1
}
rm -rf "$out_dir/out/warm-up"

for ((round = 1; round <= runs; round++)); do
    order=()
    if (( round % 2 == 1 )); then
        for ((i = 0; i < ${#names[@]}; i++)); do order+=("$i"); done
    else
        for ((i = ${#names[@]} - 1; i >= 0; i--)); do order+=("$i"); done
    fi
    for idx in "${order[@]}"; do
        name=${names[idx]}
        path=${paths[idx]}
        mkdir -p "$out_dir/out/$name"
        log="$out_dir/out/$name/run-$round.log"
        echo "${name}-run-${round}" > "$out_dir/out/.phase"
        start_load=$(load_now)
        # shellcheck disable=SC2086 # DEMO_ARGS holds several options.
        if ! (cd "$path" && "$demo_binary" --script "$script" --headless \
            --out "$out_dir/out/$name/run-$round" $demo_args) > "$log" 2>&1; then
            echo "run $round of $name failed:" >&2
            tail -20 "$log" >&2
            exit 1
        fi
        end_load=$(load_now)
        echo "$name,$round,$threads,$start_load,$end_load" >> "$out_dir/out/loads.csv"
        span=$(grep -h 'GPU frame span' "$log" || echo 'no frame span')
        echo "$name run $round: $span, load $start_load to $end_load"
    done
done
