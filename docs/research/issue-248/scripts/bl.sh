#!/usr/bin/env bash
R=/tmp/claude-1000/r248; F=$R/dump/renderer-0/frame-23; PT=$R/pt/pt
CONE=0.443 TEXTURE_FILE=2:$R/grid-1024.rgba:1024:512 nice -n 10 $PT $F irr $R/ceil.rays $R/ceil-bl-cone.irr 4096
TEXTURE_FILE=2:$R/grid-1024.rgba:1024:512 nice -n 10 $PT $F irr $R/ceil.rays $R/ceil-bl-point.irr 4096
echo done > $R/bl.exit
