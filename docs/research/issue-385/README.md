# Issue #385: Reflected history place where the hit holds

Issue #385 closes as research without merging PR #386. Holding the reflected reprojection place over several frames cuts the doorway foot's grain and walk spread by more than half, and a radiance-band hold rule removes the diagonal lag trail above the contact row at `+0.000 ms` pass cost. However, no variant cleared the un-narrowed bare-cube and overhead-lit non-emitting white-cube bars at the same time (`SmearOf`, `DarkShardsOf`, and no blocky streak edge), because the light-weighted borrowed-ray hit distance (`lightHitDistanceOf`) creates a 1-pixel footprint cliff on small bright props while reverting to own-ray hit distance introduces dark shard notches.

All measurements ran on `aleph` (AMD Radeon RX 9060 XT, RADV Mesa Vulkan) against `main` `21891928a` (earlier localization sweeps ran against `661ae5f06` and `21891928a` after `#369` merged light-holding bulbs).

## 1. Starting point and baseline (`N = 16`)

Issue #290's variant V placed the temporal reflection history using the light-weighted hit distance of the resolve's borrowed rays (`lightHitDistanceOf`, smoothed over the 3x3 edge-stopped filter in `filteredSampleAt`) and gave the reflected place the whole history where its taps agreed on the hit distance. Issue #385 added a per-pixel hold counter (`TrustedHitFrames = 16`) stored at the surface place so one frame's noisy agreement does not flip a pixel immediately.

On the doorway walk where the two flanking lamps hold real lights (`#369`, `R385_LAMP_LIGHTS=1`, five noise seeds `0, 37, 101, 211, 503`):

| Measure (5-seed mean, light-holding lamps) | `main` | `N = 16` |
|---|---|---|
| Doorway walk spread at `r = 0.20 / 0.25 / 0.30` | `0.0149 / 0.0089 / 0.0056` | `0.0061 / 0.0034 / 0.0030` |
| Foot grain at `r = 0.20` (5-seed range) | `0.0117` to `0.0124` | `0.0044` to `0.0050` |
| Walked dark shards at `r = 0.20 / 0.25 / 0.30` | `0.2 / 0.2 / 0` | `0 / 0 / 0` |
| Walked dark shards at `r = 0.10` (lamp / doorway / total, bound `83`) | `0.60 / 5.00 / 5.60` | `0.60 / 8.20 / 8.80` |

![light-holding lamps crops at r=0.20](media/crops-lamps-r020.png)

![0.10 shards on light-holding-lamp walk](media/shards-lamps-r010.png)

On the bare-cube doorway walk (five seeds), `N = 16` dropped `r = 0.10` walked shards from V's `94.4` to `21.6`, but failed two hard bars:
- Walked shards at `r = 0.20` rose from `5.4` (`bound 6.55`) to `10.0` (`10.8` with zero hold rule, `fit only`).
- Smear above the contact rows at `r = 0.20` rose from `0.022` on `main` to `0.035..0.039`, drawing a diagonal comet tail toward the doorway because `sameHit` compares scalar distances only and the cubes sit close to the back wall.

![bare cubes crops at r=0.20](media/crops-bare-r020.png)

`RoughReflectionEdgeTests` (3 of 3) and `ProbeHistoryRenderTests` (16 of 16) passed on `N = 16` at all five seeds (`19 of 19`).

## 2. Production films and boil heatmaps

All three production films (`deck`, `exit-cabin`, `orbit-cabin`) ran 180 frames at `1280 x 720` with cooked content on `main` (`21891928a`), `N = 16`, and a second `main` control (control matched `main` with `0/180` changed frames on every film). Each boil heatmap shows the middle frame on top and the pixel-by-pixel RMS deviation of the 3x3 blurred sRGB display luminance (`0..255` levels) from its centered 31-frame running mean below, on one shared scale where brighter pixels boil more.

| Film or still sequence | Changed frames (`N=16` vs `main`, `max > 1` level) | Max / mean abs diff (levels) | Boil mean (share of level): `main` / `N=16` / `control` | Boil p99 (levels): `main` / `N=16` / `control` | Boil max (levels): `main` / `N=16` / `control` |
|---|---|---|---|---|---|
| `deck` (180 frames) | `180/180` (`180`) | `109.0` / `0.265` | `0.0048` / `0.0048` / `0.0048` | `9.27` / `9.27` / `9.27` | `49.4` / `49.5` / `49.4` |
| `exit-cabin` (180 frames) | `1/180` (`0`) | `1.0` / `0.000` | `0.0189` / `0.0189` / `0.0189` | `15.56` / `15.56` / `15.56` | `39.9` / `39.9` / `39.9` |
| `orbit-cabin` (180 frames) | `180/180` (`178`) | `156.0` / `1.103` | `0.0310` / `0.0309` / `0.0310` | `34.09` / `34.14` / `34.09` | `44.6` / `44.1` / `44.6` |
| Light-holding lamps floor (`r = 0.20`, 90 still frames) | still sequence | n/a | `0.0013` / `0.0013` / n/a | `0.57` / `0.57` / n/a | `4.7` / `4.7` / n/a |
| Lit white cubes floor (`r = 0.20`, 90 still frames) | still sequence | n/a | `0.0032` / `0.0031` / n/a | `1.62` / `1.62` / n/a | `11.1` / `11.1` / n/a |

