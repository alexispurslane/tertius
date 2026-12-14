# #248 findings: the probes' first bounce on the orbit ceiling

Main 24ac4fbe9, aleph (RX 9060 XT, RADV), 2026-12-13.

## Short answer

The 19% gap does not exist. Two faults in the measurement made it:

1. The probe view (`TERTIUS_PROBE_VIEW=1`) shows the probes' irradiance over π times the pixel's diffuse color, not the irradiance alone. The ceiling's diffuse color is 0.80. #242 compared that view with the trace's E/π directly.
2. The trace (`docs/research/issue-242/scripts/pt.cpp`) stops each path after 8 surfaces (`const int BO=8;`, line 62). The cabin's walls have albedo 0.80, so the paths past 8 surfaces carry 13% of the ceiling's light.

With both corrected, the probes' first bounce on the ceiling (cache off) reads 0.536 against the trace's 0.525 to 0.531: within 2%. The cache-on total reads 1.418 against 1.349: 5.1% over. The floor reads 7.9% over. So the totals now fail the issue's 3% bar from above, and the excess sits in the later bounces.

Terms used below:

- **E/π**: the irradiance E on a surface over π, in W/(m² sr). The trace's `irr` mode gives it. A white surface shows E/π.
- **Probe view**: the image with `TERTIUS_PROBE_VIEW=1`. Each pixel shows `factors.diffuse * indirect.diffuse`, the pixel's diffuse color times the probes' E/π (`composite_pass.glsl` lines 101 and 115 to 116, `temporal.glsl` line 30).
- **Demodulated level**: the probe view's linear patch color divided by the patch's diffuse color per channel, then its luma. It is the probes' E/π.
- **First bounce**: the light whose path meets one surface before it reaches the patch: in the trace, "one surface"; in the engine, the cache off.
- **Later bounces**: all bounces minus the first bounce.

## 1. Where the cause lives

| What | Where | Effect |
|---|---|---|
| The probe view includes the diffuse color | `src/Tertius.Rendering/Shaders/composite_pass.glsl:101` (`vec3 indirectDiffuse = factors.diffuse * indirect.diffuse;`) and `:115-116`; `temporal.glsl:30` (`f.diffuse = lobes.diffuseColor;`). The same code stood at 3a6eeca63, the commit of #242's take. | Every orbit ceiling and floor number in #242's README ("Results", "The orbit cabin") and in #248 is 0.80 times the probes' E/π. #242's README line 7 says "A white surface shows E / π", but the ceiling is not white. |
| The trace caps paths at 8 surfaces | `docs/research/issue-242/scripts/pt.cpp:62` (`const int BO=8;`) | The trace's "all bounces" are low: ceiling 1.171 with 8 surfaces, 1.349 with 64. Floor 0.690 and 0.864. Back wall 1.105 and 1.365. The first bounce does not change. |

No engine fault causes a first-bounce gap.

## 2. Measurements

### The scene did not change, so the trace's numbers still hold for its own settings

I dumped main 24ac4fbe9's frame 23 again with #242's `scripts/dump.patch`. The patch applies cleanly. `ceil.py 2048` on the new dump gives `all 1.1707 se 0.0131, one surface 0.5309`: the same digits as #242's 1.171 ± 0.013 and 0.531. The tracer's random numbers are fixed, so equal digits mean equal triangles, materials, lights and sun. Since 3a6eeca63, `src/Tertius.Demo` changed only in the station's airlock view (c21fa352d), and `content/` did not change.

Without the planet (`NOPLANET=1`), the ceiling's light falls from 1.171 to 0.024, and the first bounce from 0.531 to 0.011. So 98% of the ceiling's light is the sunlit Earth, through the windows. The first bounce is the Earth that the ceiling sees directly. The cabin's own surfaces get almost no sun: the trace's direct light on the floor is 0.0136.

### The engine (probe view at −1.6 stops, ceiling patch of `patches.py`)

Each take is the Release demo, headless, the orbit cabin at 1920 × 1080 with the person camera, `--exposure -1.6 --in-flight 1 --bloom off`, `TERTIUS_PROBE_VIEW=1`. The world is frozen after 30 ticks, and the script captures 560 frames (or 200), so each frame has its own noise draws. "Settled" is the mean of frames 40 to 559. Its standard error comes from 13 blocks of 40 frames.

