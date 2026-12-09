#!/usr/bin/env bash
# Interleaved A/B timing of main (fd5e8dc11) against the prototype (option a + variant D), one script at a time.
cd ${PROTO:?the prototype tree}
for sc in temporal-upscale-timing ter-kh4g-cabin-timing ter-kh4g-crowd-timing; do
  env AB_SKIP_BUILD=1 TERTIUS_FAR_BORDER=1 TERTIUS_FAR_DROP_MAP=1 TERTIUS_GRAY_SHARE=1 TERTIUS_FAR_STORE=split TERTIUS_FAR_NO_FADE=1 nix develop --command bash tools/ab-timing/ab_run.sh ${S:?the work folder}/ab/$sc scripts/$sc.json 5 main=${MAIN:?the main tree} proto=${PROTO:?the prototype tree} > ${S:?the work folder}/ab/$sc.log 2>&1
  echo $? > ${S:?the work folder}/ab/$sc.exit
done