1:1 amplified difference crops on `deck` (`deck-000179.png`, patch mean `0.79` levels) and `orbit-cabin` floor (`walk-000137.png`, patch max `8` levels, mean `1.70` levels) show smooth reflection shifts with no new grain or trails.

![deck boil map](media/boil-deck.png)

![exit-cabin boil map](media/boil-exit-cabin.png)

![orbit-cabin boil map](media/boil-orbit-cabin.png)

![light-holding lamps boil map](media/boil-lamps-floor.png)

![lit white cubes boil map](media/boil-lit-floor.png)

![deck 1:1 diff crop](media/diff-deck-crop.png)

![orbit-cabin floor 1:1 diff crop](media/diff-orbit-cabin-floor-crop.png)

## 3. Deck cost A/B and packed `R32G32Sfloat` counter slot

Interleaved 3-way deck A/B (`scripts/temporal-upscale-timing.json`, `1920 x 1080` at `2/3` render scale, cooked content, 5 runs each, exclusive GPU lock, zero clock dips, full output in `ab-3way-report.txt`):

| Variant | Noise history format (bytes per texel) | Frame span without capture (ms, 5 runs) | Median (ms) | Delta vs `main` | `accumulate indirect specular` (ms, 5 runs) | `screen trace resolve` median (ms) |
|---|---|---|---|---|---|---|
| `main` (`21891928a`) | `R32G32Sfloat` (8 B) | `8.650, 8.703, 8.586, 8.653, 8.637` | `8.650` | baseline | `0.133, 0.133, 0.133, 0.133, 0.133` (`0.133`) | `0.217` |
| `rgba32f` (`N = 16`) | `R32G32B32A32Sfloat` (16 B) | `8.653, 8.630, 8.670, 8.680, 8.667` | `8.667` | `+0.017 ms` (`+0.2%`) | `0.153, 0.153, 0.153, 0.153, 0.153` (`0.153`, `+0.020 ms`) | `0.218` |
| `rg32f` (`N = 16`, packed) | `R32G32Sfloat` (8 B) | `8.624, 8.621, 8.665, 8.671, 8.636` | `8.636` | `-0.014 ms` (`-0.2%`) | `0.133, 0.133, 0.133, 0.133, 0.133` (`0.133`, `+0.000 ms`) | `0.219` |

Widening `noiseHistory` from `R32G32Sfloat` (8 B) to `R32G32B32A32Sfloat` (16 B) added `+0.020 ms` to `accumulate indirect specular` and failed the `+0.01 ms` budget. Packing both `sinceMotion` and `heldFrames` into `g` as one exact `float32` integer (`max magnitude = 8,356,096 < 2^24`), unpacked per tap before bilinear weighting, removed the entire pass cost:

```glsl
const float HeldPackScale = 16.0;
const float HeldPackBase = 512.0;
const float SincePackScale = 64.0;

float packNoiseCounts(float sinceMotion, float heldFrames)
{
    float qSince = round(abs(sinceMotion) * SincePackScale);
    float qHeld = round(clamp(heldFrames, 0.0, 31.0) * HeldPackScale);
    float magnitude = qSince * HeldPackBase + qHeld;
    return sinceMotion < 0.0 ? -magnitude : magnitude;
}

vec4 unpackNoise(vec2 raw)
{
    float a = abs(raw.g);
    float qHeld = mod(a, HeldPackBase);
    float since = (raw.g < 0.0 ? -1.0 : 1.0) * ((a - qHeld) / (HeldPackBase * SincePackScale));
    return vec4(raw.r, since, qHeld / HeldPackScale, 0.0);
}
```

