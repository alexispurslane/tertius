# Handoff: migration from Mac and Runpod to aleph (2026-12-06)

Tertius development moved from the Mac (Apple M1 Max) and Runpod cloud workers to `aleph` on 2026-12-06. A fresh agent session on `aleph` should read this file before starting feature or optimization work.

## Machine and toolchain on aleph

| Component | Details |
|---|---|
| Host | `aleph` (NixOS, Linux 7.3.4 x86_64) |
| CPU and memory | AMD Ryzen 9 9950X (16 cores, 32 threads), 64.9 GB RAM |
| Discrete GPU (`GPU0`) | AMD Radeon RX 9060 XT (`0x1002:0x7590`, 16 GiB VRAM, `/sys/class/drm/card1/device`) |
| Integrated GPU (`GPU1`) | AMD Radeon 610M (`0x1002:0x13c0`, 2 GiB VRAM, `/sys/class/drm/card0/device`) |
| Vulkan driver | Mesa RADV 26.3.1, Vulkan 1.4.363 |
| Main checkout | `/home/alexis/Development/tertius` (`main` at `48770f00d`) |
| Project memory | `/home/alexis/.claude/projects/-home-alexis-Development-tertius/memory/` |
| Remotes | `origin` fetches from GitHub (`git@github.com:alexispurslane/tertius.git`) and pushes to GitHub plus the knot mirror (`git@knot.xenolandscapes.com:did:plc:6mfsw4jthsacfcdbfmfetvin`) |
| `gh` CLI | Installed (`2.105.0`), not authenticated yet. Run `gh auth login` before running `board_sync.py` or opening PRs from the CLI. |

`python3` and `dotnet` live inside the Nix dev shell, not on the global `PATH`. Run every build, test, and Python command inside `nix develop`:

```powershell
nix develop --command bash -c 'bash tools/test-all.sh -c Checked -m Core,Simulation,Physics,Assets,Unions,Style,Slop'
nix develop --command python3 -I -m unittest discover -s tools -p 'test_*.py'
nix develop --command bash -c 'bash tools/test-all.sh -c Checked -m Rendering'
```

Run matched local interleaved GPU A/B benchmarks on aleph with `tools/ab-timing/ab_run.sh` and `tools/ab-timing/ab_report.py` (added on `retire-runpod-use-aleph`):

```powershell
& {
  $env:DEMO_ARGS = '--size 1920x1080 --video none --gray-box --step-timestamps on'
  nix develop --command bash tools/ab-timing/ab_run.sh /tmp/ab-out scripts/temporal-upscale-timing.json 5 main=/home/alexis/Development/tertius branch=/home/alexis/.t3/worktrees/tertius/<worktree>
}
nix develop --command python3 -I tools/ab-timing/ab_report.py /tmp/ab-out --base main
```

## Active In Progress work and open PRs

### 1. Draft PR #129: cell-center light field (`#100`, `#68`, under Epic `#1`)

