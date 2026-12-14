# #99: a bright strip a few texels wide decides an environment map's diffuse light

Terms used here:

- The near map: the environment map of the camera's own frame. On this walk it is map 3 of 4 served maps.
- The irradiance cube: the map's diffuse light, 16 × 16 texels per face. Its source is the map's eye-independent light (diffuse reflection and glow) at the level of 32 texels per face, 6,144 texels for six faces.
- D(axis): the diffuse light that the irradiance cube gives a surface whose normal points along that axis of the map, in scene radiance, W/(m²·sr). D(+Z) is the issue's "+Z irradiance".
- The settled control: every face of every map drawn on every draw, with a blend of one draw (research switch `TERTIUS_FORCE_REFRESH=1`). Main draws one face per draw and eases each new capture in over one turn of the faces.
- A step: the change of a value between two neighbor frames of the walk.

## 1. Where the cause lives, and who reads the cube

The capture still has the cause. A strip of bright texels 1 to 3 texels wide still carries most of D on this walk, and the strip's texels switch as the eye moves 5 cm (section 2A). Commit 03b7aa31e (#74) removed only the measured case: the Sun's highlight on the yard's ground. The strips left are diffuse light (section 2A).

The readers of the irradiance cube on main `24ac4fbe9` (`environmentIrradianceMap`, binding 14, through `environmentDiffuse`, `environmentDiffuseInMapAxes` and `environmentMeanRadiance` in `src/Tertius.Rendering/Shaders/environment.glsl`):