| Configuration | Frames 8–23 (#242's window) | Settled view | Settled E/π (demodulated) |
|---|---|---|---|
| Cache on (default) | 1.158 | 1.1399 ± 0.0009 | 1.418 ± 0.001 |
| Cache off | 0.431 | 0.4310 ± 0.0002 | 0.536 ± 0.0003 |
| Cache off, uniform rays, no guide (`TERTIUS_PROBE_STEERING=0 TERTIUS_PROBE_GUIDING=0`), 200 frames | 0.402 | 0.3978 ± 0.0008 | 0.495 ± 0.001 |
| Floor patch, cache on | 0.762 | 0.7503 ± 0.0010 | 0.932 ± 0.001 |

The frames 8–23 values repeat #242's 1.153 and 0.431. The ceiling's and the floor's diffuse colors from the dump's G-buffer are (0.799, 0.799, 0.823) and (0.800, 0.800, 0.823), the same on every pixel of each patch.

### Against the trace with 64 surfaces per path

`pt.cpp` with `BO=64` (paths end only by Russian roulette; 0.8^64 is negligible), 2048 paths per point, every 12th pixel of each patch:

| Patch | Bounce | Engine E/π | Trace E/π | Engine / trace |
|---|---|---|---|---|
| Ceiling | First (cache off) | 0.536 | 0.525 (64-surface run), 0.531 (8-surface run) | 1.01 to 1.02 |
| Ceiling | All (cache on) | 1.418 | 1.349 ± 0.014 | 1.051 |
| Ceiling | Later | 0.882 | 0.824 | 1.07 |
| Floor | All (cache on) | 0.932 | 0.864 ± 0.008 | 1.079 |

The two first-bounce numbers of the trace differ only by their random streams. The first bounce does not depend on the cap. The floor's first bounce is 0.0005 in the trace and under the tone curve's black clip in the view, so I give only its total. The back wall's patch holds pixels of several colors (diffuse color luma 0 to 0.80), so its view cannot be demodulated by one color, and I leave it out.

### The first diagnosis: the probes' rays against the trace along the same rays

I extended the dump (in my worktree only) to write the probes' records, their raw cells (`RawCells`) and each cell's ray direction (`points`) for 80 frames (40 to 198, every second frame), with the cache off, uniform rays, no guide and 0 filter passes. Then `pt` mode `rad` traced each ray of the 167 ceiling probes from the same origin in the same direction. A probe's E/π from its 64 equal-area cells is Σ L cos⁺θ / 16.

| Over 80 frames | Engine | Trace along the same rays | Engine / trace |
|---|---|---|---|
| E/π from the rays | 0.591 ± 0.009 | 0.531 ± 0.009 | 1.11 |
| Rays that meet the Earth (3797), mean luma of their light | 69.0 | 64.4 | 1.07 |
| Rays that meet the cabin, their share of E/π | 0.021 | 0.011 | |
| The pixels (demodulated view, same settings) | 0.495 | | |

What this shows:

1. The trace along the probes' rays gives 0.531, the trace's own first bounce. So the rays' directions, places and the frame match the trace's scene.
2. The hits themselves are not short of light. The light of the cabin's surfaces matches exactly: on 6047 floor pixels, the engine's direct diffuse light (the dump's `dd`, which a hit shares by `ARayThatHitsALitWallCarriesTheLightThatTheDirectPassGivesTheWall`) is 1.0004 of the trace's. The Earth's hits carry 7% more light per ray than the trace's. The trace reads one texel of the Earth's color map at 512 px (the dump keeps no larger level). The engine's hit reads a coarser level, picked by the ray's cone (`hitTexture` in `ray_hit.glsl:320`), which averages a few hundred km around the hit. Through the windows the trace sees mostly dark ocean (luma 42, a few clouds at 157), while the engine's cone takes in the clouds around it (44 to 92). So this 7% can come from the trace's texture as much as from the engine.
3. From the rays to the pixels, uniform rays lose 16% (0.591 to 0.495). The L2 band limit explains about 7% of that: the Earth lies 45° to 70° from the ceiling's normal, where the band-limited cosine is 6% to 8% low. The other 9% is not found.
4. Steering and the guide raise the pixels from 0.495 to 0.536 (8%). #242's tests hold steered and uniform rays to one level within 2% under the opening. Here they differ by 8%.

So the first bounce matches the trace in the default settings because three parts cancel: Earth hits 7% high, the rays-to-pixels step 16% low with uniform rays, and steering with the guide 8% high. I did not split these further.

### Commands

The worktrees are `/home/alexis/.t3/worktrees/tertius/triage-248` (main, the takes) and `/home/alexis/.t3/worktrees/tertius/triage-248-dump` (main with `dump.patch` and the probe readout, uncommitted). The scratch folder is `/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-7201d491-618d282af5095afe/d1389768-df38-44b2-bd66-2a042d086978/scratchpad/248` (written `$S` below).

- Takes: `$S/takes.sh` (cache on and off, `$S/orbit-long.json`, 560 frames), `$S/uni3.sh` (uniform rays with the probe dump of 80 frames, `$S/orbit-200.json`), each through `gpu-lock.sh --shared`.
- Patch series: `python3 $S/series.py -1.6 <dir>/orbitcabin <n>`. Demodulated: `python3 $S/demod.py -1.6 <dir>/orbitcabin <n> 0.799 0.799 0.823 [floor]`.
- The trace: `$S/dump.sh` (the dump of frame 23 and `pt`), then `S=$S TOOLS=$S/tools208 python3 docs/research/issue-242/scripts/ceil.py 2048` and `python3 $S/patch_trace.py <ceiling|floor|back wall> 2048 [NOPLANET]`. The 64-surface trace is `$S/ptdeep/pt64.cpp` (only `BO=64` differs), run with `S=$S/ptdeep`.
- The hits: `python3 $S/hits.py 256` (the eye's pixels), `python3 $S/cells_many.py ceiling 40 198 2` (the probes' rays).
- The dump's probe readout: in `triage-248-dump`, `ScreenProbePass.CellPoints` and, in `VulkanRenderer.DumpResearch`, the files `probes`, `cells`, `points` and `pdiffuse`, with `TERTIUS_DUMP_PROBES_ONLY=1` to skip the rest.

Results: `$S/series-on.txt`, `$S/series-off.txt`, `$S/demod.txt`, `$S/demod-floor.txt`, `$S/patch-trace.txt`, `$S/patch-trace-wall.txt`, `$S/patch-trace-deep.txt`, `$S/hits.txt`, `$S/cells-many.txt`, `$S/albedo.txt`.

### Control: the probes' own irradiance buffer

To check the division by the diffuse color without the tone curve, a take with the cache off and default probes wrote the probes' per-pixel light (`ReadScreenProbeDiffuse`, E/π in physical units) for 27 frames (40 to 196, every sixth frame) (`$S/def.sh`, `$S/pdiff.py`, result `$S/pdiff0.txt`):

| Ceiling, cache off | E/π |
|---|---|
| The probes' buffer | 0.5354 ± 0.0010 |
| The same take's view, demodulated | 0.5366 ± 0.0005 |
| The trace, first bounce | 0.525 to 0.531 |

On the floor, the buffer gives 0.0005, which is the trace's first bounce on the floor (0.0005). The same check with the cache on waited in the GPU queue (40 takes deep) and I stopped it. The cache-on numbers use the same division.

## 3. Proposed verdict

Rewrite and keep open, with a new title. The first-bounce gap is gone: it was the probe view's diffuse color. But the corrected trace shows the cache-on total 5% over on the ceiling and 8% over on the floor, outside the 3% bar of #248 and of #219's second criterion. The bounce split still hides weighting faults that cancel: the Earth hits' level, a 16% loss from rays to pixels with uniform rays, and an 8% rise from steering and the guide.

Two smaller fixes for the lead to decide, both in the research tools, not the engine:

1. `docs/research/issue-242/scripts/pt.cpp:62`: `const int BO=8;` to `const int BO=64;`. Proof: `ceil.py 2048` on the dump gives all bounces 1.349 ± 0.014 in place of 1.171, and the first bounce stays within its noise.
2. `docs/research/issue-242/README.md` line 7 and every orbit table: say that the probe view shows the diffuse color times E/π, and divide by the patch's diffuse color (0.80 on the ceiling and floor) before a comparison with the trace. A better fix is a probe view of E/π alone, for example `TERTIUS_PROBE_VIEW=4` that writes `indirect.diffuse` without `factors.diffuse` at `composite_pass.glsl:115`. The tests are not affected: `ProbeLevelRenderTests` read the HDR image of a white ceiling (base color 1, reflectance 0), where the image shows E/π.

Answer to the lead's question: with the cache on, the first bounce does not matter, because it matches. The total does: it is 5% to 8% over a correct trace. A scene where later bounces carry little light would show the first bounce's level. Such a test exists and passes: `UnderAnOpeningTheCeilingTakesTheGlowThatTheOpeningShowsUpToTheHarmonicsBandLimit` (cache off, glow through one opening, exact answer). In the orbit cabin itself, no patch has a small share of later bounces: the floor's first bounce is 0.1% of its light, the back wall's 5%, the ceiling's 39%.

## 4. Draft body (rewrite)

Title: **With the cache on, the orbit cabin's diffuse light reads 5% (ceiling) to 8% (floor) over the path trace**

# Executive Summary

- The screen probes' first bounce on the orbit cabin's ceiling matches the path trace within 2%. The 19% gap that this issue first reported came from the measurement. The probe view shows the probes' light times the surface's diffuse color (0.80 on the ceiling), and the trace stopped its paths after 8 surfaces.
- With the measurement corrected and the hash grid cache on (the default), the probes' light reads 5.1% over the trace on the ceiling and 7.9% over on the floor. The excess is in the later bounces.
- The first bounce matches because three parts cancel. The probe rays that meet the Earth carry 7% more light than the trace's rays. The step from the rays to the pixels loses 16% with uniform rays. Steering and the guide raise the level by 8%.

# Context

Terms:

- E/π: the irradiance on a surface over π, in W/(m² sr). A white surface lit by E shows E/π.
- Probe view: the image with `TERTIUS_PROBE_VIEW=1`. It shows `factors.diffuse * indirect.diffuse` (`composite_pass.glsl` lines 101 and 115), the pixel's diffuse color times the probes' E/π.
- First bounce: light whose path meets one surface before the patch. The engine gives it with the cache off (`TERTIUS_PROBE_CACHE=0`). Later bounces: the rest.

The orbit cabin takes 98% of its diffuse light from the sunlit Earth through its windows. The trace without the planet reads 0.024 on the ceiling, against 1.349 with it. So the ceiling's first bounce is the Earth seen directly, and its later bounces are the Earth's light after one or more cabin surfaces.

#242 (PR #246) measured the ceiling in the probe view and compared it with the trace's E/π. Its README (`docs/research/issue-242/README.md`, "Results") and its tracer (`scripts/pt.cpp`, `BO=8`) hold both faults. The scene has not changed since: a new dump of main 24ac4fbe9 gives the trace's old numbers to the last digit. Related: #219 (its second criterion is this issue), #223 (screen probes), #227 (hash grid cache), #243 (guide).

# Actual

Main 24ac4fbe9, aleph. Probe view at −1.6 stops, divided per channel by the patch's diffuse color (0.799, 0.799, 0.823), mean of frames 40 to 559 of a frozen world (standard error from 13 blocks of 40 frames). Trace: #242's `pt.cpp` with paths of up to 64 surfaces, 2048 paths per point.

| Patch | Light | Engine E/π | Trace E/π | Engine / trace |
|---|---|---|---|---|
| Ceiling | First bounce (cache off) | 0.536 ± 0.000 | 0.525 to 0.531 | 1.01 to 1.02 |
| Ceiling | All bounces (cache on) | 1.418 ± 0.001 | 1.349 ± 0.014 | 1.051 |
| Ceiling | Later bounces | 0.882 | 0.824 | 1.07 |
| Floor | All bounces (cache on) | 0.932 ± 0.001 | 0.864 ± 0.008 | 1.079 |

With paths of up to 8 surfaces, as in #242, the trace reads 1.171 on the ceiling and 0.690 on the floor.

The probes' rays, with the cache off, uniform rays, no guide, over 80 frames of the 167 ceiling probes, against the trace along the same rays:

| | Engine | Trace |
|---|---|---|
| E/π from the rays (Σ L cos⁺θ / 16 over each probe's 64 cells) | 0.591 ± 0.009 | 0.531 ± 0.009 |
| Mean light of the 3797 rays that meet the Earth (luma) | 69.0 | 64.4 |
| The pixels, same settings | 0.495 | |

# Expected

1. With the cache on, the probes' E/π on the orbit ceiling and floor lies within 3% of the trace with paths of up to 64 surfaces, or within the trace's noise if that is larger.
2. With the cache off, the first bounce stays within 3% of the trace's first bounce.
3. With uniform rays, the pixels' E/π lies within the L2 band limit's share of the rays' E/π (about 7% for this geometry), and steering with the guide keeps the uniform level within 2%, as `UnderAnOpeningSteeredRaysGiveTheCeilingTheLevelOfUniformRays` asks under the opening.

# Diagnosis

Not found. What is known:

1. The cabin's hits carry the trace's light: on 6047 floor pixels, the engine's direct diffuse light is 1.0004 of the trace's. The Earth's hits carry 7% more. The trace reads one texel of a 512 px copy of the Earth's color map. The engine's hit reads a coarser level by the ray's cone (`hitTexture`, `ray_hit.glsl:320`), a mean over a few hundred km that takes in clouds beside the dark ocean that the windows show. First check which one is right: trace with a larger copy of the map, or with the map averaged over the same cone.
2. With uniform rays, the pixels show 0.84 of the rays' light. The L2 band limit explains about 7% (the Earth lies 45° to 70° from the ceiling's normal). Look for the other 9% in the harmonics' gather and the horizon's share (`screen_probe_harmonics.comp`, THE HORIZON in `screen_probe_integrate.comp`).
3. Steering and the guide raise the pixels by 8% over uniform rays here. Check with the guide off and steering on to split the two.
4. The later bounces read 7% over. If the Earth's hits are 7% too bright, every bounce carries that excess, which matches the ceiling's and floor's totals. So item 1 comes first.

# Preventative measures

- A probe view of E/π alone (for example `TERTIUS_PROBE_VIEW=4`), so that a patch compares with a trace without a division by the surface's color.
- `pt.cpp` with `BO=64`, and the research records state the cap.
- Every research record of a change to the probes, the cache or the guide gives each bounce's E/π against the trace, as here.