where
- `sinceMotion` = frames since motion started in `[0, 255]`, or `-1 - frames` in `[-5, -1]` during a moved-hit hold.
- `heldFrames` = frames for which the reflected place's hit has held at the pixel, in `[0, 16]`.
- `SincePackScale` = fixed-point steps per frame for `sinceMotion` (`64`).
- `HeldPackScale` = fixed-point steps per frame for `heldFrames` (`16`).
- `HeldPackBase` = radix (`512`) separating the `heldFrames` digits (`0..496`) from the `sinceMotion` digits in `g`.
- `raw` = the two `float32` channels (`r` smoothed spread, `g` packed counts) read per tap from `lastNoise`.

## 4. Non-emitting lit white cubes (front-lit vs overhead-lit)

The rule from `#369` covers small bright emitters, not small non-emitting props lit brightly by the sun or a spot. To test production content honestly, the two bare cubes were replaced by non-emitting white cubes (`0.15 m`, `0.9` albedo, `0.6` roughness):

1. Front-mounted spotlight (`center + (0, 0.3, 1.0)`, `12.3 W`, front-face radiance `50.23` against bare `40.01`): left the side faces 10x to 100x darker and the back face at `0`, so the above-contact diagonal trail vanished for the wrong reason (`+0.0026` vs `+0.0027` at `r = 0.20`). Even on the lit front face, `N = 16` doubled walked shards at `r = 0.20` (`5.8` to `11.2`), quadrupled them at `r = 0.10` (`2.6` to `11.2`), extended the vertical tail below the still bottom (`-0.0134` to `+0.0140`), and drew a visible stair-stepped blocky lower-inner edge on each cube's streak.
2. Overhead-angled paired spotlights (`center + (±0.45, +0.55, ±0.45)`, `7°` inner and `10°` outer cone, `14.0 W` each): lit all five exposed faces brightly with no floor spill behind the cubes (`inward_floor_max = 0.005` left, `0.002` right, matching bare cubes). On `main`, the overhead-lit white cube matched the bare cube on `SmearOf` (`+0.0253` against `+0.0237`, `above` `+0.0190` against `+0.0228`).

![front-lit white cubes crops r=0.20](media/crops-lit-r51.png)

![front-lit white cubes walk frames r=0.20](media/walk-lit-r51-frames.png)

![overhead-lit white cubes calibration on main](media/overhead_cal.png)

## 5. Bounded hold-rule fix round (`V1`, `V2`, `V3`)

Three variants ran on the packed `R32G32Sfloat` base at `seed 0`, roughness `0.20`, on both bare cubes and overhead-lit white cubes:
- `V1`: `TrustedHitFrames = 16` gated by `bandShare`, comparing `lastSlowAt(reflected)` against the current 3x3 spread box around `filtered.light`.
- `V2`: `TrustedHitFrames = 4` with `bandShare` and edge-stopped `luminance(filtered.light)` replacing un-edge-stopped `meanSampleLuminance` in `fitShare`.
- `V3`: `V2` hold rule with `main`'s own-ray hit distance in `screen_trace_resolve.comp`, isolating `lightHitDistanceOf`.

The radiance-band hold rule in `V1` and `V2`:

```glsl
float sameShare = sameHitShare(reflected, hitDistance);
float bandScale = max(placeBand.y, 1e-5 * max(placeBand.x, 1.0));
float bandShare = clamp(2.0 - abs(reflectedLum - placeBand.x) / bandScale, 0.0, 1.0);
float agreement = sameShare * bandShare;
places.heldFrames = heldFramesOf(agreement, lastNoiseAt(surface).b);
float trust = clamp((places.heldFrames - 1.0) / (TrustedHitFrames - 1.0), 0.0, 1.0);
places.secondShare = mix(places.secondShare, 1.0, agreement * trust);
```

where
- `placeBand.x` = `luminance(filtered.light)`, the 3x3 edge-stopped neighborhood luminance, in scene radiance.
- `placeBand.y` = `parameters.spreadSigmas * filtered.spread + abs(dot(frame.renderParams.yz, filtered.gradient))`, the spread-box half-width, in scene radiance.
- `reflectedLum` = `luminance(lastSlowAt(reflected).rgb)`, the reprojected slow history luminance at the reflected place, in scene radiance.
- `bandShare` = radiance agreement in `[0, 1]`, equal to `1` inside `1x` the spread-box half-width and falling linearly to `0` at `2x`.
- `sameShare` = share of the reflected place's tap weight whose stored hit distance passes `sameHit`.
- `agreement` = product `sameShare * bandShare`.
- `TrustedHitFrames` = frames required for full trust (`16` in `V1`, `4` in `V2` and `V3`).