| Reader | Code path | In a default frame? |
|---|---|---|
| Glass | `transparent.frag` → `lobesRadiance` → `ambientLight` → `ambientTerms` → `environmentAmbient` (`lighting.glsl:579`, D at the normal) | Yes, where glass is drawn |
| Hair fringes | `fringe.frag`, the same path | Yes, where fringes are drawn |
| The impostor capture | `impostor_capture.frag`, the same path; the CPU's `IrradianceReading` (`EnvironmentMap.Collect`) also feeds an impostor's signature | Only where impostors are captured. Headless runs have impostors off (PR #231) |
| Lit puffs | `puff.vert:43` → `scatteredLight` → `environmentMeanRadiance` (`lighting.glsl:887`): the mean of the cube's last level over every direction | Yes, where puffs are drawn. A strip of a few texels moves this mean far less than D at one axis |
| The closed form, `temporal.glsl:104` | `closedFormScene` reads `environmentDiffuse(s.map, s.normal)`. Its only engine caller is `sceneIndirectLight` (`screen_probe_light.glsl:42`), and only when `!screenProbesOn()`. Through it the composite (`composite_pass.glsl:100`), the screen tracer's leaving light (`screen_trace.glsl:464`) and the accumulation (`accumulate_temporal.comp:676`) read the cube | No. Only with `TERTIUS_SCREEN_PROBES=0`. `closedForm` (`temporal.glsl:120`) has no engine caller. Only the test shader `tests/Tertius.Rendering.Tests/Shaders/hit_light_closed_probe.comp` calls it |

Not readers: the screen probes and the hash grid cache. Their rays that leave the ray scene read `missRadiance` (`ray_hit.glsl:250`), which under the map is `skyRadiance(direction) + starMeanRadiance(direction)`. `environmentAroundReflection`, which the triage comment of 2026-12-11 named, no longer exists on main.

## 2. Measurements on main

Research build: two commits on `24ac4fbe9` in `/home/alexis/.t3/worktrees/tertius/triage-99-dump`, not pushed, not for merge.

- `7af7528be` adds `TERTIUS_FORCE_REFRESH=1` (the settled control) and `TERTIUS_DUMP_IRRADIANCE=<file>`. The second switch writes, for each drawn frame, the mean of each face of the last level (2 × 2) of every map's irradiance cube.
- `abf6871ec` also writes `<file>.source`: the near map's six faces of eye-independent light at the 32-texel source level, for each drawn frame.

The walk: the #74 corridor walk (`docs/research/volume-cell-limits/layer-trial/measurements/video/cockpit-video.json`, scene `demo-surface`, follow camera, one tick and one capture per frame for ticks 1132 to 1311) without its dump steps, at 1920 × 1080 and the render scale of 2/3, with the art (`TERTIUS_CONTENT_ROOT=/home/alexis/Development/tertius/content`). The script is `/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-7201d491-618d282af5095afe/d1389768-df38-44b2-bd66-2a042d086978/scratchpad/99/corridor-walk.json`. On today's main the camera follows the person along the boarding corridor toward the shuttle's sunlit cockpit.

Exposure: held at 1.963 stops. That is the median of main's own auto exposure over this walk, which runs from 2.09 to 1.75 stops. The issue's 2.4775 stops clips the corridor's far end on today's main.

Commands (each under `tools/gpu-lock.sh --shared`, inside `nix develop`):

```bash
TERTIUS_DUMP_IRRADIANCE=<out>/irradiance.txt [TERTIUS_FORCE_REFRESH=1] [TERTIUS_SCREEN_PROBES=0] \
  src/Tertius.Demo/bin/publish/Tertius.Demo --script corridor-walk.json --headless --out <out>/frames \
  --size 1920x1080 --exposure 1.963
```

Two runs of the same build give the same dump to the byte, so the runs are deterministic on aleph.

### 2A. The capture, in the settled control

D(+Z) recomputed from the source texels (solid angle times cosine), over the 180 frames:

| Measure | The issue (main `77e7203f6`, 2026-11-30) | Main `24ac4fbe9` |
|---|---|---|
| D(+Z) | 1.0 to 2.1 | 0.056 to 0.26, mean 0.172 |
| Largest step of D(+Z) | +0.612 (frame 112 to 113), +46 % | +0.046 (frame 49 to 50, 0.1435 to 0.1895), +32 % |
| Steps of D(+Z) over 10 % | at frames 84, 109 and 113 | 47 of 179; median step 5.2 % |
| Share of D(+Z) in the brightest 1 / 5 / 20 texels | 0.21 to 0.33 / 0.69 to 0.80 / 0.94 to 0.98 | median 0.11 / 0.45 / 0.86, largest 0.21 / 0.58 / 0.95 |
| The change in the 20 texels that change most, of the whole change | +0.491 of +0.501 (frame 84) | +0.147 of +0.145 (frame 50) |

The other axes: D(+X) steps by up to 22 % (frame 82), D(−X) by up to 95 % (frame 94, 0.079 to 0.154), D(+Y) by up to 73 % (frame 130, 0.010 to 0.017), D(−Y) by up to 14 %, D(−Z) by up to 13 %. The irradiance cube's own last level (the first dump) agrees: D(+Z) steps by up to 28 %.

What the strips are, from the texels (no surface record was dumped):

- Frame 50: a strip on face 0 (+X), rows 18 to 23, columns 1 to 3, next to the edge with face 4 (+Z). Its texels are neutral white at 16 to 62 W/(m²·sr), alpha 0 (surfaces, not sky). From frame 49 to 50 its texels rise from 29 to 62. Corridor walls are about 0.1 to 0.3.
- The map's brightest texels are 177.8, on face 5 (−Z, the cockpit). A gray surface of albedo 0.40 in full sun gives 0.40 × 1361 / π = 173. So the strips are most likely sunlit surfaces seen through openings, which cover part of a texel. Their light is diffuse reflection, not a highlight: the source holds no highlights since 03b7aa31e.
- Frame 94: D(−X) doubles because one column of 3 texels on face 1 (−X), rows 11 to 13, column 13, brightens from L 5 to 20 to L 25 to 40. Its color is warm, about (64, 35, 23).

### 2B. The picture, default frame (probes on): control against main

On today's walk the walls do not read the cube. The left wall's steps are the same in the control and in main to two decimals: largest 7.22 levels of 255 at frame 62 in both, and 15 frames of 3 levels or more in both. Those steps come from the camera's move. (Levels are the Rec. 709 luminance of the 8-bit capture.)

The control and main differ by more than 3 levels in some frame in 7.3 % of the pixels. These pixels lie at the corridor's far end, around the sunlit cockpit and under its bloom. On those pixels:

- the mean change between neighbor frames is 6.90 levels in the control and 6.93 in main;
- in no frame does the control's mean change exceed main's by more than 0.5 level (largest excess 0.40 at frame 80);
- the largest change of their mean level is 3.41 levels in the control and 3.66 in main, both at frame 82.

So the cube's steps of up to 32 % do not show in the default picture of this walk.

### 2C. The picture with `TERTIUS_SCREEN_PROBES=0`: control against main

With the probes off, every opaque surface reads the cube, and the fault shows:

| | Settled control | Main |
|---|---|---|
| Left wall, largest step | 11.09 levels (frame 62) | 4.01 levels |
| Left wall, frames with a step of 3 levels or more | 51 | 2 |
| Right wall, largest step | 18.03 levels (frame 94) | 5.50 levels |
| Right wall, frames with a step of 3 levels or more | 72 | 12 |
| Whole frame, largest step | 5.73 levels (frame 126) | 1.71 levels |

- In the control, the left wall's steps follow D(+X) (correlation of the steps 0.91) and the right wall's follow D(−X) (0.92). At frames 49 and 50 the left wall steps −8.35 and +7.82 levels, with the strip of section 2A.
- Main's walls step less because the ease spreads each capture over one turn. Main then holds a level that differs from the control's by 11.9 levels in the mean over the frame, which is the map's lag.
- On this walk the left wall follows D(+X), not D(+Z) as in the issue. The map's axes and the walk's path changed since then. The fault is the same.

## 3. Proposed verdict: close

- 03b7aa31e (#74) removed the measured cause, the Sun's highlight. The steps at frames 84, 109 and 113 are gone: D(+Z) now changes there by −7.5 %, −1.5 % and −1.0 %, in the dump of the cube's own last level.
- Since #253 (PR #259) no opaque surface reads the cube in a default frame. Measured on the issue's own walk, the settled control and main show the same picture except at the far end, and there the control steps no more than main.
- The class that the issue kept open (small bright surfaces that are not highlights) is real in the capture: D(+Z) steps by up to 32 % in the settled control, and 20 of 6,144 texels carry a median 86 % of it. It shows only with `TERTIUS_SCREEN_PROBES=0`, a debug switch. Its other readers (glass, fringes, puffs) cover few pixels, and this walk shows no step there.
- #261 makes the maps hold only the sky. That removes every surface from the source, so no strip of a surface can decide D. A fix inside the capture (repair classes 2 and 3 of the issue) would be work that #261 throws away.

If the lead prefers to keep a record open until #261 lands, the alternative is: keep #99 open, blocked by #261, with section 2 as its new Actual. I do not recommend it. The class has no visible case in a default frame, and #261 carries the fix.

Suggested follow-up for the lead (no new issue): one line on #261 that names this walk as a check. With `TERTIUS_SCREEN_PROBES=0` and every face drawn on every draw, the corridor's walls must not step with the map's strips (on main today the left wall steps 11.09 levels and the right wall 18.03).

## 4. Draft closing comment

> Measured again on main `24ac4fbe9` on the issue's own corridor walk (#74's script, scene `demo-surface`, ticks 1132 to 1311). The settings were 1920 × 1080, the render scale of 2/3, and the exposure held at 1.963 stops, which is the median of main's own auto exposure on this walk. A research build (not merged) added the settled control (every face of every map drawn on every draw) and a dump of the near map's source texels.
>
> **The measured cause is gone.** 03b7aa31e (#74) sums only the eye-independent light (diffuse reflection and glow) into the map's diffuse light, so the Sun's highlight on the yard's ground no longer enters it. D(+Z), the near map's diffuse light toward +Z, is now 0.06 to 0.26 W/(m²·sr), against 1.0 to 2.1 before. At frames 84, 109 and 113 it changes by −7.5 %, −1.5 % and −1.0 %.
>
> **The class is still in the capture.** In the settled control, D(+Z) still steps by up to 32 % between two frames (frame 49 to 50). The 20 brightest of the source's 6,144 texels carry a median 86 % of it. The bright texels are thin strips, 1 to 3 texels wide, of sunlit surfaces seen through openings (16 to 62 W/(m²·sr), against about 0.2 for the corridor's walls). They are diffuse light, not highlights.
>
> **The default picture does not show it.** Since #253 the walls take their diffuse light from the screen probes, not from the irradiance cube. On this walk the settled control and main give the walls the same steps to two decimals. The two pictures differ only at the far end of the corridor (7.3 % of the pixels, under the cockpit's bloom). There the control changes between frames by 6.90 levels in the mean and main by 6.93.
>
> **With `TERTIUS_SCREEN_PROBES=0` it shows.** Every opaque surface then reads the cube. The settled control's left wall steps by up to 11.09 levels of 255, and its right wall by up to 18.03.
>
> The cube's readers in a default frame are now glass, hair fringes and lit puffs (`environmentAmbient` and `environmentMeanRadiance`). The probes-off closed form reads it too. #261 makes the maps hold only the sky, which removes the cause for all of them. A fix inside the capture would be work that #261 throws away.
>
> Closing: the measured fault is fixed, and the rest of its class is #261's.

## 5. Pictures

- `/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-7201d491-618d282af5095afe/d1389768-df38-44b2-bd66-2a042d086978/scratchpad/99/corridor-settled-probes-on-vs-off.mp4`: the corridor walk at game speed (60 frames per second), both sides in the settled control, held at 1.963 stops. Left: probes on (the default). Right: `TERTIUS_SCREEN_PROBES=0`, where the walls read the cube and flicker. This is not a main-against-fix video: no fix exists.
- The numbers: in `/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-7201d491-618d282af5095afe/d1389768-df38-44b2-bd66-2a042d086978/scratchpad/99/`, `control2-source.txt` (D per axis and the top-texel shares, per frame), `compare2.txt` and `compare-off.txt` (per-frame picture steps), `maskstep.out`, `toptex.out` and `toptex2.out` (the brightest texels), and the analysis scripts in `py/`.
