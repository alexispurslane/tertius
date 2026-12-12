#!/usr/bin/env bash
# hair.sh: the hairline tests under variants of the fix in ev281-hair, and main's values in ev281-main. Run in the dev shell.
P=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad
O=$P/281/hair; H=/home/alexis/.t3/worktrees/tertius/ev281-hair; M=/home/alexis/.t3/worktrees/tertius/ev281-main
tests="-method Tertius.Rendering.Tests.ProbeHistoryRenderTests.AGlossyFloorUnderADistantLightThatTurnsAtTwiceTheDecksRateStaysCalmAndFollows -method Tertius.Rendering.Tests.ProbeHistoryRenderTests.AGlossyFloorUnderADistantLightThatTurnsAtTenTimesTheDecksRateFollows -method Tertius.Rendering.Tests.GlossyFloorRenderTests.AHeldReflectionLetsGoOfTheMovingBlocksOldPlacesWithinItsHold"
run() { # dir name
  (cd $1 && dotnet build tests/Tertius.Rendering.Tests -c Checked > $O/build-$2.log 2>&1) || { echo "build $2 failed"; return; }
  (cd $1 && bash tools/gpu-lock.sh --shared $O/$2.log tests/Tertius.Rendering.Tests/bin/Checked/net11.0/Tertius.Rendering.Tests $tests -parallel none -showLiveOutput > $O/$2.outer 2>&1)
  echo "$2 exit $?"
}
G=$H/src/Tertius.Rendering/Shaders
run $M main
run $H base
cp $G/reflection_core.glsl $O/reflection_core.glsl.orig
sed -i 's|    return glossyShare(roughness) \* (r \* r < CoreFromAlpha ? 1.0 : CoreTanSquared / (alphaSq + CoreTanSquared));|    return 0.0 * glossyShare(roughness) * (r * r < CoreFromAlpha ? 1.0 : CoreTanSquared / (alphaSq + CoreTanSquared));|' $G/reflection_core.glsl
grep -c "return 0.0 \* glossyShare" $G/reflection_core.glsl > $O/noray.patched
run $H noray
cp $O/reflection_core.glsl.orig $G/reflection_core.glsl
cp $G/accumulate_temporal.comp $O/accumulate_temporal.comp.orig
sed -i 's|^const float ReflectedShareTop = 0.3;|const float ReflectedShareTop = 0.5;|' $G/accumulate_temporal.comp
grep -c "ReflectedShareTop = 0.5" $G/accumulate_temporal.comp > $O/share05.patched
run $H share05
cp $O/accumulate_temporal.comp.orig $G/accumulate_temporal.comp
echo done
