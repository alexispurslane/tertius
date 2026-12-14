# Issue 387: the probes' cost at a change of the coordinates, on a shared GPU

`ScreenProbeRenderTests.AChangeOfTheCoordinatesAroundAStillCameraCostsTheProbesNoMoreThanTheFramesBeforeIt` failed
once in a whole-suite run beside other GPU work: its HomeShift row timed the probes' step on the change frame at
0.348 ms, against a bound of 0.319 ms, twice the highest of the 6 frames before it. Alone it passed 6 of 6.

The test exists to catch one fault: the probes' cache starts over at a change of the coordinates that keeps the world.
A cache that starts over is cold, and a cold frame warms it first with 32 cache frames, the first 8 of which also trace
the probes' rays (`ScreenProbePass.WarmCache`).

## The measurement

All runs are on aleph (RX 9060 XT, RADV), Checked, at 320 × 180, with the test of main c18ae14e2 and one research line
that reports the probes' step time on the frames from 6 before the change to 5 after it
(`scripts/timing-report.patch`). Each run holds the GPU lock in its shared mode. Three shared holders, ours and two
of other leads, were on the GPU at every run start, and the load average was 16 to 23.

- Alone: 20 runs, without a load of mine.
- Beside a second load: 20 runs, while whole Rendering suites ran in a loop under `nice -n 10`, inside the same
  shared hold, started and stopped by their recorded process group (`scripts/batch-inner.sh`, `LOAD=1`).
- Mutant: 3 runs with the cache's carry removed, so that the cache starts over at the change
  (`scripts/mutant-cache-starts-over.diff`).

The ratio is the change frame's time over the highest of the 6 frames before it. The test's bound was a ratio of 2.

| Runs | Rows | Frames before the change, highest (ms) | Change frame (ms) | Ratio | Rows at 2 or more |
|---|---|---|---|---|---|
| Alone | 60 | 0.173 to 0.303 | 0.155 to 0.286 | 0.72 to 1.08 | 0 |
| Beside a second load | 60 | 0.159 to 0.274 | 0.145 to 0.269 | 0.75 to 1.12 | 0 |
| Mutant | 9 | 0.178 to 0.270 | 1.648 to 2.524 | 7.6 to 11.0 | 9 |

`timed-summary.txt` has each row's figures, and the `.report` files have every frame of every run.

So 120 timed changes did not repeat the failure, and the warm-up is 7.6 to 11 times as dear as the frames before
it.
The failing run's 2.2 is a spike of one frame on a GPU that other processes share. Nothing bounds such a spike, so a
larger ratio only makes it rarer.

## The fix

The test now counts the probes' frames and does not time them. `RenderStats.ScreenProbeFrames` is the count of the
frames of the screen probes that a draw ran: 1 for an ordinary draw, and 33 for a cold draw, its own and the 32 of the
warm-up. The test, now `AChangeOfTheCoordinatesAroundAStillCameraRunsTheProbesNoMoreFramesThanTheDrawsBeforeIt`,
checks three facts:

1. The first draw, whose cache starts from nothing, runs more than 1 frame. So the count can see a warm-up.
2. The draw before the change runs 1 frame.
3. The draw of the change and the 5 draws after it run 1 frame each. So a carry that keeps the cache for one draw
   and starts it over on the next also fails.

The renderer draws without the still's warm-up draws (`warmUpFrames: 0`), so the first call of `Render` is the cold
draw. With the default warm-up draws, the first call's stats are those of its last, warm draw, and fact 1 fails.
The test turns the cache's bounces on, because only they warm the cache, and `TERTIUS_PROBE_CACHE=0` turns them off
by default.

| Build | Runs | Result |
|---|---|---|
| The stat as a stub that gives 0 (RED) | 1 | 3 rows fail: the first draw gives 0 |
| The fix at d54d7f147 | 1 | 3 rows pass |
| The fix at d54d7f147, beside a second load (load average 25 to 33) | 20 | 60 rows pass |
| The fix at d54d7f147 with the mutant | 1 | 3 rows fail: the change's draw runs 33 frames, against 1 |
| The fix at d54d7f147 with the mutant, beside a second load | 1 | 3 rows fail: 33 against 1 |

The first commit of the fix, which checked the change's draw alone, gave the same results: 60 of 60 rows beside a
second load, and 33 against 1 with the mutant.

## Other bounds on one frame's time

A search of `tests/Tertius.Rendering.Tests` for reads of `GpuTimings`, `PassTiming.Milliseconds`,
`Timestamps.Milliseconds` and `Stopwatch` found no other bound on a single frame's time. The bounds on times that it
found hold beside a load for these reasons:

- `GpuTimingTests` checks that each pass's time lies in 0 to 1,000 ms and that four passes take more than 0. A load
  cannot move a time out of that range.
- `GpuTimingTests` bounds a pass's added time against `NearlyNoTime`, 0.05 ms, in three tests.
  `APassThatRecordsNothingAddsNearlyNoTimeToTheFramesGpuSpan` and
  `APassThatFillsABufferAddsMoreThanNearlyNoTimeToTheFramesGpuSpan` bound an interval of medians over pairs of
  frames, and they skip when the work of other processes makes every interval too wide to decide.
  `OnADriverWhoseStampsLatchWhenTheWorkBeforeThemEndsAPassThatRecordsNothingReportsNearlyNoTimeOfItsOwn` bounds the
  fewest of 64 frames, and a load only adds time to a frame.
- `Fsr3UpscalerTests.ATimedBatchReportsTheTimeOfOneOfItsUpscalesNotOfTheWholeBatch` bounds the median of 9 batches
  of 16 upscales at 3 times the median of 9 batches of 2, which take turns. By its message the ratio is 0.8 to 1.4,
  and the fault that it catches gives about 8. A spike in one batch moves neither median.
- `StressTests` writes CPU times to the test's output and checks none.
- `EnvironmentLightingTests`, `AutoExposureRenderTests` and `BloomTests` read the pass names and their order only.
- `DrawCostScaleTests` and `RenderScaleTests` feed made-up timings to the scale controller.
- `TimestampClockTests` converts given timestamps.
- `GpuCalibrationBench` measures for its own report and checks the probes' results, not their time.

## The whole Rendering suite

The whole Checked Rendering suite on aleph:

| Tree | Total | Passed | Failed | Skipped |
|---|---|---|---|---|
| main c18ae14e2 | 4056 | 4045 | 0 | 11 |
| This branch, d54d7f147 | 4056 | 4045 | 0 | 11 |

The counted test replaces the timed test with the same three rows, so the counts are equal.
