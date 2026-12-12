# The deck, main 9b2bdf1ca against the static depth (74c80dbac)

`tools/ab-timing/ab_run.sh` on aleph, 5 runs of each tree, interleaved, `scripts/shares.py`.

## main 9b2bdf1ca

5 runs, frame span without capture: median 9.434 ms (runs 9.342 to 9.499)
| Pass | ms | Share |
|---|---:|---:|
| screen probes: rays | 2.140 | 22.7% |
| local shadows | 1.006 | 10.7% |
| shadow maps | 0.790 | 8.4% |
| FSR 3.1 | 0.550 | 5.8% |
| G-buffer | 0.532 | 5.6% |
| screen probes: integration | 0.443 | 4.7% |
| direct light | 0.433 | 4.6% |
| screen probes: cache update | 0.352 | 3.7% |
| contact occlusion | 0.288 | 3.1% |
| accumulate indirect specular | 0.270 | 2.9% |
| leaving light | 0.221 | 2.3% |
| bloom | 0.220 | 2.3% |
| ray scene: bottom levels | 0.212 | 2.2% |
| back faces | 0.210 | 2.2% |
| reflection rays | 0.201 | 2.1% |
| screen probes | 0.191 | 2.0% |
| composite | 0.185 | 2.0% |
| depth pyramid | 0.111 | 1.2% |
| environment faces | 0.106 | 1.1% |
| key and fill | 0.100 | 1.1% |
| surface test | 0.097 | 1.0% |
| light pyramid | 0.096 | 1.0% |
| ray scene | 0.096 | 1.0% |
| transparent | 0.092 | 1.0% |
| screen probes: harmonics | 0.080 | 0.9% |
| screen probes: filter | 0.061 | 0.6% |
| tone map | 0.059 | 0.6% |
| environment prefilter | 0.050 | 0.5% |
| screen trace resolve | 0.047 | 0.5% |
| screen probes: cache sweep | 0.035 | 0.4% |
| scatter rows | 0.017 | 0.2% |
| reflection share | 0.014 | 0.2% |
| scatter columns | 0.012 | 0.1% |
| screen probes: placement | 0.010 | 0.1% |
| deformation | 0.006 | 0.1% |
| outlines | 0.002 | 0.0% |
| haze | 0.002 | 0.0% |
| sum of the passes | 9.335 | 98.9% |

## The static depth, 74c80dbac

5 runs, frame span without capture: median 8.944 ms (runs 8.903 to 9.008)
| Pass | ms | Share |
|---|---:|---:|
| screen probes: rays | 2.135 | 23.9% |
| shadow maps | 0.851 | 9.5% |
| G-buffer | 0.573 | 6.4% |
| FSR 3.1 | 0.556 | 6.2% |
| local shadows | 0.453 | 5.1% |
| screen probes: integration | 0.442 | 4.9% |
| direct light | 0.432 | 4.8% |
| screen probes: cache update | 0.353 | 3.9% |
| contact occlusion | 0.287 | 3.2% |
| accumulate indirect specular | 0.271 | 3.0% |
| leaving light | 0.236 | 2.6% |
| bloom | 0.221 | 2.5% |
| back faces | 0.217 | 2.4% |
| ray scene: bottom levels | 0.214 | 2.4% |
| reflection rays | 0.202 | 2.3% |
| screen probes | 0.199 | 2.2% |
| composite | 0.187 | 2.1% |
| environment faces | 0.121 | 1.3% |
| depth pyramid | 0.111 | 1.2% |
| light pyramid | 0.101 | 1.1% |
| key and fill | 0.100 | 1.1% |
| surface test | 0.097 | 1.1% |
| ray scene | 0.096 | 1.1% |
| transparent | 0.094 | 1.1% |
| screen probes: harmonics | 0.080 | 0.9% |
| screen probes: filter | 0.061 | 0.7% |
| tone map | 0.059 | 0.7% |
| environment prefilter | 0.051 | 0.6% |
| screen trace resolve | 0.048 | 0.5% |
| screen probes: cache sweep | 0.038 | 0.4% |
| scatter rows | 0.018 | 0.2% |
| reflection share | 0.014 | 0.2% |
| scatter columns | 0.012 | 0.1% |
| screen probes: placement | 0.010 | 0.1% |
| deformation | 0.006 | 0.1% |
| outlines | 0.002 | 0.0% |
| haze | 0.002 | 0.0% |
| sum of the passes | 8.950 | 100.1% |

## ab_run's log

```
main run 1: GPU frame span: mean 9.796 ms, median 9.794 ms, p95 10.161 ms over 120 frames
split run 1: GPU frame span: mean 9.279 ms, median 9.277 ms, p95 9.697 ms over 120 frames
split run 2: GPU frame span: mean 9.302 ms, median 9.303 ms, p95 9.729 ms over 120 frames
main run 2: GPU frame span: mean 9.742 ms, median 9.729 ms, p95 10.027 ms over 120 frames
main run 3: GPU frame span: mean 9.740 ms, median 9.694 ms, p95 10.078 ms over 120 frames
split run 3: GPU frame span: mean 9.259 ms, median 9.239 ms, p95 9.667 ms over 120 frames
split run 4: GPU frame span: mean 9.247 ms, median 9.235 ms, p95 9.664 ms over 120 frames
main run 4: GPU frame span: mean 9.732 ms, median 9.732 ms, p95 10.067 ms over 120 frames
main run 5: GPU frame span: mean 9.642 ms, median 9.637 ms, p95 9.913 ms over 120 frames
split run 5: GPU frame span: mean 9.247 ms, median 9.198 ms, p95 9.717 ms over 120 frames
```
