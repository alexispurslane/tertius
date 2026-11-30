#!/usr/bin/env bash
# Tool code of #75: python3 with OpenCV, numpy, scipy and pillow, for the research tools of #73.
exec nix shell --impure --expr 'with import <nixpkgs> {}; python3.withPackages (p: [p.opencv4 p.numpy p.scipy p.pillow])' --command python3 "$@"