| Variant (`seed 0`, `r = 0.20`) | Scene | `footGrain` | Walked shards (lamp / doorway / total) | Smear total | Smear above | Smear beside | Smear below | Doorway whole vs still |
|---|---|---|---|---|---|---|---|---|
| `main` (`21891928a`) | bare | `0.0117` | `8 / 0 / 8` (5-seed `5.4`) | `+0.0237` | `+0.0228` | `+0.0137` | `-0.0128` | `+0.0370` |
| `fit only` (zero hold) | bare | `0.0119` | `8 / 0 / 8` (5-seed `10.8`) | `+0.0533` | `+0.0155` | `+0.014` | `+0.023` | `+0.051` |
| `N = 16` (prior) | bare | `0.0047` | `7 / 0 / 7` (5-seed `10.0`) | `+0.0758` | `+0.0358` | `+0.020` | `+0.018` | `+0.012` |
| `V1` (`N = 16` + band) | bare | `0.0051` | `7 / 0 / 7` | `+0.0505` | `+0.0154` | `+0.0139` | `+0.0212` | `+0.0215` |
| `V2` (`N = 4` + band + `filtered`) | bare | `0.0048` | `7 / 0 / 7` | `+0.0490` | `+0.0154` | `+0.0137` | `+0.0199` | `+0.0164` |
| `V3` (own-ray dist + `V2`) | bare | `0.0053` | `17 / 0 / 17` | `+0.0111` | `+0.0161` | `+0.0119` | `-0.0169` | `+0.0187` |
| `main` (`21891928a`) | overhead | `0.0117` | `6 / 0 / 6` | `+0.0253` | `+0.0190` | `+0.0143` | `-0.0080` | `+0.0368` |
| `V1` (`N = 16` + band) | overhead | `0.0051` | `5 / 0 / 5` | `+0.0516` | `+0.0138` | `+0.0148` | `+0.0230` | `+0.0213` |
| `V2` (`N = 4` + band + `filtered`) | overhead | `0.0048` | `5 / 0 / 5` | `+0.0505` | `+0.0138` | `+0.0148` | `+0.0219` | `+0.0162` |
| `V3` (own-ray dist + `V2`) | overhead | `0.0053` | `13 / 0 / 13` | `+0.0143` | `+0.0145` | `+0.0117` | `-0.0118` | `+0.0184` |

![V1, V2, V3 comparison crops](media/v123_crops.png)

