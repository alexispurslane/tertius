#!/usr/bin/env bash
# run.sh <tree> <out prefix> <script json> <frame png name> <exposure> [shader]: one headless run with the diag probe
# (when a shader is given); keeps <prefix>.png (the frame) and <prefix>.bin (the probe), and writes <prefix>.exit.
T=$1; O=$2; JS=$3; FR=$4; X=$5; SH=$6
LOCK=/home/alexis/.t3/worktrees/tertius/t3-94b07612-22233faf52bdeb46/tools/gpu-lock.sh
export TERTIUS_CONTENT_ROOT=/home/alexis/Development/tertius/content
cd $T
rm -rf $O.d; mkdir -p $O.d
if [ -n "$SH" ]; then export TERTIUS_DIAG_PROBE=$O.bin TERTIUS_DIAG_SHADER=$SH; fi
bash $LOCK --shared $O.lock.log src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo --script $JS --headless --out $O.d ${X:+--exposure $X} > $O.log 2>&1
e=$?
cp $O.d/$FR.png $O.png 2>/dev/null; cp $O.d/exposure.json $O.exposure.json 2>/dev/null
find $O.d -name '*.png' -delete
echo $e > $O.exit
exit $e
