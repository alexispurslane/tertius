# Exact far light by direction (#191, #204)

Branch `issue-191-exact-far`, from e71cbdd94. A research variant against #204's quadrature error.

## The model

- The outer grid's border injects no light with a transmission of 1 (`parentOutgoing`). The field's rgb holds the near light alone. Its w, T_d, holds the share of direction d's line that reaches the border.
- `volume_border.comp` writes twelve far lobes per direction into `volume.borderLight[d * 12 + lobe]`, from the far store, over the texels of d's cone (the texel-to-cone assignment of e71cbdd94, unchanged):
  - diffuse lobe of axis n: F[d][n] = Σ L(w) max(0, w · n) dΩ / π;
  - glossy lobe of axis n: G[d][n] = Σ L(w) max(0, w · n)⁴ dΩ / (2π / 5).
- w is the direction from which the texel's light arrives (the texel's own direction from the eye). dΩ is the texel's exact solid angle (`texelSolidAngle`). A uniform far light L gives Σ_d F = Σ_d G = L.
- `volume_filter.comp` adds Σ_d T_d F[d][n] to each diffuse lobe, and Σ_d T_d G[d][n] to each glossy lobe, after its normalized sum of the near light. The lobe's w stays the normalized sum of the transmissions.
- Every entry's w is 1 while the border carries the far light. Without a far store the pass clears all 6,144 bytes, so F = G = 0 and the read's flag `volume.borderLight[0].a` is 0.

### The glossy normalization

The filter's glossy weight per direction is Ω_d · cos_d · cos_d³ = Ω_d cos_d⁴, and the filter divides by the weights' sum. Its continuous form is ∫ L cos⁴ dΩ / ∫ cos⁴ dΩ over the hemisphere. ∫ cos⁴ dΩ = 2π ∫₀¹ μ⁴ dμ = 2π / 5. So G = Σ L cos⁴ dΩ / (2π / 5), and a uniform L gives L.

### The sign

The filter takes the cosine `dot(-normalize(step), n)`: the source of the direction, from which its light arrives. A far store texel at direction w from the eye sends its light toward the eye from w. So the cosine is w · n. `AFarPanelAboveTheEyeLightsTheUpwardLobeAndNotTheDownwardOne` puts a panel 15 m above the eye: the upward lobe (lobe 2) reads 1.47 against E = 1.4695, and the downward lobe 0.0001136, the stars alone.

### The buffer

The far lobes take 32 × 12 × 16 = 6,144 bytes at 57,105,792, where the 512 bytes of the cone means were. The border taps, the buffer's last region, move from 57,106,304 to 57,111,936. No region before them moves, so the bins' fixed offset 16,155,712 (`LightBins` in `volume.glsl`) stays correct. The buffer grows from 57,298,208 to 57,303,840 bytes.

## The eye's lobe over E

E is the far store's exact cosine mean for the normal, by each texel's exact solid angle, with the stars' mean on its sky texels (computed on the CPU). The lobe is the eye cell's filtered lobe on the finest grid, read by `volumeLobes`' n² blend for the tilted normal. Both columns come from `FarLightByDirectionTests` (TERTIUS_VOLUME_REPORT), run on e71cbdd94 and on this branch on aleph, 2026-12-09.

| Layout | Up | Tilted 39° | +x | +z | Down |
|---|---|---|---|---|---|
| Ring, −4° to 12°, 14 m out | 3.548 → 1.000 | 1.148 → 0.733 | 0.948 → 1.000 | 0.948 → 1.000 | 10.490 → 1.000 |
| Low band, 2° to 9.7° | 2.654 → 1.000 | 1.230 → 0.787 | 0.951 → 1.000 | 0.951 → 1.000 | (stars) |
| High band, 10° to 30° | 1.053 → 1.000 | 0.953 → 0.931 | 0.976 → 1.000 | 0.976 → 1.000 | (stars) |
| One 6 m panel at 45° toward +z | 0.847 → 1.000 | 0.771 → 0.813 | 3.425 → 1.000 | 0.847 → 1.000 | (stars) |
| Ring over a floor 1.7 m down | 3.548 → 1.000 | 1.042 → 0.621 | 0.758 → 0.799 | 0.758 → 0.799 | 2.071 → 0.197 |
| High band over the floor | 1.053 → 1.000 | 0.953 → 0.931 | 0.976 → 1.000 | 0.976 → 1.000 | (dark) |
| Panel at 45° over the floor | 0.847 → 1.000 | 0.771 → 0.813 | 3.428 → 1.000 | 0.847 → 1.000 | (dark) |
| Low band, roof 2.5 m, floor | 1.077 → 0.406 | 0.504 → 0.325 | 0.396 → 0.416 | 0.396 → 0.416 | (dark) |
| Low band, roof 3.5 m, floor | 1.905 → 0.718 | 0.886 → 0.569 | 0.690 → 0.726 | 0.690 → 0.726 | (dark) |
| Low band, roof 5 m, floor | 2.405 → 0.906 | 1.116 → 0.715 | 0.866 → 0.910 | 0.866 → 0.910 | (dark) |

The head's open-space values match #204's (3.45, 2.58, 0.83, 3.36) to within 3%: the layouts are the same, and this test reads the GPU's own lobe, not a CPU quadrature.

What moved:

- In open space every axis lobe equals E (1.000). The quadrature's error is gone.
- The tilted normal reads the n² blend of three axis lobes. That blend is a property of the reader, not of the far lobes. With exact axis lobes it reads 0.73 to 0.93 of the exact tilted E. The head's 1.15 and 1.23 came from the up lobe's excess.
- Over the floor and under the roof the lobes fall short of E. The cause is the transmission, not the far lobes. T_d is the share of the one line along d's source, and it counts for the whole cone. The nearest lines to the band rise or fall 17.5° (the tilted sources) and 35.3° (the diagonal ones). Under a roof 2.5 m up that reaches 10 m out, the rising lines meet the roof at 7.9 m, and the falling lines meet the floor at 5.4 m. So every cone that holds the band has T = 0, although the eye sees the band below the roof's edge. The ring over the floor loses its part below the horizon the same way (+x 0.799).
- The lobes never exceed E (at most 1.000 in every row), because every T_d lies between 0 and 1. `OverAFloorAndUnderARoofTheEyesLobeForEachAxisTakesNoMoreThanTheFarStoresCosineMean` asserts it. #204's lower bound of 0.8 holds in open space but not under the roof at 2.5 and 3.5 m.

## Cost

`tools/ab-timing/ab_run.sh`, 5 interleaved runs per tree at 1920 × 1080, exclusive GPU lock, aleph (RX 9060 XT, RADV). head = e71cbdd94, exact = fbaaa8018. `ab_report.py --base head --passes 40`.

| Scene (script) | Frame span, head → exact (ms) | Light volume pass, head → exact (ms) |
|---|---|---|
| Deck (`temporal-upscale-timing`) | 6.991 → 6.928 (−0.063, within the noise: head's spread 0.305) | 0.957 → 0.963 (+0.006) |
| Cabin (`ter-kh4g-cabin-timing`) | 7.981 → 7.953 (−0.028, within the noise) | 1.368 → 1.368 (+0.001) |
| Crowd (`ter-kh4g-crowd-timing`) | 7.056 → 7.070 (+0.015, within the noise) | 1.094 → 1.105 (+0.011) |

The border pass now does six sums per texel instead of one, and the filter reads one more vec4 per direction and lobe. Neither shows above the runs' spread.
