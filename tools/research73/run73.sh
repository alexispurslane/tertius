#!/usr/bin/env bash
# RESEARCH tool code of #73, never for merge: one timed run of a tree's Release demo, the one command line of the timing
# A/B (ab73.sh) and of its check on the Mac.
#   bash run73.sh <tree folder> <script> <out folder>
# The run is headless at 1920 x 1080, without a video, with step timestamps and main's settled exposure on the deck
# (-0.04481906 stops). TERTIUS_CONTENT_ROOT, when set, names the content. The log goes to <out folder>.log.
set -euo pipefail
cd "$1"
src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo --script "$2" --headless --out "$3" --video none --size 1920x1080 \
    --step-timestamps on --exposure -0.04481906 > "$3.log" 2>&1
