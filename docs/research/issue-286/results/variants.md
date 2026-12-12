# Variants of #286

Each run is the Rendering suite's probe and reflection classes on aleph, on #286's branch with the shaders edited as the row says.
The sky columns give the worst band of `UniformSkyReflectionTests` as a share of the sky's light, at roughness 0.25 / 0.5 / 0.8.
The grain and mottle are the walked floor's at roughness 0.38 (`GlossyFloorRenderTests`). The boil is the metal 0.38 floor with a block swinging behind the eye,
and the flicker is the lamp scene's at 2.5 times the deck's rate against its still view (`ProbeHistoryRenderTests`).

| Run | Variant | Sky 0.05 | Sky 1 | Grain 0.38 | Mottle 0.38 | Boil | Flicker / still |
|---|---|---|---|---:|---:|---:|---|
| `p-main` | main d702b4210 | 0.724 / 0.893 / 0.927 | 0.495 / 0.632 / 0.875 | 0.0062 | 0.0368 | 0.0146 | 0.0209 / 0.0156 |
| `p-horizon` | an early form of the horizon division, #258's weight | 0.955 / 0.958 / 0.983 | 0.652 / 0.688 / 0.931 | 0.0037 | 0.0324 | 0.0140 | 0.0044 / 0.0019 |
| `p-sparkle` | an early form of the room, no horizon division | 0.750 / 0.922 / 0.931 | 0.731 / 0.904 / 0.930 | 0.0084 | 0.0387 | 0.0142 | 0.0206 / 0.0148 |
| `n-room2` | the division, a room of 2 times the second brightest alone | 0.989 / 0.986 / 0.990 | 0.975 / 0.975 / 0.987 | 0.0098 | 0.0513 | 0.0180 | 0.0209 / 0.0162 |
| `m-room8` | the division, a room of 8 times the probe's mean alone | 0.992 / 0.988 / 0.990 | 0.986 / 0.985 / 0.989 | 0.0057 | 0.0404 | 0.0170 | 0.0249 / 0.0112 |
| `s-noweight` | the division, no sparkle weight | 0.991 / 0.986 / 0.989 | 0.990 / 0.986 / 0.989 | 0.0063 | 0.0895 | 0.0716 | 0.0260 / 0.0175 |
| `o-min28` | the division and the room: the smaller of 2 times the second brightest and 8 times the probe's mean | 0.985 / 0.982 / 0.989 | 0.972 / 0.973 / 0.988 | 0.0068 | 0.0352 | 0.0145 | 0.0213 / 0.0141 |
| `t4` | #286 before the merge of main: the room, the division with LeastShareAbove 0.5 and the cell's middle | 0.985 / 0.982 / 0.989 | 0.972 / 0.973 / 0.988 | 0.0068 | 0.0351 | 0.0145 | 0.0213 / 0.0141 |
