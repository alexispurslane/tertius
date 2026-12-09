# regs.sh <name>: build the research tree's demo and print the top shader register counts of a walk-163 run.
R=$(git rev-parse --show-toplevel); S=${SCRATCH:?set SCRATCH to a work folder}
cd $R; nix develop --command bash -c 'dotnet build src/Tertius.Demo -c Release' > $S/build-diag.log 2>&1 || { echo buildfail; grep -E " error" $S/build-diag.log | head -3; exit 1; }
RADV_DEBUG=shaderstats nix develop --command bash $S/run.sh $R $S/runs/stats-$1 $R/docs/research/issue-185/tools/walk163.json cockpit-000163 > /dev/null 2>&1
echo "$1 exit $(cat $S/runs/stats-$1.exit): $(awk '/^VGPRs:/{v=$2} /^Subgroups per SIMD/{s=$4} /^Instructions:/{print v"/"s"/"$2}' $S/runs/stats-$1.lock.log | sort -n | tail -2 | tr '\n' ' ')"
