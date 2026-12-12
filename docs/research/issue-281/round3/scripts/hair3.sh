#!/usr/bin/env bash
P=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad
O=$P/281/hair; H=/home/alexis/.t3/worktrees/tertius/ev281-hair
tests="-method Tertius.Rendering.Tests.ProbeHistoryRenderTests.AGlossyFloorUnderADistantLightThatTurnsAtTwiceTheDecksRateStaysCalmAndFollows -method Tertius.Rendering.Tests.ProbeHistoryRenderTests.AGlossyFloorUnderADistantLightThatTurnsAtTenTimesTheDecksRateFollows -method Tertius.Rendering.Tests.GlossyFloorRenderTests.AHeldReflectionLetsGoOfTheMovingBlocksOldPlacesWithinItsHold"
cd $H
TERTIUS_SPECULAR_HISTORY=precise-capped bash tools/gpu-lock.sh --shared $O/capped4.log tests/Tertius.Rendering.Tests/bin/Checked/net11.0/Tertius.Rendering.Tests $tests -parallel none -showLiveOutput > $O/capped4.outer 2>&1; echo "capped4 $?"
dotnet build tests/Tertius.Rendering.Tests -c Checked > $O/build-orig.log 2>&1 || echo "build failed"
TERTIUS_SPECULAR_HISTORY=precise-capped bash tools/gpu-lock.sh --shared $O/capped32.log tests/Tertius.Rendering.Tests/bin/Checked/net11.0/Tertius.Rendering.Tests $tests -parallel none -showLiveOutput > $O/capped32.outer 2>&1; echo "capped32 $?"
echo done
