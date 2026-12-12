# run.sh <tree> <tag> [phases]: the #300 rep tests at each noise phase, then the r51 dumps (walk frames 0..119, frame 100
# after 256 still frames, poses 48/52/56 after 64 still frames at each phase) into 281D/{f,d,en}/<tag>.
set -u
P=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad
O=$P/281D; tree=$1; tag=$2; phases=${3:-0 1 2}
cd "$tree"
B=tests/Tertius.Rendering.Tests/bin/Checked/net11.0/Tertius.Rendering.Tests
for k in $phases; do
  R=$O/rep-$tag-p$k.txt; rm -f $R
  P300_PREROLL=$k TERTIUS_TEST_REPORT=$R bash tools/gpu-lock.sh --shared $O/rep-$tag-p$k.lock.log $B -method '*ASmoothFloorsReflectionKeepsThePathTracesSideEdgeAndLampHalo' -method '*ASmoothFloorsStillReflectionHoldsNoDarkShards' -method '*ASmoothFloorUnderAWalkingEyeShowsNoMoreGrainOffItsEdgesThanTheProbesReflection' -method '*AGlossyFloorOfRoughness02UnderAWalkingEyeShowsAtMostHalfOfMainsGrainOffItsEdges' -method '*ASmoothFloorsWalkedReflectionHoldsNoDarkShards' -method '*ASmoothFloorsWalkedReflectionStaysAsNearTheTruthOnItsEdgesAsMainsDid' -method '*ASmoothFloorsSoftFringeMottlesNoMoreThanMainsDid' -method '*ASmoothFloorsWalkedReflectionLeavesNoTrailsOnTheDarkFloor' -method '*ASmoothFloorsDoorwayEdgesTrailTheWalkNoMoreThanMainsDid' -method '*AGlossyFloorsDoorwayFootGrainsNoMoreThanMainsDidUnderAWalkingEye' -parallel none > /dev/null 2>&1
  grep -a -E "Total:|\[FAIL\]" $O/rep-$tag-p$k.lock.log | sed 's/\x1b\[[0-9;]*m//g' >> $R
  echo "$tag p$k tests done" >> $O/status.txt
done
[ "${NODUMP:-0}" = 1 ] && exit 0
rm -rf $O/f/$tag $O/d/$tag; rm -rf $O/en/$tag-p*
P268_FRAMES=0,119 P268_SCENE=0 bash $P/pt268/dump.sh "$tree" $O/f/$tag 51 119 5
P268_SCENE=0 bash $P/pt268/dump.sh "$tree" $O/d/$tag 51 100 256
for k in $phases; do for fr in 48 52 56; do
  P268_PREROLL=$k P268_SCENE=0 bash $P/pt268/dump.sh "$tree" $O/en/$tag-p$k/f$fr 51 $fr 64
done; done
echo "$tag dumps done" >> $O/status.txt
