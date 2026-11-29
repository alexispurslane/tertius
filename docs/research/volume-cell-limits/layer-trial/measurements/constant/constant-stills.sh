#!/usr/bin/env bash
# Step 2 of the layer rule's measurements: the deck (fixed shuttle) and the old shuttle's cockpit with main's clear share
# kept on the kept taps (WallFacesStayInClear = true), at the pairs' exposures. The constant goes back afterwards and the
# demo is built again. Run it in the worktree's root, in the dev shell.
set -u
R=$(pwd); P=$R/captures/issue47/layer/constant; S=src/Tertius.Rendering/Shaders/volume_source.comp
take=$R/captures/issue47/cockpit/take.sh; F=/Users/alexispurslane/Development/tertius/content; O=$R/content
[ -z "$(git status --short src)" ] || { echo "src is not clean" >&2; exit 1; }
mkdir -p "$P"
sed -i.bak 's/const bool WallFacesStayInClear = false;/const bool WallFacesStayInClear = true;/' $S && /bin/rm -f $S.bak
grep -q 'WallFacesStayInClear = true;' $S || { echo "switch not set" >&2; git checkout -q -- $S; exit 1; }
echo "volume_source.comp with the constant on: $(shasum -a 256 $S | cut -c1-12)" > "$P/shader.txt"
until [ "$(sysctl -n vm.loadavg | awk '{print int($2)}')" -lt 10 ]; do sleep 20; done
if dotnet build src/Tertius.Demo -c Release -v quiet -nologo > "$P/build.log" 2>&1; then
  head=$(git rev-parse --short HEAD)
  bash "$take" "$R" "$head + WallFacesStayInClear = true" "$P/deck-clear" "$F" -0.04481906 "$R/captures/issue47/trace-before/script.json" > "$P/deck.log" 2>&1
  bash "$take" "$R" "$head + WallFacesStayInClear = true" "$P/old-clear" "$O" 6.0043726 "$R/captures/issue47/trial/pairs/cockpit.json" > "$P/old.log" 2>&1
  tail -1 "$P/deck.log" "$P/old.log"
else
  echo "build failed" >&2; tail -20 "$P/build.log" >&2
fi
git checkout -q -- $S
grep -q 'WallFacesStayInClear = false;' $S && echo "constant back to false"
dotnet build src/Tertius.Demo -c Release -v quiet -nologo > "$P/build-back.log" 2>&1 && echo "rebuilt with the constant off"
git status --short src
