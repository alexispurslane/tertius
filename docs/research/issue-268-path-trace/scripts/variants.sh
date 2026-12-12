#!/usr/bin/env bash
# variants.sh <tree> <variant>...: for each variant, edits the fix's shaders (switch-offs of #268's stages), builds the
# Checked tests, dumps r26 and r51 at frame 100 into d/<variant>, then restores the shaders. Run in the dev shell.
#   taps0     the spread box's filter reads the pixel alone (radius 0); its clamp and noise history stay
#   noise0    no noise history: the clamp's width is this frame's window spread
#   temporal0 no temporal accumulation: the slow history is this frame's filtered sample
#   oneray    one ray per pixel: every pixel traces its own ray, and the resolve takes that ray alone (no block rays)
#   handover0 no hand-over band: below the trace's top roughness (0.25) the reflection is the rays' alone, no probes' share
#   oneray+taps0, and other '+' joins, combine them
set -u
P=$(cd "$(dirname "$0")" && pwd)
tree=$1; shift
cd "$tree"
T=src/Tertius.Rendering/Shaders/accumulate_temporal.comp
L=src/Tertius.Rendering/Shaders/screen_trace_leaving_light.comp
R=src/Tertius.Rendering/Shaders/screen_trace_resolve.comp
G=src/Tertius.Rendering/Shaders/temporal.glsl
edit() { # edit <file> <perl substitution> : fails if nothing changed
  cp "$1" /tmp/variant.$$; perl -0pi -e "$2" "$1"; if cmp -s "$1" /tmp/variant.$$; then echo "EDIT FAILED: $1 $2"; exit 1; fi; }
for v in "$@"; do
  git checkout -- $T $L $R $G
  for part in ${v//+/ }; do case $part in
    taps0) edit $T 's/return clamp\(int\(roughness \* FilterRadiusPerRoughness \+ 0\.5\), 1, MostFilterRadius\);/return 0; \/\/ variant taps0/' ;;
    noise0) edit $T 's/noise\.r = noiseScale \* sqrt\(mix\(lastShare \* lastShare, spreadShare \* spreadShare, weight\)\);/noise.r = filtered.spread; \/\/ variant noise0/' ;;
    temporal0) edit $T 's/(    \/\/ Step 2\. A sample that is not finite)/    historyLength = 0.0; \/\/ variant temporal0\n$1/' ;;
    oneray) edit $L 's/ && any\(notEqual\(chosen, pixel\)\)\n            && \(slowSpecularAt\(r\.specular\)\.a < FullRateFrames \|\| !fits\(p, c\)\)\)/ \&\& any(notEqual(chosen, pixel))) \/\/ variant oneray/'
            edit $R 's/(        addRay\(rays, p, lobes, factors, own, weighedRayOf\(p, own, vec4\(0\.0\), plan\)\);\n)/$1        return rays; \/\/ variant oneray\n/'
            edit $R 's/\(any\(notEqual\(chosen, pixel\)\) && !fits\(p, c\)\)/any(notEqual(chosen, pixel)) \/* variant oneray *\//' ;;
    handover0) edit $G 's/return clamp\(\(maxTraceRoughness - flooredRoughness\(roughness\)\) \/ 0\.1, 0\.0, 1\.0\);/return flooredRoughness(roughness) < maxTraceRoughness ? 1.0 : 0.0; \/\/ variant handover0/' ;;
    *) echo "unknown variant $part"; exit 1 ;;
  esac; done
  git diff --stat -- $T $L $R $G
  dotnet build tests/Tertius.Rendering.Tests -c Checked -v quiet -nologo -clp:ErrorsOnly -nodeReuse:false > "$P/d/$v.build.log" 2>&1 || { echo "BUILD FAILED $v"; git checkout -- $T $L $R $G; exit 1; }
  rm -rf "$P/d/$v"; P268_SCENE=0 bash "$P/dump.sh" "$tree" "$P/d/$v" 26,51 100 256
  tail -1 "$P/d/$v/run.log"
done
git checkout -- $T $L $R $G
dotnet build tests/Tertius.Rendering.Tests -c Checked -v quiet -nologo -clp:ErrorsOnly -nodeReuse:false > "$P/d/restore.build.log" 2>&1
echo variants done
