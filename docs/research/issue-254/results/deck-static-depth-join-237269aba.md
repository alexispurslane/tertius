# The deck, main 9b2bdf1ca against the static depth with JoinFrames and anchors (237269aba)

`tools/ab-timing/ab_run.sh` on aleph, 5 runs of each tree, interleaved, `docs/research/issue-254/scripts/shares.py`.

## main 9b2bdf1ca

5 runs, frame span without capture: median 9.631 ms (runs 9.437 to 10.269)
| Pass | ms | Share |
|---|---:|---:|
| screen probes: rays | 2.138 | 22.2% |
| local shadows | 1.027 | 10.7% |
| shadow maps | 0.795 | 8.3% |
| FSR 3.1 | 0.552 | 5.7% |
| G-buffer | 0.540 | 5.6% |
| screen probes: integration | 0.444 | 4.6% |
| direct light | 0.435 | 4.5% |
| screen probes: cache update | 0.352 | 3.7% |
| contact occlusion | 0.289 | 3.0% |
| accumulate indirect specular | 0.271 | 2.8% |
| leaving light | 0.221 | 2.3% |
| bloom | 0.221 | 2.3% |
| ray scene: bottom levels | 0.214 | 2.2% |
| back faces | 0.212 | 2.2% |
| reflection rays | 0.202 | 2.1% |
| screen probes | 0.191 | 2.0% |
| composite | 0.182 | 1.9% |
| depth pyramid | 0.111 | 1.2% |
| environment faces | 0.110 | 1.1% |
| key and fill | 0.101 | 1.0% |
| ray scene | 0.097 | 1.0% |
| surface test | 0.097 | 1.0% |
| light pyramid | 0.097 | 1.0% |
| transparent | 0.093 | 1.0% |
| screen probes: harmonics | 0.080 | 0.8% |
| screen probes: filter | 0.061 | 0.6% |
| tone map | 0.059 | 0.6% |
| environment prefilter | 0.051 | 0.5% |
| screen trace resolve | 0.047 | 0.5% |
| screen probes: cache sweep | 0.035 | 0.4% |
| scatter rows | 0.017 | 0.2% |
| reflection share | 0.014 | 0.1% |
| scatter columns | 0.012 | 0.1% |
| screen probes: placement | 0.010 | 0.1% |
| deformation | 0.006 | 0.1% |
| outlines | 0.002 | 0.0% |
| haze | 0.002 | 0.0% |
| sum of the passes | 9.387 | 97.5% |

## join 237269aba

5 runs, frame span without capture: median 8.767 ms (runs 8.677 to 8.874)
| Pass | ms | Share |
|---|---:|---:|
| screen probes: rays | 2.163 | 24.7% |
| shadow maps | 0.854 | 9.7% |
| G-buffer | 0.581 | 6.6% |
| FSR 3.1 | 0.564 | 6.4% |
| screen probes: integration | 0.447 | 5.1% |
| direct light | 0.439 | 5.0% |
| screen probes: cache update | 0.358 | 4.1% |
| contact occlusion | 0.291 | 3.3% |
| accumulate indirect specular | 0.275 | 3.1% |
| leaving light | 0.237 | 2.7% |
| back faces | 0.233 | 2.7% |
| bloom | 0.223 | 2.5% |
| ray scene: bottom levels | 0.218 | 2.5% |
| reflection rays | 0.205 | 2.3% |
| screen probes | 0.200 | 2.3% |
| composite | 0.183 | 2.1% |
| environment faces | 0.149 | 1.7% |
| local shadows | 0.134 | 1.5% |
| depth pyramid | 0.112 | 1.3% |
| key and fill | 0.102 | 1.2% |
| light pyramid | 0.102 | 1.2% |
| surface test | 0.102 | 1.2% |
| ray scene | 0.098 | 1.1% |
| transparent | 0.095 | 1.1% |
| screen probes: harmonics | 0.081 | 0.9% |
| screen probes: filter | 0.061 | 0.7% |
| tone map | 0.060 | 0.7% |
| environment prefilter | 0.052 | 0.6% |
| screen trace resolve | 0.048 | 0.6% |
| screen probes: cache sweep | 0.039 | 0.4% |
| scatter rows | 0.018 | 0.2% |
| reflection share | 0.015 | 0.2% |
| scatter columns | 0.012 | 0.1% |
| screen probes: placement | 0.010 | 0.1% |
| deformation | 0.006 | 0.1% |
| outlines | 0.002 | 0.0% |
| haze | 0.002 | 0.0% |
| sum of the passes | 8.773 | 100.1% |

## ab_run's log

```
main run 1: GPU frame span: mean 9.734 ms, median 9.732 ms, p95 10.066 ms over 120 frames
join run 1: GPU frame span: mean 9.382 ms, median 9.063 ms, p95 12.067 ms over 120 frames
join run 2: GPU frame span: mean 9.605 ms, median 9.169 ms, p95 12.375 ms over 120 frames
main run 2: GPU frame span: mean 11.158 ms, median 10.565 ms, p95 13.675 ms over 120 frames
main run 3: GPU frame span: mean 9.987 ms, median 9.926 ms, p95 10.691 ms over 120 frames
join run 3: GPU frame span: mean 9.306 ms, median 9.043 ms, p95 12.443 ms over 120 frames
join run 4: GPU frame span: mean 9.381 ms, median 9.102 ms, p95 12.097 ms over 120 frames
main run 4: GPU frame span: mean 10.094 ms, median 9.978 ms, p95 11.348 ms over 120 frames
main run 5: GPU frame span: mean 9.763 ms, median 9.735 ms, p95 10.105 ms over 120 frames
join run 5: GPU frame span: mean 9.004 ms, median 8.971 ms, p95 9.283 ms over 120 frames
```
