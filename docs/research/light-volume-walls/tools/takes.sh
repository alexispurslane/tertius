# Research tool code of #47: one GPU take of the prototype. Run it in the repository root, in the dev shell, only while
# this lead holds the GPU slot.
#   bash docs/research/light-volume-walls/tools/takes.sh tests|pictures|cockpit|deck
set -eu
root=$(pwd)
runs=docs/research/light-volume-walls/runs
tests=tests/Tertius.Rendering.Tests/bin/Checked/net11.0/Tertius.Rendering.Tests
demo=src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo
mkdir -p "$runs"
case $1 in
tests)
  for s in 0 1; do
    TERTIUS_LIGHT_VOLUME_WALLS=$s "$tests" -class Tertius.Rendering.Tests.VolumeWallTests -showLiveOutput > "$runs/walls-$s.log" 2>&1 || true
  done
  TERTIUS_LIGHT_VOLUME_WALLS=1 "$tests" -class Tertius.Rendering.Tests.VolumeSurfaceReadTests -class Tertius.Rendering.Tests.LightVolumeRenderTests \
    -class Tertius.Rendering.Tests.LightVolumeLayoutTests -class Tertius.Rendering.Tests.VolumeSourceRadianceTests > "$runs/known-answer-1.log" 2>&1 || true
  ;;
pictures)
  for s in 0 1; do
    TERTIUS_LIGHT_VOLUME_WALLS=$s TERTIUS_WALL_PICTURES="$root/captures/issue47/pictures" "$tests" -class Tertius.Rendering.Tests.VolumeWallPictures > "$runs/pictures-$s.log" 2>&1 || true
  done
  ;;
cockpit)
  # The 1:41 shot at the fixed exposure of the #20 study, with the unfixed shuttle that this branch's tools built into
  # content/. today: the switch off and the glow restrained; off and on: the glow sent in full.
  export TERTIUS_CONTENT_ROOT="$root/content"
  for c in today off on; do
    out=captures/issue47/cockpit/$c
    [ -f "$out/exposure.json" ] && continue
    mkdir -p "$out"
    case $c in today) e="TERTIUS_LIGHT_VOLUME_WALLS=0";; off) e="TERTIUS_LIGHT_VOLUME_WALLS=0 TERTIUS_VOLUME_GLOW_IN_FULL=1";; on) e="TERTIUS_LIGHT_VOLUME_WALLS=1 TERTIUS_VOLUME_GLOW_IN_FULL=1";; esac
    env $e TERTIUS_DEBUG_VOLUME_COUNTS="$root/$out/counts.txt" "$demo" --script docs/research/light-volume-walls/tools/cockpit.json \
      --headless --out "$out" --exposure 6.0043726 > "$out/render.log" 2>&1
  done
  ;;
nose)
  # The back sides of the nose patches (#47's Expected): switch on, glow in full, the unfixed shuttle. A: the nose as it
  # is. B: the nose patches send their front sides only (#20's N1). C: they send nothing (#20's N0). Run with the films
  # to take as arguments, such as "nose A B".
  export TERTIUS_CONTENT_ROOT="$root/content"
  shift
  for c in "$@"; do
    out=captures/issue47/nose/$c
    [ -f "$out/exposure.json" ] && continue
    mkdir -p "$out"
    case $c in A) n=;; B) n=N1;; C) n=N0;; esac
    env TERTIUS_LIGHT_VOLUME_WALLS=1 TERTIUS_VOLUME_GLOW_IN_FULL=1 TERTIUS_VOLUME_NOSE_GLOW=$n TERTIUS_DEBUG_VOLUME_COUNTS="$root/$out/counts.txt" \
      "$demo" --script docs/research/light-volume-walls/tools/cockpit.json --headless --out "$out" --exposure 6.0043726 > "$out/render.log" 2>&1
  done
  ;;
deck)
  out=captures/issue47/deck
  mkdir -p "$out"
  TERTIUS_LIGHT_VOLUME_WALLS=1 TERTIUS_DEBUG_VOLUME_COUNTS="$root/$out/counts.txt" "$demo" --script docs/research/light-volume-walls/tools/deck-counts.json \
    --headless --out "$out" > "$out/render.log" 2>&1
  ;;
esac
echo "done $1"
