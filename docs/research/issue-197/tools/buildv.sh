#!/usr/bin/env bash
# buildv.sh <tree> <variant|none> <log>
[ "$2" = none ] || export TERTIUS_RESEARCH_197=$2
rm -f "$3.exit"
cd "$1" && nix develop --command bash -c "dotnet build src/Tertius.Demo -c Release" > "$3" 2>&1; echo $? > "$3.exit"
