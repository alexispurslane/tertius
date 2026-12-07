#!/usr/bin/env bash
# Tool code (tools/README.md, "Parallel test runs"). Runs the built tests of one test project, the one command of a test
# run for tools/test-all.sh and the pre-commit hook. Run it inside the dev shell, from the repository's top level:
#   bash tools/test-run.sh <test project folder> <configuration> [dotnet test arguments]
# A GPU test project (gpu_projects below) runs through tools/parallel_tests.py: its test classes go to many test
# processes at once, and the GPU's busy share and the free cores set how many. The runner holds the shared GPU lock
# for the whole run. Its arguments are --filter-class, --filter-not-class and --minimum-expected-tests, the dotnet test
# options that it shares. Every other test project runs through dotnet test, with every argument unchanged.
# Both print dotnet test's summary lines ("  total: 12") at the end and exit as dotnet test does: 0 when every test
# passed, 8 when no test ran, and another code when a test failed.
set -euo pipefail

# The test projects whose tests use the GPU. A test process of one of them shares one validating Vulkan device among
# its GPU tests (tests/Tertius.Rendering.Tests/SharedGpuDevice.cs), so many small test processes fill the GPU.
gpu_projects=(Tertius.Rendering.Tests)

project=${1:?usage: tools/test-run.sh <test project folder> <configuration> [dotnet test arguments]}
configuration=${2:?usage: tools/test-run.sh <test project folder> <configuration> [dotnet test arguments]}
shift 2
name=$(basename "$project")
for gpu in "${gpu_projects[@]}"; do
    if [[ "$name" == "$gpu" ]]; then
        executable=("$project"/bin/"$configuration"/*/"$name")
        exec python3 -I tools/parallel_tests.py "${executable[0]}" "$@"
    fi
done
exec dotnet test --project "$project" -c "$configuration" --no-build "$@"
