#!/usr/bin/env bash
# Runs inside one shared hold of the GPU lock. With LOAD=1 it first starts a second GPU load (whole Rendering suites in
# a loop, nice 10) and stops it by its recorded pid at the end.
# usage: batch-inner.sh <label>:<count>:<bin>:<method> ...
set -u
S=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-a84bb2d5-0bce555f40413e3d/df4fef2b-3fef-4bf8-a8a2-9882c12eff10/scratchpad/i387
LOADPID=
if [ "${LOAD:-0}" = 1 ]; then
  perl -MPOSIX -e 'POSIX::setsid(); exec @ARGV' bash -c "while true; do TERTIUS_TEST_REPORT= nice -n 10 $S/bin-measure/Tertius.Rendering.Tests > $S/load.log 2>&1; echo \"suite-end \$(date +%T)\" >> $S/load.ends; done" &
  LOADPID=$!
  echo "$LOADPID $(date +%T)" >> $S/load.pid
  sleep 30
fi
for spec in "$@"; do
  IFS=: read -r L N B M <<< "$spec"
  export TERTIUS_TEST_REPORT=$S/$L.report
  for i in $(seq 1 $N); do
    alive=-; [ -n "$LOADPID" ] && { kill -0 $LOADPID 2>/dev/null && alive=y || alive=n; }
    echo "RUN $i holders=$(ls /tmp/tertius-gpu-measure.lock/shared | wc -l) load=$(cut -d' ' -f1 /proc/loadavg) at=$(date +%T) loadalive=$alive" >> $TERTIUS_TEST_REPORT
    $B/Tertius.Rendering.Tests -method "Tertius.Rendering.Tests.ScreenProbeRenderTests.$M" > $S/$L.run$i.log 2>&1
    echo "run $i exit $? at $(date +%T)" >> $S/$L.exits
  done
done
if [ -n "$LOADPID" ]; then
  kill -TERM -- -$LOADPID 2>/dev/null; sleep 3; kill -KILL -- -$LOADPID 2>/dev/null
  echo "stopped $LOADPID $(date +%T)" >> $S/load.pid
fi
