#!/usr/bin/env bash
# build.sh <folder>: builds the path tracer pt.cpp into <folder>/pt. Run it in the dev shell, which has g++.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
mkdir -p "$1"
g++ -O3 -ffast-math -fno-finite-math-only -std=c++20 -pthread -Wall -o "$1/pt" "$here/pt.cpp"
