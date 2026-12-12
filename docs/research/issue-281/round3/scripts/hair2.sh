#!/usr/bin/env bash
P=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad
O=$P/281/hair; H=/home/alexis/.t3/worktrees/tertius/ev281-hair; W=/home/alexis/.t3/worktrees/tertius
tests="-method Tertius.Rendering.Tests.ProbeHistoryRenderTests.AGlossyFloorUnderADistantLightThatTurnsAtTwiceTheDecksRateStaysCalmAndFollows -method Tertius.Rendering.Tests.ProbeHistoryRenderTests.AGlossyFloorUnderADistantLightThatTurnsAtTenTimesTheDecksRateFollows -method Tertius.Rendering.Tests.GlossyFloorRenderTests.AHeldReflectionLetsGoOfTheMovingBlocksOldPlacesWithinItsHold"
run() {
  (cd $1 && dotnet build tests/Tertius.Rendering.Tests -c Checked > $O/build-$2.log 2>&1) || { echo "build $2 failed"; return; }
  (cd $1 && bash tools/gpu-lock.sh --shared $O/$2.log tests/Tertius.Rendering.Tests/bin/Checked/net11.0/Tertius.Rendering.Tests $tests -parallel none -showLiveOutput > $O/$2.outer 2>&1)
  echo "$2 exit $?"
}
F=$H/src/Tertius.Rendering/Frame/SignalParameters.cs
cp $F $O/SignalParameters.cs.orig
perl -0pi -e 's/new\(\n            Cap: 32,\n            SmoothCap: 4,\n            FastCap: 4,/new(\n            Cap: 4,\n            SmoothCap: 4,\n            FastCap: 4,/' $F
grep -c "Cap: 4," $F > $O/cap4.patched
run $H cap4
cp $O/SignalParameters.cs.orig $F
(cd $W/ev281-fix && dotnet build tests/Tertius.Rendering.Tests -c Checked > $O/build-evfix.log 2>&1) || echo "build evfix failed"
for t in main fix; do
  (cd $W/ev281-$t && env R281_EV=$P/281/ev/$t bash tools/gpu-lock.sh --shared $O/pf-$t.log tests/Tertius.Rendering.Tests/bin/Checked/net11.0/Tertius.Rendering.Tests -method Tertius.Rendering.Tests.ScreenProbeRenderTests.Probe281ProbeFloor -method Tertius.Rendering.Tests.ScreenProbeRenderTests.AFloorAtTheDemosUsualRoughnessReflectsWithoutGrain -parallel none -showLiveOutput > $O/pf-$t.outer 2>&1)
  echo "pf $t exit $?"
done
echo done