- Epic: `#1` (<https://github.com/alexispurslane/tertius/issues/1>), In Progress.
- Issues: `#100` (<https://github.com/alexispurslane/tertius/issues/100>) and `#68` (<https://github.com/alexispurslane/tertius/issues/68>), In Progress.
- Pull request: Draft PR `#129` (<https://github.com/alexispurslane/tertius/pull/129>), `Closes #100` and `#68`.
- Branch and checkout: `t3/cell-center-light-field` at commit `0bb4df9b9ebc2158abfbf0d35f53d2f9278ef54f` in `/home/alexis/.t3/worktrees/tertius/t3-cell-center-light-field` (clean).
- Review and correctness status: 0 unresolved review threads out of 9; `4,163/4,163` `Tertius.Rendering.Tests` passed on the Mac; smooth `bounce-moving-emission` floor and sphere shadows verified.
- Performance gate: the user's gate is `<= +0.30 ms` over `main` on Linux.
- Unblocks: `#111` (<https://github.com/alexispurslane/tertius/issues/111>) and then `#112` (<https://github.com/alexispurslane/tertius/issues/112>).

Matched interleaved A/B benchmark (`scripts/temporal-upscale-timing.json`, `1920x1080`, `--video none --gray-box --step-timestamps on`, warm-up plus 5 interleaved rounds, median GPU frame span excluding the headless `capture` pass):

| Metric | aleph RX 9060 XT (RADV 26.3.1) | Prior Runpod RTX 2000 Ada (`opt2`) |
|---|---:|---:|
| `main` (`48770f00d`) median | 4.851 ms (spread 0.045 ms; ~206 FPS) | 9.095 ms (spread 0.009 ms; ~110 FPS) |
| PR `#129` (`0bb4df9b9`) median | 5.806 ms (spread 0.037 ms; ~172 FPS) | 11.411 ms (spread 0.627 ms; ~88 FPS) |
| Delta (`PR #129` minus `main`) | **+0.955 ms (+19.7%)**, every run differs | **+2.316 ms (+25.5%)**, every run differs |
| Headless `capture` pass | 0.296 ms | 2.915 ms |
| Active GPU clocks (aleph) | `main` 3077 MHz sclk / 1258 MHz mclk; `designp2` 3103 MHz / 1258 MHz (0.8% apart; 33 to 36 C edge) | n/a |

Four bottlenecks dominate the remaining `+0.955 ms` delta on the RX 9060 XT:

| Pass | aleph RX 9060 XT (`main` -> `0bb4df9b9`, delta) | Runpod RTX 2000 Ada delta |
|---|---:|---:|
| `directional light volume: tap visibility` | 0.000 -> 0.485 ms (**+0.485 ms**) | +0.933 ms |
| `ray plan` | 0.259 -> 0.660 ms (**+0.401 ms**) | +1.004 ms |
| `reflection rays` | 0.324 -> 0.480 ms (**+0.156 ms**) | +0.309 ms |
| `directional light volume: capture` | 0.122 -> 0.260 ms (**+0.138 ms**) | +0.211 ms |
| `directional light volume: face visibility` | 0.000 -> 0.088 ms (+0.088 ms) | +0.123 ms |
| `directional light volume: bounce 1 prep` | 0.000 -> 0.059 ms (+0.059 ms) | +0.210 ms |
| `directional light volume: bounce 2 prep` | 0.000 -> 0.044 ms (+0.044 ms) | +0.156 ms |
| `directional light volume: bounce 1 + 2 source` (removed) | 0.277 -> 0.000 ms (-0.277 ms) | -0.413 ms |

### 2. Runpod retirement branch (`retire-runpod-use-aleph`)

- Branch and worktree: `retire-runpod-use-aleph` in `/home/alexis/.t3/worktrees/tertius/retire-runpod-use-aleph`.
- Cleanup commit: `06c6c31458a6c69e3bddfb5d88f29915419cc0fa` ("Retire Runpod tooling and add local GPU A/B timing"), followed by this handoff commit.
- Changes: removed `tools/runpod/`, `.github/workflows/gpu-image.yml`, `tools/stryker/cloud.py`, `tools/camera-cut-pristine/`, `tools/test_camera_cut_launch.py`, and `tools/test_camera_cut_transport.py`; rehomed `ab_run.sh` and `ab_report.py` to `tools/ab-timing/` with AMD sysfs support and `tools/test_ab_timing.py`; updated `.github/workflows/tests.yml`, `AGENTS.md`, `ARCHITECTURE.md`, `tools/README.md`, and NixOS portability in `tools/test_gpu_lock.py` and `.githooks/pre-commit`. Historical research under `docs/research/` stays intact.
- Local state removed on aleph: `~/.config/tertius/runpod-key`, `~/.config/tertius/runpod-key-file`, and `~/.local/state/tertius/gpu-jobs/`.
- Remaining user steps:
  1. Authenticate `gh` (`gh auth login`), open a PR for `retire-runpod-use-aleph` against `main`, let CI pass `Tests and metrics`, and merge it.
  2. Delete the two live Runpod serverless endpoints in Runpod's console (`tertius-gpu-70dff543a4c4-147c`, id `v33d7v9oclksd6`; `tertius-cpu-8cb5570f0681-e865`, id `vrq1d36fdt7o5l`) and revoke the old Runpod API key. (Runpod showed 0 pods, 0 network volumes, and $0 billed since 2026-12-03.)
  3. Optionally clean up 37 leftover hidden `refs/gpu-jobs/*` refs on GitHub and the `ghcr.io/alexispurslane/tertius-gpu` container package.

## Worktrees and migrated Git refs on aleph

Verified with `git status --short` on 2026-12-06:

| Worktree (`/home/alexis/.t3/worktrees/tertius/<name>`) | Branch | HEAD | `core.hooksPath` | Linked issue / PR | Status |
|---|---|---|---|---|---|
| `t3-cell-center-light-field` | `t3/cell-center-light-field` | `0bb4df9b9` | `.githooks` | Draft PR `#129`, `#100`, `#68` | Clean |
| `retire-runpod-use-aleph` | `retire-runpod-use-aleph` | `06c6c3145` (+ handoff) | `.githooks` | Runpod retirement and aleph migration | Clean after handoff commit |
| `issue-104-multisampled-capture` | `issue-104-multisampled-capture` | `86a8c080c` | `.githooks` | `#104` (<https://github.com/alexispurslane/tertius/issues/104>) | Clean |
| `issue-74-near-map-capture` | `issue-74-near-map-capture` | `301bcaf63` | `.githooks` | Earlier `#74` branch | Clean |
| `issue-74-volume-owns-near-diffuse` | `issue-74-volume-owns-near-diffuse` | `662128720` | `.githooks` | Earlier `#74` branch | Clean |
| `t3-cockpit-lighting-fixes` | `t3/cockpit-lighting-fixes` | `e0391a8ea` | `.githooks` | Paused `#22`/`#20` cockpit lighting line (old PR `#40` still in Todo) | Clean |
| `t3-restore-panel-orange-light` | `t3/restore-panel-orange-light` | `b717cb1bc` | `.githooks` | Paused `#22`/`#20` cockpit lighting line | Clean |
| `t3-fix-cockpit-orange-light` | `t3/fix-cockpit-orange-light` | `0944dc9d5` | `.githooks` | Paused `#22`/`#20` cockpit lighting line | Clean |
| `research-issue-74-run-rule` | `research/issue-74-run-rule` | `d8b6e5236` | `/dev/null` | `#74` research checkout | Clean |
| `research-120-face-shadow` | `research-120-face-shadow` | `2fca5cbff` | `/dev/null` | `#120` research checkout | Clean |
| `research-rr109` | Detached HEAD | `27e36e9ec` | `/dev/null` | Research checkout | 2 untracked `.npy` files preserved from the Mac: `research/model111/ho111.npy` and `research/model111/run111.npy` |

Additional migrated repository state in `/home/alexis/Development/tertius`:

- 93 non-main local Mac branches (94 including `retire-runpod-use-aleph`) are preserved under `refs/heads/*`.
- Three detached Mac HEADs are archived under `refs/mac-detached/*`: `mac-detached/issue20-var` (`4ac1be74`), `mac-detached/main109` (`eb142bf5`), and `mac-detached/rr109` (`27e36e9e`).
- The Mac's old `~/Development/tertius` had 912 dirty `.tickets/` deletions from 2026-11-25 that `main` already superseded, so nothing was lost.

## Queued next work and GitHub Project 5 status

- User-directed next work on aleph (added 2026-12-06):
  1. Continue optimizing Draft PR `#129` (`t3/cell-center-light-field`) on aleph's RX 9060 XT to meet the `<= +0.30 ms` gate over `main` (currently `+0.955 ms`, led by `tap visibility` `+0.485 ms`, `ray plan` `+0.401 ms`, `reflection rays` `+0.156 ms`, and `capture` `+0.138 ms`).
  2. Investigate and resolve the 9 pre-existing RDNA 4 RADV failures in `Tertius.Rendering.Tests` on `main` (`48770f00d`) listed below, distinguishing real Vulkan spec or shader bugs from overly tight FP16, FP32, bit-exact, or FLIP tolerances.
  3. Change CI and local test runs so Python tool tests and `Tertius.Slop.Tests` run only when relevant tool, hook, or workflow files change. Also evaluate whether `tools/gpu-lock.sh` (and its 104-second `test_gpu_lock.py` suite) is still needed now that aleph has a much faster GPU and both aleph and the Mac are available (the Mac can still handle untimed renders).
  4. Explore how to optimize `Tertius.Rendering.Tests` (13m 42s for 4,096 tests on aleph) as much as possible, focusing on per-test Vulkan device creation, repeated pipeline compilation, and validation-layer overhead.
- Immediate renderer sequence after PR `#129` (`#100`/`#68`) meets the performance gate and merges: `#111` (<https://github.com/alexispurslane/tertius/issues/111>) -> `#112` (<https://github.com/alexispurslane/tertius/issues/112>), plus `#104` (<https://github.com/alexispurslane/tertius/issues/104>).
- GitHub Project 5 `Todo` items: `#6`, `#7`, `#8`, `#11`, `#46`, `#50`, `#54`, `#56`, `#102`.
- Stale Project 5 PR entries `#40` and `#85` remain in `Todo`; run `python3 -I .agents/skills/tertius-issues/scripts/board_sync.py` (dry-run, then `--apply`) once `gh` is authenticated on aleph.

## Migrated artifacts and aleph baseline verification

- Migrated PR `#129` artifacts live at `/home/alexis/.local/state/tertius/migration-from-mac/`:
  - `designp2-runpod-opt2/`: Runpod RTX 2000 Ada `opt2` A/B logs, `result.json`, and `gpu-timings.json`.
  - `designp2-shots-opt/`: smooth verified screenshots (`bounce-moving-emission`, `bounce-red-wall`, `cabin-light`, `doorway`).
- Baseline verification on `retire-runpod-use-aleph` (no engine C# or GLSL changes from `main` `48770f00d`):
  - All 7 CPU-only `.NET` test projects in `Checked`: 5,787 passed, 10 skipped, 0 failed in 2m 1s (`Core` 1,214, `Simulation` 2,080, `Physics` 1,494 passed / 10 skipped, `Assets` 65, `Unions` 59, `Style` 276, `Slop` 599).
  - All 20 Python tools test files: 643 passed, 5 skipped, 0 failed in 1m 55s (`test_gpu_lock.py` took 104 s; the other 19 files took 11.4 s).
  - `Tertius.Demo` headless render (`scripts/doorway.json` in `Release`): rendered all 4 captures cleanly on the RX 9060 XT (median GPU frame span 2.357 ms).
  - `Tertius.Rendering.Tests` in `Checked` on RADV Mesa 26.3.1: 4,075 passed, 12 skipped, 9 failed in 13m 42s. All 9 are pre-existing RDNA 4 RADV precision or rounding differences on `main` (`48770f00d`):
    1. `UpscalingRenderTests.JitterDoesNotAppearInTheMotionOfAStillBox` (`0.9995117F` vs `1F`, 1 FP16 ULP)
    2. `ScreenWalkBoundaryTests.TheShaderHitsTheNextWallPixelOnlyWithinItsSegmentAndStepCap(channel: 3, expected: 1)` (`2F` vs `1F`)
    3. `ScreenTraceRenderTests.TheReflectionSampleOfAMirrorFloorHoldsTheGlowOfThePixelThatTheCSharpWalkHits` (`0.013615F` vs `<= 0.013F`)
    4. `AmbientSkipsTests.TheSkipsKeepEveryBitOfTheImageOfStarsReflectedInSmoothAndRoughMetal(scatter: True)` (bit-exact diff on 9,295 channels)
    5. `AmbientSkipsTests.TheSkipsKeepEveryBitOfTheImageOfStarsReflectedInSmoothAndRoughMetal(scatter: False)` (bit-exact diff on 9,295 channels)
    6. `Fsr3UpscalerTests.TheSettledPatternAndTheFramesAfterAChangeOfTheSceneMatchTheirReferenceImage` (78 pixels above FLIP 0.1, max 0.310, mean 0.00289; visually identical checker panels with faint corner dots)
    7. `ResolveSharedReflectionTests.APixelWeighsAGuidedBlockRayByItsOwnMixtureAtTheShareThatDrewTheRay` (`0.3356309F` vs `0.33732963F +/- 0.0016866F`)
    8. `ResolveSharedReflectionTests.APixelWeighsASharedReflectionRayAsItsOwnRayWhateverDensityTheTracerRecorded("shared_reflection_setup_low.comp")` (`0.8555677F` vs `0.8599787F +/- 0.0042999F`)
    9. `ResolveSharedReflectionTests.APixelWeighsASharedReflectionRayAsItsOwnRayWhateverDensityTheTracerRecorded("shared_reflection_setup_high.comp")` (`0.8555677F` vs `0.8599787F +/- 0.0042999F`)
