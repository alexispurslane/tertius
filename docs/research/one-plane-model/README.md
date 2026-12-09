# One plane model: research pictures (#168)

The design is the section "One plane model (#168)" of the wiki page
[light-volume-walls](https://github.com/alexispurslane/tertius/wiki/light-volume-walls#one-plane-model-168).
All pictures come from aleph (RX 9060 XT, Linux) at each scene's own settled exposure. Main is `bd6eabef3`. The trace is
this branch with its default switches (`TERTIUS_VOLUME_TRACE` unset, `TERTIUS_VOLUME_PLANE_LOOK` unset).

| File | What it shows |
|---|---|
| `still-<scene>-main-left-trace-right.jpg` | The deck, cabin, cockpit and seat stills, main on the left, the trace on the right. |
| `change-<scene>-main-trace.jpg` | Main, the trace, and the change × 4: green is brighter under the trace, magenta darker. |
| `crop-seat-back-main-left-trace-right.jpg` | The seat back behind the seated person's helmet, 1.5 × size. |
| `crop-roof-frame-main-top-trace-bottom.jpg` | The cabin's roof frame. |
| `closed-box-main-tracebefore-traceafter.png` | A closed box with a red lamp inside, from outside at +10 stops: main, the trace without the hit's light place, the trace with it. |
| `panels-walk-main-left-trace-right.mp4` | The walk past three glowing panels at game speed, main on the left. The trace's frames are the same with and without the hit's light place. |
| `trace-panels-walk.json`, `trace-box.json` | The demo scripts of the two research scenes (`DemoScenes.TraceProbes.cs`). |

Switches of the research tree:

- `TERTIUS_VOLUME_TRACE=0`: main's passes (faces' visibility, taps, preparations, sweeps). On the deck this matches main
  to the bit.
- `TERTIUS_VOLUME_PLANE_LOOK=1`: each plane's own bin's paint and glow, lit by its face's group lights. It turns the rest
  cache off.
- `TERTIUS_VOLUME_TRACE_MODE`: 1 to 3 trace only the rays of grid 0 to 2; 4 skips the plane tests; 16 blocks rays in
  cells that dropped bins; 32 turns the hit's light place off.
- `TERTIUS_VOLUME_FETCH_DEBUG=8`: the bounce-1 fetch takes bounce 0's radiance.
