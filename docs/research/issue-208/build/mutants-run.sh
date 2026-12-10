#!/usr/bin/env bash
# run.sh <mutant>: copies this tree, applies the mutant, builds the Checked tests, runs the far tests under the shared lock.
S=${S:?set S to a work folder}; n=$1; d=$S/mut/t-$n; rm -rf $d; mkdir -p $d; cd "$(git -C "$(dirname "$0")" rev-parse --show-toplevel)"
for f in $(ls -A | grep -vxE '.git|docs'); do cp -a --reflink=auto $f $d/; done
cd $d && git init -q && git add flake.nix flake.lock native tools && git -c user.name=x -c user.email=x@x -c core.hooksPath=/dev/null commit -q -m m
nix develop --command bash -c "python3 $S/mut/mutants.py $n $d && dotnet build tests/Tertius.Rendering.Tests -c Checked -v q" > $S/mut/$n.build 2>&1 </dev/null || { echo build-failed > $S/mut/$n.result; exit; }
cat > $S/logs/mut-$n.job <<J
. $S/tools/inlock.sh
tests $d $S/mut/$n.txt FarLightAtAPlaceTests FarLightByDirectionTests FarLightEaseTests FarBorderQuadratureTests FarLightStoreTests LightVolumeMapFadeTests FarBorderTests
J
bash $S/tools/job.sh mut-$n
grep -aE "^  (total|failed):" $S/mut/$n.txt | tr '\n' ' ' > $S/mut/$n.result; grep -a "^failed " $S/mut/$n.txt | sed 's/ ([0-9.]*m\?s)//' | cut -c1-200 >> $S/mut/$n.result
rm -rf $d
