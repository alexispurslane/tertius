# Diagnosis of #177 and #179 (research only, never for merge)

Main 4efb3b2e1. The probe (`TERTIUS_DIAG_PROBE`, `TERTIUS_DIAG_SHADER`) writes per pixel the blind weight and the
volume's diffuse light (`screen_trace_volmap.comp`), or per sample pixel every level's read and each corner line with
the plane that blocks it most (`screen_trace_diag.comp`, hooks under `VOLUME_DIAG` in `volume.glsl`). `TERTIUS_DIAG_MESH`
dumps the true triangles. Samples are render pixels (848 x 477 at 2/3 scale).

- `roof-diag.png`: the cabin still (exposure 0.184) and main's blind weight, with the two sample columns.
- `walk-163-diag.png`: frame 163 of the walk (exposure 3.640) and the volume's diffuse light, with the two columns.
- `*-readout.txt`, `roof-truth.txt`, `walk-163-plane.txt`: the readouts.
