#!/usr/bin/env bash
# Interleaved timing of main, #191's branch, the two forms of A and B, from the tree of A with the volume's light.
# OUT is the work folder. MAIN, BASE191, AFULL, AEYE and B are the built trees. AEYE's Research197.cs takes "2" as the
# default of TERTIUS_RESEARCH_P, because ab_run.sh gives every tree the same environment.
for sc in temporal-upscale-timing ter-kh4g-cabin-timing ter-kh4g-crowd-timing; do
  env AB_SKIP_BUILD=1 nix develop --command bash tools/ab-timing/ab_run.sh "${OUT:?}/$sc" scripts/$sc.json 5 main="${MAIN:?}" base191="${BASE191:?}" Afull="${AFULL:?}" Aeye="${AEYE:?}" B="${B:?}" > "$OUT/$sc.log" 2>&1
done
