#!/usr/bin/env bash
# film.sh <work folder> <list>: films each line "<tag> <turn|control> [NAME=VALUE...]" of the list into
# <work folder>/films/<tag>.mkv: the orbit cabin's turn at frame 1140, or its control, of issue #327, at 1280 x 720,
# 60 frames per second and an exposure of -3.64 stops, with the line's variables set. The demo is the Release build of
# this tree, or the build in the folder that the file <list>.demo names: a copy of a build, so that a later build does
# not change a list that waits for the GPU. Run it from the tree's root, inside the dev shell, under one shared hold of
# the GPU lock:
#   TERTIUS_GPU_SHARED_CAP=16 bash tools/gpu-lock.sh --shared <log> bash docs/research/issue-377/scripts/film.sh <work> <list>
set -u
work=$1; list=$2
demo=src/Tertius.Demo/bin/Release/net11.0
[ -f "$list.demo" ] && demo=$(cat "$list.demo")
mkdir -p "$work/films"
while read -r tag kind envs; do
  [ -z "$tag" ] && continue
  out="$work/films/out-$tag"; rm -rf "${out:?}"
  start=$(date +%s)
  # shellcheck disable=SC2086
  env $envs nice -n 10 dotnet "$demo/Tertius.Demo.dll" --headless --out "$out" --video "$work/films/$tag.mkv" --fps 60 \
    --exposure -3.64 --script "docs/research/issue-327/scripts/$kind-1140.json" > "$work/films/demo-$tag.log" 2>&1
  echo "$tag exit $? seconds $(( $(date +%s) - start ))"
  rm -rf "${out:?}"
done < "$list"
