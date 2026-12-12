#!/usr/bin/env bash
# dumpv.sh <name> <tree>: research dumps of boarding frames 70 to 81 with the two probe views, into d/<name>.
n=$1; t=$2
export REPO=${REPO}
export TERTIUS_DUMP_RAW_FRAMES=40,55,59,61,65,70,71,72,73,74,75,76,77,78,79,80,81,100
B=${REPO}/docs/research/issue-237/boarding.json
rm -rf ${SCRATCH}/h255/d/$n
(cd $t && dotnet build src/Tertius.Demo -c Release -v quiet -nologo > ${SCRATCH}/h255/v/$n-build.log 2>&1) || { echo "build fail" > ${SCRATCH}/h255/v/$n.done; exit 1; }
(TERTIUS_DUMP_VOLUME=${SCRATCH}/h255/d/$n/full bash ${SCRATCH}/h247/take3.sh $t $B ${SCRATCH}/h255/v/$n-full --exposure -5.043 > ${SCRATCH}/h255/v/$n-full.log 2>&1) &
(TERTIUS_PROBE_VIEW=1 TERTIUS_DUMP_VOLUME=${SCRATCH}/h255/d/$n/view1 bash ${SCRATCH}/h247/take3.sh $t $B ${SCRATCH}/h255/v/$n-view1 --exposure -5.043 > ${SCRATCH}/h255/v/$n-view1.log 2>&1) &
(TERTIUS_PROBE_VIEW=2 TERTIUS_DUMP_VOLUME=${SCRATCH}/h255/d/$n/view2 bash ${SCRATCH}/h247/take3.sh $t $B ${SCRATCH}/h255/v/$n-view2 --exposure -5.043 > ${SCRATCH}/h255/v/$n-view2.log 2>&1) &
wait
echo done > ${SCRATCH}/h255/v/$n.done
bash ${SCRATCH}/h247/take3.sh ${REPO} ${REPO}/docs/research/issue-237/boarding.json ${SCRATCH}/h255/v/board-fix --exposure -5.043 > ${SCRATCH}/h255/v/board-fix.log 2>&1
echo "board exit $?" >> ${SCRATCH}/h255/v/$1.done
