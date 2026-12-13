# rep.sh <tree> <tag> [phases] [extra -method args...]: the #281/#300 doorway tests at each noise phase (P300_PREROLL),
# report lines and failures into 281D2/rep-<tag>-p<k>.txt. Runs under the shared GPU lock.
set -u
O=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2
tree=$1; tag=$2; phases=${3:-0 1 2}; shift 3 || shift $#
cd "$tree"
B=tests/Tertius.Rendering.Tests/bin/Checked/net11.0/Tertius.Rendering.Tests
M="-method *ASmoothFloorsReflectionKeepsThePathTracesSideEdgeAndLampHalo -method *ASmoothFloorsStillReflectionHoldsNoDarkShards -method *ASmoothFloorUnderAWalkingEyeShowsNoMoreGrainOffItsEdgesThanTheProbesReflection -method *AGlossyFloorOfRoughness02UnderAWalkingEyeShowsAtMostHalfOfMainsGrainOffItsEdges -method *ASmoothFloorsWalkedReflectionHoldsNoDarkShards -method *ASmoothFloorsWalkedReflectionStaysAsNearTheTruthOnItsEdgesAsMainsDid -method *ASmoothFloorsSoftFringeMottlesNoMoreThanMainsDid -method *ASmoothFloorsWalkedReflectionLeavesNoTrailsOnTheDarkFloor -method *ASmoothFloorsDoorwayEdgesTrailTheWalkNoMoreThanMainsDid -method *AGlossyFloorsDoorwayFootGrainsNoMoreThanMainsDidUnderAWalkingEye -method *ARoughFloorsReflectedEdgeIsNoWiderThanExpectedTwoAllows"
[ $# -gt 0 ] && M="$*"
for k in $phases; do
  R=$O/rep-$tag-p$k.txt; rm -f $R
  P300_PREROLL=$k TERTIUS_TEST_REPORT=$R bash tools/gpu-lock.sh --shared $O/logs/rep-$tag-p$k.lock.log $B $M -parallel none > /dev/null 2>&1
  grep -a -E "Total:|\[FAIL\]" $O/logs/rep-$tag-p$k.lock.log | sed 's/\x1b\[[0-9;]*m//g' >> $R
done
echo "$tag rep done" >> $O/status.txt
