#!/usr/bin/env bash
# Paths of up to 64 surfaces. Point reads against the engine's cone reads (first surface 0.443 rad, the later surfaces
# 0.8 rad as the cache's rays), and the cone's excess with the grid moved by 2.5, 5 and 7.5 degrees.
R=/tmp/claude-1000/r248; F=$R/dump/renderer-0/frame-23; PT=$R/pt/pt; N=${N:-1024}
for o in 2.5 5 7.5; do python3 $R/grid.py 1024 $o; done
for p in ceil floor; do
  TEXTURE_FILE=2:$R/grid-1024.rgba:1024:512 nice -n 10 $PT $F irr $R/$p.rays $R/$p-b64-point.irr $N
  CONE=0.443 TEXTURE_FILE=2:$R/grid-1024.rgba:1024:512 nice -n 10 $PT $F irr $R/$p.rays $R/$p-b64-cone1.irr $N
  CONE=0.443 CONE_LATER=0.8 TEXTURE_FILE=2:$R/grid-1024.rgba:1024:512 nice -n 10 $PT $F irr $R/$p.rays $R/$p-b64-coneall.irr $N
done
for o in 2.5 5 7.5; do
  TEXTURE_FILE=2:$R/grid-1024-o$o.rgba:1024:512 nice -n 10 $PT $F irr $R/ceil.rays $R/ceil-o$o-point.irr $N
  CONE=0.443 TEXTURE_FILE=2:$R/grid-1024-o$o.rgba:1024:512 nice -n 10 $PT $F irr $R/ceil.rays $R/ceil-o$o-cone1.irr $N
done
echo done > $R/second.exit
