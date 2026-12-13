S=$S
for t in new:main v1:v1; do tree=/home/alexis/.t3/worktrees/tertius/r290-${t%%:*}; tag=${t#*:}; cd $tree
 for k in 0 1 2 3 4; do nix develop --command bash -c "P300_PREROLL=$k TERTIUS_TEST_REPORT=$S/gate/se-$tag-p$k.txt bash tools/gpu-lock.sh --shared $S/gate/se-$tag-p$k.lock.log tests/Tertius.Rendering.Tests/bin/Checked/net11.0/Tertius.Rendering.Tests -method '*ASmoothFloorsReflectionKeepsThePathTracesSideEdgeAndLampHalo' -method '*ASmoothFloorsSoftFringeMottlesNoMoreThanMainsDid' -method '*ASmoothFloorsWalkedReflectionHoldsNoDarkShards' -method '*ASmoothFloorsStillReflectionHoldsNoDarkShards' -parallel none > /dev/null 2>&1"; echo "$tag p$k $?" >> $S/se.status; done; done
echo 0 > $S/se.exit
