#!/usr/bin/env bash
# run.sh <tree> <out prefix> <script json> <frame png name> [shader] [exposure]: one headless run with the diag probe.
T=$1; O=$2; JS=$3; FR=$4; SH=$5; X=$6
LOCK=$T/tools/gpu-lock.sh
cd $T
export TERTIUS_CONTENT_ROOT=${TERTIUS_CONTENT_ROOT:?set it to the content folder}
rm -rf $O.d; mkdir -p $O.d
if [ -n "$SH" ]; then export TERTIUS_DIAG_PROBE=$O.bin TERTIUS_DIAG_SHADER=$SH; fi
bash $LOCK --shared $O.lock.log src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo --script $JS --headless --out $O.d ${X:+--exposure $X} > $O.log 2>&1
e=$?
cp $O.d/$FR.png $O.png 2>/dev/null; cp $O.d/exposure.json $O.exposure.json 2>/dev/null
find $O.d -name '*.png' -delete
echo $e > $O.exit
exit $e
