#!/usr/bin/env bash
# build.sh <tree> <log>: Checked build of the rendering tests in the dev shell.
cd "$1" && nix develop --command bash -c 'dotnet build tests/Tertius.Rendering.Tests -c Checked -v quiet -nologo -clp:ErrorsOnly -nodeReuse:false' > "$2" 2>&1; echo "exit $?" >> "$2"
