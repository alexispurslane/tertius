# xrun.sh <experiment> [phases]: a worktree r281D2-x-<experiment> from research-281-D2's head, the edit of xp.py, a build,
# and the screening tests into 281D2/rep-x-<experiment>-p<k>.txt.
set -u
O=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2
W=/home/alexis/.t3/worktrees/tertius; R=$W/t3-61cd857c-3c0c51334e9d7f0e; x=$1; phases=${2:-0}; T=$W/r281D2-x-$x
if [ ! -d $T ]; then git -C $R worktree add --detach $T HEAD > /dev/null 2>&1; git -C $T config --worktree core.hooksPath /dev/null; for e in ${x//+/ }; do python3 -I $O/xp.py $T $e; done; fi
bash $O/build.sh $T x-$x; grep -q "exit 0" $O/logs/build-x-$x.log || { echo "x-$x BUILD FAIL" >> $O/status.txt; exit 1; }
bash $O/rep.sh $T x-$x "$phases" -method '*ASmoothFloorsReflectionKeepsThePathTracesSideEdgeAndLampHalo' -method '*ASmoothFloorsStillReflectionHoldsNoDarkShards' -method '*ASmoothFloorsWalkedReflectionHoldsNoDarkShards' -method '*ASmoothFloorsSoftFringeMottlesNoMoreThanMainsDid' -method '*AGlossyFloorsDoorwayFootGrainsNoMoreThanMainsDidUnderAWalkingEye' -method '*ASmoothFloorsDoorwayEdgesTrailTheWalkNoMoreThanMainsDid' -method '*TheRaysReflectionOfAMovingBlockLetsGoOfItsOldPlacesWithinTheHold' -method '*ASmoothFloorsWalkedReflectionStaysAsNearTheTruthOnItsEdgesAsMainsDid'
