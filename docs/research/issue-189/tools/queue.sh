#!/usr/bin/env bash
# Tool code (#189): runs take.sh lines from a queue file one after another. Each line: <script> <outdir> [VAR=value ...]
T=$1; Q=$2
while read -r line; do
  [ -z "$line" ] && continue
  "$(dirname "$0")/take.sh" "$T" $line
done < "$Q"
echo done > "$Q.done"
