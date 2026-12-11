# Issue #226: the removal of the light volume

The screen probes (#223, the default since #225) gave the diffuse light. The light volume stayed behind `TERTIUS_SCREEN_PROBES=0` for comparisons. This record lists every part of the renderer that read the volume's light or one of its by-products, what each one reads now, and the pictures and times of the change.

## The readers and their replacements

| Reader | What it read from the volume | What it reads now |
|---|---|---|
| The composite's diffuse light | The volume's diffuse light, with the probes off | The probes' light. With the probes off, the environment's closed form. |
| The composite's broad reflection | The local reflection share (#112), which darkened the map's reflection where less light reached the surface than the eye | The probes' share, the same rule with the probes' light as the local light (`screen_probe_integrate.comp`) |
| The screen tracer's leaving light, the light that a reflection ray's hit carries | The volume's diffuse light and the local reflection share, with the probes off. With the probes on, the environment's closed form. | `sceneIndirectLight`, the composite's own function: the probes' light and the probes' share |
| A reflection ray's miss | The volume's transmission along the ray, with the probes off. Nothing with the probes on. | The probes' share at the ray's pixel |
| The far store (`EnvironmentMap.FarLight`) | Only the volume's border read it | Removed, with no replacement |
| The batch's light list | Kept every light whose reach touched the volume's box (also for the probes) | `ScreenProbePass.KeepsLight`: the same box, 9.5 m from the eye along every axis |
| Glass, fringes, puffs, the impostor capture | Nothing. They read the environment's closed form (`environmentAmbient`). | Unchanged |

Before this change, a reflected surface under the probes took the environment's diffuse light while the surface itself took the probes'. The two new tests of `ScreenProbeRenderTests` show the fault in a closed box with a mirror floor: the reflected walls and the missed rays were as bright as the environment makes them, while the walls stayed dark.

## The stills

Each picture has main (15ccf1208) on the left and this branch on the right. All are headless captures of the Release demo at 1920 × 1080 and the fixed render scale of 2/3. A capture freezes the world and draws 32 warm-up frames, so the automatic exposure settles. The caption gives the settled exposure in stops, main then branch.

| Picture | Reader | Exposure (stops) |
|---|---|---|
| `cabin.jpg`, the exit cabin | The composite's diffuse light and broad reflection | 0.629, 0.629 |
| `deck.jpg`, the deck | The same, and the far store, which nothing reads under the probes | −3.302, −3.300 |
| `roughness-row.jpg` | The leaving light (the strips of roughness 0 to 0.4 reflect the brown wall) and the misses (the strips near 0.4) | 4.420, 4.447 |
| `reflections-front.jpg`, `reflections-low.jpg` | The leaving light: the floor reflects the red box and the blue ball | −6.769, −6.763 and −6.663, −6.647 |
| `demo-shuttle.jpg` | Glass | −9.293, −9.293 |
| `puff-yard.jpg` | Puffs | −9.036, −9.036 |
| `cabin-probes-off.jpg`, `deck-probes-off.jpg` | `TERTIUS_SCREEN_PROBES=0`: the volume on main, the environment on the branch | −0.005, −1.403 and −3.226, −3.268 |

The peak signal-to-noise ratio of each pair, in dB, says how much a picture changed: puffs 64.4, glass 55.0, the cabin 49.3, the deck 43.5, the reflections 44.5 and 43.0, the roughness row 36.3, the deck with the probes off 41.9, and the cabin with the probes off 14.6.

- The glass and the puffs do not change, because they never read the volume.
- The roughness row changes most under the default settings. The mirror strips now reflect the brown wall as warm as the wall shows itself, because a hit carries the probes' light. The strips near roughness 0.4 lose some of their gray sheen, because their missed rays now take the probes' share, as their broad reflection already did.
- With the probes off, the cabin takes the environment's light alone. It is flat and brighter than the volume's picture, because the environment's closed form gives every surface the light that reaches the eye, with no shadow of the cabin's own walls. That is the expected picture of the comparison option.
- Impostors do not show in a headless run (`ScriptCommand` turns them off). Their capture reads the environment's closed form, which this change does not touch.

## The time

The GPU frame span without the capture pass, on aleph (RX 9060 XT, RADV), at 1920 × 1080 and 2/3 render scale, 5 interleaved runs of each tree (`tools/ab-timing`). The median of the 5 runs:

| Walk | main, ms | branch, ms | Change, ms | Verdict of `ab_report.py` |
|---|---|---|---|---|
| Exit cabin (`scripts/ter-kh4g-cabin-timing.json`) | 7.654 | 7.603 | −0.051 | The runs overlap: within the noise |
| Deck (`scripts/temporal-upscale-timing.json`) | 7.956 | 7.936 | −0.019 | The runs overlap: within the noise |

The full reports are [timing-exit-cabin.txt](timing-exit-cabin.txt) and [timing-deck.txt](timing-deck.txt). The passes that changed by more than 0.02 ms on both walks:

| Pass | Exit cabin, ms | Deck, ms |
|---|---|---|
| Screen probes (the temporal step and the integration) | 0.255 → 0.181 | 0.252 → 0.178 |
| Composite | 0.266 → 0.202 | 0.250 → 0.189 |
| Leaving light | 0.184 → 0.248 | 0.167 → 0.228 |
| Light pyramid | 0.071 → 0.094 | 0.071 → 0.095 |

The composite no longer reads the volume. The leaving light pass now reads the probes' light at each pixel, so it costs about 0.06 ms more.

A first A/B made the deck 0.123 ms slower than main, outside the noise. Then the probes' history held its light and its frame count in one 32-byte record per pixel, and the leaving light pass read the whole record. The history now keeps the light in one 16-byte `vec4` per pixel and the frame count in its own `float` buffer. That cut the probes' own passes by 0.074 ms and brought both walks to main's time.


## Triage of #99, #44 and #46

The comments on the three issues give the details. None of the three faults came from the light volume, so none closes with it.
