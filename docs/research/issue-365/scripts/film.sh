#!/usr/bin/env bash
# film.sh <tree> <name> [demo options...]: films rise.json with the tree's published demo into $S/<name>.mkv
set -u
S=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-a84bb2d5-0bce555f40413e3d/df4fef2b-3fef-4bf8-a8a2-9882c12eff10/scratchpad/i365
export TERTIUS_CONTENT_ROOT=/home/alexis/Development/tertius/content
tree=$1; name=$2; shift 2
rm -rf "$S/out-$name" "$S/$name.mkv"
cd "$tree" && src/Tertius.Demo/bin/publish/Tertius.Demo --script "$S/rise-script.json" --headless --out "$S/out-$name" \
  --size 1280x720 --video "$S/$name.mkv" "$@" > "$S/film-$name.log" 2>&1
echo "$name exit $?"
