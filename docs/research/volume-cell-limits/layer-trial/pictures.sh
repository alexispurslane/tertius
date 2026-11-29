#!/usr/bin/env bash
# Step (c) of #47's layer-rule trial: the wall-wash and closed-box pictures of the trial's VolumeWallPictures
# (uncommitted copy), with the layer rule. Main's pictures of the fallback trial serve again (main's renderer is
# unchanged since 4163e5a3b). Run it in the worktree's root, in the dev shell.
set -u
root=$(pwd); out=$root/captures/issue47/layer/pictures; T=tests/Tertius.Rendering.Tests
[ -z "$(git status --short src tests)" ] || { echo "src or tests is not clean" >&2; exit 1; }
mkdir -p "$out"
/bin/cp -f captures/issue47/trial/VolumeWallPictures.trial.cs $T/VolumeWallPictures.cs
D=src/Tertius.Rendering/Shaders
{ echo "tree: $root"; echo "commit: $(git rev-parse --short HEAD)"; echo "volume shaders: layer ($(cat $D/volume.glsl $D/volume_filter.comp $D/volume_source.comp $D/volume_sweep.comp | shasum -a 256 | cut -c1-12))"; uptime; } > "$out/run-layer.txt"
if dotnet build $T -c Release -p:EnforceCodeStyleInBuild=false > "$out/build-layer.log" 2>&1; then
  TERTIUS_WALL_PICTURES=$out TERTIUS_PICTURE_LABEL=layer bash tools/gpu-lock.sh "$out/lock-layer.log" dotnet test --project $T -c Release --no-build -- --filter-class '*VolumeWallPictures' > /dev/null 2>&1
  grep -E 'failed:|succeeded:|skipped:' "$out/lock-layer.log"
else
  echo "build failed" >&2; tail -20 "$out/build-layer.log" >&2
fi
/bin/rm -f $T/VolumeWallPictures.cs
git status --short src tests
