#!/usr/bin/env bash
# batch.sh <list>: runs each line of a list of takes, one after another, under one shared hold of the GPU lock.
# A line: <snap> <script> <out> <still|film> [VAR=value ...] [--option value ...]
if [ "$2" != locked ]; then cd $W; echo $$ > $1.pid; bash tools/gpu-lock.sh --shared $1.lock.log nix develop $W --command bash $0 $1 locked > $1.log 2>&1; echo $? > $1.exit; exit; fi
while read -r snap script out kind rest; do
  [ -z "$snap" ] && continue; [ "$(cat $out.exit 2>/dev/null)" = 0 ] && continue
  env_args=(A=1); demo=(); set -- $rest
  while [ $# -gt 0 ]; do case "$1" in --*) demo+=("$1" "$2"); shift 2;; *) env_args+=("$1"); shift;; esac; done
  mkdir -p "$out"; tree=$S/trees/$snap; [ $snap = ro ] && tree=$S/ro
  (cd $tree && env "${env_args[@]}" dotnet src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo.dll --script "$script" --headless --out "$out" "${demo[@]}") > "$out.log" 2>&1 < /dev/null
  code=$?
  if [ $kind = still ]; then last=$(ls "$out"/*.png 2>/dev/null | sort | tail -1); [ -n "$last" ] && mv "$last" "$out.png" && find "$out" -name '*.png' -delete; fi
  echo $code > "$out.exit"; echo "$(date +%T) $out $code"
done < $1
