#!/usr/bin/env bash
# Step (b) of #47's layer-rule trial: every light volume test class and the copied wall scenes, with each numeric
# check forced to print its value (force_values.py), under the GPU lock. Run it in the worktree's root, in the dev
# shell: bash captures/issue47/layer/volume-values.sh <name> main|layer|clear. "clear" is the layer rule with main's
# clear share (WallFacesStayInClear = true).
set -u
root=$(pwd); L=captures/issue47/layer; out=$root/$L/$1; mkdir -p "$out"
D=src/Tertius.Rendering/Shaders; F="$D/volume.glsl $D/volume_filter.comp $D/volume_source.comp $D/volume_sweep.comp"
T=tests/Tertius.Rendering.Tests
[ -z "$(git status --short src tests)" ] || { echo "src or tests is not clean" >&2; exit 1; }
case $2 in
  main) for f in $F; do git show 4163e5a3b:$f > $f; done ;;
  clear) sed -i.bak 's/const bool WallFacesStayInClear = false;/const bool WallFacesStayInClear = true;/' $D/volume_source.comp && /bin/rm -f $D/volume_source.comp.bak
         grep -q 'WallFacesStayInClear = true;' $D/volume_source.comp || { echo "switch not set" >&2; git checkout -q -- $F; exit 1; } ;;
  layer) ;;
  *) echo "main, layer or clear" >&2; exit 2 ;;
esac
python3 -I $L/force_values.py $T > "$out/patch.txt"
/bin/cp -f captures/issue47/trial/VolumeWallWashesOnMain.cs $T/VolumeWallWashesOnMain.cs
{ echo "tree: $root"; echo "commit: $(git rev-parse HEAD)"; echo "state: $2"; echo "volume shaders: $(cat $F | shasum -a 256 | cut -c1-12)"; uptime; } > "$out/run.txt"
if dotnet build $T -c Release -p:EnforceCodeStyleInBuild=false > "$out/build.log" 2>&1; then
  /bin/rm -f "$out/report.txt"
  TERTIUS_VOLUME_REPORT=$out/report.txt bash tools/gpu-lock.sh "$out/lock.log" dotnet test --project $T -c Release --no-build -- \
    --filter-class '*LightVolume*' --filter-class '*VolumeSourceRadianceTests' --filter-class '*VolumeSurfaceReadTests' \
    --filter-class '*VolumeWallWashesOnMain' > /dev/null 2>&1
  grep -E '^(failed|passed|skipped) |failed:|succeeded:|skipped:|total:' "$out/lock.log" > "$out/summary.txt"
else
  echo "build failed" >&2; tail -20 "$out/build.log" >&2
fi
git checkout -q -- $F $T
/bin/rm -f $T/VolumeWallWashesOnMain.cs
git status --short src tests
