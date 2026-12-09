# The plane replay of #171 (research only, never for merge)

This branch measures the wrong first-bounce light of the planes (#171) and of the face model, on the same samples.

- The capture records each bin's first 16 main samples: the place in the cell, the area, the outward normal and the group.
- The shading pass lights each plane group at its estimate's place, as the branch ships it.
- It also lights each emulated face at the area-weighted mean place of its facing's three bins' samples, 5 cm off along their summed normal. That is the face model's one place per face and group.
- For both, the right light is the area-weighted mean light over the samples, each at its own place 5 cm off along its own normal.
- The wrong light over the right light of a grid is the sum over groups of area x |estimate - right| (over rgb), divided by the sum of area x right.
- Cells whose box touches the next finer grid's box are left out, because the restriction fills their bins.
- The rest cache is off, so every frame captures every surface.

Run, inside `nix develop`:

    TERTIUS_R171=1 bash tools/gpu-lock.sh --shared <log> src/Tertius.Demo/bin/Release/net11.0/Tertius.Demo --script tools/research171/corridor-walk.json --headless --out <dir> --size 1280x720 --video none

Each frame prints one `r171` line to the log: per model and grid (L0 0.25 m, L1 0.5 m, L2 1 m) the ratio, the groups measured, their area and the right light's sum.
