#!/usr/bin/env bash
# RESEARCH tool code of #73, never for merge: the research hook's volume dump on the deck (deck-dump.json: the timing
# deck's 399 ticks, then one capture and its dump), for the counts of estimates there.
#   bash dump73-deck.sh <hook tree folder> <out folder>
set -euo pipefail
cd "$1"
mkdir -p "$2"
TERTIUS_DEBUG_VOLUME_FRAMES=1 TERTIUS_DEBUG_VOLUME_DUMP=$2/v src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo \
    --script tools/research73/deck-dump.json --headless --out "$2/run" --size 1920x1080 --exposure -0.04481906 \
    > "$2.log" 2>&1
