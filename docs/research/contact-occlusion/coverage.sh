#!/usr/bin/env bash
# Coverage of #70's changed lines: the contact occlusion and shader-constant tests of Rendering and the script command
# tests of Host, in Debug and Release, then the changed lines against main. Run inside the dev shell, under the GPU lock.
set -uo pipefail
out=$1
cd "$(git rev-parse --show-toplevel)"
for configuration in Debug Release; do
  for pair in "Rendering:*ContactOcclusionRenderTests*:*ShaderConstantsTests*" "Host:*ScriptCommand*"; do
    module=${pair%%:*}; filters=${pair#*:}
    args=(); IFS=: read -ra fs <<< "$filters"; for f in "${fs[@]}"; do args+=(--filter-class "$f"); done
    results=$out/$configuration/$module; rm -rf $results; mkdir -p $results
    echo "$(date +%T) == $configuration $module"
    dotnet test --project tests/Tertius.$module.Tests -c $configuration "${args[@]}" \
      --coverage --coverage-output-format cobertura --coverage-output $module.cobertura.xml \
      --results-directory $results > $results/test.log 2>&1 || true
    grep -E 'failed:|succeeded:|error CS' $results/test.log | head -4
  done
done
python3 -I tools/coverage/changed-lines.py --base origin/main $out/Debug $out/Release > $out/changed-lines.txt 2>&1
echo "$(date +%T) done"
