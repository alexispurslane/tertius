#!/usr/bin/env bash
# Tool code. Builds the solution once per build configuration, then runs every test project in it, all at once. It
# prints one line per configuration and module with the counts and the names of the failed tests, and writes each
# module's full output to <out>/<configuration>/<module>.log. Run it inside the dev shell, from anywhere in the
# repository:
#   nix develop --command bash -c 'bash tools/test-all.sh'
#   nix develop --command bash -c 'bash tools/test-all.sh -c Checked -m Core,Physics -o /tmp/tertius-tests -- --filter-class "*FrameTree*"'
# Options:
#   -c <list>  build configurations, separated by commas (default Checked,Release; Checked is Debug's contracts with
#              Release's optimized code, see Directory.Build.targets)
#   -m <list>  test modules, separated by commas
#              (default Core,Simulation,Physics,Rendering,Assets,Host,Unions,Style,Slop).
#   -o <dir>   folder for the logs (default a new temporary folder)
#   -j <runs>  the most test runs at once (default 0: every configuration and module at once)
#   -- <args>  everything after -- goes to each dotnet test command unchanged, for example a filter
# The exit code is 1 if a build failed, a test failed or a test run ended without its summary, and 0 otherwise. It is 2 for a wrong option or a module with no test project.
# A module where no test matches the filter is not a failure. Its line says "no tests ran".
set -euo pipefail
# The tree is the git top level of the working directory (tools/tree.sh). The check comes first, so that a caller in a
# copy that git does not own hears that on every machine.
source "$(dirname "${BASH_SOURCE[0]}")/tree.sh"
root=$(tree_root) || exit 2
# The build copies the Jolt library and the Vulkan loader next to each output from the dev shell's variables, so
# the tests need no DYLD_* variable. Without the dev shell, the GPU tests cannot find libvulkan.
if [[ -z "${TERTIUS_VULKAN_DIR:-}" ]]; then
  echo "TERTIUS_VULKAN_DIR is empty. Run the script inside the dev shell: nix develop --command bash $0 ..." >&2
  exit 1
fi
usage="usage: tools/test-all.sh [-c Checked,Release] [-m Core,Simulation,Physics,Rendering,Assets,Host,Unions,Style,Slop] [-o <out-dir>] [-j <runs>] [-- <dotnet test args>]"
configurations=Checked,Release
modules=Core,Simulation,Physics,Rendering,Assets,Host,Unions,Style,Slop
out=
jobs=0
while getopts "c:m:o:j:h" option; do
  case $option in
    c) configurations=$OPTARG ;;
    m) modules=$OPTARG ;;
    o) out=$OPTARG ;;
    j) jobs=$OPTARG ;;
    *) echo "$usage" >&2; exit 2 ;;
  esac
done
shift $((OPTIND - 1))
passthrough=("$@")
IFS=, read -r -a configurations <<< "$configurations"
IFS=, read -r -a modules <<< "$modules"
tree_line "$root" || exit 2
for module in ${modules[@]+"${modules[@]}"}; do
  if [[ ! -d "$root/tests/Tertius.$module.Tests" ]]; then
    echo "No test project tests/Tertius.$module.Tests. $usage" >&2
    exit 2
  fi
done
# Resolve the log folder before the move to the root, so that a relative -o is relative to the caller's folder.
out=${out:-$(mktemp -d "${TMPDIR:-/tmp}/tertius-tests.XXXXXX")}
mkdir -p "$out"
out=$(cd "$out" && pwd)
cd "$root"
echo "Logs: $out"
status=0
# First every build, one configuration after another, because the builds share the restore of each project. Then every
# test run at once, one run per configuration and module (tools/test-run.sh): each run already spreads its test classes
# over the cores, but a module waits for its slowest class, and the runs of other modules fill those cores meanwhile. A
# GPU module's run spreads its classes over many test processes under the shared GPU lock.
built=()
for configuration in "${configurations[@]}"; do
  rm -rf "${out:?}/$configuration"
  mkdir -p "$out/$configuration"
  # One build per configuration. The test runs then use --no-build, so they do not build the shared projects again.
  if ! dotnet build Tertius.slnx -c "$configuration" > "$out/$configuration/build.log" 2>&1; then
    echo "$configuration build FAILED, see $out/$configuration/build.log"
    grep -E ': error [A-Za-z]+[0-9]+:' "$out/$configuration/build.log" | sort -u | head -5 || true
    status=1
    continue
  fi
  built+=("$configuration")
done
pids=()
running=0
for configuration in ${built[@]+"${built[@]}"}; do
  for module in ${modules[@]+"${modules[@]}"}; do
    if [[ $jobs -gt 0 && $running -ge $jobs ]]; then
      wait -n || true
      running=$((running - 1))
    fi
    log="$out/$configuration/$module.log"
    (
      code=0
      bash tools/test-run.sh "tests/Tertius.$module.Tests" "$configuration" \
        ${passthrough[@]+"${passthrough[@]}"} > "$log" 2>&1 || code=$?
      echo "$code" > "$log.exit"
    ) &
    pids+=("$!")
    running=$((running + 1))
  done
done
for pid in ${pids[@]+"${pids[@]}"}; do
  wait "$pid" || true
done
for configuration in ${built[@]+"${built[@]}"}; do
  for module in ${modules[@]+"${modules[@]}"}; do
    log="$out/$configuration/$module.log"
    code=$(cat "$log.exit" 2>/dev/null || echo 1)
    # The runner ends with a summary of lines such as "  total: 12". Exit code 8 means that no test ran.
    count() { sed $'s/\x1b\[[0-9;]*m//g' "$log" | sed -n "s/^  $1: \([0-9]*\)$/\1/p" | tail -1; }
    total=$(count total) failed=$(count failed) succeeded=$(count succeeded) skipped=$(count skipped)
    if [[ -z "$total" ]]; then
      echo "$configuration $module: no summary, exit code $code, see $log"
      status=1
      continue
    fi
    line="$configuration $module: total $total, failed $failed, succeeded $succeeded, skipped $skipped"
    if [[ $code -eq 8 && $total -eq 0 ]]; then
      line="$line (no tests ran)"
    elif [[ $code -ne 0 || $failed -ne 0 ]]; then
      status=1
      line="$line, exit code $code"
    fi
    echo "$line"
    # A failed test prints "failed <name> (<duration>)" at the start of a line.
    grep -E '^failed ' "$log" | sed -E 's/^failed //; s/ \([^()]*\)$//' | sed 's/^/    failed: /' || true
  done
done
exit $status
