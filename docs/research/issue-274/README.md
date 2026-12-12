# Issue #274: GPU clocks in the A/B runs

`tools/ab-timing/ab_run.sh` searched for aleph's AMD card with bash's `compgen`. The dev shell's bash is the
non-interactive build, which has no `compgen`, so every A/B run printed "compgen: command not found" and wrote no
clock samples. The fix searches with plain globs. It also writes the first sample before the warm-up run, so that
even a short run has one. `tools/test_ab_timing.py` runs the script against a fake `/sys/class/drm` tree
(`AB_DRM_ROOT`) and checks that it samples the AMD card with the most VRAM, before the warm-up and after it. A card
named by `AB_AMD_CARD` that has no clock sensor gives a warning, and the search picks the card.

## One A/B of main against itself

The fixed script timed main d702b4210 against itself on aleph (RX 9060 XT, RADV) on 2026-12-12, with 6 runs of each
side on `scripts/temporal-upscale-timing.json` and the options
`--size 1920x1080 --video none --step-timestamps on --exposure -0.04`.

| Side | Median frame span without the capture pass, ms | Runs, ms |
|---|---|---|
| main-a | 8.402 | 8.416, 8.378, 8.368, 8.388, 8.624, 8.424 |
| main-b | 8.380 | 8.386, 8.373, 8.418, 8.407, 8.375, 8.365 |

The run printed no error, and `results/clocks-main-against-main.csv` holds 146 samples. Each run spends about 4 s
starting at idle clocks and about 1.5 s rendering, so it holds 1 to 3 samples at a GPU busy share of 100%.

## What the clocks show

The shader clock (sclk) ran at 2207 to 3197 MHz while the GPU was busy. The memory clock (mclk) read 1258 MHz in 30
of the 32 busy samples. The other 2 read 1124 MHz, and both lie in main-a's run 5, the one slow run (8.624 ms, about
0.24 ms over the others). That run's three busy samples:

| Time (UTC) | sclk, MHz | mclk, MHz |
|---|---|---|
| 17:05:32.632 | 2556 | 1124 |
| 17:05:33.147 | 3107 | 1124 |
| 17:05:33.662 | 3127 | 1258 |

So the run's shader clock also read low once, while it rose. But main-b's run 6 dipped lower, to 2207 MHz, with its
memory clock at 1258 MHz, and it was the fastest run (8.365 ms).

That run's time went to the passes that read and write much memory (`results/passes-slow-run-against-the-others.txt`):

| Pass | Slow run, ms | Mean of the other 11 runs, ms | Change |
|---|---|---|---|
| shadow maps | 0.653 | 0.609 | +7.3% |
| G-buffer | 0.571 | 0.541 | +5.4% |
| leaving light | 0.242 | 0.224 | +8.1% |
| back faces | 0.232 | 0.216 | +7.7% |
| screen probes: rays | 2.164 | 2.161 | +0.1% |
| screen probes: integration | 0.532 | 0.532 | +0.0% |

The probes' rays, the largest pass, did not move. They are compute work, so a lower shader clock would most likely
slow them too. A lower memory clock fits the pattern better: it slows the raster passes and leaves the rays alone. The
dip of main-b's run 6 points the same way.

## The earlier slow session

An A/B for #286 earlier the same day read main at 8.639 ms, against 8.393 ms in #279's A/B on fafcc3939 and 8.380 to
8.402 ms here. Its first five main runs were slow. Its sixth was not. Against this A/B, the same passes were 5 to 8%
slower in the five slow runs: shadow maps +7.7%, G-buffer +6.1% and back faces +7.3%. The probes' rays were only
+0.4% slower (`results/passes-slow-session-against-this-one.txt`). That A/B ran with the broken script, so it has no
clocks. Its pattern matches this session's slow run, where the memory clock read 1124 MHz. So the session-to-session
spread of the deck's time is most likely the memory clock below its top state. In this session's slow run it stayed
there for two of the three busy samples. The earlier session's runs lost about the same time as that run, but no
clocks show how long their memory clock stayed low. Two samples in one run are thin evidence, and #82 already records
two timing modes per process from the cloud workbench.

## Scripts

- `scripts/passes_of_one_run.py <ab-out>`: each pass's median in main-a's run 5 against the mean of the other runs.
- `scripts/passes_between_sessions.py <ab286-out> <this-ab-out>`: each pass's mean over the #286 A/B's main runs 1 to
  5 against this A/B's 12 runs.