Diagnosis:
- The radiance-band hold rule (`V1`, `V2`) solved the above-contact diagonal trail (`smear above` fell below `main` on both scenes) while preserving the doorway foot improvement (`0.0117` to `0.0048`).
- The blocky outer edge (`x = 190 -> 191` jumping `0.02 -> 1.36..1.60` against `still`'s `0.07 -> 0.53`) and `below` smear overshoot (`+0.020..+0.023`) come from `lightHitDistanceOf`, which drops all dark miss rays (`95%` to `99%` of the GGX lobe in the glossy tail) and stamps `d_cube` across the entire borrowed-ray plus 3x3 footprint up to a 1-pixel cutoff. Even `fit only` with zero hold rule already fails `SmearOf` (`+0.0533` vs `+0.0241`) and 5-seed shards (`10.8` vs `6.55`).
- Reverting to `main`'s own-ray hit distance (`V3`) removes the cliff and halves `SmearOf` (`+0.0111` bare, `+0.0143` overhead) while keeping `footGrain = 0.0053`, but adjacent pixels flip between `d_cube` and `0` (miss) where only ~`3%` of own rays hit the cube, cutting dark notches in the tail and doubling walked shards (`17` vs `8` bare, `13` vs `6` overhead).

## 6. Final bounded hit-weight gating check (`C1`, `C2`)

To test whether weighting the reflected place by the share of lobe ray weight `hitShare = Σ_{hit, brings, light > 0} ω / Σ ω` resolves both sides, `screen_trace_resolve.comp` packed `hitShare` into `specularSpread.g` at zero extra bandwidth (`-1` untraced, `[0, 1]` unmoved, `[2, 3]` as `2 + hitShare` moved) and `filteredSampleAt` averaged it over the 3x3 filter.

Measured 3x3 `hitShare` at walk frame 79 (`seed 0`, `r = 0.20`):
- Doorway foot (`x = 315..325` mean): `0.934` at `y = 260`, `0.825` at `y = 270`, `0.529` at `y = 280`, `0.266` at `y = 290`, `0.145` at `y = 300`, `0.055` at `y = 310`.
- Left cube glossy tail (`x = 194` center): `0.55` at `y = 178`, `0.24` at `y = 181`, `0.18` at `y = 183`, `0.06` at `y = 185`, `0.03` at `y = 187`, `0.02` at `y = 189`, `0.01` at `y = 191..193`.

Two formulations ran on `V2` + packed `R32G32Sfloat`:
- `C1` (`hitShare` gates `secondShare` toward `surface`): `lobeShare = smoothstep(0.05, 0.20, filtered.hitShare)`, `agreement = sameShare * bandShare * lobeShare`, `places.secondShare = mix(places.secondShare, 1.0, agreement * trust) * lobeShare`.
- `C2` (`hitShare` tapers parallax toward `d = 0`): `lobeShare = smoothstep(0.05, 0.25, filtered.hitShare)`, `placeDistance = (filtered.hitDistance > 0.0 && lobeShare > 1e-4) ? filtered.hitDistance / lobeShare : 0.0`, `agreement = sameShare * bandShare * lobeShare`, `places.secondShare = mix(places.secondShare, 1.0, agreement * trust)`.

| Variant (`seed 0`, `r = 0.20`) | Scene | `footGrain` (`<= 0.006`) | Walked shards (`<= main`) | Smear total (`<= +0.0241`) | Smear above | Smear beside | Smear below | Doorway whole vs still | Blocky edge |
|---|---|---|---|---|---|---|---|---|---|
| `main` (`21891928a`) | bare | `0.0117` | `8` | `+0.0237` | `+0.0228` | `+0.0137` | `-0.0128` | `+0.0370` | none |
| `C1` (`hitShare -> surface`) | bare | `0.0053` | `0` | `+0.0557` | `+0.0051` | `+0.0146` | `+0.0360` | `+0.0333` | none |
| `C2` (`hitShare -> parallax`) | bare | `0.0052` | `10` | `+0.0215` | `+0.0192` | `+0.0141` | `-0.0118` | `+0.0191` | none |
| `main` (`21891928a`) | overhead | `0.0117` | `6` | `+0.0253` | `+0.0190` | `+0.0143` | `-0.0080` | `+0.0368` | none |
| `C1` (`hitShare -> surface`) | overhead | `0.0053` | `0` | `+0.0573` | `+0.0038` | `+0.0158` | `+0.0377` | `+0.0330` | none |
| `C2` (`hitShare -> parallax`) | overhead | `0.0052` | `11` | `+0.0242` | `+0.0174` | `+0.0141` | `-0.0073` | `+0.0189` | none |

![C1 and C2 comparison crops](media/c12_crops.png)

Why both missed the strict bar:
- `C1` removed the blocky edge, dropped walked shards to `0`, and cut `above` smear 4.5x (`+0.0051` / `+0.0038`), but forcing `secondShare -> 0` lets `surfacePlace` advect upper-streak light outward and downward faster than the cube moves (`y = 183, x = 189..190` jumps to `0.55, 1.10` against `still`'s `0.03, 0.11`), pushing `smear below` to `+0.0360 / +0.0377` and `smear total` to `+0.0557 / +0.0573`.
- `C2` fixed the `below` overshoot and blocky edge (`+0.0215` bare, `+0.0242` overhead), but tapering `placeDistance` toward infinity over `hitShare in [0.05, 0.25]` gives neighboring rows different parallax velocities across `y = 181..185`, raising walked shards above `main` (`10` vs `8` bare, `11` vs `6` overhead).

## 7. Reusable findings and patches

Even though `#385` does not ship, four reusable findings stay recorded here:
1. Packing two fixed-point frame counters into `R32G32Sfloat`'s `g` channel keeps `r` at full `float32` and costs `+0.000 ms` on the deck (`patches/c2-rg32f-hitshare-src.patch`).
2. `sampleSpread.g` can carry a `[0, 1]` scalar alongside the untraced/unmoved/moved state at `+0.000 ms` bandwidth (`patches/c2-rg32f-hitshare-src.patch`).
3. Radiance-band gating of `sameHitShare` against the 3x3 spread box cleanly removes depth-ambiguous lag trails without losing the doorway-foot grain win.
4. Overhead paired narrow spotlights (`patches/locate385-overhead-harness.patch`) calibrate non-emitting white cubes to match bare cubes across all five exposed faces without floor spill.

Patches saved under `patches/`:
- `reflected-place-red-tests.patch`: `#385` RED tests (`GlossyFloorRenderTests.ReflectedPlace.cs` and `NoisePhases` updates).
- `n16-rgba32f-src.patch`: initial `N = 16` shader and `TemporalSignal` diff.
- `c2-rg32f-hitshare-src.patch`: final `C2` diff with packed `R32G32Sfloat`, radiance-band hold rule, and zero-bandwidth `sampleSpread.g` `hitShare`.
- `locate385-overhead-harness.patch`: `GlossyFloorRenderTests.Locate385` research harness with overhead-lit white cubes and shard dumps.
