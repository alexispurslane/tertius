#!/usr/bin/env bash
# Research code (#254). knockout.sh <out folder>: the deck's frame with one feature turned off at a time, 3 timed runs
# each through tools/ab-timing/ab_run.sh, which holds the exclusive GPU lock. Run it in the dev shell at the root of the
# tree after one publish of the demo (bash tools/demo-publish.sh), because each call reuses that publish (AB_SKIP_BUILD).
# shares.py <out folder>/<name> gives each variant's share table.
set -u
out=$1
base='--size 1920x1080 --video none --step-timestamps on --exposure -0.04'
run() {
    name=$1; args=$2; shift 2
    rm -rf "$out/$name"
    env "$@" AB_SKIP_BUILD=1 DEMO_ARGS="$base $args" bash tools/ab-timing/ab_run.sh "$out/$name" \
        scripts/temporal-upscale-timing.json 3 "$name=." > "$out/$name.log" 2>&1
    echo "$name exit $?"
}
mkdir -p "$out"
run main ''
run noLocal '--local-shadows off'
run hitsUnlit '' TERTIUS_PROBE_VIEW=3
run noCache '' TERTIUS_PROBE_CACHE=0
run noContact '--contact-occlusion off'
run noBloom '--bloom off'
run main2 ''
