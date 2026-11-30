#!/usr/bin/env bash
# RESEARCH tool code of #74, never for merge: one timed run of a tree's Release demo, the one command line of the timing
# job (job74.sh) and of its check on the Mac. The same options as #73's run73.sh: headless at 1920 x 1080, without a
# video, with step timestamps and main's settled exposure on the deck (-0.04481906 stops). The research switches come
# from the environment. TERTIUS_CONTENT_ROOT names the content. The log goes to <out folder>.log.
#   bash run74.sh <tree folder> <script> <out folder>
set -euo pipefail
cd "$1"
src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo --script "$2" --headless --out "$3" --video none --size 1920x1080 \
    --step-timestamps on --exposure -0.04481906 > "$3.log" 2>&1
