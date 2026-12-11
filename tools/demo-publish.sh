#!/usr/bin/env bash
# Tool code (tools/README.md, "The ReadyToRun publish of the demo"): the demo that timed runs and the shipped binary use.
# It is a self-contained composite ReadyToRun (R2R) publish of the demo, the engine and the .NET libraries for the
# machine's own runtime. Its code is compiled ahead of time, so a code path that runs for the first time, such as the
# shuttle's boarding, calls no JIT (#245). Tiered compilation still compiles hot methods again in the background.
# The publish turns off tiered PGO (profile-guided optimization). With it on, each hot method first runs an
# instrumented build that counts its branches. In a 1200-frame film of the boarding, the median CPU time of a frame in
# ticks 600 to 1200 was 1.20 to 1.43 ms with PGO and 0.62 to 0.75 ms without it (tools/README.md).
#
# The timing tools source this file and call publish_demo from the root of the tree whose demo they time:
#   source tools/demo-publish.sh
#   publish_demo <log file> || exit 1
#   "$demo_binary" --script ...
# Run as a command, it publishes the demo of the working directory's tree and prints the binary's path:
#   nix develop --command bash tools/demo-publish.sh [log file]
# The flags are all on the command line and in no project file, so a tree from before #245, such as the base of an A/B
# run, publishes the same way.

# The publish folder and the binary in it, relative to the tree's root. The demo finds the content root by walking up
# from its own folder, so the publish stays inside the tree.
demo_publish_dir=src/Tertius.Demo/bin/publish
demo_binary=$demo_publish_dir/Tertius.Demo

# publish_demo <log file>: publishes the demo of the working directory into $demo_publish_dir and writes the publish's
# output into the log file. It returns the publish's exit code.
publish_demo() {
    dotnet publish src/Tertius.Demo -c Release --use-current-runtime --self-contained \
        -p:PublishReadyToRun=true -p:PublishReadyToRunComposite=true -p:TieredPGO=false \
        -o "$demo_publish_dir" -v quiet -nologo \
        > "$1" 2>&1
}

if [[ "${BASH_SOURCE[0]}" == "$0" ]]; then
    set -uo pipefail
    log=$(realpath -m "${1:-$(mktemp)}")
    # tools/tree.sh stops in a nested copy that git does not own, so the enclosing checkout never publishes in its place.
    source "$(dirname "${BASH_SOURCE[0]}")/tree.sh"
    root=$(tree_root) || exit 2
    cd "$root" || exit 2
    if ! publish_demo "$log"; then
        tail -20 "$log" >&2
        exit 1
    fi
    realpath "$demo_binary"
fi
