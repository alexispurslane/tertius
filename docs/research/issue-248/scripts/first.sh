#!/usr/bin/env bash
# The ceiling's and floor's first bounce and all bounces in pt, by the Earth's texture: the dump's copy, the exact grid at
# 1024 (the engine's level 0) and 4096, and the engine's cone reads.
R=/tmp/claude-1000/r248; F=$R/dump/renderer-0/frame-23; PT=$R/pt/pt; N=${N:-1024}
python3 $R/grid.py 1024; python3 $R/grid.py 4096
for p in ceil floor; do
  nice -n 10 $PT $F irr $R/$p.rays $R/$p-dump.irr $N
  TEXTURE_FILE=2:$R/grid-1024.rgba:1024:512 nice -n 10 $PT $F irr $R/$p.rays $R/$p-g1024.irr $N
  TEXTURE_FILE=2:$R/grid-4096.rgba:4096:2048 nice -n 10 $PT $F irr $R/$p.rays $R/$p-g4096.irr $N
  CONE=0.443 TEXTURE_FILE=2:$R/grid-1024.rgba:1024:512 nice -n 10 $PT $F irr $R/$p.rays $R/$p-cone.irr $N
done
echo done > $R/first.exit
