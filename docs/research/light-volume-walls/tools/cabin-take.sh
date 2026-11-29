#!/usr/bin/env bash
# Research take of #47: the 1:41 film with the volume dumped at film frame 60. Usage: take.sh <name>
set -eu
root=$(pwd)
out=captures/issue47/cabin/$1
mkdir -p "$out"
export TERTIUS_CONTENT_ROOT="$root/content"
TERTIUS_DEBUG_VOLUME_FRAME=60 TERTIUS_DEBUG_VOLUME_DUMP="$root/$out/f60" src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo \
  --script captures/issue47/cabin/cockpit61.json --headless --out "$out" --exposure 6.0043726 > "$out/render.log" 2>&1
echo "done $1"
